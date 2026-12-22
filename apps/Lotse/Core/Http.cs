using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Threading;

namespace Lotse.Core
{
    public class HttpRequest
    {
        public string Method = "GET";
        public string Url;
        public string Accept = "*/*";
        public string Referrer;
        /// <summary>Page the request belongs to; decides whether cookies count as third-party.</summary>
        public string PageUrl;
        public byte[] Body;
        public bool Credentials = true;
        public bool FollowRedirects = true;
        public bool UseCache = true;
        public string UserAgent;
        public readonly List<KeyValuePair<string, string>> Headers = new List<KeyValuePair<string, string>>();
        public int MaxBytes = 48 * 1024 * 1024;
        /// <summary>When set, the decoded body goes here instead of into <see cref="HttpResponse.Body"/>.</summary>
        public Stream Sink;
        public Action<long, long> Progress;
        public Func<bool> Cancelled;
        /// <summary>Called for the final answer before its body is read; may throw to stop.</summary>
        public Action<HttpResponse> HeadersReceived;
    }

    public class HttpResponse
    {
        public int Status;
        public string Reason = "";
        /// <summary>Address after redirects.</summary>
        public string Url;
        public readonly List<KeyValuePair<string, string>> Headers = new List<KeyValuePair<string, string>>();
        public byte[] Body = new byte[0];
        public bool FromCache;

        public string this[string name]
        {
            get
            {
                foreach (var h in Headers) if (string.Equals(h.Key, name, StringComparison.OrdinalIgnoreCase)) return h.Value;
                return null;
            }
        }

        public string ContentType
        {
            get
            {
                string value = this["Content-Type"];
                return value == null ? "" : value.Split(';')[0].Trim().ToLowerInvariant();
            }
        }

        public bool Ok { get { return Status >= 200 && Status < 300; } }
        public string Text() { return Charsets.Decode(Body, this["Content-Type"], false); }
    }

    /// <summary>A small HTTP/1.1 client on top of <see cref="Tls"/>, with keep-alive, cookies and a cache.</summary>
    public class HttpClient
    {
        const int PerHost = 6;

        class Connection
        {
            public Stream Raw, Stream;
            public byte[] Buffer = new byte[16384];
            public int Start, End;
            public DateTime LastUse;

            public int Read(byte[] target, int offset, int count)
            {
                if (Start == End)
                {
                    if (count >= Buffer.Length) return Stream.Read(target, offset, count);
                    Start = 0;
                    End = Math.Max(0, Stream.Read(Buffer, 0, Buffer.Length));
                    if (End == 0) return 0;
                }
                int n = Math.Min(count, End - Start);
                Array.Copy(Buffer, Start, target, offset, n);
                Start += n;
                return n;
            }

            public string ReadLine()
            {
                var line = new StringBuilder();
                var one = new byte[1];
                while (true)
                {
                    if (Read(one, 0, 1) <= 0)
                    {
                        if (line.Length == 0) return null;
                        break;
                    }
                    if (one[0] == '\n') break;
                    if (one[0] != '\r') line.Append((char)one[0]);
                    if (line.Length > 65536) throw new IOException("Antwortzeile zu lang.");
                }
                return line.ToString();
            }

            public void Close()
            {
                try { Stream.Dispose(); } catch (Exception) { }
                try { Raw.Dispose(); } catch (Exception) { }
            }
        }

        class Host
        {
            public readonly Stack<Connection> Idle = new Stack<Connection>();
            public readonly SemaphoreSlim Slots = new SemaphoreSlim(PerHost);
        }

        readonly IPlatform platform;
        readonly Tls tls;
        readonly Dictionary<string, Host> hosts = new Dictionary<string, Host>();
        public readonly CookieJar Cookies;
        public readonly HttpCache Cache;
        public string UserAgent = DefaultUserAgent;
        public bool BlockThirdPartyCookies = true;

        public const string DefaultUserAgent =
            "Mozilla/5.0 (Linux; Android 10; K) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/109.0.0.0 Mobile Safari/537.36";

        /// <summary>
        /// Most sites only answer names that they know. These here take a program that calls itself Chrome and does not
        /// behave like it for a robot, but serve one that says what it is.
        /// </summary>
        const string OwnName = "Lotse/1.0 (Windows Phone 8.1; Mobile)";
        static readonly string[] KnowsUs = { "wikipedia.org", "wikimedia.org", "wiktionary.org", "wikivoyage.org", "wikibooks.org", "wikiquote.org", "wikisource.org", "wikinews.org", "wikiversity.org", "wikidata.org", "mediawiki.org", "duckduckgo.com" };

