using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Lotse.Core
{
    /// <summary>
    /// Rewrites current CSS so that Internet Explorer 11 can apply it: custom properties, nesting, layers,
    /// new selectors, colours and units are resolved, grids become flexible boxes.
    /// </summary>
    public class CssRewriter
    {
        class Decl { public string Name, Value; public bool Important; }
        class Rule
        {
            public string Media = "";              // "" or a complete media condition
            public string[] Selectors;             // null for a raw block such as @font-face
            public string Raw;
            public List<Decl> Decls = new List<Decl>();
            public List<Rule> Frames;              // for @keyframes
        }

        class Definition { public string Selector, Media, Value; }

        readonly Dictionary<string, List<Definition>> variables = new Dictionary<string, List<Definition>>();
        readonly Dictionary<string, List<Rule>> users = new Dictionary<string, List<Rule>>();
        readonly double viewportWidth, viewportHeight;

        public CssRewriter(double viewportWidth, double viewportHeight) { this.viewportWidth = viewportWidth; this.viewportHeight = viewportHeight; }

        public class Sheet { internal List<Rule_> Rules; public string Url; public List<string> Imports = new List<string>(); }
        internal class Rule_ { internal object Value; }

        // ---- parsing ----

        /// <summary>Reads a style sheet and remembers its variables. All sheets of a page must be read before any is written.</summary>
        public Sheet Read(string css, string url)
        {
            var sheet = new Sheet { Url = url };
            var rules = new List<Rule>();
            Block(StripComments(css), 0, css.Length, "", null, rules, sheet, 0);
            sheet.Rules = rules.Select(r => new Rule_ { Value = r }).ToList();
            foreach (var rule in rules)
            {
                if (rule.Selectors == null) continue;
                foreach (var d in rule.Decls)
                {
                    if (d.Name.StartsWith("--"))
                    {
                        List<Definition> list;
                        if (!variables.TryGetValue(d.Name, out list)) variables[d.Name] = list = new List<Definition>();
                        foreach (var s in rule.Selectors) list.Add(new Definition { Selector = s, Media = rule.Media, Value = d.Value });
                    }
                    else if (d.Value.IndexOf("var(", StringComparison.Ordinal) >= 0)
                        foreach (var name in VarNames(d.Value))
                        {
                            List<Rule> list;
                            if (!users.TryGetValue(name, out list)) users[name] = list = new List<Rule>();
                            if (list.Count == 0 || list[list.Count - 1] != rule) list.Add(rule);
                        }
                }
            }
            return sheet;
        }

        static string StripComments(string css)
        {
            int at = css.IndexOf("/*", StringComparison.Ordinal);
            if (at < 0) return css;
            var result = new StringBuilder(css.Length);
            int from = 0;
            char quote = '\0';
            for (int i = 0; i < css.Length; i++)
            {
                char c = css[i];
                if (quote != '\0') { if (c == '\\') i++; else if (c == quote || c == '\n') quote = '\0'; }
                else if (c == '"' || c == '\'') quote = c;
                else if (c == '/' && i + 1 < css.Length && css[i + 1] == '*')
                {
                    result.Append(css, from, i - from);
                    int end = css.IndexOf("*/", i + 2, StringComparison.Ordinal);
                    if (end < 0) return result.ToString();
                    i = end + 1;
                    from = end + 2;
                }
            }
            if (from < css.Length) result.Append(css, from, css.Length - from);
            return result.ToString();
        }

        /// <summary>Finds the next of the given characters outside of strings and brackets.</summary>
        static int Find(string s, int from, int end, string stops)
        {
            int depth = 0;
            for (int i = from; i < end; i++)
            {
                char c = s[i];
                if (c == '\\') { i++; continue; }
                if (c == '"' || c == '\'')
                {
                    int j = i + 1;
                    while (j < end && s[j] != c && s[j] != '\n') { if (s[j] == '\\') j++; j++; }
                    i = j;
                    continue;
                }
                if (depth == 0 && stops.IndexOf(c) >= 0) return i;
                if (c == '(' || c == '[')
                {
                    if (c == '(' && i >= 3 && string.Compare(s, i - 3, "url", 0, 3, StringComparison.OrdinalIgnoreCase) == 0)
                    {
                        int close = s.IndexOf(')', i);
                        int k = i + 1;
                        while (k < end && char.IsWhiteSpace(s[k])) k++;
                        if (close > 0 && close < end && k < end && s[k] != '"' && s[k] != '\'') { i = close; continue; }
                    }
                    depth++;
                }
                else if ((c == ')' || c == ']') && depth > 0) depth--;
            }
            return -1;
        }

        static int Closing(string s, int open, int end)
        {
            int depth = 0;
            for (int i = open; i < end; )
            {
                int next = Find(s, i, end, "{}");
                if (next < 0) return end;
                if (s[next] == '{') depth++;
                else if (--depth == 0) return next;
                i = next + 1;
            }
            return end;
        }

        void Block(string s, int at, int end, string media, string[] parents, List<Rule> rules, Sheet sheet, int depth)
        {
            if (end > s.Length) end = s.Length;
            Rule own = null;
            while (at < end)
            {
                while (at < end && (char.IsWhiteSpace(s[at]) || s[at] == ';' || s[at] == '}')) at++;
                if (at + 3 < end && s[at] == '<' && s[at + 1] == '!') { at += 4; continue; }
                if (at + 2 < end && s[at] == '-' && s[at + 1] == '-' && s[at + 2] == '>') { at += 3; continue; }
                if (at >= end) break;
                int stop = Find(s, at, end, parents == null ? "{;" : "{;}");
                // A nested "a:hover{}" and a declaration "color:red" only differ by what comes first, brace or semicolon.
                if (stop < 0 || s[stop] == ';' || s[stop] == '}')
                {
                    int to = stop < 0 ? end : stop;
                    string text = s.Substring(at, to - at).Trim();
                    at = to + 1;
                    if (text.StartsWith("@import", StringComparison.OrdinalIgnoreCase) && depth == 0) { if (sheet != null) sheet.Imports.Add(ImportUrl(text)); }
                    else if (parents != null && text != "" && text[0] != '@')
                    {
                        if (own == null) rules.Add(own = new Rule { Media = media, Selectors = parents });
                        Declare(own, text);
                    }
                    continue;
                }
                string head = s.Substring(at, stop - at).Trim();
                int close;
                if (parents != null && head.StartsWith("--") && head.IndexOf(':') > 0)
                {
                    // Custom property whose value is a block.
                    close = Closing(s, stop, end);
                    at = close + 1;
                    continue;
                }
                close = Closing(s, stop, end);
                int inner = stop + 1;
                at = close + 1;
                if (head.Length > 0 && head[0] == '@')
                {
                    int space = head.IndexOfAny(new[] { ' ', '(', '\t', '\n' });
                    string name = (space < 0 ? head : head.Substring(0, space)).ToLowerInvariant();
                    string condition = space < 0 ? "" : head.Substring(space).Trim();
                    switch (name)
                    {
                        case "@media":
                            string m = Media(condition);
                            if (m != null) Block(s, inner, close, Combine(media, m), parents, rules, null, depth + 1);
                            break;
                        case "@supports":
                            if (Supports(condition)) Block(s, inner, close, media, parents, rules, null, depth + 1);
                            break;
                        case "@layer": case "@scope": case "@starting-style":
                            if (name == "@layer") Block(s, inner, close, media, parents, rules, null, depth + 1);
                            break;
                        case "@container":
                            // The container is usually about as wide as the phone.
                            if (Fits(condition)) Block(s, inner, close, media, parents, rules, null, depth + 1);
                            break;
                        case "@keyframes": case "@-webkit-keyframes":
                            var frames = new List<Rule>();
                            Block(s, inner, close, "", null, frames, null, depth + 1);
                            rules.Add(new Rule { Media = media, Raw = "@keyframes " + condition, Frames = frames });
                            break;
                        case "@font-face":
                            rules.Add(new Rule { Media = media, Raw = "@font-face{" + Font(s.Substring(inner, close - inner)) + "}" });
                            break;
                        case "@property":
                            int initial = s.IndexOf("initial-value", inner, close - inner, StringComparison.Ordinal);
                            if (initial > 0)
                            {
                                int colon = s.IndexOf(':', initial), semi = s.IndexOfAny(new[] { ';', '}' }, initial);
                                if (colon > 0 && semi > colon)
                                {
                                    List<Definition> list;
                                    if (!variables.TryGetValue(condition, out list)) variables[condition] = list = new List<Definition>();
                                    list.Insert(0, new Definition { Selector = "*", Media = "", Value = s.Substring(colon + 1, semi - colon - 1).Trim() });
                                }
                            }
                            break;
                    }
                    continue;
                }
                var selectors = Selectors(head, parents);
                if (selectors.Length > 0) Block(s, inner, close, media, selectors, rules, null, depth + 1);
                own = null; // declarations after a nested rule keep their place
            }
        }

        static string ImportUrl(string text)
        {
            text = text.Substring(7).Trim();
            if (text.StartsWith("url(", StringComparison.OrdinalIgnoreCase)) { int c = text.IndexOf(')'); text = c < 0 ? "" : text.Substring(4, c - 4).Trim(); return text.Trim('"', '\''); }
            if (text.Length < 2) return "";
            int end = text.IndexOf(text[0], 1);
            return end < 0 ? "" : text.Substring(1, end - 1);
        }

        static void Declare(Rule rule, string text)
        {
            int colon = text.IndexOf(':');
            if (colon <= 0) return;
            string name = text.Substring(0, colon).Trim(), value = text.Substring(colon + 1).Trim();
            if (!name.StartsWith("--")) name = name.ToLowerInvariant();
            var d = new Decl { Name = name };
            int bang = value.LastIndexOf('!');
            if (bang >= 0 && value.Substring(bang + 1).Trim().ToLowerInvariant() == "important") { d.Important = true; value = value.Substring(0, bang).Trim(); }
            d.Value = value;
            rule.Decls.Add(d);
        }

        static string Combine(string a, string b)
        {
            if (a == "" || b == "") return a + b;
            if (a == b) return a;
            var all = new List<string>();
            foreach (var x in SplitTop(a, ',')) foreach (var y in SplitTop(b, ','))
            {
                string right = y;
                foreach (var type in new[] { "only screen and ", "screen and ", "all and " }) if (right.StartsWith(type)) right = right.Substring(type.Length);
                if (right == "screen" || right == "all") all.Add(x);
                else if (right.StartsWith("(")) all.Add(x + " and " + right);
                else if (x.StartsWith("(")) all.Add(right + " and " + x);
            }
            return all.Count == 0 ? "not all" : string.Join(",", all);
        }

        // ---- conditions ----

        /// <summary>Returns a condition the old engine understands, "" for always, null for never.</summary>
        string Media(string condition)
        {
            var parts = new List<string>();
            foreach (var raw in SplitTop(condition.ToLowerInvariant(), ','))
            {
                string part = raw.Trim();
                if (part.Contains("prefers-color-scheme"))
                {
                    if (part.Contains("dark")) { if (!part.StartsWith("not")) continue; part = "all"; }
                    part = RemoveFeature(part, "prefers-color-scheme");
                }
                if (part.Contains("prefers-reduced-motion")) { if (part.Contains("no-preference")) part = RemoveFeature(part, "prefers-reduced-motion"); else continue; }
                if (part.Contains("prefers-contrast") || part.Contains("forced-colors") || part.Contains("prefers-reduced-transparency") || part.Contains("display-mode")) continue;
                foreach (var pointer in new[] { "any-hover", "hover", "any-pointer", "pointer" })
                    if (part.Contains("(" + pointer))
                    {
                        // A touch screen: no hovering, coarse pointer.
                        bool matches = part.Contains(pointer + ":none") || part.Contains(pointer + ": none") || part.Contains(pointer + ":coarse") || part.Contains(pointer + ": coarse");
                        if (pointer.Contains("pointer") && part.Contains("none")) matches = false;
                        part = matches ? RemoveFeature(part, pointer) : null;
                        if (part == null) break;
                    }
                if (part == null) continue;
                part = Ranges(part);
                if (part == "" || part == "all" || part == "screen" || part == "only screen") return part == "all" || part == "" ? "" : "screen";
                parts.Add(part);
            }
            return parts.Count == 0 ? null : string.Join(",", parts);
        }

        static string RemoveFeature(string part, string feature)
        {
            int at = part.IndexOf("(" + feature, StringComparison.Ordinal);
            if (at < 0) return part;
            int end = part.IndexOf(')', at);
            if (end < 0) return part;
            string before = part.Substring(0, at).TrimEnd(), after = part.Substring(end + 1).TrimStart();
            if (before.EndsWith(" and")) before = before.Substring(0, before.Length - 4);
            else if (before == "and") before = "";
            if (before == "" && after.StartsWith("and ")) after = after.Substring(4);
            return (before + " " + after).Trim();
        }

        string Ranges(string part)
        {
            if (part.IndexOf('<') < 0 && part.IndexOf('>') < 0 && part.IndexOf("calc", StringComparison.Ordinal) < 0) return part;
            var result = new StringBuilder();
            int at = 0;
            while (at < part.Length)
            {
                int open = part.IndexOf('(', at);
                if (open < 0) { result.Append(part, at, part.Length - at); break; }
                int close = Match(part, open);
                result.Append(part, at, open - at);
                string inner = part.Substring(open + 1, close - open - 1);
                at = close + 1;
                if (inner.IndexOf('<') < 0 && inner.IndexOf('>') < 0) { result.Append('(').Append(inner).Append(')'); continue; }
                var pieces = new List<string>();
                var ops = new List<string>();
                int from = 0;
                for (int i = 0; i < inner.Length; i++)
                    if (inner[i] == '<' || inner[i] == '>')
                    {
                        pieces.Add(inner.Substring(from, i - from).Trim());
                        bool eq = i + 1 < inner.Length && inner[i + 1] == '=';
                        ops.Add(inner[i] + (eq ? "=" : ""));
                        if (eq) i++;
                        from = i + 1;
                    }
                pieces.Add(inner.Substring(from).Trim());
                var tests = new List<string>();
                for (int i = 0; i < ops.Count; i++)
                {
                    bool featureLeft = char.IsLetter(pieces[i][0]) && !pieces[i].StartsWith("calc");
                    string feature = featureLeft ? pieces[i] : pieces[i + 1], value = featureLeft ? pieces[i + 1] : pieces[i];
                    bool min = (ops[i][0] == '>') == featureLeft;
                    double px;
                    if (Length(value, out px)) value = Num(px + (ops[i].Length == 2 ? 0 : min ? 0.02 : -0.02)) + "px";
                    tests.Add("(" + (min ? "min-" : "max-") + feature + ":" + value + ")");
                }
                result.Append(string.Join(" and ", tests));
            }
            return result.ToString();
        }

        bool Fits(string condition)
        {
            int open = condition.IndexOf('(');
            if (open < 0) return false;
            string c = Ranges(condition.Substring(open).ToLowerInvariant()).Replace("inline-size", "width");
            foreach (var test in c.Split(new[] { " and " }, StringSplitOptions.None))
            {
                var kv = test.Trim().Trim('(', ')').Split(':');
                double px;
                if (kv.Length != 2 || !Length(kv[1].Trim(), out px)) return false;
                double width = viewportWidth - 32;
                if (kv[0].Trim() == "min-width" ? width < px : kv[0].Trim() == "max-width" ? width > px : true) return false;
            }
            return true;
        }

        static bool Supports(string condition)
        {
            // Everything this class can translate counts as supported.
            string c = condition.Trim().ToLowerInvariant();
            if (c.StartsWith("not ") || c.StartsWith("not(")) return !Supports(c.Substring(3));
            foreach (var no in new[] { "backdrop-filter", "-moz-appearance", "-webkit-hyphens", "subgrid", "animation-timeline", "selector(", "view-transition", "anchor-name", "font-variation-settings", "mask-image", "sticky" })
                if (c.Contains(no)) return false;
            return true;
        }

        // ---- selectors ----

        static List<string> SplitTop(string s, char separator)
        {
            var parts = new List<string>();
            int at = 0;
            while (true)
            {
                int i = Find(s, at, s.Length, separator.ToString());
                if (i < 0) { parts.Add(s.Substring(at).Trim()); return parts; }
                parts.Add(s.Substring(at, i - at).Trim());
                at = i + 1;
            }
        }

        static string[] Selectors(string head, string[] parents)
        {
            var result = new List<string>();
            foreach (var raw in SplitTop(head, ','))
            {
                if (raw == "") continue;
                foreach (var one in Expand(raw, 0))
                {
                    string s = one;
                    if (parents == null) { if (s.IndexOf('&') >= 0) s = s.Replace("&", ":root"); Accept(result, s); continue; }
                    foreach (var parent in parents)
                    {
                        if (s.IndexOf('&') >= 0) Accept(result, s.Replace("&", parent));
                        else Accept(result, parent + " " + s);
                        if (result.Count > 60) return result.ToArray();
                    }
                }
            }
            return result.ToArray();
        }

        static readonly HashSet<string> KnownPseudo = new HashSet<string>(("hover active focus visited link first-child last-child nth-child nth-last-child nth-of-type nth-last-of-type " +
            "only-child only-of-type first-of-type last-of-type not checked disabled enabled empty root target before after first-line first-letter selection valid invalid " +
            "required optional read-only indeterminate lang -ms-input-placeholder -ms-clear -ms-reveal -ms-expand -ms-fullscreen").Split(' '));

        static void Accept(List<string> result, string s)
        {
            s = s.Trim();
            if (s == ":host" || s == ":host()") s = ":root";
            for (int i = 0; i < s.Length; i++)
            {
                if (s[i] == '\\') { i++; continue; }
                if (s[i] == '[') { int c = s.IndexOf(']', i); if (c < 0) return; i = c; continue; }
                if (s[i] != ':') continue;
                int start = i;
                while (i < s.Length && s[i] == ':') i++;
                int end = i;
                while (end < s.Length && (char.IsLetterOrDigit(s[end]) || s[end] == '-')) end++;
                string name = s.Substring(i, end - i).ToLowerInvariant();
                if (name == "placeholder" || name == "-webkit-input-placeholder")
                {
                    s = s.Substring(0, start) + ":-ms-input-placeholder" + s.Substring(end);
                    end = start + 22;
                }
                else if (name == "any-link") { s = s.Substring(0, start) + ":link" + s.Substring(end); end = start + 5; }
                else if (!KnownPseudo.Contains(name)) return;
                i = end - 1;
            }
            // The [attr=value i] flag is unknown to the old engine; most values are written in the usual case anyway.
            if (s.Contains(" i]")) s = s.Replace(" i]", "]");
            result.Add(s);
        }

        static int Match(string s, int open)
        {
            int depth = 0;
            for (int i = open; i < s.Length; i++)
            {
                if (s[i] == '(') depth++;
                else if (s[i] == ')' && --depth == 0) return i;
            }
            return s.Length - 1;
        }

        /// <summary>Writes :is(a,b), :where(a,b) and :not(a,b) out in full.</summary>
        static IEnumerable<string> Expand(string s, int depth)
        {
            if (depth > 6) return new[] { s };
            foreach (var pseudo in new[] { ":is(", ":where(", ":-webkit-any(", ":matches(", ":host(" })
            {
                int at = s.IndexOf(pseudo, StringComparison.OrdinalIgnoreCase);
                if (at < 0) continue;
                int open = at + pseudo.Length - 1, close = Match(s, open);
                string before = s.Substring(0, at), after = s.Substring(close + 1);
                var all = new List<string>();
                foreach (var option in SplitTop(s.Substring(open + 1, close - open - 1), ','))
                {
                    if (option == "") continue;
                    bool insideNot = before.EndsWith(":not(");
                    bool tag = char.IsLetter(option[0]) && before.Length > 0 && (char.IsLetterOrDigit(before[before.Length - 1]) || ")]-_".IndexOf(before[before.Length - 1]) >= 0) && !insideNot;
                    string joined;
                    int cut = option.LastIndexOfAny(new[] { ' ', '>', '+', '~' });
                    if (tag)
                    {
                        // ".a:is(p)" must become "p.a"
                        int start = before.LastIndexOfAny(new[] { ' ', '>', '+', '~' }) + 1;
                        if (cut >= 0 || (start < before.Length && char.IsLetter(before[start]))) continue;
                        joined = before.Substring(0, start) + option + before.Substring(start) + after;
                    }
                    else if (cut >= 0 && before.TrimEnd() != "" && !before.EndsWith(" ")) continue;
                    else joined = before + option + after;
                    all.AddRange(Expand(joined, depth + 1));
                    if (all.Count > 40) break;
                }
                return all;
            }
            int not = s.IndexOf(":not(", StringComparison.OrdinalIgnoreCase);
            if (not >= 0)
            {
                var result = new StringBuilder();
                int at = 0;
                while (not >= 0)
                {
                    int close = Match(s, not + 4);
                    result.Append(s, at, not - at);
                    foreach (var option in SplitTop(s.Substring(not + 5, close - not - 5), ','))
                    {
                        // Only simple selectors may stand inside; leaving a condition out would match too much.
                        if (option.IndexOfAny(new[] { ' ', '>', '+', '~' }) >= 0 && option.IndexOf('[') < 0) return new string[0];
                        if (option.StartsWith(":not(")) return new string[0];
                        foreach (var unknown in new[] { ":focus-visible", ":focus-within", ":defined", ":popover-open", ":modal", ":fullscreen", ":placeholder-shown", ":autofill", ":user-invalid" })
                            if (option.Contains(unknown)) goto next;
                        // ":not(a.b)" is written as one simple selector if it can be.
                        if (Compound(option)) return new string[0];
                        result.Append(":not(").Append(option).Append(')');
                        next: ;
                    }
                    at = close + 1;
                    not = s.IndexOf(":not(", at, StringComparison.OrdinalIgnoreCase);
                }
                result.Append(s, at, s.Length - at);
                return new[] { result.ToString() };
            }
            return new[] { s };
        }

        static bool Compound(string s)
        {
            int parts = 0, depth = 0;
            for (int i = 0; i < s.Length; i++)
            {
                if (s[i] == '\\') { i++; continue; }
                if (s[i] == '(') depth++;
                else if (s[i] == ')') depth--;
                else if (depth == 0 && (i == 0 || s[i] == '.' || s[i] == '#' || s[i] == '[' || (s[i] == ':' && s[i - 1] != ':'))) parts++;
                if (s[i] == '[') { int c = s.IndexOf(']', i); if (c > 0) i = c; }
            }
            return parts > 1;
        }

        // ---- variables ----

        static List<string> VarNames(string value)
        {
            var names = new List<string>();
            int at = 0;
            while ((at = value.IndexOf("var(", at, StringComparison.Ordinal)) >= 0)
            {
                at += 4;
                int end = at;
                while (end < value.Length && value[end] != ',' && value[end] != ')') end++;
                names.Add(value.Substring(at, end - at).Trim());
            }
            return names;
        }

        static bool IsRoot(string s)
        {
            return s == ":root" || s == "html" || s == "body" || s == "*" || s == ":root:root" || s.EndsWith("*") || s == ":before" || s == ":after" || s == "::before" || s == "::after" ||
                   s == "[data-theme=light]" || s == "[data-theme=\"light\"]" || s == ".light" || s == "[data-bs-theme=light]" || s == "[data-color-mode=light]" || s == "[data-color-mode=\"light\"][data-light-theme=light]";
        }

        /// <summary>The value a variable most likely has: from the element's own rules, the page, else any definition.</summary>
        string Lookup(string name, Dictionary<string, string> local, string media)
        {
            string value;
            if (local != null && local.TryGetValue(name, out value)) return value;
            List<Definition> list;
            if (!variables.TryGetValue(name, out list)) return null;
            string root = null;
            foreach (var d in list)
                if (IsRoot(d.Selector) && (d.Media == "" || d.Media == media || Applies(d.Media))) root = d.Value;
            return root;
        }

        string AnyDefinition(string name)
        {
            List<Definition> list;
            if (!variables.TryGetValue(name, out list)) return null;
            foreach (var d in list)
                if (d.Selector.IndexOf("dark", StringComparison.OrdinalIgnoreCase) < 0 && d.Selector.IndexOf("contrast", StringComparison.OrdinalIgnoreCase) < 0 && Applies(d.Media)) return d.Value;
            return null;
        }

        /// <summary>Whether a media condition holds on this screen, as far as widths tell.</summary>
        bool Applies(string media)
        {
            if (media == "") return true;
            foreach (var query in SplitTop(media, ','))
            {
                if (query.Contains("print") || query.StartsWith("not")) continue;
                bool ok = true;
                foreach (var test in query.Split(new[] { " and " }, StringSplitOptions.None))
                {
                    var kv = test.Trim().Trim('(', ')').Split(':');
                    double px;
                    if (kv.Length != 2) continue;
                    string f = kv[0].Trim();
                    if (f == "orientation") { ok &= kv[1].Trim() == (viewportHeight >= viewportWidth ? "portrait" : "landscape"); continue; }
                    if (!Length(kv[1].Trim(), out px)) continue;
                    if (f == "min-width") ok &= viewportWidth >= px;
                    else if (f == "max-width") ok &= viewportWidth <= px;
                    else if (f == "min-height") ok &= viewportHeight >= px;
                    else if (f == "max-height") ok &= viewportHeight <= px;
                }
                if (ok) return true;
            }
            return false;
        }

        /// <summary>Replaces var(); null when a variable has no value, which makes the declaration void.</summary>
        string Resolve(string value, Dictionary<string, string> local, string media, int depth)
        {
            int at = value.IndexOf("var(", StringComparison.Ordinal);
            if (at < 0) return value;
            if (depth > 24) return null;
            var result = new StringBuilder();
            int from = 0;
            while (at >= 0)
            {
                if (at > 0 && (char.IsLetterOrDigit(value[at - 1]) || value[at - 1] == '-')) { at = value.IndexOf("var(", at + 4, StringComparison.Ordinal); continue; }
                int close = Match(value, at + 3);
                string inner = value.Substring(at + 4, close - at - 4);
                int comma = Find(inner, 0, inner.Length, ",");
                string name = (comma < 0 ? inner : inner.Substring(0, comma)).Trim();
                string found = Lookup(name, local, media);
                if (found == "initial") found = null;
                string resolved = found == null ? null : Resolve(found, local, media, depth + 1);
                if (resolved == null && comma >= 0) resolved = Resolve(inner.Substring(comma + 1).Trim(), local, media, depth + 1);
                if (resolved == null) { string any = AnyDefinition(name); if (any != null && any != "initial") resolved = Resolve(any, local, media, depth + 1); }
                if (resolved == null || result.Length > 20000) return null;
                result.Append(value, from, at - from).Append(resolved);
                from = close + 1;
                at = value.IndexOf("var(", from, StringComparison.Ordinal);
            }
            result.Append(value, from, value.Length - from);
            return result.ToString();
        }

        // ---- values ----

        static string Num(double d) { return Math.Round(d, 4).ToString("0.####", CultureInfo.InvariantCulture); }

        static bool Number(string s, out double d) { return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out d); }

        /// <summary>Calculates a length in pixels if it only depends on the screen, not on the parent element.</summary>
        bool Length(string s, out double px) { bool plain; return new Calculator(this, s).Run(out px, out plain); }

        class Calculator
        {
            readonly CssRewriter owner; readonly string s; int at; bool failed, unit;
            public Calculator(CssRewriter owner, string s) { this.owner = owner; this.s = s; }

            public bool Run(out double value, out bool plainNumber)
            {
                value = Sum();
                Skip();
                plainNumber = !unit;
                return !failed && at == s.Length && (unit || value == 0);
            }

            public bool RunNumber(out double value) { value = Sum(); Skip(); return !failed && at == s.Length; }

            void Skip() { while (at < s.Length && char.IsWhiteSpace(s[at])) at++; }

            double Sum()
            {
                double v = Product();
                while (!failed)
                {
                    Skip();
                    if (at >= s.Length || (s[at] != '+' && s[at] != '-')) return v;
                    char op = s[at++];
                    double r = Product();
                    v = op == '+' ? v + r : v - r;
                }
                return v;
            }

            double Product()
            {
                double v = Unit();
                while (!failed)
                {
                    Skip();
                    if (at >= s.Length || (s[at] != '*' && s[at] != '/')) return v;
                    char op = s[at++];
                    double r = Unit();
                    v = op == '*' ? v * r : v / r;
                }
                return v;
            }

            double Unit()
            {
                Skip();
                if (at >= s.Length) { failed = true; return 0; }
                if (s[at] == '(') { at++; double v = Sum(); Skip(); if (at < s.Length && s[at] == ')') at++; else failed = true; return v; }
                int start = at;
                if (char.IsLetter(s[at]))
                {
                    while (at < s.Length && (char.IsLetter(s[at]) || s[at] == '-')) at++;
                    string f = s.Substring(start, at - start).ToLowerInvariant();
                    if (at >= s.Length || s[at] != '(') { failed = true; return 0; }
                    var args = new List<double>();
                    do { at++; args.Add(Sum()); Skip(); } while (!failed && at < s.Length && s[at] == ',');
                    if (at < s.Length && s[at] == ')') at++; else failed = true;
                    if (f == "calc" && args.Count == 1) return args[0];
                    if (f == "min") return args.Min();
                    if (f == "max") return args.Max();
                    if (f == "clamp" && args.Count == 3) return Math.Max(args[0], Math.Min(args[1], args[2]));
                    if (f == "abs") return Math.Abs(args[0]);
                    failed = true;
                    return 0;
                }
                if (s[at] == '-' || s[at] == '+') at++;
                while (at < s.Length && (char.IsDigit(s[at]) || s[at] == '.')) at++;
                double n;
                if (at == start || !Number(s.Substring(start, at - start), out n)) { failed = true; return 0; }
                int us = at;
                while (at < s.Length && (char.IsLetter(s[at]) || s[at] == '%')) at++;
                if (us == at) return n;
                unit = true;
                switch (s.Substring(us, at - us).ToLowerInvariant())
                {
                    case "px": return n;
                    case "rem": case "em": return n * 16;
                    case "ch": case "ex": return n * 8;
                    case "vw": case "svw": case "lvw": case "dvw": case "cqw": case "cqi": case "vi": return n * owner.viewportWidth / 100;
                    case "vh": case "svh": case "lvh": case "dvh": case "vb": return n * owner.viewportHeight / 100;
                    case "vmin": return n * Math.Min(owner.viewportWidth, owner.viewportHeight) / 100;
                    case "vmax": return n * Math.Max(owner.viewportWidth, owner.viewportHeight) / 100;
                    case "pt": return n * 4 / 3;
                    case "in": return n * 96;
                    case "cm": return n * 37.795;
                    case "mm": return n * 3.7795;
                    default: failed = true; return 0;
                }
            }
        }

        static bool Has(string s, string part) { return s.IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0; }

        /// <summary>Rewrites functions the old engine does not know. Null means: leave the declaration out.</summary>
        string Value(string v)
        {
            if (v.IndexOf('(') < 0)
            {
                if (v.IndexOf('#') >= 0) v = HexColors(v);
                return Units(v);
            }
            if (Has(v, "env(") || Has(v, "constant("))
            {
                v = Replace(v, "env(", a => { int c = Find(a, 0, a.Length, ","); return c < 0 ? "0px" : a.Substring(c + 1).Trim(); });
                if (Has(v, "constant(")) return null;
            }
            if (Has(v, "light-dark(")) v = Replace(v, "light-dark(", a => SplitTop(a, ',')[0]);
            foreach (var f in new[] { "min(", "max(", "clamp(" })
                if (Has(v, f))
                {
                    v = Replace(v, f, a => Choose(f, a));
                    if (v == null) return null;
                }
            if (Has(v, "calc("))
                v = Replace(v, "calc(", a =>
                {
                    double number;
                    bool plain;
                    if (new Calculator(this, a).Run(out number, out plain) && !Has(a, "em") && !Has(a, "v")) return Num(number) + "px";
                    if (a.IndexOf("px", StringComparison.Ordinal) < 0 && a.IndexOf('%') < 0 && new Calculator(this, a).RunNumber(out number) && !a.Any(char.IsLetter)) return Num(number);
                    return "\u0001(" + a.Replace("calc(", "(") + ")";
                });
            if (v == null) return null;
            v = v.Replace("\u0001(", "calc(");
            foreach (var f in new[] { "color-mix(", "oklch(", "oklab(", "lch(", "lab(", "rgba(", "rgb(", "hsla(", "hsl(", "hwb(", "color(" })
                if (Has(v, f))
                {
                    v = Replace(v, f, a => { var c = Color(f.TrimEnd('('), a); return c == null ? null : c.Replace("(", "\u0002"); });
                    if (v == null) return null;
                }
            v = v.Replace('\u0002', '(');
            if (v.IndexOf('#') >= 0) v = HexColors(v);
            foreach (var no in new[] { "attr(", "round(", "image-set(", "conic-gradient(", "fit-content(", "linear(", "paint(", "minmax(", "sin(", "cos(" })
                if (Has(v, no) && !(no == "linear(" && Has(v, "gradient")) && !(no == "attr(" && v.StartsWith("attr(") && v.IndexOf(',') < 0)) return null;
            if (Has(v, "gradient(")) v = v.Replace(" in oklab", "").Replace(" in oklch", "").Replace(" in srgb", "");
            return Units(v);
        }

        string Choose(string f, string args)
        {
            double px;
            if (Length(f + args + ")", out px)) return Num(px) + "px";
            var parts = SplitTop(args, ',');
            // With percentages the exact choice depends on the parent. On a narrow screen the relative value is
            // the right one for min(), the absolute one for max().
            string relative = parts.FirstOrDefault(p => p.IndexOf('%') >= 0), absolute = parts.FirstOrDefault(p => p.IndexOf('%') < 0);
            string choice = f == "clamp(" ? (parts.Count == 3 ? parts[1] : null) : f == "min(" ? relative ?? parts[0] : absolute ?? parts[0];
            if (choice == null) return null;
            double n;
            return choice.IndexOfAny(new[] { '+', '*', '/' }) >= 0 || choice.IndexOf(" - ", StringComparison.Ordinal) >= 0 ? "calc(" + choice + ")" : Number(choice, out n) && n != 0 ? null : choice;
        }

        static string Replace(string v, string function, Func<string, string> with)
        {
            int at = 0;
            while ((at = v.IndexOf(function, at, StringComparison.OrdinalIgnoreCase)) >= 0)
            {
                if (at > 0 && (char.IsLetterOrDigit(v[at - 1]) || v[at - 1] == '-')) { at += function.Length; continue; }
                int open = at + function.Length - 1, close = Match(v, open);
                string args = v.Substring(open + 1, Math.Max(0, close - open - 1));
                // Innermost first, so that nested calls are already simple.
                if (Has(args, function)) args = Replace(args, function, with);
                string text = args == null ? null : with(args);
                if (text == null) return null;
                v = v.Substring(0, at) + text + v.Substring(close + 1);
                at += text.Length;
            }
            return v;
        }

        static string Units(string v)
        {
            foreach (var u in new[] { "dvh", "svh", "lvh" }) if (Has(v, u)) v = UnitSwap(v, u, "vh");
            foreach (var u in new[] { "dvw", "svw", "lvw", "cqw", "cqi" }) if (Has(v, u)) v = UnitSwap(v, u, "vw");
            return v;
        }

        static string UnitSwap(string v, string unit, string with)
        {
            int at = 0;
            while ((at = v.IndexOf(unit, at, StringComparison.OrdinalIgnoreCase)) >= 0)
            {
                bool isUnit = at > 0 && char.IsDigit(v[at - 1]) && (at + unit.Length == v.Length || !char.IsLetterOrDigit(v[at + unit.Length]));
                if (isUnit) v = v.Substring(0, at) + with + v.Substring(at + unit.Length);
                at += with.Length;
            }
            return v;
        }

        static bool IsHex(char c) { return (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F'); }

        static string HexColors(string v)
        {
            for (int i = v.IndexOf('#'); i >= 0; i = v.IndexOf('#', i + 1))
            {
                int end = i + 1;
                while (end < v.Length && IsHex(v[end])) end++;
                int n = end - i - 1;
                if ((n != 8 && n != 4) || (end < v.Length && (char.IsLetterOrDigit(v[end]) || v[end] == '-')) || (i > 0 && (v[i - 1] == '(' && Has(v, "url")))) continue;
                string h = v.Substring(i + 1, n);
                if (n == 4) h = string.Concat(h.Select(c => new string(c, 2)));
                var p = Enumerable.Range(0, 4).Select(k => Convert.ToInt32(h.Substring(k * 2, 2), 16)).ToArray();
                string text = "rgba(" + p[0] + "," + p[1] + "," + p[2] + "," + Num(p[3] / 255.0) + ")";
                v = v.Substring(0, i) + text + v.Substring(end);
                i += text.Length - 1;
            }
            return v;
        }

        // ---- colours ----

        static bool Part(string s, double full, out double d)
        {
            s = s.Trim();
            d = 0;
            if (s == "none") return true;
            if (s.EndsWith("deg")) s = s.Substring(0, s.Length - 3);
            else if (s.EndsWith("turn")) { bool t = Number(s.Substring(0, s.Length - 4), out d); d *= 360; return t; }
            if (s.EndsWith("%")) { bool ok = Number(s.Substring(0, s.Length - 1), out d); d = d / 100 * full; return ok; }
            return Number(s, out d);
        }

        static string Rgba(double r, double g, double b, double a)
        {
            Func<double, int> c = x => (int)Math.Round(Math.Max(0, Math.Min(255, x)));
            return a >= 0.999 ? "rgb(" + c(r) + "," + c(g) + "," + c(b) + ")" : "rgba(" + c(r) + "," + c(g) + "," + c(b) + "," + Num(Math.Max(0, a)) + ")";
        }

        string Color(string f, string args)
        {
            args = args.Trim().Replace("\u0002", "(");
            if (f == "color-mix") return Mix(args);
            if (args.StartsWith("from ")) return null;
            string alpha = null;
            int slash = args.LastIndexOf('/');
            if (slash >= 0) { alpha = args.Substring(slash + 1); args = args.Substring(0, slash); }
            var p = args.Split(args.IndexOf(',') >= 0 ? new[] { ',' } : new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).ToList();
            if (f == "color")
            {
                if (p.Count < 4) return null;
                p.RemoveAt(0);
            }
            if (p.Count == 1 && alpha == null && f.StartsWith("rgb")) return null;
            if (p.Count == 4) { alpha = p[3]; p.RemoveAt(3); }
            if (p.Count != 3) return null;
            double a = 1, x, y, z;
            if (alpha != null && !Part(alpha, 1, out a)) return null;
            double r, g, b;
            switch (f)
            {
                case "rgb": case "rgba":
                    if (!Part(p[0], 255, out x) || !Part(p[1], 255, out y) || !Part(p[2], 255, out z)) return null;
                    return Rgba(x, y, z, a);
                case "color":
                    if (!Part(p[0], 1, out x) || !Part(p[1], 1, out y) || !Part(p[2], 1, out z)) return null;
                    return Rgba(x * 255, y * 255, z * 255, a);
                case "hsl": case "hsla": case "hwb":
                    if (!Part(p[0], 360, out x) || !Part(p[1], 1, out y) || !Part(p[2], 1, out z)) return null;
                    if (p[1].IndexOf('%') < 0) y /= 100;
                    if (p[2].IndexOf('%') < 0) z /= 100;
                    if (f == "hwb") { Hsl(x, 1, .5, out r, out g, out b); double k = 1 - y - z; return Rgba((r * k + y) * 255, (g * k + y) * 255, (b * k + y) * 255, a); }
                    Hsl(x, y, z, out r, out g, out b);
                    return Rgba(r * 255, g * 255, b * 255, a);
                case "oklch":
                    if (!Part(p[0], 1, out x) || !Part(p[1], .4, out y) || !Part(p[2], 360, out z)) return null;
                    OkLab(x, y * Math.Cos(z * Math.PI / 180), y * Math.Sin(z * Math.PI / 180), out r, out g, out b);
                    return Rgba(r, g, b, a);
                case "oklab":
                    if (!Part(p[0], 1, out x) || !Part(p[1], .4, out y) || !Part(p[2], .4, out z)) return null;
                    OkLab(x, y, z, out r, out g, out b);
                    return Rgba(r, g, b, a);
                case "lab": case "lch":
                    if (!Part(p[0], 100, out x) || !Part(p[1], f == "lab" ? 125 : 150, out y) || !Part(p[2], f == "lab" ? 125 : 360, out z)) return null;
                    if (f == "lch") { double c = y, h = z * Math.PI / 180; y = c * Math.Cos(h); z = c * Math.Sin(h); }
                    Lab(x, y, z, out r, out g, out b);
                    return Rgba(r, g, b, a);
            }
            return null;
        }

        static void Hsl(double h, double s, double l, out double r, out double g, out double b)
        {
            h = ((h % 360) + 360) % 360 / 30;
            double a = s * Math.Min(l, 1 - l);
            Func<double, double> f = n => { double k = (n + h) % 12; return l - a * Math.Max(-1, Math.Min(Math.Min(k - 3, 9 - k), 1)); };
            r = f(0); g = f(8); b = f(4);
        }

        static double Gamma(double c) { c = c <= .0031308 ? 12.92 * c : 1.055 * Math.Pow(c, 1 / 2.4) - .055; return c * 255; }

        static void OkLab(double L, double A, double B, out double r, out double g, out double b)
        {
            double l = Math.Pow(L + .3963377774 * A + .2158037573 * B, 3), m = Math.Pow(L - .1055613458 * A - .0638541728 * B, 3), s = Math.Pow(L - .0894841775 * A - 1.291485548 * B, 3);
            r = Gamma(4.0767416621 * l - 3.3077115913 * m + .2309699292 * s);
            g = Gamma(-1.2684380046 * l + 2.6097574011 * m - .3413193965 * s);
            b = Gamma(-.0041960863 * l - .7034186147 * m + 1.707614701 * s);
        }

        static void Lab(double L, double A, double B, out double r, out double g, out double b)
        {
            double fy = (L + 16) / 116, fx = fy + A / 500, fz = fy - B / 200;
            Func<double, double> f = t => t * t * t > .008856 ? t * t * t : (116 * t - 16) / 903.3;
            double x = .9643 * f(fx), y = f(fy), z = .8251 * f(fz); // D50
            r = Gamma(3.1338561 * x - 1.6168667 * y - .4906146 * z);
            g = Gamma(-.9787684 * x + 1.9161415 * y + .033454 * z);
            b = Gamma(.0719453 * x - .2289914 * y + 1.4052427 * z);
        }

        double[] Rgb(string color)
        {
            color = color.Trim();
            if (color == "transparent") return new double[] { 0, 0, 0, 0 };
            if (color == "white") return new double[] { 255, 255, 255, 1 };
            if (color == "black") return new double[] { 0, 0, 0, 1 };
            if (color.StartsWith("#"))
            {
                string h = color.Substring(1);
                if (h.Length == 3 || h.Length == 4) h = string.Concat(h.Select(c => new string(c, 2)));
                if ((h.Length != 6 && h.Length != 8) || !h.All(IsHex)) return null;
                var v = new double[] { 0, 0, 0, 1 };
                for (int i = 0; i < h.Length / 2; i++) v[i] = Convert.ToInt32(h.Substring(i * 2, 2), 16) / (i == 3 ? 255.0 : 1);
                return v;
            }
            int open = color.IndexOf('(');
            if (open < 0 || !color.EndsWith(")")) return null;
            string done = Color(color.Substring(0, open).ToLowerInvariant(), color.Substring(open + 1, color.Length - open - 2));
            if (done == null) return null;
            var p = done.Substring(done.IndexOf('(') + 1).TrimEnd(')').Split(',').Select(x => double.Parse(x, CultureInfo.InvariantCulture)).ToList();
            if (p.Count == 3) p.Add(1);
            return p.ToArray();
        }

        string Mix(string args)
        {
            var parts = SplitTop(args, ',');
            if (parts.Count != 3) return null;
            var weights = new double[] { -1, -1 };
            var colors = new double[2][];
            for (int i = 0; i < 2; i++)
            {
                string c = parts[i + 1];
                int space = c.LastIndexOf(' ');
                if (space > 0 && c.EndsWith("%")) { if (!Part(c.Substring(space), 1, out weights[i])) return null; c = c.Substring(0, space); }
                colors[i] = Rgb(c);
            }
            if (weights[0] < 0 && weights[1] < 0) weights[0] = weights[1] = .5;
            else if (weights[0] < 0) weights[0] = 1 - weights[1];
            else if (weights[1] < 0) weights[1] = 1 - weights[0];
            if (colors[0] == null || colors[1] == null) return parts[1].IndexOf("currentcolor", StringComparison.OrdinalIgnoreCase) >= 0 ? "currentColor" : null;
            double total = weights[0] + weights[1];
            if (total <= 0) return null;
            double w = weights[0] / total, a = colors[0][3] * w + colors[1][3] * (1 - w);
            var mixed = new double[3];
            for (int i = 0; i < 3; i++) mixed[i] = a == 0 ? 0 : (colors[0][i] * colors[0][3] * w + colors[1][i] * colors[1][3] * (1 - w)) / a;
            return Rgba(mixed[0], mixed[1], mixed[2], a * Math.Min(1, total));
        }

        // ---- writing ----

        /// <summary>url: maps an absolute address and the property name to the address the page should load.</summary>
        public string Write(Sheet sheet, Func<string, string, string> url)
        {
            var css = new StringBuilder();
            string open = "";
            int extra = 0;
            foreach (Rule rule in sheet.Rules.Select(r => (Rule)r.Value))
            {
                var text = new StringBuilder();
                if (rule.Frames != null)
                {
                    text.Append(rule.Raw).Append('{');
                    foreach (var frame in rule.Frames)
                        if (frame.Selectors != null) Emit(text, string.Join(",", frame.Selectors), Translate(frame, null, sheet.Url, url));
                    text.Append("}\n");
                }
                else if (rule.Raw != null) text.Append(FixUrls(rule.Raw, sheet.Url, "font-face", url)).Append('\n');
                else
                {
                    var local = new Dictionary<string, string>();
                    foreach (var d in rule.Decls) if (d.Name.StartsWith("--")) local[d.Name] = d.Value;
                    WriteRule(text, rule, rule.Selectors, local, sheet.Url, url);
                    if (local.Count > 0 && extra < 3000) extra += Variants(text, rule, local, sheet.Url, url);
                }
                if (text.Length == 0) continue;
                if (rule.Media != open)
                {
                    if (open != "") css.Append("}\n");
                    open = rule.Media;
                    if (open != "") css.Append("@media ").Append(open).Append("{\n");
                }
                css.Append(text);
            }
            if (open != "") css.Append("}\n");
            return css.ToString();
        }

        void WriteRule(StringBuilder text, Rule rule, string[] selectors, Dictionary<string, string> local, string sheetUrl, Func<string, string, string> url)
        {
            var body = Translate(rule, local, sheetUrl, url);
            Emit(text, string.Join(",", selectors), body);
            Layout(text, rule, selectors, local);
        }

        static void Emit(StringBuilder text, string selector, string body)
        {
            if (body != "" && selector != "") text.Append(selector).Append('{').Append(body).Append("}\n");
        }

        /// <summary>
        /// ".btn{color:var(--c)}" plus ".btn-primary{--c:red}" needs ".btn-primary.btn{color:red}", because the
        /// old engine cannot look the value up per element.
        /// </summary>
        int Variants(StringBuilder text, Rule definer, Dictionary<string, string> local, string sheetUrl, Func<string, string, string> url)
        {
            int count = 0;
            var simple = definer.Selectors.Where(s => !IsRoot(s) && s.IndexOfAny(new[] { ' ', '>', '+', '~', ':' }) < 0 && !Has(s, "dark")).Take(6).ToArray();
            if (simple.Length == 0) return 0;
            var done = new HashSet<Rule>();
            foreach (var name in local.Keys)
            {
                List<Rule> list;
                if (!users.TryGetValue(name, out list)) continue;
                foreach (var user in list)
                {
                    if (user == definer || !done.Add(user) || count > 40) continue;
                    var combined = new List<string>();
                    foreach (var u in user.Selectors)
                    {
                        if (u.IndexOfAny(new[] { ' ', '>', '+', '~' }) >= 0 || !(u[0] == '.' || u[0] == '[')) continue;
                        foreach (var s in simple) if (u != s) combined.Add(s + u);
                    }
                    if (combined.Count == 0 || combined.Count > 40) continue;
                    var own = new Dictionary<string, string>(local);
                    foreach (var d in user.Decls) if (d.Name.StartsWith("--") && !own.ContainsKey(d.Name)) own[d.Name] = d.Value;
                    var part = new Rule { Selectors = combined.ToArray() };
                    part.Decls.AddRange(user.Decls.Where(d => !d.Name.StartsWith("--") && VarNames(d.Value).Any(local.ContainsKey)));
                    string body = Translate(part, own, sheetUrl, url);
                    if (body == "") continue;
                    Emit(text, string.Join(",", combined), body);
                    count++;
                }
            }
            return count;
        }

        static readonly Dictionary<string, string[]> Logical = new Dictionary<string, string[]>
        {
            { "margin-inline", new[] { "margin-left", "margin-right" } }, { "margin-block", new[] { "margin-top", "margin-bottom" } },
            { "padding-inline", new[] { "padding-left", "padding-right" } }, { "padding-block", new[] { "padding-top", "padding-bottom" } },
            { "inset-inline", new[] { "left", "right" } }, { "inset-block", new[] { "top", "bottom" } }, { "inset", new[] { "top", "right", "bottom", "left" } },
            { "border-inline", new[] { "border-left", "border-right" } }, { "border-block", new[] { "border-top", "border-bottom" } }
        };

        static readonly Dictionary<string, string> Renamed = new Dictionary<string, string>
        {
            { "margin-inline-start", "margin-left" }, { "margin-inline-end", "margin-right" }, { "margin-block-start", "margin-top" }, { "margin-block-end", "margin-bottom" },
            { "padding-inline-start", "padding-left" }, { "padding-inline-end", "padding-right" }, { "padding-block-start", "padding-top" }, { "padding-block-end", "padding-bottom" },
            { "inset-inline-start", "left" }, { "inset-inline-end", "right" }, { "inset-block-start", "top" }, { "inset-block-end", "bottom" },
            { "border-inline-start", "border-left" }, { "border-inline-end", "border-right" }, { "border-block-start", "border-top" }, { "border-block-end", "border-bottom" },
            { "inline-size", "width" }, { "block-size", "height" }, { "max-inline-size", "max-width" }, { "min-inline-size", "min-width" }, { "max-block-size", "max-height" }, { "min-block-size", "min-height" },
            { "overflow-wrap", "word-wrap" }, { "user-select", "-ms-user-select" }, { "hyphens", "-ms-hyphens" }, { "text-size-adjust", "-ms-text-size-adjust" }, { "background-clip", "background-clip" }
        };

        string Translate(Rule rule, Dictionary<string, string> local, string sheetUrl, Func<string, string, string> url)
        {
            var body = new StringBuilder();
            // Text filled with a picture is not possible; without this it would be invisible.
            bool filled = rule.Decls.Any(d => d.Name.EndsWith("background-clip") && d.Value.Trim() == "text");
            // Icons cut out of a coloured box: without masks the box would show as a square, so the shape itself is drawn.
            bool masked = false;
            foreach (var d in rule.Decls)
            {
                string name = d.Name, value = d.Value;
                if (name.StartsWith("-webkit-mask")) name = name.Substring(8);
                if (name.StartsWith("mask"))
                {
                    if (name == "mask" || name == "mask-image")
                    {
                        string shape = Resolve(value, local, rule.Media, 0);
                        if (masked || shape == null || shape.IndexOf("url(", StringComparison.OrdinalIgnoreCase) < 0) continue;
                        if (!masked) body.Append("background-color:transparent!important;");
                        masked = true;
                        name = name == "mask" ? "background" : "background-image";
                        value = shape;
                        if (name == "background") { Append(body, name, FixUrls(Value(value) ?? value, sheetUrl, name, url) , false); body.Append("background-color:transparent!important;"); continue; }
                    }
                    else if (name == "mask-size" || name == "mask-position" || name == "mask-repeat") name = "background" + name.Substring(4);
                    else continue;
                }
                else if (masked && name == "background-color") continue;
                if (filled && (name == "color" || name.Contains("background"))) continue;
                if (name.StartsWith("--") || value == "" || name[0] == '*' || name[0] == '_') continue;
                if (name.StartsWith("grid") || name == "gap" || name == "row-gap" || name == "column-gap" || name == "aspect-ratio" || name == "container-type" || name == "content-visibility") continue;
                value = Resolve(value, local, rule.Media, 0);
                if (value == null) continue;
                value = Value(value);
                if (string.IsNullOrWhiteSpace(value) || value.Length > 100000) continue;
                string lower = value.ToLowerInvariant();
                if (name == "display")
                {
                    if (lower == "grid") value = "block";
                    else if (lower == "inline-grid") value = "inline-block";
                    else if (lower == "flow-root" || lower == "contents") value = "block";
                }
                // This engine skips animations without duration, also when their last picture should stay.
                else if (name.EndsWith("animation-duration") && (lower == "0s" || lower == "0ms")) value = "1ms";
                else if (name == "position" && lower == "sticky") value = "relative";
                else if ((name == "width" || name == "height" || name == "min-width" || name == "max-width" || name == "min-height" || name == "max-height") &&
                         (lower.Contains("-content") || lower.Contains("fill-available") || lower == "stretch"))
                {
                    if (name == "width" && lower.Contains("max-content")) { name = "white-space"; value = "nowrap"; }
                    else if (name == "width" || name == "height") value = "auto";
                    else continue;
                }
                else if (name == "overflow" || name == "overflow-x" || name == "overflow-y") value = lower.Replace("clip", "hidden").Replace("overlay", "auto");
                else if (name == "overflow" && value.Contains(" ")) continue;
                else if (name == "word-break" && lower == "break-word") { name = "word-wrap"; }
                else if (name == "-webkit-text-fill-color") continue;
                else if ((name == "align-items" || name == "justify-content" || name == "align-self" || name == "align-content") && (lower == "start" || lower == "end")) value = "flex-" + lower;
                else if (name == "justify-content" && lower == "space-evenly") value = "space-around";
                else if (name == "place-items") { name = "align-items"; value = lower.Split(' ')[0].Replace("start", "flex-start").Replace("end", "flex-end"); }
                else if (name == "place-content") { name = "justify-content"; value = lower.Split(' ').Last(); }
                else if (name == "text-align" && (lower == "start" || lower == "end")) value = lower == "start" ? "left" : "right";
                else if (name == "content" && value.Contains(" / ")) value = value.Substring(0, value.LastIndexOf(" / ", StringComparison.Ordinal));
                else if (name == "flex" && lower.Split(' ').Length == 1 && lower != "none" && lower != "auto" && lower != "initial") { double g; if (Number(lower, out g)) value = lower + " 1 0%"; }
                if (name == "flex" && lower.Contains("calc("))
                {
                    var f = SplitSpaces(value);
                    int basis = f.FindIndex(x => x.IndexOf("calc(", StringComparison.OrdinalIgnoreCase) >= 0);
                    Append(body, "flex", (basis > 0 ? f[0] : "1") + " " + (basis > 1 ? f[1] : "1") + " auto", d.Important);
                    name = "flex-basis";
                    value = f[basis];
                }
                if (value.IndexOf("url(", StringComparison.OrdinalIgnoreCase) >= 0) value = FixUrls(value, sheetUrl, name, url);

                string[] sides;
                string renamed;
                if (Logical.TryGetValue(name, out sides))
                {
                    if (name.StartsWith("border")) { foreach (var side in sides) Append(body, side, value, d.Important); continue; }
                    var v = SplitSpaces(value);
                    for (int i = 0; i < sides.Length; i++)
                        Append(body, sides[i], sides.Length == 2 ? v[Math.Min(i, v.Count - 1)] : v[i < v.Count ? i : i == 3 && v.Count > 1 ? 1 : i == 2 ? 0 : 0], d.Important);
                    continue;
                }
                if (Renamed.TryGetValue(name, out renamed)) name = renamed;
                Append(body, name, value, d.Important);
            }
            return body.ToString();
        }

        static void Append(StringBuilder body, string name, string value, bool important)
        {
            body.Append(name).Append(':').Append(value).Append(important ? "!important;" : ";");
        }

        static List<string> SplitSpaces(string v) { var p = SplitTop(v.Trim(), ' '); p.RemoveAll(x => x == ""); if (p.Count == 0) p.Add("0"); return p; }

        string Get(Rule rule, string name, Dictionary<string, string> local)
        {
            string found = null;
            foreach (var d in rule.Decls) if (d.Name == name) found = d.Value;
            if (found == null) return null;
            found = Resolve(found, local, rule.Media, 0);
            return found;
        }

        /// <summary>Imitates gaps and simple grids with flexible boxes and margins.</summary>
        void Layout(StringBuilder text, Rule rule, string[] selectors, Dictionary<string, string> local)
        {
            string columns = Get(rule, "grid-template-columns", local), gap = Get(rule, "gap", local) ?? Get(rule, "grid-gap", local);
            string columnGap = Get(rule, "column-gap", local), rowGap = Get(rule, "row-gap", local), display = Get(rule, "display", local);
            if (columns == null && gap == null && columnGap == null && rowGap == null) return;
            if (gap != null) { var g = SplitSpaces(gap); if (rowGap == null) rowGap = g[0]; if (columnGap == null) columnGap = g[g.Count - 1]; }
            double x = 0, y = 0;
            if (columnGap != null) Length(columnGap, out x);
            if (rowGap != null) Length(rowGap, out y);
            bool grid = columns != null || (display != null && display.Contains("grid"));
            Func<string, string> each = suffix => string.Join(",", selectors.Where(s => !s.Contains(":before") && !s.Contains(":after")).Select(s => s + suffix));
            if (each("") == "") return;
            if (!grid)
            {
                if (display == null || !display.Contains("flex")) { if (x + y == 0) return; }
                bool column = (Get(rule, "flex-direction", local) ?? Get(rule, "flex-flow", local) ?? "").Contains("column");
                bool wrap = (Get(rule, "flex-wrap", local) ?? Get(rule, "flex-flow", local) ?? "").Contains("wrap");
                if (display == null && Get(rule, "flex-direction", local) == null) return; // direction unknown
                if (column) { if (y > 0) Emit(text, each(">*+*"), "margin-top:" + Num(y) + "px"); }
                else
                {
                    if (x > 0) Emit(text, each(">*+*"), "margin-left:" + Num(x) + "px");
                    if (wrap && y > 0) Emit(text, each(">*"), "margin-bottom:" + Num(y / 2) + "px");
                }
                return;
            }
            if (columns == null || columns == "none") { if (y > 0) Emit(text, each(">*+*"), "margin-top:" + Num(y) + "px"); return; }
            string areas = Get(rule, "grid-template-areas", local);
            if (areas != null && areas.Count(c => c == '"' || c == '\'') == 2)
            {
                // A single row of named places, mostly a button with a picture beside its text.
                Emit(text, each(""), "display:" + (display == "inline-grid" ? "inline-flex" : "flex") + (x > 0 ? "" : ";flex-wrap:nowrap"));
                if (x > 0) Emit(text, each(">*+*"), "margin-left:" + Num(x) + "px");
                return;
            }
            if (areas != null || columns.Contains("[") || columns.Contains("subgrid")) return;

            var tracks = new List<string>();
            foreach (var part in SplitSpaces(columns))
            {
                if (!part.StartsWith("repeat(")) { tracks.Add(part); continue; }
                var a = SplitTop(part.Substring(7, part.Length - 8), ',');
                if (a.Count < 2) return;
                string size = string.Join(",", a.Skip(1));
                int times;
                if (int.TryParse(a[0], out times)) { for (int i = 0; i < times && i < 24; i++) tracks.AddRange(SplitSpaces(size)); continue; }
                double min;
                string wanted = size.StartsWith("minmax(") ? SplitTop(size.Substring(7), ',')[0] : size;
                if (!Length(wanted, out min) && !Length(Value(wanted) ?? "", out min)) min = viewportWidth;
                int fit = Math.Max(1, (int)((viewportWidth - 24 + x) / (min + x)));
                for (int i = 0; i < fit; i++) tracks.Add("1fr");
            }
            if (tracks.Count <= 1 || tracks.Count > 12) { if (y > 0) Emit(text, each(">*+*"), "margin-top:" + Num(y) + "px"); return; }
            double fr = 0, used = x * (tracks.Count - 1);
            foreach (var t in tracks)
            {
                double n;
                string s = t.StartsWith("minmax(") ? SplitTop(t.Substring(7).TrimEnd(')'), ',').Last() : t;
                if (s.EndsWith("fr") && Number(s.Substring(0, s.Length - 2), out n)) fr += n;
                else if (Length(s, out n)) used += n;
            }
            Emit(text, each(""), "display:flex;flex-wrap:" + (tracks.Contains("auto") ? "nowrap" : "wrap"));
            for (int i = 0; i < tracks.Count; i++)
            {
                double n;
                string t = tracks[i].StartsWith("minmax(") ? SplitTop(tracks[i].Substring(7).TrimEnd(')'), ',').Last() : tracks[i], size;
                // The engine ignores calc() inside of flex, but not as width.
                if (t.EndsWith("fr") && Number(t.Substring(0, t.Length - 2), out n)) size = tracks.Contains("auto") ? "flex:1 1 0%;min-width:0" : "flex:0 0 auto;width:calc(" + Num(n / fr * 100) + "% - " + Num(used * n / fr + .5) + "px)";
                else if (Length(t, out n)) size = "flex:0 0 auto;width:" + Num(n) + "px";
                else size = "flex:0 1 auto;min-width:0";
                string box = size + ";box-sizing:border-box;" +
                    "margin-left:" + (i == 0 ? "0" : Num(x) + "px") + ";margin-bottom:" + Num(y) + "px";
                Emit(text, each(">*:nth-child(" + tracks.Count + "n+" + (i + 1) + ")"), box);
            }
        }

        static string FixUrls(string value, string sheetUrl, string property, Func<string, string, string> url)
        {
            var result = new StringBuilder();
            int at = 0;
            while (true)
            {
                int i = value.IndexOf("url(", at, StringComparison.OrdinalIgnoreCase);
                if (i < 0) break;
                int start = i + 4;
                while (start < value.Length && char.IsWhiteSpace(value[start])) start++;
                int end;
                string link;
                if (start < value.Length && (value[start] == '"' || value[start] == '\''))
                {
                    end = start + 1;
                    while (end < value.Length && value[end] != value[start]) end += value[end] == '\\' ? 2 : 1;
                    if (end >= value.Length) break;
                    link = value.Substring(start + 1, end - start - 1).Replace("\\\"", "\"").Replace("\\'", "'").Replace("\\\n", "");
                    end = value.IndexOf(')', end);
                }
                else { end = value.IndexOf(')', start); link = end < 0 ? "" : value.Substring(start, end - start).Trim(); }
                if (end < 0) break;
                result.Append(value, at, i - at);
                string absolute = link.StartsWith("data:", StringComparison.OrdinalIgnoreCase) || link.StartsWith("#") ? null : Urls.Resolve(sheetUrl, link);
                string mapped = absolute == null ? Drawing(link) : url(absolute, property);
                result.Append("url(\"").Append(mapped.Replace("\"", "%22").Replace("\n", "")).Append("\")");
                at = end + 1;
            }
            return result.Append(value, at, value.Length - at).ToString();
        }

        /// <summary>
        /// WOFF2 is unknown to the old engine. Another kind is better when there is one, otherwise the app converts it to TrueType.
        /// </summary>
        static string Font(string body)
        {
            if (body.IndexOf("woff2", StringComparison.OrdinalIgnoreCase) < 0) return body;
            var result = new StringBuilder();
            foreach (var part in SplitTop(body, ';'))
            {
                if (part.Trim() == "") continue;
                int colon = part.IndexOf(':');
                if (colon < 0 || part.Substring(0, colon).Trim().ToLowerInvariant() != "src") { result.Append(part.Trim()).Append(';'); continue; }
                List<string> old = new List<string>(), converted = new List<string>();
                foreach (var item in SplitTop(part.Substring(colon + 1), ','))
                {
                    string source = item.Trim(), lower = source.ToLowerInvariant();
                    int hint = lower.IndexOf("format(", StringComparison.Ordinal);
                    string kind = hint < 0 ? lower.Contains(".woff2") ? "woff2" : "" : lower.Substring(hint);
                    if (kind.Contains("woff2")) converted.Add((hint < 0 ? source : source.Substring(0, hint).TrimEnd()) + " format(\"truetype\")");
                    else old.Add(source);
                }
                bool other = old.Any(o => o.IndexOf("url(", StringComparison.OrdinalIgnoreCase) >= 0 && o.IndexOf("embedded-opentype", StringComparison.OrdinalIgnoreCase) < 0 && o.IndexOf("svg", StringComparison.OrdinalIgnoreCase) < 0);
                if (!other) old.AddRange(converted);
                result.Append("src:").Append(string.Join(",", old)).Append(';');
            }
            return result.ToString();
        }

        /// <summary>The old engine shows drawings inside of addresses only when they are written properly.</summary>
        internal static string Drawing(string link)
        {
            int comma = link.IndexOf(',');
            if (comma < 0 || !link.StartsWith("data:image/svg+xml", StringComparison.OrdinalIgnoreCase) || link.IndexOf(";base64", 0, comma, StringComparison.OrdinalIgnoreCase) >= 0) return link;
            string body = link.Substring(comma + 1);
            // A "#" that is not encoded would end the address.
            return "data:image/svg+xml;charset=utf-8," + body.Replace("#", "%23").Replace("<", "%3C").Replace(">", "%3E").Replace("\"", "%22").Replace(" ", "%20").Replace("{", "%7B").Replace("}", "%7D").Replace("\r", "").Replace("\n", "%20").Replace("\t", "%20");
        }

        /// <summary>Rewrites the content of a style="" attribute.</summary>
        public string Inline(string style, string pageUrl, Func<string, string, string> url, string tag = "", string classes = "")
        {
            var rule = new Rule { Selectors = new[] { "x" } };
            string s = StripComments(style);
            foreach (var part in SplitTop(s, ';')) if (part != "") Declare(rule, part);
            var local = new Dictionary<string, string>();
            foreach (var d in rule.Decls) if (d.Name.StartsWith("--")) local[d.Name] = d.Value;
            if (local.Count > 0) FromSheets(rule, local, tag, classes);
            return Translate(rule, local, pageUrl, url);
        }

        /// <summary>
        /// Rules for this element may use variables that only its style attribute sets. Their declarations are copied there.
        /// </summary>
        void FromSheets(Rule rule, Dictionary<string, string> local, string tag, string classes)
        {
            var own = new HashSet<string>(classes.Split(new[] { ' ', '\n', '\t', '\r' }, StringSplitOptions.RemoveEmptyEntries));
            var found = new List<Decl>();
            var seen = new HashSet<Rule>();
            foreach (var name in local.Keys)
            {
                List<Rule> list;
                if (!users.TryGetValue(name, out list)) continue;
                foreach (var r in list)
                {
                    if (!seen.Add(r) || !r.Selectors.Any(s => Fits(s, tag, own)) || !Applies(r.Media)) continue;
                    foreach (var d in r.Decls)
                    {
                        if (d.Name.StartsWith("--") || !VarNames(d.Value).Any(local.ContainsKey) || rule.Decls.Any(o => o.Name == d.Name)) continue;
                        found.RemoveAll(o => o.Name == d.Name);
                        found.Add(d);
                    }
                }
            }
            rule.Decls.InsertRange(0, found);
        }

        /// <summary>Whether a selector of names and classes only fits an element. Conditions on its parents are not looked at.</summary>
        static bool Fits(string selector, string tag, HashSet<string> classes)
        {
            int from = selector.LastIndexOfAny(new[] { ' ', '>', '+', '~' }) + 1;
            string last = selector.Substring(from);
            if (last.IndexOfAny(new[] { ':', '[', '#', '\\', '*' }) >= 0) return false;
            var parts = last.Split('.');
            if (parts.Length < 2 && parts[0] == "") return false;
            if (parts[0] != "" && !string.Equals(parts[0], tag, StringComparison.OrdinalIgnoreCase)) return false;
            for (int i = 1; i < parts.Length; i++) if (!classes.Contains(parts[i])) return false;
            return true;
        }
    }
}
