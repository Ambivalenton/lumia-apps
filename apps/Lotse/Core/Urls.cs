using System;
using System.Collections.Generic;
using System.Text;

namespace Lotse.Core
{
    public static class Urls
    {
        /// <summary>Resolves a link against its page; null when it cannot be understood.</summary>
        public static string Resolve(string page, string link)
        {
            if (link == null) return null;
            link = link.Trim().Replace("\n", "").Replace("\r", "").Replace("\t", "");
            Uri result;
            try
            {
                if (link.StartsWith("//")) link = Scheme(page) + ":" + link;
                else if (link.StartsWith("/")) link = Origin(page) + link;
                else if (link.StartsWith("?")) link = page.Split('?', '#')[0] + link;
                else if (link.StartsWith("#")) link = WithoutHash(page) + link;
                if (Uri.TryCreate(link, UriKind.Absolute, out result)) return result.AbsoluteUri;
                Uri from;
                if (Uri.TryCreate(page, UriKind.Absolute, out from) && Uri.TryCreate(from, link, out result)) return result.AbsoluteUri;
            }
            catch (Exception) { }
            return null;
        }

        public static string Scheme(string url) { int i = url.IndexOf(':'); return i < 0 ? "" : url.Substring(0, i).ToLowerInvariant(); }
        public static bool IsWeb(string url) { return url != null && (url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)); }

        public static string Host(string url)
        {
            Uri uri;
            return url != null && Uri.TryCreate(url, UriKind.Absolute, out uri) ? uri.Host.ToLowerInvariant() : "";
        }

        public static string Origin(string url)
        {
            int i = url.IndexOf("://", StringComparison.Ordinal);
            if (i < 0) return "";
            int end = url.IndexOfAny(new[] { '/', '?', '#' }, i + 3);
            return end < 0 ? url : url.Substring(0, end);
        }

        public static string WithoutHash(string url) { int i = url.IndexOf('#'); return i < 0 ? url : url.Substring(0, i); }

        // Not the full public suffix list, only the endings where a wrong guess is likely in daily use.
        static readonly HashSet<string> SecondLevel = new HashSet<string>(("co.uk org.uk ac.uk gov.uk me.uk com.au net.au org.au co.nz co.jp or.jp ne.jp ac.jp " +
            "com.br com.tr com.mx com.ar com.cn com.hk com.tw com.sg co.in co.kr co.za co.il com.pl com.ua co.at or.at " +
            "github.io gitlab.io netlify.app vercel.app pages.dev workers.dev web.app firebaseapp.com herokuapp.com blogspot.com azurewebsites.net cloudfront.net").Split(' '));

        /// <summary>The registrable part of a host name, such as example.co.uk.</summary>
        public static string Site(string host)
        {
            var parts = (host ?? "").Split('.');
            if (parts.Length <= 2) return host ?? "";
            int number;
            if (int.TryParse(parts[parts.Length - 1], out number)) return host;
            string two = parts[parts.Length - 2] + "." + parts[parts.Length - 1];
            return SecondLevel.Contains(two) ? parts[parts.Length - 3] + "." + two : two;
        }

        public static bool IsPublicSuffix(string domain) { return domain.IndexOf('.') < 0 || SecondLevel.Contains(domain); }

        public static string Encode(string text) { return ToBase64Url(Encoding.UTF8.GetBytes(text)); }
        public static string ToBase64Url(byte[] data) { return Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_'); }

        public static byte[] FromBase64Url(string text)
        {
            text = text.Replace('-', '+').Replace('_', '/');
            return Convert.FromBase64String(text + new string('=', (4 - text.Length % 4) % 4));
        }

        public static string Decode(string text) { var b = FromBase64Url(text); return Encoding.UTF8.GetString(b, 0, b.Length); }

        /// <summary>Turns what was typed into the address bar into an address or a search.</summary>
        public static string FromInput(string text, string searchPrefix)
        {
            text = text.Trim();
            if (text == "") return null;
            if (text.StartsWith("lotse:", StringComparison.OrdinalIgnoreCase) || IsWeb(text)) return text;
            bool hasSpace = text.IndexOf(' ') >= 0;
            string host = text.Split('/', '?', '#')[0];
            string name = host.Split(':')[0];
            int dot = name.LastIndexOf('.'), number;
            bool looksLikeHost = !hasSpace && ((dot > 0 && dot < name.Length - 2) || name == "localhost" ||
                (dot > 0 && int.TryParse(name.Substring(dot + 1), out number)));
            Uri uri;
            if (looksLikeHost)
            {
                bool local = name == "localhost" || name.StartsWith("192.168.") || name.StartsWith("10.") || name.StartsWith("172.") || name.EndsWith(".local") || name.EndsWith(".lan") || name.EndsWith(".box");
                string url = (local ? "http://" : "https://") + text;
                if (Uri.TryCreate(url, UriKind.Absolute, out uri)) return uri.AbsoluteUri;
            }
            return searchPrefix + Uri.EscapeDataString(text);
        }
    }
}