        public string AgentFor(string url) { return Array.IndexOf(KnowsUs, Urls.Site(Urls.Host(url))) >= 0 ? OwnName : UserAgent; }

        public HttpClient(IPlatform platform, Tls tls)
        {
            this.platform = platform;
            this.tls = tls;
            Cookies = new CookieJar(platform);
            Cache = new HttpCache(platform);
        }

        public HttpResponse Send(HttpRequest request)
        {
            string method = request.Method.ToUpperInvariant();
            byte[] body = request.Body;
            string url = request.Url, referrer = request.Referrer;
            for (int hop = 0; hop < 12; hop++)
            {
                bool cacheable = method == "GET" && request.UseCache && request.Sink == null;
                HttpResponse stale = null;
                if (cacheable)
                {
                    bool fresh;
                    stale = Cache.Get(url, out fresh);
                    if (stale != null && fresh) return stale;
                }
                var response = Once(request, method, url, referrer, body, stale);
                if (response.Status == 304 && stale != null)
                {
                    Cache.Refresh(url, response);
                    return stale;
                }
                string location = response["Location"];
                if (request.FollowRedirects && location != null && response.Status >= 300 && response.Status < 400)
                {
                    string next = Urls.Resolve(url, location);
                    if (next == null) throw new IOException("Ungültige Weiterleitung: " + location);
                    if (response.Status == 303 || ((response.Status == 301 || response.Status == 302) && method == "POST"))
                    {
                        method = "GET";
                        body = null;
                    }
                    if (Urls.Scheme(url) == "https" && Urls.Scheme(next) == "http") referrer = null;
                    url = next;
                    continue;
                }
                if (cacheable) Cache.Put(url, response);
                return response;
            }
            throw new IOException("Zu viele Weiterleitungen.");
        }

        HttpResponse Once(HttpRequest request, string method, string url, string referrer, byte[] body, HttpResponse stale)
        {
            Uri uri;
            if (!Uri.TryCreate(url, UriKind.Absolute, out uri) || (uri.Scheme != "http" && uri.Scheme != "https"))
                throw new IOException("Adresse nicht unterstützt: " + url);
            string key = uri.Scheme + "://" + uri.Host + ":" + uri.Port;
            Host host;
            lock (hosts) if (!hosts.TryGetValue(key, out host)) hosts[key] = host = new Host();
            host.Slots.Wait();
            try
            {
                while (true)
                {
                    Connection connection = null;
                    lock (host)
                        while (host.Idle.Count > 0 && connection == null)
                        {
                            connection = host.Idle.Pop();
                            if ((DateTime.UtcNow - connection.LastUse).TotalSeconds > 25) { connection.Close(); connection = null; }
                        }
                    bool reused = connection != null;
                    if (connection == null)
                    {
                        connection = new Connection { Raw = platform.Connect(uri.Host, uri.Port) };
                        try { connection.Stream = uri.Scheme == "https" ? tls.Wrap(connection.Raw, uri.Host) : connection.Raw; }
                        catch (Exception) { connection.Raw.Dispose(); throw; }
                    }
                    bool started = false, keep = false;
                    try
                    {
                        return Exchange(request, method, url, uri, referrer, body, stale, connection, ref started, ref keep);
                    }
                    catch (Exception e)
                    {
                        // The server may close an idle connection just as we use it.
                        if (!reused || started || (method != "GET" && method != "HEAD")) 
                        {
                            if (e is IOException || e is OperationCanceledException || started && request.HeadersReceived != null) throw;
                            throw new IOException("Verbindung zu " + uri.Host + " abgebrochen: " + e.Message, e);
                        }
                    }
                    finally
                    {
                        if (keep) { connection.LastUse = DateTime.UtcNow; lock (host) host.Idle.Push(connection); }
                        else connection.Close();
                    }
                }
            }
            finally { host.Slots.Release(); }
        }

