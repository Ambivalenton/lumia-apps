using System;
using System.Collections.Generic;
using System.Linq;

namespace Lotse.Core.Script
{
    /// <summary>
    /// Turns a script into ES5. Helpers come from tslib (__awaiter, __generator, __rest and so on) and from Web/language.js (__lo).
    /// Where the exact meaning would be slow, it takes the usual short cut: no checks for early use of let and const,
    /// iterators are not closed when a loop ends early, private members are ordinary ones with an odd name.
    /// </summary>
    class Lowering
    {
        readonly bool module;
        readonly Resolver names;
        readonly string thisName, argumentsName, exportName, unique;
        int classes;

        /// <summary>What is being written: a function, or the script itself.</summary>
        class Context
        {
            public readonly List<string> Vars = new List<string>();
            readonly HashSet<string> known = new HashSet<string>();
            /// <summary>Variables are declared further out, so "var" only assigns. For generators and modules.</summary>
            public bool Hoists;
            public List<Node> Functions = new List<Node>();
            public bool AsyncGenerator, Derived;
            public void Var(string name) { if (known.Add(name)) Vars.Add(name); }
        }

        /// <summary>Where "super" leads.</summary>
        class Home { public Node Parent, This; public bool Static; public Dictionary<string, string> Private; public Home Outer; public Node Init; }

        Context cx, outermost;
        Home home;
        Scope top;

        Lowering(bool module, Resolver names, string unique)
        {
            this.module = module;
            this.names = names;
            this.unique = unique;
            thisName = names.Unused("_this");
            argumentsName = names.Unused("_arguments");
            exportName = names.Unused("_export");
        }

        /// <exception cref="ScriptException">The script cannot be read.</exception>
        public static string Compile(string source, bool module)
        {
            var parser = new Parser(source, module);
            var program = parser.Program();
            if (!module && !parser.Modern && !parser.Names.Contains("location") && !parser.Names.Contains("Symbol") && !parser.Names.Contains("import")) return source;
            var names = new Resolver(parser.Names, module);
            uint hash = 17;
            foreach (char c in source) hash = hash * 31 + c;
            var lowering = new Lowering(module, names, "_" + (hash % 1679616).ToString("x") + "_");
            lowering.top = lowering.functionScope = names.Run(program);
            return Printer.Print(module ? lowering.Module(program) : lowering.Script(program));
        }

        // ---- small makers ----

        static Node Id(string s) { return new Node(K.Id, s); }
        static Node Str(string s) { return new Node(K.Str, s); }
        static Node Num(int n) { return new Node(K.Num, n.ToString()); }
        static Node Call(Node f, params Node[] args) { return new Node(K.Call, f) { L = args.ToList() }; }
        static Node Dot(Node o, string name) { return new Node(K.Member, name, o); }
        static Node Helper(string name, params Node[] args) { return Call(Dot(Id("__lo"), name), args); }
        static Node Set(Node to, Node value) { return new Node(K.Assign, "=", to, value); }
        static Node Stat(Node e) { return new Node(K.Expr, e); }
        static Node Undefined() { return new Node(K.Unary, "void", Num(0)); }
        static Node Bin(string op, Node a, Node b) { return new Node(K.Binary, op, a, b); }
        static Node Function(string name, List<Node> parameters, List<Node> body) { return new Node(K.Func, name) { L = parameters, A = new Node(K.Block, body) }; }
        static Node VarLine(IEnumerable<string> list) { return new Node(K.Var, "var") { L = list.Select(v => new Node(K.Decl, Id(v))).ToList() }; }

        Node Temp() { string t = names.Fresh("_t"); cx.Var(t); return Id(t); }
        /// <summary>Whether the lowered value can be written twice.</summary>
        static bool Simple(Node n) { return n.T == K.Id || n.T == K.This || n.T == K.Num || n.T == K.Str; }

        // ---- whole scripts ----

        Node Script(Node program)
        {
            cx = outermost = new Context();
            var body = Statements(program.L, null, true);
            Capture(top, body);
            return new Node(K.Program, Finish(body, cx.Vars, null));
        }

        /// <summary>Puts the variables behind "use strict".</summary>
        static List<Node> Finish(List<Node> body, List<string> vars, List<Node> functions)
        {
            int at = 0;
            while (at < body.Count && body[at].T == K.Expr && body[at].A.T == K.Str && body[at].A.Raw != null) at++;
            if (functions != null) body.InsertRange(at, functions);
            if (vars.Count > 0) body.Insert(at, VarLine(vars));
            return body;
        }

        void Capture(Scope s, List<Node> body)
        {
            int at = 0;
            while (at < body.Count && body[at].T == K.Expr && body[at].A.T == K.Str && body[at].A.Raw != null) at++;
            if (s.NeedsThis) body.Insert(at, new Node(K.Var, "var") { L = new List<Node> { new Node(K.Decl, Id(thisName), s == top && module ? Undefined() : new Node(K.This)) } });
            if (s.NeedsArguments) body.Insert(at, new Node(K.Var, "var") { L = new List<Node> { new Node(K.Decl, Id(argumentsName), Id("arguments")) } });
        }

        /// <summary>Writes a module in the form of System.register, which shim.js loads.</summary>
        Node Module(Node program)
        {
            cx = outermost = new Context { Hoists = true };
            var from = new List<Node>();
            var setters = new List<Node>();
            var ready = new List<Node>();
            foreach (var n in program.L)
            {
                if (n.T == K.Import)
                {
                    from.Add(Str(n.S));
                    cx.Var((string)n.X);
                    setters.Add(Function(null, new List<Node> { Id("m") }, new List<Node> { Stat(Set(Id((string)n.X), Id("m"))) }));
                }
                else if (n.T == K.Export && n.Raw != null)
                {
                    from.Add(Str(n.Raw));
                    Node send;
                    if (n.S == "all") send = Call(Id(exportName), Helper("all", Id("m")));
                    else send = Call(Id(exportName), new Node(K.Object, n.L.Select(e => new Node(K.Prop, "init", Str(e.Raw), e.S == "*" ? Id("m") : Dot(Id("m"), e.S))).ToList()));
                    setters.Add(Function(null, new List<Node> { Id("m") }, new List<Node> { Stat(send) }));
                }
            }
            bool waits = program.L.Any(n => Waits(n));
            var body = Statements(program.L, null, true);
            foreach (var f in cx.Functions)
            {
                Binding b;
                if (f.S != null && top.Map != null && (b = top.Map.Values.FirstOrDefault(x => !x.Lexical && x.Exports != null && x.Out == f.S)) != null) foreach (var e in b.Exports) ready.Add(Stat(Call(Id(exportName), Str(e), Id(f.S))));
            }
            // "const a = 1, b = 2" may be read by a module in a circle before it is set, so nothing more is needed for those.
            var execute = waits ? Generated(body, F.Async, new List<string>()) : body;
            var declare = new List<Node>();
            Capture(top, declare);
            if (cx.Vars.Count > 0) declare.Insert(0, VarLine(cx.Vars));
            declare.AddRange(cx.Functions);
            declare.AddRange(ready);
            declare.Add(new Node(K.Return, new Node(K.Object, new List<Node>
            {
                new Node(K.Prop, "init", Str("setters"), new Node(K.Array, setters)),
                new Node(K.Prop, "init", Str("execute"), Function(null, new List<Node>(), execute))
            })));
            var register = Call(Dot(Id("System"), "register"), new Node(K.Array, from), Function(null, new List<Node> { Id(exportName) }, declare));
            return new Node(K.Program, new List<Node> { Stat(new Node(K.Str, "use strict") { Raw = "\"use strict\"" }), new Node(K.Var, "var") { L = new List<Node> { new Node(K.Decl, Id("__loUrl"), Dot(Id("__lo"), "moduleUrl")) } }, Stat(register) });
        }

