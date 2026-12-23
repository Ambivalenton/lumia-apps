using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Lotse.Core;

static class Program
{
    static int failed, passed;
    static string root;

    static void Is(string name, object actual, object expected)
    {
        if (Equals(actual, expected)) { passed++; return; }
        failed++;
        Console.WriteLine("FAIL " + name + "\n  expected: " + expected + "\n  actual:   " + actual);
    }

    static void Has(string name, string actual, string part) { if (actual != null && actual.Contains(part)) { passed++; return; } failed++; Console.WriteLine("FAIL " + name + "\n  missing: " + part + "\n  in:      " + actual); }
    static void HasNot(string name, string actual, string part) { if (!actual.Contains(part)) { passed++; return; } failed++; Console.WriteLine("FAIL " + name + "\n  must not contain: " + part + "\n  in:      " + actual); }

    static int Main(string[] args)
    {
        root = args[0]; // apps/Lotse
        Addresses(); Css(); HtmlParts(); Cookies(); Ads(); Lite(); Pictures(); Http(); Pages(); InlineStyles(); Fonts(); Chats(); Searches(); Scripts();
        if (args.Contains("live")) Live();
        Console.WriteLine(passed + " passed, " + failed + " failed");
        return failed == 0 ? 0 : 1;
    }

    static TestPlatform Platform() { return new TestPlatform(Path.Combine(Path.GetTempPath(), "lotse-" + Guid.NewGuid().ToString("N")), Path.Combine(root, "Web/out")); }

    static void Addresses()
    {
        const string page = "https://example.org/a/b.html?x=1#top";
        Is("relative", Urls.Resolve(page, "c.html"), "https://example.org/a/c.html");
        Is("parent", Urls.Resolve(page, "../c"), "https://example.org/c");
        Is("root", Urls.Resolve(page, "/c"), "https://example.org/c");
        Is("protocol", Urls.Resolve(page, "//cdn.net/x"), "https://cdn.net/x");
        Is("query", Urls.Resolve(page, "?y=2"), "https://example.org/a/b.html?y=2");
        Is("site", Urls.Site("a.b.example.co.uk"), "example.co.uk");
        Is("typed host", Urls.FromInput("heise.de", "s?"), "https://heise.de/");
        Is("typed local", Urls.FromInput("192.168.1.5:2283", "s?"), "http://192.168.1.5:2283/");
        Is("typed search", Urls.FromInput("wetter morgen", "s?"), "s?wetter%20morgen");
        Is("typed word", Urls.FromInput("wetter", "s?"), "s?wetter");
        Is("base64", Urls.Decode(Urls.Encode("https://ä.de/?a=1&b")), "https://ä.de/?a=1&b");
    }

    static string Convert(string css, string prop = null)
    {
        var w = new CssRewriter(384, 640);
        return w.Write(w.Read(css, "https://e.org/s/a.css"), (u, p) => "M:" + u).Replace("\n", "");
    }

