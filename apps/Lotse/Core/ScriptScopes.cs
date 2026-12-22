using System;
using System.Collections.Generic;

namespace Lotse.Core.Script
{
    class Binding
    {
        public string Name, Out;
        public Scope Home;
        /// <summary>Made by let, const, class, or a function or catch in a block: each round of a loop has its own.</summary>
        public bool Lexical;
        /// <summary>Lives in the object of its scope, because functions made in a loop hold on to it.</summary>
        public bool InObject;
        public List<string> Exports;
        /// <summary>For an import: the variable of the module, and the name there.</summary>
        public string Module, Imported;
    }

    class Scope
    {
        public Scope Parent;
        public Dictionary<string, Binding> Map;
        /// <summary>The function, class or script that this scope belongs to directly. Null for a block.</summary>
        public Node Owner;
        public bool IsFunction, IsArrow, IsClass, InLoop, NeedsThis, NeedsArguments;
        /// <summary>The variable for the object with the bindings that functions made in a loop hold on to.</summary>
        public string Object;
        /// <summary>For a function: scopes around it whose object it uses.</summary>
        public List<Scope> Uses;
    }

    /// <summary>Finds out what each name means.</summary>
    class Resolver
    {
        readonly bool module;
        readonly HashSet<string> taken;
        readonly Dictionary<string, int> counts = new Dictionary<string, int>();
        readonly HashSet<string> globals = new HashSet<string>();
        Scope scope;
        int number;
        bool looping;

        // As variables of a script these would change the window instead.
        static readonly HashSet<string> dangerous = new HashSet<string> { "name", "top", "status", "parent", "self", "location", "event", "length", "closed", "history", "screen", "frames", "opener", "origin", "external", "navigator", "document", "window", "performance", "toolbar", "menubar", "scrollbars" };

        public Resolver(HashSet<string> names, bool module) { taken = names; this.module = module; }

        public string Fresh(string hint)
        {
            string name;
            do name = hint + "_" + (++number).ToString(); while (taken.Contains(name));
            return name;
        }

        public string Unused(string wanted) { if (!taken.Contains(wanted)) return wanted; return Fresh(wanted); }

        /// <summary>The name to print. Bindings of blocks become variables of the function, so they may need another name.</summary>
        public string Out(Binding b)
        {
            if (b.Out != null) return b.Out;
            bool top = b.Home.IsFunction;
            bool rename = b.Lexical && (top ? !module && b.Home.Parent == null && dangerous.Contains(b.Name) : counts[b.Name] > 1 || globals.Contains(b.Name) || b.Name == "arguments");
            return b.Out = rename ? Fresh(b.Name) : b.Name;
        }

        public string ObjectOf(Scope s) { return s.Object ?? (s.Object = Fresh("_e")); }

        Scope Enter(Node owner, bool function)
        {
            var s = new Scope { Parent = scope, Owner = owner, IsFunction = function };
            s.InLoop = looping && !function;
            return scope = s;
        }

        public Binding Declare(Scope home, string name, bool lexical)
        {
            if (home.Map == null) home.Map = new Dictionary<string, Binding>();
            Binding b;
            if (home.Map.TryGetValue(name, out b)) return b;
            home.Map[name] = b = new Binding { Name = name, Home = home, Lexical = lexical };
            int n;
            counts.TryGetValue(name, out n);
            counts[name] = n + 1;
            return b;
        }

        public Scope Run(Node program)
        {
            var top = Enter(program, true);
            Hoist(program.L, top);
            Lexicals(program.L, top, true);
            All(program.L);
            program.X = top;
            return top;
        }

        // ---- declarations ----

        /// <summary>Calls "found" for each name in a target.</summary>
        public static void Targets(Node t, Action<Node> found)
        {
            if (t == null) return;
            switch (t.T)
            {
                case K.Id: found(t); break;
                case K.Assign: Targets(t.A, found); break;
                case K.Spread: Targets(t.A, found); break;
                case K.Array: foreach (var e in t.L) Targets(e, found); break;
                case K.Object: foreach (var p in t.L) Targets(p.T == K.Spread ? p.A : p.B, found); break;
            }
        }

        void Hoist(List<Node> list, Scope home) { foreach (var n in list) Hoist(n, home); }