        /// <summary>Whether a statement uses await itself.</summary>
        internal static bool Waits(Node n)
        {
            if (n == null || n.T == K.Func) return false;
            if (n.T == K.Await || n.T == K.ForOf && n.Has(F.Async)) return true;
            if (n.T == K.Binary) { while (n.T == K.Binary) { if (Waits(n.B)) return true; n = n.A; } return Waits(n); }
            if (Waits(n.A) || Waits(n.B) || n.T != K.Class && (Waits(n.C) || Waits(n.D))) return true;
            if (n.L != null && n.T != K.Class) foreach (var c in n.L) if (Waits(c)) return true;
            return false;
        }

        // ---- statements ----

        /// <summary>Lowers a list of statements. Functions in it come first, as they can be called before their place.</summary>
        List<Node> Statements(List<Node> list, Scope block, bool isTop)
        {
            var result = new List<Node>(list.Count + 2);
            if (block != null && block.Object != null) { cx.Var(block.Object); result.Add(Stat(Set(Id(block.Object), new Node(K.Object, new List<Node>())))); }
            foreach (var item in list)
            {
                var n = item;
                while (n.T == K.Label) n = n.A;
                if (n.T == K.Export && n.A != null) n = n.A;
                if (n.T != K.Func || !n.Has(F.Statement)) continue;
                if (isTop)
                {
                    if (n.S == null) n.S = names.Fresh("default");
                    var b = Find(n.S);
                    var f = Func(n, b == null ? n.S : names.Out(b), false);
                    if (item.T == K.Export && item.S == "default" && b == null) { cx.Functions.Add(f); if (module) result.Insert(0, Stat(Call(Id(exportName), Str("default"), Id(f.S)))); continue; }
                    if (cx.Hoists) cx.Functions.Add(f);
                    else result.Add(f);
                }
                else
                {
                    var b = BlockBinding(block, n.S);
                    result.Add(Stat(Assigned(b, Func(n, n.S, true), true)));
                }
            }
            foreach (var n in list) Statement(n, result);
            return result;
        }

        Binding Find(string name) { Binding b; return functionScope.Map != null && functionScope.Map.TryGetValue(name, out b) ? b : null; }

        static Binding BlockBinding(Scope s, string name)
        {
            for (; s != null; s = s.Parent) { Binding b; if (s.Map != null && s.Map.TryGetValue(name, out b)) return b; }
            return null;
        }

        Scope functionScope;

        Node One(Node n)
        {
            var list = new List<Node>();
            Statement(n, list);
            return list.Count == 1 ? list[0] : new Node(K.Block, list);
        }

        void Statement(Node n, List<Node> to)
        {
            switch (n.T)
            {
                case K.Empty: return;
                case K.Import: return;
                case K.Func: if (!n.Has(F.Statement)) break; return;
                case K.Expr: { if (n.A.T == K.Str && n.A.Raw != null) { to.Add(n); return; } var e = Effect(n.A); if (e != null) to.Add(Stat(e)); return; }
                case K.Block:
                    {
                        var inner = Statements(n.L, (Scope)n.X, false);
                        to.Add(new Node(K.Block, inner));
                        return;
                    }
                case K.Var: Declare(n, to); return;
                case K.If:
                    {
                        var test = Low(n.A);
                        to.Add(new Node(K.If, test, One(n.B), n.C == null ? null : One(n.C)));
                        return;
                    }
                case K.For: For(n, to); return;
                case K.ForIn: ForIn(n, to); return;
                case K.ForOf: ForOf(n, to); return;
                case K.While: case K.DoWhile: case K.With: n.A = Low(n.A); n.D = One(n.D); to.Add(n); return;
                case K.Return:
                    if (n.A != null) n.A = Low(n.A);
                    if (cx.Derived) n.A = n.A == null ? Id(thisName) : Helper("ret", n.A, Id(thisName));
                    else if (cx.AsyncGenerator && n.A != null) n.A = new Node(K.Yield, Call(Id("__await"), n.A));
                    to.Add(n);
                    return;
                case K.Throw: n.A = Low(n.A); to.Add(n); return;
                case K.Break: case K.Continue: to.Add(n); return;
                case K.Label:
                    {
                        var inner = new List<Node>();
                        Statement(n.A, inner);
                        if (inner.Count == 0) return;
                        inner[inner.Count - 1] = new Node(K.Label, n.S, inner[inner.Count - 1]);
                        to.AddRange(inner);
                        return;
                    }
                case K.Switch:
                    {
                        n.A = Low(n.A);
                        var scope = (Scope)n.X;
                        if (scope.Object != null) { cx.Var(scope.Object); to.Add(Stat(Set(Id(scope.Object), new Node(K.Object, new List<Node>())))); }
                        foreach (var c in n.L)
                            foreach (var f in c.L)
                                if (f.T == K.Func && f.Has(F.Statement)) to.Add(Stat(Assigned(BlockBinding(scope, f.S), Func(f, f.S, true), true)));
                        foreach (var c in n.L)
                        {
                            if (c.A != null) c.A = Low(c.A);
                            var body = new List<Node>();
                            foreach (var s in c.L) Statement(s, body);
                            c.L = body;
                        }
                        to.Add(n);
                        return;
                    }
                case K.Try:
                    n.A = One(n.A);
                    if (n.C != null)
                    {
                        var scope = (Scope)n.X;
                        var body = Statements(n.C.L, (Scope)n.C.X, false);
                        var parameter = n.B;
                        if (parameter == null) n.B = Id(names.Fresh("_c"));
                        else
                        {
                            var b = parameter.T == K.Id ? (Binding)parameter.X : null;
                            if (b != null && !b.InObject) n.B = Id(names.Out(b));
                            else
                            {
                                n.B = Id(names.Fresh("_c"));
                                var first = new List<Node>();
                                if (scope.Object != null) { cx.Var(scope.Object); first.Add(Stat(Set(Id(scope.Object), new Node(K.Object, new List<Node>())))); }
                                Take(parameter, Id(n.B.S), first, true);
                                body.InsertRange(0, first);
                            }
                        }
                        n.C = new Node(K.Block, body);
                    }
                    if (n.D != null) n.D = One(n.D);
                    if (n.A.T != K.Block) n.A = new Node(K.Block, new List<Node> { n.A });
                    if (n.D != null && n.D.T != K.Block) n.D = new Node(K.Block, new List<Node> { n.D });
                    to.Add(n);
                    return;
                case K.Class:
                    {
                        if (!n.Has(F.Statement)) break;
                        var c = Class(n);
                        if (n.X == null) { to.Add(Stat(c)); return; }
                        to.Add(Stat(Assigned((Binding)n.X, c, true)));
                        return;
                    }
                case K.Export:
                    if (n.S == "decl") Statement(n.A, to);
                    else if (n.S == "default" && !(n.A.T == K.Func && n.A.Has(F.Statement)))
                    {
                        if (n.A.T == K.Class && n.A.X != null) Statement(n.A, to);
                        else to.Add(Stat(Call(Id(exportName), Str("default"), n.A.T == K.Class ? Class(n.A) : Low(n.A))));
                    }
                    return;
            }
            if (n.T == K.Func || n.T == K.Class) to.Add(Stat(Low(n)));
        }

