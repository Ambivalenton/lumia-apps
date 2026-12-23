using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Lotse.Core;
using Microsoft.Win32;

/// <summary>
/// Runs the browser core with the Internet Explorer 11 engine of Windows, the desktop sibling of the engine in the
/// phone. Usage: Trident.exe [apps/Lotse] [output folder] [features | probe | name=address ...]
/// </summary>
static class Program
{
    static TcpListener listener;
    static Engine engine;
    static TestPlatform platform;
    static WebBrowser view;
    static string root, output, local;
    static bool completed;
    static readonly Queue<string> served = new Queue<string>();
    static string doing = "start";
    static readonly List<string> navigations = new List<string>();

    [STAThread]
    static int Main(string[] args)
    {
        // Without this, Windows shows a dialog that nobody can close.
        AppDomain.CurrentDomain.UnhandledException += (o, e) => { Console.WriteLine("CRASH " + e.ExceptionObject); Environment.Exit(3); };
        Application.ThreadException += (o, e) => { Console.WriteLine("CRASH " + e.Exception); Environment.Exit(3); };
        new Thread(() =>
        {
            // A page whose script never ends cannot be stopped from outside, so one site too many ends the run.
            started = Environment.TickCount;
            while (Environment.TickCount - started < 120000) Thread.Sleep(500);
            Console.WriteLine("Out of time while: " + doing);
            lock (served) foreach (var path in served) Console.WriteLine("    last " + path);
            Dump();
            if (platform != null) lock (platform.Messages) Console.WriteLine(string.Join("\n", platform.Messages.Take(40)));
            Environment.Exit(4);
        }) { IsBackground = true }.Start();
        root = Path.GetFullPath(args[0]);
        output = Path.GetFullPath(args[1]);
        Directory.CreateDirectory(output);
        foreach (var kv in new Dictionary<string, int> { { "FEATURE_BROWSER_EMULATION", 11001 }, { "FEATURE_MAXCONNECTIONSPERSERVER", 6 }, { "FEATURE_96DPI_PIXEL", 1 } })
            Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Internet Explorer\Main\FeatureControl\" + kv.Key).SetValue("Trident.exe", kv.Value, RegistryValueKind.DWord);

        // Windows Server forbids web pages their own fonts.
        for (int zone = 0; zone < 5; zone++) Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Internet Settings\Zones\" + zone).SetValue("1604", 0, RegistryValueKind.DWord);
        Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Internet Settings\ZoneMap").SetValue("IEHarden", 0, RegistryValueKind.DWord);

        platform = new TestPlatform(Path.Combine(Path.GetTempPath(), "lotse-" + Process.GetCurrentProcess().Id), Path.Combine(root, "Web/out"));
        var roots = new RootStore();
        roots.AddPem(File.ReadAllText(Path.Combine(root, "out/roots.pem")));
        engine = new Engine(platform, roots) { Lite = new LiteSites(File.ReadAllText(Path.Combine(root, "Assets/lite.txt"))) };
        foreach (var list in Directory.GetFiles(Path.Combine(root, "out"), "filter-*.txt")) engine.Ads.Add(File.ReadAllText(list));

        // Not HttpListener: Windows refuses long parts of addresses there, which the app uses a lot.
        listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        local = "http://127.0.0.1:" + ((IPEndPoint)listener.LocalEndpoint).Port;
        new Thread(Listen) { IsBackground = true }.Start();

        var form = new Form { ClientSize = new Size(400, 660), FormBorderStyle = FormBorderStyle.None, StartPosition = FormStartPosition.Manual, Location = new Point(0, 0) };
        view = new WebBrowser { ScriptErrorsSuppressed = true, Dock = DockStyle.Fill };
        form.Controls.Add(view);
        form.Show();
        view.Navigating += (s, e) =>
        {
            string url = e.Url.ToString();
            if (url.StartsWith(local) || url.StartsWith("about:") || url.StartsWith("javascript:")) return;
            e.Cancel = true;
            lock (navigations) navigations.Add(url);
        };
        view.DocumentCompleted += (s, e) => { if (view.ReadyState == WebBrowserReadyState.Complete) completed = true; };
        view.NewWindow += (s, e) => { e.Cancel = true; lock (navigations) navigations.Add("new window"); };
        engine.NavigationRequested += (p, url, body, type) => { lock (navigations) navigations.Add((body == null ? "" : "POST ") + url + (body == null ? "" : " " + Encoding.UTF8.GetString(body))); };

        int bad = 0;
        if (args[2] == "features") bad = Features();
        else if (args[2] == "probe") Probe();
        else foreach (var site in args.Skip(2)) Site(site.Substring(0, site.IndexOf('=')), site.Substring(site.IndexOf('=') + 1));
        return bad;
    }

