using System;
using System.Collections.Generic;
using System.Linq;

namespace Lotse.Core.Script
{
    /// <summary>
    /// Turns the lowered body of a generator into the steps of a state machine for __generator of tslib. A step ends with
    /// return [code, value]: 2 return, 3 jump, 4 yield, 5 yield*, 7 end of finally. The numbers of the steps grow with
    /// their place in the script, which __generator relies on to find the right catch and finally.
    /// </summary>
    class Generator
    {
        internal class Label { public int Number = -1; }
        class Target { public string Name; public Label Break, Continue; public bool Loop; }

        readonly string state;
        readonly Resolver names;
        readonly List<string> vars;
        readonly List<Node> cases = new List<Node>();
        readonly List<Target> targets = new List<Target>();
        List<Node> now;
        string pendingLabel;

        public Generator(string state, Resolver names, List<string> vars) { this.state = state; this.names = names; this.vars = vars; }

        public List<Node> Run(List<Node> body)
        {
            foreach (var n in body) Mark(n);
            Place(new Label());
            foreach (var n in body) Statement(n);
            if (!Ended()) Add(Leave(2, null));
            if (cases.Count == 1) return cases[0].L;
            return new List<Node> { new Node(K.Switch, Field("label")) { L = cases } };
        }

        // ---- small makers ----

        static Node Id(string s) { return new Node(K.Id, s); }
        Node Field(string name) { return new Node(K.Member, name, Id(state)); }
        static Node Number(Label l) { return new Node(K.LabelNumber) { X = l }; }
        static Node Stat(Node e) { return new Node(K.Expr, e); }
        static Node Set(string to, Node value) { return Stat(new Node(K.Assign, "=", Id(to), value)); }
        static Node Leave(int code, Node value)
        {
            var l = new List<Node> { new Node(K.Num, code.ToString()) };
            if (value != null) l.Add(value);
            return new Node(K.Return, new Node(K.Array, l));
        }
        static Node Jump(Label to) { return Leave(3, Number(to)); }
        string Temp() { string t = names.Fresh("_t"); vars.Add(t); return t; }

        // The argument may itself move on to a new step, so "now" is only looked at here.
        void Add(Node n) { now.Add(n); }

        bool Ended() { return now.Count > 0 && (now[now.Count - 1].T == K.Return || now[now.Count - 1].T == K.Throw); }
        void Go(Label to) { if (!Ended()) Add(Jump(to)); }

        /// <summary>A new step begins here.</summary>
        void Place(Label l)
        {
            l.Number = cases.Count;
            if (now != null && !Ended()) Add(Stat(new Node(K.Assign, "=", Field("label"), Number(l))));
            now = new List<Node>();
            cases.Add(new Node(K.Case, now) { A = Number(l) });
        }

        /// <summary>Notes which parts hold a yield of this function.</summary>
        static bool Mark(Node n)
        {
            if (n == null || n.T == K.Func) return false;
            bool yes = n.T == K.Yield;
            if (n.T == K.Binary)
            {
                var spine = new List<Node>();
                while (n.T == K.Binary) { spine.Add(n); n = n.A; }
                yes = Mark(n);
                for (int i = spine.Count - 1; i >= 0; i--) { yes |= Mark(spine[i].B); if (yes) spine[i].Flags |= F.Yields; }
                return yes;
            }
            yes |= Mark(n.A);
            yes |= Mark(n.B);
            yes |= Mark(n.C);
            yes |= Mark(n.D);
            if (n.L != null) foreach (var c in n.L) yes |= Mark(c);
            if (yes) n.Flags |= F.Yields;
            return yes;
        }

        static bool Yields(Node n) { return n != null && n.Has(F.Yields); }

        // ---- statements ----

        Target Find(string name, bool loop)
        {
            for (int i = targets.Count - 1; i >= 0; i--)
                if (name != null ? targets[i].Name == name : loop ? targets[i].Loop : targets[i].Break != null && (targets[i].Loop || targets[i].Name == null)) return targets[i];
            throw new ScriptException("Unknown jump", 0);
        }

