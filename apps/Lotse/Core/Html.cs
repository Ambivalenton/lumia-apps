using System;
using System.Collections.Generic;
using System.Text;

namespace Lotse.Core
{
    public class Tag
    {
        public string Name;
        public bool Closing, SelfClosing;
        public readonly List<KeyValuePair<string, string>> Attributes = new List<KeyValuePair<string, string>>();

        /// <summary>Attribute value, "" for one without value, null when absent.</summary>
        public string this[string name]
        {
            get { foreach (var a in Attributes) if (a.Key == name) return a.Value; return null; }
            set
            {
                int i = Attributes.FindIndex(a => a.Key == name);
                if (value == null) { if (i >= 0) Attributes.RemoveAt(i); return; }
                var item = new KeyValuePair<string, string>(name, value);
                if (i >= 0) Attributes[i] = item; else Attributes.Add(item);
            }
        }

        public void Write(StringBuilder to)
        {
            to.Append(Closing ? "</" : "<").Append(Name);
            foreach (var a in Attributes)
            {
                to.Append(' ').Append(a.Key);
                if (a.Value != "") to.Append("=\"").Append(Html.Escape(a.Value)).Append('"');
            }
            to.Append(SelfClosing ? "/>" : ">");
        }
    }

    /// <summary>Splits a page into tags and text without building a tree, which keeps memory use low.</summary>
    public class Html
    {
        static readonly HashSet<string> RawText = new HashSet<string> { "script", "style", "textarea", "title", "xmp", "noembed", "noframes" };
        readonly string s;
        int at;

        public Html(string source) { s = source; }

        public Tag Tag;
        /// <summary>Text before the tag, or the raw content of a script or style.</summary>
        public int TextStart, TextEnd;

        /// <summary>Moves to the next tag. False at the end; the remaining text is then in TextStart..TextEnd.</summary>
        public bool Next()
        {
            TextStart = at;
            int i = at;
            while (true)
            {
                i = s.IndexOf('<', i);
                if (i < 0 || i + 1 >= s.Length) { TextEnd = at = s.Length; Tag = null; return false; }
                char c = s[i + 1];
                if (c == '!')
                {
                    if (string.CompareOrdinal(s, i, "<!--", 0, 4) == 0)
                    {
                        int end = s.IndexOf("-->", i + 4 > s.Length ? s.Length : i + 2, StringComparison.Ordinal);
                        i = end < 0 ? s.Length - 1 : end + 3;
                    }
                    else i++;
                    if (i >= s.Length) { TextEnd = at = s.Length; Tag = null; return false; }
                    continue;
                }
                if (char.IsLetter(c) || (c == '/' && i + 2 < s.Length && char.IsLetter(s[i + 2]))) break;
                i++;
            }
            TextEnd = i;
            Read(i);
            return true;
        }

        void Read(int i)
        {
            var tag = new Tag();
            i++;
            if (s[i] == '/') { tag.Closing = true; i++; }
            int start = i;
            while (i < s.Length && !char.IsWhiteSpace(s[i]) && s[i] != '>' && s[i] != '/') i++;
            tag.Name = s.Substring(start, i - start).ToLowerInvariant();
            while (i < s.Length && s[i] != '>')
            {
                if (char.IsWhiteSpace(s[i]) || s[i] == '/') { tag.SelfClosing = s[i] == '/'; i++; continue; }
                tag.SelfClosing = false;
                start = i;
                i++;
                while (i < s.Length && !char.IsWhiteSpace(s[i]) && s[i] != '=' && s[i] != '>' && s[i] != '/') i++;
                string name = s.Substring(start, i - start).ToLowerInvariant(), value = "";
                int j = i;
                while (j < s.Length && char.IsWhiteSpace(s[j])) j++;
                if (j < s.Length && s[j] == '=')
                {
                    i = j + 1;
                    while (i < s.Length && char.IsWhiteSpace(s[i])) i++;
                    if (i < s.Length && (s[i] == '"' || s[i] == '\''))
                    {
                        int end = s.IndexOf(s[i], i + 1);
                        if (end < 0) end = s.Length;
                        value = s.Substring(i + 1, end - i - 1);
                        i = Math.Min(end + 1, s.Length);
                    }
                    else
                    {
                        start = i;
                        while (i < s.Length && !char.IsWhiteSpace(s[i]) && s[i] != '>') i++;
                        value = s.Substring(start, i - start);
                    }
                }
                if (tag[name] == null && name.IndexOfAny(new[] { '"', '\'', '<' }) < 0) tag.Attributes.Add(new KeyValuePair<string, string>(name, Unescape(value)));
            }
            at = Math.Min(i + 1, s.Length);
            Tag = tag;
        }

