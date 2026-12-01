import Foundation

// MARK: - Public debugging API

public enum DebugAction { case stepInto, stepOver, run, stop }

public protocol DebugDelegate: AnyObject {
    /// Called on the interpreter thread before a statement runs. Blocks until the user chooses what to do next.
    func paused(_ snapshot: MemSnapshot) -> DebugAction
}

public enum MemValue: Equatable {
    case text(String)
    case ref(Int)          // id of a heap object
    case unassigned
}

public struct MemVar {
    public let key: String       // stable identity, used to highlight changes between steps
    public let name: String
    public let type: String
    public let value: MemValue
}

public struct MemFrame {
    public let title: String
    public let vars: [MemVar]
}

public struct MemHeapObject {
    public enum Kind { case object, array, random }
    public let id: Int
    public let kind: Kind
    public let title: String
    public let rows: [MemVar]
}

/// The result of one condition (if / while / for / do-while / ?:) evaluated since the previous snapshot.
public struct MemCond {
    public let id: Int          // stable per condition in the source
    public let line: Int
    public let kind: String     // "if", "while", "do", "for", "?:"
    public let result: Bool
}

public struct MemSnapshot {
    public let line: Int
    public let step: Int
    public let note: String?
    public let conds: [MemCond]        // conditions evaluated since the previous snapshot
    public let output: String          // text printed since the previous snapshot           // e.g. "מצב בסוף התוכנית" (nil while stepping)
    public let frames: [MemFrame]      // bottom of the stack (Main) first
    public let statics: [MemFrame]
    public let heap: [MemHeapObject]
}

enum StepMode {
    case into
    case over(Int)        // pause again once the call stack is no deeper than this
    case free
}

// MARK: - Interpreter side

extension Interpreter {
    /// Pauses before executing a statement if the debugger wants to.
    func debugPause(_ line: Int) throws {
        guard let dbg = debug else { return }
        switch stepMode {
        case .free: return
        case .over(let d): if callStack.count > d { return }
        case .into: break
        }
        stepCount += 1
        let snap = makeSnapshot(line)
        switch dbg.paused(snap) {
        case .stepInto: stepMode = .into
        case .stepOver: stepMode = .over(callStack.count)
        case .run: stepMode = .free
        case .stop:
            stopRequested = true
            throw CSError(kind: .stopped, message: "התוכנית נעצרה", line: 0)
        }
        try tick()
    }

    func frameTitle(_ m: MethodDecl) -> String {
        if m.name == ".ctor" { return "new \(m.owner)()" }
        if m.name == "Main" && m.isStatic { return "Main()" }
        return m.owner == "Program" ? "\(m.name)()" : "\(m.owner).\(m.name)()"
    }

    func heapID(_ o: AnyObject) -> Int {
        let k = ObjectIdentifier(o)
        if let i = heapIDs[k] { return i }
        nextHeapID += 1
        heapIDs[k] = nextHeapID
        heapKeep.append(o)          // keeps ids unique for the whole debug session
        return nextHeapID
    }

    /// Delivers the memory picture at the end of the program (or at the point of a runtime error).
    func captureEnd(_ line: Int, _ note: String, isError: Bool) {
        guard let cb = onFinish, !finalCaptured else { return }
        // while stepping, the pause at the closing brace already shows the final state
        if debug != nil, !isError, !captureEndAlways {
            if case .free = stepMode {} else { return }
        }
        finalCaptured = true
        cb(makeSnapshot(line, note: note))
    }