        /// <summary>A statement without yield stays as it is, but leaves the function in the new way.</summary>
        Node Keep(Node n, bool inLoop, bool inSwitch, List<string> labels)
        {
            if (n == null) return null;
            switch (n.T)
            {
                case K.Return: return Leave(2, n.A);
                case K.Break:
                    if (n.S != null ? labels != null && labels.Contains(n.S) : inLoop || inSwitch) return n;
                    return Jump(Find(n.S, false).Break);
                case K.Continue:
                    if (n.S != null ? labels != null && labels.Contains(n.S) : inLoop) return n;
                    return Jump(Find(n.S, true).Continue);
                case K.Block: for (int i = 0; i < n.L.Count; i++) n.L[i] = Keep(n.L[i], inLoop, inSwitch, labels); return n;
                case K.If: n.B = Keep(n.B, inLoop, inSwitch, labels); n.C = Keep(n.C, inLoop, inSwitch, labels); return n;
                case K.For: case K.ForIn: case K.While: case K.DoWhile: n.D = Keep(n.D, true, false, labels); return n;
                case K.With: n.D = Keep(n.D, inLoop, inSwitch, labels); return n;
                case K.Label: n.A = Keep(n.A, inLoop, inSwitch, new List<string>(labels ?? new List<string>()) { n.S }); return n;
                case K.Switch: foreach (var c in n.L) for (int i = 0; i < c.L.Count; i++) c.L[i] = Keep(c.L[i], inLoop, true, labels); return n;
                case K.Try: n.A = Keep(n.A, inLoop, inSwitch, labels); n.C = Keep(n.C, inLoop, inSwitch, labels); n.D = Keep(n.D, inLoop, inSwitch, labels); return n;
            }
            return n;
        }