    static void Css()
    {
        Is("plain", Convert("a{color:red}"), "a{color:red;}");
        Is("var", Convert(":root{--c:red}a{color:var(--c)}"), "a{color:red;}");
        Is("var fallback", Convert("a{color:var(--c, blue)}"), "a{color:blue;}");
        Is("var nested", Convert(":root{--a:var(--b);--b:1px}a{margin:var(--a)}"), "a{margin:1px;}");
        Is("var missing", Convert("a{color:var(--c)}"), "");
        Is("var loop", Convert(":root{--a:var(--b);--b:var(--a)}a{margin:var(--a)}"), "");
        Has("var variant", Convert(".btn{color:var(--c)}.btn-red{--c:red}"), ".btn-red.btn{color:red;}");
        Is("mask", Convert("a{background-color:red;-webkit-mask-image:url(i.svg);mask-image:url(i.svg);mask-size:20px}").Replace("!important", ""), "a{background-color:red;background-color:transparent;background-image:url(\"M:https://e.org/s/i.svg\");background-size:20px;}");
        Is("mask fade", Convert("a{mask-image:linear-gradient(red,blue);color:red}"), "a{color:red;}");
        Is("not supported", Convert("@supports not (mask-image:none){a{color:red}}"), "a{color:red;}");
        Is("not known", Convert("@supports not (display:grid){a{color:red}}"), "");
        Is("no duration", Convert("a{animation-duration:0s}"), "a{animation-duration:1ms;}");
        Has("one row of areas", Convert("a{display:inline-grid;grid-template-areas:\"i t\";grid-template-columns:min-content 1fr}"), "a{display:inline-flex");
        Is("only WOFF2", Convert("@font-face{font-family:x;src:url(a.woff2) format('woff2')}"), "@font-face{font-family:x;src:url(\"M:https://e.org/s/a.woff2\") format(\"truetype\");}");
        Is("WOFF2 and WOFF", Convert("@font-face{src:local('x'),url(a.woff2)format('woff2'),url(a.woff)format('woff')}"), "@font-face{src:local('x'),url(\"M:https://e.org/s/a.woff\")format('woff');}");
        Is("drawing with quotes", Convert("a{background:url(\"data:image/svg+xml;utf8,<svg a=\\\"b\\\" c='#d'/>\") 0 0}b{margin:0}"), "a{background:url(\"data:image/svg+xml;charset=utf-8,%3Csvg%20a=%22b%22%20c='%23d'/%3E\") 0 0;}b{margin:0;}");
        Is("dark ignored", Convert(":root{--c:white}@media (prefers-color-scheme:dark){:root{--c:black}}a{color:var(--c)}"), "a{color:white;}");
        Is("nesting", Convert(".a{color:red;&:hover{color:blue}.b{margin:0}}"), ".a{color:red;}.a:hover{color:blue;}.a .b{margin:0;}");
        Is("layer", Convert("@layer base{a{color:red}}"), "a{color:red;}");
        Is("layer statement", Convert("@layer a,b;a{color:red}"), "a{color:red;}");
        Is("is", Convert(":is(h1,h2) b{margin:0}"), "h1 b,h2 b{margin:0;}");
        Is("where", Convert(".x:where(.y,.z){margin:0}"), ".x.y,.x.z{margin:0;}");
        Is("not list", Convert("a:not(.b,.c){margin:0}"), "a:not(.b):not(.c){margin:0;}");
        Is("unknown pseudo keeps rest", Convert("a:hover,a:focus-visible{margin:0}"), "a:hover{margin:0;}");
        Is("range", Convert("@media (width>=600px){a{margin:0}}"), "@media (min-width:600px){a{margin:0;}}");
        Is("range both", Convert("@media (400px<=width<=700px){a{margin:0}}"), "@media (min-width:400px) and (max-width:700px){a{margin:0;}}");
        Is("nested media", Convert(".a{@media (min-width:10px){margin:0}}"), "@media (min-width:10px){.a{margin:0;}}");
        Is("hex alpha", Convert("a{color:#ff000080}"), "a{color:rgba(255,0,0,0.502);}");
        Is("rgb spaces", Convert("a{color:rgb(1 2 3 / 50%)}"), "a{color:rgba(1,2,3,0.5);}");
        Is("oklch", Convert("a{color:oklch(1 0 0)}"), "a{color:rgb(255,255,255);}");
        Is("oklch red", Convert("a{color:oklch(62.8% .2577 29.23)}"), "a{color:rgb(255,0,0);}");
        Is("hsl", Convert("a{color:hsl(120deg 100% 25%)}"), "a{color:rgb(0,128,0);}");
        Is("mix", Convert("a{color:color-mix(in srgb,#fff 50%,transparent)}"), "a{color:rgba(255,255,255,0.5);}");
        Is("clamp", Convert("a{font-size:clamp(1rem,2vw,3rem)}"), "a{font-size:16px;}");
        Is("min percent", Convert("a{width:min(100%,600px)}"), "a{width:100%;}");
        Is("calc kept", Convert("a{width:calc(100% - 10px)}"), "a{width:calc(100% - 10px);}");
        Is("inset", Convert("a{inset:0 1px}"), "a{top:0;right:1px;bottom:0;left:1px;}");
        Is("logical", Convert("a{margin-inline:1px 2px}"), "a{margin-left:1px;margin-right:2px;}");
        Is("dvh", Convert("a{height:100dvh}"), "a{height:100vh;}");
        Is("flex gap", Convert("a{display:flex;gap:8px}"), "a{display:flex;}a>*+*{margin-left:8px}");
        Has("grid columns", Convert("a{display:grid;grid-template-columns:repeat(2,1fr);gap:10px}"), "a{display:flex;flex-wrap:wrap}a>*:nth-child(2n+1){flex:0 0 auto;width:calc(50% - 5.5px)");
        Is("calc in flex", Convert("a{flex:0 0 calc(50% - 1px)}"), "a{flex:0 0 auto;flex-basis:calc(50% - 1px);}");
        Is("text filled with a picture", Convert("a{background:linear-gradient(red,blue);-webkit-background-clip:text;color:transparent;margin:0}"), "a{margin:0;}");
        Is("urls", Convert("a{background:url(../i/x.png)}"), "a{background:url(\"M:https://e.org/i/x.png\");}");
        Is("data url", Convert("a{background:url(data:image/png;base64,AA==)}"), "a{background:url(\"data:image/png;base64,AA==\");}");
        Is("comment with brace", Convert("/* } */a{color:red}/* x"), "a{color:red;}");
        Is("string with brace", Convert("a:before{content:\"}\"}b{margin:0}"), "a:before{content:\"}\";}b{margin:0;}");
        Is("important", Convert(":root{--c:red}a{color:var(--c)!important}"), "a{color:red!important;}");
        Is("supports", Convert("@supports (display:grid){a{margin:0}}@supports not (display:grid){b{margin:0}}"), "a{margin:0;}");
        Is("tailwind escape", Convert(".md\\:flex{display:flex}"), ".md\\:flex{display:flex;}");
        Has("keyframes", Convert("@keyframes x{0%{opacity:0}to{opacity:1}}"), "@keyframes x{0%{opacity:0;}to{opacity:1;}}");
        Is("broken end", Convert("a{color:red"), "a{color:red;}");
        Is("placeholder", Convert("input::placeholder{color:red}"), "input:-ms-input-placeholder{color:red;}");
        Is("host hover unaffected", Convert("a:nth-child(2n+1)>b{margin:0}"), "a:nth-child(2n+1)>b{margin:0;}");
    }