        /// <summary>Declares a variable where the function begins and gives a value to it.</summary>
        Node Assigned(Binding b, Node value, bool declare)
        {
            if (declare && !b.InObject) cx.Var(names.Out(b));
            return Exported(b, Set(Name(b), value));
        }

        Node Name(Binding b)
        {
            if (b.Module != null) return b.Imported == "*" ? Id(b.Module) : Dot(Id(b.Module), b.Imported);
            return b.InObject ? Dot(Id(names.ObjectOf(b.Home)), b.Name) : Id(names.Out(b));
        }

        Node Exported(Binding b, Node value)
        {
            if (b != null && b.Exports != null) foreach (var e in b.Exports) value = Call(Id(exportName), Str(e), value);
            return value;
        }

        void Declare(Node n, List<Node> to)
        {
            Node line = null;
            foreach (var d in n.L)
            {
                var b = d.A.T == K.Id ? (Binding)d.A.X : null;
                if (b == null)
                {
                    line = null;
                    if (d.A.T == K.Id) to.Add(Stat(Set(Id(d.A.S), Low(d.B))));
                    else Take(d.A, Low(d.B), to, true);
                    continue;
                }
                // A let without a value starts empty in every round of a loop.
                var value = d.B != null ? Low(d.B) : n.S != "var" && (b.Home.InLoop || b.InObject) ? Undefined() : null;
                if (!cx.Hoists && !b.InObject && b.Exports == null)
                {
                    if (line == null) to.Add(line = new Node(K.Var, "var") { L = new List<Node>() });
                    line.L.Add(new Node(K.Decl, Id(names.Out(b)), value));
                    continue;
                }
                if (value == null) { if (!b.InObject) cx.Var(names.Out(b)); continue; }
                to.Add(Stat(Assigned(b, value, true)));
            }
        }

        void For(Node n, List<Node> to)
        {
            var scope = (Scope)n.X;
            var start = new List<Node>();
            if (scope.Object != null) { cx.Var(scope.Object); start.Add(Stat(Set(Id(scope.Object), new Node(K.Object, new List<Node>())))); }
            if (n.A != null)
            {
                if (n.A.T == K.Var) Declare(n.A, start); else { var e = Effect(n.A); if (e != null) start.Add(Stat(e)); }
            }
            if (start.Count == 0) n.A = null;
            else if (start.Count == 1) n.A = start[0].T == K.Expr ? start[0].A : start[0];
            else if (start.All(s => s.T == K.Expr)) n.A = new Node(K.Seq, start.Select(s => s.A).ToList());
            else { n.A = null; to.AddRange(start); }
            if (n.B != null) n.B = Low(n.B);
            if (n.C != null) n.C = Effect(n.C);
            if (scope.Object != null)
            {
                // Every round gets its own object, starting with the values of the one before.
                var copy = Set(Id(scope.Object), new Node(K.Object, scope.Map.Values.Where(b => b.InObject).Select(b => new Node(K.Prop, "init", Str(b.Name), Name(b))).ToList()));
                n.C = n.C == null ? copy : new Node(K.Seq, new List<Node> { copy, n.C });
            }
            n.D = One(n.D);
            to.Add(n);
        }

        /// <summary>Gives the value of a round to the target of a for-in or for-of loop.</summary>
        void Round(Node n, Node value, List<Node> to)
        {
            var scope = (Scope)n.X;
            if (scope.Object != null) { cx.Var(scope.Object); to.Add(Stat(Set(Id(scope.Object), new Node(K.Object, new List<Node>())))); }
            bool declares = n.A.T == K.Var;
            Take(declares ? n.A.L[0].A : n.A, value, to, declares);
        }

        static Node WithFirst(List<Node> first, Node body)
        {
            if (body.T == K.Block) first.AddRange(body.L); else first.Add(body);
            return new Node(K.Block, first);
        }

        void ForIn(Node n, List<Node> to)
        {
            n.B = Low(n.B);
            var target = n.A.T == K.Var ? n.A.L[0].A : n.A;
            var b = target.T == K.Id ? (Binding)target.X : null;
            if (b != null && !b.InObject && b.Exports == null)
            {
                if (n.A.T == K.Var && !cx.Hoists) n.A = new Node(K.Var, "var") { L = new List<Node> { new Node(K.Decl, Id(names.Out(b))) } };
                else { if (n.A.T == K.Var) cx.Var(names.Out(b)); n.A = Name(b); }
                n.D = One(n.D);
            }
            else
            {
                var key = Temp();
                var first = new List<Node>();
                Round(n, key, first);
                n.A = Id(key.S);
                n.D = WithFirst(first, One(n.D));
            }
            to.Add(n);
        }

        void ForOf(Node n, List<Node> to)
        {
            Node list = Temp(), step = Temp();
            var next = Call(Dot(Id(list.S), "next"));
            if (n.Has(F.Async)) next = Await(next);
            var loop = new Node(K.For, Set(list, Helper(n.Has(F.Async) ? "ait" : "it", Low(n.B))), new Node(K.Unary, "!", Dot(Set(step, next), "done")));
            var first = new List<Node>();
            Round(n, Dot(Id(step.S), "value"), first);
            loop.D = WithFirst(first, One(n.D));
            to.Add(loop);
        }

        // ---- patterns ----