        /// <summary>Declares what "var" makes, wherever in the function it stands.</summary>
        void Hoist(Node n, Scope home)
        {
            if (n == null) return;
            switch (n.T)
            {
                case K.Var: if (n.S == "var") foreach (var d in n.L) Targets(d.A, id => Declare(home, id.S, false)); break;
                case K.Block: Hoist(n.L, home); break;
                case K.If: Hoist(n.B, home); Hoist(n.C, home); break;
                case K.For: case K.ForIn: case K.ForOf: Hoist(n.A, home); Hoist(n.D, home); break;
                case K.While: case K.DoWhile: case K.With: Hoist(n.D, home); break;
                case K.Label: Hoist(n.A, home); break;
                case K.Try: Hoist(n.A, home); Hoist(n.C, home); Hoist(n.D, home); break;
                case K.Switch: foreach (var c in n.L) Hoist(c.L, home); break;
                case K.Export: if (n.S == "decl") Hoist(n.A, home); break;
            }
        }

        void Lexicals(List<Node> list, Scope home, bool top)
        {
            foreach (var item in list)
            {
                var n = item;
                while (n.T == K.Label) n = n.A;
                if (n.T == K.Export && n.A != null && (n.S == "decl" || n.A.Has(F.Statement))) n = n.A;
                if (n.T == K.Var && n.S != "var") foreach (var d in n.L) Targets(d.A, id => Declare(home, id.S, true));
                else if (n.T == K.Class && n.Has(F.Statement) && n.S != null) Declare(home, n.S, true);
                else if (n.T == K.Func && n.Has(F.Statement) && n.S != null)
                {
                    if (top) { Declare(home, n.S, false); continue; }
                    // Outside of strict code a function in a block is also seen after it.
                    var function = home;
                    while (!function.IsFunction) function = function.Parent;
                    if (!home.InLoop && !module && !Hidden(home, function, n.S)) Declare(function, n.S, false); else Declare(home, n.S, true);
                }
                else if (n.T == K.Import)
                {
                    n.X = Fresh("_m");
                    foreach (var i in n.L) { var b = Declare(home, i.Raw, true); b.Module = (string)n.X; b.Imported = i.S; }
                }
            }
        }

        /// <summary>Whether a let or const between the block and its function has the same name.</summary>
        static bool Hidden(Scope from, Scope function, string name)
        {
            for (var s = from; ; s = s.Parent)
            {
                Binding b;
                if (s.Map != null && s.Map.TryGetValue(name, out b) && b.Lexical) return true;
                if (s == function) return false;
            }
        }

        // ---- uses ----

        void All(List<Node> list) { if (list != null) foreach (var n in list) if (n != null) Visit(n); }
        void Maybe(Node n) { if (n != null) Visit(n); }

        void Body(Node body)
        {
            bool outer = looping;
            looping = true;
            Maybe(body);
            looping = outer;
        }

