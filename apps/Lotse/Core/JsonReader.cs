using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Lotse.Core
{
    /// <summary>A parsed JSON value. Missing parts give an empty value instead of an error.</summary>
    public class JsonValue
    {
        static readonly JsonValue Nothing = new JsonValue();
        readonly Dictionary<string, JsonValue> members = new Dictionary<string, JsonValue>();
        public readonly List<JsonValue> Items = new List<JsonValue>();
        /// <summary>The content of a string, or a number, true or false as written. Null for everything else.</summary>
        public string Text { get; private set; }

        public JsonValue this[string name] { get { JsonValue v; return members.TryGetValue(name, out v) ? v : Nothing; } }
        public JsonValue this[int index] { get { return index < Items.Count ? Items[index] : Nothing; } }

        /// <exception cref="FormatException">The text is no JSON.</exception>
        public static JsonValue Parse(string text)
        {
            int p = 0;
            var v = Read(text, ref p, 0);
            Skip(text, ref p);
            if (p < text.Length) throw new FormatException();
            return v;
        }

        static void Skip(string t, ref int p) { while (p < t.Length && (t[p] == ' ' || t[p] == '\n' || t[p] == '\r' || t[p] == '\t')) p++; }
        static char At(string t, int p) { if (p >= t.Length) throw new FormatException(); return t[p]; }

        static JsonValue Read(string t, ref int p, int depth)
        {
            if (depth > 100) throw new FormatException();
            Skip(t, ref p);
            var v = new JsonValue();
            char c = At(t, p);
            if (c == '"') { v.Text = String(t, ref p); return v; }
            if (c == '{' || c == '[')
            {
                char end = c == '{' ? '}' : ']';
                p++;
                Skip(t, ref p);
                if (At(t, p) == end) { p++; return v; }
                while (true)
                {
                    if (c == '{')
                    {
                        Skip(t, ref p);
                        if (At(t, p) != '"') throw new FormatException();
                        string name = String(t, ref p);
                        Skip(t, ref p);
                        if (At(t, p++) != ':') throw new FormatException();
                        v.members[name] = Read(t, ref p, depth + 1);
                    }
                    else v.Items.Add(Read(t, ref p, depth + 1));
                    Skip(t, ref p);
                    char next = At(t, p++);
                    if (next == end) return v;
                    if (next != ',') throw new FormatException();
                }
            }
            int start = p;
            while (p < t.Length && (char.IsLetterOrDigit(t[p]) || t[p] == '-' || t[p] == '+' || t[p] == '.')) p++;
            if (p == start) throw new FormatException();
            string word = t.Substring(start, p - start);
            v.Text = word == "null" ? null : word;
            return v;
        }

        static string String(string t, ref int p)
        {
            var b = new StringBuilder();
            for (p++; ; p++)
            {
                char c = At(t, p);
                if (c == '"') { p++; return b.ToString(); }
                if (c != '\\') { b.Append(c); continue; }
                c = At(t, ++p);
                switch (c)
                {
                    case 'n': b.Append('\n'); break;
                    case 't': b.Append('\t'); break;
                    case 'r': b.Append('\r'); break;
                    case 'b': b.Append('\b'); break;
                    case 'f': b.Append('\f'); break;
                    case 'u':
                        int code;
                        if (p + 4 >= t.Length || !int.TryParse(t.Substring(p + 1, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out code)) throw new FormatException();
                        b.Append((char)code);
                        p += 4;
                        break;
                    default: b.Append(c); break;
                }
            }
        }
    }
}