    static void HtmlParts()
    {
        Is("unescape", Html.Unescape("a&amp;b&#228;&copy=1&auml;"), "a&bä&copy=1ä");
        var h = new Html("<a href=x>1</a><!-- <b> --><script>if(a<b)'</scr'</script><p class='q' hidden>");
        h.Next(); Is("attr", h.Tag["href"], "x");
        h.Next(); Is("closing", h.Tag.Closing, true);
        h.Next(); Is("comment skipped", h.Tag.Name, "script");
        Is("raw", h.RawContent(), "if(a<b)'</scr'");
        h.Next(); Is("after raw", h.Tag["class"], "q"); Is("empty attr", h.Tag["hidden"], "");
    }

    static void Cookies()
    {
        var jar = new CookieJar(Platform());
        jar.Set("https://www.a.de/x/y", "s=1; Path=/; HttpOnly", true);
        jar.Set("https://www.a.de/x/y", "d=2; Domain=a.de; Path=/", true);
        jar.Set("https://www.a.de/x/y", "p=3", true);
        jar.Set("https://www.a.de/", "bad=1; Domain=other.de", true);
        jar.Set("https://www.a.de/", "sec=1; Secure; Path=/", true);
        Is("cookies", jar.For("https://www.a.de/x/z"), "p=3; s=1; d=2; sec=1");
        Is("other host", jar.For("https://b.a.de/"), "d=2");
        Is("no secure on http", jar.For("http://www.a.de/"), "s=1; d=2");
        Is("script", jar.ForScript("https://www.a.de/"), "d=2; sec=1");
        jar.Set("https://www.a.de/", "s=x", false);
        Is("script cannot replace httponly", jar.For("https://www.a.de/"), "s=1; d=2; sec=1");
        jar.Set("https://www.a.de/", "d=; Domain=a.de; Path=/; Max-Age=0", true);
        Is("deleted", jar.For("https://b.a.de/"), "");
        jar.Set("https://www.a.de/", "e=1; Path=/; Expires=Wed, 21 Oct 2099 07:28:00 GMT", true);
        Has("expires", jar.For("https://www.a.de/"), "e=1");
    }

    static void Ads()
    {
        var a = new AdBlock();
        a.Add("! comment\n||ads.net^\n||track.com^$third-party\n/banner/*/ad.\n||cdn.org/lib$script,domain=news.de|~sport.news.de\n@@||ads.net/ok.js$script\n-advert-$image\n|https://start.\n##.ad-box\n##.x:has(.y)\nnews.de###promo\nnews.de#@#.ad-box\n");
        Func<string, ResourceKind, bool> b = (u, k) => a.Blocks(u, "https://www.news.de/page", k);
        Is("host", b("https://x.ads.net/a.js", ResourceKind.Script), true);
        Is("host in path", b("https://good.de/?u=ads.net/", ResourceKind.Script), false);
        Is("similar host", b("https://badads.net/a", ResourceKind.Script), false);
        Is("exception", b("https://ads.net/ok.js", ResourceKind.Script), false);
        Is("third", b("https://track.com/a", ResourceKind.Image), true);
        Is("not third", a.Blocks("https://track.com/a", "https://www.track.com/", ResourceKind.Image), false);
        Is("wildcard", b("https://g.de/banner/12/ad.png", ResourceKind.Image), true);
        Is("domain option", b("https://cdn.org/lib.js", ResourceKind.Script), true);
        Is("domain excluded", a.Blocks("https://cdn.org/lib.js", "https://sport.news.de/", ResourceKind.Script), false);
        Is("type option", b("https://g.de/x-advert-y.js", ResourceKind.Script), false);
        Is("type match", b("https://g.de/x-advert-y.png", ResourceKind.Image), true);
        Is("start", b("https://start.de/", ResourceKind.Image), true);
        Is("page itself", a.Blocks("https://ads.net/", "https://ads.net/", ResourceKind.Document), false);
        Is("hide", a.HidingCss("https://www.news.de/", new[] { ".ad-box" }), "#promo{display:none!important}\n");
        Is("hide generic", a.HidingCss("https://b.de/", new[] { ".ad-box" }), ".ad-box{display:none!important}\n");
    }