        void Visit(Node n)
        {
            switch (n.T)
            {
                case K.Id: Use(n); return;
                case K.This: case K.Super: Outer(n, false); return;
                case K.NewTarget: Outer(n, false); for (var s = scope; s != null; s = s.Parent) if (s.IsFunction && !s.IsArrow) { n.X = s.Owner; if (s.Owner.T == K.Func && s.Owner.S == null) s.Owner.S = Fresh("F"); break; } return;
                case K.Num: case K.Str: case K.Regex: case K.Empty: case K.Break: case K.Continue: case K.Import: case K.Meta: return;
                case K.Member: Visit(n.A); return;
                case K.Binary:
                    // Long sums lean to the left.
                    while (n.T == K.Binary) { Visit(n.B); n = n.A; }
                    Visit(n);
                    return;
                case K.Block:
                    {
                        var s = Enter(null, false);
                        n.X = s;
                        Lexicals(n.L, s, false);
                        All(n.L);
                        scope = s.Parent;
                        return;
                    }
                case K.Switch:
                    {
                        Visit(n.A);
                        var s = Enter(null, false);
                        n.X = s;
                        foreach (var c in n.L) Lexicals(c.L, s, false);
                        foreach (var c in n.L) { Maybe(c.A); All(c.L); }
                        scope = s.Parent;
                        return;
                    }
                case K.For: case K.ForIn: case K.ForOf:
                    {
                        bool outer = looping;
                        looping = true;
                        var s = Enter(null, false);
                        n.X = s;
                        if (n.A != null && n.A.T == K.Var && n.A.S != "var") foreach (var d in n.A.L) Targets(d.A, id => Declare(s, id.S, true));
                        Maybe(n.A); Maybe(n.B); Maybe(n.C);
                        Maybe(n.D);
                        looping = outer;
                        scope = s.Parent;
                        return;
                    }
                case K.While: case K.DoWhile: Body(n.A); Body(n.D); return;
                case K.Try:
                    {
                        Visit(n.A);
                        if (n.C != null)
                        {
                            var s = Enter(null, false);
                            n.X = s;
                            Targets(n.B, id => Declare(s, id.S, true));
                            Maybe(n.B);
                            Visit(n.C);
                            scope = s.Parent;
                        }
                        Maybe(n.D);
                        return;
                    }
                case K.Export:
                    if (n.S == "list")
                        foreach (var e in n.L)
                        {
                            Binding b;
                            if (!scope.Map.TryGetValue(e.S, out b)) throw new ScriptException("Unknown export " + e.S, 0);
                            Export(b, e.Raw);
                        }
                    else if (n.S == "decl")
                    {
                        if (n.A.T == K.Var) foreach (var d in n.A.L) Targets(d.A, id => Export(scope.Map[id.S], id.S)); else Export(scope.Map[n.A.S], n.A.S);
                    }
                    else if (n.S == "default" && n.A.Has(F.Statement) && n.A.S != null) Export(scope.Map[n.A.S], "default");
                    Maybe(n.A);
                    return;
                case K.Func: Function(n); return;
                case K.Class:
                    {
                        if (n.S != null && n.Has(F.Statement)) { Binding b = scope.Map[n.S]; n.X = b; }
                        var s = Enter(n, false);
                        s.InLoop = false;
                        s.IsClass = true;
                        if (n.S != null) Declare(s, n.S, false);
                        Maybe(n.A); Maybe(n.B); All(n.L); Maybe(n.C); Maybe(n.D);
                        scope = s.Parent;
                        ClassScopes[n] = s;
                        return;
                    }
                case K.Prop: case K.Field: if (n.Has(F.Computed)) Visit(n.A); Maybe(n.B); return;
                case K.Template: for (int i = 1; i < n.L.Count; i += 2) Visit(n.L[i]); return;
                default: Maybe(n.A); Maybe(n.B); Maybe(n.C); Maybe(n.D); All(n.L); return;
            }
        }

        public readonly Dictionary<Node, Scope> ClassScopes = new Dictionary<Node, Scope>();

        static void Export(Binding b, string name) { (b.Exports = b.Exports ?? new List<string>()).Add(name); }

        void Function(Node n)
        {
            var before = scope;
            bool outer = looping;
            looping = false;
            if (n.S != null && !n.Has(F.Statement)) Declare(Enter(null, false), n.S, false);
            var s = Enter(n, true);
            s.IsArrow = n.Has(F.Arrow);
            foreach (var p in n.L) Targets(p, id => Declare(s, id.S, false));
            if (n.A != null) { Hoist(n.A.L, s); Lexicals(n.A.L, s, true); }
            All(n.L);
            if (n.A != null) All(n.A.L); else Visit(n.B);
            n.X = s;
            scope = before;
            looping = outer;
        }

        void Use(Node id)
        {
            Scope crossed = null;
            for (var s = scope; s != null; s = s.Parent)
            {
                Binding b;
                if (s.Map != null && s.Map.TryGetValue(id.S, out b))
                {
                    id.X = b;
                    if (crossed != null && b.Lexical && b.Home.InLoop)
                    {
                        b.InObject = true;
                        ObjectOf(b.Home);
                        crossed.Uses = crossed.Uses ?? new List<Scope>();
                        if (!crossed.Uses.Contains(b.Home)) crossed.Uses.Add(b.Home);
                    }
                    return;
                }
                if (s.IsFunction || s.IsClass) crossed = s;
            }
            if (id.S == "arguments") Outer(id, true); else globals.Add(id.S);
        }

        /// <summary>For "this" and "arguments": arrow functions take them from the function around them.</summary>
        void Outer(Node n, bool arguments)
        {
            bool crossed = false;
            for (var s = scope; s != null; s = s.Parent)
            {
                if (s.IsFunction && !s.IsArrow)
                {
                    // Generators run in an inner function, which has the same "this" but other arguments.
                    if (arguments && s.Owner.Has(F.Async | F.Generator) || !arguments && s.Owner.Has(F.Constructor) && s.Owner.Has(F.Derived)) crossed = true;
                    if (!crossed || s.Parent == null && arguments) return;
                    n.Flags |= F.Captured;
                    if (arguments) s.NeedsArguments = true; else s.NeedsThis = true;
                    return;
                }
                if (s.IsFunction || s.IsClass) crossed = true;
            }
        }
    }
}