        void Statement(Node n)
        {
            if (n == null) return;
            // What follows a jump is never reached.
            if (Ended()) { if (!Yields(n)) return; Place(new Label()); }
            if (!Yields(n)) { Add(Keep(n, false, false, null)); return; }
            string label = pendingLabel;
            pendingLabel = null;
            switch (n.T)
            {
                case K.Expr: Add(Stat(Value(n.A))); return;
                case K.Block: foreach (var s in n.L) Statement(s); return;
                case K.Return: { var v = Value(n.A); Add(Leave(2, v)); return; }
                case K.Throw: { var v = Value(n.A); Add(new Node(K.Throw, v)); return; }
                case K.Var:
                    foreach (var d in n.L) { vars.Add(d.A.S); if (d.B != null) { var v = Value(d.B); Add(Set(d.A.S, v)); } }
                    return;
                case K.If:
                    {
                        Label no = new Label(), end = n.C == null ? no : new Label();
                        Unless(Value(n.A), no);
                        Statement(n.B);
                        if (n.C != null) { Go(end); Place(no); Statement(n.C); }
                        Place(end);
                        return;
                    }
                case K.Label:
                    {
                        if (n.A.T == K.For || n.A.T == K.ForIn || n.A.T == K.While || n.A.T == K.DoWhile) { pendingLabel = n.S; Statement(n.A); return; }
                        var t = new Target { Name = n.S, Break = new Label() };
                        targets.Add(t);
                        Statement(n.A);
                        targets.Remove(t);
                        Place(t.Break);
                        return;
                    }
                case K.For:
                    {
                        if (n.A != null) { if (n.A.T == K.Var) Statement(n.A); else Add(Stat(Value(n.A))); }
                        Label start = new Label(), step = n.C == null ? start : new Label(), end = new Label();
                        Place(start);
                        if (n.B != null) Unless(Value(n.B), end);
                        Loop(n.D, label, end, step);
                        if (n.C != null) { Place(step); Add(Stat(Value(n.C))); }
                        Go(start);
                        Place(end);
                        return;
                    }
                case K.While:
                    {
                        Label start = new Label(), end = new Label();
                        Place(start);
                        Unless(Value(n.A), end);
                        Loop(n.D, label, end, start);
                        Go(start);
                        Place(end);
                        return;
                    }
                case K.DoWhile:
                    {
                        Label start = new Label(), test = new Label(), end = new Label();
                        Place(start);
                        Loop(n.D, label, end, test);
                        Place(test);
                        var again = Value(n.A);
                        Add(new Node(K.If, again, Jump(start)));
                        Place(end);
                        return;
                    }
                case K.ForIn:
                    {
                        // The names are collected first.
                        string list = Temp(), o = Temp(), key = Temp(), at = Temp();
                        Add(Set(o, Value(n.B)));
                        Add(Set(list, new Node(K.Array, new List<Node>())));
                        Add(new Node(K.ForIn, Id(key), Id(o)) { D = Stat(new Node(K.Call, new Node(K.Member, "push", Id(list))) { L = new List<Node> { Id(key) } }) });
                        Add(Set(at, new Node(K.Num, "0")));
                        Label start = new Label(), step = new Label(), end = new Label();
                        Place(start);
                        Unless(new Node(K.Binary, "<", Id(at), new Node(K.Member, "length", Id(list))), end);
                        Add(Set(key, new Node(K.Index, Id(list), Id(at))));
                        Add(new Node(K.If, new Node(K.Unary, "!", new Node(K.Binary, "in", Id(key), new Node(K.Call, Id("Object")) { L = new List<Node> { Id(o) } })), Jump(step)));
                        Add(Stat(new Node(K.Assign, "=", n.A, Id(key))));
                        Loop(n.D, label, end, step);
                        Place(step);
                        Add(Stat(new Node(K.Update, "++", Id(at))));
                        Add(Jump(start));
                        Place(end);
                        return;
                    }
                case K.Switch:
                    {
                        string value = Temp();
                        Add(Set(value, Value(n.A)));
                        var end = new Label();
                        var places = n.L.Select(c => new Label()).ToList();
                        Label other = end;
                        for (int i = 0; i < n.L.Count; i++)
                        {
                            if (n.L[i].A == null) { other = places[i]; continue; }
                            var test = Value(n.L[i].A);
                            Add(new Node(K.If, new Node(K.Binary, "===", Id(value), test), Jump(places[i])));
                        }
                        Add(Jump(other));
                        var t = new Target { Break = end };
                        targets.Add(t);
                        for (int i = 0; i < n.L.Count; i++) { Place(places[i]); foreach (var s in n.L[i].L) Statement(s); }
                        targets.Remove(t);
                        Place(end);
                        return;
                    }
                case K.Try:
                    {
                        Label start = new Label(), caught = n.C == null ? null : new Label(), last = n.D == null ? null : new Label(), end = new Label();
                        Place(start);
                        Add(Stat(new Node(K.Call, new Node(K.Member, "push", Field("trys"))) { L = new List<Node> { new Node(K.Array, new List<Node> { Number(start), caught == null ? null : Number(caught), last == null ? null : Number(last), Number(end) }) } }));
                        Statement(n.A);
                        Go(end);
                        if (caught != null)
                        {
                            Place(caught);
                            vars.Add(n.B.S);
                            Add(Set(n.B.S, Sent()));
                            Statement(n.C);
                            Go(end);
                        }
                        if (last != null)
                        {
                            Place(last);
                            Statement(n.D);
                            if (!Ended()) Add(Leave(7, null));
                        }
                        Place(end);
                        return;
                    }
            }
            throw new ScriptException("Yield in " + n.T, 0);
        }

        void Loop(Node body, string label, Label end, Label next)
        {
            var t = new Target { Name = label, Break = end, Continue = next, Loop = true };
            targets.Add(t);
            Statement(body);
            targets.Remove(t);
        }

        void Unless(Node test, Label to) { Add(new Node(K.If, new Node(K.Unary, "!", test), Jump(to))); }

        // ---- expressions ----

        Node Sent() { return new Node(K.Call, Field("sent")) { L = new List<Node>() }; }

        /// <summary>Keeps a value that must be worked out before the function pauses.</summary>
        Node Hold(Node n)
        {
            if (n == null || n.T == K.Num || n.T == K.Str || n.T == K.This || n.T == K.Func || n.T == K.LabelNumber) return n;
            // Variables made for this step are only set once.
            string t = Temp();
            Add(Set(t, n));
            return Id(t);
        }

        /// <summary>Works out the list in order; everything before the last yield is kept in variables.</summary>
        void Values(List<Node> list)
        {
            int last = list.FindLastIndex(Yields);
            for (int i = 0; i <= last; i++)
            {
                if (list[i] == null) continue;
                list[i] = Value(list[i]);
                if (i < last) list[i] = Hold(list[i]);
            }
        }

