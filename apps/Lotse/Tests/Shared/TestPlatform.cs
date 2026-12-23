using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using Lotse.Core;

/// <summary>Stands in for the phone when the shared code runs on a PC.</summary>
class TestPlatform : IPlatform
{
    readonly string folder, assets;
    public readonly List<string> Messages = new List<string>();
    public string Folder { get { return folder; } }
    /// <summary>host:port of an HTTP proxy, or null.</summary>
    public string Proxy;

    public TestPlatform(string folder, string assets) { this.folder = folder; this.assets = assets; Directory.CreateDirectory(folder); }

    public Stream Connect(string host, int port)
    {
        var client = new TcpClient { NoDelay = true, ReceiveTimeout = 30000, SendTimeout = 30000 };
        if (Proxy == null || host == "127.0.0.1") { client.Connect(host, port); return client.GetStream(); }
        var p = Proxy.Split(':');
        client.Connect(p[0], int.Parse(p[1]));
        var stream = client.GetStream();
        var ask = Encoding.ASCII.GetBytes("CONNECT " + host + ":" + port + " HTTP/1.1\r\nHost: " + host + ":" + port + "\r\n\r\n");
        stream.Write(ask, 0, ask.Length);
        string answer = "";
        while (!answer.EndsWith("\r\n\r\n")) { int b = stream.ReadByte(); if (b < 0) break; answer += (char)b; }
        if (!answer.Contains(" 200")) throw new IOException("Proxy: " + answer.Split('\r')[0]);
        return stream;
    }

    public byte[] RandomBytes(int count) { var b = new byte[count]; using (var r = RandomNumberGenerator.Create()) r.GetBytes(b); return b; }
    public byte[] ReadFile(string name) { var p = Path.Combine(folder, name); try { return File.Exists(p) ? File.ReadAllBytes(p) : null; } catch (IOException) { return null; } }
    public void WriteFile(string name, byte[] data) { lock (this) File.WriteAllBytes(Path.Combine(folder, name), data); }
    public void DeleteFile(string name) { File.Delete(Path.Combine(folder, name)); }
    public byte[] ReadAsset(string name) { var p = Path.Combine(assets, name); return File.Exists(p) ? File.ReadAllBytes(p) : null; }
    public void Log(string message) { lock (Messages) Messages.Add(message); }
}
