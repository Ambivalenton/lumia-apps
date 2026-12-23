using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Lotse.Core.Script
{
    enum K : byte
    {
        Program, Block, Var, Decl, Expr, If, For, ForIn, ForOf, While, DoWhile, Return, Break, Continue, Throw, Try, Switch, Case, Label, Empty, Debugger, With,
        Func, Class, Field, Import, Export,
        Id, Num, Str, Template, Tagged, Regex, Array, Object, Prop, Unary, Update, Binary, Assign, Cond, Call, New, Member, Index, Chain, Seq, Spread,
        Yield, Await, This, Super, ImportCall, Meta, NewTarget, LabelNumber
    }

    [Flags]
    enum F
    {
        None = 0, Computed = 1, Optional = 2, Async = 4, Generator = 8, Arrow = 16, Static = 32, Prefix = 64, Delegate = 128, Shorthand = 256,
        /// <summary>"this" or "arguments" of a function further out.</summary>
        Captured = 512,
        Yields = 1024, Statement = 2048, Derived = 4096, Constructor = 8192, Template = 16384
    }

    /// <summary>
    /// A part of a script. What A to D and L hold depends on the kind; the parser says so where it makes them.
    /// Patterns like [a, {b = 1}] are kept as the array and object literals that they look like.
    /// </summary>
    class Node
    {
        public K T;
        public F Flags;
        public string S, Raw;
        public Node A, B, C, D;
        public List<Node> L;
        /// <summary>The binding of a name, the scope of a block or function, the label of a jump.</summary>
        public object X;

        public Node(K t) { T = t; }
        public Node(K t, string s) { T = t; S = s; }
        public Node(K t, Node a, Node b = null, Node c = null) { T = t; A = a; B = b; C = c; }
        public Node(K t, string s, Node a, Node b = null) { T = t; S = s; A = a; B = b; }
        public Node(K t, List<Node> l) { T = t; L = l; }
        public bool Has(F f) { return (Flags & f) != 0; }
    }

    class ScriptException : Exception { public ScriptException(string message, int at) : base(message + " @" + at) { } }

    /// <summary>Reads current JavaScript. It trusts that the script is right and accepts more than the language allows.</summary>
    class Parser
    {
        enum Token : byte { End, Name, Private, Number, Text, Mark }

        readonly string src;
        readonly bool module;
        int pos;
        Token type;
        string value;
        int start, end;
        bool newLine, escaped;
        bool inAsync, inGenerator, noIn;
        int depth;

        /// <summary>The script uses something that Internet Explorer 11 does not know.</summary>
        public bool Modern;
        public readonly HashSet<string> Names = new HashSet<string>();

        public Parser(string source, bool module)
        {
            src = source;
            this.module = module;
            inAsync = module;
            if (src.StartsWith("#!")) while (pos < src.Length && src[pos] != '\n') pos++;
            if (src.Length > 0 && src[0] == '\uFEFF') pos = 1;
            Next();
        }

        Exception Error(string what) { return new ScriptException(what, start); }

        // ---- tokens ----

        static bool IsStart(char c) { return c >= 'a' && c <= 'z' || c >= 'A' && c <= 'Z' || c == '_' || c == '$' || c > 127 && char.IsLetter(c) || c >= '\uD800' && c <= '\uDFFF'; }
        internal static bool IsPart(char c)
        {
            if (c < 128) return c >= 'a' && c <= 'z' || c >= 'A' && c <= 'Z' || c == '_' || c == '$' || c >= '0' && c <= '9';
            if (char.IsLetterOrDigit(c) || c == '\u200C' || c == '\u200D' || c >= '\uD800' && c <= '\uDFFF') return true;
            var category = CharUnicodeInfo.GetUnicodeCategory(c);
            return category == UnicodeCategory.NonSpacingMark || category == UnicodeCategory.SpacingCombiningMark || category == UnicodeCategory.ConnectorPunctuation || category == UnicodeCategory.LetterNumber;
        }

        // Names repeat a lot. Looking them up without making a string first saves most of the memory.
        string[] known = new string[1024];
        int knownCount;
        string Name(int from, int to)
        {
            int hash = 17;
            for (int i = from; i < to; i++) hash = hash * 31 + src[i];
            int length = to - from;
            for (int slot = hash & known.Length - 1; ; slot = slot + 1 & known.Length - 1)
            {
                var s = known[slot];
                if (s == null)
                {
                    s = src.Substring(from, length);
                    known[slot] = s;
                    Names.Add(s);
                    if (++knownCount * 2 > known.Length) Grow();
                    return s;
                }
                if (s.Length == length && string.CompareOrdinal(s, 0, src, from, length) == 0) return s;
            }
        }

        void Grow()
        {
            var old = known;
            known = new string[old.Length * 2];
            foreach (var s in old)
            {
                if (s == null) continue;
                int hash = 17;
                foreach (char c in s) hash = hash * 31 + c;
                int slot = hash & known.Length - 1;
                while (known[slot] != null) slot = slot + 1 & known.Length - 1;
                known[slot] = s;
            }
        }

        void Next()
        {
            newLine = false;
            escaped = false;
            while (true)
            {
                if (pos >= src.Length) { start = end = pos = src.Length; type = Token.End; value = ""; return; }
                char c = src[pos];
                if (c == '\n' || c == '\r' || c == '\u2028' || c == '\u2029') { newLine = true; pos++; }
                else if (c == ' ' || c == '\t' || c == '\v' || c == '\f' || c == '\u00A0' || c == '\uFEFF' || c > 127 && char.IsWhiteSpace(c)) pos++;
                else if (c == '/' && pos + 1 < src.Length && src[pos + 1] == '/') SkipLine();
                else if (c == '/' && pos + 1 < src.Length && src[pos + 1] == '*')
                {
                    int close = src.IndexOf("*/", pos + 2, StringComparison.Ordinal);
                    if (close < 0) throw new ScriptException("Unterminated comment", pos);
                    for (int i = pos; i < close; i++) if (src[i] == '\n' || src[i] == '\r') { newLine = true; break; }
                    pos = close + 2;
                }
                else if (c == '<' && !module && string.CompareOrdinal(src, pos, "<!--", 0, 4) == 0) SkipLine();
                else if (c == '-' && !module && (newLine || end == 0) && string.CompareOrdinal(src, pos, "-->", 0, 3) == 0) SkipLine();
                else break;
            }
            start = pos;
            char first = src[pos];
            if (IsStart(first) || first == '\\') { Word(pos); type = Token.Name; }
            else if (first == '#') { pos++; Word(pos); value = "#" + value; type = Token.Private; Modern = true; }
            else if (first >= '0' && first <= '9' || first == '.' && pos + 1 < src.Length && src[pos + 1] >= '0' && src[pos + 1] <= '9') Number();
            else if (first == '"' || first == '\'') Text(first);
            else { type = Token.Mark; value = Mark(); pos += value.Length; }
            end = pos;
        }

        void SkipLine() { while (pos < src.Length && src[pos] != '\n' && src[pos] != '\r' && src[pos] != '\u2028' && src[pos] != '\u2029') pos++; }

        void Word(int from)
        {
            while (pos < src.Length && IsPart(src[pos])) pos++;
            if (pos >= src.Length || src[pos] != '\\') { if (pos == from) throw Error("Unexpected character"); value = Name(from, pos); return; }
            // Escapes in names are allowed but nobody needs them.
            var b = new StringBuilder(src.Substring(from, pos - from));
            while (pos < src.Length && (IsPart(src[pos]) || src[pos] == '\\'))
                if (src[pos] == '\\') { pos++; if (src[pos] != 'u') throw Error("Unexpected escape"); Escape(b, false); }
                else b.Append(src[pos++]);
            value = b.ToString();
            Names.Add(value);
            escaped = Modern = true;
        }

        void Number()
        {
            type = Token.Number;
            char second = pos + 1 < src.Length ? char.ToLowerInvariant(src[pos + 1]) : ' ';
            bool plain = true;
            if (src[pos] == '0' && (second == 'x' || second == 'b' || second == 'o'))
            {
                pos += 2;
                while (pos < src.Length && (IsPart(src[pos]))) { if (src[pos] == '_') plain = false; pos++; }
                if (second != 'x') plain = false;
            }
            else
            {
                bool fraction = false;
                while (pos < src.Length)
                {
                    char c = src[pos];
                    if (c >= '0' && c <= '9') pos++;
                    else if (c == '.' && !fraction) { fraction = true; pos++; }
                    else if (c == '_') { plain = false; pos++; }
                    else if (c == 'e' || c == 'E') { fraction = true; pos++; if (pos < src.Length && (src[pos] == '+' || src[pos] == '-')) pos++; }
                    else if (c == 'n') { pos++; break; }
                    else break;
                }
            }
            value = src.Substring(start, pos - start);
            if (value[value.Length - 1] == 'n') Modern = true;
            if (plain) return;
            Modern = true;
            value = value.Replace("_", "");
            if (second != 'b' && second != 'o') return;
            bool big = value[value.Length - 1] == 'n';
            double number = 0;
            for (int i = 2; i < value.Length - (big ? 1 : 0); i++) number = number * (second == 'b' ? 2 : 8) + (value[i] - '0');
            value = number.ToString("R", CultureInfo.InvariantCulture) + (big ? "n" : "");
        }

        void Text(char quote)
        {
            type = Token.Text;
            pos++;
            int from = pos;
            while (true)
            {
                if (pos >= src.Length) throw Error("Unterminated string");
                char c = src[pos];
                if (c == quote) { value = src.Substring(from, pos++ - from); return; }
                if (c == '\\') break;
                if (c == '\n' || c == '\r') throw Error("Unterminated string");
                pos++;
            }
            var b = new StringBuilder(src, from, pos - from, Math.Max(16, pos - from + 16));
            while (true)
            {
                if (pos >= src.Length) throw Error("Unterminated string");
                char c = src[pos++];
                if (c == quote) break;
                if (c == '\\') Escape(b, false); else b.Append(c);
            }
            value = b.ToString();
        }

        /// <summary>Reads what follows a backslash. Returns false for an escape that only a tagged template may hold.</summary>
        bool Escape(StringBuilder b, bool tagged)
        {
            if (pos >= src.Length) throw Error("Unterminated escape");
            char c = src[pos++];
            switch (c)
            {
                case 'n': b.Append('\n'); return true;
                case 't': b.Append('\t'); return true;
                case 'r': b.Append('\r'); return true;
                case 'b': b.Append('\b'); return true;
                case 'f': b.Append('\f'); return true;
                case 'v': b.Append('\v'); return true;
                case '\r': if (pos < src.Length && src[pos] == '\n') pos++; return true;
                case '\n': case '\u2028': case '\u2029': return true;
                case 'x': case 'u':
                    int digits = c == 'x' ? 2 : 4, code;
                    if (c == 'u' && pos < src.Length && src[pos] == '{')
                    {
                        int close = src.IndexOf('}', pos);
                        if (close < 0 || !int.TryParse(src.Substring(pos + 1, close - pos - 1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out code) || code > 0x10FFFF) { if (tagged) return false; throw Error("Bad escape"); }
                        Modern = true;
                        pos = close + 1;
                        if (code < 0x10000) b.Append((char)code); else b.Append((char)(0xD800 + (code - 0x10000 >> 10))).Append((char)(0xDC00 + (code - 0x10000 & 1023)));
                        return true;
                    }
                    if (pos + digits > src.Length || !int.TryParse(src.Substring(pos, digits), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out code)) { if (tagged) return false; throw Error("Bad escape"); }
                    pos += digits;
                    b.Append((char)code);
                    return true;
            }
            if (c < '0' || c > '7') { b.Append(c); return true; }
            int octal = c - '0', most = c < '4' ? 2 : 1;
            bool zero = c == '0' && (pos >= src.Length || src[pos] < '0' || src[pos] > '9');
            while (most-- > 0 && pos < src.Length && src[pos] >= '0' && src[pos] <= '7') octal = octal * 8 + src[pos++] - '0';
            b.Append((char)octal);
            return zero || !tagged;
        }

        static readonly string[] marks =
        {
            ">>>=", "...", "===", "!==", "**=", "<<=", ">>=", ">>>", "&&=", "||=", "??=", "=>", "==", "!=", "<=", ">=", "&&", "||", "??", "?.", "++", "--", "+=", "-=", "*=", "/=", "%=", "&=", "|=", "^=", "<<", ">>", "**",
            "{", "}", "(", ")", "[", "]", ";", ",", "<", ">", "+", "-", "*", "/", "%", "&", "|", "^", "!", "~", "?", ":", "=", ".", "`", "@"
        };
        static readonly string[][] byFirst = ByFirst();
        static string[][] ByFirst()
        {
            var lists = new List<string>[128];
            foreach (var m in marks) (lists[m[0]] = lists[m[0]] ?? new List<string>()).Add(m);
            var all = new string[128][];
            for (int i = 0; i < 128; i++) if (lists[i] != null) all[i] = lists[i].ToArray();
            return all;
        }

        string Mark()
        {
            char c = src[pos];
            var list = c < 128 ? byFirst[c] : null;
            if (list != null)
                foreach (var m in list)
                {
                    if (m.Length > 1 && string.CompareOrdinal(src, pos, m, 0, m.Length) != 0) continue;
                    // "a?.5:b" is a condition
                    if (m == "?." && pos + 2 < src.Length && src[pos + 2] >= '0' && src[pos + 2] <= '9') continue;
                    return m;
                }
            throw Error("Unexpected character");
        }

        bool Is(string mark) { return type == Token.Mark && value == mark; }
        bool IsWord(string word) { return type == Token.Name && value == word && !escaped; }
        bool Take(string mark) { if (type != Token.Mark || value != mark) return false; Next(); return true; }
        bool TakeWord(string word) { if (!IsWord(word)) return false; Next(); return true; }
        void Expect(string mark) { if (!Take(mark)) throw Error("Expected " + mark); }
        void ExpectWord(string word) { if (!TakeWord(word)) throw Error("Expected " + word); }
        void Semicolon() { if (Take(";") || Is("}") || type == Token.End || newLine) return; throw Error("Expected ;"); }

        struct State { public int Pos, Start, End; public Token Type; public string Value; public bool NewLine, Escaped; }
        State Save() { return new State { Pos = pos, Start = start, End = end, Type = type, Value = value, NewLine = newLine, Escaped = escaped }; }
        void Restore(State s) { pos = s.Pos; start = s.Start; end = s.End; type = s.Type; value = s.Value; newLine = s.NewLine; escaped = s.Escaped; }

        // ---- statements ----

        public Node Program()
        {
            var list = new List<Node>();
            while (type != Token.End) list.Add(Statement());
            return new Node(K.Program, list);
        }

        /// <summary>L holds the statements.</summary>
        Node Block()
        {
            Expect("{");
            var list = new List<Node>();
            while (!Is("}")) { if (type == Token.End) throw Error("Expected }"); list.Add(Statement()); }
            Next();
            return new Node(K.Block, list);
        }

        static readonly HashSet<string> reserved = new HashSet<string> { "break", "case", "catch", "class", "const", "continue", "debugger", "default", "delete", "do", "else", "export", "extends", "finally", "for", "function", "if", "import", "in", "instanceof", "new", "return", "super", "switch", "this", "throw", "try", "typeof", "var", "void", "while", "with", "null", "true", "false", "enum" };

        bool StartsLet()
        {
            var saved = Save();
            Next();
            bool yes = type == Token.Name && value != "in" && value != "instanceof" && value != "of" || Is("[") || Is("{") || IsWord("of") && !noIn;
            Restore(saved);
            return yes;
        }

        Node Statement()
        {
            if (++depth > 400) throw Error("Nested too deeply");
            try
            {
                if (type == Token.Mark)
                {
                    if (value == "{") return Block();
                    if (value == ";") { Next(); return new Node(K.Empty); }
                }
                else if (type == Token.Name && !escaped)
                    switch (value)
                    {
                        case "var": case "const": { var v = Vars(); Semicolon(); return v; }
                        case "let": if (!StartsLet()) break; { var v = Vars(); Semicolon(); return v; }
                        case "function": return Function(F.Statement);
                        case "async":
                            {
                                var saved = Save();
                                Next();
                                bool function = IsWord("function") && !newLine;
                                Restore(saved);
                                if (function) return Function(F.Statement);
                                break;
                            }
                        case "class": return Class(true);
                        case "if": { Next(); Expect("("); var test = Expression(); Expect(")"); var yes = Branch(); return new Node(K.If, test, yes, TakeWord("else") ? Branch() : null); }
                        case "for": return For();
                        case "while": { Next(); Expect("("); var test = Expression(); Expect(")"); return new Node(K.While, test) { D = Statement() }; }
                        case "do": { Next(); var body = Statement(); ExpectWord("while"); Expect("("); var test = Expression(); Expect(")"); Take(";"); return new Node(K.DoWhile, test) { D = body }; }
                        case "return": case "throw":
                            {
                                var n = new Node(value == "return" ? K.Return : K.Throw);
                                Next();
                                if (!Is(";") && !Is("}") && type != Token.End && !newLine) n.A = Expression();
                                Semicolon();
                                return n;
                            }
                        case "break": case "continue":
                            {
                                var n = new Node(value == "break" ? K.Break : K.Continue);
                                Next();
                                if (type == Token.Name && !newLine) { n.S = value; Next(); }
                                Semicolon();
                                return n;
                            }
                        case "try":
                            {
                                // A block, B parameter, C what catches, D finally
                                Next();
                                var n = new Node(K.Try, Block());
                                if (TakeWord("catch"))
                                {
                                    if (Take("(")) { n.B = Target(); Expect(")"); } else Modern = true;
                                    n.C = Block();
                                }
                                if (TakeWord("finally")) n.D = Block();
                                return n;
                            }
                        case "switch":
                            {
                                Next();
                                Expect("(");
                                var n = new Node(K.Switch, Expression()) { L = new List<Node>() };
                                Expect(")");
                                Expect("{");
                                while (!Take("}"))
                                {
                                    var part = new Node(K.Case, new List<Node>());
                                    if (!TakeWord("default")) { ExpectWord("case"); part.A = Expression(); }
                                    Expect(":");
                                    while (!Is("}") && !IsWord("case") && !IsWord("default")) part.L.Add(Statement());
                                    n.L.Add(part);
                                }
                                return n;
                            }
                        case "debugger": Next(); Semicolon(); return new Node(K.Empty);
                        case "with": { Next(); Expect("("); var o = Expression(); Expect(")"); return With(o, Statement()); }
                        case "import":
                            {
                                var saved = Save();
                                Next();
                                bool expression = Is("(") || Is(".");
                                Restore(saved);
                                if (!expression) return Import();
                                break;
                            }
                        case "export": return Export();
                    }
                var e = Expression();
                if (e.T == K.Id && Is(":")) { Next(); return new Node(K.Label, e.S, Statement()); }
                Semicolon();
                return new Node(K.Expr, e);
            }
            finally { depth--; }
        }

        /// <summary>Old scripts put functions there without a block.</summary>
        Node Branch() { var n = Statement(); return n.T == K.Func ? new Node(K.Block, new List<Node> { n }) : n; }

        /// <summary>S is the word, L the declarations with target A and value B.</summary>
        Node Vars()
        {
            var n = new Node(K.Var, value) { L = new List<Node>() };
            if (value != "var") Modern = true;
            do
            {
                Next();
                var d = new Node(K.Decl, Target());
                if (Take("=")) d.B = Assignment();
                n.L.Add(d);
            } while (Is(","));
            return n;
        }

        /// <summary>A name or a pattern.</summary>
        Node Target()
        {
            if (Is("[") || Is("{")) { Modern = true; return Primary(); }
            if (type != Token.Name) throw Error("Expected a name");
            var id = new Node(K.Id, value);
            Next();
            return id;
        }

        /// <summary>For: A start, B test, C step, D body. ForIn and ForOf: A target, B object, D body.</summary>
        Node For()
        {
            Next();
            bool wait = TakeWord("await");
            Expect("(");
            Node first = null;
            bool outer = noIn;
            noIn = true;
            if (IsWord("var") || IsWord("const") || IsWord("let") && StartsLet()) first = Vars();
            else if (!Is(";")) first = Expression();
            noIn = outer;
            Node n;
            if (IsWord("of") || IsWord("in"))
            {
                bool of = value == "of";
                if (of) Modern = true;
                Next();
                n = new Node(of ? K.ForOf : K.ForIn, first, of ? Assignment() : Expression());
                if (first.T == K.Array || first.T == K.Object) Modern = true;
                if (wait) n.Flags |= F.Async;
            }
            else
            {
                n = new Node(K.For, first);
                Expect(";");
                if (!Is(";")) n.B = Expression();
                Expect(";");
                if (!Is(")")) n.C = Expression();
            }
            Expect(")");
            n.D = Statement();
            return n;
        }

        /// <summary>S is the module, L the names: S imported name or "*", Raw local name.</summary>
        Node Import()
        {
            Modern = true;
            Next();
            var n = new Node(K.Import, new List<Node>());
            if (type != Token.Text)
            {
                if (type == Token.Name) { n.L.Add(new Node(K.Id, "default") { Raw = value }); Next(); Take(","); }
                if (Take("*")) { ExpectWord("as"); n.L.Add(new Node(K.Id, "*") { Raw = value }); Next(); }
                else if (Is("{")) Specifiers(n.L);
                ExpectWord("from");
            }
            n.S = From();
            return n;
        }

        string From()
        {
            if (type != Token.Text) throw Error("Expected a module");
            string from = value;
            Next();
            if (IsWord("with") || IsWord("assert") && !newLine) { Next(); Primary(); }
            Semicolon();
            return from;
        }

        /// <summary>{a as b}: S is the first name, Raw the second.</summary>
        void Specifiers(List<Node> list)
        {
            Expect("{");
            while (!Take("}"))
            {
                var n = new Node(K.Id, value) { Raw = value };
                Next();
                if (TakeWord("as")) { n.Raw = value; Next(); }
                list.Add(n);
                if (!Is("}")) Expect(",");
            }
        }

        /// <summary>S "decl" or "default" with A; "list" with L; "from" with L and Raw as module; "all" with Raw as module.</summary>
        Node Export()
        {
            Modern = true;
            Next();
            if (TakeWord("default"))
            {
                Node a;
                if (IsWord("class")) a = Class(true);
                else
                {
                    bool function = IsWord("function");
                    if (IsWord("async")) { var saved = Save(); Next(); function = IsWord("function") && !newLine; Restore(saved); }
                    if (function) a = Function(F.Statement);
                    else { a = Assignment(); Semicolon(); }
                }
                return new Node(K.Export, "default", a);
            }
            if (Take("*"))
            {
                if (!TakeWord("as")) { ExpectWord("from"); return new Node(K.Export, "all") { Raw = From() }; }
                var ns = new Node(K.Id, "*") { Raw = value };
                Next();
                ExpectWord("from");
                return new Node(K.Export, "from") { L = new List<Node> { ns }, Raw = From() };
            }
            if (!Is("{")) return new Node(K.Export, "decl", Statement());
            var n = new Node(K.Export, "list") { L = new List<Node>() };
            Specifiers(n.L);
            if (TakeWord("from")) { n.S = "from"; n.Raw = From(); } else Semicolon();
            return n;
        }

        // ---- functions and classes ----

        /// <summary>S name, L parameters, A body, or B the value of a short arrow function.</summary>
        Node Function(F flags)
        {
            if (TakeWord("async")) { flags |= F.Async; Modern = true; }
            ExpectWord("function");
            if (Take("*")) { flags |= F.Generator; Modern = true; }
            var n = new Node(K.Func) { Flags = flags };
            if (type == Token.Name) { n.S = value; Next(); }
            FunctionRest(n);
            return n;
        }

        void FunctionRest(Node n)
        {
            bool outerAsync = inAsync, outerGenerator = inGenerator, outerIn = noIn;
            inAsync = n.Has(F.Async);
            inGenerator = n.Has(F.Generator);
            noIn = false;
            Expect("(");
            n.L = new List<Node>();
            while (!Take(")"))
            {
                if (Take("...")) { Modern = true; n.L.Add(new Node(K.Spread, Target())); }
                else
                {
                    var p = Target();
                    if (Take("=")) { Modern = true; p = new Node(K.Assign, "=", p, Assignment()); }
                    n.L.Add(p);
                }
                if (!Is(")")) { Expect(","); if (Is(")")) Modern = true; }
            }
            n.A = Block();
            inAsync = outerAsync;
            inGenerator = outerGenerator;
            noIn = outerIn;
        }

        /// <summary>
        /// with (o) { await x } becomes await (w => { with (w) return (async () => { await x })() })(o), as no generator can go on inside of "with".
        /// </summary>
        static Node With(Node target, Node body)
        {
            if (!Lowering.Waits(body)) return new Node(K.With, target) { D = body };
            const string name = "__loWith";
            var inner = new Node(K.Func, new List<Node>()) { Flags = F.Arrow | F.Async, A = new Node(K.Block, new List<Node> { body }) };
            var with = new Node(K.With, new Node(K.Id, name)) { D = new Node(K.Return, new Node(K.Call, inner) { L = new List<Node>() }) };
            var outer = new Node(K.Func, new List<Node> { new Node(K.Id, name) }) { Flags = F.Arrow, A = new Node(K.Block, new List<Node> { with }) };
            var last = body;
            while (last.T == K.Block && last.L.Count > 0) last = last.L[last.L.Count - 1];
            return new Node(last.T == K.Return ? K.Return : K.Expr, new Node(K.Await, new Node(K.Call, outer) { L = new List<Node> { target } }));
        }

        Node Arrow(List<Node> parameters, bool async)
        {
            Modern = true;
            Expect("=>");
            var n = new Node(K.Func, parameters) { Flags = F.Arrow | (async ? F.Async : 0) };
            bool outerAsync = inAsync, outerGenerator = inGenerator, outerIn = noIn;
            inAsync = async;
            inGenerator = false;
            if (Is("{")) { noIn = false; n.A = Block(); }
            else n.B = Assignment();
            inAsync = outerAsync;
            inGenerator = outerGenerator;
            noIn = outerIn;
            return n;
        }

        /// <summary>
        /// S name, A parent, B constructor, L methods, C a function that sets the fields of an instance, D one that sets the static ones.
        /// </summary>
        Node Class(bool statement)
        {
            Modern = true;
            Next();
            var n = new Node(K.Class, new List<Node>()) { Flags = statement ? F.Statement : 0 };
            if (type == Token.Name && value != "extends") { n.S = value; Next(); }
            if (TakeWord("extends")) { n.A = Suffixes(Primary(), true); n.Flags |= F.Derived; }
            Expect("{");
            while (!Take("}"))
            {
                if (Take(";")) continue;
                F flags = 0;
                if (IsWord("static") && !EndsName()) { Next(); flags = F.Static; }
                if (flags != 0 && Is("{"))
                {
                    bool outerAsync = inAsync, outerGenerator = inGenerator;
                    inAsync = inGenerator = false;
                    Fields(ref n.D).Add(Block());
                    inAsync = outerAsync;
                    inGenerator = outerGenerator;
                    continue;
                }
                var p = Member(true);
                p.Flags |= flags;
                if (p.S == "field")
                {
                    p.T = K.Field;
                    if (flags == 0) Fields(ref n.C).Add(p); else Fields(ref n.D).Add(p);
                }
                else if (flags == 0 && p.S == "method" && !p.Has(F.Computed) && p.A.T == K.Str && p.A.S == "constructor")
                {
                    n.B = p.B;
                    n.B.Flags |= F.Constructor | (n.Flags & F.Derived);
                }
                else n.L.Add(p);
            }
            return n;
        }

        static List<Node> Fields(ref Node function)
        {
            if (function == null) function = new Node(K.Func, new List<Node>()) { A = new Node(K.Block, new List<Node>()) };
            return function.A.L;
        }

        /// <summary>Whether the current word is itself the name of a member, as in "get() {}" or "static = 1".</summary>
        bool EndsName()
        {
            var saved = Save();
            Next();
            bool yes = type == Token.Mark && value != "[" && value != "*" && value != "{" && value != "..." || type == Token.End || Is("{") && saved.Value != "static";
            Restore(saved);
            return yes;
        }

        /// <summary>A member of an object or class. S says what: init, get, set, method, field. A is the name, B the value.</summary>
        Node Member(bool inClass)
        {
            var p = new Node(K.Prop, "init");
            F flags = 0;
            if (IsWord("async") && !EndsName())
            {
                var saved = Save();
                Next();
                if (newLine) Restore(saved); else { flags |= F.Async; Modern = true; }
            }
            if (Take("*")) { flags |= F.Generator; Modern = true; }
            if (flags == 0 && (IsWord("get") || IsWord("set")) && !EndsName()) { p.S = value; Next(); }
            bool name = type == Token.Name;
            string word = value;
            if (type == Token.Mark)
            {
                Expect("[");
                bool outer = noIn;
                noIn = false;
                p.A = Assignment();
                noIn = outer;
                Expect("]");
                p.Flags |= F.Computed;
                Modern = true;
            }
            else
            {
                if (type == Token.End) throw Error("Unexpected end");
                p.A = new Node(type == Token.Number ? K.Num : K.Str, value);
                if (p.A.T == K.Num && value[value.Length - 1] == 'n') p.A = new Node(K.Str, value.Substring(0, value.Length - 1));
                Next();
            }
            if (p.S != "init" || Is("("))
            {
                if (p.S == "init") { p.S = "method"; Modern = true; }
                p.B = new Node(K.Func) { Flags = flags };
                FunctionRest(p.B);
            }
            else if (inClass)
            {
                p.S = "field";
                if (Take("="))
                {
                    bool outerAsync = inAsync, outerGenerator = inGenerator;
                    inAsync = inGenerator = false;
                    p.B = Assignment();
                    inAsync = outerAsync;
                    inGenerator = outerGenerator;
                }
                Semicolon();
            }
            else if (Take(":")) p.B = Assignment();
            else if (name)
            {
                Modern = true;
                p.Flags |= F.Shorthand;
                p.B = new Node(K.Id, word);
                if (Take("=")) p.B = new Node(K.Assign, "=", p.B, Assignment());
            }
            else throw Error("Expected :");
            return p;
        }

        // ---- expressions ----

        Node Expression()
        {
            var e = Assignment();
            if (!Is(",")) return e;
            var list = new List<Node> { e };
            while (Take(",")) list.Add(Assignment());
            return new Node(K.Seq, list);
        }

        Node Assignment()
        {
            if (++depth > 400) throw Error("Nested too deeply");
            try
            {
                if (type == Token.Name && !escaped)
                {
                    if (value == "yield" && inGenerator)
                    {
                        Next();
                        var y = new Node(K.Yield);
                        if (newLine || Is(")") || Is("]") || Is("}") || Is(",") || Is(";") || Is(":") || type == Token.End || IsWord("in") || IsWord("of")) return y;
                        if (Take("*")) y.Flags = F.Delegate;
                        y.A = Assignment();
                        return y;
                    }
                    if (value == "async")
                    {
                        var saved = Save();
                        Next();
                        if (type == Token.Name && !newLine && value != "function" && !reserved.Contains(value))
                        {
                            var p = new Node(K.Id, value);
                            Next();
                            if (Is("=>")) return Arrow(new List<Node> { p }, true);
                        }
                        Restore(saved);
                    }
                }
                var left = Conditional();
                if (type != Token.Mark) return left;
                if (value == "=>" && !newLine && left.T == K.Id) return Arrow(new List<Node> { left }, false);
                switch (value)
                {
                    case "**=": case "&&=": case "||=": case "??=": Modern = true; break;
                    case "=": if (left.T == K.Array || left.T == K.Object) Modern = true; break;
                    case "+=": case "-=": case "*=": case "/=": case "%=": case "&=": case "|=": case "^=": case "<<=": case ">>=": case ">>>=": break;
                    default: return left;
                }
                string op = value;
                Next();
                return new Node(K.Assign, op, left, Assignment());
            }
            finally { depth--; }
        }

        Node Conditional()
        {
            var test = BinaryPart(Unary(), 0);
            if (!Is("?")) return test;
            Next();
            bool outer = noIn;
            noIn = false;
            var yes = Assignment();
            noIn = outer;
            Expect(":");
            return new Node(K.Cond, test, yes, Assignment());
        }

        internal static int Precedence(string op)
        {
            switch (op)
            {
                case "??": return 3;
                case "||": return 3;
                case "&&": return 4;
                case "|": return 5;
                case "^": return 6;
                case "&": return 7;
                case "==": case "!=": case "===": case "!==": return 8;
                case "<": case ">": case "<=": case ">=": case "in": case "instanceof": return 9;
                case "<<": case ">>": case ">>>": return 10;
                case "+": case "-": return 11;
                case "*": case "/": case "%": return 12;
                case "**": return 13;
            }
            return 0;
        }

        Node BinaryPart(Node left, int least)
        {
            while (true)
            {
                if (type != Token.Mark && (type != Token.Name || value != "instanceof" && (value != "in" || noIn))) return left;
                int p = Precedence(value);
                if (p == 0 || p <= least) return left;
                string op = value;
                if (op == "??" || op == "**") Modern = true;
                Next();
                var right = BinaryPart(Unary(), op == "**" ? p - 1 : p);
                left = new Node(K.Binary, op, left, right);
            }
        }

        Node Unary()
        {
            if (type == Token.Mark)
                switch (value)
                {
                    case "!": case "~": case "+": case "-": { string op = value; Next(); return Deep(op); }
                    case "++": case "--": { string op = value; Next(); return new Node(K.Update, op, Unary()) { Flags = F.Prefix }; }
                }
            else if (type == Token.Name && !escaped)
                switch (value)
                {
                    case "typeof": case "void": case "delete": { string op = value; Next(); return Deep(op); }
                    case "await":
                        if (!inAsync) break;
                        Modern = true;
                        Next();
                        return new Node(K.Await, Unary());
                }
            else if (type == Token.Private) { var p = new Node(K.Str, value); Next(); if (!IsWord("in")) throw Error("Unexpected private name"); return p; }
            var e = Suffixes(Primary(), false);
            if (type == Token.Mark && !newLine && (value == "++" || value == "--")) { e = new Node(K.Update, value, e); Next(); }
            return e;
        }

        Node Deep(string op)
        {
            if (++depth > 400) throw Error("Nested too deeply");
            var n = new Node(K.Unary, op, Unary());
            depth--;
            return n;
        }

        List<Node> Arguments()
        {
            Expect("(");
            bool outer = noIn;
            noIn = false;
            var list = new List<Node>();
            while (!Is(")"))
            {
                if (Take("...")) { Modern = true; list.Add(new Node(K.Spread, Assignment())); }
                else list.Add(Assignment());
                if (!Is(")")) { Expect(","); if (Is(")")) Modern = true; }
            }
            noIn = outer;
            Next();
            return list;
        }

        /// <summary>Member: A object, S name. Index: A object, B key. Call: A function, L arguments. A chain with ?. is put into a Chain.</summary>
        Node Suffixes(Node e, bool isParent)
        {
            bool chain = false;
            while (type == Token.Mark)
            {
                if (value == ".") { Next(); e = Dot(e); }
                else if (value == "?.")
                {
                    chain = Modern = true;
                    Next();
                    if (Is("(")) e = new Node(K.Call, e) { L = Arguments() };
                    else if (Is("[")) e = Bracket(e);
                    else e = Dot(e);
                    e.Flags |= F.Optional;
                }
                else if (value == "[") e = Bracket(e);
                else if (value == "(")
                {
                    bool async = e.T == K.Id && e.S == "async" && !newLine;
                    var list = Arguments();
                    if (async && Is("=>") && !newLine) return Arrow(list, true);
                    e = new Node(K.Call, e) { L = list };
                }
                else if (value == "`") { var t = Template(true); e = new Node(K.Tagged, e, t); }
                else break;
            }
            return chain ? new Node(K.Chain, e) : e;
        }

        Node Dot(Node e)
        {
            if (type != Token.Name && type != Token.Private) throw Error("Expected a name");
            var n = new Node(K.Member, value, e);
            Next();
            return n;
        }

        Node Bracket(Node e)
        {
            Expect("[");
            bool outer = noIn;
            noIn = false;
            var n = new Node(K.Index, e, Expression());
            noIn = outer;
            Expect("]");
            return n;
        }

        /// <summary>L holds strings (Raw as written, S null when the text has a bad escape) and values in turn.</summary>
        Node Template(bool tagged)
        {
            Modern = true;
            var n = new Node(K.Template, new List<Node>());
            pos = end;
            bool outer = noIn;
            noIn = false;
            while (true)
            {
                int from = pos;
                bool good = true;
                var b = new StringBuilder();
                while (true)
                {
                    if (pos >= src.Length) throw Error("Unterminated template");
                    char c = src[pos];
                    if (c == '`' || c == '$' && pos + 1 < src.Length && src[pos + 1] == '{') break;
                    pos++;
                    if (c == '\\') { if (!Escape(b, tagged)) good = false; }
                    else if (c == '\r') { b.Append('\n'); if (pos < src.Length && src[pos] == '\n') pos++; }
                    else b.Append(c);
                }
                n.L.Add(new Node(K.Str, good ? b.ToString() : null) { Raw = src.Substring(from, pos - from).Replace("\r\n", "\n").Replace('\r', '\n'), Flags = F.Template });
                if (src[pos] == '`') { pos++; end = pos; Next(); break; }
                pos += 2;
                Next();
                n.L.Add(Expression());
                if (!Is("}")) throw Error("Expected }");
                pos = end;
            }
            noIn = outer;
            return n;
        }

        Node Primary()
        {
            Node n;
            switch (type)
            {
                case Token.Number:
                    n = new Node(K.Num, value);
                    Next();
                    return n;
                case Token.Text:
                    n = new Node(K.Str, value) { Raw = src.Substring(start, end - start) };
                    Next();
                    return n;
                case Token.Name:
                    if (!escaped)
                        switch (value)
                        {
                            case "function": return Function(0);
                            case "async":
                                {
                                    var saved = Save();
                                    Next();
                                    bool function = IsWord("function") && !newLine;
                                    Restore(saved);
                                    if (function) return Function(0);
                                    break;
                                }
                            case "class": return Class(false);
                            case "this": Next(); return new Node(K.This);
                            case "super": Next(); return new Node(K.Super);
                            case "new": return New();
                            case "import":
                                Modern = true;
                                Next();
                                if (Take(".")) { Next(); return new Node(K.Meta); }
                                return new Node(K.ImportCall, new Node(K.Id, "import")) { L = Arguments() };
                        }
                    if (reserved.Contains(value) && value != "null" && value != "true" && value != "false" && !escaped) throw Error("Unexpected " + value);
                    n = new Node(K.Id, value);
                    Next();
                    return n;
                case Token.Mark:
                    if (value == "(") return Parenthesis();
                    if (value == "[") return ArrayLiteral();
                    if (value == "{") return ObjectLiteral();
                    if (value == "`") return Template(false);
                    if (value == "/" || value == "/=") return Regex();
                    break;
            }
            throw Error(type == Token.End ? "Unexpected end" : "Unexpected " + value);
        }

        Node New()
        {
            Next();
            if (Take(".")) { Modern = true; Next(); return new Node(K.NewTarget); }
            var e = IsWord("new") ? New() : Primary();
            while (type == Token.Mark)
            {
                if (value == ".") { Next(); e = Dot(e); }
                else if (value == "[") e = Bracket(e);
                else if (value == "`") e = new Node(K.Tagged, e, Template(true));
                else break;
            }
            return new Node(K.New, e) { L = Is("(") ? Arguments() : new List<Node>() };
        }

        Node Parenthesis()
        {
            Next();
            bool outer = noIn, spread = false, comma = false;
            noIn = false;
            var list = new List<Node>();
            while (!Is(")"))
            {
                comma = false;
                if (Take("...")) { spread = true; list.Add(new Node(K.Spread, Target())); }
                else list.Add(Assignment());
                if (Is(")")) break;
                Expect(",");
                comma = true;
            }
            noIn = outer;
            Next();
            if (Is("=>") && !newLine) return Arrow(list, false);
            if (spread || comma || list.Count == 0) throw Error("Expected =>");
            return list.Count == 1 ? list[0] : new Node(K.Seq, list);
        }

        /// <summary>L holds the elements, null for a hole.</summary>
        Node ArrayLiteral()
        {
            Next();
            bool outer = noIn;
            noIn = false;
            var n = new Node(K.Array, new List<Node>());
            while (!Is("]"))
            {
                if (Take(",")) { n.L.Add(null); continue; }
                if (Take("...")) { Modern = true; n.L.Add(new Node(K.Spread, Assignment())); }
                else n.L.Add(Assignment());
                if (!Is("]")) Expect(",");
            }
            noIn = outer;
            Next();
            return n;
        }

        Node ObjectLiteral()
        {
            Next();
            bool outer = noIn;
            noIn = false;
            var n = new Node(K.Object, new List<Node>());
            while (!Is("}"))
            {
                if (Take("...")) { Modern = true; n.L.Add(new Node(K.Spread, Assignment())); }
                else n.L.Add(Member(false));
                if (!Is("}")) Expect(",");
            }
            noIn = outer;
            Next();
            return n;
        }

        /// <summary>S is the pattern, Raw the flags.</summary>
        Node Regex()
        {
            pos = start + 1;
            for (bool inClass = false; ; pos++)
            {
                if (pos >= src.Length || src[pos] == '\n' || src[pos] == '\r') throw Error("Unterminated regular expression");
                char c = src[pos];
                if (c == '\\') pos++;
                else if (c == '[') inClass = true;
                else if (c == ']') inClass = false;
                else if (c == '/' && !inClass) break;
            }
            var n = new Node(K.Regex, src.Substring(start + 1, pos - start - 1));
            int flags = ++pos;
            while (pos < src.Length && IsPart(src[pos])) pos++;
            n.Raw = src.Substring(flags, pos - flags);
            if (NeedsHelp(n)) Modern = true;
            end = pos;
            Next();
            return n;
        }

        /// <summary>Internet Explorer cannot even read a script with such an expression, so it is made at run time.</summary>
        internal static bool NeedsHelp(Node regex)
        {
            foreach (char c in regex.Raw) if (c != 'g' && c != 'i' && c != 'm') return true;
            return regex.S.Contains("(?<") || regex.S.Contains("\\p{") || regex.S.Contains("\\P{") || regex.S.Contains("(?i") || regex.S.Contains("(?-");
        }
    }
}