        /// <summary>Gives a lowered value to a target of any kind.</summary>
        void Take(Node target, Node value, List<Node> to, bool declare)
        {
            switch (target.T)
            {
                case K.Id:
                    var b = (Binding)target.X;
                    if (b == null || !declare) { to.Add(Stat(Assign(target, value))); return; }
                    if (cx.Hoists || b.InObject || b.Exports != null) { to.Add(Stat(Assigned(b, value, true))); return; }
                    to.Add(new Node(K.Var, "var") { L = new List<Node> { new Node(K.Decl, Id(names.Out(b)), value) } });
                    return;
                case K.Assign:
                    {
                        if (!Simple(value) || value.T == K.Id && !value.S.StartsWith("_t_")) { var t = Temp(); to.Add(Stat(Set(t, value))); value = Id(t.S); }
                        Take(target.A, new Node(K.Cond, Bin("===", value, Undefined()), Low(target.B), Id(value.S)), to, declare);
                        return;
                    }
                case K.Array:
                    {
                        bool rest = target.L.Count > 0 && target.L[target.L.Count - 1] != null && target.L[target.L.Count - 1].T == K.Spread;
                        var t = Temp();
                        to.Add(Stat(Set(t, rest ? Helper("arr", value) : Helper("arr", value, Num(target.L.Count)))));
                        for (int i = 0; i < target.L.Count; i++)
                        {
                            var e = target.L[i];
                            if (e == null) continue;
                            if (e.T == K.Spread) Take(e.A, Call(Dot(Id(t.S), "slice"), Num(i)), to, declare);
                            else Take(e, new Node(K.Index, Id(t.S), Num(i)), to, declare);
                        }
                        return;
                    }
                case K.Object:
                    {
                        // The value may be a variable that the pattern sets.
                        Node t = value;
                        if (value.T != K.Id || !value.S.StartsWith("_t_")) { t = Temp(); to.Add(Stat(Set(t, value))); }
                        if (target.L.Count == 0) return;
                        var used = new List<Node>();
                        bool rest = target.L[target.L.Count - 1].T == K.Spread;
                        foreach (var p in target.L)
                        {
                            if (p.T == K.Spread) { Take(p.A, Call(Id("__rest"), Id(t.S), new Node(K.Array, used)), to, declare); continue; }
                            Node read;
                            if (p.Has(F.Computed))
                            {
                                var key = Low(p.A);
                                if (rest || !Simple(key)) { var k = Temp(); to.Add(Stat(Set(k, rest ? Bin("+", key, Str("")) : key))); key = Id(k.S); used.Add(Id(k.S)); }
                                read = new Node(K.Index, Id(t.S), key);
                            }
                            else
                            {
                                if (rest) used.Add(Str(p.A.S));
                                read = p.A.T == K.Num ? new Node(K.Index, Id(t.S), p.A) : p.A.S == "location" ? Helper("of", Id(t.S)) : Dot(Id(t.S), p.A.S);
                            }
                            Take(p.B, read, to, declare);
                        }
                        return;
                    }
                default: to.Add(Stat(Assign(target, value))); return;
            }
        }

        /// <summary>Gives a lowered value to a name or member that is not lowered yet.</summary>
        Node Assign(Node target, Node value)
        {
            if (target.T == K.Id)
            {
                var b = (Binding)target.X;
                if (b == null && target.S == "location") return Set(Dot(Dot(Id("__lo"), "location"), "href"), value);
                return b == null ? Set(Id(target.S), value) : Exported(b, Set(Name(b), value));
            }
            if (target.T == K.Array || target.T == K.Object)
            {
                Node t = value;
                var list = new List<Node>();
                if (value.T != K.Id || !value.S.StartsWith("_t_")) { t = Temp(); list.Add(Stat(Set(t, value))); }
                Take(target, Id(t.S), list, false);
                var all = list.Select(s => s.A).ToList();
                all.Add(Id(t.S));
                return new Node(K.Seq, all);
            }
            if (target.T == K.Member && target.S == "location" && target.A.T != K.This) return Helper("go", Low(target.A), value);
            return Set(Place(target), value);
        }

        /// <summary>A member that is to be set. Members of "super" are set on "this".</summary>
        Node Place(Node target)
        {
            if (target.T == K.Id) return target.X == null ? target.S == "location" ? Dot(Dot(Id("__lo"), "location"), "href") : Id(target.S) : Name((Binding)target.X);
            if (target.T == K.Member)
            {
                var o = target.A.T == K.Super ? This(target.A) : Low(target.A);
                return Dot(o, target.S[0] == '#' ? Private(target.S) : target.S);
            }
            if (target.T == K.Index) return new Node(K.Index, target.A.T == K.Super ? This(target.A) : Low(target.A), Low(target.B));
            return Low(target);
        }

        // ---- expressions ----

        /// <summary>Lowers an expression whose value nobody needs. May return null.</summary>
        Node Effect(Node n)
        {
            if (n.T == K.Assign && n.S == "=" && (n.A.T == K.Array || n.A.T == K.Object))
            {
                var list = new List<Node>();
                Take(n.A, Low(n.B), list, false);
                return list.Count == 0 ? null : list.Count == 1 ? list[0].A : new Node(K.Seq, list.Select(s => s.A).ToList());
            }
            if (n.T == K.Update && n.A.T == K.Id && n.A.X != null && ((Binding)n.A.X).Exports != null) n.Flags |= F.Prefix;
            if (n.T == K.Seq)
            {
                var list = new List<Node>();
                foreach (var e in n.L) { var x = Effect(e); if (x != null) { if (x.T == K.Seq) list.AddRange(x.L); else list.Add(x); } }
                return list.Count == 0 ? null : list.Count == 1 ? list[0] : new Node(K.Seq, list);
            }
            return Low(n);
        }

        void LowAll(List<Node> list) { for (int i = 0; i < list.Count; i++) if (list[i] != null) list[i] = Low(list[i]); }

        Node This(Node n) { return n.Has(F.Captured) ? Id(thisName) : new Node(K.This); }