        HttpResponse Exchange(HttpRequest request, string method, string url, Uri uri, string referrer, byte[] body,
            HttpResponse stale, Connection connection, ref bool started, ref bool keep)
        {
            string site = Urls.Site(uri.Host);
            bool thirdParty = request.PageUrl != null && Urls.Site(Urls.Host(request.PageUrl)) != site;
            bool cookies = request.Credentials && !(thirdParty && BlockThirdPartyCookies);

            var head = new StringBuilder();
            head.Append(method).Append(' ').Append(uri.PathAndQuery).Append(" HTTP/1.1\r\nHost: ").Append(uri.Host);
            if (!uri.IsDefaultPort) head.Append(':').Append(uri.Port);
            head.Append("\r\nUser-Agent: ").Append(request.UserAgent ?? AgentFor(url));
            head.Append("\r\nAccept: ").Append(request.Accept);
            head.Append("\r\nAccept-Language: de-DE,de;q=0.9,en;q=0.7");
            head.Append("\r\nAccept-Encoding: gzip, deflate\r\nConnection: keep-alive");
            if (referrer != null)
                head.Append("\r\nReferer: ").Append(Urls.Host(referrer) == uri.Host ? Urls.WithoutHash(referrer) : Urls.Origin(referrer) + "/");
            string cookie = cookies ? Cookies.For(url) : "";
            if (cookie != "") head.Append("\r\nCookie: ").Append(cookie);
            if (stale != null)
            {
                if (stale["ETag"] != null) head.Append("\r\nIf-None-Match: ").Append(stale["ETag"]);
                if (stale["Last-Modified"] != null) head.Append("\r\nIf-Modified-Since: ").Append(stale["Last-Modified"]);
            }
            foreach (var h in request.Headers)
                if (h.Key.IndexOfAny(new[] { '\r', '\n', ':' }) < 0 && h.Value.IndexOfAny(new[] { '\r', '\n' }) < 0)
                    head.Append("\r\n").Append(h.Key).Append(": ").Append(h.Value);
            if (body != null || method == "POST" || method == "PUT" || method == "PATCH")
                head.Append("\r\nContent-Length: ").Append(body == null ? 0 : body.Length);
            head.Append("\r\n\r\n");
            byte[] bytes = Encoding.UTF8.GetBytes(head.ToString());
            if (body != null)
            {
                var all = new byte[bytes.Length + body.Length];
                Array.Copy(bytes, all, bytes.Length);
                Array.Copy(body, 0, all, bytes.Length, body.Length);
                bytes = all;
            }
            connection.Stream.Write(bytes, 0, bytes.Length);
            connection.Stream.Flush();

            // "keep" is only set once the body was read to its end; anything else would confuse the next request.
            bool alive;
            HttpResponse response;
            do
            {
                string status = connection.ReadLine();
                if (status == null) throw new IOException(uri.Host + " hat die Verbindung geschlossen.");
                started = true;
                var parts = status.Split(new[] { ' ' }, 3);
                int code;
                if (parts.Length < 2 || !parts[0].StartsWith("HTTP/") || !int.TryParse(parts[1], out code))
                    throw new IOException("Unverständliche Antwort von " + uri.Host + ".");
                response = new HttpResponse { Status = code, Reason = parts.Length > 2 ? parts[2] : "", Url = url };
                alive = parts[0] == "HTTP/1.1";
                string line;
                while (!string.IsNullOrEmpty(line = connection.ReadLine()))
                {
                    int colon = line.IndexOf(':');
                    if (colon > 0) response.Headers.Add(new KeyValuePair<string, string>(line.Substring(0, colon).Trim(), Charsets.FromLatin1(line.Substring(colon + 1).Trim())));
                }
            } while (response.Status >= 100 && response.Status < 200);

            if (cookies)
                foreach (var h in response.Headers)
                    if (string.Equals(h.Key, "Set-Cookie", StringComparison.OrdinalIgnoreCase)) Cookies.Set(url, h.Value, true);

            if (request.HeadersReceived != null && response["Location"] == null) request.HeadersReceived(response);

            string persistent = (response["Connection"] ?? "").ToLowerInvariant();
            if (persistent.Contains("close")) alive = false;
            if (persistent.Contains("keep-alive")) alive = true;
            bool empty = method == "HEAD" || response.Status == 204 || response.Status == 304;
            var framed = new BodyStream(connection.Read, connection.ReadLine, response, empty);
            if (framed.UntilClose) alive = false;

            long total = -1;
            string length = response["Content-Length"];
            string encoding = (response["Content-Encoding"] ?? "").ToLowerInvariant();
            if (length != null && encoding == "") long.TryParse(length, out total);
            Stream decoded = framed;
            if (!empty)
            {
                if (encoding.Contains("gzip")) decoded = new GZipStream(framed, CompressionMode.Decompress);
                else if (encoding.Contains("deflate")) decoded = Deflate(framed);
                else if (encoding != "" && encoding != "identity") throw new IOException("Unbekannte Kompression: " + encoding);
            }
            // Redirect bodies must not end up in a download.
            bool toSink = request.Sink != null && response.Ok;
            var target = toSink ? request.Sink : new MemoryStream();
            var chunk = new byte[16384];
            long done = 0;
            int got;
            while ((got = decoded.Read(chunk, 0, chunk.Length)) > 0)
            {
                if (request.Cancelled != null && request.Cancelled()) throw new OperationCanceledException();
                target.Write(chunk, 0, got);
                done += got;
                if (!toSink && done > request.MaxBytes) throw new IOException("Die Datei ist zu groß zum Anzeigen.");
                if (request.Progress != null) request.Progress(done, total);
            }
            framed.Drain();
            if (!toSink) response.Body = ((MemoryStream)target).ToArray();
            keep = alive;
            return response;
        }

