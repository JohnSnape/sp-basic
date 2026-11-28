using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace SpBasic.Compiler
{
    /// <summary>A QB variable, array or constant and its C# name.</summary>
    sealed class Var
    {
        public string CsName;
        public VType Type;
        public bool IsArray;
        public int Dims;
        public bool IsConst;
        public bool Module;     // static field of the program class
        public bool Shared;     // visible in every SUB / FUNCTION
        public bool Param;
        public bool Dynamic;    // REDIM / $DYNAMIC: may be ERASEd, so accessed through Qb.A()
        public bool ClassField; // a static field of the program class (module variable or STATIC local)
    }

    sealed class Scope
    {
        public readonly Dictionary<string, Var> Scalars = new Dictionary<string, Var>();   // NAME|type
        public readonly Dictionary<string, Var> AsScalars = new Dictionary<string, Var>(); // NAME (DIM x AS ...)
        public readonly Dictionary<string, Var> Arrays = new Dictionary<string, Var>();
        public readonly Dictionary<string, Var> AsArrays = new Dictionary<string, Var>();
        public readonly Dictionary<string, Var> Consts = new Dictionary<string, Var>();
        public readonly List<Var> All = new List<Var>();
    }

    sealed class Method
    {
        public Proc Proc;                 // null = module code
        public Scope Scope;               // locals (module code uses the module scope)
        public StringBuilder Body = new StringBuilder();
        public StringBuilder Locals = new StringBuilder();
        public HashSet<string> Names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public int Label;
        public bool Dispatch;             // has GOSUB / RETURN / ON ERROR
        public bool OnError;
        public int StmtCount;
        public string LineNo = "0";   // last line number seen (for ERL)
        public string PendingResume;      // R_k label to place after the current statement's own code
        public List<(int Id, string Target)> Cases = new List<(int, string)>();
        public int NextId = 100000;
        public Dictionary<string, int> LabelIds = new Dictionary<string, int>();
        public HashSet<string> Labels = new HashSet<string>();
        public Dictionary<string, int> GotoTargets = new Dictionary<string, int>();
        public Stack<(string Kind, string End)> Loops = new Stack<(string, string)>();
        public List<(int HandlerId, string Label)> HandlerCases = new List<(int, string)>(); // handlers this method runs
        public string CopyPrefix;          // emitting a copy of a module error handler inside a procedure
        public bool ForceModuleScope;      // ... whose variables are the module's
    }

    public sealed class Emitter
    {
        readonly Program prog;
        readonly string path;
        readonly string className;
        readonly Scope module = new Scope();
        readonly HashSet<string> classNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        readonly StringBuilder statics = new StringBuilder();
        readonly List<Var> classStatics = new List<Var>();
        readonly Dictionary<string, Proc> subs = new Dictionary<string, Proc>();
        readonly Dictionary<string, Proc> funcs = new Dictionary<string, Proc>();
        readonly Dictionary<Proc, string> procCs = new Dictionary<Proc, string>();
        Method m;

        static readonly HashSet<string> CsKeywords = new HashSet<string>
        {
            "abstract","as","base","bool","break","byte","case","catch","char","checked","class","const","continue","decimal",
            "default","delegate","do","double","else","enum","event","explicit","extern","false","finally","fixed","float","for",
            "foreach","goto","if","implicit","in","int","interface","internal","is","lock","long","namespace","new","null","object",
            "operator","out","override","params","private","protected","public","readonly","ref","return","sbyte","sealed","short",
            "sizeof","stackalloc","static","string","struct","switch","this","throw","true","try","typeof","uint","ulong","unchecked",
            "unsafe","ushort","using","virtual","void","volatile","while","Qb","QbArray","QbError","System","Main","MainModule"
        };

        public Emitter(Program program)
        {
            prog = program;
            path = program.SourcePath;
            className = Ident(program.Name) + "_Program";
        }

        static string Ident(string s)
        {
            var sb = new StringBuilder();
            foreach (char c in s) sb.Append(char.IsLetterOrDigit(c) ? c : '_');
            if (sb.Length == 0 || char.IsDigit(sb[0])) sb.Insert(0, '_');
            return sb.ToString();
        }

        static string Strip(string n) => n.TrimEnd('$', '%', '&', '!', '#');
        static string Up(string n) => Strip(n).ToUpperInvariant();

        CompileError Err(int line, string msg) => new CompileError(line, 0, msg);
        CompileError Err(Expr e, string msg) => new CompileError(e.Line, e.Col, msg);

        // ================= top level =================

        public string Emit()
        {
            foreach (var td in prog.Types.Values) td.CsName = ClassName(Ident(td.Name));
            foreach (var pr in prog.Procs)
            {
                string key = Up(pr.Name);
                var map = pr.Kind == "SUB" ? subs : funcs;
                if (map.ContainsKey(key) || (pr.Kind == "SUB" ? funcs : subs).ContainsKey(key))
                    throw Err(pr.Line, "Duplicate definition: " + pr.Name);
                map[key] = pr;
                procCs[pr] = ClassName(Ident(Strip(pr.Name)));
                ResolveParams(pr);
            }
            // (a DECLARE without its SUB is fine in QB until something calls it)
            FindErrorHandlers();

            // module-level code
            m = new Method { Scope = module };
            m.Dispatch = NeedsDispatch(prog.Module, out m.OnError);
            if (anyOnError) { m.Dispatch = true; m.OnError = true; }
            usesEvents = ContainsStmt(prog.Module, s => s is OnEventStmt);
            if (usesEvents) m.Dispatch = true;
            foreach (var (label, id) in resumeAtIds) m.Cases.Add((id, LabelCs(label)));
            foreach (var (label, hid) in handlerIds)
                if (moduleHandlers.ContainsKey(label)) m.HandlerCases.Add((hid, LabelCs(label)));
            var mainBody = EmitMethodBody(prog.Module);
            if (usesEvents)
                mainBody = mainBody.Replace("__EVENTCASES__", string.Concat(eventHandlers.Select(h => "case " + h.Value + ": goto " + LabelCs(h.Key) + "; ")));
            var methods = new StringBuilder();
            methods.Append(WrapMethod("static void MainModule()", mainBody, null));

            foreach (var pr in prog.Procs)
            {
                m = new Method { Proc = pr, Scope = new Scope(), LineNo = pr.LineNoBefore };
                foreach (var prm in pr.Params) DeclareParam(prm);
                string retType = pr.ReturnType != null ? CsType(pr.ReturnType) : "void";
                string body;
                if (pr.SingleLineExpr != null)
                {
                    var e = Expr(pr.SingleLineExpr);
                    var sb = new StringBuilder();
                    sb.Append(LineDirective(pr.Line));
                    sb.Append("        return " + Conv(e, pr.ReturnType, pr.SingleLineExpr) + ";\n");
                    body = sb.ToString();
                    methods.Append("\n    static " + retType + " " + procCs[pr] + "(" + ParamList(pr) + ")\n    {\n" + body + "    }\n");
                    continue;
                }
                m.Dispatch = NeedsDispatch(pr.Body, out m.OnError);
                if (anyOnError) { m.Dispatch = true; m.OnError = true; }
                body = EmitMethodBody(pr.Body);
                methods.Append(WrapMethod("static " + retType + " " + procCs[pr] + "(" + ParamList(pr) + ")", body, pr.ReturnType));
            }

            var o = new StringBuilder();
            o.Append("// <auto-generated> SP Basic: generated from " + System.IO.Path.GetFileName(path) + ". Edit the .BAS file, not this one.\n");
            o.Append("#pragma warning disable 0162, 0164, 0168, 0219, 0414, 0649, 0169, 8321\n");
            o.Append("using System;\nusing System.Collections.Generic;\nusing SpBasic.Runtime;\n\n");
            o.Append("namespace SpBasicPrograms\n{\n");
            o.Append("public static class " + className + "\n{\n");
            o.Append("#line hidden\n");
            foreach (var td in prog.Types.Values) o.Append(EmitRecord(td));
            o.Append(statics);
            o.Append("\n    public static int Main(string[] args) => Qb.Run(args, MainModule, \"" + prog.Name + "\", __Clear);\n");
            // CLEAR and RUN: every variable back to its starting value, static arrays zeroed, dynamic ones erased
            o.Append("\n    static void __Clear()\n    {\n");
            foreach (var v in classStatics)
            {
                if (v.IsConst) continue;
                if (!v.IsArray) o.Append("        " + v.CsName + " = " + InitValue(v.Type) + ";\n");
                else if (v.Dynamic) o.Append("        " + v.CsName + " = null;\n");
                else o.Append("        " + v.CsName + "?.Clear();\n");
            }
            o.Append("    }\n");
            o.Append(methods);
            o.Append("}\n}\n");
            return o.ToString();
        }

        // ================= ON ERROR =================
        // QB 4.5 has one active error handler for the whole program, and its code is at module
        // level. An error inside a SUB runs that handler, and RESUME NEXT goes on inside the SUB.
        // So each procedure gets its own copy of every module-level handler block (compiled with
        // the module's variables); a trapped error jumps to the copy right there, in the SUB's
        // own frame. RESUME line from a copy unwinds to the module (QbResumeAt).
        // A handler label inside the same SUB (QB 7 / QB64 style) is handled locally.

        bool anyOnError;
        readonly Dictionary<string, int> handlerIds = new Dictionary<string, int>();          // label -> Qb.OnErr value
        readonly Dictionary<string, List<Stmt>> moduleHandlers = new Dictionary<string, List<Stmt>>(); // label -> block
        readonly Dictionary<string, int> resumeAtIds = new Dictionary<string, int>();         // module label -> dispatch id

        void FindErrorHandlers()
        {
            var moduleLabels = new HashSet<string>();
            CollectLabelNames(prog.Module, moduleLabels);
            void Scan(List<Stmt> list, Proc owner, HashSet<string> ownLabels)
            {
                if (list == null) return;
                foreach (var s in list)
                {
                    switch (s)
                    {
                        case OnErrorStmt oe:
                            anyOnError = true;
                            if (oe.Label == null) break;
                            bool local = owner != null && ownLabels.Contains(oe.Label);
                            if (!local && !moduleLabels.Contains(oe.Label))
                                throw Err(s.Line, "Label not defined: " + oe.Label + " (an ON ERROR handler must be a label in the module-level code)");
                            if (!handlerIds.ContainsKey(oe.Label)) handlerIds[oe.Label] = handlerIds.Count + 1;
                            if (!local && !moduleHandlers.ContainsKey(oe.Label)) moduleHandlers[oe.Label] = HandlerBlock(oe.Label);
                            break;
                        case IfStmt i: foreach (var b in i.Branches) Scan(b.Body, owner, ownLabels); Scan(i.Else, owner, ownLabels); break;
                        case ForStmt f: Scan(f.Body, owner, ownLabels); break;
                        case DoStmt d: Scan(d.Body, owner, ownLabels); break;
                        case SelectStmt sel: foreach (var c in sel.Cases) Scan(c.Body, owner, ownLabels); Scan(sel.Else, owner, ownLabels); break;
                    }
                }
            }
            Scan(prog.Module, null, moduleLabels);
            foreach (var pr in prog.Procs)
            {
                var own = new HashSet<string>();
                CollectLabelNames(pr.Body, own);
                Scan(pr.Body, pr, own);
            }
            // RESUME line inside a handler block: the module must be able to jump there
            int rid = 300000;
            foreach (var block in moduleHandlers.Values)
            {
                var inBlock = new HashSet<string>();
                CollectLabelNames(block, inBlock);
                void Res(List<Stmt> list)
                {
                    if (list == null) return;
                    foreach (var s in list)
                    {
                        if (s is ResumeStmt r && r.Mode == "LABEL" && !inBlock.Contains(r.Label) && !resumeAtIds.ContainsKey(r.Label))
                            resumeAtIds[r.Label] = rid++;
                        if (s is GotoStmt g && !g.Gosub && !inBlock.Contains(g.Label) && !resumeAtIds.ContainsKey(g.Label))
                            resumeAtIds[g.Label] = rid++;
                        if (s is IfStmt i) { foreach (var b in i.Branches) Res(b.Body); Res(i.Else); }
                        if (s is SelectStmt sel) { foreach (var c in sel.Cases) Res(c.Body); Res(sel.Else); }
                    }
                }
                Res(block);
            }
        }

        static bool ContainsStmt(List<Stmt> list, Func<Stmt, bool> test)
        {
            if (list == null) return false;
            foreach (var s in list)
            {
                if (test(s)) return true;
                switch (s)
                {
                    case IfStmt i: if (i.Branches.Any(b => ContainsStmt(b.Body, test)) || ContainsStmt(i.Else, test)) return true; break;
                    case ForStmt f: if (ContainsStmt(f.Body, test)) return true; break;
                    case DoStmt d: if (ContainsStmt(d.Body, test)) return true; break;
                    case SelectStmt sel: if (sel.Cases.Any(c => ContainsStmt(c.Body, test)) || ContainsStmt(sel.Else, test)) return true; break;
                }
            }
            return false;
        }

        static void CollectLabelNames(List<Stmt> list, HashSet<string> into)
        {
            if (list == null) return;
            foreach (var s in list)
            {
                switch (s)
                {
                    case LabelStmt l: into.Add(l.Label); break;
                    case IfStmt i: foreach (var b in i.Branches) CollectLabelNames(b.Body, into); CollectLabelNames(i.Else, into); break;
                    case ForStmt f: CollectLabelNames(f.Body, into); break;
                    case DoStmt d: CollectLabelNames(d.Body, into); break;
                    case SelectStmt sel: foreach (var c in sel.Cases) CollectLabelNames(c.Body, into); CollectLabelNames(sel.Else, into); break;
                }
            }
        }

        /// <summary>The module statements of a handler: from its label up to and including the first
        /// unconditional RESUME / END at the top level of the module code.</summary>
        List<Stmt> HandlerBlock(string label)
        {
            int start = prog.Module.FindIndex(s => s is LabelStmt l && l.Label == label);
            if (start < 0) throw Err(0, "An ON ERROR handler label (" + label + ") must be at the top level of the module code, not inside a block");
            var block = new List<Stmt>();
            for (int i = start + 1; i < prog.Module.Count; i++)
            {
                var s = prog.Module[i];
                block.Add(s);
                if (s is ResumeStmt || s is EndStmt || (s is GotoStmt gt && !gt.Gosub)) break;
            }
            return block;
        }

        /// <summary>Copies of the module's handlers at the end of a procedure body.</summary>
        void EmitHandlerCopies()
        {
            foreach (var (label, block) in moduleHandlers)
            {
                int hid = handlerIds[label];
                m.CopyPrefix = "H" + hid + "_";
                m.ForceModuleScope = true;
                CollectLabels(block);
                string entry = m.CopyPrefix + "L_" + label;
                m.HandlerCases.Add((hid, entry));
                m.Body.Append("#line hidden\n");
                m.Body.Append("        // copy of the module's error handler " + label + "\n");
                Hidden(entry + ": ;");
                EmitBlock(block);
                Hidden("throw new QbError(19); // handler ended without RESUME");
                m.CopyPrefix = null;
                m.ForceModuleScope = false;
            }
        }

        string ClassName(string baseName)
        {
            string n = baseName;
            if (CsKeywords.Contains(n)) n = n + "_";
            int k = 2;
            while (classNames.Contains(n) || n == className) n = baseName + "_" + k++;
            classNames.Add(n);
            return n;
        }

        string EmitRecord(TypeDef td)
        {
            var sb = new StringBuilder();
            sb.Append("    public struct " + td.CsName + "\n    {\n");
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var inits = new List<string>();
            foreach (var f in td.Fields)
            {
                string fn = Ident(f.Name);
                if (CsKeywords.Contains(fn) || fn == td.CsName) fn += "_";
                if (!used.Add(fn)) throw Err(f.Line, "Duplicate definition: field " + f.Name + " in TYPE " + td.Name);
                string attr = f.Type.Kind == QbType.String && f.Type.FixedLen > 0 ? "[QbFixed(" + f.Type.FixedLen + ")] " : "";
                sb.Append("        " + attr + "public " + CsType(f.Type) + " " + fn + ";\n");
                if (f.Type.Kind == QbType.String) inits.Add(fn + " = " + InitValue(f.Type));
                if (f.Type.Kind == QbType.Record) inits.Add(fn + " = " + InitValue(f.Type));
            }
            sb.Append("        public static " + td.CsName + " New() => new " + td.CsName + " { " + string.Join(", ", inits) + " };\n");
            sb.Append("    }\n\n");
            return sb.ToString();
        }

        string FieldCs(TypeDef td, string name, Expr at, out VType type)
        {
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var f in td.Fields)
            {
                string fn = Ident(f.Name);
                if (CsKeywords.Contains(fn) || fn == td.CsName) fn += "_";
                if (string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase)) { type = f.Type; return fn; }
            }
            throw Err(at, "Element not defined: TYPE " + td.Name + " has no element " + name);
        }

        // ================= types =================

        string CsType(VType t)
        {
            switch (t.Kind)
            {
                case QbType.Integer: return "short";
                case QbType.Long: return "int";
                case QbType.Single: return "float";
                case QbType.Double: return "double";
                case QbType.String: return "string";
                case QbType.Record: return t.Rec.CsName;
                default: throw new InvalidOperationException("no C# type for " + t);
            }
        }

        string InitValue(VType t)
        {
            switch (t.Kind)
            {
                case QbType.String: return t.FixedLen > 0 ? "Qb.Blank(" + t.FixedLen + ")" : "\"\"";
                case QbType.Record: return t.Rec.CsName + ".New()";
                default: return "0";
            }
        }

        string ElementInit(VType t)
        {
            switch (t.Kind)
            {
                case QbType.String: return "() => " + InitValue(t);
                case QbType.Record: return "() => " + InitValue(t);
                default: return "null";
            }
        }

        /// <summary>Bytes a value occupies in QB (LEN of a non-string, RANDOM record layout).</summary>
        public static int SizeOf(VType t)
        {
            switch (t.Kind)
            {
                case QbType.Integer: return 2;
                case QbType.Long: return 4;
                case QbType.Single: return 4;
                case QbType.Double: return 8;
                case QbType.String: return t.FixedLen;
                case QbType.Record: return t.Rec.Fields.Sum(f => SizeOf(f.Type));
                default: return 0;
            }
        }

        static int Rank(QbType k) => k == QbType.Integer ? 1 : k == QbType.Long ? 2 : k == QbType.Single ? 3 : k == QbType.Double ? 4 : 0;

        // ================= variables =================

        void ResolveParams(Proc pr)
        {
            foreach (var p in pr.Params)
            {
                p.HasAs = p.Type != null;
                if (p.Type == null) p.Type = Parser.SuffixType(p.Name) ?? VType.Of(p.DefType);
                else if (Parser.SuffixType(p.Name) != null && !Parser.SuffixType(p.Name).SameAs(p.Type))
                    throw Err(pr.Line, "Parameter type mismatch: " + p.Name);
            }
        }

        string ParamList(Proc pr)
        {
            var parts = new List<string>();
            foreach (var p in pr.Params)
            {
                var v = LookupParam(p);
                if (p.IsArray) parts.Add("QbArray<" + CsType(p.Type) + "> " + v.CsName);
                else if (pr.Kind == "DEF") parts.Add(CsType(p.Type) + " " + v.CsName);
                else parts.Add("ref " + CsType(p.Type) + " " + v.CsName);
            }
            return string.Join(", ", parts);
        }

        Var LookupParam(Param p)
        {
            string up = Up(p.Name);
            if (p.IsArray)
            {
                if (m.Scope.AsArrays.TryGetValue(up, out var a)) return a;
                return m.Scope.Arrays[up + "|" + p.Type.Kind];
            }
            if (m.Scope.AsScalars.TryGetValue(up, out var v)) return v;
            return m.Scope.Scalars[up + "|" + p.Type.Kind];
        }

        void DeclareParam(Param p)
        {
            var v = new Var { Type = p.Type, IsArray = p.IsArray, Param = true, CsName = LocalName(Ident(Strip(p.Name)), p.Type, p.IsArray) };
            string up = Up(p.Name);
            bool explicitAs = p.HasAs;
            if (p.IsArray)
            {
                if (explicitAs) m.Scope.AsArrays[up] = v;
                m.Scope.Arrays[up + "|" + p.Type.Kind] = v;
            }
            else
            {
                if (explicitAs) m.Scope.AsScalars[up] = v;
                m.Scope.Scalars[up + "|" + p.Type.Kind] = v;
            }
        }

        string LocalName(string baseName, VType t, bool array)
        {
            string n = baseName;
            if (CsKeywords.Contains(n)) n += "_";
            if (m.Names.Contains(n) || classNames.Contains(n))
            {
                n = baseName + "_" + (array ? "a" : "") + TypeTag(t);
                int k = 2;
                string b = n;
                while (m.Names.Contains(n) || classNames.Contains(n)) n = b + k++;
            }
            m.Names.Add(n);
            return n;
        }

        static string TypeTag(VType t) => t.Kind == QbType.Integer ? "i" : t.Kind == QbType.Long ? "l" : t.Kind == QbType.Single ? "f" : t.Kind == QbType.Double ? "d" : t.Kind == QbType.String ? "s" : "r";

        bool InModule => m.Proc == null;
        bool InDefFn => m.Proc != null && m.Proc.Kind == "DEF";

        /// <summary>Scopes searched for a name, innermost first.</summary>
        IEnumerable<(Scope Scope, bool SharedOnly)> Scopes()
        {
            if (InModule || m.ForceModuleScope) { yield return (module, false); yield break; }
            yield return (m.Scope, false);
            yield return (module, !InDefFn);
        }

        Var FindScalar(string name, QbType defType, Expr at)
        {
            string up = Up(name);
            var suffix = Parser.SuffixType(name);
            foreach (var (sc, sharedOnly) in Scopes())
            {
                if (sc.Consts.TryGetValue(up, out var c)) return c;
                if (sc.AsScalars.TryGetValue(up, out var v) && (!sharedOnly || v.Shared))
                {
                    if (suffix != null && suffix.Kind != v.Type.Kind) throw Err(at, "Duplicate definition: " + name + " was declared AS " + v.Type);
                    return v;
                }
                if (sc.Scalars.TryGetValue(up + "|" + (suffix?.Kind ?? defType), out v) && (!sharedOnly || v.Shared)) return v;
            }
            return null;
        }

        Var FindArray(string name, QbType defType, Expr at)
        {
            string up = Up(name);
            var suffix = Parser.SuffixType(name);
            foreach (var (sc, sharedOnly) in Scopes())
            {
                if (sc.AsArrays.TryGetValue(up, out var v) && (!sharedOnly || v.Shared))
                {
                    if (suffix != null && suffix.Kind != v.Type.Kind) throw Err(at, "Duplicate definition: " + name + "() was declared AS " + v.Type);
                    return v;
                }
                if (sc.Arrays.TryGetValue(up + "|" + (suffix?.Kind ?? defType), out v) && (!sharedOnly || v.Shared)) return v;
            }
            return null;
        }

        /// <summary>Create a variable in the current method's scope (module code: a static field).</summary>
        Var Create(string name, QbType defType, VType asType, bool array, int dims, bool shared, Scope target = null, bool forceModule = false, bool staticLocal = false)
        {
            string up = Up(name);
            var suffix = Parser.SuffixType(name);
            var type = asType ?? suffix ?? VType.Of(defType);
            bool toModule = forceModule || InModule || ((InDefFn || m.ForceModuleScope) && target == null);
            var sc = target ?? (toModule ? module : m.Scope);
            var v = new Var { Type = type, IsArray = array, Dims = dims, Shared = shared, Module = sc == module };
            string baseName = Ident(Strip(name).Replace('.', '_'));
            // STATIC SUB / STATIC statement: the variable outlives the call, so it is a class field
            bool classField = v.Module || staticLocal || (sc == m.Scope && m.Proc != null && m.Proc.Static && m.Proc.Kind != "DEF");
            if (classField)
            {
                string fieldBase = v.Module ? baseName : procCs[m.Proc] + "_" + baseName;
                string n = fieldBase;
                if (CsKeywords.Contains(n)) n += "_";
                if (classNames.Contains(n))
                {
                    string b = fieldBase + "_" + (array ? "a" : "") + TypeTag(type);
                    n = b; int k = 2;
                    while (classNames.Contains(n)) n = b + k++;
                }
                classNames.Add(n);
                v.CsName = n;
                v.ClassField = true;
                string ct = array ? "QbArray<" + CsType(type) + ">" : CsType(type);
                string init = array ? "null" : InitValue(type);
                statics.Append("    static " + ct + " " + n + " = " + init + ";\n");
                classStatics.Add(v);
            }
            else
            {
                v.CsName = LocalName(baseName, type, array);
                string ct = array ? "QbArray<" + CsType(type) + ">" : CsType(type);
                m.Locals.Append("        " + ct + " " + v.CsName + " = " + (array ? "null" : InitValue(type)) + ";\n");
            }
            bool explicitAs = asType != null;
            if (array)
            {
                if (explicitAs) sc.AsArrays[up] = v;
                sc.Arrays[up + "|" + type.Kind] = v;
            }
            else
            {
                if (explicitAs) sc.AsScalars[up] = v;
                sc.Scalars[up + "|" + type.Kind] = v;
            }
            sc.All.Add(v);
            return v;
        }

        Var ScalarFor(string name, QbType defType, Expr at)
        {
            return FindScalar(name, defType, at) ?? Create(name, defType, null, false, 0, false);
        }

        Var ArrayFor(string name, QbType defType, int dims, Expr at)
        {
            var a = FindArray(name, defType, at);
            if (a != null) return a;
            // implicit array: every dimension OPTION BASE TO 10
            a = Create(name, defType, null, true, dims, false);
            var bounds = string.Join(", ", Enumerable.Repeat(prog.OptionBase + ", 10", dims));
            if (a.ClassField)
            {
                // replace the null initialiser with a real array
                string decl = "    static QbArray<" + CsType(a.Type) + "> " + a.CsName + " = null;\n";
                statics.Replace(decl, "    static QbArray<" + CsType(a.Type) + "> " + a.CsName + " = new QbArray<" + CsType(a.Type) + ">(" + ElementInit(a.Type) + ", " + bounds + ");\n");
            }
            else
            {
                string decl = "        QbArray<" + CsType(a.Type) + "> " + a.CsName + " = null;\n";
                m.Locals.Replace(decl, "        QbArray<" + CsType(a.Type) + "> " + a.CsName + " = new QbArray<" + CsType(a.Type) + ">(" + ElementInit(a.Type) + ", " + bounds + ");\n");
            }
            return a;
        }

        // ================= methods and statements =================

        static bool NeedsDispatch(List<Stmt> body, out bool onError)
        {
            bool d = false, oe = false;
            void Walk(List<Stmt> list)
            {
                if (list == null) return;
                foreach (var s in list)
                {
                    switch (s)
                    {
                        case GotoStmt g when g.Gosub: d = true; break;
                        case OnGotoStmt og when og.Gosub: d = true; break;
                        case ReturnStmt _: d = true; break;
                        case OnErrorStmt _: d = true; oe = true; break;
                        case ResumeStmt _: d = true; oe = true; break;
                        case IfStmt i: foreach (var b in i.Branches) Walk(b.Body); Walk(i.Else); break;
                        case ForStmt f: Walk(f.Body); break;
                        case DoStmt dd: Walk(dd.Body); break;
                        case SelectStmt sel: foreach (var c in sel.Cases) Walk(c.Body); Walk(sel.Else); break;
                    }
                }
            }
            Walk(body);
            onError = oe;
            return d;
        }

        string EmitMethodBody(List<Stmt> body)
        {
            CollectLabels(body);
            if (InModule && prog.Data.Count > 0)
            {
                m.Body.Append("#line hidden\n");
                m.Body.Append("        Qb.DataInit(new string[] { " + string.Join(", ", prog.Data.Select(d => CsString(d.Text))) + " },\n");
                m.Body.Append("            new bool[] { " + string.Join(", ", prog.Data.Select(d => d.Quoted ? "true" : "false")) + " });\n");
            }
            EmitBlock(body);
            if (m.OnError) Hidden("goto __exit;");
            if (!InModule && moduleHandlers.Count > 0) EmitHandlerCopies();
            foreach (var (g, gl) in m.GotoTargets)
                if (!m.Labels.Contains(g))
                {
                    if (g.StartsWith("H") && g.Contains('_'))
                        throw Err(gl, "An error handler used from a SUB can only jump inside the handler; end it with RESUME (" + g.Substring(g.IndexOf('_') + 1) + ")");
                    throw Err(gl, "Label not defined: " + g + (InModule ? "" : " (in " + m.Proc.Name + ")"));
                }
            return m.Body.ToString();
        }

        void CollectLabels(List<Stmt> list)
        {
            if (list == null) return;
            foreach (var s in list)
            {
                switch (s)
                {
                    case LabelStmt l:
                        if (!m.Labels.Add(LabelKey(l.Label))) throw Err(l.Line, "Duplicate label " + l.Label);
                        break;
                    case IfStmt i: foreach (var b in i.Branches) CollectLabels(b.Body); CollectLabels(i.Else); break;
                    case ForStmt f: CollectLabels(f.Body); break;
                    case DoStmt d: CollectLabels(d.Body); break;
                    case SelectStmt sel: foreach (var c in sel.Cases) CollectLabels(c.Body); CollectLabels(sel.Else); break;
                }
            }
        }

        string WrapMethod(string signature, string body, VType ret)
        {
            var o = new StringBuilder();
            o.Append("\n    " + signature + "\n    {\n");
            o.Append("#line hidden\n");
            if (ret != null) o.Append("        " + CsType(ret) + " __ret = " + InitValue(ret) + ";\n");
            o.Append(m.Locals);
            if (m.Dispatch)
            {
                o.Append("        int __pc = 0;\n        var __gs = new Stack<int>();\n");
                if (m.OnError)
                {
                    o.Append("        int __st = 0, __rs = 0, __nx = 0, __rn = 0, __ln = 0;\n");
                    // which handlers this method can run, and where each one starts here
                    var hc = m.HandlerCases.Select(h => (h.HandlerId, Case: DispatchId(h.Label))).ToList();
                    o.Append("        for (;;)\n        {\n          try\n          {\n");
                    o.Append(DispatchSwitch());
                    o.Append(body);
                    o.Append("#line hidden\n            goto __exit;\n          }\n");
                    bool resumeAt = InModule && resumeAtIds.Count > 0;
                    if (hc.Count > 0)
                    {
                        o.Append("          catch (QbError __e) when (!Qb.InHandler && (" + string.Join(" || ", hc.Select(h => "Qb.OnErr == " + h.HandlerId)) + "))\n          {\n");
                        o.Append("            Qb.Err = (short)__e.Code; Qb.Erl = __ln; Qb.InHandler = true; __rs = __st; __rn = __nx;\n");
                        o.Append("            switch (Qb.OnErr) { " + string.Concat(hc.Select(h => "case " + h.HandlerId + ": __pc = " + h.Case + "; break; ")) + "}\n");
                        o.Append("          }\n");
                    }
                    if (resumeAt) o.Append("          catch (QbResumeAt __r) { if (!__r.Goto) { Qb.InHandler = false; Qb.Err = 0; } __pc = __r.Id; }\n");
                    if (hc.Count == 0 && !resumeAt) o.Append("          finally { }\n");
                    o.Append("        }\n");
                }
                else
                {
                    o.Append(DispatchSwitch());
                    o.Append(body);
                }
            }
            else o.Append(body);
            o.Append("#line hidden\n        __exit:\n");
            o.Append(ret != null ? "        return __ret;\n" : "        return;\n");
            o.Append("    }\n");
            return o.ToString();
        }

        string DispatchSwitch() =>
            "            __dispatch:\n            switch (__pc)\n            {\n                case 0: break;\n" +
            string.Concat(m.Cases.Select(c => "                case " + c.Id + ": goto " + c.Target + ";\n")) +
            "            }\n";

        readonly Dictionary<string, string[]> sourceLines = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);

        /// <summary>#line for a statement on this source line. The C# 10 span form makes the
        /// debugger highlight the BASIC line's code (first to last character, without a trailing
        /// ' comment), not the C# statement's columns laid over the BASIC line. codeColumn is the
        /// column where the C# code starts on the next line.</summary>
        string LineDirective(int line, int codeColumn = 9)
        {
            var (file, ln) = line >= 1 && line <= prog.Origins.Count ? prog.Origins[line - 1] : (path, line);
            string esc = file.Replace("\\", "\\\\");
            if (!sourceLines.TryGetValue(file, out var lines))
            {
                try { lines = System.IO.File.ReadAllText(file, Encoding.Latin1).Replace("\r", "").Split('\n'); }
                catch (Exception) { lines = Array.Empty<string>(); }
                sourceLines[file] = lines;
            }
            if (ln >= 1 && ln <= lines.Length)
            {
                string t = lines[ln - 1];
                int start = 0, end = t.Length - 1;
                bool q = false;
                for (int i = 0; i <= end; i++)
                {
                    if (t[i] == '"') q = !q;
                    else if (t[i] == '\'' && !q) { end = i - 1; break; }
                }
                while (start <= end && char.IsWhiteSpace(t[start])) start++;
                while (end >= start && char.IsWhiteSpace(t[end])) end--;
                if (start <= end)
                    return "#line (" + ln + ", " + (start + 1) + ") - (" + ln + ", " + (end + 2) + ") " + codeColumn + " \"" + esc + "\"\n";
            }
            return "#line " + ln + " \"" + esc + "\"\n";
        }

        void Line(int line, string code)
        {
            // a block's opening brace is a stepping point of its own: keep it out of the BASIC line
            if (code.StartsWith("{ "))
            {
                m.Body.Append("#line hidden\n        {\n");
                code = code.Substring(2);
            }
            m.Body.Append(LineDirective(line));
            // one BASIC statement can become several C# statements (PRINT is a block with a call
            // per item, FOR sets three variables): only the first is a stepping point, so one F10
            // in the debugger is one BASIC statement
            int cut = FirstStatementEnd(code);
            if (cut > 0 && cut < code.Length - 1 && code.Substring(cut + 1).Trim().Length > 0)
            {
                m.Body.Append("        " + code.Substring(0, cut + 1) + "\n");
                m.Body.Append("#line hidden\n");
                m.Body.Append("        " + code.Substring(cut + 1).TrimStart() + "\n");
            }
            else m.Body.Append("        " + code + "\n");
            FlushResume();
        }

        /// <summary>Index of the ';' ending the first C# statement (outside parentheses, inside
        /// braces or not), or -1.</summary>
        static int FirstStatementEnd(string code)
        {
            int depth = 0;
            for (int i = 0; i < code.Length; i++)
            {
                char c = code[i];
                if (c == '"' || c == '\'')
                {
                    for (i++; i < code.Length && code[i] != c; i++) if (code[i] == '\\') i++;
                    continue;
                }
                if (c == '(' || c == '[') depth++;
                else if (c == ')' || c == ']') depth--;
                else if (c == ';' && depth == 0) return i;
            }
            return -1;
        }

        void Hidden(string code)
        {
            m.Body.Append("#line hidden\n");
            m.Body.Append("        " + code + "\n");
        }

        string NewLabel(string prefix) => "_" + prefix + ++m.Label;

        /// <summary>A BASIC label's C# name; inside a handler copy, labels get the copy's prefix.</summary>
        string LabelCs(string label) => (m.CopyPrefix ?? "") + "L_" + label.Replace('.', '_');

        /// <summary>Key for label bookkeeping (defined / jumped to) in the current method.</summary>
        string LabelKey(string label) => (m.CopyPrefix ?? "") + label;

        int DispatchId(string target)
        {
            if (m.LabelIds.TryGetValue(target, out int id)) return id;
            id = m.NextId++;
            m.LabelIds[target] = id;
            m.Cases.Add((id, target));
            return id;
        }

        void EmitBlock(List<Stmt> list)
        {
            if (list == null) return;
            foreach (var s in list) EmitStmt(s);
        }

        void EmitStmt(Stmt s)
        {
            if (s is LabelStmt lab)
            {
                if (m.OnError && lab.IsNumber)
                {
                    m.LineNo = lab.Label;
                    Hidden(LabelCs(lab.Label) + ": ;");
                }
                else Hidden(LabelCs(lab.Label) + ": ;");
                return;
            }
            FlushResume();
            EventCheck();
            if (m.OnError)
            {
                // S_k: RESUME retries from here.  R_k: RESUME NEXT continues from there. R_k is
                // placed right after the statement's own code; for IF, FOR, DO and SELECT that is
                // after the header (the condition test), so an error in an IF condition goes on
                // into the THEN branch, as QB64-PE does.
                int k = ++m.StmtCount;
                m.Cases.Add((k, "S_" + k));
                int rid = m.NextId++;
                m.Cases.Add((rid, "R_" + k));
                Hidden("S_" + k + ": __st = " + k + "; __nx = " + rid + "; __ln = " + m.LineNo + ";");
                m.PendingResume = "R_" + k;
            }
            EmitStmtBody(s);
            FlushResume();
        }

        /// <summary>ON TIMER / ON KEY: between statements (and on every loop's way back), GOSUB the
        /// handler of an event that is due. Module-level code only: events wait while a SUB runs.</summary>
        void EventCheck()
        {
            if (!(usesEvents && InModule && m.CopyPrefix == null)) return;
            int rid = m.NextId++;
            string ret = "_evret" + rid;
            m.Cases.Add((rid, ret));
            Hidden("if (Qb.AnyEvents) { int __ev = Qb.EventDue(); if (__ev != 0) { __gs.Push(-" + rid + "); switch (__ev) { __EVENTCASES__ } } }");
            Hidden(ret + ": ;");
        }

        void FlushResume()
        {
            if (m.PendingResume == null) return;
            string l = m.PendingResume;
            m.PendingResume = null;
            Hidden(l + ": ;");
        }

        void EmitStmtBody(Stmt s)
        {
            switch (s)
            {
                case AssignStmt a: EmitAssign(a); break;
                case PrintStmt p: EmitPrint(p); break;
                case IfStmt i: EmitIf(i); break;
                case ForStmt f: EmitFor(f); break;
                case DoStmt d: EmitDo(d); break;
                case SelectStmt sel: EmitSelect(sel); break;
                case ExitStmt e: EmitExit(e); break;
                case GotoStmt g: EmitGoto(g); break;
                case OnGotoStmt og: EmitOnGoto(og); break;
                case ReturnStmt r: EmitReturn(r); break;
                case OnErrorStmt oe:
                    if (oe.Label == null) Line(s.Line, "Qb.OnErr = 0;");
                    else
                    {
                        int hid = handlerIds[oe.Label];
                        // a handler label in this same procedure (QB 7 / QB64 style) runs here
                        if (!InModule && m.CopyPrefix == null && m.Labels.Contains(LabelKey(oe.Label)) && !m.HandlerCases.Any(h => h.HandlerId == hid))
                            m.HandlerCases.Add((hid, LabelCs(oe.Label)));
                        Line(s.Line, "Qb.OnErr = " + hid + ";");
                    }
                    break;
                case ResumeStmt rs: EmitResume(rs); break;
                case EndStmt _: Line(s.Line, "Qb.End();"); break;
                case ErrorStmt er: Line(s.Line, "Qb.Error(" + Conv(Expr(er.Code), VType.Int, er.Code) + ");"); break;
                case CallStmt c: Line(s.Line, EmitCall(c) + ";"); break;
                case DimStmt d: EmitDim(d); break;
                case SharedStmt sh: EmitShared(sh); break;
                case ConstStmt c: EmitConst(c); break;
                case OpenStmt o:
                    Line(s.Line, "Qb.Open(" + StrArg(o.File) + ", '" + o.Mode + "', " + DblArg(o.Number) + (o.RecLen != null ? ", " + DblArg(o.RecLen) : "") + ");");
                    break;
                case EraseStmt er:
                    {
                        var parts = new List<string>();
                        foreach (var (n, dt) in er.Names)
                        {
                            var arr = FindArray(n, dt, null) ?? throw Err(s.Line, "Array not defined: " + n);
                            parts.Add(arr.Dynamic ? arr.CsName + " = null;" : arr.CsName + "?.Clear();");
                        }
                        Line(s.Line, string.Join(" ", parts));
                        break;
                    }
                case FieldStmt fs: EmitField(fs); break;
                case SetStmt st:
                    {
                        var t = LValue(st.Target);
                        if (t.Type.Kind != QbType.String) throw Err(s.Line, "Type mismatch: " + (st.Right ? "RSET" : "LSET") + " needs a string variable");
                        Line(s.Line, t.Code + " = Qb." + (st.Right ? "RSet" : "LSet") + "(" + t.Code + ", " + StrArg(st.Value) + ");");
                        break;
                    }
                case GetPutStmt gp: EmitGetPut(gp); break;
                case GfxStmt gs: EmitGfx(gs); break;
                case OnEventStmt ev:
                    {
                        if (!InModule || m.CopyPrefix != null) throw Err(s.Line, "ON " + ev.Kind + " belongs in the module-level code");
                        m.GotoTargets.TryAdd(LabelKey(ev.Label), s.Line);
                        int hid = EventHandlerId(ev.Label);
                        Line(s.Line, ev.Kind == "TIMER" ? "Qb.OnTimer(" + DblArg(ev.Number) + ", " + hid + ");" : "Qb.OnKey(" + DblArg(ev.Number) + ", " + hid + ");");
                        break;
                    }
                case EventStateStmt es:
                    Line(s.Line, es.Kind == "TIMER" ? "Qb.TimerState(" + es.State + ");" : "Qb.KeyState(" + DblArg(es.Number) + ", " + es.State + ");");
                    break;
                case UnsupportedStmt us:
                    if (!Driver.Stubs) throw Err(s.Line, us.What + " " + us.Why);
                    Line(s.Line, "Qb.Unsupported(" + CsString(us.What) + ", " + CsString(us.Why) + ");");
                    break;
                case CloseStmt c:
                    if (c.Numbers.Count == 0) Line(s.Line, "Qb.CloseAll();");
                    else Line(s.Line, string.Join(" ", c.Numbers.Select(n => "Qb.Close(" + DblArg(n) + ");")));
                    break;
                case InputStmt inp: EmitInput(inp); break;
                case ReadStmt r: EmitRead(r); break;
                case RestoreStmt r:
                    if (r.Label == null) Line(s.Line, "Qb.Restore(0);");
                    else
                    {
                        if (!prog.DataLabels.TryGetValue(r.Label, out int idx)) throw Err(s.Line, "Label not defined: " + r.Label);
                        Line(s.Line, "Qb.Restore(" + idx + ");");
                    }
                    break;
                case SwapStmt sw:
                    {
                        var a = LValue(sw.A); var b = LValue(sw.B);
                        if (!a.Type.SameAs(b.Type)) throw Err(s.Line, "Type mismatch: SWAP needs two variables of the same type");
                        Line(s.Line, "Qb.Swap(ref " + a.Code + ", ref " + b.Code + ");");
                        break;
                    }
                case MidAssignStmt mid:
                    {
                        var t = LValue(mid.Target);
                        if (t.Type.Kind != QbType.String) throw Err(s.Line, "Type mismatch: MID$ statement needs a string variable");
                        string len = mid.Length != null ? DblArg(mid.Length) : "2147483647.0";
                        Line(s.Line, t.Code + " = Qb.MidSet(" + t.Code + ", " + DblArg(mid.Start) + ", " + len + ", " + StrArg(mid.Value) + ");");
                        break;
                    }
                case BuiltinStmt b: EmitBuiltinStmt(b); break;
                default: throw Err(s.Line, "Statement not supported yet: " + s.GetType().Name);
            }
        }

        // ---------- assignment ----------

        void EmitAssign(AssignStmt a)
        {
            // FUNCTION / DEF FN result
            if (m.Proc != null && m.Proc.Kind != "SUB" && a.Target.Args == null && a.Target.Members.Count == 0
                && Up(a.Target.Name) == Up(m.Proc.Name))
            {
                var v = Expr(a.Value);
                Line(a.Line, "__ret = " + Conv(v, m.Proc.ReturnType, a.Value) + ";");
                return;
            }
            var lv = LValue(a.Target);
            var e = Expr(a.Value);
            Line(a.Line, Store(lv, e, a.Value) + ";");
        }

        string Store((string Code, VType Type, bool Refable) lv, (string Code, VType Type) e, Expr at)
        {
            if (lv.Type.Kind == QbType.Record)
            {
                if (!e.Type.SameAs(lv.Type)) throw Err(at, "Type mismatch: can't assign " + e.Type + " to " + lv.Type);
                return lv.Code + " = " + e.Code;
            }
            if (lv.Type.Kind == QbType.String && lv.Type.FixedLen > 0)
            {
                if (e.Type.Kind != QbType.String) throw Err(at, "Type mismatch: a string variable needs a string value");
                return lv.Code + " = Qb.Fix(" + e.Code + ", " + lv.Type.FixedLen + ")";
            }
            return lv.Code + " = " + Conv(e, lv.Type, at);
        }

        // ---------- PRINT / WRITE ----------

        void EmitPrint(PrintStmt p)
        {
            string ch = p.Channel == null ? "Qb.Screen" : "Qb.File(" + DblArg(p.Channel) + ")";
            var parts = new List<string>();
            if (p.Using != null)
            {
                var items = p.Items.Where(i => i.E != null).Select(i =>
                {
                    var e = Expr(i.E);
                    if (e.Type.Kind == QbType.Record) throw Err(i.E, "Type mismatch: can't PRINT a whole TYPE variable");
                    return e.Code;
                }).ToList();
                parts.Add("__c.Using(" + StrArg(p.Using) + (items.Count > 0 ? ", " + string.Join(", ", items) : "") + ");");
                var last = p.Items.Count > 0 ? p.Items[p.Items.Count - 1] : null;
                if (last == null || last.Sep == null) parts.Add("__c.NewLine();");
            }
            else if (p.Write)
            {
                var items = p.Items.Where(i => i.E != null).ToList();
                for (int k = 0; k < items.Count; k++)
                {
                    var e = Expr(items[k].E);
                    if (e.Type.Kind == QbType.Record) throw Err(items[k].E, "Type mismatch: can't WRITE a whole TYPE variable");
                    parts.Add("__c.WriteItem(" + e.Code + ", " + (k == items.Count - 1 ? "true" : "false") + ");");
                }
                parts.Add("__c.NewLine();");
            }
            else
            {
                PrintItem last = null;
                foreach (var it in p.Items)
                {
                    if (it.Func == "TAB") parts.Add("__c.Tab(" + DblArg(it.E) + ");");
                    else if (it.Func == "SPC") parts.Add("__c.Spc(" + DblArg(it.E) + ");");
                    else if (it.E != null)
                    {
                        var e = Expr(it.E);
                        if (e.Type.Kind == QbType.String) parts.Add("__c.Str(" + e.Code + ");");
                        else if (e.Type.IsNumeric) parts.Add("__c.Num(" + e.Code + ");");
                        else throw Err(it.E, "Type mismatch: can't PRINT a whole TYPE variable");
                    }
                    if (it.Sep == ",") parts.Add("__c.Comma();");
                    last = it;
                }
                if (last == null || last.Sep == null) parts.Add("__c.NewLine();");
            }
            Line(p.Line, "{ var __c = " + ch + "; " + string.Join(" ", parts) + " }");
        }

        // ---------- IF / loops ----------

        void EmitIf(IfStmt i)
        {
            string end = NewLabel("endif");
            for (int k = 0; k < i.Branches.Count; k++)
            {
                var (cond, body) = i.Branches[k];
                string next = NewLabel("else");
                Line(cond.Line > 0 ? cond.Line : i.Line, "if (!(" + Cond(cond) + ")) goto " + next + ";");
                EmitBlock(body);
                Hidden("goto " + end + ";");
                Hidden(next + ": ;");
            }
            EmitBlock(i.Else);
            Hidden(end + ": ;");
        }

        void EmitFor(ForStmt f)
        {
            var lv = LValue(f.Var);
            if (!lv.Type.IsNumeric) throw Err(f.Var, "Type mismatch: FOR needs a numeric variable");
            string ct = CsType(lv.Type);
            int n = ++m.Label;
            string lim = "__lim" + n, stp = "__stp" + n;
            m.Locals.Append("        " + ct + " " + lim + " = 0, " + stp + " = 0;\n");
            string top = "_for" + n, next = "_next" + n, end = "_endfor" + n;
            var from = Expr(f.From);
            var to = Expr(f.To);
            string step = f.Step != null ? Conv(Expr(f.Step), lv.Type, f.Step) : (lv.Type.Kind == QbType.Integer ? "(short)1" : "1");
            Line(f.Line, Store(lv, from, f.From) + "; " + lim + " = " + Conv(to, lv.Type, f.To) + "; " + stp + " = " + step + ";");
            Hidden(top + ":");
            Line(f.Line, "if (" + stp + " >= 0 ? " + lv.Code + " > " + lim + " : " + lv.Code + " < " + lim + ") goto " + end + ";");
            m.Loops.Push(("FOR", end));
            EmitBlock(f.Body);
            m.Loops.Pop();
            Hidden(next + ":");
            string inc = Arith("+", (lv.Code, lv.Type), (stp, lv.Type), f.Var).Code;
            EventCheck();
            if (Driver.NoChecks && (lv.Type.Kind == QbType.Integer || lv.Type.Kind == QbType.Long))
            {
                // --no-checks: a counter stepping past the type's range ends the loop instead of
                // wrapping back into it (QB64-PE does the same)
                Line(f.NextLine, "{ long __n = (long)" + lv.Code + " + " + stp + "; if (" + stp + " >= 0 ? __n > " + lim + " : __n < " + lim + ") { "
                    + lv.Code + " = unchecked((" + CsType(lv.Type) + ")__n); goto " + end + "; } " + lv.Code + " = (" + CsType(lv.Type) + ")__n; } goto " + top + ";");
            }
            else Line(f.NextLine, lv.Code + " = " + inc + "; goto " + top + ";");
            Hidden(end + ": ;");
        }

        void EmitDo(DoStmt d)
        {
            int n = ++m.Label;
            string top = "_do" + n, end = "_enddo" + n;
            Hidden(top + ":");
            if (d.PreCond != null)
                Line(d.Line, "if (" + (d.PreUntil ? "" : "!") + "(" + Cond(d.PreCond) + ")) goto " + end + ";");
            m.Loops.Push((d.IsWhileWend ? "WHILE" : "DO", end));
            EmitBlock(d.Body);
            m.Loops.Pop();
            EventCheck();
            if (d.PostCond != null)
                Line(d.LoopLine, "if (" + (d.PostUntil ? "!" : "") + "(" + Cond(d.PostCond) + ")) goto " + top + ";");
            else Line(d.LoopLine, "goto " + top + ";");
            Hidden(end + ": ;");
        }

        void EmitSelect(SelectStmt sel)
        {
            var subj = Expr(sel.Subject);
            if (subj.Type.Kind == QbType.Record) throw Err(sel.Subject, "Type mismatch: SELECT CASE needs a number or a string");
            var st = subj.Type.Kind == QbType.String ? VType.Str : subj.Type;
            int n = ++m.Label;
            string tmp = "__sel" + n;
            m.Locals.Append("        " + CsType(st) + " " + tmp + " = " + InitValue(st) + ";\n");
            Line(sel.Line, tmp + " = " + subj.Code + ";");
            var raw = new RawExpr { Code = tmp, Type = st, Line = sel.Line };
            string end = "_endsel" + n;
            int k = 0;
            foreach (var (tests, body, line) in sel.Cases)
            {
                string next = "_case" + n + "_" + ++k;
                var conds = new List<string>();
                foreach (var t in tests)
                {
                    if (t.Rel == "TO")
                        conds.Add("(" + Cond(new Binary { Op = ">=", L = raw, R = t.A, Line = line }) + ") && (" + Cond(new Binary { Op = "<=", L = raw, R = t.B, Line = line }) + ")");
                    else
                        conds.Add(Cond(new Binary { Op = t.Rel ?? "=", L = raw, R = t.A, Line = line }));
                }
                Line(line, "if (!(" + string.Join(" || ", conds.Select(c => "(" + c + ")")) + ")) goto " + next + ";");
                EmitBlock(body);
                Hidden("goto " + end + ";");
                Hidden(next + ": ;");
            }
            if (sel.Else != null)
            {
                EmitBlock(sel.Else);
            }
            Hidden(end + ": ;");
        }

        void EmitExit(ExitStmt e)
        {
            switch (e.What)
            {
                case "FOR":
                case "DO":
                    foreach (var l in m.Loops)
                        if (l.Kind == e.What) { Line(e.Line, "goto " + l.End + ";"); return; }
                    throw Err(e.Line, "EXIT " + e.What + " not within " + e.What);
                default:
                    if (m.Proc == null || (m.Proc.Kind != e.What && !(e.What == "DEF" && m.Proc.Kind == "DEF")))
                        throw Err(e.Line, "EXIT " + e.What + " not within " + e.What);
                    Line(e.Line, "goto __exit;");
                    return;
            }
        }

        void EmitGoto(GotoStmt g)
        {
            if (!g.Gosub && m.CopyPrefix != null && !m.Labels.Contains(LabelKey(g.Label)))
            {
                // GOTO out of a module error handler copied into a SUB: unwind to the module line
                Line(g.Line, "throw new QbResumeAt(" + resumeAtIds[g.Label] + ", true);");
                return;
            }
            m.GotoTargets.TryAdd(LabelKey(g.Label), g.Line);
            if (!g.Gosub) { Line(g.Line, "goto " + LabelCs(g.Label) + ";"); return; }
            int id = m.NextId++;
            string ret = "_ret" + id;
            m.Cases.Add((id, ret));
            Line(g.Line, "__gs.Push(" + id + "); goto " + LabelCs(g.Label) + ";");
            Hidden(ret + ": ;");
        }

        void EmitOnGoto(OnGotoStmt og)
        {
            foreach (var l in og.Labels) m.GotoTargets.TryAdd(LabelKey(l), og.Line);
            string cases = string.Concat(og.Labels.Select((l, i) => "case " + (i + 1) + ": goto " + LabelCs(l) + "; "));
            string idx = Conv(Expr(og.Index), VType.Lng, og.Index);
            int n = ++m.Label;
            string v = "__on" + n;
            m.Locals.Append("        int " + v + " = 0;\n");
            if (!og.Gosub)
            {
                Line(og.Line, v + " = " + idx + "; if (" + v + " < 0 || " + v + " > 255) throw new QbError(5); switch (" + v + ") { " + cases + "}");
                return;
            }
            int id = m.NextId++;
            string ret = "_ret" + id;
            m.Cases.Add((id, ret));
            Line(og.Line, v + " = " + idx + "; if (" + v + " < 0 || " + v + " > 255) throw new QbError(5); if (" + v + " >= 1 && " + v + " <= " + og.Labels.Count + ") { __gs.Push(" + id + "); switch (" + v + ") { " + cases + "} }");
            Hidden(ret + ": ;");
        }

        void EmitReturn(ReturnStmt r)
        {
            if (r.Label == null)
            {
                Line(r.Line, "if (__gs.Count == 0) throw new QbError(3); __pc = __gs.Pop(); if (__pc < 0) { __pc = -__pc; Qb.EventDone(); } goto __dispatch;");
            }
            else
            {
                m.GotoTargets.TryAdd(LabelKey(r.Label), r.Line);
                Line(r.Line, "if (__gs.Count == 0) throw new QbError(3); if (__gs.Pop() < 0) Qb.EventDone(); goto " + LabelCs(r.Label) + ";");
            }
        }

        void EmitResume(ResumeStmt r)
        {
            string reset = "if (!Qb.InHandler) throw new QbError(20); Qb.InHandler = false; Qb.Err = 0; ";
            switch (r.Mode)
            {
                case "NEXT": Line(r.Line, reset + "__pc = __rn; goto __dispatch;"); break;
                case "LABEL":
                    if (m.CopyPrefix != null && !m.Labels.Contains(LabelKey(r.Label)))
                    {
                        // handler copy in a SUB resuming at a module line: unwind to the module
                        Line(r.Line, reset + "throw new QbResumeAt(" + resumeAtIds[r.Label] + ");");
                        break;
                    }
                    m.GotoTargets.TryAdd(LabelKey(r.Label), r.Line);
                    Line(r.Line, reset + "goto " + LabelCs(r.Label) + ";");
                    break;
                default: Line(r.Line, reset + "__pc = __rs; goto __dispatch;"); break;
            }
        }

        // ---------- DIM / SHARED / CONST ----------

        void EmitDim(DimStmt d)
        {
            foreach (var it in d.Items)
            {
                bool isArray = it.Bounds != null;
                if (!isArray)
                {
                    var existing = FindScalar(it.Name, it.DefType, null);
                    bool here = existing != null && (InModule ? existing.Module : !existing.Module);
                    if (here && (it.AsType != null || d.Common || d.Shared))
                    {
                        if (it.AsType != null && !existing.Type.SameAs(it.AsType)) throw Err(it.Line, "Duplicate definition: " + it.Name);
                        if (d.Shared || d.Common) existing.Shared = true;
                        continue;
                    }
                    if (here && it.AsType == null) continue;
                    if ((d.Shared || d.Common) && !InModule && !m.ForceModuleScope) throw Err(it.Line, "DIM SHARED and COMMON SHARED belong in the module, not in a SUB");
                    Create(it.Name, it.DefType, it.AsType, false, 0, d.Shared || d.Common);
                    continue;
                }
                if (it.Bounds.Count == 0)
                {
                    // COMMON SHARED a(): declares the array without dimensioning it
                    var ex = FindArray(it.Name, it.DefType, null);
                    if (ex == null) Create(it.Name, it.DefType, it.AsType, true, 1, d.Shared || d.Common);
                    else if (d.Shared || d.Common) ex.Shared = true;
                    continue;
                }
                if (it.Bounds.Count > 60) throw Err(it.Line, "Too many dimensions (QB allows 60)");
                var arr = FindArray(it.Name, it.DefType, null);
                bool local = arr != null && (InModule ? arr.Module : !arr.Module);
                if (!local) arr = Create(it.Name, it.DefType, it.AsType, true, it.Bounds.Count, d.Shared);
                else if (d.Shared) arr.Shared = true;
                if (it.AsType != null && !arr.Type.SameAs(it.AsType)) throw Err(it.Line, "Duplicate definition: " + it.Name + "()");
                arr.Dims = it.Bounds.Count;
                if (d.Dynamic) arr.Dynamic = true;
                var b = new List<string>();
                foreach (var (lo, hi) in it.Bounds)
                {
                    b.Add(lo == null ? prog.OptionBase.ToString() : Conv(Expr(lo), VType.Lng, lo));
                    b.Add(Conv(Expr(hi), VType.Lng, hi));
                }
                string newArr = "new QbArray<" + CsType(arr.Type) + ">(" + ElementInit(arr.Type) + ", " + string.Join(", ", b) + ")";
                // A static array (constant bounds, not $DYNAMIC / REDIM) exists from the start in QB:
                // its DIM is a declaration, not a statement that runs. So allocate it where the
                // variable is declared, even if the DIM line is never reached (DIM in an ELSE ...).
                if (!d.Dynamic && !d.Redim && it.Bounds.All(bd => (bd.Lo == null || IsConstExpr(bd.Lo)) && IsConstExpr(bd.Hi)))
                {
                    string ct = "QbArray<" + CsType(arr.Type) + ">";
                    bool done = arr.ClassField
                        ? ReplaceOnce(statics, "    static " + ct + " " + arr.CsName + " = null;\n", "    static " + ct + " " + arr.CsName + " = " + newArr + ";\n")
                        : ReplaceOnce(m.Locals, "        " + ct + " " + arr.CsName + " = null;\n", "        " + ct + " " + arr.CsName + " = " + newArr + ";\n");
                    if (done) { Line(it.Line, "; // static array: allocated at the start"); continue; }
                }
                string alloc = arr.CsName + " = " + newArr + ";";
                // a static array in a STATIC procedure keeps its values from call to call
                if (arr.ClassField && !arr.Module && !d.Redim) alloc = "if (" + arr.CsName + " == null) " + alloc;
                Line(it.Line, alloc);
            }
        }

        static bool ReplaceOnce(StringBuilder sb, string find, string with)
        {
            string s = sb.ToString();
            int i = s.IndexOf(find, StringComparison.Ordinal);
            if (i < 0) return false;
            sb.Remove(i, find.Length).Insert(i, with);
            return true;
        }

        /// <summary>A constant expression: literals, CONSTs and operators on them (no variables, no calls).</summary>
        bool IsConstExpr(Expr e)
        {
            switch (e)
            {
                case NumLit _: case StrLit _: return true;
                case Paren p: return IsConstExpr(p.Inner);
                case Unary u: return IsConstExpr(u.E);
                case Binary b: return IsConstExpr(b.L) && IsConstExpr(b.R);
                case NameRef r when r.Args == null && r.Members.Count == 0 && !r.Name.Contains('.'):
                    return FindScalar(r.Name, r.DefType, r)?.IsConst == true;
                default: return false;
            }
        }

        void EmitShared(SharedStmt sh)
        {
            if (sh.Static)
            {
                // STATIC a, b(): these locals keep their values between calls
                foreach (var it in sh.Items)
                {
                    bool arr = it.Bounds != null;
                    var existing = arr ? FindArray(it.Name, it.DefType, null) : FindScalar(it.Name, it.DefType, null);
                    if (existing != null && !existing.Module) throw Err(it.Line, "Duplicate definition: " + it.Name + " is already used in this procedure");
                    Create(it.Name, it.DefType, it.AsType, arr, arr ? 0 : 0, false, m.Scope, staticLocal: true);
                }
                return;
            }
            foreach (var it in sh.Items)
            {
                bool isArray = it.Bounds != null;
                string up = Up(it.Name);
                var suffix = Parser.SuffixType(it.Name);
                Var v;
                if (isArray)
                {
                    v = null;
                    if (it.AsType != null) module.AsArrays.TryGetValue(up, out v);
                    if (v == null) module.Arrays.TryGetValue(up + "|" + (it.AsType?.Kind ?? suffix?.Kind ?? it.DefType), out v);
                    if (v == null) v = Create(it.Name, it.DefType, it.AsType, true, 1, false, module);
                    if (it.AsType != null) m.Scope.AsArrays[up] = v;
                    m.Scope.Arrays[up + "|" + v.Type.Kind] = v;
                }
                else
                {
                    v = null;
                    module.AsScalars.TryGetValue(up, out v);
                    if (v != null && it.AsType == null && suffix != null && suffix.Kind != v.Type.Kind) v = null;
                    if (v == null) module.Scalars.TryGetValue(up + "|" + (it.AsType?.Kind ?? suffix?.Kind ?? it.DefType), out v);
                    if (v == null) v = Create(it.Name, it.DefType, it.AsType, false, 0, false, module);
                    if (it.AsType != null || module.AsScalars.ContainsKey(up)) m.Scope.AsScalars[up] = v;
                    m.Scope.Scalars[up + "|" + v.Type.Kind] = v;
                }
            }
        }

        void EmitConst(ConstStmt c)
        {
            foreach (var (name, value, defType) in c.Items)
            {
                var e = Expr(value);
                var type = Parser.SuffixType(name) ?? (e.Type.Kind == QbType.String ? VType.Str : e.Type.IsNumeric ? e.Type : throw Err(c.Line, "CONST needs a number or a string"));
                string up = Up(name);
                var sc = InModule ? module : m.Scope;
                if (sc.Consts.ContainsKey(up)) throw Err(c.Line, "Duplicate definition: CONST " + name);
                var v = new Var { Type = type, IsConst = true, Module = InModule, Shared = InModule };
                if (InModule)
                {
                    string n = Ident(Strip(name));
                    if (CsKeywords.Contains(n) || classNames.Contains(n)) n += "_c";
                    classNames.Add(n);
                    v.CsName = n;
                    statics.Append("    static readonly " + CsType(type) + " " + n + " = " + Conv(e, type, value) + ";\n");
                }
                else
                {
                    v.CsName = LocalName(Ident(Strip(name)), type, false);
                    m.Locals.Append("        " + CsType(type) + " " + v.CsName + " = " + InitValue(type) + ";\n");
                    Line(c.Line, v.CsName + " = " + Conv(e, type, value) + ";");
                }
                sc.Consts[up] = v;
            }
        }

        // ---------- INPUT / READ ----------

        void EmitInput(InputStmt inp)
        {
            var targets = inp.Targets.Select(t => (LValue(t), t)).ToList();
            foreach (var (lv, t) in targets)
                if (lv.Type.Kind == QbType.Record) throw Err(t, "Type mismatch: can't INPUT a whole TYPE variable");
            if (inp.Channel != null)
            {
                string f = "Qb.File(" + DblArg(inp.Channel) + ")";
                var parts = new List<string>();
                foreach (var (lv, t) in targets)
                {
                    if (inp.IsLine)
                    {
                        if (lv.Type.Kind != QbType.String) throw Err(t, "Type mismatch: LINE INPUT needs a string variable");
                        parts.Add(Store(lv, (f + ".LineInput()", VType.Str), t) + ";");
                    }
                    else if (lv.Type.Kind == QbType.String) parts.Add(Store(lv, (f + ".InputStr()", VType.Str), t) + ";");
                    else parts.Add(Store(lv, (f + ".InputNum()", VType.Dbl), t) + ";");
                }
                Line(inp.Line, string.Join(" ", parts));
                return;
            }
            string prompt = inp.Prompt != null ? StrArg(inp.Prompt) : "\"\"";
            if (inp.IsLine)
            {
                var (lv, t) = targets[0];
                if (lv.Type.Kind != QbType.String) throw Err(t, "Type mismatch: LINE INPUT needs a string variable");
                Line(inp.Line, Store(lv, ("Qb.LineInputKeyboard(" + prompt + ")", VType.Str), t) + ";");
                return;
            }
            string flags = string.Join(", ", targets.Select(x => x.Item1.Type.IsNumeric ? "true" : "false"));
            var p2 = new List<string> { "var __f = Qb.InputFields(" + prompt + ", " + (inp.QuestionMark ? "true" : "false") + ", new bool[] { " + flags + " });" };
            for (int k = 0; k < targets.Count; k++)
            {
                var (lv, t) = targets[k];
                if (lv.Type.Kind == QbType.String) p2.Add(Store(lv, ("__f[" + k + "]", VType.Str), t) + ";");
                else p2.Add(Store(lv, ("Qb.Val(__f[" + k + "])", VType.Dbl), t) + ";");
            }
            Line(inp.Line, "{ " + string.Join(" ", p2) + " }");
        }

        void EmitRead(ReadStmt r)
        {
            var parts = new List<string>();
            foreach (var t in r.Targets)
            {
                var lv = LValue(t);
                if (lv.Type.Kind == QbType.String) parts.Add(Store(lv, ("Qb.ReadStr()", VType.Str), t) + ";");
                else if (lv.Type.IsNumeric) parts.Add(Store(lv, ("Qb.ReadNum()", VType.Dbl), t) + ";");
                else throw Err(t, "Type mismatch: can't READ a whole TYPE variable");
            }
            Line(r.Line, string.Join(" ", parts));
        }

        // ---------- simple statements ----------

        void EmitBuiltinStmt(BuiltinStmt b)
        {
            string Arg(int i, string def) => i < b.Args.Count && b.Args[i] != null ? DblArg(b.Args[i]) : def;
            switch (b.Name)
            {
                case "CLS": Line(b.Line, b.Args.Count > 0 && b.Args[0] != null ? "Qb.Cls(" + Arg(0, "") + ");" : "Qb.Cls();"); break;
                case "BEEP": Line(b.Line, "Qb.Beep();"); break;
                case "COLOR": Line(b.Line, "Qb.Color(" + Arg(0, "double.NaN") + ", " + Arg(1, "double.NaN") + ");"); break;
                case "LOCATE": Line(b.Line, "Qb.Locate(" + Arg(0, "double.NaN") + ", " + Arg(1, "double.NaN") + ", " + Arg(2, "double.NaN") + ");"); break;
                case "WIDTH": Line(b.Line, "Qb.Width(" + Arg(0, "double.NaN") + ", " + Arg(1, "double.NaN") + ");"); break;
                case "SCREEN":
                    Line(b.Line, "Qb.ScreenMode(" + Arg(0, "double.NaN") + ", " + Arg(1, "double.NaN") + ", " + Arg(2, "double.NaN") + ", " + Arg(3, "double.NaN") + ");");
                    break;
                case "DRAW": Line(b.Line, "Qb.Draw(" + StrArg(b.Args[0]) + ");"); break;
                case "PLAY": Line(b.Line, "Qb.Play(" + StrArg(b.Args[0]) + ");"); break;
                case "SOUND": Line(b.Line, "Qb.Sound(" + Arg(0, "0") + ", " + Arg(1, "0") + ");"); break;
                case "PALETTE": Line(b.Line, b.Args.Count == 0 ? "Qb.Palette(double.NaN, double.NaN);" : "Qb.Palette(" + Arg(0, "0") + ", " + Arg(1, "0") + ");"); break;
                case "VIEWPRINT": Line(b.Line, "Qb.ViewPrint(" + Arg(0, "double.NaN") + ", " + Arg(1, "double.NaN") + ");"); break;
                case "PCOPY": Line(b.Line, "Qb.PCopy(" + Arg(0, "0") + ", " + Arg(1, "0") + ");"); break;
                case "OUT": Line(b.Line, "Qb.Out(" + Arg(0, "0") + ", " + Arg(1, "0") + ");"); break;
                case "WAIT": Line(b.Line, "Qb.Wait(" + Arg(0, "0") + ", " + Arg(1, "0") + ", " + Arg(2, "double.NaN") + ");"); break;
                case "KEYDEF": Line(b.Line, "Qb.KeyDefine(" + Arg(0, "0") + ", " + StrArg(b.Args[1]) + ");"); break;
                case "KEYBAR": Line(b.Line, "/* KEY ON/OFF/LIST: no function-key bar in a console */ ;"); break;
                case "CLEAR": Line(b.Line, "Qb.CloseAll(); __Clear();"); break;
                case "RUN": Line(b.Line, "Qb.Restart();"); break;
                case "CHDIR": Line(b.Line, "Qb.ChDir(" + StrArg(b.Args[0]) + ");"); break;
                case "MKDIR": Line(b.Line, "Qb.MkDir(" + StrArg(b.Args[0]) + ");"); break;
                case "RMDIR": Line(b.Line, "Qb.RmDir(" + StrArg(b.Args[0]) + ");"); break;
                case "SHELL": Line(b.Line, "Qb.Shell(" + (b.Args.Count > 0 ? StrArg(b.Args[0]) : "") + ");"); break;
                case "NAME": Line(b.Line, "Qb.Name(" + StrArg(b.Args[0]) + ", " + StrArg(b.Args[1]) + ");"); break;
                case "POKE": Line(b.Line, "Qb.Poke(" + DblArg(b.Args[0]) + ", " + DblArg(b.Args[1]) + ");"); break;
                case "DEFSEG": Line(b.Line, "Qb.DefSeg(" + (b.Args.Count > 0 ? DblArg(b.Args[0]) : "") + ");"); break;
                case "BLOAD":
                    if (b.Args.Count < 1 || b.Args.Count > 2) throw Err(b.Line, "BLOAD file$ [, offset]");
                    Line(b.Line, "Qb.BLoad(" + StrArg(b.Args[0]) + ", " + Arg(1, "double.NaN") + ");");
                    break;
                case "BSAVE":
                    if (b.Args.Count != 3) throw Err(b.Line, "BSAVE file$, offset, length");
                    Line(b.Line, "Qb.BSave(" + StrArg(b.Args[0]) + ", " + Arg(1, "0") + ", " + Arg(2, "0") + ");");
                    break;
                case "SEEK": Line(b.Line, "Qb.Seek(" + DblArg(b.Args[0]) + ", " + DblArg(b.Args[1]) + ");"); break;
                case "RANDOMIZE": Line(b.Line, "Qb.Randomize(" + Arg(0, "Qb.Timer()") + ");"); break;
                case "SLEEP": Line(b.Line, "Qb.Sleep(" + Arg(0, "0") + ");"); break;
                case "KILL": Line(b.Line, "Qb.Kill(" + StrArg(b.Args[0]) + ");"); break;
                default: throw Err(b.Line, b.Name + " is not supported yet");
            }
        }

        // ---------- graphics ----------

        string Opt(Expr e) => e == null ? "double.NaN" : DblArg(e);
        static string B(bool b) => b ? "true" : "false";
        Expr ArgAt(GfxStmt g, int i) => i < g.Args.Count ? g.Args[i] : null;

        void EmitGfx(GfxStmt g)
        {
            switch (g.Kind)
            {
                case "PSET":
                case "PRESET":
                    Line(g.Line, "Qb." + (g.Kind == "PSET" ? "PSet" : "PReset") + "(" + B(g.Step1) + ", " + DblArg(g.X1) + ", " + DblArg(g.Y1) + ", " + Opt(ArgAt(g, 0)) + ");");
                    break;
                case "LINE":
                    Line(g.Line, "Qb.Line(" + B(g.HasFrom) + ", " + B(g.Step1) + ", " + (g.HasFrom ? DblArg(g.X1) : "0") + ", " + (g.HasFrom ? DblArg(g.Y1) : "0") + ", "
                        + B(g.Step2) + ", " + DblArg(g.X2) + ", " + DblArg(g.Y2) + ", " + Opt(ArgAt(g, 0)) + ", " + g.Box + ", " + Opt(ArgAt(g, 1)) + ");");
                    break;
                case "CIRCLE":
                    Line(g.Line, "Qb.Circle(" + B(g.Step1) + ", " + DblArg(g.X1) + ", " + DblArg(g.Y1) + ", " + DblArg(g.Args[0]) + ", "
                        + Opt(ArgAt(g, 1)) + ", " + Opt(ArgAt(g, 2)) + ", " + Opt(ArgAt(g, 3)) + ", " + Opt(ArgAt(g, 4)) + ");");
                    break;
                case "PAINT":
                    {
                        string num = "double.NaN", tile = "null";
                        var first = ArgAt(g, 0);
                        if (first != null)
                        {
                            var x = Expr(first);
                            if (x.Type.Kind == QbType.String) tile = x.Code;
                            else num = Conv(x, VType.Dbl, first);
                        }
                        string bgTile = ArgAt(g, 2) != null ? StrArg(ArgAt(g, 2)) : "null";
                        Line(g.Line, "Qb.Paint(" + B(g.Step1) + ", " + DblArg(g.X1) + ", " + DblArg(g.Y1) + ", " + num + ", " + tile + ", " + Opt(ArgAt(g, 1)) + ", " + bgTile + ");");
                        break;
                    }
                case "VIEW":
                    if (g.X1 == null) Line(g.Line, "Qb.ViewOff();");
                    else Line(g.Line, "Qb.View(" + B(g.Screen) + ", " + DblArg(g.X1) + ", " + DblArg(g.Y1) + ", " + DblArg(g.X2) + ", " + DblArg(g.Y2) + ", " + Opt(ArgAt(g, 0)) + ", " + Opt(ArgAt(g, 1)) + ");");
                    break;
                case "WINDOW":
                    if (g.X1 == null) Line(g.Line, "Qb.WindowOff();");
                    else Line(g.Line, "Qb.Window(" + B(g.Screen) + ", " + DblArg(g.X1) + ", " + DblArg(g.Y1) + ", " + DblArg(g.X2) + ", " + DblArg(g.Y2) + ");");
                    break;
                case "GET":
                case "PUT":
                case "PALETTEUSING":
                    {
                        var (arr, idx) = ArrayAndIndex(g.Array);
                        string t = CsType(arr.Type);
                        string a = arr.Dynamic || arr.Param ? "Qb.A(" + arr.CsName + ")" : arr.CsName;
                        if (g.Kind == "GET")
                            Line(g.Line, "Qb.GraphicsGet<" + t + ">(" + B(g.Step1) + ", " + DblArg(g.X1) + ", " + DblArg(g.Y1) + ", " + B(g.Step2) + ", " + DblArg(g.X2) + ", " + DblArg(g.Y2) + ", " + a + ", " + idx + ");");
                        else if (g.Kind == "PUT")
                            Line(g.Line, "Qb.GraphicsPut<" + t + ">(" + B(g.Step1) + ", " + DblArg(g.X1) + ", " + DblArg(g.Y1) + ", " + a + ", " + idx + ", " + g.Action + ");");
                        else
                            Line(g.Line, "Qb.PaletteUsing<" + t + ">(" + a + ", " + idx + ");");
                        break;
                    }
            }
        }

        /// <summary>VARSEG/VARPTR of an array element: (array code, index code, C# element type);
        /// type null if it isn't a numeric array element.</summary>
        internal (string Arr, string Idx, string Type) ArrayElement(NameRef r)
        {
            if (Builtins.IsBuiltin(r.Name) || funcs.ContainsKey(Up(r.Name))) return (null, null, null);
            var arr = FindArray(r.Name, r.DefType, r) ?? ArrayFor(r.Name, r.DefType, r.Args.Count, r);
            if (!arr.Type.IsNumeric) return (null, null, null);
            string a = arr.Dynamic || arr.Param ? "Qb.A(" + arr.CsName + ")" : arr.CsName;
            string idx = "new int[] { " + string.Join(", ", r.Args.Select(x => Conv(Expr(x), VType.Lng, x))) + " }";
            return (a, idx, CsType(arr.Type));
        }

        /// <summary>GET/PUT/PALETTE USING array: "a" (whole array) or "a(i)" (from element i).</summary>
        (Var Arr, string Index) ArrayAndIndex(NameRef r)
        {
            if (r.Members.Count > 0) throw Err(r, "GET, PUT and PALETTE USING need a numeric array");
            var arr = FindArray(r.Name, r.DefType, r) ?? (r.Args != null ? ArrayFor(r.Name, r.DefType, r.Args.Count, r) : null);
            if (arr == null) throw Err(r, "Array not defined: " + r.Name);
            if (!arr.Type.IsNumeric) throw Err(r, "Type mismatch: GET, PUT and PALETTE USING need a numeric array");
            string idx = r.Args == null || r.EmptyParens ? "null" : "new int[] { " + string.Join(", ", r.Args.Select(a => Conv(Expr(a), VType.Lng, a))) + " }";
            return (arr, idx);
        }

        // ---------- event trapping (ON TIMER / ON KEY) ----------

        readonly Dictionary<string, int> eventHandlers = new Dictionary<string, int>();

        int EventHandlerId(string label)
        {
            if (!eventHandlers.TryGetValue(label, out int id)) { id = eventHandlers.Count + 1; eventHandlers[label] = id; }
            return id;
        }

        /// <summary>Does the program use ON TIMER / ON KEY anywhere? Then module statements check for events.</summary>
        bool usesEvents;

        // ---------- RANDOM / BINARY files ----------

        void EmitField(FieldStmt f)
        {
            var parts = new List<string>();
            foreach (var (w, v) in f.Fields)
            {
                if (v.Args != null || v.Members.Count > 0 || v.Name.Contains('.'))
                    throw Err(v, "FIELD needs plain string variables (array elements and TYPE elements aren't supported yet)");
                var lv = LValue(v);
                if (lv.Type.Kind != QbType.String || lv.Type.FixedLen > 0) throw Err(v, "Type mismatch: FIELD needs variable-length string variables");
                var sv = FindScalar(v.Name, v.DefType, v);
                if (sv != null && sv.Param) throw Err(v, "A SUB parameter can't be used in FIELD");
                parts.Add("new QbField(" + DblArg(w) + ", () => " + lv.Code + ", __v => " + lv.Code + " = __v)");
            }
            Line(f.Line, "Qb.File(" + DblArg(f.Number) + ").Field(new QbField[] { " + string.Join(", ", parts) + " });");
        }

        void EmitGetPut(GetPutStmt g)
        {
            string file = "Qb.File(" + DblArg(g.Number) + ")";
            string pos = g.Pos != null ? DblArg(g.Pos) : "double.NaN";
            if (g.Var == null)
            {
                Line(g.Line, file + "." + (g.Put ? "PutRecord" : "GetRecord") + "(" + pos + ");");
                return;
            }
            var lv = LValue(g.Var);
            int fixedLen = lv.Type.Kind == QbType.String ? lv.Type.FixedLen : 0;
            if (g.Put)
            {
                Line(g.Line, file + ".Put<" + CsType(lv.Type) + ">(" + pos + ", " + lv.Code + ", " + fixedLen + ");");
                return;
            }
            if (lv.Refable)
            {
                Line(g.Line, file + ".Get<" + CsType(lv.Type) + ">(" + pos + ", ref " + lv.Code + ", " + fixedLen + ");");
                return;
            }
            // fixed-length string: read into a copy, then store it back
            int n = ++m.Label;
            m.Locals.Append("        string __get" + n + " = \"\";\n");
            Line(g.Line, "__get" + n + " = " + lv.Code + "; " + file + ".Get<string>(" + pos + ", ref __get" + n + ", " + fixedLen + "); " + lv.Code + " = __get" + n + ";");
        }

        // ---------- calls ----------

        string EmitCall(CallStmt c)
        {
            if (!subs.TryGetValue(Up(c.Name), out var pr))
                throw Err(c.Line, funcs.ContainsKey(Up(c.Name)) ? c.Name + " is a FUNCTION; use it in an expression" : "Subprogram not defined: " + c.Name);
            return procCs[pr] + "(" + Args(pr, c.Args, c.Line) + ")";
        }

        string Args(Proc pr, List<Expr> args, int line)
        {
            if (args.Count != pr.Params.Count)
                throw Err(line, "Argument-count mismatch: " + pr.Name + " takes " + pr.Params.Count + " argument" + (pr.Params.Count == 1 ? "" : "s") + ", not " + args.Count);
            var parts = new List<string>();
            for (int i = 0; i < args.Count; i++)
            {
                var prm = pr.Params[i];
                var a = args[i];
                if (prm.IsArray)
                {
                    if (!(a is NameRef nr) || !nr.EmptyParens) throw Err(a, "Parameter type mismatch: " + prm.Name + "() needs a whole array, like " + (a is NameRef n2 ? n2.Name : "a") + "()");
                    var arr = FindArray(nr.Name, nr.DefType, nr) ?? throw Err(a, "Array not defined: " + nr.Name);
                    if (!arr.Type.SameAs(prm.Type)) throw Err(a, "Parameter type mismatch: " + prm.Name + "() is " + prm.Type + ", " + nr.Name + "() is " + arr.Type);
                    parts.Add(arr.CsName);
                    continue;
                }
                if (pr.Kind == "DEF")
                {
                    parts.Add(Conv(Expr(a), prm.Type, a));
                    continue;
                }
                // BYREF: pass the variable itself when its type matches exactly
                if (a is NameRef r && IsVariableRef(r))
                {
                    var lv = LValue(r);
                    if (lv.Refable && lv.Type.SameAs(prm.Type)) { parts.Add("ref " + lv.Code); continue; }
                    if (prm.Type.Kind == QbType.Record) throw Err(a, "Parameter type mismatch: " + prm.Name + " is " + prm.Type + ", not " + lv.Type);
                }
                if (prm.Type.Kind == QbType.Record) throw Err(a, "Parameter type mismatch: " + prm.Name + " needs a " + prm.Type + " variable");
                var e = Expr(a);
                parts.Add("ref Qb.Tmp<" + CsType(prm.Type) + ">(" + Conv(e, prm.Type, a) + ")");
            }
            return string.Join(", ", parts);
        }

        /// <summary>Is this name a variable (not a function, builtin or constant)?</summary>
        bool IsVariableRef(NameRef r)
        {
            string up = Up(r.Name);
            if (Builtins.IsBuiltin(r.Name)) return false;
            if (funcs.ContainsKey(up)) return false;
            if (r.Args == null && r.Members.Count == 0 && !r.Name.Contains('.'))
            {
                var v = FindScalar(r.Name, r.DefType, r);
                if (v != null && v.IsConst) return false;
            }
            return true;
        }

        // ================= expressions =================

        string Cond(Expr e)
        {
            var x = Expr(e);
            if (!x.Type.IsNumeric) throw Err(e, "Type mismatch: a condition must be numeric");
            return x.Code + " != 0";
        }

        string DblArg(Expr e) => Conv(Expr(e), VType.Dbl, e);

        string StrArg(Expr e)
        {
            var x = Expr(e);
            if (x.Type.Kind != QbType.String) throw Err(e, "Type mismatch: a string is needed here");
            return x.Code;
        }

        string Conv((string Code, VType Type) e, VType to, Expr at)
        {
            if (to.Kind == QbType.String)
            {
                if (e.Type.Kind != QbType.String) throw Err(at, "Type mismatch: a string is needed here");
                return e.Code;
            }
            if (to.Kind == QbType.Record)
            {
                if (!e.Type.SameAs(to)) throw Err(at, "Type mismatch");
                return e.Code;
            }
            if (!e.Type.IsNumeric) throw Err(at, "Type mismatch: a number is needed here");
            var f = e.Type.Kind;
            switch (to.Kind)
            {
                case QbType.Integer:
                    if (f == QbType.Integer) return e.Code;
                    if (f == QbType.Long) return "Qb.I16(" + e.Code + ")";
                    return "Qb.CInt(" + e.Code + ")";
                case QbType.Long:
                    if (f == QbType.Long) return e.Code;
                    if (f == QbType.Integer) return "(int)(" + e.Code + ")";
                    return "Qb.CLng(" + e.Code + ")";
                case QbType.Single:
                    if (f == QbType.Single) return e.Code;
                    if (f == QbType.Double) return "Qb.CSng(" + e.Code + ")";
                    return "(float)(" + e.Code + ")";
                case QbType.Double:
                    if (f == QbType.Double) return e.Code;
                    return "(double)(" + e.Code + ")";
            }
            throw Err(at, "Type mismatch");
        }

        public (string Code, VType Type) Expr(Expr e)
        {
            switch (e)
            {
                case NumLit n: return NumLiteral(n);
                case StrLit s: return (CsString(s.Value), VType.Str);
                case RawExpr r: return (r.Code, r.Type);
                case Paren p: { var x = Expr(p.Inner); return ("(" + x.Code + ")", x.Type); }
                case Unary u: return UnaryExpr(u);
                case Binary b: return BinaryExpr(b);
                case NameRef r: return NameExpr(r);
            }
            throw Err(e, "Unknown expression");
        }

        static (string, VType) NumLiteral(NumLit n)
        {
            var inv = CultureInfo.InvariantCulture;
            switch (n.Type)
            {
                case QbType.Integer: return ("(short)" + ((long)n.Value).ToString(inv), VType.Int);
                case QbType.Long: return (((long)n.Value).ToString(inv), VType.Lng);
                case QbType.Single: return (((float)n.Value).ToString("R", inv).Replace("E", "e") + "f", VType.Sng);
                default: return (n.Value.ToString("R", inv).Replace("E", "e") + (n.Value.ToString("R", inv).Contains('.') || n.Value.ToString("R", inv).Contains('E') ? "" : ".0"), VType.Dbl);
            }
        }

        public static string CsString(string s)
        {
            var sb = new StringBuilder("\"");
            foreach (char c in s)
            {
                if (c == '"') sb.Append("\\\"");
                else if (c == '\\') sb.Append("\\\\");
                else if (c < 32 || c > 126) sb.Append("\\u" + ((int)c).ToString("X4"));
                else sb.Append(c);
            }
            return sb.Append('"').ToString();
        }

        (string, VType) UnaryExpr(Unary u)
        {
            var x = Expr(u.E);
            if (!x.Type.IsNumeric) throw Err(u, "Type mismatch: " + u.Op + " needs a number");
            if (u.Op == "-")
            {
                switch (x.Type.Kind)
                {
                    case QbType.Integer: return (Int16Op("-" + Wrap(x.Code)), VType.Int);
                    case QbType.Long: return (Int32Op("-(long)" + Wrap(x.Code)), VType.Lng);
                    default: return ("(-" + Wrap(x.Code) + ")", x.Type);
                }
            }
            // NOT
            if (x.Type.Kind == QbType.Integer) return ("(short)~" + Wrap(x.Code), VType.Int);
            return ("(~" + Wrap(Conv(x, VType.Lng, u)) + ")", VType.Lng);
        }

        static string Wrap(string c) => "(" + c + ")";

        /// <summary>INTEGER / LONG arithmetic result: error 6 on overflow, as the QB editor does;
        /// with --no-checks it wraps around, like QuickBASIC's BC compiler without /D (and QB64).</summary>
        internal static string Int16Op(string intExpr) => Driver.NoChecks ? "unchecked((short)(" + intExpr + "))" : "Qb.I16(" + intExpr + ")";
        internal static string Int32Op(string longExpr) => Driver.NoChecks ? "unchecked((int)(" + longExpr + "))" : "Qb.I32(" + longExpr + ")";

        (string Code, VType Type) Arith(string op, (string Code, VType Type) a, (string Code, VType Type) b, Expr at)
        {
            var t = Rank(a.Type.Kind) >= Rank(b.Type.Kind) ? a.Type : b.Type;
            t = VType.Of(t.Kind);
            string ac = Conv(a, t, at), bc = Conv(b, t, at);
            switch (t.Kind)
            {
                case QbType.Integer: return (Int16Op(Wrap(ac) + " " + op + " " + Wrap(bc)), VType.Int);
                case QbType.Long: return (Int32Op("(long)" + Wrap(ac) + " " + op + " " + Wrap(bc)), VType.Lng);
                case QbType.Single: return ("Qb.F(" + Wrap(ac) + " " + op + " " + Wrap(bc) + ")", VType.Sng);
                default: return ("Qb.D(" + Wrap(ac) + " " + op + " " + Wrap(bc) + ")", VType.Dbl);
            }
        }

        (string, VType) BinaryExpr(Binary b)
        {
            var l = Expr(b.L);
            var r = Expr(b.R);
            string op = b.Op;
            bool ls = l.Type.Kind == QbType.String, rs = r.Type.Kind == QbType.String;
            if (l.Type.Kind == QbType.Record || r.Type.Kind == QbType.Record) throw Err(b, "Type mismatch: can't use a whole TYPE variable in an expression");
            switch (op)
            {
                case "=": case "<>": case "<": case ">": case "<=": case ">=":
                    {
                        string cop = op == "=" ? "==" : op == "<>" ? "!=" : op;
                        if (ls || rs)
                        {
                            if (!(ls && rs)) throw Err(b, "Type mismatch: can't compare a string with a number");
                            return ("Qb.B(Qb.Cmp(" + l.Code + ", " + r.Code + ") " + cop + " 0)", VType.Int);
                        }
                        return ("Qb.B(" + Wrap(l.Code) + " " + cop + " " + Wrap(r.Code) + ")", VType.Int);
                    }
                case "+":
                    if (ls || rs)
                    {
                        if (!(ls && rs)) throw Err(b, "Type mismatch: can't add a string and a number");
                        return ("(" + l.Code + " + " + r.Code + ")", VType.Str);
                    }
                    return Arith("+", l, r, b);
            }
            if (ls || rs) throw Err(b, "Type mismatch: " + op + " needs numbers");
            switch (op)
            {
                case "-": case "*": return Arith(op, l, r, b);
                case "/":
                    if (l.Type.Kind == QbType.Double || r.Type.Kind == QbType.Double)
                        return ("Qb.DivD(" + Conv(l, VType.Dbl, b) + ", " + Conv(r, VType.Dbl, b) + ")", VType.Dbl);
                    return ("Qb.DivF(" + Conv(l, VType.Sng, b) + ", " + Conv(r, VType.Sng, b) + ")", VType.Sng);
                case "^":
                    if (l.Type.Kind == QbType.Double || r.Type.Kind == QbType.Double)
                        return ("Qb.PowD(" + Conv(l, VType.Dbl, b) + ", " + Conv(r, VType.Dbl, b) + ")", VType.Dbl);
                    return ("Qb.PowF(" + Conv(l, VType.Sng, b) + ", " + Conv(r, VType.Sng, b) + ")", VType.Sng);
                case "\\": case "MOD":
                    {
                        string fn = op == "MOD" ? "Qb.Mod" : "Qb.IDiv";
                        if (l.Type.Kind == QbType.Integer && r.Type.Kind == QbType.Integer)
                            return (fn + "(" + l.Code + ", " + r.Code + ")", VType.Int);
                        return (fn + "(" + Conv(l, VType.Lng, b) + ", " + Conv(r, VType.Lng, b) + ")", VType.Lng);
                    }
                case "AND": case "OR": case "XOR": case "EQV": case "IMP":
                    {
                        bool i16 = l.Type.Kind == QbType.Integer && r.Type.Kind == QbType.Integer;
                        var t = i16 ? VType.Int : VType.Lng;
                        string a = Wrap(Conv(l, t, b)), c = Wrap(Conv(r, t, b));
                        string code = op == "AND" ? a + " & " + c : op == "OR" ? a + " | " + c : op == "XOR" ? a + " ^ " + c
                            : op == "EQV" ? "~(" + a + " ^ " + c + ")" : "(~" + a + " | " + c + ")";
                        return (i16 ? "(short)(" + code + ")" : "(" + code + ")", t);
                    }
            }
            throw Err(b, "Unknown operator " + op);
        }

        (string Code, VType Type) NameExpr(NameRef r)
        {
            string up = Up(r.Name);
            // QB64's own keywords (_SNDOPEN, _MOUSEX ...)
            if (r.Name.StartsWith("_"))
            {
                if (!Driver.Stubs) throw Err(r, r.Name + " is a QB64 extension, not part of QBasic");
                if (r.Args != null) foreach (var x in r.Args) Expr(x);
                bool str = r.Name.EndsWith("$");
                return ((str ? "Qb.UnsupportedStr(" : "Qb.UnsupportedNum(") + CsString(r.Name) + ", \"is a QB64 extension\")", str ? VType.Str : VType.Sng);
            }
            // builtin function?
            if (Builtins.IsBuiltin(r.Name) && r.Members.Count == 0)
                return Builtins.Emit(this, r);
            // DEF FN / FUNCTION
            if (funcs.TryGetValue(up, out var fp) && r.Members.Count == 0)
            {
                if (fp.Kind == "DEF" && !InModule && !InDefFn) throw Err(r, "DEF FN functions can only be used in module-level code");
                var args = r.Args ?? new List<Expr>();
                return (procCs[fp] + "(" + Args(fp, args, r.Line) + ")", fp.ReturnType);
            }
            if (up.StartsWith("FN") && r.Members.Count == 0 && !r.Name.Contains('.'))
                throw Err(r, "Function not defined: " + r.Name + " (DEF FN must define it)");
            var lv = LValue(r);
            return (lv.Code, lv.Type);
        }

        /// <summary>A variable, array element or TYPE element that can be assigned to.</summary>
        public (string Code, VType Type, bool Refable) LValue(NameRef r)
        {
            string code;
            VType type;
            var members = new List<string>(r.Members);
            if (r.Args != null)
            {
                if (r.EmptyParens) throw Err(r, "A whole array (" + r.Name + "()) can only be passed to a SUB or FUNCTION");
                if (Builtins.IsBuiltin(r.Name)) throw Err(r, r.Name + " is a function and can't be assigned to");
                var arr = ArrayFor(r.Name, r.DefType, r.Args.Count, r);
                if (arr.Dims != 0 && arr.Dims != r.Args.Count) throw Err(r, "Wrong number of dimensions: " + r.Name + " has " + arr.Dims);
                var idx = r.Args.Select(a => Index(a)).ToList();
                string arrCode = arr.Dynamic || arr.Param ? "Qb.A(" + arr.CsName + ")" : arr.CsName;
                code = arrCode + "[" + string.Join(", ", idx) + "]";
                type = arr.Type;
            }
            else
            {
                string name = r.Name;
                Var v = null;
                if (name.Contains('.'))
                {
                    // it.Nam: a record variable followed by element names, or a dotted variable name
                    var parts = name.Split('.');
                    var baseVar = FindScalar(parts[0], r.DefType, r);
                    if (baseVar != null && baseVar.Type.Kind == QbType.Record)
                    {
                        v = baseVar;
                        members.InsertRange(0, parts.Skip(1));
                    }
                }
                if (v == null) v = ScalarFor(name, r.DefType, r);
                if (v.IsConst) return (v.CsName, v.Type, false);
                code = v.CsName;
                type = v.Type;
            }
            foreach (var mem in members)
            {
                if (type.Kind != QbType.Record) throw Err(r, "Element not defined: " + r.Name + " is not a TYPE variable");
                code += "." + FieldCs(type.Rec, mem, r, out var ft);
                type = ft;
            }
            bool refable = !(type.Kind == QbType.String && type.FixedLen > 0);
            return (code, type, refable);
        }

        string Index(Expr a)
        {
            var x = Expr(a);
            if (x.Type.Kind == QbType.Integer || x.Type.Kind == QbType.Long) return x.Code;
            if (!x.Type.IsNumeric) throw Err(a, "Type mismatch: an array subscript must be a number");
            return "Qb.Idx(" + x.Code + ")";
        }

        // used by Builtins
        internal Var ArrayArg(Expr a)
        {
            if (a is NameRef nr && nr.Args == null)
            {
                var arr = FindArray(nr.Name, nr.DefType, nr);
                if (arr != null) return arr;
            }
            if (a is NameRef nr2 && nr2.EmptyParens)
            {
                var arr = FindArray(nr2.Name, nr2.DefType, nr2);
                if (arr != null) return arr;
            }
            throw Err(a, "Array not defined");
        }

        internal string ConvTo(Expr a, VType t) => Conv(Expr(a), t, a);
        internal string Dbl(Expr a) => DblArg(a);
        internal string Str(Expr a) => StrArg(a);
        internal CompileError Error(Expr at, string msg) => Err(at, msg);
    }
}
