using System.Collections.Generic;
using System.Text;

namespace Lotse.Core.Script
{
    /// <summary>Writes a lowered script as short as is easily done.</summary>
    class Printer
    {
        readonly StringBuilder b = new StringBuilder(65536);
        char last = ';';

        public static string Print(Node program)
        {
            var p = new Printer();
            foreach (var n in program.L) p.Statement(n);
            return p.b.ToString();
        }

        /// <summary>Adds text and keeps it apart from what stands before, where the two would run together.</summary>
        void W(string s)
        {
            if (s.Length == 0) return;
            char c = s[0];
            if (Parser.IsPart(c) && Parser.IsPart(last) || c == last && (c == '+' || c == '-' || c == '/') || last == '<' && c == '!') b.Append(' ');
            b.Append(s);
            last = s[s.Length - 1];
        }

        void W(char c) { b.Append(c); last = c; }

        // ---- statements ----

        void Block(Node n)
        {
            W('{');
            if (n != null) { if (n.T == K.Block) foreach (var s in n.L) Statement(s); else Statement(n); }
            W('}');
        }

        void Body(Node n)
        {
            if (n.T == K.Block || n.T == K.If || n.T == K.Label || n.T == K.Var) Block(n); else Statement(n);
        }

        void Statement(Node n)
        {
            switch (n.T)
            {
                case K.Empty: W(';'); return;
                case K.Block: Block(n); return;
                case K.Expr:
                    if (StartsBadly(n.A)) { W('('); Expression(n.A, 0); W(')'); } else Expression(n.A, 0);
                    End();
                    return;
                case K.Var: Var(n); End(); return;
                case K.If:
                    // A loop, because "else if" chains can be long.
                    while (true)
                    {
                        W("if("); Expression(n.A, 0); W(')');
                        if (n.C == null) { Body(n.B); return; }
                        Block(n.B);
                        W("else");
                        if (n.C.T != K.If) { Body(n.C); return; }
                        n = n.C;
                    }
                case K.For:
                    W("for(");
                    if (n.A != null) { inFor = true; if (n.A.T == K.Var) Var(n.A); else Expression(n.A, 0); inFor = false; }
                    W(';'); if (n.B != null) Expression(n.B, 0);
                    W(';'); if (n.C != null) Expression(n.C, 0);
                    W(')');
                    Body(n.D);
                    return;
                case K.ForIn:
                    W("for("); if (n.A.T == K.Var) Var(n.A); else Expression(n.A, 0); W("in"); Expression(n.B, 0); W(')');
                    Body(n.D);
                    return;
                case K.While: W("while("); Expression(n.A, 0); W(')'); Body(n.D); return;
                case K.DoWhile: W("do"); Block(n.D); W("while("); Expression(n.A, 0); W(')'); End(); return;
                case K.With: W("with("); Expression(n.A, 0); W(')'); Body(n.D); return;
                case K.Return: case K.Throw: W(n.T == K.Return ? "return" : "throw"); if (n.A != null) Expression(n.A, 0); End(); return;
                case K.Break: case K.Continue: W(n.T == K.Break ? "break" : "continue"); if (n.S != null) W(n.S); End(); return;
                case K.Label: W(n.S); W(':'); Statement(n.A); return;
                case K.Try:
                    W("try"); Block(n.A);
                    if (n.C != null) { W("catch("); W(n.B.S); W(')'); Block(n.C); }
                    if (n.D != null) { W("finally"); Block(n.D); }
                    return;
                case K.Switch:
                    W("switch("); Expression(n.A, 0); W("){");
                    foreach (var c in n.L)
                    {
                        if (c.A == null) W("default"); else { W("case"); Expression(c.A, 0); }
                        W(':');
                        foreach (var s in c.L) Statement(s);
                    }
                    W('}');
                    return;
                case K.Func: Function(n); W('\n'); return;
            }
            throw new ScriptException("Cannot write " + n.T, 0);
        }

        void End() { W(";\n"); }

        void Var(Node n)
        {
            W("var");
            for (int i = 0; i < n.L.Count; i++)
            {
                if (i > 0) W(',');
                W(n.L[i].A.S);
                if (n.L[i].B != null) { W('='); Expression(n.L[i].B, 1); }
            }
        }

        /// <summary>Whether a statement would begin with a word or brace that means something else there.</summary>
        static bool StartsBadly(Node n)
        {
            while (true)
                switch (n.T)
                {
                    case K.Object: case K.Func: return true;
                    case K.Binary: case K.Assign: case K.Cond: case K.Call: case K.Member: case K.Index: n = n.A; break;
                    case K.Update: if (n.Has(F.Prefix)) return false; n = n.A; break;
                    case K.Seq: n = n.L[0]; break;
                    default: return false;
                }
        }

        // ---- expressions ----

        bool inFor;

        static int Precedence(Node n)
        {
            switch (n.T)
            {
                case K.Seq: return 0;
                case K.Assign: return 1;
                case K.Cond: return 2;
                case K.Binary: return Parser.Precedence(n.S);
                case K.Unary: return 14;
                case K.Update: return n.Has(F.Prefix) ? 14 : 15;
                case K.Call: return 17;
                case K.New: case K.Member: case K.Index: return 18;
                case K.Func: return 18;
                case K.Num: return 19;
            }
            return 20;
        }

        void Expression(Node n, int least)
        {
            bool wrap = Precedence(n) < least || inFor && n.T == K.Binary && n.S == "in";
            if (!wrap) { Bare(n); return; }
            bool outer = inFor;
            inFor = false;
            W('(');
            Bare(n);
            W(')');
            inFor = outer;
        }