        Node Value(Node n)
        {
            if (!Yields(n)) return n;
            switch (n.T)
            {
                case K.Yield:
                    {
                        var v = n.A == null ? null : Value(n.A);
                        Add(Leave(n.Has(F.Delegate) ? 5 : 4, v));
                        Place(new Label());
                        return Sent();
                    }
                case K.Cond:
                    {
                        string t = Temp();
                        Label no = new Label(), end = new Label();
                        Unless(Value(n.A), no);
                        Add(Set(t, Value(n.B)));
                        Add(Jump(end));
                        Place(no);
                        Add(Set(t, Value(n.C)));
                        Place(end);
                        return Id(t);
                    }
                case K.Seq:
                    for (int i = 0; i < n.L.Count - 1; i++) Add(Stat(Value(n.L[i])));
                    return Value(n.L[n.L.Count - 1]);
                case K.Binary:
                    {
                        if (n.S == "&&" || n.S == "||")
                        {
                            string t = Temp();
                            var end = new Label();
                            Add(Set(t, Value(n.A)));
                            Add(new Node(K.If, n.S == "&&" ? new Node(K.Unary, "!", Id(t)) : Id(t), Jump(end)));
                            Add(Set(t, Value(n.B)));
                            Place(end);
                            return Id(t);
                        }
                        var both = new List<Node> { n.A, n.B };
                        Values(both);
                        return new Node(K.Binary, n.S, both[0], both[1]);
                    }
                case K.Assign:
                    {
                        var place = n.A;
                        if (place.T == K.Member) place = new Node(K.Member, place.S, Hold(Value(place.A)));
                        else if (place.T == K.Index) { var o = Hold(Value(place.A)); place = new Node(K.Index, o, Hold(Value(place.B))); }
                        if (n.S == "=" || !Yields(n.B)) return new Node(K.Assign, n.S, place, Value(n.B));
                        // a += yield b: the old value counts.
                        var old = Hold(place);
                        return new Node(K.Assign, "=", place, new Node(K.Binary, n.S.Substring(0, n.S.Length - 1), old, Value(n.B)));
                    }
                case K.Call:
                    {
                        if (n.L.Any(Yields) && (n.A.T == K.Member || n.A.T == K.Index))
                        {
                            var o = Hold(Value(n.A.A));
                            var f = n.A.T == K.Member ? new Node(K.Member, n.A.S, o) : new Node(K.Index, o, Value(n.A.B));
                            var held = Hold(f);
                            var args = new List<Node>(n.L);
                            Values(args);
                            args.Insert(0, o.T == K.Id ? Id(o.S) : o);
                            return new Node(K.Call, new Node(K.Member, "call", held)) { L = args };
                        }
                        if (n.A.T == K.Member && Yields(n.A)) { n.A.A = Value(n.A.A); return n; }
                        if (n.A.T == K.Index && Yields(n.A)) { var both = new List<Node> { n.A.A, n.A.B }; Values(both); n.A.A = both[0]; n.A.B = both[1]; return n; }
                        // (0, f)(yield) and f(yield)
                        var all = new List<Node> { n.A };
                        all.AddRange(n.L);
                        Values(all);
                        return new Node(K.Call, all[0]) { L = all.Skip(1).ToList() };
                    }
                case K.New:
                    {
                        var all = new List<Node> { n.A };
                        all.AddRange(n.L);
                        Values(all);
                        return new Node(K.New, all[0]) { L = all.Skip(1).ToList() };
                    }
                case K.Array: Values(n.L); return n;
                case K.Object:
                    {
                        var values = n.L.Select(p => p.B).ToList();
                        Values(values);
                        for (int i = 0; i < values.Count; i++) n.L[i].B = values[i];
                        return n;
                    }
                case K.Index: { var both = new List<Node> { n.A, n.B }; Values(both); n.A = both[0]; n.B = both[1]; return n; }
                case K.Member: case K.Unary: case K.Update: n.A = Value(n.A); return n;
            }
            throw new ScriptException("Yield in " + n.T, 0);
        }
    }
}
