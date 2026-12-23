using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace Lotse.Core
{
    public class ChatMessage { public bool FromUser; public string Text; }

    /// <summary>
    /// Talks to Gemini through its programming interface, in the format of OpenAI that it also understands. The web sites
    /// of AI services check for current browsers, which the old engine is not; the interface works with any device but
    /// needs a key of the user. Gemini is the only service that Lotse offers because its key is free.
    /// </summary>
    public class ChatService
    {
        public const string Name = "Gemini", KeyPage = "aistudio.google.com", DefaultModel = "gemini-3.8-flash";
        /// <summary>Models with this in their name come first: those that the free allowance covers.</summary>
        public const string Prefer = "flash";
        public string Root = "https://generativelanguage.googleapis.com/v1beta/openai";

        HttpRequest Request(string path, string key)
        {
            var r = new HttpRequest { Url = Root + path, UseCache = false, Credentials = false, FollowRedirects = false, UserAgent = "Lotse", Accept = "application/json" };
            Header(r, "Authorization", "Bearer " + key);
            return r;
        }

        internal static void Header(HttpRequest r, string name, string value) { r.Headers.Add(new KeyValuePair<string, string>(name, value)); }

        /// <summary>The models that this key may use, newest first where the service tells.</summary>
        public List<string> Models(HttpClient http, string key)
        {
            var response = http.Send(Request("/models", key));
            Check(response, true);
            var ids = Parse(response.Text())["data"].Items.OrderByDescending(m => m["created"].Text ?? "").Select(m => m["id"].Text ?? "").Select(i => i.StartsWith("models/") ? i.Substring(7) : i).Distinct();
            // The lists also hold models for pictures, speech and search.
            var no = new[] { "embed", "whisper", "tts", "dall-e", "image", "audio", "realtime", "moderation", "transcribe", "sora", "veo", "imagen", "ocr", "babbage", "davinci", "aqa", "live", "instruct" };
            return ids.Where(i => i != "" && !no.Any(n => i.Contains(n))).OrderBy(i => i.Contains(Prefer) ? 0 : 1).ToList();
        }

        public string Body(string model, List<ChatMessage> messages)
        {
            var b = new StringBuilder("{\"model\":").Append(Json.Text(model)).Append(",\"stream\":true,\"messages\":[");
            b.Append("{\"role\":\"system\",\"content\":").Append(Json.Text(System)).Append("},");
            b.Append(string.Join(",", messages.Select(m => "{\"role\":\"" + (m.FromUser ? "user" : "assistant") + "\",\"content\":" + Json.Text(m.Text) + "}")));
            return b.Append("]}").ToString();
        }

        const string System = "Du antwortest auf einem kleinen Handydisplay ohne Formatierung. Schreib normalen Text ohne Markdown.";

        /// <summary>Sends the conversation. "part" gets the answer piece by piece on the calling thread.</summary>
        public string Ask(HttpClient http, string key, string model, List<ChatMessage> messages, Action<string> part, Func<bool> cancelled)
        {
            var answer = new StringBuilder();
            string stop = null, error = null;
            var request = Request("/chat/completions", key);
            request.Method = "POST";
            request.Accept = "text/event-stream";
            request.Body = Encoding.UTF8.GetBytes(Body(model, messages));
            request.Cancelled = cancelled;
            Header(request, "Content-Type", "application/json");
            request.Sink = new Lines(line =>
            {
                if (!line.StartsWith("data:")) return;
                string data = line.Substring(5).Trim();
                if (data == "" || data == "[DONE]") return;
                var e = Parse(data);
                string text = e["choices"][0]["delta"]["content"].Text;
                stop = e["choices"][0]["finish_reason"].Text ?? stop;
                error = e["error"]["message"].Text ?? error;
                if (string.IsNullOrEmpty(text)) return;
                answer.Append(text);
                if (part != null) part(text);
            });
            var response = http.Send(request);
            Check(response, true);
            if (error != null) throw new IOException(Name + ": " + error);
            string note = stop == "content_filter" ? "[" + Name + " beantwortet das nicht.]" : stop == "length" ? "[Die Antwort war zu lang und ist hier abgeschnitten.]" : answer.Length == 0 ? "[Leere Antwort]" : "";
            if (note != "") { if (answer.Length > 0) note = "\n\n" + note; answer.Append(note); if (part != null) part(note); }
            return answer.ToString();
        }

        /// <summary>Starts a scheduled task of Claude Code by its API trigger. Returns the address of the new session.</summary>
        public static string Fire(HttpClient http, string address, string token, string text)
        {
            if (!address.StartsWith("https://api.anthropic.com/")) throw new IOException("Die Adresse muss mit https://api.anthropic.com/ beginnen.");
            var r = new HttpRequest { Method = "POST", Url = address, UseCache = false, Credentials = false, FollowRedirects = false, UserAgent = "Lotse", Accept = "application/json", Body = Encoding.UTF8.GetBytes("{\"text\":" + Json.Text(text) + "}") };
            Header(r, "Authorization", "Bearer " + token);
            Header(r, "anthropic-version", "2023-06-01");
            Header(r, "anthropic-beta", "experimental-cc-routine-2026-04-01");
            Header(r, "Content-Type", "application/json");
            var response = http.Send(r);
            Check(response);
            return Parse(response.Text())["claude_code_session_url"].Text ?? "";
        }

        internal static JsonValue Parse(string text) { try { return JsonValue.Parse(text); } catch (FormatException) { throw new IOException("Die Antwort ist unverständlich."); } }

        internal static void Check(HttpResponse response, bool gemini = false)
        {
            if (response.Ok) return;
            string message = null;
            try { var e = JsonValue.Parse(response.Text()); message = e["error"]["message"].Text ?? e[0]["error"]["message"].Text ?? e["message"].Text; } catch (FormatException) { }
            throw new IOException((response.Status == 401 || response.Status == 403 ? "Der Schlüssel wird nicht angenommen. " : response.Status == 429 ? (gemini ? "Das Kontingent ist gerade aufgebraucht. Warte kurz oder nimm ein anderes Modell. " : "Zu viele Anfragen oder kein Guthaben. ") : "Fehler " + response.Status + ". ") + message);
        }

        /// <summary>Splits what is written to it into lines.</summary>
        internal class Lines : Stream
        {
            readonly Action<string> line;
            readonly MemoryStream open = new MemoryStream();
            public Lines(Action<string> line) { this.line = line; }

            public override void Write(byte[] buffer, int offset, int count)
            {
                for (int i = offset; i < offset + count; i++)
                {
                    if (buffer[i] != '\n') { open.WriteByte(buffer[i]); continue; }
                    var b = open.ToArray();
                    open.SetLength(0);
                    line(Encoding.UTF8.GetString(b, 0, b.Length).TrimEnd('\r'));
                }
            }

            public override bool CanRead { get { return false; } }
            public override bool CanSeek { get { return false; } }
            public override bool CanWrite { get { return true; } }
            public override long Length { get { throw new NotSupportedException(); } }
            public override long Position { get { throw new NotSupportedException(); } set { throw new NotSupportedException(); } }
            public override void Flush() { }
            public override int Read(byte[] buffer, int offset, int count) { throw new NotSupportedException(); }
            public override long Seek(long offset, SeekOrigin origin) { throw new NotSupportedException(); }
            public override void SetLength(long value) { throw new NotSupportedException(); }
        }
    }
}
