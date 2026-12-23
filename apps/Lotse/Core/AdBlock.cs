using System;
using System.Collections.Generic;
using System.Text;

namespace Lotse.Core
{
    [Flags]
    public enum ResourceKind
    {
        Document = 1, Frame = 2, Script = 4, Style = 8, Image = 16, Request = 32, Media = 64, Font = 128, Other = 256, Popup = 512, Ping = 1024,
        Default = Frame | Script | Style | Image | Request | Media | Font | Other | Ping
    }

    /// <summary>Understands the network and hiding rules of EasyList-style filter lists.</summary>
    public class AdBlock
    {
        class Rule
        {
            public string Pattern;
            public bool HostAnchor, StartAnchor, EndAnchor, Important;
            public ResourceKind Kinds;
            public sbyte Party; // 1 only third-party, -1 only first-party
            public string[] On, NotOn;
        }

        class Index
        {
            public readonly HashSet<string> Hosts = new HashSet<string>(), ThirdPartyHosts = new HashSet<string>();
            public readonly Dictionary<string, List<Rule>> ByToken = new Dictionary<string, List<Rule>>();
            public readonly List<Rule> Rest = new List<Rule>();
        }

        readonly Index block = new Index(), allow = new Index();
        readonly Dictionary<string, List<string>> generic = new Dictionary<string, List<string>>();   // ".class" or "#id"
        readonly Dictionary<string, List<string>> specific = new Dictionary<string, List<string>>();  // by host
        readonly Dictionary<string, HashSet<string>> unhide = new Dictionary<string, HashSet<string>>();
        public int RuleCount { get; private set; }

