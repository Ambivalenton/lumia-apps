using System;
using System.Collections.Generic;
using System.Linq;

namespace Lotse.Core
{
    public class SearchEngine
    {
        public string Id, Name, Prefix;

        /// <summary>The first one is the light one and serves as a way out when another refuses.</summary>
        public static readonly SearchEngine[] All =
        {
            new SearchEngine { Id = "ddg", Name = "DuckDuckGo", Prefix = "https://html.duckduckgo.com/html/?kl=de-de&q=" },
            new SearchEngine { Id = "google", Name = "Google", Prefix = "https://www.google.de/search?q=" },
            new SearchEngine { Id = "bing", Name = "Bing", Prefix = "https://www.bing.com/search?setlang=de&q=" },
            new SearchEngine { Id = "brave", Name = "Brave", Prefix = "https://search.brave.com/search?q=" },
            new SearchEngine { Id = "yahoo", Name = "Yahoo", Prefix = "https://de.search.yahoo.com/search?p=" }
        };

        public static SearchEngine For(string id) { return All.FirstOrDefault(e => e.Id == id) ?? All[0]; }

        static bool Google(string host) { return host.StartsWith("www.google.") || host.StartsWith("google."); }

        /// <summary>The engine whose result page this is, or null.</summary>
        public static SearchEngine Of(string url)
        {
            string host = Urls.Host(url);
            if (Google(host)) return Path(url) == "/search" || Path(url).StartsWith("/sorry/") ? For("google") : null;
            string site = Urls.Site(host);
            return Query(url) == null ? null : All.FirstOrDefault(e => Urls.Site(Urls.Host(e.Prefix)) == site && (e.Id != "yahoo" || host.Contains("search.")));
        }

        static string Path(string url) { Uri u; return Uri.TryCreate(url, UriKind.Absolute, out u) ? u.AbsolutePath : ""; }

        /// <summary>What was searched for, still encoded as in the address.</summary>
        public static string Query(string url)
        {
            if (Path(url).StartsWith("/sorry/")) { string from = Parameter(url, "continue"); return from == null ? null : Query(Uri.UnescapeDataString(from)); }
            return Parameter(url, "q") ?? Parameter(url, "p");
        }

        static string Parameter(string url, string name)
        {
            url = Urls.WithoutHash(url);
            int at = url.IndexOf('?');
            if (at < 0) return null;
            string found = url.Substring(at + 1).Split('&').FirstOrDefault(p => p.StartsWith(name + "="));
            return found == null || found.Length == name.Length + 1 ? null : found.Substring(name.Length + 1);
        }

        /// <summary>
        /// Reads a start from outside: lotse:suche?q=words, or aktion=suche&amp;q=words as the app for the search key
        /// sends it, with or without an address in front. Null: not a search. Empty: open the search field.
        /// </summary>
        public static string FromOutside(string text)
        {
            text = (text ?? "").Replace("&amp;", "&");
            if (!text.StartsWith("lotse:suche", StringComparison.OrdinalIgnoreCase) && text.IndexOf("aktion=suche", StringComparison.OrdinalIgnoreCase) < 0) return null;
            string words = Parameter("?" + text.Substring(text.IndexOf('?') + 1), "q");
            if (words == null || words == "{searchTerms}") return "";
            words = words.Replace('+', ' ');
            try { words = Uri.UnescapeDataString(words); } catch (FormatException) { }
            return Uri.EscapeDataString(words.Trim());
        }

        /// <summary>Google asks for a proof that a human is searching.</summary>
        public static bool Refused(string url) { return Google(Urls.Host(url)) && Path(url).StartsWith("/sorry/"); }
    }
}