        static Stream Deflate(Stream source)
        {
            // "deflate" officially means zlib with a two-byte header, but some servers send the raw form.
            var two = new byte[2];
            int n = 0, got;
            while (n < 2 && (got = source.Read(two, n, 2 - n)) > 0) n += got;
            bool zlib = n == 2 && (two[0] & 15) == 8 && (two[0] * 256 + two[1]) % 31 == 0;
            return new DeflateStream(zlib ? source : new PrefixStream(two, n, source), CompressionMode.Decompress);
        }

        class PrefixStream : ReadOnlyStream
        {
            readonly byte[] prefix; readonly int length; readonly Stream rest; int at;
            public PrefixStream(byte[] prefix, int length, Stream rest) { this.prefix = prefix; this.length = length; this.rest = rest; }
            public override int Read(byte[] buffer, int offset, int count)
            {
                if (at < length && count > 0) { buffer[offset] = prefix[at++]; return 1; }
                return rest.Read(buffer, offset, count);
            }
        }

        abstract class ReadOnlyStream : Stream
        {
            public override bool CanRead { get { return true; } }
            public override bool CanSeek { get { return false; } }
            public override bool CanWrite { get { return false; } }
            public override long Length { get { throw new NotSupportedException(); } }
            public override long Position { get { throw new NotSupportedException(); } set { throw new NotSupportedException(); } }
            public override void Flush() { }
            public override long Seek(long offset, SeekOrigin origin) { throw new NotSupportedException(); }
            public override void SetLength(long value) { throw new NotSupportedException(); }
            public override void Write(byte[] buffer, int offset, int count) { throw new NotSupportedException(); }
        }

        /// <summary>Reads exactly one response body: fixed length, chunked, or until the server closes.</summary>
        class BodyStream : ReadOnlyStream
        {
            readonly Func<byte[], int, int, int> read;
            readonly Func<string> readLine;
            readonly bool chunked;
            long left;
            bool finished, first = true;
            public readonly bool UntilClose;

            public BodyStream(Func<byte[], int, int, int> read, Func<string> readLine, HttpResponse response, bool empty)
            {
                this.read = read;
                this.readLine = readLine;
                string length = response["Content-Length"];
                if (empty) finished = true;
                else if ((response["Transfer-Encoding"] ?? "").ToLowerInvariant().Contains("chunked")) chunked = true;
                else if (length != null && long.TryParse(length.Split(',')[0].Trim(), out left)) finished = left <= 0;
                else { UntilClose = true; left = long.MaxValue; }
            }

            public override int Read(byte[] buffer, int offset, int count)
            {
                if (finished || count == 0) return 0;
                if (chunked && left == 0)
                {
                    if (!first) readLine();
                    first = false;
                    string size = readLine();
                    if (size == null || !long.TryParse(size.Split(';')[0].Trim(), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out left))
                        throw new IOException("Die Antwort ist unvollständig.");
                    if (left == 0)
                    {
                        while (!string.IsNullOrEmpty(readLine())) { }
                        finished = true;
                        return 0;
                    }
                }
                int got = read(buffer, offset, (int)Math.Min(count, left));
                if (got <= 0)
                {
                    finished = true;
                    if (!UntilClose) throw new IOException("Die Antwort ist unvollständig.");
                    return 0;
                }
                left -= got;
                if (!chunked && left == 0) finished = true;
                return got;
            }

            public void Drain()
            {
                var skip = new byte[1024];
                while (Read(skip, 0, skip.Length) > 0) { }
            }
        }
    }
}
