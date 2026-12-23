using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace Lotse.Core
{
    public class AnswerSource { public string Title, Url; }

    /// <summary>
    /// An answer by Gemini that rests on a Google search. Google's own page for this needs a current browser, the
    /// programming interface does not.
    /// </summary>
    public class Answer
    {
        public string Text = "";
        /// <summary>False when the model answered from memory.</summary>
        public bool Searched;
        public readonly List<AnswerSource> Sources = new List<AnswerSource>();
        /// <summary>A piece of HTML with links to Google that has to be shown with the answer, by Google's terms.</summary>
        public string SearchLinks;

        /// <summary>
        /// Which models may search without billing differs and changes, so the next one gets its turn when one refuses.
        /// </summary>
        static readonly string[] models = { "gemini-3.8-flash", "gemini-2.5-flash", "gemini-2.5-flash-lite" };

        const string Service = "https://generativelanguage.googleapis.com/v1beta/models/";
        const string Task = "Beantworte Suchanfragen auf Deutsch, knapp und mit dem Wichtigsten zuerst. Suche bei allem, was sich ändern kann, im Web. Die Antwort steht auf einem kleinen Handydisplay ohne Formatierung: normaler Text ohne Markdown.";

        /// <param name="known">The model that worked last time, or null.</param>
        /// <param name="worked">Gets the model that could search.</param>
        /// <param name="sofar">Gets the text so far whenever there is more, on the calling thread.</param>
        public static Answer Ask(HttpClient http, string key, string question, string known, Action<string> worked, Action<string> sofar, string service = Service)
        {
            IOException refused = null;
            foreach (var model in new[] { known }.Concat(models).Where(m => m != null).Distinct())
                try
                {
                    var answer = Send(http, key, question, model, true, sofar, service);
                    worked(model);
                    return answer;
                }
                catch (RefusedException e) { refused = refused ?? e; }
            // Better an answer from memory, which the app marks as such, than none.
            try { return Send(http, key, question, models[0], false, sofar, service); }
            catch (RefusedException) { throw refused; }
        }

        /// <summary>The model or the search is not available with this key. Another model may be.</summary>
        class RefusedException : IOException { public RefusedException(string message) : base(message) { } }

        public static string Body(string question, bool search)
        {
            return "{\"systemInstruction\":{\"parts\":[{\"text\":" + Json.Text(Task) + "}]},\"contents\":[{\"role\":\"user\",\"parts\":[{\"text\":" + Json.Text(question) + "}]}]" + (search ? ",\"tools\":[{\"googleSearch\":{}}]" : "") + "}";
        }

        static Answer Send(HttpClient http, string key, string question, string model, bool search, Action<string> sofar, string service)
        {
            var answer = new Answer();
            string error = null, stop = null;
            var request = new HttpRequest { Method = "POST", Url = service + model + ":streamGenerateContent?alt=sse", UseCache = false, Credentials = false, FollowRedirects = false, UserAgent = "Lotse", Accept = "text/event-stream", Body = Encoding.UTF8.GetBytes(Body(question, search)) };
            ChatService.Header(request, "x-goog-api-key", key);
            ChatService.Header(request, "Content-Type", "application/json");
            request.Sink = new ChatService.Lines(line =>
            {
                if (!line.StartsWith("data:")) return;
                var e = ChatService.Parse(line.Substring(5).Trim());
                error = e["error"]["message"].Text ?? error;
                if (e["promptFeedback"]["blockReason"].Text != null) stop = "SAFETY";
                var candidate = e["candidates"][0];
                stop = candidate["finishReason"].Text ?? stop;
                answer.Add(candidate["groundingMetadata"]);
                string text = string.Concat(candidate["content"]["parts"].Items.Where(p => p["thought"].Text != "true").Select(p => p["text"].Text));
                if (text == "") return;
                answer.Text += text;
                sofar(answer.Text);
            });
            var response = http.Send(request);
            if (response.Status == 400 || response.Status == 403 || response.Status == 404 || response.Status == 429)
                try { ChatService.Check(response, ChatService.All.First(s => s.Id == "gemini")); }
                catch (IOException e) { throw new RefusedException(e.Message); }
            ChatService.Check(response);
            if (error != null) throw new IOException("Gemini: " + error);
            if (answer.Text == "") answer.Text = stop == null || stop == "STOP" ? "[Leere Antwort]" : "[Gemini beantwortet das nicht.]";
            else if (stop == "MAX_TOKENS") answer.Text += "\n\n[Die Antwort war zu lang und ist hier abgeschnitten.]";
            return answer;
        }

        void Add(JsonValue search)
        {
            SearchLinks = search["searchEntryPoint"]["renderedContent"].Text ?? SearchLinks;
            foreach (var chunk in search["groundingChunks"].Items)
            {
                string url = chunk["web"]["uri"].Text;
                if (url != null && Urls.IsWeb(url) && Sources.All(s => s.Url != url)) Sources.Add(new AnswerSource { Url = url, Title = chunk["web"]["title"].Text ?? Urls.Host(url) });
            }
            if (SearchLinks != null || Sources.Count > 0 || search["webSearchQueries"].Items.Count > 0) Searched = true;
        }
    }
}
