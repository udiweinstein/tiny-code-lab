using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace TinyCodeLab.Interp
{
    sealed class Scope
    {
        public Dictionary<string, VarBox> Vars = new Dictionary<string, VarBox>();
        public List<string> Names = new List<string>();     // declaration order (for the memory view)
        public void Define(string n, VarBox b)
        {
            if (!Vars.ContainsKey(n)) Names.Add(n);
            Vars[n] = b;
        }
    }

    sealed class Frame
    {
        public List<Scope> Scopes = new List<Scope>();
        public readonly ClassDecl Cls;
        public readonly ObjectRef ThisObj;
        public string Label = "";
        public Frame(ClassDecl cls, ObjectRef thisObj) { Cls = cls; ThisObj = thisObj; }
        public void Push() { Scopes.Add(new Scope()); }
        public void Pop() { Scopes.RemoveAt(Scopes.Count - 1); }
        public VarBox Lookup(string n)
        {
            for (int i = Scopes.Count - 1; i >= 0; i--)
            {
                VarBox v;
                if (Scopes[i].Vars.TryGetValue(n, out v)) return v;
            }
            return null;
        }
    }

    sealed class Flow
    {
        public readonly int K;      // 0 normal, 1 break, 2 continue, 3 return
        public readonly Value Ret;
        Flow(int k, Value r) { K = k; Ret = r; }
        public static readonly Flow Normal = new Flow(0, null), Brk = new Flow(1, null), Cont = new Flow(2, null);
        public static Flow Return(Value v) { return new Flow(3, v); }
    }

    enum LK { Box, Elem, Prop }

    sealed class LValue
    {
        public LK K; public VarBox Box; public string Name; public ArrayObj Arr; public int Index; public PropertyDecl Prop; public ObjectRef Obj;
    }

    public sealed partial class Interpreter
    {
        readonly Program program;
        readonly IConsoleIO io;
        readonly Dictionary<string, Dictionary<string, VarBox>> statics = new Dictionary<string, Dictionary<string, VarBox>>();
        public volatile bool StopRequested;
        public IDebugDelegate Debug;
        List<MemCond> condLog = new List<MemCond>();
        string outLog = "";
        readonly Dictionary<Expr, int> condIDs = new Dictionary<Expr, int>();
        int depth;
        long outputCount;
        const int MaxDepth = 2500;
        const long MaxOutput = 3000000;

        public Interpreter(Program program, IConsoleIO io) { this.program = program; this.io = io; }

        CSError Rt(string m, int line) { return new CSError(ErrKind.Runtime, m, line); }

        void Tick()
        {
            if (StopRequested) throw new CSError(ErrKind.Stopped, "התוכנית נעצרה", 0);
        }

        void Emit(string s)
        {
            outputCount += Encoding.UTF8.GetByteCount(s);
            if (outputCount > MaxOutput)
                throw new CSError(ErrKind.Stopped, "הפלט ארוך מדי, התוכנית נעצרה (אולי יש לולאה אינסופית?)", 0);
            io.Write(s);
            if (Debug != null && !IsFreeMode)
            {
                outLog += s;
                if (outLog.Length > 400) outLog = outLog.Substring(outLog.Length - 400);
            }
        }

        bool IsFreeMode { get { return stepKind == StepKind.Free; } }

        bool EvalCond(Expr e, Frame f, string kind, string what)
        {
            bool b = EvalBool(e, f, what);
            if (Debug != null && !IsFreeMode)
            {
                int id;
                if (!condIDs.TryGetValue(e, out id)) { id = condIDs.Count + 1; condIDs[e] = id; }
                condLog.Add(new MemCond { Id = id, Line = e.Line, Kind = kind, Result = b });
                if (condLog.Count > 60) condLog.RemoveAt(0);
            }
            return b;
        }

        // ---------- run ----------

        public void Run()
        {
            foreach (var name in program.ClassOrder)
            {
                var cls = program.Classes[name];
                var table = new Dictionary<string, VarBox>();
                foreach (var fd in cls.Fields.Where(x => x.IsStatic))
                {
                    var b = new VarBox(fd.Type, DefaultValue(fd.Type), fd.IsConst) { IsPrivate = fd.IsPrivate };
                    table[fd.Name] = b;
                }
                foreach (var p in cls.PropList.Where(x => x.IsStatic && x.IsAuto))
                    table["$" + p.Name] = new VarBox(p.Type, DefaultValue(p.Type), false);
                statics[name] = table;
            }
            foreach (var name in program.ClassOrder)
            {
                var cls = program.Classes[name];
                var f = new Frame(cls, null);
                f.Push();
                foreach (var fd in cls.Fields.Where(x => x.IsStatic))
                    if (fd.Init != null) statics[name][fd.Name].Value = Coerce(Eval(fd.Init, f), fd.Type, fd.Line, fd.Name);
                foreach (var p in cls.PropList.Where(x => x.IsStatic && x.IsAuto))
                    if (p.Init != null) statics[name]["$" + p.Name].Value = Coerce(Eval(p.Init, f), p.Type, p.Line, p.Name);
            }
            var candidates = program.ClassOrder.Select(n => program.Classes[n])
                .Where(c => c.Methods.ContainsKey("Main") && c.Methods["Main"].Any(m => m.IsStatic)).ToList();
            var mainCls = candidates.FirstOrDefault(c => c.Name == "Program") ?? candidates.FirstOrDefault();
            if (mainCls == null) throw Rt("לא נמצאה הפונקציה Main", 1);
            var mm = mainCls.Methods["Main"].First(m => m.IsStatic);
            var args = mm.Params.Count == 0 ? new Value[0] : new[] { Value.Arr(new ArrayObj("string", new[] { 0 }, new Value[0])) };
            CallUser(mm, args, null, mm.Line);
        }

        Value DefaultValue(TypeRef t)
        {
            if (t.Rank > 0) return Value.Null;
            switch (t.Name)
            {
                case "int": return Value.Int(0);
                case "double": return Value.Dbl(0);
                case "bool": return Value.Bool(false);
                case "char": return Value.Char(0);
                case "string": case "Random": return Value.Null;
                default: return program.Classes.ContainsKey(t.Name) ? Value.Null : Value.Unassigned;
            }
        }

        // ---------- types / coercion ----------

        TypeRef TypeOf(Value v, int line)
        {
            switch (v.K)
            {
                case VK.Int: return new TypeRef("int", 0);
                case VK.Double: return new TypeRef("double", 0);
                case VK.Bool: return new TypeRef("bool", 0);
                case VK.Char: return new TypeRef("char", 0);
                case VK.String: return new TypeRef("string", 0);
                case VK.Array: return new TypeRef(v.A.Base, v.A.Rank);
                case VK.Random: return new TypeRef("Random", 0);
                case VK.Object: return new TypeRef(v.O.Cls.Name, 0);
                case VK.Void: throw Rt("פונקציה מסוג void לא מחזירה ערך, אי אפשר לשים אותה במשתנה", line);
                default: throw Rt("אי אפשר לדעת את הטיפוס של var מהערך הזה (null לא מספיק)", line);
            }
        }

        Value Coerce(Value v, TypeRef t, int line, string what)
        {
            if (v.K == VK.Void) throw Rt("פונקציה מסוג void לא מחזירה ערך, אי אפשר להשתמש בה כך", line);
            if (t.Rank > 0)
            {
                if (v.K == VK.Null) return v;
                if (v.K == VK.Array)
                {
                    if (v.A.Base == t.Name && v.A.Rank == t.Rank) return v;
                    throw Rt("לא ניתן לשים מערך מסוג '" + new TypeRef(v.A.Base, v.A.Rank) + "' במשתנה מסוג '" + t + "'", line);
                }
                throw Rt("לא ניתן לשים ערך מסוג '" + v.TypeName + "' במשתנה מערך '" + t + "' ('" + what + "')", line);
            }
            if (program.Classes.ContainsKey(t.Name))
            {
                if (v.K == VK.Null) return v;
                if (v.K == VK.Object)
                {
                    if (v.O.Cls.Name == t.Name) return v;
                    throw Rt("לא ניתן לשים אובייקט מסוג '" + v.O.Cls.Name + "' במשתנה מסוג '" + t.Name + "' ('" + what + "')", line);
                }
                throw Rt("לא ניתן לשים ערך מסוג '" + v.TypeName + "' במשתנה מסוג '" + t.Name + "' ('" + what + "')", line);
            }
            switch (t.Name)
            {
                case "int":
                    if (v.K == VK.Int) return v;
                    if (v.K == VK.Char) return Value.Int(v.I);
                    if (v.K == VK.Double) throw Rt("לא ניתן לשים double במשתנה int ('" + what + "'). הערך עלול לאבד את החלק העשרוני. אם זה מכוון כתוב (int) לפני הערך", line);
                    break;
                case "double":
                    if (v.K == VK.Double) return v;
                    if (v.K == VK.Int || v.K == VK.Char) return Value.Dbl(v.I);
                    break;
                case "bool": if (v.K == VK.Bool) return v; break;
                case "char":
                    if (v.K == VK.Char) return v;
                    if (v.K == VK.Int) throw Rt("לא ניתן לשים int במשתנה char ('" + what + "'). אם זה מכוון כתוב (char) לפני הערך", line);
                    break;
                case "string": if (v.K == VK.String || v.K == VK.Null) return v; break;
                case "Random": if (v.K == VK.Random || v.K == VK.Null) return v; break;
            }
            throw Rt("לא ניתן לשים ערך מסוג '" + v.TypeName + "' במשתנה מסוג '" + t + "' ('" + what + "')", line);
        }

        // ---------- statements ----------

        Flow ExecStmts(List<Stmt> stmts, Frame f)
        {
            foreach (var s in stmts)
            {
                var fl = Exec(s, f);
                if (fl.K == 0) continue;
                return fl;
            }
            return Flow.Normal;
        }

        Flow ExecBlock(List<Stmt> stmts, Frame f)
        {
            f.Push();
            try { return ExecStmts(stmts, f); }
            finally { f.Pop(); }
        }

        bool EvalBool(Expr e, Frame f, string what)
        {
            var v = Eval(e, f);
            if (v.K != VK.Bool) throw Rt(what + " חייב להיות מסוג bool (אמת/שקר), אבל קיבלתי " + v.TypeName, e.Line);
            return v.B;
        }

        Flow Exec(Stmt s, Frame f)
        {
            if (Debug != null)
            {
                switch (s.K)
                {
                    case SK.Block: case SK.Empty: case SK.For: break;
                    default: DebugPause(s.Line); break;
                }
            }
            switch (s.K)
            {
                case SK.Empty: return Flow.Normal;
                case SK.Expr: Eval(s.E, f); return Flow.Normal;
                case SK.VarDecl:
                    foreach (var d in s.Decls)
                    {
                        if (f.Lookup(d.Name) != null) throw Rt("המשתנה '" + d.Name + "' כבר הוגדר בתחום הזה", s.Line);
                        var t = s.Type;
                        var v = Value.Unassigned;
                        if (d.Init != null)
                        {
                            v = Eval(d.Init, f);
                            if (t.Name == "var") t = TypeOf(v, s.Line);
                            v = Coerce(v, t, s.Line, d.Name);
                        }
                        f.Scopes[f.Scopes.Count - 1].Define(d.Name, new VarBox(t, v, s.IsConst));
                    }
                    return Flow.Normal;
                case SK.Block: return ExecBlock(s.Body, f);
                case SK.If:
                    if (EvalCond(s.E, f, "if", "התנאי של if")) return ExecScoped(s.S1, f);
                    if (s.S2 != null) return ExecScoped(s.S2, f);
                    return Flow.Normal;
                case SK.While:
                {
                    int iter = 0;
                    while (true)
                    {
                        if (iter > 0) DebugPause(s.Line);
                        iter++;
                        if (!EvalCond(s.E, f, "while", "התנאי של while")) break;
                        Tick();
                        var fl = ExecScoped(s.S1, f);
                        if (fl.K == 1) return Flow.Normal;
                        if (fl.K == 3) return fl;
                    }
                    return Flow.Normal;
                }
                case SK.DoWhile:
                {
                    do
                    {
                        Tick();
                        var fl = ExecScoped(s.S1, f);
                        if (fl.K == 1) return Flow.Normal;
                        if (fl.K == 3) return fl;
                    } while (EvalCond(s.E, f, "do", "התנאי של do-while"));
                    return Flow.Normal;
                }
                case SK.For:
                {
                    f.Push();
                    try
                    {
                        foreach (var st in s.Inits) Exec(st, f);
                        int iter = 0;
                        while (true)
                        {
                            Tick();
                            if (iter > 0 || s.Inits.Count == 0) DebugPause(s.Line);
                            iter++;
                            if (s.E != null && !EvalCond(s.E, f, "for", "התנאי של for")) break;
                            var fl = ExecScoped(s.S1, f);
                            if (fl.K == 1) return Flow.Normal;
                            if (fl.K == 3) return fl;
                            if (s.Updates.Count > 0) DebugPause(s.Line);
                            foreach (var u in s.Updates) Eval(u, f);
                        }
                        return Flow.Normal;
                    }
                    finally { f.Pop(); }
                }
                case SK.Foreach:
                {
                    var coll = Eval(s.E, f);
                    Value[] items;
                    switch (coll.K)
                    {
                        case VK.Array: items = (Value[])coll.A.Elems.Clone(); break;
                        case VK.String: items = coll.S.Select(ch => Value.Char(ch)).ToArray(); break;
                        case VK.Null: throw Rt("אי אפשר לעבור עם foreach על null", s.Line);
                        default: throw Rt("foreach עובד רק על מערך או מחרוזת, לא על " + coll.TypeName, s.Line);
                    }
                    if (f.Lookup(s.Name) != null) throw Rt("המשתנה '" + s.Name + "' כבר הוגדר בתחום הזה", s.Line);
                    int iter = 0;
                    foreach (var item in items)
                    {
                        Tick();
                        if (iter > 0) DebugPause(s.Line);
                        iter++;
                        f.Push();
                        Flow fl;
                        try
                        {
                            var t = s.Type;
                            if (t.Name == "var") t = TypeOf(item, s.Line);
                            var v = Coerce(item, t, s.Line, s.Name);
                            f.Scopes[f.Scopes.Count - 1].Define(s.Name, new VarBox(t, v, true));
                            fl = ExecScoped(s.S1, f);
                        }
                        finally { f.Pop(); }
                        if (fl.K == 1) return Flow.Normal;
                        if (fl.K == 3) return fl;
                    }
                    return Flow.Normal;
                }
                case SK.Switch:
                {
                    var v = Eval(s.E, f);
                    int matched = -1;
                    for (int i = 0; i < s.Sections.Count && matched < 0; i++)
                        foreach (var lab in s.Sections[i].Labels)
                        {
                            if (lab == null) continue;
                            var lv = Eval(lab, f);
                            if (ValuesEqual(v, lv, lab.Line)) { matched = i; break; }
                        }
                    if (matched < 0)
                        for (int i = 0; i < s.Sections.Count; i++)
                            if (s.Sections[i].Labels.Any(l => l == null)) { matched = i; break; }
                    if (matched < 0) return Flow.Normal;
                    f.Push();
                    try
                    {
                        var fl = ExecStmts(s.Sections[matched].Body, f);
                        if (fl.K == 1) return Flow.Normal;
                        return fl;
                    }
                    finally { f.Pop(); }
                }
                case SK.Break: return Flow.Brk;
                case SK.Continue: return Flow.Cont;
                case SK.Return:
                    if (s.E != null) return Flow.Return(Eval(s.E, f));
                    return Flow.Return(Value.Void);
            }
            return Flow.Normal;
        }

        Flow ExecScoped(Stmt s, Frame f)
        {
            if (s.K == SK.Block) return Exec(s, f);
            f.Push();
            try { return Exec(s, f); }
            finally { f.Pop(); }
        }

        // ---------- calls ----------

        MethodDecl PickMethod(string name, List<MethodDecl> ms, Value[] args, int line)
        {
            var cands = ms.Where(m => m.Params.Count == args.Length).ToList();
            if (cands.Count == 0)
                throw Rt("לפונקציה '" + name + "' צריך לשלוח " + ms[0].Params.Count + " פרמטרים, אבל נשלחו " + args.Length, line);
            if (cands.Count == 1) return cands[0];
            foreach (var m in cands)
            {
                bool ok = true;
                for (int i = 0; i < args.Length; i++)
                {
                    try { Coerce(args[i], m.Params[i].Type, line, m.Params[i].Name); }
                    catch (CSError) { ok = false; break; }
                }
                if (ok) return m;
            }
            return cands[0];
        }

        Value CallUser(MethodDecl m, Value[] args, ObjectRef thisObj, int line)
        {
            depth++;
            try
            {
                if (depth > MaxDepth)
                    throw Rt("הפונקציה קראה לעצמה יותר מדי פעמים (stack overflow). בדוק שיש תנאי עצירה ברקורסיה", line);
                Tick();
                ClassDecl owner;
                program.Classes.TryGetValue(m.Owner, out owner);
                var f = new Frame(owner, thisObj) { Label = FrameTitle(m) };
                callStack.Add(f);
                try
                {
                    f.Push();
                    for (int i = 0; i < m.Params.Count; i++)
                        f.Scopes[0].Define(m.Params[i].Name, new VarBox(m.Params[i].Type, Coerce(args[i], m.Params[i].Type, line, m.Params[i].Name), false));
                    f.Push();
                    Flow flow;
                    try
                    {
                        flow = ExecStmts(m.Body, f);
                        if (Debug != null && m.EndLine > 0) DebugPause(m.EndLine);
                        if (callStack.Count == 1) CaptureEnd(m.EndLine, "מצב בסוף התוכנית", false);
                    }
                    catch (CSError ce)
                    {
                        if (ce.Kind == ErrKind.Runtime) CaptureEnd(ce.Line, "מצב בזמן השגיאה", true);
                        throw;
                    }
                    bool isVoid = m.Ret.Name == "void" && m.Ret.Rank == 0;
                    if (flow.K == 3)
                    {
                        var v = flow.Ret;
                        if (isVoid)
                        {
                            if (v.K == VK.Void) return Value.Void;
                            throw Rt("הפונקציה '" + m.Name + "' מוגדרת void ולכן אסור לה להחזיר ערך", line);
                        }
                        if (v.K == VK.Void) throw Rt("הפונקציה '" + m.Name + "' חייבת להחזיר ערך מסוג " + m.Ret, line);
                        return Coerce(v, m.Ret, line, "ערך מוחזר");
                    }
                    if (!isVoid)
                        throw Rt("הפונקציה '" + m.Name + "' הסתיימה בלי return. היא חייבת להחזיר ערך מסוג " + m.Ret, m.Line);
                    return Value.Void;
                }
                finally { callStack.RemoveAt(callStack.Count - 1); }
            }
            finally { depth--; }
        }

        // ---------- objects ----------

        CSError NullRef(string what, int line)
        {
            return Rt("ניסית להשתמש ב-'" + what + "' של אובייקט שהוא null (NullReferenceException). האם יצרת את האובייקט עם new?", line);
        }

        CSError PrivateError(string name, string owner, int line)
        {
            return Rt("'" + name + "' הוא private במחלקה " + owner + ", ולכן אי אפשר להשתמש בו מחוץ למחלקה. כדי לאפשר זאת כתוב public לפניו", line);
        }

        bool CanAccess(bool isPrivate, string owner, Frame f) { return !isPrivate || (f.Cls != null && f.Cls.Name == owner); }

        Value Instantiate(ClassDecl cls, Value[] args, Frame f, int line)
        {
            var obj = new ObjectRef(cls);
            var initFrame = new Frame(cls, obj);
            initFrame.Push();
            foreach (var fd in cls.Fields.Where(x => !x.IsStatic))
            {
                var v = DefaultValue(fd.Type);
                if (fd.Init != null) v = Coerce(Eval(fd.Init, initFrame), fd.Type, fd.Line, fd.Name);
                obj.Fields[fd.Name] = new VarBox(fd.Type, v, false) { IsPrivate = fd.IsPrivate };
            }
            foreach (var p in cls.PropList.Where(x => !x.IsStatic && x.IsAuto))
            {
                var v = DefaultValue(p.Type);
                if (p.Init != null) v = Coerce(Eval(p.Init, initFrame), p.Type, p.Line, p.Name);
                obj.Fields["$" + p.Name] = new VarBox(p.Type, v, false);
            }
            if (cls.Ctors.Count == 0)
            {
                if (args.Length > 0)
                    throw Rt("למחלקה " + cls.Name + " אין בנאי עם פרמטרים, אבל נשלחו " + args.Length + " ערכים", line);
                return Value.Obj(obj);
            }
            var cands = cls.Ctors.Where(c => c.Params.Count == args.Length).ToList();
            if (cands.Count == 0)
            {
                string counts = string.Join(" או ", cls.Ctors.Select(c => c.Params.Count).Distinct().OrderBy(x => x).Select(x => x.ToString()));
                throw Rt("לבנאי של " + cls.Name + " צריך לשלוח " + counts + " פרמטרים, אבל נשלחו " + args.Length, line);
            }
            var ctor = PickMethod(cls.Name, cands, args, line);
            if (!CanAccess(ctor.IsPrivate, cls.Name, f)) throw PrivateError(cls.Name + " (הבנאי)", cls.Name, line);
            RunCtor(ctor, args, obj, line, 0);
            return Value.Obj(obj);
        }

        void RunCtor(MethodDecl ctor, Value[] args, ObjectRef obj, int line, int chainDepth)
        {
            if (chainDepth > 20) throw Rt("הבנאים קוראים אחד לשני במעגל (this(...))", line);
            depth++;
            try
            {
                Tick();
                var f = new Frame(obj.Cls, obj) { Label = FrameTitle(ctor) };
                callStack.Add(f);
                try
                {
                    f.Push();
                    for (int i = 0; i < ctor.Params.Count; i++)
                        f.Scopes[0].Define(ctor.Params[i].Name, new VarBox(ctor.Params[i].Type, Coerce(args[i], ctor.Params[i].Type, line, ctor.Params[i].Name), false));
                    if (ctor.ChainArgs != null)
                    {
                        var cargs = ctor.ChainArgs.Select(a => Eval(a, f)).ToArray();
                        var others = obj.Cls.Ctors.Where(c => c != ctor && c.Params.Count == cargs.Length).ToList();
                        if (others.Count == 0)
                            throw Rt("אין בנאי ב-" + obj.Cls.Name + " עם " + cargs.Length + " פרמטרים כמו ב-this(...)", ctor.Line);
                        var target = PickMethod(obj.Cls.Name, others, cargs, ctor.Line);
                        RunCtor(target, cargs, obj, ctor.Line, chainDepth + 1);
                    }
                    f.Push();
                    ExecStmts(ctor.Body, f);
                    if (Debug != null && ctor.EndLine > 0) DebugPause(ctor.EndLine);
                }
                finally { callStack.RemoveAt(callStack.Count - 1); }
            }
            finally { depth--; }
        }

        string Str(Value v, int line)
        {
            if (v.K == VK.Object)
            {
                List<MethodDecl> ms;
                if (v.O.Cls.Methods.TryGetValue("ToString", out ms))
                {
                    var m = ms.FirstOrDefault(x => x.Params.Count == 0 && !x.IsStatic);
                    if (m != null)
                    {
                        var r = CallUser(m, new Value[0], v.O, line);
                        return r.K == VK.String ? r.S : "";
                    }
                }
                return v.O.Cls.Name;
            }
            return Fmt.Display(v);
        }

        // ---------- properties ----------

        Value GetProp(PropertyDecl p, ObjectRef obj, Frame f, int line)
        {
            if (!p.HasGet) throw Rt("לתכונה '" + p.Name + "' אין get, אי אפשר לקרוא ממנה", line);
            if ((p.IsPrivate || p.GetPrivate) && (f.Cls == null || f.Cls.Name != p.Owner)) throw PrivateError(p.Name, p.Owner, line);
            if (!p.IsStatic && obj == null)
                throw Rt("'" + p.Name + "' שייכת לאובייקט. צריך ליצור אובייקט כדי להשתמש בה (או להוסיף static)", line);
            if (p.IsAuto)
            {
                var box = p.IsStatic ? statics[p.Owner]["$" + p.Name] : obj.Fields["$" + p.Name];
                return box.Value;
            }
            var frame = new Frame(program.Classes[p.Owner], p.IsStatic ? null : obj) { Label = p.Owner + "." + p.Name + " (get)" };
            callStack.Add(frame);
            try
            {
                frame.Push();
                var flow = ExecBlock(p.Getter ?? new List<Stmt>(), frame);
                if (flow.K == 3) return Coerce(flow.Ret, p.Type, line, p.Name);
                throw Rt("ה-get של '" + p.Name + "' חייב להחזיר ערך עם return", line);
            }
            finally { callStack.RemoveAt(callStack.Count - 1); }
        }

        Value SetProp(PropertyDecl p, ObjectRef obj, Value value, Frame f, int line)
        {
            if (!p.HasSet) throw Rt("לתכונה '" + p.Name + "' אין set, אי אפשר לשנות אותה (היא לקריאה בלבד)", line);
            if ((p.IsPrivate || p.SetPrivate) && (f.Cls == null || f.Cls.Name != p.Owner))
                throw Rt("ה-set של '" + p.Name + "' הוא private, ולכן אפשר לשנות אותה רק מתוך המחלקה " + p.Owner, line);
            if (!p.IsStatic && obj == null)
                throw Rt("'" + p.Name + "' שייכת לאובייקט. צריך ליצור אובייקט כדי להשתמש בה (או להוסיף static)", line);
            var v = Coerce(value, p.Type, line, p.Name);
            if (p.IsAuto)
            {
                var box = p.IsStatic ? statics[p.Owner]["$" + p.Name] : obj.Fields["$" + p.Name];
                box.Value = v;
                return v;
            }
            var frame = new Frame(program.Classes[p.Owner], p.IsStatic ? null : obj) { Label = p.Owner + "." + p.Name + " (set)" };
            callStack.Add(frame);
            try
            {
                frame.Push();
                frame.Scopes[0].Define("value", new VarBox(p.Type, v, false));
                ExecBlock(p.Setter ?? new List<Stmt>(), frame);
                return v;
            }
            finally { callStack.RemoveAt(callStack.Count - 1); }
        }

        // ---------- names and members ----------

        static readonly HashSet<string> BuiltinClasses = new HashSet<string> { "Console", "Math", "int", "double", "string", "char", "bool", "Convert", "Random" };
        static readonly RandomObj SharedRandom = new RandomObj(null);

        bool IsVariableName(string n, Frame f)
        {
            if (f.Lookup(n) != null) return true;
            if (f.ThisObj != null && (f.ThisObj.Fields.ContainsKey(n) || f.ThisObj.Cls.Props.ContainsKey(n))) return true;
            if (f.Cls != null)
            {
                Dictionary<string, VarBox> t;
                if ((statics.TryGetValue(f.Cls.Name, out t) && t.ContainsKey(n)) || f.Cls.Props.ContainsKey(n)) return true;
            }
            return false;
        }

        bool IsStaticName(string n, Frame f)
        {
            if (IsVariableName(n, f)) return false;
            return BuiltinClasses.Contains(n) || program.Classes.ContainsKey(n);
        }

        static LValue BoxLV(VarBox b, string n) { return new LValue { K = LK.Box, Box = b, Name = n }; }
        static LValue PropLV(PropertyDecl p, ObjectRef o) { return new LValue { K = LK.Prop, Prop = p, Obj = o }; }

        LValue NameLValue(string n, Frame f, int line)
        {
            var b = f.Lookup(n);
            if (b != null) return BoxLV(b, n);
            if (f.ThisObj != null)
            {
                var o = f.ThisObj;
                PropertyDecl p;
                if (o.Cls.Props.TryGetValue(n, out p)) return PropLV(p, p.IsStatic ? null : o);
                VarBox fb;
                if (o.Fields.TryGetValue(n, out fb)) return BoxLV(fb, n);
            }
            if (f.Cls != null)
            {
                var c = f.Cls;
                Dictionary<string, VarBox> t;
                VarBox sb;
                if (statics.TryGetValue(c.Name, out t) && t.TryGetValue(n, out sb)) return BoxLV(sb, n);
                PropertyDecl p;
                if (c.Props.TryGetValue(n, out p)) return PropLV(p, null);
                if (c.Fields.Any(x => x.Name == n))
                    throw Rt("'" + n + "' שייך לאובייקט, ואי אפשר להשתמש בו מתוך פונקציה static בלי ליצור אובייקט. אפשר להוסיף static ל-" + n, line);
            }
            throw Rt("השם '" + n + "' לא קיים (לא הוגדר משתנה בשם הזה, או שהוא מחוץ לתחום שלו)", line);
        }

        LValue StaticMemberLV(string cn, string name, Frame f, int line)
        {
            ClassDecl c;
            if (!program.Classes.TryGetValue(cn, out c)) throw Rt("ל-" + cn + " אין איבר בשם '" + name + "'", line);
            PropertyDecl p;
            if (c.Props.TryGetValue(name, out p))
            {
                if (!p.IsStatic) throw Rt("'" + cn + "." + name + "' אינו static. צריך ליצור אובייקט כדי להשתמש בו", line);
                return PropLV(p, null);
            }
            VarBox b;
            if (statics[cn].TryGetValue(name, out b))
            {
                if (b.IsPrivate && (f.Cls == null || f.Cls.Name != cn)) throw PrivateError(name, cn, line);
                return BoxLV(b, name);
            }
            if (c.Fields.Any(x => x.Name == name)) throw Rt("'" + cn + "." + name + "' אינו static. צריך ליצור אובייקט כדי להשתמש בו", line);
            throw Rt("במחלקה " + cn + " אין שדה או תכונה בשם '" + name + "'", line);
        }

        LValue ObjectMemberLV(ObjectRef o, string name, Frame f, int line)
        {
            PropertyDecl p;
            if (o.Cls.Props.TryGetValue(name, out p)) return PropLV(p, p.IsStatic ? null : o);
            VarBox b;
            if (o.Fields.TryGetValue(name, out b))
            {
                if (b.IsPrivate && (f.Cls == null || f.Cls.Name != o.Cls.Name)) throw PrivateError(name, o.Cls.Name, line);
                return BoxLV(b, name);
            }
            if (statics[o.Cls.Name].ContainsKey(name) && !name.StartsWith("$"))
                throw Rt("'" + name + "' הוא static, ולכן ניגשים אליו דרך שם המחלקה: " + o.Cls.Name + "." + name, line);
            if (o.Cls.Methods.ContainsKey(name))
                throw Rt("'" + name + "' היא פונקציה. כדי להפעיל אותה צריך סוגריים: " + name + "()", line);
            throw Rt("למחלקה " + o.Cls.Name + " אין שדה, תכונה או פונקציה בשם '" + name + "'", line);
        }

        LValue LValueOf(Expr target, Frame f, int line)
        {
            switch (target.K)
            {
                case EK.Name: return NameLValue(target.S, f, line);
                case EK.Index:
                {
                    var av = Eval(target.A, f);
                    var idx = target.Args.Select(x => Eval(x, f)).ToArray();
                    if (av.K != VK.Array)
                    {
                        if (av.K == VK.String) throw Rt("אי אפשר לשנות תו בתוך מחרוזת (string הוא לקריאה בלבד)", line);
                        throw Rt("אי אפשר לגשת לאיבר במערך שהוא null (המערך עוד לא נוצר עם new)", line);
                    }
                    return new LValue { K = LK.Elem, Arr = av.A, Index = ElementIndex(av.A, idx, line) };
                }
                case EK.Member:
                {
                    if (target.A.K == EK.Name && IsStaticName(target.A.S, f)) return StaticMemberLV(target.A.S, target.S, f, line);
                    var ov = Eval(target.A, f);
                    switch (ov.K)
                    {
                        case VK.Object: return ObjectMemberLV(ov.O, target.S, f, line);
                        case VK.Null: throw NullRef(target.S, line);
                        default: throw Rt("ל-" + ov.TypeName + " אין שדה בשם '" + target.S + "' שאפשר לשנות", line);
                    }
                }
                default: throw Rt("אי אפשר לתת ערך לביטוי הזה", line);
            }
        }

        TypeRef TypeOfLV(LValue lv)
        {
            switch (lv.K)
            {
                case LK.Box: return lv.Box.Type;
                case LK.Elem: return new TypeRef(lv.Arr.Base, 0);
                default: return lv.Prop.Type;
            }
        }

        Value ReadLV(LValue lv, Frame f, int line)
        {
            switch (lv.K)
            {
                case LK.Box: return ReadBox(lv.Box, lv.Name, line);
                case LK.Elem: return lv.Arr.Elems[lv.Index];
                default: return GetProp(lv.Prop, lv.Obj, f, line);
            }
        }

        Value WriteLV(LValue lv, Value v, Frame f, int line)
        {
            switch (lv.K)
            {
                case LK.Box:
                    if (lv.Box.IsConst) throw Rt("'" + lv.Name + "' הוא קבוע ואי אפשר לשנות אותו", line);
                    lv.Box.Value = Coerce(v, lv.Box.Type, line, lv.Name);
                    return lv.Box.Value;
                case LK.Elem:
                    lv.Arr.Elems[lv.Index] = Coerce(v, new TypeRef(lv.Arr.Base, 0), line, "איבר במערך");
                    return lv.Arr.Elems[lv.Index];
                default: return SetProp(lv.Prop, lv.Obj, v, f, line);
            }
        }

        Value ReadBox(VarBox b, string n, int line)
        {
            if (b.Value.K == VK.Unassigned)
                throw Rt("המשתנה '" + n + "' משמש לפני שניתן לו ערך. תן לו ערך התחלתי, למשל  " + b.Type + " " + n + " = 0;", line);
            return b.Value;
        }

        // ---------- expressions ----------

        Value Eval(Expr e, Frame f)
        {
            switch (e.K)
            {
                case EK.Lit: return e.Lit;
                case EK.Name:
                {
                    var b = f.Lookup(e.S);
                    if (b != null) return ReadBox(b, e.S, e.Line);
                    return ReadLV(NameLValue(e.S, f, e.Line), f, e.Line);
                }
                case EK.This:
                    if (f.ThisObj == null) throw Rt("this אפשרי רק בתוך פונקציה של אובייקט (לא בתוך פונקציה static)", e.Line);
                    return Value.Obj(f.ThisObj);
                case EK.Interp:
                {
                    var sb = new StringBuilder();
                    foreach (var p in e.Pieces)
                    {
                        if (p.Expr == null) { sb.Append(p.Text); continue; }
                        string s = FormatValue(Eval(p.Expr, f), p.Format, p.Expr.Line);
                        if (p.Align.HasValue)
                        {
                            int a = p.Align.Value, w = Math.Abs(a);
                            if (s.Length < w)
                            {
                                string pad = new string(' ', w - s.Length);
                                s = a > 0 ? pad + s : s + pad;
                            }
                        }
                        sb.Append(s);
                    }
                    return Value.Str(sb.ToString());
                }
                case EK.Unary:
                {
                    var v = Eval(e.A, f);
                    switch (e.S)
                    {
                        case "-":
                            if (v.K == VK.Int) return Value.Int(unchecked(0 - v.I));
                            if (v.K == VK.Double) return Value.Dbl(-v.D);
                            if (v.K == VK.Char) return Value.Int(-v.I);
                            break;
                        case "+":
                            if (v.K == VK.Int || v.K == VK.Double) return v;
                            if (v.K == VK.Char) return Value.Int(v.I);
                            break;
                        case "!":
                            if (v.K == VK.Bool) return Value.Bool(!v.B);
                            break;
                    }
                    throw Rt("לא ניתן להפעיל '" + e.S + "' על ערך מסוג " + v.TypeName, e.Line);
                }
                case EK.Binary:
                {
                    if (e.S == "&&" || e.S == "||")
                    {
                        var a = Eval(e.A, f);
                        if (a.K != VK.Bool) throw Rt("'" + e.S + "' דורש ערכי bool, אבל קיבלתי " + a.TypeName, e.Line);
                        if (e.S == "&&" && !a.B) return Value.Bool(false);
                        if (e.S == "||" && a.B) return Value.Bool(true);
                        var b = Eval(e.B, f);
                        if (b.K != VK.Bool) throw Rt("'" + e.S + "' דורש ערכי bool, אבל קיבלתי " + b.TypeName, e.Line);
                        return Value.Bool(b.B);
                    }
                    var l = Eval(e.A, f);
                    var r = Eval(e.B, f);
                    return Binary(e.S, l, r, e.Line);
                }
                case EK.Ternary:
                    return EvalCond(e.A, f, "?:", "התנאי של ?:") ? Eval(e.B, f) : Eval(e.C, f);
                case EK.Cast: return Cast(Eval(e.A, f), e.Type, e.Line);
                case EK.Assign: return Assign(e.S, e.A, e.B, f, e.Line);
                case EK.IncDec: return IncDec(e.A, e.Delta, e.Prefix, f, e.Line);
                case EK.Index:
                {
                    var av = Eval(e.A, f);
                    var idx = e.Args.Select(x => Eval(x, f)).ToArray();
                    switch (av.K)
                    {
                        case VK.Array: return av.A.Elems[ElementIndex(av.A, idx, e.Line)];
                        case VK.String:
                        {
                            if (idx.Length != 1 || !(idx[0].K == VK.Int || idx[0].K == VK.Char))
                                throw Rt("האינדקס של מחרוזת חייב להיות מספר שלם", e.Line);
                            int i = idx[0].I;
                            if (i < 0 || i >= av.S.Length)
                                throw Rt("האינדקס " + i + " מחוץ לגבולות המחרוזת (אורך: " + av.S.Length + ")", e.Line);
                            return Value.Char(av.S[i]);
                        }
                        case VK.Null: throw Rt("אי אפשר לגשת לאיבר במערך שהוא null (המערך עוד לא נוצר עם new)", e.Line);
                        default: throw Rt("אפשר להשתמש ב-[ ] רק על מערך או מחרוזת, לא על " + av.TypeName, e.Line);
                    }
                }
                case EK.NewArray:
                {
                    var dims = new List<int>();
                    foreach (var se in e.Args)
                    {
                        var v = Eval(se, f);
                        if (!(v.K == VK.Int || v.K == VK.Char)) throw Rt("גודל מערך חייב להיות מספר שלם", e.Line);
                        int n = v.I;
                        if (n < 0) throw Rt("גודל מערך לא יכול להיות שלילי (" + n + ")", e.Line);
                        if (n > 50000000) throw Rt("המערך גדול מדי", e.Line);
                        dims.Add(n);
                    }
                    long total = 1;
                    foreach (var d in dims) total *= d;
                    if (total > 50000000) throw Rt("המערך גדול מדי", e.Line);
                    var dv = DefaultValue(new TypeRef(e.S, 0));
                    var elems = new Value[total];
                    for (long i = 0; i < total; i++) elems[i] = dv;
                    return Value.Arr(new ArrayObj(e.S, dims.ToArray(), elems));
                }
                case EK.ArrayLit:
                {
                    var et = new TypeRef(e.S, 0);
                    if (e.Rank == 1)
                    {
                        var vals = new List<Value>();
                        foreach (var it in e.Args) vals.Add(Coerce(Eval(it, f), et, it.Line, "איבר במערך"));
                        return Value.Arr(new ArrayObj(e.S, new[] { vals.Count }, vals.ToArray()));
                    }
                    var rows = new List<Value[]>();
                    foreach (var it in e.Args)
                    {
                        var rv = Eval(it, f);
                        if (rv.K != VK.Array) continue;
                        rows.Add(rv.A.Elems);
                    }
                    int cols = rows.Count > 0 ? rows[0].Length : 0;
                    foreach (var r in rows)
                        if (r.Length != cols) throw Rt("בכל שורות המטריצה חייב להיות אותו מספר איברים", e.Line);
                    return Value.Arr(new ArrayObj(e.S, new[] { rows.Count, cols }, rows.SelectMany(r => r).ToArray()));
                }
                case EK.NewObject:
                {
                    var args = e.Args.Select(x => Eval(x, f)).ToArray();
                    ClassDecl cls;
                    if (program.Classes.TryGetValue(e.S, out cls)) return Instantiate(cls, args, f, e.Line);
                    if (args.Length > 1) throw Rt("new Random() מקבל לכל היותר פרמטר אחד (seed)", e.Line);
                    int? seed = null;
                    if (args.Length == 1)
                    {
                        if (!(args[0].K == VK.Int || args[0].K == VK.Char)) throw Rt("ה-seed של Random חייב להיות מספר שלם", e.Line);
                        seed = args[0].I;
                    }
                    return Value.Rnd(new RandomObj(seed));
                }
                case EK.Member: return EvalMember(e.A, e.S, f, e.Line);
                case EK.Call: return EvalCall(e.A, e.Args, f, e.Line);
            }
            throw Rt("ביטוי לא מוכר", e.Line);
        }

        int ElementIndex(ArrayObj a, Value[] idx, int line)
        {
            if (idx.Length != a.Rank)
                throw Rt(a.Rank == 1 ? "המערך הזה חד-מימדי, צריך אינדקס אחד: arr[i]" : "המטריצה הזאת דו-מימדית, צריך שני אינדקסים: mat[i, j]", line);
            int flat = 0;
            for (int k = 0; k < idx.Length; k++)
            {
                var v = idx[k];
                if (!(v.K == VK.Int || v.K == VK.Char)) throw Rt("אינדקס של מערך חייב להיות מספר שלם, לא " + v.TypeName, line);
                int i = v.I, len = a.Dims[k];
                if (i < 0 || i >= len)
                {
                    string which = a.Rank == 1 ? "" : (k == 0 ? " של השורה" : " של העמודה");
                    throw Rt("האינדקס" + which + " " + i + " מחוץ לגבולות המערך. האינדקסים התקינים הם 0 עד " + (len - 1) + " (אורך " + len + ")", line);
                }
                flat = k == 0 ? i : flat * len + i;
            }
            return flat;
        }

        static bool IntLike(Value v) { return v.K == VK.Int || v.K == VK.Char; }
        static bool IsNum(Value v) { return v.K == VK.Int || v.K == VK.Char || v.K == VK.Double; }
        static double Dbl(Value v) { return v.K == VK.Double ? v.D : v.I; }

        // ---------- assignment ----------

        Value Assign(string op, Expr target, Expr rhsE, Frame f, int line)
        {
            var lv = LValueOf(target, f, line);
            if (op == "=") return WriteLV(lv, Eval(rhsE, f), f, line);
            var curV = ReadLV(lv, f, line);
            var rhs = Eval(rhsE, f);
            var nv = Binary(op.Substring(0, op.Length - 1), curV, rhs, line);
            nv = CompoundFix(nv, TypeOfLV(lv));
            return WriteLV(lv, nv, f, line);
        }

        static Value CompoundFix(Value v, TypeRef t)
        {
            if (t.Rank == 0 && t.Name == "char" && v.K == VK.Int) return Value.Char(v.I);
            return v;
        }

        Value IncDec(Expr target, int delta, bool prefix, Frame f, int line)
        {
            var lv = LValueOf(target, f, line);
            var old = ReadLV(lv, f, line);
            Value nw;
            switch (old.K)
            {
                case VK.Int: nw = Value.Int(unchecked(old.I + delta)); break;
                case VK.Double: nw = Value.Dbl(old.D + delta); break;
                case VK.Char: nw = Value.Char(old.I + delta); break;
                default: throw Rt("'++' ו-'--' עובדים רק על מספרים, לא על " + old.TypeName, line);
            }
            WriteLV(lv, nw, f, line);
            return prefix ? nw : old;
        }

        // ---------- operators ----------

        Value Cast(Value v, TypeRef t, int line)
        {
            switch (t.Name)
            {
                case "int":
                    if (v.K == VK.Int) return v;
                    if (v.K == VK.Char) return Value.Int(v.I);
                    if (v.K == VK.Double)
                    {
                        double d = v.D;
                        if (double.IsNaN(d)) return Value.Int(int.MinValue);
                        if (d >= 2147483648.0 || d <= -2147483649.0) return Value.Int(int.MinValue);
                        return Value.Int((int)Math.Truncate(d));
                    }
                    break;
                case "double":
                    if (v.K == VK.Int || v.K == VK.Char) return Value.Dbl(v.I);
                    if (v.K == VK.Double) return v;
                    break;
                case "char":
                    if (v.K == VK.Char) return v;
                    if (v.K == VK.Int) return Value.Char(v.I);
                    if (v.K == VK.Double) return Value.Char(unchecked((int)(long)Math.Truncate(v.D)));
                    break;
                case "string": if (v.K == VK.String || v.K == VK.Null) return v; break;
                case "bool": if (v.K == VK.Bool) return v; break;
            }
            throw Rt("אי אפשר להמיר " + v.TypeName + " ל-" + t.Name + " עם (" + t.Name + ")", line);
        }

        bool ValuesEqual(Value l, Value r, int line)
        {
            if (l.K == VK.Int && r.K == VK.Int) return l.I == r.I;
            if (l.K == VK.Bool && r.K == VK.Bool) return l.B == r.B;
            if (l.K == VK.String && r.K == VK.String) return l.S == r.S;
            if (l.K == VK.Char && r.K == VK.Char) return l.I == r.I;
            if (l.K == VK.Null && r.K == VK.Null) return true;
            if ((l.K == VK.String || l.K == VK.Array || l.K == VK.Random || l.K == VK.Object) && r.K == VK.Null) return false;
            if (l.K == VK.Null && (r.K == VK.String || r.K == VK.Array || r.K == VK.Random || r.K == VK.Object)) return false;
            if (l.K == VK.Array && r.K == VK.Array) return ReferenceEquals(l.A, r.A);
            if (l.K == VK.Random && r.K == VK.Random) return ReferenceEquals(l.R, r.R);
            if (l.K == VK.Object && r.K == VK.Object) return ReferenceEquals(l.O, r.O);
            if (IsNum(l) && IsNum(r)) return Dbl(l) == Dbl(r);
            throw Rt("אי אפשר להשוות בין " + l.TypeName + " ל-" + r.TypeName, line);
        }

        Value Binary(string op, Value l, Value r, int line)
        {
            switch (op)
            {
                case "==": return Value.Bool(ValuesEqual(l, r, line));
                case "!=": return Value.Bool(!ValuesEqual(l, r, line));
                case "+":
                    if (l.K == VK.String || r.K == VK.String) return Value.Str(Str(l, line) + Str(r, line));
                    return Arith(op, l, r, line);
                case "-": case "*": case "/": case "%":
                    return Arith(op, l, r, line);
                case "<": case ">": case "<=": case ">=":
                    if (IntLike(l) && IntLike(r))
                    {
                        int a = l.I, b = r.I;
                        switch (op) { case "<": return Value.Bool(a < b); case ">": return Value.Bool(a > b); case "<=": return Value.Bool(a <= b); default: return Value.Bool(a >= b); }
                    }
                    if (IsNum(l) && IsNum(r))
                    {
                        double a = Dbl(l), b = Dbl(r);
                        switch (op) { case "<": return Value.Bool(a < b); case ">": return Value.Bool(a > b); case "<=": return Value.Bool(a <= b); default: return Value.Bool(a >= b); }
                    }
                    throw Rt("אי אפשר להשתמש ב-'" + op + "' בין " + l.TypeName + " ל-" + r.TypeName, line);
                default:
                    throw Rt("האופרטור '" + op + "' לא נתמך", line);
            }
        }

        Value Arith(string op, Value l, Value r, int line)
        {
            if (IntLike(l) && IntLike(r))
            {
                int a = l.I, b = r.I;
                unchecked
                {
                    switch (op)
                    {
                        case "+": return Value.Int(a + b);
                        case "-": return Value.Int(a - b);
                        case "*": return Value.Int(a * b);
                        case "/":
                            if (b == 0) throw Rt("חילוק באפס! אי אפשר לחלק מספר שלם ב-0 (DivideByZeroException)", line);
                            if (a == int.MinValue && b == -1) return Value.Int(int.MinValue);
                            return Value.Int(a / b);
                        default:
                            if (b == 0) throw Rt("שארית חלוקה באפס! אי אפשר לעשות % עם 0 (DivideByZeroException)", line);
                            if (b == -1) return Value.Int(0);
                            return Value.Int(a % b);
                    }
                }
            }
            if (IsNum(l) && IsNum(r))
            {
                double a = Dbl(l), b = Dbl(r);
                switch (op)
                {
                    case "+": return Value.Dbl(a + b);
                    case "-": return Value.Dbl(a - b);
                    case "*": return Value.Dbl(a * b);
                    case "/": return Value.Dbl(a / b);
                    default: return Value.Dbl(a % b);
                }
            }
            throw Rt("אי אפשר להשתמש ב-'" + op + "' בין " + l.TypeName + " ל-" + r.TypeName, line);
        }

        // ---------- member access and calls ----------

        Value EvalMember(Expr obj, string name, Frame f, int line)
        {
            if (obj.K == EK.Name && IsStaticName(obj.S, f))
            {
                string cn = obj.S;
                switch (cn + "." + name)
                {
                    case "Math.PI": return Value.Dbl(Math.PI);
                    case "Math.E": return Value.Dbl(Math.E);
                    case "Random.Shared": return Value.Rnd(SharedRandom);
                    case "int.MaxValue": return Value.Int(int.MaxValue);
                    case "int.MinValue": return Value.Int(int.MinValue);
                    case "double.MaxValue": return Value.Dbl(double.MaxValue);
                    case "double.MinValue": return Value.Dbl(-double.MaxValue);
                }
                if (program.Classes.ContainsKey(cn)) return ReadLV(StaticMemberLV(cn, name, f, line), f, line);
                throw Rt("ל-" + cn + " אין איבר בשם '" + name + "'", line);
            }
            var v = Eval(obj, f);
            if (v.K == VK.Array && name == "Length") return Value.Int(v.A.Elems.Length);
            if (v.K == VK.String && name == "Length") return Value.Int(v.S.Length);
            if (v.K == VK.Object) return ReadLV(ObjectMemberLV(v.O, name, f, line), f, line);
            if (v.K == VK.Null) throw NullRef(name, line);
            throw Rt("ל-" + v.TypeName + " אין איבר בשם '" + name + "'", line);
        }

        Value EvalCall(Expr callee, List<Expr> argEs, Frame f, int line)
        {
            if (callee.K == EK.Name)
            {
                string n = callee.S;
                var args = argEs.Select(x => Eval(x, f)).ToArray();
                List<MethodDecl> ms = null;
                if (f.Cls == null || !f.Cls.Methods.TryGetValue(n, out ms)) throw Rt("הפונקציה '" + n + "' לא הוגדרה", line);
                var m = PickMethod(n, ms, args, line);
                if (!m.IsStatic && f.ThisObj == null)
                    throw Rt("הפונקציה '" + n + "' שייכת לאובייקט (אין לה static). צריך ליצור אובייקט כדי לקרוא לה, או להוסיף static", line);
                return CallUser(m, args, m.IsStatic ? null : f.ThisObj, line);
            }
            if (callee.K == EK.Member)
            {
                var obj = callee.A;
                string mname = callee.S;
                if (obj.K == EK.Name && IsStaticName(obj.S, f))
                {
                    string cn = obj.S;
                    var args = argEs.Select(x => Eval(x, f)).ToArray();
                    ClassDecl c;
                    if (program.Classes.TryGetValue(cn, out c))
                    {
                        List<MethodDecl> ms;
                        if (!c.Methods.TryGetValue(mname, out ms)) throw Rt("במחלקה " + cn + " אין פונקציה בשם '" + mname + "'", line);
                        var m = PickMethod(mname, ms, args, line);
                        if (!m.IsStatic) throw Rt("'" + cn + "." + mname + "' אינה static. צריך ליצור אובייקט (new " + cn + "(...)) ולקרוא לה דרכו", line);
                        if (!CanAccess(m.IsPrivate, cn, f)) throw PrivateError(mname, cn, line);
                        return CallUser(m, args, null, line);
                    }
                    return CallStatic(cn, mname, args, line);
                }
                var target = Eval(obj, f);
                var args2 = argEs.Select(x => Eval(x, f)).ToArray();
                if (target.K == VK.Object)
                {
                    var o = target.O;
                    List<MethodDecl> ms;
                    if (!o.Cls.Methods.TryGetValue(mname, out ms))
                    {
                        if (mname == "ToString" && args2.Length == 0) return Value.Str(Str(target, line));
                        throw Rt("למחלקה " + o.Cls.Name + " אין פונקציה בשם '" + mname + "'", line);
                    }
                    var m = PickMethod(mname, ms, args2, line);
                    if (!CanAccess(m.IsPrivate, o.Cls.Name, f)) throw PrivateError(mname, o.Cls.Name, line);
                    if (m.IsStatic) throw Rt("'" + mname + "' היא פונקציה static, ולכן קוראים לה דרך שם המחלקה: " + o.Cls.Name + "." + mname + "(...)", line);
                    return CallUser(m, args2, o, line);
                }
                return CallInstance(target, mname, args2, line);
            }
            throw Rt("אי אפשר לקרוא לביטוי הזה כאל פונקציה", line);
        }
    }
}