        Node Low(Node n)
        {
            switch (n.T)
            {
                case K.Id:
                    if (n.X != null) return Name((Binding)n.X);
                    if (n.S == "location") return Dot(Id("__lo"), "location");
                    if (n.S == "arguments" && n.Has(F.Captured)) return Id(argumentsName);
                    return n;
                case K.This: return n.Has(F.Captured) ? Id(thisName) : n;
                case K.NewTarget: { var owner = (Node)n.X; return owner == null || owner.Raw == null ? Undefined() : new Node(K.Cond, Bin("instanceof", This(n), Id(owner.Raw)), Dot(This(n), "constructor"), Undefined()); }
                case K.Num: return n.S[n.S.Length - 1] == 'n' && !n.S.StartsWith("0x") || n.S.StartsWith("0x") && n.S.EndsWith("n") ? Call(Id("BigInt"), Str(n.S.Substring(0, n.S.Length - 1))) : n;
                case K.Str: return n;
                case K.Regex: return Parser.NeedsHelp(n) ? Helper("rx", Str(n.S), Str(n.Raw)) : n;
                case K.Meta: return module ? Helper("meta", Id("__loUrl")) : Helper("meta");
                case K.ImportCall: LowAll(n.L); return Call(new Node(K.Index, Id("__lo"), Str("import")), module ? Id("__loUrl") : Id("null"), n.L[0]);
                case K.Template:
                    {
                        if (n.L.Count == 1) return Str(n.L[0].S);
                        var rest = new List<Node>();
                        for (int i = 1; i < n.L.Count; i++) if ((i & 1) == 1) rest.Add(Low(n.L[i])); else if (n.L[i].S != "") rest.Add(Str(n.L[i].S));
                        return new Node(K.Call, Dot(Str(n.L[0].S), "concat")) { L = rest };
                    }
                case K.Tagged: return Tagged(n);
                case K.Array: return n.L.Any(e => e != null && e.T == K.Spread) ? Joined(n.L, true) : Plain(n);
                case K.Object: return Object(n);
                case K.Func: return Func(n, n.S, true);
                case K.Class: return Class(n);
                case K.Unary:
                    if (n.S == "typeof" && !IsGlobal(n.A)) return Helper("type", Low(n.A));
                    if (n.S == "delete" && n.A.T == K.Chain) return Chain(n.A, true);
                    if (n.S == "delete" && (n.A.T == K.Member || n.A.T == K.Index)) { n.A = Place(n.A); return Delete(n.A); } else n.A = Low(n.A);
                    return n;
                case K.Update: return Update(n);
                case K.Binary: return Binary(n);
                case K.Assign: return Assignment(n);
                case K.Cond: n.A = Low(n.A); n.B = Low(n.B); n.C = Low(n.C); return n;
                case K.Seq: LowAll(n.L); return n;
                case K.Member:
                    if (n.A.T == K.Super) return Helper("sget", SuperHome(), Str(n.S), This(n.A));
                    if (n.S == "location") return Helper("of", Low(n.A));
                    n.A = Low(n.A);
                    if (n.S[0] == '#') n.S = Private(n.S);
                    return n;
                case K.Index:
                    if (n.A.T == K.Super) return Helper("sget", SuperHome(), Low(n.B), This(n.A));
                    n.A = Low(n.A);
                    n.B = Low(n.B);
                    return n;
                case K.Chain: return Chain(n, false);
                case K.Call: return CallTo(n);
                case K.New:
                    n.A = Low(n.A);
                    if (n.L.Any(a => a.T == K.Spread)) return Helper("make", n.A, Joined(n.L, false));
                    LowAll(n.L);
                    return n;
                case K.Await: return Await(Low(n.A));
                case K.Yield:
                    if (n.A != null) n.A = Low(n.A);
                    if (!cx.AsyncGenerator) { if (n.Has(F.Delegate)) n.A = Call(Id("__values"), n.A); return n; }
                    if (n.Has(F.Delegate)) return Call2Yield(new Node(K.Yield, Call(Id("__values"), Call(Id("__asyncDelegator"), Call(Id("__asyncValues"), n.A)))) { Flags = F.Delegate });
                    return new Node(K.Yield, Call2Yield(n.A ?? Undefined()));
            }
            throw new ScriptException("Unexpected " + n.T, 0);
        }

        static Node Call2Yield(Node value) { return new Node(K.Yield, Call(Id("__await"), value)); }
        Node Await(Node value) { return new Node(K.Yield, cx.AsyncGenerator ? Call(Id("__await"), value) : value); }
        Node Plain(Node n) { LowAll(n.L); return n; }

        /// <summary>A list with spread parts as one array. "fresh" when the script may change the result.</summary>
        Node Joined(List<Node> list, bool fresh)
        {
            if (list.Count == 1 && !fresh) return Helper("arr", Low(list[0].A));
            var parts = new List<Node>();
            List<Node> run = null;
            foreach (var e in list)
            {
                if (e != null && e.T == K.Spread) { parts.Add(Helper("arr", Low(e.A))); run = null; continue; }
                if (run == null) parts.Add(new Node(K.Array, run = new List<Node>()));
                run.Add(e == null ? Undefined() : Low(e));
            }
            Node first = parts[0].T == K.Array ? parts[0] : new Node(K.Array, new List<Node>());
            return new Node(K.Call, Dot(first, "concat")) { L = parts[0].T == K.Array ? parts.Skip(1).ToList() : parts };
        }

        Node Tagged(Node n)
        {
            var quasis = n.B.L;
            var cache = names.Fresh("_q");
            outermost.Var(cache);
            var cooked = new List<Node>();
            var raw = new List<Node>();
            var args = new List<Node>();
            for (int i = 0; i < quasis.Count; i++)
                if ((i & 1) == 0) { cooked.Add(quasis[i].S == null ? Undefined() : Str(quasis[i].S)); raw.Add(Str(quasis[i].Raw)); }
                else args.Add(quasis[i]);
            var strings = Bin("||", Id(cache), Set(Id(cache), Call(Id("__makeTemplateObject"), new Node(K.Array, cooked), new Node(K.Array, raw))));
            var call = new Node(K.Call, n.A) { L = args };
            var done = CallTo(call);
            done.L.Insert(done.A.T == K.Member && done.A.S == "call" && done.Has(F.Shorthand) ? 1 : 0, strings);
            return done;
        }

        Node Object(Node n)
        {
            bool plain = true;
            HashSet<string> seen = null;
            foreach (var p in n.L)
            {
                if (p.T == K.Spread || p.Has(F.Computed)) { plain = false; break; }
                if (seen == null) seen = new HashSet<string>();
                // The same name twice is an error in the strict mode of the old engine.
                if (!seen.Add(p.S == "get" || p.S == "set" ? p.S + " " + p.A.S : p.A.S) || p.S != "get" && p.S != "set" && (seen.Contains("get " + p.A.S) || seen.Contains("set " + p.A.S))) { plain = false; break; }
            }
            var outer = home;
            Node self = null;
            if (n.L.Any(p => p.T == K.Prop && p.B.T == K.Func && !p.B.Has(F.Arrow) && UsesSuper(p.B)))
            {
                self = Temp();
                home = new Home { Outer = home, Private = null, Parent = Call(Dot(Id("Object"), "getPrototypeOf"), Id(self.S)) };
            }
            var first = new Node(K.Object, new List<Node>());
            Node result = first;
            if (plain) foreach (var p in n.L) { p.B = Low(p.B); p.S = p.S == "method" ? "init" : p.S; first.L.Add(p); }
            else
            {
                var t = Temp();
                var steps = new List<Node> { Set(t, first) };
                bool simple = true;
                HashSet<string> done = new HashSet<string>(), accessors = new HashSet<string>();
                foreach (var p in n.L)
                {
                    if (p.T == K.Spread) { simple = false; steps.Add(Call(Id("__assign"), Id(t.S), Low(p.A))); continue; }
                    bool computed = p.Has(F.Computed);
                    if (computed || !done.Add(p.A.S) || p.S == "get" || p.S == "set") simple = false;
                    if (simple) { p.S = "init"; p.B = Low(p.B); first.L.Add(p); continue; }
                    var key = computed ? Low(p.A) : p.A.T == K.Num ? p.A : Str(p.A.S);
                    if (p.S == "get" || p.S == "set") { if (!computed) accessors.Add(p.A.S); steps.Add(Helper("acc", Id(t.S), key, p.S == "get" ? Low(p.B) : Num(0), p.S == "set" ? Low(p.B) : Num(0), Num(1))); continue; }
                    if (!computed && accessors.Contains(p.A.S)) { steps.Add(Helper("field", Id(t.S), key, Low(p.B))); continue; }
                    steps.Add(Set(p.A.T == K.Str && !computed ? Dot(Id(t.S), p.A.S) : new Node(K.Index, Id(t.S), key), Low(p.B)));
                }
                steps.Add(Id(t.S));
                result = new Node(K.Seq, steps);
            }
            home = outer;
            return self == null ? result : Set(Id(self.S), result);
        }

