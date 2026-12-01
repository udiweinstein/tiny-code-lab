using System;
using System.Collections.Generic;
using System.Linq;

namespace TinyCodeLab.Interp
{
    public enum DebugAction { StepInto, StepOver, Run, Stop }

    public interface IDebugDelegate
    {
        /// <summary>Called on the interpreter thread before a statement runs. Blocks until the user decides.</summary>
        DebugAction Paused(MemSnapshot snapshot);
    }

    public enum MemKind { Text, Ref, Unassigned }

    public sealed class MemValue
    {
        public MemKind Kind;
        public string Text;
        public int RefId;
        public bool SameAs(MemValue o) { return o != null && Kind == o.Kind && Text == o.Text && RefId == o.RefId; }
    }

    public sealed class MemVar { public string Key, Name, Type; public MemValue Value; }
    public sealed class MemFrame { public string Title; public List<MemVar> Vars = new List<MemVar>(); }
    public enum HeapKind { Object, Array, Random }
    public sealed class MemHeapObject { public int Id; public HeapKind Kind; public string Title; public List<MemVar> Rows = new List<MemVar>(); }
    public sealed class MemCond { public int Id, Line; public string Kind; public bool Result; }

    public sealed class MemSnapshot
    {
        public int Line, Step;
        public string Note;
        public List<MemCond> Conds;
        public string Output;
        public List<MemFrame> Frames;
        public List<MemFrame> Statics;
        public List<MemHeapObject> Heap;
    }

    enum StepKind { Into, Over, Free }

    public sealed partial class Interpreter
    {
        StepKind stepKind = StepKind.Into;
        int stepOverDepth;
        public Action<MemSnapshot> OnFinish;
        public bool CaptureEndAlways;
        bool finalCaptured;
        int stepCount;
        readonly List<Frame> callStack = new List<Frame>();
        readonly Dictionary<object, int> heapIDs = new Dictionary<object, int>(new RefComparer());
        readonly List<object> heapKeep = new List<object>();
        int nextHeapID;

        void DebugPause(int line)
        {
            var dbg = Debug;
            if (dbg == null) return;
            switch (stepKind)
            {
                case StepKind.Free: return;
                case StepKind.Over: if (callStack.Count > stepOverDepth) return; break;
            }
            stepCount++;
            var snap = MakeSnapshot(line, null);
            switch (dbg.Paused(snap))
            {
                case DebugAction.StepInto: stepKind = StepKind.Into; break;
                case DebugAction.StepOver: stepKind = StepKind.Over; stepOverDepth = callStack.Count; break;
                case DebugAction.Run: stepKind = StepKind.Free; break;
                case DebugAction.Stop:
                    StopRequested = true;
                    throw new CSError(ErrKind.Stopped, "התוכנית נעצרה", 0);
            }
            Tick();
        }

        string FrameTitle(MethodDecl m)
        {
            if (m.Name == ".ctor") return "new " + m.Owner + "()";
            if (m.Name == "Main" && m.IsStatic) return "Main()";
            return m.Owner == "Program" ? m.Name + "()" : m.Owner + "." + m.Name + "()";
        }

        int HeapID(object o)
        {
            int id;
            if (heapIDs.TryGetValue(o, out id)) return id;
            nextHeapID++;
            heapIDs[o] = nextHeapID;
            heapKeep.Add(o);
            return nextHeapID;
        }

        void CaptureEnd(int line, string note, bool isError)
        {
            if (OnFinish == null || finalCaptured) return;
            if (Debug != null && !isError && !CaptureEndAlways && stepKind != StepKind.Free) return;
            finalCaptured = true;
            OnFinish(MakeSnapshot(line, note));
        }

        static string Clip(string s, int n) { return s.Length > n ? s.Substring(0, n) + "…" : s; }

