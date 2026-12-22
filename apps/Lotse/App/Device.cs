using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text;
using System.Threading.Tasks;
using Lotse.Core;
using Windows.Networking;
using Windows.Networking.Sockets;
using Windows.Security.Cryptography;
using Windows.Storage;

namespace Lotse
{
    /// <summary>Connects the shared code to Windows Phone. Every method may block, so none may run on the UI thread.</summary>
    class Device : IPlatform
    {
        readonly StorageFolder folder;
        readonly List<string> log = new List<string>();

        public Device(StorageFolder folder) { this.folder = folder; }

        public Stream Connect(string host, int port)
        {
            var socket = new StreamSocket();
            socket.Control.NoDelay = true;
            try
            {
                var connect = socket.ConnectAsync(new HostName(host), port.ToString(), SocketProtectionLevel.PlainSocket).AsTask();
                if (!connect.Wait(20000)) throw new IOException(host + " antwortet nicht.");
                return new SocketStream(socket);
            }
            catch (AggregateException e)
            {
                socket.Dispose();
                var status = SocketError.GetStatus(e.GetBaseException().HResult);
                string reason = status == SocketErrorStatus.HostNotFound ? "Die Adresse " + host + " gibt es nicht, oder das Handy ist offline."
                    : status == SocketErrorStatus.ConnectionRefused ? host + " lehnt die Verbindung ab."
                    : status == SocketErrorStatus.NetworkIsUnreachable || status == SocketErrorStatus.UnreachableHost ? "Keine Netzwerkverbindung."
                    : "Verbindung zu " + host + " fehlgeschlagen (" + status + ").";
                throw new IOException(reason);
            }
            catch (IOException) { socket.Dispose(); throw; }
        }

        class SocketStream : Stream
        {
            readonly StreamSocket socket;
            readonly Stream input, output;

            public SocketStream(StreamSocket socket)
            {
                this.socket = socket;
                input = socket.InputStream.AsStreamForRead(16384);
                output = socket.OutputStream.AsStreamForWrite(16384);
            }

            public override int Read(byte[] buffer, int offset, int count)
            {
                var read = input.ReadAsync(buffer, offset, count);
                try { if (read.Wait(45000)) return read.Result; }
                catch (AggregateException e) { throw new IOException(e.GetBaseException().Message); }
                socket.Dispose();
                throw new IOException("Der Server antwortet nicht mehr.");
            }

            public override void Write(byte[] buffer, int offset, int count) { Finish(output.WriteAsync(buffer, offset, count)); }
            public override void Flush() { Finish(output.FlushAsync()); }

            void Finish(Task task)
            {
                try { if (task.Wait(45000)) return; }
                catch (AggregateException e) { throw new IOException(e.GetBaseException().Message); }
                socket.Dispose();
                throw new IOException("Senden dauert zu lange.");
            }

            protected override void Dispose(bool disposing) { if (disposing) socket.Dispose(); base.Dispose(disposing); }
            public override bool CanRead { get { return true; } }
            public override bool CanWrite { get { return true; } }
            public override bool CanSeek { get { return false; } }
            public override long Length { get { throw new NotSupportedException(); } }
            public override long Position { get { throw new NotSupportedException(); } set { throw new NotSupportedException(); } }
            public override long Seek(long offset, SeekOrigin origin) { throw new NotSupportedException(); }
            public override void SetLength(long value) { throw new NotSupportedException(); }
        }

        public byte[] RandomBytes(int count)
        {
            byte[] data;
            CryptographicBuffer.CopyToByteArray(CryptographicBuffer.GenerateRandom((uint)count), out data);
            return data;
        }

        static byte[] Read(StorageFolder folder, string name)
        {
            try
            {
                return Task.Run(async () =>
                {
                    using (var stream = await folder.OpenStreamForReadAsync(name))
                    {
                        var data = new byte[stream.Length];
                        int n = 0, got;
                        while (n < data.Length && (got = await stream.ReadAsync(data, n, data.Length - n)) > 0) n += got;
                        return data;
                    }
                }).Result;
            }
            catch (AggregateException) { return null; }
        }

        public byte[] ReadFile(string name) { return Read(folder, name); }

        public void WriteFile(string name, byte[] data)
        {
            try
            {
                Task.Run(async () =>
                {
                    // Written under another name first, so that a crash never leaves half a file.
                    var file = await folder.CreateFileAsync(name + ".new", CreationCollisionOption.GenerateUniqueName);
                    await FileIO.WriteBytesAsync(file, data);
                    await file.RenameAsync(name, NameCollisionOption.ReplaceExisting);
                }).Wait();
            }
            catch (AggregateException e) { Log("Speichern von " + name + ": " + e.GetBaseException().Message); }
        }

        public void DeleteFile(string name)
        {
            try { Task.Run(async () => await (await folder.GetFileAsync(name)).DeleteAsync(StorageDeleteOption.PermanentDelete)).Wait(); }
            catch (AggregateException) { }
        }

        public byte[] ReadAsset(string name) { return name.IndexOf("..", StringComparison.Ordinal) >= 0 ? null : Read(Windows.ApplicationModel.Package.Current.InstalledLocation, "web\\" + name); }

        public string ReadText(string asset) { var b = ReadAsset(asset); return b == null ? "" : Encoding.UTF8.GetString(b, 0, b.Length); }

        public void Log(string message)
        {
            System.Diagnostics.Debug.WriteLine(message);
            lock (log)
            {
                log.Add(DateTime.Now.ToString("HH:mm:ss ") + message);
                if (log.Count > 400) log.RemoveRange(0, 100);
            }
        }

        public string LogText() { lock (log) return string.Join("\n", log); }
    }
}
