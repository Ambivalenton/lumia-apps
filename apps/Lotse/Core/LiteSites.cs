using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace Lotse.Core
{
    /// <summary>Sends pages to the light edition of a site where one exists.</summary>
    public class LiteSites
    {
        class Site { public Regex From; public string To; }
        readonly List<Site> sites = new List<Site>();

        /// <summary>Each line: name | pattern | replacement. The list is a text file so it can change without new code.</summary>
        public LiteSites(string list)
        {
            foreach (var raw in list.Split('\n'))
            {
                string line = raw.Trim();
                if (line == "" || line[0] == '#') continue;
                var p = line.Split(new[] { " | " }, StringSplitOptions.None);
                if (p.Length == 3) sites.Add(new Site { From = new Regex(p[1].Trim(), RegexOptions.IgnoreCase), To = p[2].Trim() });
            }
        }

        static readonly HashSet<string> plain = new HashSet<string> { "wikipedia.org", "wiktionary.org", "duckduckgo.com" };

        /// <summary>Sites that show everything without their scripts and open much faster that way.</summary>
        public static bool WorksWithoutScripts(string url) { var engine = SearchEngine.Of(url); return engine != null ? engine.Id != "google" : plain.Contains(Urls.Site(Urls.Host(url))); }

        public int Count { get { return sites.Count; } }

        /// <summary>The light address, or null when the site has none (or this already is it).</summary>
        public string For(string url)
        {
            foreach (var site in sites)
            {
                if (!site.From.IsMatch(url)) continue;
                string lite = site.From.Replace(url, site.To, 1);
                return lite == url ? null : lite;
            }
            return null;
        }
    }
}