        static bool UsesSuper(Node n)
        {
            if (n == null) return false;
            if (n.T == K.Super) return true;
            if (n.T == K.Class) return UsesSuper(n.A);
            if (n.T == K.Binary) { while (n.T == K.Binary) { if (UsesSuper(n.B)) return true; n = n.A; } return UsesSuper(n); }
            if (UsesSuper(n.A) || UsesSuper(n.B) || UsesSuper(n.C) || UsesSuper(n.D)) return true;
            if (n.L != null) foreach (var c in n.L) if (c != null && !(c.T == K.Func && !c.Has(F.Arrow)) && UsesSuper(c)) return true;
            return false;
        }

        Node Update(Node n)
        {
            var b = n.A.T == K.Id ? (Binding)n.A.X : null;
            n.A = Place(n.A);
            if (b == null || b.Exports == null) return n;
            if (n.Has(F.Prefix)) return Exported(b, n);
            var t = Temp();
            return new Node(K.Seq, new List<Node> { Set(t, n), Exported(b, Name(b)), Id(t.S) });
        }

        // The old engine knows neither these elements nor Symbol.hasInstance, which could stand in for them.
        static readonly HashSet<string> newElements = new HashSet<string> { "HTMLTemplateElement", "HTMLDialogElement", "HTMLDetailsElement", "HTMLSlotElement", "HTMLOutputElement", "HTMLPictureElement", "HTMLTimeElement", "HTMLDataElement", "HTMLMeterElement" };

        /// <summary>Whether typeof is there to find out if a name exists at all.</summary>
        static bool IsGlobal(Node n) { return n.T == K.Id && n.X == null; }

        static bool IsTypeTest(Node n)
        {
            if (n.S != "===" && n.S != "==" && n.S != "!==" && n.S != "!=") return false;
            return n.A.T == K.Unary && n.A.S == "typeof" && n.B.T == K.Str || n.B.T == K.Unary && n.B.S == "typeof" && n.A.T == K.Str;
        }

        /// <summary>
        /// Symbols are objects in the old engine, which typeof must not tell. Gives null for anything but a comparison of typeof with such a name.
        /// </summary>
        Node TypeTest(Node n)
        {
            if (!IsTypeTest(n)) return null;
            var type = n.A.T == K.Unary && n.A.S == "typeof" ? n.A : n.B;
            var name = type == n.A ? n.B : n.A;
            Node test;
            if (IsGlobal(type.A) || name.S != "object" && name.S != "symbol") test = Bin(n.S, new Node(K.Unary, "typeof", Low(type.A)), Str(name.S));
            else
            {
                test = Helper(name.S == "object" ? "isObject" : "isSymbol", Low(type.A));
                if (n.S[0] == '!') test = new Node(K.Unary, "!", test);
            }
            return test;
        }

        Node Binary(Node n)
        {
            var typeTest = TypeTest(n);
            if (typeTest != null) return typeTest;
            // Long sums lean to the left.
            var spine = new List<Node>();
            var first = n;
            while (first.T == K.Binary && (first == n || first.A.T != K.Unary && first.B.T != K.Unary || !IsTypeTest(first))) { spine.Add(first); first = first.A; }
            var value = first.T == K.Str && first.Raw == null && first.S.StartsWith("#") && spine[spine.Count - 1].S == "in" ? Str(Private(first.S)) : Low(first);
            for (int i = spine.Count - 1; i >= 0; i--)
            {
                var b = spine[i];
                var right = Low(b.B);
                if (b.S == "??")
                {
                    if (value.T == K.Id) value = new Node(K.Cond, Bin("!=", value, Id("null")), Id(value.S), right);
                    else { var t = Temp(); value = new Node(K.Cond, Bin("!=", Set(t, value), Id("null")), Id(t.S), right); }
                }
                else if (b.S == "**") value = Call(Dot(Id("Math"), "pow"), value, right);
                else if (b.S == "instanceof" && (b.B.T == K.Id && b.B.X == null || b.B.T == K.Member) && newElements.Contains(b.B.S)) value = Helper("is", value, Str(b.B.S));
                else { b.A = value; b.B = right; value = b; }
            }
            return value;
        }

        Node Assignment(Node n)
        {
            if (n.S == "=") return Assign(n.A, Low(n.B));
            var b = n.A.T == K.Id ? (Binding)n.A.X : null;
            bool logical = n.S == "&&=" || n.S == "||=" || n.S == "??=";
            if (!logical && n.S != "**=")
            {
                n.A = Place(n.A);
                n.B = Low(n.B);
                return Exported(b, n);
            }
            Node place = Place(n.A), again;
            // The object is only looked up once.
            if (place.T == K.Id) again = Id(place.S);
            else
            {
                Node o = place.A, o2 = o;
                if (!Simple(o)) { var t = Temp(); o = Set(t, o); o2 = Id(t.S); }
                if (place.T == K.Member) { again = Dot(o2, place.S); place = Dot(o, place.S); }
                else
                {
                    Node k = place.B, k2 = k;
                    if (!Simple(k)) { var t = Temp(); k = Set(t, k); k2 = Id(t.S); }
                    again = new Node(K.Index, o2, k2);
                    place = new Node(K.Index, o, k);
                }
            }
            var right = Low(n.B);
            if (n.S == "**=") return Exported(b, Set(place, Call(Dot(Id("Math"), "pow"), again, right)));
            var write = Exported(b, Set(again, right));
            if (n.S == "&&=") return Bin("&&", place, write);
            if (n.S == "||=") return Bin("||", place, write);
            if (place.T == K.Id) return new Node(K.Cond, Bin("!=", place, Id("null")), Id(place.S), write);
            var v = Temp();
            return new Node(K.Cond, Bin("!=", Set(v, place), Id("null")), Id(v.S), write);
        }

        // ---- calls ----

        Node SuperHome() { if (home == null || home.Parent == null) throw new ScriptException("Unexpected super", 0); return home.Parent; }

