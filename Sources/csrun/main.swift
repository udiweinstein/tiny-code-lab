import Foundation
import CSharpInterp

final class StdIO: ConsoleIO {
    func write(_ s: String) { FileHandle.standardOutput.write(s.data(using: .utf8)!) }
    func readLine() -> String? { Swift.readLine() }
    func clear() {}
}

guard CommandLine.arguments.count > 1,
      var src = try? String(contentsOfFile: CommandLine.arguments[1], encoding: .utf8) else {
    FileHandle.standardError.write("usage: csrun file.cs|file.java [--format|--trace|--to-java|--to-cs]\n".data(using: .utf8)!)
    exit(2)
}

func printWarnings(_ w: [String]) {
    for line in w { FileHandle.standardError.write(("אזהרת המרה: " + line + "\n").data(using: .utf8)!) }
}
let isJava = CommandLine.arguments[1].hasSuffix(".java")
if CommandLine.arguments.contains("--to-java") || CommandLine.arguments.contains("--to-cs") {
    let toJava = CommandLine.arguments.contains("--to-java")
    let r = translateCode(src, from: toJava ? .csharp : .java, to: toJava ? .java : .csharp)
    print(r.code, terminator: "")
    printWarnings(r.warnings)
    exit(0)
}
if isJava {
    let r = translateCode(src, from: .java, to: .csharp, forExecution: true)
    printWarnings(r.warnings)
    src = r.code
}

if CommandLine.arguments.count > 2, CommandLine.arguments[2] == "--format" {
    print(formatCSharp(src), terminator: "")
    exit(0)
}

final class Tracer: DebugDelegate {
    var over = false
    func paused(_ snap: MemSnapshot) -> DebugAction {
        func fmt(_ v: MemValue) -> String {
            switch v { case .text(let t): return t; case .ref(let i): return "->#\(i)"; case .unassigned: return "?" }
        }
        var out = "step \(snap.step) line \(snap.line)"
        if !snap.conds.isEmpty { out += " | conds[" + snap.conds.map { "\($0.kind)#\($0.id)=\($0.result)" }.joined(separator: ",") + "]" }
        if !snap.output.isEmpty { out += " | out[" + snap.output.replacingOccurrences(of: "\n", with: "\\n") + "]" }
        for f in snap.frames { out += " | \(f.title)[" + f.vars.map { "\($0.name)=\(fmt($0.value))" }.joined(separator: ",") + "]" }
        for f in snap.statics { out += " | \(f.title)[" + f.vars.map { "\($0.name)=\(fmt($0.value))" }.joined(separator: ",") + "]" }
        for h in snap.heap { out += " | #\(h.id) \(h.title){" + h.rows.map { "\($0.name)=\(fmt($0.value))" }.joined(separator: ",") + "}" }
        print(out)
        return over ? .stepOver : .stepInto
    }
}

setbuf(stdout, nil)
do {
    let prog = try parseProgram(src)
    let t = Thread {
        do {
            let interp = Interpreter(program: prog, io: StdIO())
            if CommandLine.arguments.contains("--trace") || CommandLine.arguments.contains("--trace-over") {
                let t = Tracer()
                t.over = CommandLine.arguments.contains("--trace-over")
                interp.debug = t
                withExtendedLifetime(t) { try? interp.run() }
                exit(0)
            }
            try interp.run()
            exit(0)
        } catch let e as CSError {
            let kind = e.kind == .syntax ? "שגיאת תחביר" : "שגיאה בזמן ריצה"
            print("\n\(kind) בשורה \(e.line): \(e.message)")
            exit(e.kind == .syntax ? 3 : 1)
        } catch { print(error); exit(1) }
    }
    t.stackSize = 1 << 29
    t.start()
    while true { sleep(1000) }
} catch let e as CSError {
    print("שגיאת תחביר בשורה \(e.line): \(e.message)")
    exit(3)
}
