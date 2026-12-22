using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text;
using System.Threading.Tasks;
using Lotse.Core;
using Windows.Foundation;
using Windows.Networking;
using Windows.Networking.Sockets;
using Windows.Storage.Streams;
using Windows.UI.Xaml.Controls;
using Windows.Web;

namespace Lotse
{
    /// <summary>
    /// How the page view reaches the engine. Which of the two ways a phone allows is tested at the first start.
    /// </summary>
    interface ITransport
    {
        string Name { get; }
        void Navigate(WebView view, string path);
        bool IsLocal(Uri uri);
    }

    /// <summary>Windows asks the app for every address below ms-local-stream://.</summary>
    class StreamTransport : ITransport, IUriToStreamResolver
    {
        readonly Lotse.Core.Engine engine;
        public StreamTransport(Lotse.Core.Engine engine) { this.engine = engine; }
        public string Name { get { return "stream"; } }
        public void Navigate(WebView view, string path) { view.NavigateToLocalStreamUri(view.BuildLocalStreamUri("lotse", path), this); }
        public bool IsLocal(Uri uri) { return uri.Scheme == "ms-local-stream"; }

        public IAsyncOperation<IInputStream> UriToStreamAsync(Uri uri)
        {
            string path = uri.AbsolutePath + uri.Query;
            return Background.Run(() =>
            {
                var response = engine.Handle(path);
                if (response.Status >= 400) throw new FileNotFoundException(path);
                IInputStream stream = new MemoryStream(response.Body).AsInputStream();
                return stream;
            }).AsAsyncOperation();
        }
    }

    /// <summary>A web server inside the app that only this phone can reach.</summary>
    class LoopbackTransport : ITransport
    {
        readonly Lotse.Core.Engine engine;
        StreamSocketListener listener;
        string root;

        public LoopbackTransport(Lotse.Core.Engine engine) { this.engine = engine; }
        public string Name { get { return "loopback"; } }
        public void Navigate(WebView view, string path) { view.Navigate(new Uri(root + path)); }
        public bool IsLocal(Uri uri) { return root != null && uri.AbsoluteUri.StartsWith(root); }

        /// <summary>Also needed after the app was suspended, which closes the server.</summary>
        public async Task Start()
        {
            if (listener != null) listener.Dispose();
            listener = new StreamSocketListener();
            listener.ConnectionReceived += (s, e) => Background.Run(() => { Serve(e.Socket); return 0; });
            // A fixed port keeps addresses valid after a restart of the server.
            await listener.BindEndpointAsync(new HostName("127.0.0.1"), "38417");
            root = "http://127.0.0.1:" + listener.Information.LocalPort;
        }

        void Serve(StreamSocket socket)
        {
            try
            {
                using (socket)
                using (var input = socket.InputStream.AsStreamForRead(8192))
                using (var output = socket.OutputStream.AsStreamForWrite(16384))
                    while (true)
                    {
                        string first = null, line;
                        while (!string.IsNullOrEmpty(line = ReadLine(input))) if (first == null) first = line;
                        if (line == null || first == null) return;
                        var response = engine.Handle(first.Split(' ')[1]);
                        var head = Encoding.UTF8.GetBytes("HTTP/1.1 " + response.Status + " X\r\nContent-Type: " + response.ContentType.Replace("\r", "").Replace("\n", "") +
                            "\r\nCache-Control: no-store\r\nContent-Length: " + response.Body.Length + "\r\n\r\n");
                        output.Write(head, 0, head.Length);
                        output.Write(response.Body, 0, response.Body.Length);
                        output.Flush();
                    }
            }
            catch (Exception) { } // the page went away
        }

        static string ReadLine(Stream input)
        {
            var line = new StringBuilder();
            int b;
            while ((b = input.ReadByte()) >= 0)
            {
                if (b == '\n') return line.ToString().TrimEnd('\r');
                line.Append((char)b);
                if (line.Length > 32768) return null;
            }
            return null;
        }
    }

