using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Lotse.Core
{
    public class CookieJar
    {
        class Cookie
        {
            public string Name, Value, Domain, Path;
            public bool HostOnly, Secure, HttpOnly, Session;
            public DateTime Expires;
        }

        const string FileName = "cookies.txt";
        readonly IPlatform platform;
        readonly List<Cookie> cookies = new List<Cookie>();
        bool changed;

        public CookieJar(IPlatform platform)
        {
            this.platform = platform;
            var data = platform.ReadFile(FileName);
            if (data == null) return;
            foreach (var line in Encoding.UTF8.GetString(data, 0, data.Length).Split('\n'))
            {
                var p = line.Split('\t');
                long ticks;
                if (p.Length != 7 || !long.TryParse(p[6], out ticks)) continue;
                cookies.Add(new Cookie
                {
                    Domain = p[0], Path = p[1], Name = p[2], Value = p[3], HostOnly = p[4].Contains("h"),
                    Secure = p[4].Contains("s"), HttpOnly = p[4].Contains("o"), Session = p[5] == "1", Expires = new DateTime(ticks, DateTimeKind.Utc)
                });
            }
        }

        public void Save()
        {
            var text = new StringBuilder();
            lock (cookies)
            {
                if (!changed) return;
                changed = false;
                foreach (var c in cookies)
                    if (!c.Session && c.Expires > DateTime.UtcNow)
                        text.Append(c.Domain).Append('\t').Append(c.Path).Append('\t').Append(c.Name).Append('\t').Append(c.Value).Append('\t')
                            .Append(c.HostOnly ? "h" : "").Append(c.Secure ? "s" : "").Append(c.HttpOnly ? "o" : "").Append("\t0\t").Append(c.Expires.Ticks).Append('\n');
            }
            platform.WriteFile(FileName, Encoding.UTF8.GetBytes(text.ToString()));
        }

        public void Clear() { lock (cookies) { cookies.Clear(); changed = true; } Save(); }

        /// <summary>Applies one Set-Cookie header (fromServer) or one assignment to document.cookie.</summary>
        public void Set(string url, string header, bool fromServer)
        {
            Uri uri;
            if (!Uri.TryCreate(url, UriKind.Absolute, out uri)) return;
            var parts = header.Replace('\t', ' ').Replace('\n', ' ').Replace('\r', ' ').Split(';');
            int eq = parts[0].IndexOf('=');
            if (eq <= 0) return;
            string host = uri.Host.ToLowerInvariant();
            var c = new Cookie { Name = parts[0].Substring(0, eq).Trim(), Value = parts[0].Substring(eq + 1).Trim(), Domain = host, HostOnly = true, Session = true, Expires = DateTime.MaxValue };
            bool maxAge = false;
            for (int i = 1; i < parts.Length; i++)
            {
                var kv = parts[i].Split(new[] { '=' }, 2);
                string value = kv.Length > 1 ? kv[1].Trim() : "";
                switch (kv[0].Trim().ToLowerInvariant())
                {
                    case "domain":
                        string domain = value.TrimStart('.').ToLowerInvariant();
                        if (domain == "" || domain == host) { if (domain != "") c.HostOnly = false; break; }
                        if (!host.EndsWith("." + domain) || Urls.IsPublicSuffix(domain)) return;
                        c.Domain = domain;
                        c.HostOnly = false;
                        break;
                    case "path": if (value.StartsWith("/")) c.Path = value; break;
                    case "secure": c.Secure = true; break;
                    case "httponly": c.HttpOnly = true; break;
                    case "max-age":
                        double seconds;
                        if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out seconds))
                        {
                            maxAge = true;
                            c.Session = false;
                            c.Expires = seconds <= 0 ? DateTime.MinValue : DateTime.UtcNow.AddSeconds(Math.Min(seconds, 4e8));
                        }
                        break;
                    case "expires":
                        DateTime when;
                        if (!maxAge && DateTime.TryParse(value.Replace('-', ' '), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out when))
                        {
                            c.Session = false;
                            c.Expires = when;
                        }
                        break;
                }
            }
            if (c.HttpOnly && !fromServer) return;
            if (c.Secure && uri.Scheme != "https") return;
            if (c.Name.StartsWith("__Host-") && !(c.HostOnly && c.Secure)) return;
            if (c.Path == null)
            {
                int slash = uri.AbsolutePath.LastIndexOf('/');
                c.Path = slash <= 0 ? "/" : uri.AbsolutePath.Substring(0, slash);
            }
            lock (cookies)
            {
                for (int i = cookies.Count - 1; i >= 0; i--)
                {
                    var old = cookies[i];
                    if (old.Name != c.Name || old.Domain != c.Domain || old.Path != c.Path || old.HostOnly != c.HostOnly) continue;
                    if (old.HttpOnly && !fromServer) return;
                    cookies.RemoveAt(i);
                }
                if (c.Expires > DateTime.UtcNow) cookies.Add(c);
                if (cookies.Count > 3000) cookies.RemoveRange(0, 500);
                changed = true;
            }
        }

        public string For(string url) { return Get(url, true); }
        public string ForScript(string url) { return Get(url, false); }

        string Get(string url, bool withHttpOnly)
        {
            Uri uri;
            if (!Uri.TryCreate(url, UriKind.Absolute, out uri)) return "";
            string host = uri.Host.ToLowerInvariant(), path = uri.AbsolutePath;
            lock (cookies)
                return string.Join("; ", cookies.Where(c =>
                    (c.Domain == host || (!c.HostOnly && host.EndsWith("." + c.Domain))) &&
                    (path == c.Path || path.StartsWith(c.Path.EndsWith("/") ? c.Path : c.Path + "/")) &&
                    (!c.Secure || uri.Scheme == "https") && (withHttpOnly || !c.HttpOnly) && c.Expires > DateTime.UtcNow)
                    .OrderByDescending(c => c.Path.Length).Select(c => c.Name + "=" + c.Value));
        }
    }
}