        Node CallTo(Node n)
        {
            var f = n.A;
            if (f.T == K.Super)
            {
                var args = n.L.Count == 1 && n.L[0].T == K.Spread && n.L[0].A.T == K.Id && n.L[0].A.S == "arguments" && n.L[0].A.X == null ? Low(n.L[0].A) : n.L.Any(a => a.T == K.Spread) ? Joined(n.L, false) : Plain(new Node(K.Array, n.L));
                var made = Set(Id(thisName), Helper("sup", Id(superName), Id(thisName), args));
                if (home.Init == null) return made;
                return new Node(K.Seq, new List<Node> { made, Call(Dot(Id(home.Init.S), "call"), Id(thisName)), Id(thisName) });
            }
            bool spread = n.L.Any(a => a.T == K.Spread);
            if ((f.T == K.Member || f.T == K.Index) && f.A.T == K.Super)
            {
                var method = f.T == K.Member ? Dot(SuperHome(), f.S) : new Node(K.Index, SuperHome(), Low(f.B));
                var self = This(f.A);
                if (spread) return new Node(K.Call, Dot(method, "apply")) { L = new List<Node> { self, Joined(n.L, false) } };
                LowAll(n.L);
                n.L.Insert(0, self);
                n.A = Dot(method, "call");
                n.Flags |= F.Shorthand;
                return n;
            }
            bool imported = f.T == K.Id && f.X != null && (((Binding)f.X).Module != null || ((Binding)f.X).InObject);
            n.A = Low(f);
            if (!spread)
            {
                // An imported function must not get its module as "this".
                if (imported) n.A = new Node(K.Seq, new List<Node> { Num(0), n.A });
                LowAll(n.L);
                return n;
            }
            var list = Joined(n.L, false);
            if (!imported && (n.A.T == K.Member || n.A.T == K.Index))
            {
                Node o = n.A.A, o2 = o;
                if (!Simple(o)) { var t = Temp(); o = Set(t, o); o2 = Id(t.S); }
                n.A.A = o;
                return Call(Dot(n.A, "apply"), o2.T == K.This ? new Node(K.This) : o2.T == K.Id ? Id(o2.S) : o2, list);
            }
            return Call(Dot(n.A, "apply"), Undefined(), list);
        }

        /// <summary>a?.b.c becomes (t = a) == null ? void 0 : t.b.c</summary>
        Node Chain(Node chain, bool delete)
        {
            var tests = new List<Node>();
            Node self;
            var value = Link(chain.A, tests, false, out self);
            if (delete) value = Delete(value);
            var test = tests[0];
            for (int i = 1; i < tests.Count; i++) test = Bin("||", test, tests[i]);
            return new Node(K.Cond, test, delete ? Id("true") : Undefined(), value);
        }

        /// <summary>"self" gets what a call of the result needs as "this", if "wanted".</summary>
        Node Link(Node n, List<Node> tests, bool wanted, out Node self)
        {
            self = null;
            if (n.T != K.Member && n.T != K.Index && n.T != K.Call) return Low(n);
            if (n.A.T == K.Super) { if (n.T != K.Call) self = This(n.A); return Low(n); }
            Node inner;
            var a = Link(n.A, tests, n.T == K.Call && (n.Has(F.Optional) || n.L.Any(x => x.T == K.Spread)), out inner);
            if (n.Has(F.Optional))
            {
                if (a.T == K.Id) tests.Add(Bin("==", a, Id("null")));
                else { var t = Temp(); tests.Add(Bin("==", Set(t, a), Id("null"))); a = t; }
                a = a.T == K.Id ? Id(a.S) : a;
            }
            if (n.T == K.Call)
            {
                bool spread = n.L.Any(x => x.T == K.Spread);
                if (inner != null && (n.Has(F.Optional) || spread || n.A.A != null && n.A.A.T == K.Super))
                {
                    if (spread) return Call(Dot(a, "apply"), inner, Joined(n.L, false));
                    LowAll(n.L);
                    n.L.Insert(0, inner);
                    return new Node(K.Call, Dot(a, "call")) { L = n.L };
                }
                if (spread) return Call(Dot(a, "apply"), Undefined(), Joined(n.L, false));
                LowAll(n.L);
                bool imported = n.A.T == K.Id && a.T == K.Member;
                return new Node(K.Call, imported ? new Node(K.Seq, new List<Node> { Num(0), a }) : a) { L = n.L };
            }
            if (wanted)
            {
                if (Simple(a)) self = a.T == K.This ? new Node(K.This) : new Node(a.T, a.S);
                else { var t = Temp(); a = Set(t, a); self = Id(t.S); }
            }
            if (n.T == K.Index) return new Node(K.Index, a, Low(n.B));
            if (n.S == "location") return Helper("of", a);
            return Dot(a, n.S[0] == '#' ? Private(n.S) : n.S);
        }

        // ---- functions ----

        /// <summary>Objects behind the stand-in for Proxy must hear of it.</summary>
        static Node Delete(Node place)
        {
            if (place.T == K.Member) return Helper("del", place.A, new Node(K.Str, place.S));
            return place.T == K.Index ? Helper("del", place.A, place.B) : new Node(K.Unary, "delete", place);
        }

        Node Func(Node n, string name, bool expression)
        {
            // Object.getPrototypeOf(async function(){}).constructor is the way to the constructor of such functions.
            if (expression && n.Has(F.Async) && !n.Has(F.Generator) && n.S == null && n.L.Count == 0 && n.A != null && n.A.L.Count == 0) return Helper("async");
            // For new.target
            n.Raw = name;
            var scope = (Scope)n.X;
            Context outer = cx;
            var outerFunction = functionScope;
            functionScope = scope;
            var inner = cx = new Context { Derived = n.Has(F.Constructor) && n.Has(F.Derived) };
            bool special = n.Has(F.Async | F.Generator);

            var before = new List<Node>();
            var parameters = new List<Node>();
            for (int i = 0; i < n.L.Count; i++)
            {
                var p = n.L[i];
                if (p.T == K.Id) { parameters.Add(Id(p.S)); continue; }
                if (p.T == K.Spread)
                {
                    var list = p.A.T == K.Id ? Id(p.A.S) : Temp();
                    if (p.A.T == K.Id) cx.Var(p.A.S);
                    before.Add(Stat(Set(list, Helper("rest", Id("arguments"), Num(i)))));
                    if (p.A.T != K.Id) Take(p.A, Id(list.S), before, true);
                    break;
                }
                if (p.T == K.Assign && p.A.T == K.Id)
                {
                    parameters.Add(Id(p.A.S));
                    before.Add(new Node(K.If, Bin("===", Id(p.A.S), Undefined()), Stat(Set(Id(p.A.S), Low(p.B)))));
                    continue;
                }
                string given = names.Fresh("_t");
                parameters.Add(Id(given));
                Take(p, Id(given), before, true);
            }

            List<Node> body;
            if (special)
            {
                cx = new Context { Hoists = true, AsyncGenerator = n.Has(F.Async) && n.Has(F.Generator) };
                body = Content(n);
                var generated = Generated(body, n.Flags, cx.Vars, cx.Functions);
                cx = inner;
                body = generated;
            }
            else body = Content(n);
            if (inner.Derived) body.Add(new Node(K.Return, Id(thisName)));
            if (n.Has(F.Constructor) && !n.Has(F.Derived) && home != null && home.Init != null) before.Insert(0, Stat(Call(Dot(Id(home.Init.S), "call"), new Node(K.This))));

            int at = 0;
            while (at < body.Count && body[at].T == K.Expr && body[at].A.T == K.Str && body[at].A.Raw != null) at++;
            body.InsertRange(at, before);
            Capture(scope, body);
            Finish(body, cx.Vars, null);
            cx = outer;
            functionScope = outerFunction;
            return Holding(Function(name, parameters, body), scope, expression);
        }