    /// <summary>The TypeScript compiler in an invisible page view.</summary>
    class PageCompiler : IScriptCompiler
    {
        readonly WebView view;
        readonly Device device;
        readonly Dictionary<string, TaskCompletionSource<string>> waiting = new Dictionary<string, TaskCompletionSource<string>>();
        readonly TaskCompletionSource<bool> ready = new TaskCompletionSource<bool>();
        int next;
        volatile bool notified;
        public int Count, Failed;
        public long Milliseconds;
        public string State = "startet";
        /// <summary>Tells the user interface how many scripts are still being translated.</summary>
        public event Action<int> Working;

        public PageCompiler(WebView view, Device device)
        {
            this.view = view;
            this.device = device;
            view.ScriptNotify += (s, e) => { notified = true; Received(e.Value); };
            view.NavigationCompleted += (s, e) => { if (e.IsSuccess) Poll(); else { State = "nicht geladen: " + e.WebErrorStatus; device.Log("Übersetzer: " + State); ready.TrySetResult(false); } };
            view.Navigate(new Uri("ms-appx-web:///web/compiler.html"));
        }

        /// <summary>Asks the page for news until it proves that it can report them itself.</summary>
        async void Poll()
        {
            for (int i = 0; !notified; i++)
            {
                await Task.Delay(i < 20 ? 250 : 120);
                if (notified || i < 20) continue;
                bool idle;
                lock (waiting) idle = waiting.Count == 0;
                if (idle && ready.Task.IsCompleted) continue;
                try { foreach (var text in (await view.InvokeScriptAsync("poll", new string[0])).Split(new[] { "\n\n" }, StringSplitOptions.RemoveEmptyEntries)) Received(text); }
                catch (Exception) { }
            }
        }

        void Received(string text)
        {
            var p = text.Split(new[] { ' ' }, 3);
            if (p[0] == "ready") { State = "bereit (" + text.Substring(5).Trim() + (notified ? "" : ", mit Nachfragen") + ")"; device.Log("Übersetzer: " + State); ready.TrySetResult(true); return; }
            if (p[0] == "broken") { State = text; device.Log("Übersetzer: " + text); ready.TrySetResult(false); return; }
            TaskCompletionSource<string> task;
            lock (waiting) if (p.Length < 2 || !waiting.TryGetValue(p[1], out task)) return;
            if (p[0] != "done") { Failed++; device.Log("Übersetzer: " + (p.Length > 2 ? p[2] : "?")); task.TrySetResult(null); return; }
            Count++;
            Milliseconds += long.Parse(p[2]);
            Take(p[1], task);
        }

        async void Take(string id, TaskCompletionSource<string> task)
        {
            try { task.TrySetResult(await view.InvokeScriptAsync("take", new[] { id })); }
            catch (Exception e) { device.Log("Übersetzer: " + e.Message); task.TrySetResult(null); }
        }

        public string Compile(string source, bool module)
        {
            if (!ready.Task.Wait(60000) || !ready.Task.Result) return null;
            string id = System.Threading.Interlocked.Increment(ref next).ToString();
            var task = new TaskCompletionSource<string>();
            int open;
            lock (waiting) { waiting[id] = task; open = waiting.Count; }
            Report(open);
            var ignored = view.Dispatcher.RunAsync(Windows.UI.Core.CoreDispatcherPriority.Normal, async () =>
            {
                try { await view.InvokeScriptAsync("start", new[] { id, source, module ? "1" : "0" }); }
                catch (Exception e) { device.Log("Übersetzer: " + e.Message); task.TrySetResult(null); }
            });
            bool done = task.Task.Wait(180000);
            lock (waiting) { waiting.Remove(id); open = waiting.Count; }
            Report(open);
            return done ? task.Task.Result : null;
        }

        void Report(int open) { var h = Working; if (h != null) h(open); }
    }
}