    /// <summary>Expected: the first 16 digits of SHA-256 over the pixels (BGRA) as decoded by libwebp.</summary>
    static void Pictures()
    {
        foreach (var sample in new[] { "lossy fb124b7c03e1d9fa", "alpha 656c9b4c84505c75", "lossless 8c99c2aae00d8d28", "palette f3d21b3af46e366d" })
        {
            var p = sample.Split(' ');
            int w, h;
            bool alpha;
            var data = File.ReadAllBytes(Path.Combine(root, "Tests/Unit/webp", p[0] + ".webp"));
            var pixels = WebP.Decode(data, out w, out h, out alpha);
            var bytes = new byte[pixels.Length * 4];
            Buffer.BlockCopy(pixels, 0, bytes, 0, bytes.Length);
            Is("WebP " + p[0], System.Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)).Substring(0, 16).ToLowerInvariant(), p[1]);
            // Broken files must end in null, not in an exception or an endless loop.
            var random = new Random(1);
            for (int i = 0; i < 300; i++) { var broken = (byte[])data.Clone(); for (int k = 0; k < 4; k++) broken[random.Next(12, broken.Length)] = (byte)random.Next(256); WebP.ToPng(broken); }
            WebP.ToPng(data.Take(data.Length / 2).ToArray());
            passed++;
        }
    }

    static void Lite()
    {
        var l = new LiteSites(File.ReadAllText(Path.Combine(root, "Assets/lite.txt")));
        Is("ddg", l.For("https://duckduckgo.com/?t=h&q=a+b&ia=web"), "https://html.duckduckgo.com/html/?kl=de-de&q=a+b");
        Is("wiki", l.For("https://de.m.wikipedia.org/wiki/Nokia"), "https://de.wikipedia.org/wiki/Nokia");
        Is("wiki done", l.For("https://de.wikipedia.org/wiki/Nokia"), null);
        var http = new Engine(Platform(), new RootStore()).Http;
        Is("own name", http.AgentFor("https://de.wikipedia.org/").Split('/')[0], "Lotse");
        Is("usual name", http.AgentFor("https://wikipedia.org.example.com/").Split('/')[0], "Mozilla");
        Is("search google", SearchEngine.Of("https://www.google.de/search?q=a%20b&sei=x").Id + SearchEngine.Query("https://www.google.de/search?q=a%20b&sei=x"), "googlea%20b");
        string sorry = "https://www.google.com/sorry/index?continue=https://www.google.de/search%3Fq%3Dwindows%2Bphone%26sei%3Dx&q=Egs";
        Is("search refused", SearchEngine.Refused(sorry) + SearchEngine.Query(sorry), "Truewindows+phone");
        Is("search other", SearchEngine.Of("https://de.search.yahoo.com/search?p=x").Id, "yahoo");
        Is("no search", SearchEngine.Of("https://www.google.de/maps?q=x") ?? SearchEngine.Of("https://example.com/?q=x"), null);
        Is("key", SearchEngine.FromOutside("lotse:suche"), "");
        Is("key words", SearchEngine.FromOutside("lotse:suche?q=a+b%26c"), "a%20b%26c");
        Is("key app", SearchEngine.FromOutside("app://{5e1d0f0a-6c0b-4b57-9f0e-1c7f6a0c2b11}/App?aktion=suche&amp;q="), "");
        Is("key app words", SearchEngine.FromOutside("?aktion=suche&q=nokia%20lumia"), "nokia%20lumia");
        Is("key bare", SearchEngine.FromOutside("aktion=suche&q=x"), "x");
        Is("key odd", SearchEngine.FromOutside("aktion=suche&q=100%"), "100%25");
        Is("key placeholder", SearchEngine.FromOutside("aktion=suche&q={searchTerms}"), "");
        Is("key other", SearchEngine.FromOutside("aktion=anders&q=x"), null);
        foreach (var e in SearchEngine.All) Is("search " + e.Id, SearchEngine.Of(e.Prefix + "x%26y").Id + SearchEngine.Query(e.Prefix + "x%26y"), e.Id + "x%26y");
        Is("reddit", l.For("https://www.reddit.com/r/windowsphone/"), "https://old.reddit.com/r/windowsphone/");
        Is("none", l.For("https://heise.de/"), null);
    }

    static byte[] Zip(string text) { var m = new MemoryStream(); using (var g = new GZipStream(m, CompressionMode.Compress)) g.Write(Encoding.UTF8.GetBytes(text)); return m.ToArray(); }

    /// <summary>A tiny server that answers with exact bytes, so that framing can be tested.</summary>
    static int Serve(Func<string, byte[]> answer)
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        new Thread(() =>
        {
            while (true)
            {
                var client = listener.AcceptTcpClient();
                Task.Run(() =>
                {
                    using (client)
                    {
                        var s = client.GetStream();
                        while (true)
                        {
                            string head = "";
                            while (!head.EndsWith("\r\n\r\n")) { int b; try { b = s.ReadByte(); } catch (IOException) { return; } if (b < 0) return; head += (char)b; }
                            var m = System.Text.RegularExpressions.Regex.Match(head, "Content-Length: (\\d+)");
                            if (m.Success) { var body = new byte[int.Parse(m.Groups[1].Value)]; int n = 0; while (n < body.Length) n += s.Read(body, n, body.Length - n); head += Encoding.Latin1.GetString(body); }
                            var data = answer(head);
                            if (data == null) return;
                            s.Write(data, 0, data.Length);
                            if (Encoding.Latin1.GetString(data).Contains("Connection: close")) return;
                        }
                    }
                });
            }
        }) { IsBackground = true }.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    static byte[] Reply(string head, byte[] body) { return Encoding.Latin1.GetBytes(head).Concat(body).ToArray(); }
    static byte[] Page(string body, string extra = "") { var b = Encoding.UTF8.GetBytes(body); return Reply("HTTP/1.1 200 OK\r\nContent-Type: text/html; charset=utf-8\r\n" + extra + "Content-Length: " + b.Length + "\r\n\r\n", b); }

    static void Http()
    {
        int hits = 0;
        string seen = "";
        int port = Serve(head =>
        {
            seen = head;
            string path = head.Split(' ')[1];
            if (path == "/chunked") return Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nTransfer-Encoding: chunked\r\n\r\n4;x=y\r\nabcd\r\n3\r\nefg\r\n0\r\nT: 1\r\n\r\n");
            if (path == "/gzip") { var z = Zip("hällo"); return Reply("HTTP/1.1 200 OK\r\nContent-Encoding: gzip\r\nContent-Length: " + z.Length + "\r\n\r\n", z); }
            if (path == "/close") return Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nConnection: close\r\n\r\nuntil the end");
            if (path == "/go") return Encoding.ASCII.GetBytes("HTTP/1.1 302 Found\r\nLocation: /chunked\r\nSet-Cookie: r=1; Path=/\r\nContent-Length: 0\r\n\r\n");
            if (path == "/loop") return Encoding.ASCII.GetBytes("HTTP/1.1 302 Found\r\nLocation: /loop\r\nContent-Length: 0\r\n\r\n");
            if (path == "/cached") { hits++; return head.Contains("If-None-Match: \"v\"") ? Encoding.ASCII.GetBytes("HTTP/1.1 304 Not Modified\r\nETag: \"v\"\r\n\r\n") : Page("body", "ETag: \"v\"\r\nCache-Control: no-cache\r\n"); }
            if (path == "/fresh") { hits++; return Page("fresh", "Cache-Control: max-age=60\r\n"); }
            if (path == "/short") return Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Length: 50\r\nConnection: close\r\n\r\nabc");
            if (path == "/file") return Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: application/x-silverlight-app\r\nContent-Disposition: attachment; filename=\"a/b.xap\"\r\nContent-Length: 3\r\n\r\nPK!");
            return Page("ok " + path);
        });
        string u = "http://127.0.0.1:" + port;
        var engine = new Engine(Platform(), new RootStore());
        var http = engine.Http;
        Func<string, HttpResponse> get = p => http.Send(new HttpRequest { Url = u + p });
        Is("chunked", get("/chunked").Text(), "abcdefg");
        Is("keep alive after chunked", get("/x").Text(), "ok /x");
        Is("gzip", get("/gzip").Text(), "hällo");
        Is("until close", get("/close").Text(), "until the end");
        var redirected = get("/go");
        Is("redirect", redirected.Text() + redirected.Url, "abcdefg" + u + "/chunked");
        Has("cookie after redirect", seen, "Cookie: r=1");
        try { get("/loop"); Is("loop", "no error", "error"); } catch (IOException) { passed++; }
        try { get("/short"); Is("short", "no error", "error"); } catch (IOException) { passed++; }
        Is("etag", get("/cached").Text() + get("/cached").Text() + hits, "bodybody2");
        hits = 0;
        Is("fresh", get("/fresh").Text() + get("/fresh").FromCache + hits, "freshTrue1");
        http.Send(new HttpRequest { Url = u + "/post", Method = "POST", Body = Encoding.UTF8.GetBytes("a=1") });
        Has("post", seen, "Content-Length: 3\r\n\r\na=1");
        var parallel = Enumerable.Range(0, 40).Select(i => Task.Run(() => get("/n" + i).Text() == "ok /n" + i)).ToArray();
        Is("parallel", parallel.All(t => t.Result), true);
        var file = engine.Load(u + "/file", PageMode.Modern, null, null, null, false);
        Is("download", file.DownloadName, "a_b.xap");
        var sink = new MemoryStream();
        http.Send(new HttpRequest { Url = u + "/file", Sink = sink });
        Is("sink", Encoding.ASCII.GetString(sink.ToArray()), "PK!");
    }

    static string Body(Engine e, string path) { var r = e.Handle(path); return r.Status == 200 ? Encoding.UTF8.GetString(r.Body) : "status " + r.Status; }

    static void Pages()
    {
        string posted = null;
        int port = Serve(head =>
        {
            string path = head.Split(' ')[1];
            if (path == "/style.css") return Page(":root{--c:green}@import url(more.css);");
            if (path == "/app.js") return Page("location.href;var x=window.location.search;a.location.b;");
            if (path == "/feed") return Reply("HTTP/1.1 200 OK\r\nContent-Type: application/xml\r\nConnection: close\r\n\r\n", Encoding.UTF8.GetBytes("<?xml version=\"1.0\"?><rss><channel><title>Nachrichten &amp; mehr</title><item><title>Erste &amp;lt;b&amp;gt;</title><link>https://e.org/1</link><description><![CDATA[<p>Kurz <b>gesagt</b></p>]]></description></item></channel></rss>"));
            if (path == "/api") { posted = head; return Page("{\"a\":1}"); }
            return Page("<!DOCTYPE html><html><head><title>T &amp; U</title><base href='/sub/'><meta http-equiv=Content-Security-Policy content=\"default-src 'none'\">" +
                "<link rel=stylesheet href=/style.css><style>b{color:var(--c)}</style><script src=/app.js></script><script type=module src=/m.js></script></head>" +
                "<body class='ad x'><a href=p.html target=_blank>l</a><img src=a.png srcset='s.png 300w, m.png 700w, l.png 2000w' loading=lazy><form method=post><input name=q></form>" +
                "<noscript><p>ohne</p></noscript><iframe src=https://other.org/f></iframe><script>var y = 1;</script></body></html>");
        });
        string u = "http://127.0.0.1:" + port;
        var engine = new Engine(Platform(), new RootStore());
        engine.Ads.Add("##.ad\n");
        var page = engine.Load(u + "/dir/page?x=1", PageMode.Modern, null, null, null, false).Page;
        Is("title", page.Title, "T & U");
        Has("link absolute", page.Html, "<a href=\"" + u + "/sub/p.html\">");
        HasNot("csp gone", page.Html, "Security-Policy");
        Has("srcset choice", page.Html, Urls.Encode(u + "/sub/m.png"));
        Has("hide", page.Html, ".ad{display:none!important}");
        Has("sandbox", page.Html, "allow-scripts allow-forms");
        Is("style variable across sheets", Body(engine, "/" + page.Id() + "/n/0/x.css").Trim(), "b{color:green;}");
        string js = Body(engine, page.Map("s", u + "/app.js"));
        Is("location", js.Replace("\n", ""), "__lo.location.href;var x=__lo.of(window).search;__lo.of(a).b;");
        string request = Urls.Encode("POST\n" + u + "/api\nb\nContent-Type: application/json\n\n" + Urls.Encode("{}"));
        string half = request.Substring(0, 10), rest = request.Substring(10);
        Is("bridge first", Body(engine, "/" + page.Id() + "/x/fetch/7/1/2/" + rest + "/x.txt"), "+");
        Has("bridge second", Body(engine, "/" + page.Id() + "/x/fetch/7/0/2/" + half + "/x.txt"), "\n\n{\"a\":1}");
        Has("bridge body", posted, "\r\n\r\n{}");
        Is("wrong page", Body(engine, "/pX/d/index.html"), "status 404");
        var feed = engine.Load(u + "/feed", PageMode.Modern, null, null, null, false).Page;
        Is("feed title", feed.Title, "Nachrichten & mehr");
        Has("feed item", feed.Html, "<a href=\"https://e.org/1\"><small></small><b>Erste &lt;b&gt;</b><p>Kurz gesagt</p></a>");
        var fast = engine.Load(u + "/dir/page", PageMode.Fast, null, null, null, false).Page;
        Has("noscript shown", fast.Html, "<p>ohne</p>");
        HasNot("no scripts", fast.Html, "app.js");
    }

    static void Fonts()
    {
        var words = File.ReadAllBytes(Path.Combine(root, "Web/out/brotli.bin"));
        var font = Woff2.ToFont(File.ReadAllBytes(Path.Combine(root, "Tests/Trident/page/font.woff2")), () => words);
        Is("WOFF2 as TrueType", font == null ? "null" : font.Length + " " + BitConverter.ToString(font, 0, 4), "66800 00-01-00-00");
        Is("broken WOFF2", Woff2.ToFont(File.ReadAllBytes(Path.Combine(root, "Tests/Trident/page/font.woff2")).Take(3000).ToArray(), () => words) == null ? "null" : "font", "null");
    }

    static void InlineStyles()
    {
        var css = new CssRewriter(384, 640);
        css.Read(":root{--none:0}.a{--s:9px;padding:var(--s);color:red}.b .a:hover{margin:var(--s)}div.a.c{border-width:var(--s)}.d{top:var(--s)}", "http://x/");
        Is("variable in a style attribute", css.Inline("--s:var(--none);left:1px", "http://x/", (u, t) => u, "div", "x a c"), "padding:0;border-width:0;left:1px;");
        Is("style attribute wins", css.Inline("--s:2px;padding:1px", "http://x/", (u, t) => u, "p", "a c"), "padding:1px;");
    }

    static void Chats()
    {
        string asked = "", sent = "";
        int port = Serve(head =>
        {
            asked = head;
            string path = head.Split(' ')[1];
            if (path == "/models?limit=100") return Page("{\"data\":[{\"id\":\"claude-x\"},{\"id\":\"embed-y\"}]}");
            if (path == "/free/models") return Page("{\"data\":[{\"id\":\"models/new-x\"},{\"id\":\"models/new-y\"}]}");
            if (head.Contains("bad")) return Reply("HTTP/1.1 401 No\r\nConnection: close\r\n\r\n", Encoding.UTF8.GetBytes("{\"error\":{\"message\":\"invalid x-api-key\"}}"));
            string events = path == "/messages"
                ? "event: message_start\ndata: {\"type\":\"message_start\",\"message\":{\"id\":\"m\"}}\n\nevent: ping\ndata: {\"type\": \"ping\"}\n\ndata: {\"type\":\"content_block_delta\",\"index\":0,\"delta\":{\"type\":\"thinking_delta\",\"thinking\":\"hm\"}}\n\ndata: {\"type\":\"content_block_delta\",\"index\":1,\"delta\":{\"type\":\"text_delta\",\"text\":\"Grü\\u00df \"}}\n\ndata: {\"type\":\"content_block_delta\",\"index\":1,\"delta\":{\"type\":\"text_delta\",\"text\":\"dich\"}}\n\ndata: {\"type\":\"message_delta\",\"delta\":{\"stop_reason\":\"end_turn\"}}\n\n"
                : "data: {\"choices\":[{\"delta\":{\"role\":\"assistant\",\"content\":\"\"},\"finish_reason\":null}]}\n\ndata: {\"choices\":[{\"delta\":{\"content\":\"Hallo\"}}]}\n\ndata: {\"choices\":[{\"delta\":{},\"finish_reason\":\"length\"}]}\n\ndata: [DONE]\n\n";
            return Reply("HTTP/1.1 200 OK\r\nContent-Type: text/event-stream\r\nConnection: close\r\n\r\n", Encoding.UTF8.GetBytes(events));
        });
        var http = new Engine(Platform(), new RootStore()).Http;
        var talk = new List<ChatMessage> { new ChatMessage { FromUser = true, Text = "Hi \"du\"" } };
        var claude = new ChatService { Name = "Claude", Anthropic = true, Root = "http://127.0.0.1:" + port };
        Is("chat claude", claude.Ask(http, "k1", "claude-opus-5-6", talk, p => sent += p + "|", null), "Grüß dich");
        Is("chat pieces", sent, "Grüß |dich|");
        Has("chat key", asked, "x-api-key: k1\r\nanthropic-version: 2026-10-21");
        Is("chat body", JsonValue.Parse(claude.Body("claude-opus-5-6", talk))["messages"][0]["content"].Text, "Hi \"du\"");
        Is("chat models", string.Join(",", claude.Models(http, "k")), "claude-x");
        var other = new ChatService { Name = "Andere", Root = "http://127.0.0.1:" + port };
        Is("chat openai", other.Ask(http, "k2", "g", talk, null, null), "Hallo\n\n[Die Antwort war zu lang und ist hier abgeschnitten.]");
        Has("chat bearer", asked, "Authorization: Bearer k2");
        Is("chat free models first", string.Join(",", new ChatService { Name = "G", Prefer = "y", Root = "http://127.0.0.1:" + port + "/free" }.Models(http, "k")), "new-y,new-x");
        try { other.Ask(http, "bad", "g", talk, null, null); Is("chat error", "none", "error"); }
        catch (IOException e) { Is("chat error", e.Message, "Der Schlüssel wird nicht angenommen. invalid x-api-key"); }
        try { ChatService.Fire(http, "https://evil.example/", "t", "x"); Is("order address", "sent", "refused"); }
        catch (IOException) { passed++; }
        foreach (var bad in new[] { "", "{", "[1,]", "{\"a\" 1}", "\"x", "\"\\u12\"", "1 2" }) try { JsonValue.Parse(bad); Is("bad JSON " + bad, "accepted", "refused"); } catch (FormatException) { passed++; }
    }

    static void Searches()
    {
        string log = "", body;
        int port = Serve(head =>
        {
            string path = head.Split(' ')[1];
            log += path.Split('?')[0] + " ";
            if (path.StartsWith("/down")) return Reply("HTTP/1.1 503 No\r\nConnection: close\r\n\r\n", new byte[0]);
            if (path.StartsWith("/words")) return Page("[\"" + path.Split('=')[1] + "\",[\"lumia 1020\",\"Lumia\",\"lumia \\u00e4\",\"lumia 1020\"],[],{\"x\":1}]");
            if (path.Contains("gemini-3.8") && !head.Contains("key: free")) return Reply("HTTP/1.1 429 No\r\nConnection: close\r\n\r\n", Encoding.UTF8.GetBytes("{\"error\":{\"message\":\"quota\"}}"));
            if (head.Contains("key: bad")) return Reply("HTTP/1.1 400 No\r\nConnection: close\r\n\r\n", Encoding.UTF8.GetBytes("{\"error\":{\"message\":\"API key not valid\"}}"));
            if (head.Contains("key: free") && ++calls <= 3) return Reply("HTTP/1.1 429 No\r\nConnection: close\r\n\r\n", Encoding.UTF8.GetBytes("{\"error\":{\"message\":\"quota\"}}"));
            string ground = head.Contains("key: free") ? "" : ",\"groundingMetadata\":{\"webSearchQueries\":[\"q\"],\"searchEntryPoint\":{\"renderedContent\":\"<a>x</a>\"},\"groundingChunks\":[{\"web\":{\"uri\":\"https://e.org/1\",\"title\":\"e.org\"}},{\"web\":{\"uri\":\"https://e.org/1\"}},{\"web\":{\"uri\":\"javascript:x\"}}]}";
            return Reply("HTTP/1.1 200 OK\r\nContent-Type: text/event-stream\r\nConnection: close\r\n\r\n", Encoding.UTF8.GetBytes(
                "data: {\"candidates\":[{\"content\":{\"parts\":[{\"text\":\"hm\",\"thought\":true},{\"text\":\"41 \"}]}}]}\r\n\r\ndata: {\"candidates\":[{\"content\":{\"parts\":[{\"text\":\"Megapixel\"}]},\"finishReason\":\"STOP\"" + ground + "}]}\r\n\r\n"));
        });
        string root = "http://127.0.0.1:" + port;
        var http = new Engine(Platform(), new RootStore()).Http;
        Is("suggestions", string.Join("|", Suggest.For(http, "lumia", () => false, new[] { root + "/down?q=", root + "/words?q=" })), "lumia 1020|lumia ä");
        Is("no suggestions", Suggest.For(http, "lumia", () => false, new[] { root + "/down?q=" }).Count, 0);
        log = "";
        string model = null, sofar = "";
        var a = Answer.Ask(http, "paid", "Wie viel?", null, m => model = m, t => sofar += t + "|", root + "/");
        Is("answer", a.Text + a.Searched + model, "41 MegapixelTruegemini-2.5-flash");
        Is("answer pieces", sofar, "41 |41 Megapixel|");
        Is("answer sources", string.Join(",", a.Sources.Select(s => s.Title + " " + s.Url)) + a.SearchLinks, "e.org https://e.org/1<a>x</a>");
        Is("answer order", log, "/gemini-3.8-flash:streamGenerateContent /gemini-2.5-flash:streamGenerateContent ");
        log = "";
        Answer.Ask(http, "paid", "x", model, m => { }, t => { }, root + "/");
        Is("answer known model first", log, "/gemini-2.5-flash:streamGenerateContent ");
        model = null;
        a = Answer.Ask(http, "free", "x", null, m => model = m, t => { }, root + "/");
        Is("answer from memory", a.Text + a.Searched + model, "41 MegapixelFalse");
        try { Answer.Ask(http, "bad", "x", "gemini-2.5-flash", m => { }, t => { }, root + "/"); Is("answer error", "none", "error"); }
        catch (IOException e) { Has("answer error", e.Message, "API key not valid"); }
        body = Answer.Body("a \"b\"", true);
        Is("answer body", JsonValue.Parse(body)["contents"][0]["parts"][0]["text"].Text + JsonValue.Parse(body)["tools"].Items.Count + JsonValue.Parse(Answer.Body("x", false))["tools"].Items.Count, "a \"b\"10");
    }

    static int calls;

    static string Id(this Page p) { return p.LocalPath.Split('/')[1]; }
    static string Map(this Page p, string kind, string url) { return "/" + p.Id() + "/" + kind + "/" + Urls.Encode(url) + "/x.js"; }

    /// <summary>Translates samples and lets Node compare what they do with what the originals do.</summary>
    static void Scripts()
    {
        string folder = Path.Combine(Path.GetTempPath(), "lotse-scripts-" + Process.GetCurrentProcess().Id);
        Directory.CreateDirectory(folder);
        Node("script-test.js", "write", folder);
        foreach (var file in Directory.GetFiles(folder))
            try { File.WriteAllText(file, Engine.Translate(File.ReadAllText(file), file.EndsWith(".mjs"))); }
            catch (Exception e) { Is("translate " + Path.GetFileName(file), e.Message, "no error"); }
        if (Node("script-test.js", "check", folder)) passed++; else failed++;
        if (Node("language-test.js")) passed++; else failed++;
        if (Node("proxy-test.js")) passed++; else failed++;
        Directory.Delete(folder, true);
        Is("old scripts stay", Engine.Translate("var a = 1; // x", false), "var a = 1; // x");
        Is("location", Engine.Translate("a.b=location.href+window.location.host;location='x';top.location=y", false).Replace("\n", ""), "a.b=__lo.location.href+__lo.of(window).host;__lo.location.href='x';__lo.go(top,y);");
        Is("location of its own", Engine.Translate("function f(location){return location.x}", false).Replace("\n", ""), "function f(location){return location.x;}");
        var deep = new string('(', 5000) + "1" + new string(')', 5000);
        try { Engine.Translate(deep, false); Is("deep script", "read", "refused"); } catch (Exception) { passed++; }
        string big = File.ReadAllText(Path.Combine(root, "Web/node_modules/terser/dist/bundle.min.js"));
        var watch = Stopwatch.StartNew();
        Engine.Translate(big, false);
        Console.WriteLine("translated " + big.Length / 1024 + " KB in " + watch.ElapsedMilliseconds + " ms");
    }

    static bool Node(params string[] args)
    {
        args[0] = Path.Combine(root, "Tests/Unit", args[0]);
        var p = Process.Start(new ProcessStartInfo("node", string.Join(" ", args.Select(a => "\"" + a + "\""))) { RedirectStandardOutput = true });
        Console.Write(p.StandardOutput.ReadToEnd());
        p.WaitForExit();
        return p.ExitCode == 0;
    }

    static void Live()
    {
        var platform = Platform();
        string proxy = Environment.GetEnvironmentVariable("HTTPS_PROXY");
        if (!string.IsNullOrEmpty(proxy)) platform.Proxy = proxy.Replace("http://", "").TrimEnd('/');
        var roots = new RootStore();
        roots.AddPem(File.ReadAllText(Environment.GetEnvironmentVariable("SSL_CERT_FILE") ?? "/etc/ssl/certs/ca-certificates.crt"));
        var http = new Engine(platform, roots).Http;
        foreach (var url in new[] { "https://raw.githubusercontent.com/github/gitignore/main/README.md", "https://pypi.org/simple/six/", "https://registry.npmjs.org/tslib" })
        {
            var t = Stopwatch.StartNew();
            var r = http.Send(new HttpRequest { Url = url });
            Is("live " + url, r.Status, 200);
            Console.WriteLine(url + " " + r.Body.Length + " bytes " + t.ElapsedMilliseconds + " ms");
        }
        try { new Engine(platform, new RootStore()).Http.Send(new HttpRequest { Url = "https://pypi.org/" }); Is("untrusted", "accepted", "refused"); }
        catch (IOException) { passed++; }
    }
}
