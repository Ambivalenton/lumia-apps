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

/// <summary>window.external of the compiler page. COM only accepts public classes outside of others.</summary>
[ComVisible(true)]
public class External
{
    internal Action<string> Received;
    public void notify(string text) { Received(text); }
}

/// <summary>
/// Runs the browser core with the Internet Explorer 11 engine of Windows, the desktop sibling of the engine in the
/// phone. Usage: Trident.exe [apps/Lotse] [output folder] [features | name=address ...]
/// </summary>
static class Program
{
    static TcpListener listener;
    static Engine engine;
    static TestPlatform platform;
    static WebBrowser view;
    static string root, output, local;
    static bool completed;
    static string doing = "start";
    static readonly List<string> navigations = new List<string>();

    /// <summary>The compiler page in a second, invisible browser, as in the app.</summary>
    class PageCompiler : IScriptCompiler
    {
        readonly WebBrowser browser = new WebBrowser { ScriptErrorsSuppressed = true };
        readonly Dictionary<string, TaskCompletionSource<string>> waiting = new Dictionary<string, TaskCompletionSource<string>>();
        readonly ManualResetEvent ready = new ManualResetEvent(false);
        readonly Control ui;
        public long Milliseconds;
        public int Count, Failed;
        int next;

        public PageCompiler(Form form, string address)
        {
            ui = form;
            browser.Size = new Size(1, 1);
            form.Controls.Add(browser);
            browser.ObjectForScripting = new External { Received = Received };
            browser.Navigate(address);
        }

        void Received(string text)
        {
            var p = text.Split(new[] { ' ' }, 3);
            if (p[0] == "ready") { Console.WriteLine("compiler " + text); ready.Set(); return; }
            if (p[0] == "broken") { Console.WriteLine("compiler " + text); return; }
            TaskCompletionSource<string> task;
            lock (waiting) if (!waiting.TryGetValue(p[1], out task)) return;
            if (p[0] == "done") { Milliseconds += long.Parse(p[2]); Count++; }
            else { Failed++; platform.Log("compile: " + p[2]); }
            ui.BeginInvoke(new Action(() =>
            {
                string code = (string)browser.Document.InvokeScript("take", new object[] { p[1] });
                task.TrySetResult(p[0] == "done" ? code : null);
            }));
        }

        public string Compile(string source, bool module)
        {
            if (!ready.WaitOne(30000)) return null;
            string id = Interlocked.Increment(ref next).ToString();
            var task = new TaskCompletionSource<string>();
            lock (waiting) waiting[id] = task;
            ui.BeginInvoke(new Action(() => browser.Document.InvokeScript("start", new object[] { id, source, module ? "1" : "0" })));
            return task.Task.Wait(60000) ? task.Task.Result : null;
        }
    }

    [STAThread]
    static int Main(string[] args)
    {
        // Without this, Windows shows a dialog that nobody can close.
        AppDomain.CurrentDomain.UnhandledException += (o, e) => { Console.WriteLine("CRASH " + e.ExceptionObject); Environment.Exit(3); };
        Application.ThreadException += (o, e) => { Console.WriteLine("CRASH " + e.Exception); Environment.Exit(3); };
        new Thread(() =>
        {
            Thread.Sleep(args[2] == "features" ? 120000 : 420000);
            Console.WriteLine("Out of time while: " + doing);
            if (platform != null) lock (platform.Messages) Console.WriteLine(string.Join("\n", platform.Messages.Take(40)));
            Environment.Exit(4);
        }) { IsBackground = true }.Start();
        root = Path.GetFullPath(args[0]);
        output = Path.GetFullPath(args[1]);
        Directory.CreateDirectory(output);
        foreach (var kv in new Dictionary<string, int> { { "FEATURE_BROWSER_EMULATION", 11001 }, { "FEATURE_MAXCONNECTIONSPERSERVER", 6 }, { "FEATURE_96DPI_PIXEL", 1 } })
            Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Internet Explorer\Main\FeatureControl\" + kv.Key).SetValue("Trident.exe", kv.Value, RegistryValueKind.DWord);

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
        var compiler = new PageCompiler(form, local + "/a/1/compiler.html");
        engine.Compiler = compiler;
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
        else foreach (var site in args.Skip(2)) Site(site.Substring(0, site.IndexOf('=')), site.Substring(site.IndexOf('=') + 1), compiler);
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

    static void Site(string name, string url, PageCompiler compiler)
    {
        var mode = PageMode.Modern;
        if (name.EndsWith("!")) { mode = PageMode.Fast; name = name.TrimEnd('!') + "-schnell"; }
        lock (platform.Messages) platform.Messages.Clear();
        lock (navigations) navigations.Clear();
        long before = compiler.Milliseconds;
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
            line = name + " | " + t.ElapsedMilliseconds + " ms | compile " + (compiler.Milliseconds - before) + " ms | blocked " + page.Blocked + " | text " + text.Length + " | " + page.Title + " | " + page.Url +
                "\n    " + text.Substring(0, Math.Min(220, text.Length));
            string errors = Eval("(window.__lo&&__lo.errors||[]).slice(0,6).join('\\n    E ')");
            if (errors != "") line += "\n    E " + errors;
        }
        catch (Exception e) { line = name + " | FAILED " + e.GetBaseException().Message; }
        lock (platform.Messages) foreach (var m in platform.Messages.Where(m => !m.StartsWith("Seite")).Distinct().Take(8)) line += "\n    L " + m.Substring(0, Math.Min(m.Length, 260));
        Console.WriteLine(line);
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