        List<Node> Content(Node n)
        {
            if (n.A != null) return Statements(n.A.L, null, true);
            return new List<Node> { new Node(K.Return, cx.AsyncGenerator ? null : Low(n.B)) };
        }

        /// <summary>Hands a function made in a loop the objects of the current round.</summary>
        static Node Holding(Node function, Scope scope, bool expression)
        {
            if (scope.Uses == null || !expression) return function;
            return new Node(K.Call, Function(null, scope.Uses.Select(s => Id(s.Object)).ToList(), new List<Node> { new Node(K.Return, function) })) { L = scope.Uses.Select(s => Id(s.Object)).ToList() };
        }

        List<Node> Generated(List<Node> body, F flags, List<string> vars, List<Node> functions = null)
        {
            var directives = body.TakeWhile(s => s.T == K.Expr && s.A.T == K.Str && s.A.Raw != null).ToList();
            body = body.Skip(directives.Count).ToList();
            string state = names.Fresh("_g");
            var machine = Call(Id("__generator"), new Node(K.This), Function(null, new List<Node> { Id(state) }, new Generator(state, names, vars).Run(body)));
            var inside = new List<Node>();
            if (vars.Count > 0) inside.Add(VarLine(vars));
            if (functions != null) inside.AddRange(functions);
            inside.Add(new Node(K.Return, machine));
            if ((flags & F.Async) != 0)
            {
                var run = Function(null, new List<Node>(), inside);
                inside = new List<Node> { new Node(K.Return, (flags & F.Generator) != 0 ? Call(Id("__asyncGenerator"), new Node(K.This), Id("arguments"), run) : Call(Id("__awaiter"), new Node(K.This), Undefined(), Undefined(), run)) };
            }
            directives.AddRange(inside);
            return directives;
        }

        // ---- classes ----

        string superName;

        string Private(string name)
        {
            for (var h = home; h != null; h = h.Outer) { string p; if (h.Private != null && h.Private.TryGetValue(name, out p)) return p; }
            throw new ScriptException("Unknown private name " + name, 0);
        }

        Node Class(Node n)
        {
            var scope = names.ClassScopes[n];
            string name = n.S ?? names.Fresh("class"), outerSuper = superName, prefix = unique + (++classes).ToString() + "_";
            var outer = home;
            var own = new Dictionary<string, string>();
            foreach (var p in n.L) if (!p.Has(F.Computed) && p.A.T == K.Str && p.A.S.StartsWith("#")) own[p.A.S] = prefix + p.A.S.Substring(1);
            foreach (var f in new[] { n.C, n.D }) if (f != null) foreach (var p in f.A.L) if (p.T == K.Field && !p.Has(F.Computed) && p.A.S.StartsWith("#")) own[p.A.S] = prefix + p.A.S.Substring(1);

            var parent = n.A == null ? null : Low(n.A);
            superName = names.Fresh("_super");
            var outerCx = cx;
            cx = new Context();
            var body = new List<Node>();
            if (parent != null) body.Add(Stat(Call(Id("__extends"), Id(name), Id(superName))));
            Node instance = parent != null ? Dot(Id(superName), "prototype") : Dot(Id("Object"), "prototype"), general = parent != null ? Id(superName) : Dot(Id("Function"), "prototype");
            var me = home = new Home { Outer = outer, Private = own, Parent = instance };

            if (n.C != null)
            {
                me.Init = Id(names.Fresh("_init"));
                n.C.A.L = FieldLines(n.C.A.L);
                body.Add(Func(n.C, me.Init.S, false));
            }
            if (n.B != null) body.Add(Func(n.B, name, false));
            else
            {
                var lines = new List<Node>();
                if (parent != null)
                {
                    var made = Helper("sup", Id(superName), new Node(K.This), Id("arguments"));
                    if (me.Init == null) lines.Add(new Node(K.Return, made));
                    else
                    {
                        lines.Add(new Node(K.Var, "var") { L = new List<Node> { new Node(K.Decl, Id(thisName), made) } });
                        lines.Add(Stat(Call(Dot(Id(me.Init.S), "call"), Id(thisName))));
                        lines.Add(new Node(K.Return, Id(thisName)));
                    }
                }
                else if (me.Init != null) lines.Add(Stat(Call(Dot(Id(me.Init.S), "call"), new Node(K.This))));
                body.Add(Function(name, new List<Node>(), lines));
            }
            foreach (var p in n.L)
            {
                bool isStatic = p.Has(F.Static);
                me.Parent = isStatic ? general : instance;
                var on = isStatic ? Id(name) : Dot(Id(name), "prototype");
                var key = p.Has(F.Computed) ? Low(p.A) : p.A.T == K.Num ? p.A : Str(p.A.S.StartsWith("#") ? own[p.A.S] : p.A.S);
                var f = Func(p.B, null, true);
                body.Add(Stat(p.S == "method" ? Helper("def", on, key, f) : Helper("acc", on, key, p.S == "get" ? f : Num(0), p.S == "set" ? f : Num(0))));
            }
            if (n.D != null)
            {
                me.Parent = general;
                n.D.A.L = FieldLines(n.D.A.L);
                body.Add(Stat(Call(Dot(Func(n.D, null, true), "call"), Id(name))));
            }
            body.Add(new Node(K.Return, Id(name)));
            Finish(body, cx.Vars, null);
            cx = outerCx;
            home = outer;
            var whole = Call(Function(null, parent == null ? new List<Node>() : new List<Node> { Id(superName) }, body));
            if (parent != null) whole.L.Add(parent);
            superName = outerSuper;
            return Holding(whole, scope, true);
        }

        /// <summary>The fields of a class as statements that are still to be lowered.</summary>
        List<Node> FieldLines(List<Node> list)
        {
            var lines = new List<Node>();
            foreach (var f in list)
            {
                if (f.T != K.Field) { lines.Add(f); continue; }
                var key = f.Has(F.Computed) ? f.A : f.A.T == K.Num ? f.A : new Node(K.Str, f.A.S.StartsWith("#") ? Private(f.A.S) : f.A.S);
                // An own property even if a parent has a setter of that name
                lines.Add(new Node(K.Expr, new Node(K.Call, new Node(K.Member, "field", new Node(K.Id, "__lo"))) { L = new List<Node> { new Node(K.This), key, f.B ?? new Node(K.Unary, "void", Num(0)) } }));
            }
            return lines;
        }
    }
}