        MemSnapshot MakeSnapshot(int line, string note)
        {
            var queue = new List<Value>();
            var seen = new HashSet<int>();
            var heap = new List<MemHeapObject>();

            Func<Value, MemValue> mv = null;
            mv = v =>
            {
                switch (v.K)
                {
                    case VK.Object: { int id = HeapID(v.O); if (seen.Add(id)) queue.Add(v); return new MemValue { Kind = MemKind.Ref, RefId = id }; }
                    case VK.Array: { int id = HeapID(v.A); if (seen.Add(id)) queue.Add(v); return new MemValue { Kind = MemKind.Ref, RefId = id }; }
                    case VK.Random: { int id = HeapID(v.R); if (seen.Add(id)) queue.Add(v); return new MemValue { Kind = MemKind.Ref, RefId = id }; }
                    case VK.String: return new MemValue { Text = "\"" + Clip(v.S, 40) + "\"" };
                    case VK.Char: { string ch = Fmt.CharString(v.I); return new MemValue { Text = "'" + (v.I == 10 ? "\\n" : ch) + "'" }; }
                    case VK.Bool: return new MemValue { Text = v.B ? "true" : "false" };
                    case VK.Null: return new MemValue { Text = "null" };
                    case VK.Unassigned: return new MemValue { Kind = MemKind.Unassigned };
                    case VK.Void: return new MemValue { Text = "" };
                    default: return new MemValue { Text = Fmt.Display(v) };
                }
            };

            Func<Frame, int, List<MemVar>> varsOf = (f, index) =>
            {
                var outp = new List<MemVar>();
                if (f.ThisObj != null)
                    outp.Add(new MemVar { Key = "f" + index + ".this", Name = "this", Type = f.ThisObj.Cls.Name, Value = mv(Value.Obj(f.ThisObj)) });
                foreach (var scope in f.Scopes)
                    foreach (var n in scope.Names)
                    {
                        VarBox b;
                        if (!scope.Vars.TryGetValue(n, out b)) continue;
                        outp.Add(new MemVar { Key = "f" + index + "." + n, Name = n, Type = b.Type.ToString(), Value = mv(b.Value) });
                    }
                return outp;
            };

            var frames = new List<MemFrame>();
            for (int i = 0; i < callStack.Count; i++)
            {
                var f = callStack[i];
                frames.Add(new MemFrame { Title = string.IsNullOrEmpty(f.Label) ? "?" : f.Label, Vars = varsOf(f, i) });
            }

            var staticFrames = new List<MemFrame>();
            foreach (var name in program.ClassOrder)
            {
                ClassDecl cls; Dictionary<string, VarBox> table;
                if (!program.Classes.TryGetValue(name, out cls) || !statics.TryGetValue(name, out table)) continue;
                var vs = new List<MemVar>();
                foreach (var fd in cls.Fields.Where(x => x.IsStatic))
                {
                    VarBox b;
                    if (table.TryGetValue(fd.Name, out b))
                        vs.Add(new MemVar { Key = "s." + name + "." + fd.Name, Name = fd.Name, Type = fd.Type.ToString(), Value = mv(b.Value) });
                }
                foreach (var pr in cls.PropList.Where(x => x.IsStatic && x.IsAuto))
                {
                    VarBox b;
                    if (table.TryGetValue("$" + pr.Name, out b))
                        vs.Add(new MemVar { Key = "s." + name + "." + pr.Name, Name = pr.Name, Type = pr.Type.ToString(), Value = mv(b.Value) });
                }
                if (vs.Count > 0) staticFrames.Add(new MemFrame { Title = name + " (static)", Vars = vs });
            }

            int qi = 0;
            while (qi < queue.Count)
            {
                var v = queue[qi++];
                switch (v.K)
                {
                    case VK.Object:
                    {
                        var o = v.O;
                        int id = HeapID(o);
                        var rows = new List<MemVar>();
                        foreach (var fd in o.Cls.Fields.Where(x => !x.IsStatic))
                        {
                            VarBox b;
                            if (o.Fields.TryGetValue(fd.Name, out b))
                                rows.Add(new MemVar { Key = "h" + id + "." + fd.Name, Name = fd.Name, Type = fd.Type.ToString(), Value = mv(b.Value) });
                        }
                        foreach (var pr in o.Cls.PropList.Where(x => !x.IsStatic && x.IsAuto))
                        {
                            VarBox b;
                            if (o.Fields.TryGetValue("$" + pr.Name, out b))
                                rows.Add(new MemVar { Key = "h" + id + "." + pr.Name, Name = pr.Name, Type = pr.Type.ToString(), Value = mv(b.Value) });
                        }
                        heap.Add(new MemHeapObject { Id = id, Kind = HeapKind.Object, Title = o.Cls.Name, Rows = rows });
                        break;
                    }
                    case VK.Array:
                    {
                        var a = v.A;
                        int id = HeapID(a);
                        var rows = new List<MemVar>();
                        int shown = Math.Min(a.Elems.Length, 60);
                        for (int i = 0; i < shown; i++)
                        {
                            string label = a.Rank == 2
                                ? "[" + (i / Math.Max(a.Dims[1], 1)) + "," + (i % Math.Max(a.Dims[1], 1)) + "]"
                                : "[" + i + "]";
                            rows.Add(new MemVar { Key = "h" + id + "." + i, Name = label, Type = a.Base, Value = mv(a.Elems[i]) });
                        }
                        if (a.Elems.Length > shown)
                            rows.Add(new MemVar { Key = "h" + id + ".more", Name = "…", Type = "", Value = new MemValue { Text = "עוד " + (a.Elems.Length - shown) } });
                        string dimText = string.Join(",", a.Dims.Select(d => d.ToString()));
                        heap.Add(new MemHeapObject { Id = id, Kind = HeapKind.Array,
                            Title = a.Base + "[" + (a.Rank == 2 ? "," : "") + "] (" + dimText + ")", Rows = rows });
                        break;
                    }
                    case VK.Random:
                        heap.Add(new MemHeapObject { Id = HeapID(v.R), Kind = HeapKind.Random, Title = "Random" });
                        break;
                }
            }
            heap.Sort((x, y) => x.Id.CompareTo(y.Id));
            var conds = condLog;
            string output = outLog;
            condLog = new List<MemCond>();
            outLog = "";
            return new MemSnapshot { Line = line, Step = stepCount, Note = note, Conds = conds, Output = output,
                Frames = frames, Statics = staticFrames, Heap = heap };
        }
    }
}