    func makeSnapshot(_ line: Int, note: String? = nil) -> MemSnapshot {
        var queue: [Value] = []
        var seen = Set<Int>()
        var heap: [MemHeapObject] = []

        func clip(_ s: String, _ n: Int) -> String { s.count > n ? String(s.prefix(n)) + "…" : s }

        func mv(_ v: Value) -> MemValue {
            switch v {
            case .object(let o):
                let id = heapID(o)
                if seen.insert(id).inserted { queue.append(v) }
                return .ref(id)
            case .array(let a):
                let id = heapID(a)
                if seen.insert(id).inserted { queue.append(v) }
                return .ref(id)
            case .random(let r):
                let id = heapID(r)
                if seen.insert(id).inserted { queue.append(v) }
                return .ref(id)
            case .string(let s): return .text("\"" + clip(s, 40) + "\"")
            case .char(let c):
                let ch = charString(c)
                return .text("'" + (c == 10 ? "\\n" : ch) + "'")
            case .bool(let b): return .text(b ? "true" : "false")
            case .null: return .text("null")
            case .unassigned: return .unassigned
            case .void: return .text("")
            case .int, .double: return .text(display(v))
            }
        }

        func vars(of f: Frame, index: Int) -> [MemVar] {
            var out: [MemVar] = []
            if let o = f.thisObj {
                out.append(MemVar(key: "f\(index).this", name: "this", type: o.cls.name, value: mv(.object(o))))
            }
            for scope in f.scopes {
                for n in scope.names {
                    guard let b = scope.vars[n] else { continue }
                    out.append(MemVar(key: "f\(index).\(n)", name: n, type: b.type.description, value: mv(b.value)))
                }
            }
            return out
        }

        var frames: [MemFrame] = []
        for (i, f) in callStack.enumerated() {
            frames.append(MemFrame(title: f.label.isEmpty ? "?" : f.label, vars: vars(of: f, index: i)))
        }

        var staticFrames: [MemFrame] = []
        for name in program.classOrder {
            guard let cls = program.classes[name], let table = statics[name] else { continue }
            var vs: [MemVar] = []
            for fd in cls.fields where fd.isStatic {
                if let b = table[fd.name] {
                    vs.append(MemVar(key: "s.\(name).\(fd.name)", name: fd.name, type: fd.type.description, value: mv(b.value)))
                }
            }
            for p in cls.propList where p.isStatic && p.isAuto {
                if let b = table["$" + p.name] {
                    vs.append(MemVar(key: "s.\(name).\(p.name)", name: p.name, type: p.type.description, value: mv(b.value)))
                }
            }
            if !vs.isEmpty { staticFrames.append(MemFrame(title: "\(name) (static)", vars: vs)) }
        }

        var qi = 0
        while qi < queue.count {
            let v = queue[qi]
            qi += 1
            switch v {
            case .object(let o):
                let id = heapID(o)
                var rows: [MemVar] = []
                for fd in o.cls.fields where !fd.isStatic {
                    if let b = o.fields[fd.name] {
                        rows.append(MemVar(key: "h\(id).\(fd.name)", name: fd.name, type: fd.type.description, value: mv(b.value)))
                    }
                }
                for p in o.cls.propList where !p.isStatic && p.isAuto {
                    if let b = o.fields["$" + p.name] {
                        rows.append(MemVar(key: "h\(id).\(p.name)", name: p.name, type: p.type.description, value: mv(b.value)))
                    }
                }
                heap.append(MemHeapObject(id: id, kind: .object, title: o.cls.name, rows: rows))
            case .array(let a):
                let id = heapID(a)
                var rows: [MemVar] = []
                let shown = min(a.elems.count, 60)
                for i in 0..<shown {
                    let label: String
                    if a.rank == 2 { label = "[\(i / max(a.dims[1], 1)),\(i % max(a.dims[1], 1))]" } else { label = "[\(i)]" }
                    rows.append(MemVar(key: "h\(id).\(i)", name: label, type: a.base, value: mv(a.elems[i])))
                }
                if a.elems.count > shown {
                    rows.append(MemVar(key: "h\(id).more", name: "…", type: "", value: .text("עוד \(a.elems.count - shown)")))
                }
                let dimText = a.dims.map(String.init).joined(separator: ",")
                heap.append(MemHeapObject(id: id, kind: .array, title: "\(a.base)[\(a.rank == 2 ? "," : "")] (\(dimText))", rows: rows))
            case .random(let r):
                heap.append(MemHeapObject(id: heapID(r), kind: .random, title: "Random", rows: []))
            default: break
            }
        }
        heap.sort { $0.id < $1.id }
        let conds = condLog
        let output = outLog
        condLog = []
        outLog = ""
        return MemSnapshot(line: line, step: stepCount, note: note, conds: conds, output: output,
                           frames: frames, statics: staticFrames, heap: heap)
    }
}