    static void Listen()
    {
        while (true)
        {
            var client = listener.AcceptTcpClient();
            Task.Factory.StartNew(() => { try { using (client) Serve(client.GetStream()); } catch (IOException) { } }, TaskCreationOptions.LongRunning);
        }
    }

    static string ReadLine(Stream s) { var l = new StringBuilder(); int b; while ((b = s.ReadByte()) >= 0) { if (b == '\n') return l.ToString().TrimEnd('\r'); l.Append((char)b); } return null; }

    static void Serve(Stream network)
    {
        var stream = new BufferedStream(network, 16384);
        while (true)
        {
            string first = ReadLine(stream), line, type = "";
            if (string.IsNullOrEmpty(first)) return;
            if (dump) lock (served) { served.Enqueue(first.Split(' ')[1]); if (served.Count > 12) served.Dequeue(); }
            int length = 0;
            while (!string.IsNullOrEmpty(line = ReadLine(stream)))
            {
                if (line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase)) length = int.Parse(line.Substring(15));
                if (line.StartsWith("Content-Type:", StringComparison.OrdinalIgnoreCase)) type = line.Substring(13).Trim();
            }
            var body = new byte[length];
            for (int n = 0, got; n < length && (got = stream.Read(body, n, length - n)) > 0;) n += got;
            var p = first.Split(' ');
            string cookie = "";
            var r = p[1].StartsWith("/a/") ? engine.Handle("/a/1/" + p[1].Split('?')[0].Split('/').Last()) : p[1].StartsWith("/test/") ? Test(p[0], p[1], type, Encoding.UTF8.GetString(body), out cookie) : engine.Handle(p[1]);
            var head = Encoding.UTF8.GetBytes("HTTP/1.1 " + r.Status + " X\r\nContent-Type: " + r.ContentType + "\r\nCache-Control: no-store\r\n" + cookie + "Content-Length: " + r.Body.Length + "\r\n\r\n");
            network.Write(head, 0, head.Length);
            network.Write(r.Body, 0, r.Body.Length);
        }
    }

    static void Pump(Func<bool> until, int milliseconds)
    {
        doing += " | waiting";
        var t = Stopwatch.StartNew();
        while (t.ElapsedMilliseconds < milliseconds && !until()) { Application.DoEvents(); Thread.Sleep(5); }
    }

    static string Eval(string code)
    {
        doing = code.Substring(0, Math.Min(code.Length, 80));
        try { return Convert.ToString(view.Document.InvokeScript("eval", new object[] { code })); }
        catch (Exception e) { return "eval: " + e.Message; }
    }

    static void Shot(string name)
    {
        using (var b = new Bitmap(view.Width, view.Height))
        {
            using (var g = Graphics.FromImage(b)) g.CopyFromScreen(view.PointToScreen(Point.Empty), Point.Empty, b.Size);
            b.Save(Path.Combine(output, name + ".png"), ImageFormat.Png);
            // A small copy in the log, for places that cannot load the artifacts.
            using (var small = new Bitmap(b, b.Width * 3 / 5, b.Height * 3 / 5))
            using (var memory = new MemoryStream())
            {
                small.Save(memory, ImageFormat.Jpeg);
                Console.WriteLine("@shot " + name + " " + Convert.ToBase64String(memory.ToArray()));
            }
        }
    }

    static LoadResult Load(string url, PageMode mode)
    {
        doing = "load " + url;
        var task = Task.Run(() => engine.Load(url, mode, null, null, null, false));
        Pump(() => task.IsCompleted, 45000);
        if (!task.IsCompleted) throw new TimeoutException();
        return task.GetAwaiter().GetResult();
    }

    /// <summary>Prints what the page loaded, to look into a problem elsewhere. For sites with a ? behind their name.</summary>
    static void Dump()
    {
        if (!dump) return;
        engine.Save();
        string main = "h_" + DiskStore.Hash(address);
        if (!File.Exists(Path.Combine(platform.Folder, main)))
        {
            // Pages themselves are often not allowed to be kept.
            try
            {
                var response = engine.Http.Send(new HttpRequest { Url = address, UseCache = false });
                var head = Encoding.UTF8.GetBytes(response.Status + "\n" + response.Url + "\n0" + string.Concat(response.Headers.Where(h => h.Key.ToLowerInvariant() == "content-type").Select(h => "\n" + h.Key + "\t" + h.Value)));
                File.WriteAllBytes(Path.Combine(platform.Folder, main), BitConverter.GetBytes(head.Length).Concat(head).Concat(response.Body).ToArray());
            }
            catch (Exception e) { Console.WriteLine("No page: " + e.Message); }
        }
        foreach (var file in Directory.GetFiles(platform.Folder, "h_*"))
        {
            var packed = new MemoryStream();
            using (var gz = new System.IO.Compression.GZipStream(packed, System.IO.Compression.CompressionMode.Compress)) { var data = File.ReadAllBytes(file); if (data.Length > 6000000 || data.Length < 10) continue; gz.Write(data, 0, data.Length); }
            Console.WriteLine("@file " + Path.GetFileName(file) + " " + Convert.ToBase64String(packed.ToArray()));
        }
    }

    /// <summary>Shows how a server answers to different browser names. Every address is asked once per name.</summary>
    static void Probe()
    {
        var agents = new[] { HttpClient.DefaultUserAgent, "Mozilla/5.0 (Mobile; Windows Phone 8.1; Android 4.0; ARM; Trident/7.0; Touch; rv:11.0; IEMobile/11.0; NOKIA; Lumia 1020) like iPhone OS 7_0_3 Mac OS X AppleWebKit/537 (KHTML, like Gecko) Mobile Safari/537", "Lotse/1.0" };
        foreach (var url in File.ReadAllLines(Path.Combine(root, "Tests/Trident/probe.txt")).Where(l => l.StartsWith("http")))
            for (int a = 0; a < agents.Length; a++)
                try
                {
                    started = Environment.TickCount;
                    var r = engine.Http.Send(new HttpRequest { Url = url, UseCache = false, UserAgent = agents[a] });
                    Console.WriteLine("@probe " + a + " " + r.Status + " " + r.Body.Length + " " + url + " -> " + r.Url);
                    var packed = new MemoryStream();
                    using (var gz = new System.IO.Compression.GZipStream(packed, System.IO.Compression.CompressionMode.Compress)) gz.Write(r.Body, 0, r.Body.Length);
                    Console.WriteLine("@body " + Convert.ToBase64String(packed.ToArray()));
                }
                catch (Exception e) { Console.WriteLine("@probe " + a + " " + url + " " + e.GetBaseException().Message); }
    }

    static bool dump;
    static string address;
    static volatile int started;

    static void Site(string name, string url)
    {
        dump = name.EndsWith("?");
        address = url;
        started = Environment.TickCount;
        name = name.TrimEnd('?');
        var mode = PageMode.Modern;
        if (name.EndsWith("!")) { mode = PageMode.Fast; name = name.TrimEnd('!') + "-schnell"; }
        lock (platform.Messages) platform.Messages.Clear();
        lock (navigations) navigations.Clear();
        long before = engine.TranslationTime;
        var t = Stopwatch.StartNew();
        string line;
        try
        {
            string lite = engine.Lite.For(url);
            if (lite != null) url = lite;
            Page page = null;
            for (int hop = 0; hop < 4; hop++)
            {
                var result = Load(url, mode);
                page = result.Page;
                if (page == null) throw new Exception("download " + result.DownloadName);
                completed = false;
                view.Navigate(local + page.LocalPath);
                Pump(() => completed, 40000);
                long loaded = t.ElapsedMilliseconds;
                Pump(() => { lock (navigations) return navigations.Count > 0; }, 1000);
                Pump(() => Eval("window.__lo&&__lo.waiting?1:0") != "1", 25000);
                Pump(() => { lock (navigations) return navigations.Count > 0; }, 6000);
                lock (navigations) { if (navigations.Count == 0 || navigations[0].StartsWith("POST")) break; url = navigations[0]; navigations.Clear(); }
            }
            Shot(name);
            string text = Eval("(document.body.innerText||'').replace(/\\s+/g,' ')");
            line = name + " | " + t.ElapsedMilliseconds + " ms | compile " + (engine.TranslationTime - before) + " ms | blocked " + page.Blocked + " | text " + text.Length + " | " + page.Title + " | " + page.Url +
                "\n    " + text.Substring(0, Math.Min(220, text.Length));
            string errors = Eval("(window.__lo&&__lo.errors||[]).slice(0,6).join('\\n    E ')");
            // Where the first parts of the page are, and what is wider than the screen.
            if (dump) line += "\n    G " + Eval("(function(){var w=document.documentElement.clientWidth,out=[],all=document.querySelectorAll('body,body *'),i,r,c;function say(e){r=e.getBoundingClientRect();c=getComputedStyle(e);return e.tagName+'#'+e.id+'.'+String(e.className).slice(0,50)+' '+[r.left,r.top,r.width,r.height].map(Math.round)+' '+c.display+' '+c.position+' '+c.visibility+' '+c.opacity+' '+c.width+' '+c.maxWidth+' '+c.boxSizing}for(i=0;i<all.length&&i<14;i++)out.push(say(all[i]));[100,300,500].forEach(function(y){var e=document.elementFromPoint(150,y);out.push('at '+y+' '+(e?say(e):''))});for(i=0;i<all.length&&out.length<34;i++){r=all[i].getBoundingClientRect();if(r.right>w+2&&r.width>0)out.push('wide '+say(all[i]))}return out.join('\\n    G ')})()");
            if (dump) line += "\n    S " + Eval("[].map.call(document.styleSheets,function(s){try{return (s.href||'style').slice(-60)+' '+s.cssRules.length+' '+(s.cssRules.length?s.cssRules[s.cssRules.length-1].cssText.slice(0,80):'')}catch(e){return String(e)}}).join('\\n    S ')");
            if (errors != "") line += "\n    E " + errors;
        }
        catch (Exception e) { line = name + " | FAILED " + e.GetBaseException().Message; }
        lock (platform.Messages) foreach (var m in platform.Messages.Where(m => !m.StartsWith("Seite")).Distinct().Take(8)) line += "\n    L " + m.Substring(0, Math.Min(m.Length, 260));
        Console.WriteLine(line);
        Dump();
        File.AppendAllText(Path.Combine(output, "report.txt"), line + "\n");
    }

    // ---- our own test page, which uses what current sites use ----

    static LocalResponse Test(string method, string address, string type, string body, out string cookie)
    {
        string path = address.Split('?')[0].Substring(6);
        cookie = "";
        if (path == "echo")
        {
            cookie = "Set-Cookie: seen=1; Path=/\r\n";
            return LocalResponse.Text("{\"method\":\"" + method + "\",\"type\":\"" + type + "\",\"length\":" + body.Length + ",\"body\":\"" + body.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", "").Replace("\n", "") + "\"}", "application/json");
        }
        string file = Path.Combine(root, "Tests/Trident/page", path);
        if (!File.Exists(file)) return new LocalResponse { Status = 404 };
        return new LocalResponse { Body = File.ReadAllBytes(file), ContentType = path.EndsWith(".js") ? "text/javascript" : path.EndsWith(".css") ? "text/css" : path.EndsWith(".png") ? "image/png" : "text/html; charset=utf-8" };
    }

    static int Features()
    {
        int bad = 0;
        Action<string, string, string> check = (name, actual, expected) =>
        {
            bool ok = actual == expected;
            if (!ok) bad++;
            Console.WriteLine((ok ? "ok   " : "FAIL ") + name + (ok ? "" : "\n     expected " + expected + "\n     actual   " + actual));
        };
        string url = local.Replace("127.0.0.1", "localhost") + "/test/index.html?q=1#frag";
        url = local + "/test/index.html?q=1#frag";
        engine.Ads.Add("/blocked-ad.js\n");
        completed = false;
        view.Navigate(local + Load(url, PageMode.Modern).Page.LocalPath);
        Pump(() => completed, 20000);
        Pump(() => Eval("window.finished?1:0") == "1", 30000);
        Shot("features");
        foreach (var l in Eval("(window.results||[]).join('\\n')").Split('\n'))
        {
            var p = l.Split(new[] { " => " }, StringSplitOptions.None);
            check(p[0], p.Length > 1 ? p[1] : "no result", "ok");
        }
        check("script errors", Eval("(__lo.errors||[]).join('; ')"), "");
        foreach (var x in new[] { "gridTwo|second grid item is beside the first", "varColor|colour from a variable", "variant|colour from a variant class", "nested|nested rule" }) check(x.Split('|')[1], Eval("window.styleCheck('" + x.Split('|')[0] + "')"), "ok");

        check("WebP picture", Eval("document.getElementById('webp').naturalWidth"), "64");

        lock (navigations) navigations.Clear();
        Eval("document.getElementById('link').click()");
        Pump(() => { lock (navigations) return navigations.Count > 0; }, 3000);
        check("link", string.Join(",", navigations), local + "/test/next.html");
        lock (navigations) navigations.Clear();
        Eval("document.querySelector('#get button').click()");
        Pump(() => { lock (navigations) return navigations.Count > 0; }, 3000);
        check("GET form", string.Join(",", navigations), local + "/test/search?q=a+b%C3%A4&go=1");
        lock (navigations) navigations.Clear();
        Eval("document.querySelector('#post button').click()");
        Pump(() => { lock (navigations) return navigations.Count > 0; }, 3000);
        check("POST form", string.Join(",", navigations), "POST " + local + "/test/echo user=x%26y");

        // The stored values must come back, and only for the same site.
        Pump(() => false, 800);
        completed = false;
        view.Navigate(local + Load(local + "/test/second.html", PageMode.Modern).Page.LocalPath);
        Pump(() => completed, 20000);
        Pump(() => false, 500);
        check("localStorage kept", Eval("localStorage.getItem('k')"), "v");
        check("cookie kept", Eval("document.cookie.indexOf('fromscript=1')>=0"), "True");
        completed = false;
        view.Navigate(local + Load(url, PageMode.Fast).Page.LocalPath);
        Pump(() => completed, 20000);
        Pump(() => false, 800);
        check("fast mode runs no scripts", Eval("typeof window.results"), "undefined");
        check("fast mode shows lazy image", Eval("document.getElementById('lazy').naturalWidth"), "8");
        Shot("features-fast");
        Console.WriteLine(string.Join("\n", platform.Messages.Take(30)));
        return bad;
    }
}