        void List(List<Node> list)
        {
            for (int i = 0; i < list.Count; i++) { if (i > 0) W(','); if (list[i] != null) Expression(list[i], 1); }
        }

        void Bare(Node n)
        {
            switch (n.T)
            {
                case K.Id: W(n.S); return;
                case K.This: W("this"); return;
                case K.Num: W(n.S); return;
                case K.LabelNumber: W(((Generator.Label)n.X).Number.ToString()); return;
                case K.Str: Text(n); return;
                case K.Regex: W("/"); b.Append(n.S).Append('/').Append(n.Raw); last = n.Raw.Length > 0 ? 'x' : '/'; return;
                case K.Array: W('['); List(n.L); if (n.L.Count > 0 && n.L[n.L.Count - 1] == null) W(','); W(']'); return;
                case K.Object:
                    W('{');
                    for (int i = 0; i < n.L.Count; i++)
                    {
                        var p = n.L[i];
                        if (i > 0) W(',');
                        if (p.S == "get" || p.S == "set") { W(p.S); b.Append(' '); last = ' '; Key(p.A); Tail(p.B); continue; }
                        Key(p.A);
                        W(':');
                        Expression(p.B, 1);
                    }
                    W('}');
                    return;
                case K.Func: Function(n); return;
                case K.Unary: W(n.S); Expression(n.A, 14); return;
                case K.Update:
                    if (n.Has(F.Prefix)) { W(n.S); Expression(n.A, 14); } else { Expression(n.A, 16); W(n.S); }
                    return;
                case K.Binary:
                    {
                        // Long sums lean to the left.
                        var spine = new List<Node>();
                        int p = Parser.Precedence(n.S);
                        var first = n;
                        spine.Add(n);
                        while (first.A.T == K.Binary && Parser.Precedence(first.A.S) == p && !(inFor && first.A.S == "in")) { first = first.A; spine.Add(first); }
                        Expression(first.A, p);
                        for (int i = spine.Count - 1; i >= 0; i--) { W(spine[i].S); Expression(spine[i].B, p + 1); }
                        return;
                    }
                case K.Assign: Expression(n.A, 16); W(n.S); Expression(n.B, 1); return;
                case K.Cond: Expression(n.A, 3); W('?'); Expression(n.B, 1); W(':'); Expression(n.C, 1); return;
                case K.Seq: List(n.L); return;
                case K.Call: Expression(n.A, 17); W('('); Inside(n.L); W(')'); return;
                case K.New:
                    {
                        W("new");
                        var spine = n.A;
                        while (spine.T == K.Member || spine.T == K.Index) spine = spine.A;
                        if (spine.T == K.Call) { W('('); Expression(n.A, 0); W(')'); } else Expression(n.A, 18);
                        W('('); Inside(n.L); W(')');
                        return;
                    }
                case K.Member: Expression(n.A, n.A.T == K.Num ? 20 : 17); if (IsName(n.S)) { W('.'); b.Append(n.S); last = n.S[n.S.Length - 1]; } else { W('['); Text(new Node(K.Str, n.S)); W(']'); } return;
                case K.Index: Expression(n.A, 17); W('['); { bool outer = inFor; inFor = false; Expression(n.B, 0); inFor = outer; } W(']'); return;
            }
            throw new ScriptException("Cannot write " + n.T, 0);
        }

        void Inside(List<Node> list) { bool outer = inFor; inFor = false; List(list); inFor = outer; }

        void Function(Node n)
        {
            W("function");
            if (n.S != null) W(n.S);
            Tail(n);
        }

        void Tail(Node n)
        {
            bool outer = inFor;
            inFor = false;
            W('(');
            for (int i = 0; i < n.L.Count; i++) { if (i > 0) W(','); W(n.L[i].S); }
            W(')');
            Block(n.A);
            inFor = outer;
        }

        static bool IsName(string s)
        {
            if (s.Length == 0 || s[0] >= '0' && s[0] <= '9') return false;
            foreach (char c in s) if (!Parser.IsPart(c)) return false;
            return true;
        }

        void Key(Node n)
        {
            if (n.T == K.Num) { W(n.S); return; }
            bool name = n.S.Length > 0 && !(n.S[0] >= '0' && n.S[0] <= '9');
            foreach (char c in n.S) if (!(c >= 'a' && c <= 'z' || c >= 'A' && c <= 'Z' || c >= '0' && c <= '9' || c == '_' || c == '$')) { name = false; break; }
            if (name) W(n.S); else Text(new Node(K.Str, n.S));
        }

        void Text(Node n)
        {
            if (n.Raw != null && !n.Has(F.Template) && n.Raw.IndexOf("\\u{", System.StringComparison.Ordinal) < 0 && n.Raw.IndexOf('\u2028') < 0 && n.Raw.IndexOf('\u2029') < 0) { W(n.Raw); return; }
            b.Append('"');
            char before = ' ';
            foreach (char c in n.S)
            {
                if (c == '"' || c == '\\') b.Append('\\').Append(c);
                else if (c == '\n') b.Append("\\n");
                else if (c < 32 || c == '\u2028' || c == '\u2029' || c == '\uFEFF' || c >= '\uD800' && c <= '\uDFFF') b.Append("\\u").Append(((int)c).ToString("x4"));
                else if (c == '/' && before == '<') b.Append("\\/"); // "</script" would end an inline script
                else b.Append(c);
                before = c;
            }
            W('"');
        }
    }
}
