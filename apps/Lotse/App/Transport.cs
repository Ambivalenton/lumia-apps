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
}