        /// <summary>After an opening script, style or similar tag: returns its content and skips the closing tag.</summary>
        public string RawContent()
        {
            int i = at;
            string close = "</" + Tag.Name;
            while (true)
            {
                i = s.IndexOf(close, i, StringComparison.OrdinalIgnoreCase);
                if (i < 0) { string rest = s.Substring(at); at = s.Length; return rest; }
                int after = i + close.Length;
                if (after >= s.Length || s[after] == '>' || s[after] == '/' || char.IsWhiteSpace(s[after]))
                {
                    string content = s.Substring(at, i - at);
                    int end = s.IndexOf('>', after);
                    at = end < 0 ? s.Length : end + 1;
                    return content;
                }
                i = after;
            }
        }

        public static bool IsRaw(string name) { return RawText.Contains(name); }

        public static string Escape(string text)
        {
            return text.IndexOfAny(new[] { '&', '"', '<', '>' }) < 0 ? text : text.Replace("&", "&amp;").Replace("\"", "&quot;").Replace("<", "&lt;").Replace(">", "&gt;");
        }

        static readonly Dictionary<string, string> Named = new Dictionary<string, string>
        {
            { "amp", "&" }, { "lt", "<" }, { "gt", ">" }, { "quot", "\"" }, { "apos", "'" }, { "nbsp", "\u00A0" }, { "auml", "ä" }, { "ouml", "ö" }, { "uuml", "ü" },
            { "Auml", "Ä" }, { "Ouml", "Ö" }, { "Uuml", "Ü" }, { "szlig", "ß" }, { "ndash", "–" }, { "mdash", "—" }, { "hellip", "…" }, { "copy", "©" }, { "reg", "®" },
            { "raquo", "»" }, { "laquo", "«" }, { "euro", "€" }, { "bdquo", "„" }, { "ldquo", "“" }, { "rdquo", "”" }, { "lsquo", "‘" }, { "rsquo", "’" }, { "middot", "·" }, { "eacute", "é" }
        };

        public static string Unescape(string text)
        {
            int i = text.IndexOf('&');
            if (i < 0) return text;
            var result = new StringBuilder();
            int from = 0;
            while (i >= 0)
            {
                int end = i + 1;
                while (end < text.Length && end - i < 12 && (char.IsLetterOrDigit(text[end]) || text[end] == '#')) end++;
                string name = text.Substring(i + 1, end - i - 1), found = null;
                bool semicolon = end < text.Length && text[end] == ';';
                if (name.Length > 1 && name[0] == '#')
                {
                    int code;
                    bool hex = name[1] == 'x' || name[1] == 'X';
                    if (int.TryParse(name.Substring(hex ? 2 : 1), hex ? System.Globalization.NumberStyles.HexNumber : System.Globalization.NumberStyles.Integer,
                        System.Globalization.CultureInfo.InvariantCulture, out code) && code > 0 && code < 0x110000 && (code < 0xD800 || code > 0xDFFF)) found = char.ConvertFromUtf32(code);
                }
                // Without a semicolon "&copy=1" in an address is a parameter, not a sign.
                else if (semicolon || name == "amp" || name == "quot" || name == "lt" || name == "gt") Named.TryGetValue(name, out found);
                if (found != null)
                {
                    result.Append(text, from, i - from).Append(found);
                    from = end + (semicolon ? 1 : 0);
                }
                i = text.IndexOf('&', Math.Max(end, from));
            }
            return result.Append(text, from, text.Length - from).ToString();
        }
    }
}