        static bool Word(char c) { return (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '%'; }

        public void Add(string list)
        {
            int at = 0;
            while (at < list.Length)
            {
                int end = list.IndexOf('\n', at);
                if (end < 0) end = list.Length;
                string line = list.Substring(at, end - at).Trim();
                at = end + 1;
                if (line.Length < 4 || line[0] == '!' || line[0] == '[') continue;
                int hash = line.IndexOf('#');
                if (hash >= 0 && hash + 1 < line.Length)
                {
                    char next = line[hash + 1];
                    if (next == '#') { Hide(line.Substring(0, hash), line.Substring(hash + 2)); continue; }
                    if (next == '@' && line.IndexOf("#@#", StringComparison.Ordinal) == hash) { Unhide(line.Substring(0, hash), line.Substring(hash + 3)); continue; }
                    if (next == '?' || next == '$' || next == '%' || next == '@') continue;
                }
                Network(line);
            }
        }

        static bool Usable(string selector)
        {
            return selector.IndexOf(":has", StringComparison.Ordinal) < 0 && selector.IndexOf(":-", StringComparison.Ordinal) < 0 &&
                   selector.IndexOf(":style", StringComparison.Ordinal) < 0 && selector.IndexOf(":is(", StringComparison.Ordinal) < 0 &&
                   selector.IndexOf(":matches", StringComparison.Ordinal) < 0 && selector.IndexOf(":remove", StringComparison.Ordinal) < 0 &&
                   selector.IndexOf("+js", StringComparison.Ordinal) < 0 && selector.IndexOfAny(new[] { '{', '}', '<' }) < 0;
        }

        void Hide(string domains, string selector)
        {
            if (!Usable(selector)) return;
            RuleCount++;
            if (domains == "")
            {
                if (selector[0] != '.' && selector[0] != '#') return;
                int end = 1;
                while (end < selector.Length && (char.IsLetterOrDigit(selector[end]) || selector[end] == '-' || selector[end] == '_')) end++;
                List<string> list;
                string key = selector.Substring(0, end);
                if (!generic.TryGetValue(key, out list)) generic[key] = list = new List<string>(1);
                list.Add(selector);
                return;
            }
            foreach (var domain in domains.Split(','))
            {
                if (domain.StartsWith("~")) { Unhide(domain.Substring(1), selector); continue; }
                List<string> list;
                if (!specific.TryGetValue(domain, out list)) specific[domain] = list = new List<string>(1);
                list.Add(selector);
            }
        }

        void Unhide(string domains, string selector)
        {
            foreach (var domain in domains.Split(','))
            {
                HashSet<string> set;
                if (!unhide.TryGetValue(domain, out set)) unhide[domain] = set = new HashSet<string>();
                set.Add(selector);
            }
        }

        void Network(string line)
        {
            var index = block;
            if (line.StartsWith("@@")) { index = allow; line = line.Substring(2); }
            var rule = new Rule { Kinds = ResourceKind.Default };
            int dollar = line.LastIndexOf('$');
            if (dollar >= 0 && line.IndexOf('/', dollar) < 0)
            {
                if (!Options(rule, line.Substring(dollar + 1), index == allow)) return;
                line = line.Substring(0, dollar);
            }
            if (line.Length > 1 && line[0] == '/' && line[line.Length - 1] == '/') return; // regular expressions are too slow here
            if (line.StartsWith("||")) { rule.HostAnchor = true; line = line.Substring(2); }
            else if (line.StartsWith("|")) { rule.StartAnchor = true; line = line.Substring(1); }
            if (line.EndsWith("|")) { rule.EndAnchor = true; line = line.Substring(0, line.Length - 1); }
            line = line.Trim('*').ToLowerInvariant();
            if (line.Length == 0 && rule.On == null) return;
            rule.Pattern = line;
            RuleCount++;

            // Most rules just name a server. A set of names is far smaller than a rule object each.
            if (rule.HostAnchor && line.EndsWith("^") && rule.Kinds == ResourceKind.Default && rule.On == null && rule.NotOn == null && rule.Party >= 0 && !rule.Important)
            {
                string host = line.Substring(0, line.Length - 1);
                if (host.IndexOfAny(new[] { '/', '*', '^', ':' }) < 0) { (rule.Party == 1 ? index.ThirdPartyHosts : index.Hosts).Add(host); return; }
            }

            string token = Token(rule);
            if (token == null) { index.Rest.Add(rule); return; }
            List<Rule> list;
            if (!index.ByToken.TryGetValue(token, out list)) index.ByToken[token] = list = new List<Rule>(1);
            list.Add(rule);
        }

        static string Token(Rule rule)
        {
            string p = rule.Pattern, best = null;
            for (int i = 0; i < p.Length; i++)
            {
                if (!Word(p[i])) continue;
                int end = i;
                while (end < p.Length && Word(p[end])) end++;
                bool left = i > 0 ? p[i - 1] != '*' : rule.HostAnchor || rule.StartAnchor;
                bool right = end < p.Length ? p[end] != '*' : rule.EndAnchor;
                if (left && right && end - i >= 3 && (best == null || end - i > best.Length))
                {
                    string candidate = p.Substring(i, end - i);
                    if (candidate != "https" && candidate != "http" && candidate != "www" && candidate != "com") best = candidate;
                }
                i = end;
            }
            return best;
        }

        static bool Options(Rule rule, string text, bool exception)
        {
            ResourceKind only = 0, not = 0;
            foreach (var raw in text.Split(','))
            {
                string option = raw.Trim();
                bool negated = option.StartsWith("~");
                if (negated) option = option.Substring(1);
                ResourceKind kind = 0;
                if (option.StartsWith("domain=") || option.StartsWith("from="))
                {
                    var on = new List<string>();
                    var off = new List<string>();
                    foreach (var d in option.Substring(option.IndexOf('=') + 1).ToLowerInvariant().Split('|'))
                        if (d.StartsWith("~")) off.Add(d.Substring(1)); else on.Add(d);
                    if (on.Count > 0) rule.On = on.ToArray();
                    if (off.Count > 0) rule.NotOn = off.ToArray();
                    continue;
                }
                switch (option)
                {
                    case "third-party": case "3p": rule.Party = (sbyte)(negated ? -1 : 1); continue;
                    case "first-party": case "1p": rule.Party = (sbyte)(negated ? 1 : -1); continue;
                    case "important": rule.Important = true; continue;
                    case "match-case": case "": continue;
                    case "all": only |= ResourceKind.Default | ResourceKind.Document | ResourceKind.Popup; continue;
                    case "script": kind = ResourceKind.Script; break;
                    case "stylesheet": case "css": kind = ResourceKind.Style; break;
                    case "image": kind = ResourceKind.Image; break;
                    case "xmlhttprequest": case "xhr": kind = ResourceKind.Request; break;
                    case "subdocument": case "frame": kind = ResourceKind.Frame; break;
                    case "media": kind = ResourceKind.Media; break;
                    case "font": kind = ResourceKind.Font; break;
                    case "ping": case "beacon": kind = ResourceKind.Ping; break;
                    case "other": case "object": case "websocket": case "webrtc": kind = ResourceKind.Other; break;
                    case "popup": kind = ResourceKind.Popup; break;
                    case "document": case "doc": kind = ResourceKind.Document; break;
                    default: return false; // csp, redirect, removeparam, elemhide, ...
                }
                if (negated) not |= kind; else only |= kind;
            }
            rule.Kinds = (only != 0 ? only : ResourceKind.Default) & ~not;
            return rule.Kinds != 0;
        }

        static bool Under(string host, string domain)
        {
            return host.EndsWith(domain, StringComparison.Ordinal) && (host.Length == domain.Length || host[host.Length - domain.Length - 1] == '.');
        }

        static bool Listed(string[] domains, string host)
        {
            foreach (var d in domains) if (Under(host, d)) return true;
            return false;
        }

        /// <summary>Whether a request made by a page should not be sent.</summary>
        public bool Blocks(string url, string pageUrl, ResourceKind kind)
        {
            string host = Urls.Host(url), page = Urls.Host(pageUrl);
            if (host == "") return false;
            url = Urls.WithoutHash(url).ToLowerInvariant();
            bool third = Urls.Site(host) != Urls.Site(page);
            var tokens = new List<string>();
            for (int i = 0; i < url.Length; i++)
            {
                if (!Word(url[i])) continue;
                int end = i;
                while (end < url.Length && Word(url[end])) end++;
                if (end - i >= 3) tokens.Add(url.Substring(i, end - i));
                i = end;
            }
            bool important;
            if (!Match(block, tokens, url, host, page, third, kind, out important)) return false;
            bool ignored;
            return important || !Match(allow, tokens, url, host, page, third, kind, out ignored);
        }

        static bool Match(Index index, List<string> tokens, string url, string host, string page, bool third, ResourceKind kind, out bool important)
        {
            important = false;
            bool found = false;
            if ((kind & ResourceKind.Default) != 0)
                for (string h = host; ; )
                {
                    if (index.Hosts.Contains(h) || (third && index.ThirdPartyHosts.Contains(h))) { found = true; break; }
                    int dot = h.IndexOf('.');
                    if (dot < 0) break;
                    h = h.Substring(dot + 1);
                }
            foreach (var token in tokens)
            {
                List<Rule> rules;
                if (!index.ByToken.TryGetValue(token, out rules)) continue;
                foreach (var rule in rules)
                    if ((!found || rule.Important) && Matches(rule, url, host, page, third, kind)) { found = true; if (rule.Important) { important = true; return true; } }
            }
            if (!found)
                foreach (var rule in index.Rest)
                    if (Matches(rule, url, host, page, third, kind)) { important = rule.Important; return true; }
            return found;
        }

        static bool Matches(Rule rule, string url, string host, string page, bool third, ResourceKind kind)
        {
            if ((rule.Kinds & kind) == 0 || (rule.Party == 1 && !third) || (rule.Party == -1 && third)) return false;
            if (rule.On != null && !Listed(rule.On, page)) return false;
            if (rule.NotOn != null && Listed(rule.NotOn, page)) return false;
            string p = rule.Pattern;
            if (rule.HostAnchor)
            {
                int start = url.IndexOf("://", StringComparison.Ordinal) + 3, end = start + host.Length;
                for (int i = start; i < end; )
                {
                    if (Glob(p, 0, url, i, rule.EndAnchor)) return true;
                    int dot = url.IndexOf('.', i);
                    if (dot < 0 || dot >= end) return false;
                    i = dot + 1;
                }
                return false;
            }
            if (rule.StartAnchor) return Glob(p, 0, url, 0, rule.EndAnchor);
            if (p.Length == 0) return true;
            char first = p[0];
            for (int i = 0; i < url.Length; i++)
            {
                if (first != '^') { i = url.IndexOf(first, i); if (i < 0) return false; }
                if (Glob(p, 0, url, i, rule.EndAnchor)) return true;
            }
            return false;
        }

        static bool Glob(string p, int pi, string s, int si, bool toEnd)
        {
            int star = -1, mark = 0;
            while (true)
            {
                if (pi == p.Length)
                {
                    if (!toEnd || si == s.Length) return true;
                }
                else if (p[pi] == '*') { star = ++pi; mark = si; continue; }
                else if (si < s.Length)
                {
                    char c = s[si];
                    if (p[pi] == '^' ? !(Word(c) && c != '%' || c == '_' || c == '-' || c == '.' || c == '%') : p[pi] == c) { pi++; si++; continue; }
                }
                else if (p[pi] == '^') { pi++; continue; } // the separator also matches the end of the address
                if (star < 0 || mark >= s.Length) return false;
                pi = star;
                si = ++mark;
            }
        }

        /// <summary>Style rules that hide advertising. Names are the classes ("." prefix) and ids ("#") found in the page.</summary>
        public string HidingCss(string pageUrl, IEnumerable<string> names)
        {
            string host = Urls.Host(pageUrl);
            var css = new StringBuilder();
            var seen = new HashSet<string>();
            var keep = new HashSet<string>();
            for (string h = host; h != ""; )
            {
                HashSet<string> set;
                if (unhide.TryGetValue(h, out set)) keep.UnionWith(set);
                int dot = h.IndexOf('.');
                h = dot < 0 ? "" : h.Substring(dot + 1);
            }
            for (string h = host; h != ""; )
            {
                List<string> list;
                if (specific.TryGetValue(h, out list)) foreach (var s in list) Emit(css, s, seen, keep);
                int dot = h.IndexOf('.');
                h = dot < 0 ? "" : h.Substring(dot + 1);
            }
            foreach (var name in names)
            {
                List<string> list;
                if (generic.TryGetValue(name, out list)) foreach (var s in list) Emit(css, s, seen, keep);
            }
            return css.ToString();
        }

        // One rule per selector: Internet Explorer drops a whole rule when it does not know one selector in it.
        static void Emit(StringBuilder css, string selector, HashSet<string> seen, HashSet<string> keep)
        {
            if (!keep.Contains(selector) && seen.Add(selector)) css.Append(selector).Append("{display:none!important}\n");
        }
    }
}
