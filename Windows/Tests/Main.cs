using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using TinyCodeLab.Interp;

// Command line runner for the interpreter, mirrors the Swift csrun (run / --trace / --trace-over).
class StdIO : IConsoleIO
{
    readonly StringBuilder sb = new StringBuilder();
    public void Write(string s) { Console.Out.Write(s); }
    public string ReadLine() { return Console.In.ReadLine(); }
    public void Clear() { }
}

class Tracer : IDebugDelegate
{
    public bool Over;
    static string F(MemValue v) { return v.Kind == MemKind.Text ? v.Text : v.Kind == MemKind.Ref ? "->#" + v.RefId : "?"; }
    public DebugAction Paused(MemSnapshot s)
    {
        var o = "step " + s.Step + " line " + s.Line;
        if (s.Conds.Count > 0) o += " | conds[" + string.Join(",", s.Conds.Select(c => c.Kind + "#" + c.Id + "=" + (c.Result ? "true" : "false"))) + "]";
        if (s.Output.Length > 0) o += " | out[" + s.Output.Replace("\n", "\\n") + "]";
        foreach (var f in s.Frames) o += " | " + f.Title + "[" + string.Join(",", f.Vars.Select(v => v.Name + "=" + F(v.Value))) + "]";
        foreach (var f in s.Statics) o += " | " + f.Title + "[" + string.Join(",", f.Vars.Select(v => v.Name + "=" + F(v.Value))) + "]";
        foreach (var h in s.Heap) o += " | #" + h.Id + " " + h.Title + "{" + string.Join(",", h.Rows.Select(v => v.Name + "=" + F(v.Value))) + "}";
        Console.Out.WriteLine(o);
        return Over ? DebugAction.StepOver : DebugAction.StepInto;
    }
}

static class P
{
    static int Main(string[] argv)
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        Console.InputEncoding = new UTF8Encoding(false);
        if (argv.Length < 1) { Console.Error.WriteLine("usage: csrun file.cs [--trace|--trace-over]"); return 2; }
        string src = File.ReadAllText(argv[0]);
        if (argv.Contains("--complete"))
        {
            // the caret is marked with ¦ in the file
            int caret = src.IndexOf('¦');
            string clean = src.Replace("¦", "");
            var eng = new CompletionEngine { IsJava = argv.Contains("--java") };
            int ws;
            var l = eng.Suggest(clean, caret, argv.Contains("--force"), out ws);
            Console.WriteLine(l == null ? "(none)" : string.Join(" ", l.Select(x => x.Text)));
            return 0;
        }
        if (argv.Contains("--to-java") || argv.Contains("--to-cs"))
        {
            bool toJava = argv.Contains("--to-java");
            var tr = Translate.Code(src, toJava ? Language.CSharp : Language.Java, toJava ? Language.Java : Language.CSharp);
            Console.Write(tr.Code);
            foreach (var w in tr.Warnings) Console.Error.WriteLine("אזהרת המרה: " + w);
            return 0;
        }
        if (argv[0].EndsWith(".java")) src = Translate.Code(src, Language.Java, Language.CSharp, true).Code;
        if (argv.Contains("--format")) { Console.Write(CodeFormatter.Format(src)); return 0; }
        Program prog;
        try { prog = Api.ParseProgram(src); }
        catch (CSError e)
        {
            Console.WriteLine("שגיאת תחביר בשורה " + e.Line + ": " + e.Msg);
            return 3;
        }
        int code = 0;
        var t = new Thread(() =>
        {
            try
            {
                var interp = new Interpreter(prog, new StdIO());
                if (argv.Contains("--trace") || argv.Contains("--trace-over"))
                {
                    interp.Debug = new Tracer { Over = argv.Contains("--trace-over") };
                    try { interp.Run(); } catch (CSError) { }
                    return;
                }
                interp.Run();
            }
            catch (CSError e)
            {
                string kind = e.Kind == ErrKind.Syntax ? "שגיאת תחביר" : "שגיאה בזמן ריצה";
                Console.WriteLine("\n" + kind + " בשורה " + e.Line + ": " + e.Msg);
                code = e.Kind == ErrKind.Syntax ? 3 : 1;
            }
        }, 512 * 1024 * 1024);
        t.Start();
        t.Join();
        Console.Out.Flush();
        return code;
    }
}
