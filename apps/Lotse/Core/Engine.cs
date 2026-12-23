using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace Lotse.Core
{
    public class LocalResponse
    {
        public int Status = 200;
        public string ContentType = "text/plain; charset=utf-8";
        public byte[] Body = new byte[0];
        public static LocalResponse Text(string text, string type) { return new LocalResponse { Body = Encoding.UTF8.GetBytes(text), ContentType = type + "; charset=utf-8" }; }
    }

    public class LoadResult
    {
        /// <summary>Set when the address is a web page.</summary>
        public Page Page;
        /// <summary>Set when the address is a file to download instead.</summary>
        public string DownloadUrl, DownloadName;
    }

    /// <summary>
    /// The heart of the browser: loads pages over its own encrypted connections, rewrites them for the engine in the
    /// phone, and answers every request the page makes. The transport in the app only passes requests on.
    /// </summary>
    public class Engine
    {
        public const string EmptyImage = "data:image/gif;base64,R0lGODlhAQABAIAAAAAAAP///yH5BAEAAAAALAAAAAABAAEAAAIBRAA7";
        // Increase when compiled scripts must not be taken from the cache any more.
        const string CompilerVersion = "3";

        public readonly IPlatform Platform;
        public readonly HttpClient Http;
        public readonly AdBlock Ads = new AdBlock();
        public readonly DiskStore Scripts;
        readonly DiskStore Storage;
        /// <summary>What translating scripts has cost so far.</summary>
        public int Translated, NotTranslated;
        public long TranslationTime;
        public LiteSites Lite;
        public bool BlockAds = true, UseLite = true;
        public double ViewportWidth = 384, ViewportHeight = 640;
        public string AssetVersion = "1";
        /// <summary>Sites where the user switched the ad blocker off.</summary>
        public readonly HashSet<string> Allowed = new HashSet<string>();
        /// <summary>A script asked to open another page: page, address, body of a form or null, its content type.</summary>
        public event Action<Page, string, byte[], string> NavigationRequested;
        /// <summary>A script changed the address without loading a page; true when it added a history entry.</summary>
        public event Action<Page, string, bool> AddressChanged;

        /// <summary>The page probe.html reached us; tells which transport works on this phone.</summary>
        public event Action<string> Probed;

        readonly Dictionary<string, Page> pages = new Dictionary<string, Page>();
        readonly Queue<string> order = new Queue<string>();

        public Engine(IPlatform platform, RootStore roots)
        {
            Platform = platform;
            Http = new HttpClient(platform, new Tls(roots, platform));
            Scripts = new DiskStore(platform, "j_", 64L * 1024 * 1024);
            Storage = new DiskStore(platform, "s_", 64L * 1024 * 1024);
        }

        public bool IsAllowed(string url) { lock (Allowed) return Allowed.Contains(Urls.Site(Urls.Host(url))); }

        // ---- loading pages ----

        Page NewPage(PageMode mode)
        {
            lock (pages)
            {
                // Not guessable, so that one page cannot use the bridge of another.
                var page = new Page(this, "p" + Urls.ToBase64Url(Platform.RandomBytes(12)), mode);
                pages[page.Id] = page;
                order.Enqueue(page.Id);
                while (order.Count > 60) pages.Remove(order.Dequeue());
                return page;
            }
        }

        /// <summary>Makes sure an older page can still load its parts, for the Back key.</summary>
        public void Keep(Page page)
        {
            lock (pages) if (!pages.ContainsKey(page.Id)) { pages[page.Id] = page; order.Enqueue(page.Id); }
        }

        /// <summary>Loads an address. Blocks; call it from a background thread.</summary>
        public LoadResult Load(string url, PageMode mode, string referrer, byte[] body, string bodyType, bool reload)
        {
            var request = new HttpRequest { Url = url, Accept = "text/html,application/xhtml+xml,application/xml;q=0.9,*/*;q=0.8", Referrer = referrer, PageUrl = null, UseCache = !reload };
            request.Headers.Add(new KeyValuePair<string, string>("Upgrade-Insecure-Requests", "1"));
            if (body != null)
            {
                request.Method = "POST";
                request.Body = body;
                request.Headers.Add(new KeyValuePair<string, string>("Content-Type", bodyType ?? "application/x-www-form-urlencoded"));
                request.Headers.Add(new KeyValuePair<string, string>("Origin", Urls.Origin(referrer ?? url)));
            }
            // A download may be huge, so its body is not read here.
            HttpResponse response;
            var probe = new Probe();
            request.Sink = null;
            request.MaxBytes = 24 * 1024 * 1024;
            request.Progress = null;
            request.HeadersReceived = probe.Check;
            try { response = Http.Send(request); }
            catch (Probe.IsDownload) { return new LoadResult { DownloadUrl = probe.Response.Url, DownloadName = FileName(probe.Response) }; }

            string hash = url.IndexOf('#') >= 0 ? url.Substring(url.IndexOf('#')) : "";
            var page = NewPage(mode);
            page.Url = response.Url.IndexOf('#') >= 0 ? response.Url : response.Url + hash;
            page.TopUrl = page.Url;
            Fill(page, response);
            return new LoadResult { Page = page };
        }

        class Probe
        {
            public class IsDownload : Exception { }
            public HttpResponse Response;
            public void Check(HttpResponse response)
            {
                Response = response;
                if (!response.Ok) return;
                string type = response.ContentType, disposition = (response["Content-Disposition"] ?? "").Trim().ToLowerInvariant();
                bool shown = type == "" || type.StartsWith("text/") || type.StartsWith("image/") || type.Contains("html") || type.Contains("json") || type.Contains("xml") || type.Contains("javascript");
                if (disposition.StartsWith("attachment") || !shown) throw new IsDownload();
            }
        }

        public static string FileName(HttpResponse response)
        {
            string name = null, disposition = response["Content-Disposition"];
            if (disposition != null)
                foreach (var raw in disposition.Split(';'))
                {
                    var kv = raw.Trim().Split(new[] { '=' }, 2);
                    if (kv.Length < 2) continue;
                    if (kv[0].ToLowerInvariant() == "filename*") { name = Uri.UnescapeDataString(kv[1].Substring(kv[1].LastIndexOf('\'') + 1).Trim('"')); break; }
                    if (kv[0].ToLowerInvariant() == "filename") name = kv[1].Trim('"');
                }
            if (string.IsNullOrEmpty(name)) name = Uri.UnescapeDataString(new Uri(response.Url).AbsolutePath.Split('/').Last());
            foreach (var c in "\\/:*?\"<>|\r\n\t") name = name.Replace(c, '_');
            name = name.Trim(' ', '.');
            return name == "" ? "Download" : name.Length > 100 ? name.Substring(name.Length - 100) : name;
        }

        static void Fill(Page page, HttpResponse response)
        {
            string type = response.ContentType;
            if (type.StartsWith("image/"))
            {
                page.Title = FileName(response);
                page.Html = "<!DOCTYPE html><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width\"><body style=\"margin:0;background:#111;text-align:center\"><img style=\"max-width:100%\" src=\"" + page.Map("i", response.Url) + "\">";
                return;
            }
            string text = Charsets.Decode(response.Body, response["Content-Type"], true);
            if (type == "" && text.TrimStart().StartsWith("<")) type = "text/html";
            if (!type.Contains("html") && !(type.Contains("xml") && text.IndexOf("<html", StringComparison.OrdinalIgnoreCase) >= 0))
            {
                if (Feed.Show(page, text)) return;
                page.Title = FileName(response);
                page.Html = "<!DOCTYPE html><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width\"><pre style=\"white-space:pre-wrap;word-wrap:break-word;font:14px Consolas,monospace\">" + Html.Escape(text) + "</pre>";
                return;
            }
            page.Build(text);
        }

        /// <summary>Shows text of our own, such as an error, as if it came from the address.</summary>
        public Page Own(string url, string title, string html)
        {
            var page = NewPage(PageMode.Fast);
            page.Url = page.TopUrl = url;
            page.Title = title;
            page.Html = html;
            return page;
        }

        internal HttpResponse Fetch(Page page, string url, string accept)
        {
            return Http.Send(new HttpRequest { Url = url, Accept = accept, Referrer = page.Url, PageUrl = page.TopUrl });
        }

        // ---- answering the page ----

        /// <summary>Answers one request of the page view. Never throws.</summary>
        public LocalResponse Handle(string path)
        {
            try { return Route(path) ?? new LocalResponse { Status = 404 }; }
            catch (Exception e)
            {
                Platform.Log("Anfrage " + (path.Length > 120 ? path.Substring(0, 120) : path) + ": " + e.GetType().Name + " " + e.Message);
                return new LocalResponse { Status = 502 };
            }
        }

        LocalResponse Route(string path)
        {
            int cut = path.IndexOfAny(new[] { '?', '#' });
            string query = cut < 0 ? "" : path.Substring(cut);
            var p = (cut < 0 ? path : path.Substring(0, cut)).TrimStart('/').Split('/');
            if (p[0] == "a" && p.Length == 3)
            {
                if (p[2] == "probe.txt") { var h = Probed; if (h != null) h(p[1]); return LocalResponse.Text("ok", "text/plain"); }
                return Asset(p[2]);
            }
            Page page;
            lock (pages) if (!pages.TryGetValue(p[0], out page)) page = null;
            if (page == null || p.Length < 3) return null;
            switch (p[1])
            {
                case "d": page.Delivered = true; return p[2] == "index.html" ? LocalResponse.Text(page.Html, "text/html") : null;
                case "c": return LocalResponse.Text(page.Style(page.Unmap(p[2])), "text/css");
                case "n": return LocalResponse.Text(page.InlineStyle(int.Parse(p[2])), "text/css");
                case "j":
                    string inline = page.InlineScript(int.Parse(p[2]));
                    return LocalResponse.Text(Announce(Compile(inline, page.Url, false), inline, "/j/" + p[2] + "/"), "application/javascript");
                case "s": return Script(page, page.Unmap(p[2]), false);
                case "m": return Script(page, page.Unmap(p[2]), true);
                case "f": return Frame(page, page.Unmap(p[2]));
                case "i": case "w": case "r": return Resource(page, page.Unmap(p[2]), p[1]);
                case "x": return page.Bridge.Handle(p, query);
                default: return null;
            }
        }

        LocalResponse Asset(string name)
        {
            var data = Platform.ReadAsset(name);
            return data == null ? null : new LocalResponse { Body = data, ContentType = (name.EndsWith(".css") ? "text/css" : name.EndsWith(".html") ? "text/html" : "application/javascript") + "; charset=utf-8" };
        }

        LocalResponse Script(Page page, string url, bool module)
        {
            if (url == null) return null;
            string source;
            if (module && url.IndexOf("#inline", StringComparison.Ordinal) >= 0) source = page.InlineModule(url);
            else
            {
                if (page.Blocks(url, ResourceKind.Script)) return LocalResponse.Text("", "application/javascript");
                var response = Fetch(page, url, "*/*");
                if (!response.Ok) return LocalResponse.Text("throw new Error(\"HTTP " + response.Status + "\")", "application/javascript");
                source = response.Text();
                if (module && response.ContentType.Contains("json")) source = "export default " + source;
            }
            string code = Compile(source, url, module);
            return LocalResponse.Text(module ? "__lo.define(" + Json.Text(url) + ",function(System){" + code + "\n});" : Announce(code, source, page.Map("s", url)), "application/javascript");
        }

        /// <summary>The old engine does not know document.currentScript, so scripts that ask for it say who they are.</summary>
        static string Announce(string code, string source, string path)
        {
            if (source.IndexOf("currentScript", StringComparison.Ordinal) < 0) return code;
            string strict = code.StartsWith("\"use strict\";") || code.StartsWith("'use strict';") ? code.Substring(0, 13) : "";
            return strict + "window.__lo&&__lo.run&&__lo.run(" + Json.Text(path) + ");" + code.Substring(strict.Length) + "\n;window.__lo&&__lo.run&&__lo.run();";
        }

        /// <summary>Turns modern JavaScript into the dialect that Internet Explorer 11 understands.</summary>
        public static string Translate(string source, bool module)
        {
            return Lotse.Core.Script.Lowering.Compile(source, module);
        }

        internal string Compile(string source, string url, bool module)
        {
            string key = DiskStore.Hash(CompilerVersion + (module ? "m" : "s") + source);
            var stored = Scripts.Get(key);
            if (stored != null) return Encoding.UTF8.GetString(stored, 0, stored.Length);
            string result;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            try { result = Translate(source, module); }
            catch (Exception e)
            {
                System.Threading.Interlocked.Increment(ref NotTranslated);
                Platform.Log("Übersetzen von " + url + ": " + e.Message);
                return source;
            }
            System.Threading.Interlocked.Increment(ref Translated);
            System.Threading.Interlocked.Add(ref TranslationTime, watch.ElapsedMilliseconds);
            // The old engine is slow enough without looking for tiny scripts on the disk.
            if (source.Length < 2000) return result;
            Scripts.Put(key, Encoding.UTF8.GetBytes(result));
            return result;
        }

        LocalResponse Frame(Page parent, string url)
        {
            if (url == null || parent.Blocks(url, ResourceKind.Frame)) return LocalResponse.Text("", "text/html");
            var response = Fetch(parent, url, "text/html,*/*;q=0.8");
            string options = (response["X-Frame-Options"] ?? "").ToLowerInvariant();
            if (options == "deny" || (options == "sameorigin" && Urls.Origin(url) != Urls.Origin(parent.TopUrl))) return LocalResponse.Text("", "text/html");
            var page = NewPage(parent.Mode);
            page.Url = response.Url;
            page.TopUrl = parent.TopUrl;
            lock (parent.frames) parent.frames.Add(page);
            Fill(page, response);
            return LocalResponse.Text(page.Html, "text/html");
        }

        /// <summary>Converted fonts of the last pages.</summary>
        readonly Dictionary<string, byte[]> Fonts = new Dictionary<string, byte[]>();

        LocalResponse Resource(Page page, string url, string kind)
        {
            if (url == null || page.Blocks(url, kind == "i" ? ResourceKind.Image : kind == "w" ? ResourceKind.Font : ResourceKind.Other)) return null;
            var response = Fetch(page, url, kind == "i" ? "image/png,image/jpeg,image/gif,image/svg+xml,*/*;q=0.5" : "*/*");
            if (!response.Ok) return new LocalResponse { Status = response.Status };
            var body = response.Body;
            string type = response["Content-Type"] ?? "application/octet-stream";
            if (kind == "i")
            {
                bool webp = body.Length > 12 && body[0] == 'R' && body[1] == 'I' && body[8] == 'W' && body[9] == 'E';
                bool avif = body.Length > 12 && body[4] == 'f' && body[5] == 't' && body[6] == 'y' && body[7] == 'p';
                if (webp || avif)
                {
                    var picture = webp ? WebP.ToPng(body) : null;
                    if (picture == null) { Platform.Log("Bildformat nicht unterstützt: " + url); return new LocalResponse { Status = 415 }; }
                    return new LocalResponse { Body = picture, ContentType = "image/png" };
                }
            }
            if (kind == "w" && Woff2.Is(body))
            {
                byte[] font;
                lock (Fonts) if (!Fonts.TryGetValue(url, out font)) { font = Woff2.ToFont(body, () => Platform.ReadAsset("brotli.bin")); if (Fonts.Count > 20) Fonts.Clear(); Fonts[url] = font; }
                if (font == null) { Platform.Log("Schrift nicht umwandelbar: " + url); return new LocalResponse { Status = 415 }; }
                return new LocalResponse { Body = font, ContentType = "font/ttf" };
            }
            return new LocalResponse { Body = body, ContentType = type };
        }

        // ---- localStorage, kept per site by the app because all pages share one local address ----

        internal string ReadStorage(string url)
        {
            var data = Storage.Get(DiskStore.Hash(Urls.Origin(url)));
            return data == null ? "{}" : Encoding.UTF8.GetString(data, 0, data.Length);
        }

        internal void WriteStorage(string url, string json)
        {
            if (json.Length >= 2500000) return;
            Storage.Put(DiskStore.Hash(Urls.Origin(url)), Encoding.UTF8.GetBytes(json));
            Storage.Save(); // unlike a cache this cannot be loaded again
        }

        internal void RaiseNavigation(Page page, string url, byte[] body, string type) { var h = NavigationRequested; if (h != null) h(page, url, body, type); }
        internal void RaiseAddress(Page page, string url, bool added) { page.Url = url; var h = AddressChanged; if (h != null) h(page, url, added); }

        public void Save() { Http.Cookies.Save(); Http.Cache.Save(); Scripts.Save(); }
    }

    /// <summary>
    /// Carries requests from the page's scripts to the app. The page view only offers plain downloads by address, so
    /// data travels in pieces inside the address and the answer comes back as text.
    /// </summary>
    class Bridge
    {
        readonly Engine engine;
        readonly Page page;
        readonly Dictionary<string, SortedDictionary<int, string>> partial = new Dictionary<string, SortedDictionary<int, string>>();

        public Bridge(Engine engine, Page page) { this.engine = engine; this.page = page; }

        /// <summary>Path: page / x / operation / request id / piece number / number of pieces / data / x.txt</summary>
        public LocalResponse Handle(string[] p, string query)
        {
            if (p.Length < 7) return null;
            string id = p[2] + p[3];
            int number = int.Parse(p[4]), count = int.Parse(p[5]);
            string all;
            lock (partial)
            {
                SortedDictionary<int, string> pieces;
                if (!partial.TryGetValue(id, out pieces)) partial[id] = pieces = new SortedDictionary<int, string>();
                pieces[number] = p[6];
                if (pieces.Count < count) return LocalResponse.Text("+", "text/plain");
                partial.Remove(id);
                all = string.Concat(pieces.Values);
            }
            string data = Urls.Decode(all);
            switch (p[2])
            {
                case "fetch": return Fetch(data);
                case "cookie": engine.Http.Cookies.Set(page.Url, data, false); return LocalResponse.Text(engine.Http.Cookies.ForScript(page.Url), "text/plain");
                case "store": engine.WriteStorage(page.Url, data); return LocalResponse.Text("", "text/plain");
                case "css": return LocalResponse.Text(page.DynamicStyle(data), "text/plain");
                case "js": return LocalResponse.Text(engine.Compile(data, page.Url, false), "text/plain");
                case "nav": engine.RaiseNavigation(page, data, null, null); return LocalResponse.Text("", "text/plain");
                case "push": case "replace": engine.RaiseAddress(page, data, p[2] == "push"); return LocalResponse.Text("", "text/plain");
                case "log": engine.Platform.Log("Seite: " + data); return LocalResponse.Text("", "text/plain");
                case "post":
                    var lines = data.Split(new[] { '\n' }, 3);
                    engine.RaiseNavigation(page, lines[0], Urls.FromBase64Url(lines[2]), lines[1]);
                    return LocalResponse.Text("", "text/plain");
                default: return null;
            }
        }

        // Request:  method \n address \n flags \n header lines ... \n \n body as base64
        // Answer:   status \n reason \n address \n encoding \n header lines ... \n \n body
        LocalResponse Fetch(string data)
        {
            int split = data.IndexOf("\n\n", StringComparison.Ordinal);
            var lines = data.Substring(0, split).Split('\n');
            string body = data.Substring(split + 2), url = lines[1], flags = lines[2];
            var request = new HttpRequest { Method = lines[0], Url = url, Referrer = page.Url, PageUrl = page.TopUrl, UseCache = !flags.Contains("n"), FollowRedirects = !flags.Contains("m") };
            if (page.Blocks(url, flags.Contains("p") ? ResourceKind.Ping : ResourceKind.Request)) return LocalResponse.Text("0\nblocked\n" + url + "\nt\n\n", "text/plain");
            bool cross = Urls.Origin(url) != Urls.Origin(page.Url), preflight = cross && request.Method != "GET" && request.Method != "HEAD" && request.Method != "POST";
            request.Credentials = !flags.Contains("o") && (!cross || flags.Contains("c"));
            for (int i = 3; i < lines.Length; i++)
            {
                int colon = lines[i].IndexOf(':');
                if (colon <= 0) continue;
                string name = lines[i].Substring(0, colon).Trim(), value = lines[i].Substring(colon + 1).Trim(), low = name.ToLowerInvariant();
                if (low == "accept") { request.Accept = value; continue; }
                if (low == "host" || low == "cookie" || low == "user-agent" || low == "referer" || low == "origin" || low == "content-length" || low == "connection" || low == "accept-encoding" || low == "accept-language" || low.StartsWith("sec-") || low.StartsWith("proxy-")) continue;
                if (cross && low != "content-language" && !(low == "content-type" && SimpleType(value))) preflight = true;
                request.Headers.Add(new KeyValuePair<string, string>(name, value));
            }
            string origin = Urls.Origin(page.Url);
            if (body != "" || flags.Contains("b")) request.Body = Urls.FromBase64Url(body);
            if (cross || (request.Method != "GET" && request.Method != "HEAD")) request.Headers.Add(new KeyValuePair<string, string>("Origin", origin));
            if (preflight && !Preflight(request, origin)) return Failed(url, "CORS");
            var response = engine.Http.Send(request);
            // The page must not read answers of other sites that did not agree to it.
            if (cross && !flags.Contains("q"))
            {
                string allow = (response["Access-Control-Allow-Origin"] ?? "").Trim();
                if (allow != origin && (allow != "*" || request.Credentials && flags.Contains("c"))) return Failed(url, "CORS");
            }
            var text = new StringBuilder();
            bool binary = flags.Contains("a");
            text.Append(response.Status).Append('\n').Append(response.Reason.Replace('\n', ' ')).Append('\n').Append(response.Url).Append('\n').Append(binary ? 'b' : 't');
            foreach (var h in response.Headers)
                if (!h.Key.StartsWith("Set-Cookie", StringComparison.OrdinalIgnoreCase)) text.Append('\n').Append(h.Key).Append(": ").Append(h.Value.Replace('\n', ' '));
            text.Append("\n\n");
            if (binary) text.Append(Convert.ToBase64String(response.Body)); else text.Append(response.Text());
            return LocalResponse.Text(text.ToString(), "text/plain");
        }

        static bool SimpleType(string value)
        {
            string type = value.Split(';')[0].Trim().ToLowerInvariant();
            return type == "text/plain" || type == "multipart/form-data" || type == "application/x-www-form-urlencoded";
        }

        LocalResponse Failed(string url, string reason)
        {
            engine.Platform.Log("Nicht erlaubt (" + reason + "): " + url);
            return LocalResponse.Text("0\n" + reason + "\n" + url + "\nt\n\n", "text/plain");
        }

        readonly HashSet<string> preflighted = new HashSet<string>();

        bool Preflight(HttpRequest request, string origin)
        {
            string names = string.Join(",", request.Headers.Where(h => h.Key != "Origin").Select(h => h.Key.ToLowerInvariant()).OrderBy(n => n));
            string key = request.Method + Urls.WithoutHash(request.Url).Split('?')[0] + names;
            lock (preflighted) if (preflighted.Contains(key)) return true;
            var ask = new HttpRequest { Method = "OPTIONS", Url = request.Url, Referrer = page.Url, PageUrl = page.TopUrl, UseCache = false, Credentials = false, FollowRedirects = false };
            ask.Headers.Add(new KeyValuePair<string, string>("Origin", origin));
            ask.Headers.Add(new KeyValuePair<string, string>("Access-Control-Request-Method", request.Method));
            if (names != "") ask.Headers.Add(new KeyValuePair<string, string>("Access-Control-Request-Headers", names));
            var answer = engine.Http.Send(ask);
            string allow = (answer["Access-Control-Allow-Origin"] ?? "").Trim();
            if (!answer.Ok || (allow != "*" && allow != origin)) return false;
            lock (preflighted) preflighted.Add(key);
            return true;
        }
    }
}
