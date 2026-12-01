import Foundation

final class VarBox {
    var type: TypeRef
    var value: Value
    let isConst: Bool
    var isPrivate = false
    init(type: TypeRef, value: Value, isConst: Bool) { self.type = type; self.value = value; self.isConst = isConst }
}

final class Scope {
    var vars: [String: VarBox] = [:]
    var names: [String] = []                 // declaration order (for the memory view)
    func define(_ n: String, _ b: VarBox) {
        if vars[n] == nil { names.append(n) }
        vars[n] = b
    }
}

final class Frame {
    var scopes: [Scope] = []
    let cls: ClassDecl?
    let thisObj: ObjectRef?
    var label = ""
    init(cls: ClassDecl?, thisObj: ObjectRef?) { self.cls = cls; self.thisObj = thisObj }
    func push() { scopes.append(Scope()) }
    func pop() { scopes.removeLast() }
    func lookup(_ n: String) -> VarBox? {
        var i = scopes.count - 1
        while i >= 0 {
            if let v = scopes[i].vars[n] { return v }
            i -= 1
        }
        return nil
    }
}

enum Flow {
    case normal, brk, cont
    case ret(Value)
}

/// Something that can be read from and assigned to.
enum LValue {
    case box(VarBox, String)
    case elem(ArrayObj, Int)
    case prop(PropertyDecl, ObjectRef?)
}

public final class Interpreter {
    let program: Program
    let io: ConsoleIO
    var statics: [String: [String: VarBox]] = [:]
    public var stopRequested = false
    public var debug: DebugDelegate?
    var condLog: [MemCond] = []
    var outLog = ""
    var condIDs: [ObjectIdentifier: Int] = [:]
    public var onFinish: ((MemSnapshot) -> Void)?
    /// Deliver the end-of-program snapshot even while a (non-blocking) recorder is attached.
    public var captureEndAlways = false
    var finalCaptured = false
    var stepMode: StepMode = .into
    var stepCount = 0
    var callStack: [Frame] = []
    var heapIDs: [ObjectIdentifier: Int] = [:]
    var heapKeep: [AnyObject] = []
    var nextHeapID = 0
    var depth = 0
    var outputCount = 0
    let maxDepth = 2500
    let maxOutput = 3_000_000

    public init(program: Program, io: ConsoleIO) {
        self.program = program
        self.io = io
    }

    func rt(_ m: String, _ line: Int) -> CSError { CSError(kind: .runtime, message: m, line: line) }

    @inline(__always) func tick() throws {
        if stopRequested { throw CSError(kind: .stopped, message: "התוכנית נעצרה", line: 0) }
    }

    func emit(_ s: String) throws {
        outputCount += s.utf8.count
        if outputCount > maxOutput {
            throw CSError(kind: .stopped, message: "הפלט ארוך מדי, התוכנית נעצרה (אולי יש לולאה אינסופית?)", line: 0)
        }
        io.write(s)
        if debug != nil, !isFreeMode {
            outLog += s
            if outLog.count > 400 { outLog = String(outLog.suffix(400)) }
        }
    }

    var isFreeMode: Bool { if case .free = stepMode { return true }; return false }

    /// Evaluates a condition and remembers its True/False result for the trace table.
    func evalCond(_ e: Expr, _ f: Frame, _ kind: String, _ what: String) throws -> Bool {
        let b = try evalBool(e, f, what)
        if debug != nil, !isFreeMode {
            let key = ObjectIdentifier(e)
            let id: Int
            if let known = condIDs[key] { id = known } else { id = condIDs.count + 1; condIDs[key] = id }
            condLog.append(MemCond(id: id, line: e.line, kind: kind, result: b))
            if condLog.count > 60 { condLog.removeFirst() }
        }
        return b
    }

    // MARK: Run

    public func run() throws {
        // 1. create static storage with default values
        for name in program.classOrder {
            let cls = program.classes[name]!
            var table: [String: VarBox] = [:]
            for fd in cls.fields where fd.isStatic {
                let b = VarBox(type: fd.type, value: defaultValue(fd.type), isConst: fd.isConst)
                b.isPrivate = fd.isPrivate
                table[fd.name] = b
            }
            for p in cls.propList where p.isStatic && p.isAuto {
                table["$" + p.name] = VarBox(type: p.type, value: defaultValue(p.type), isConst: false)
            }
            statics[name] = table
        }
        // 2. run static initializers
        for name in program.classOrder {
            let cls = program.classes[name]!
            let f = Frame(cls: cls, thisObj: nil)
            f.push()
            for fd in cls.fields where fd.isStatic {
                if let e = fd.initExpr {
                    statics[name]![fd.name]!.value = try coerce(try eval(e, f), fd.type, fd.line, fd.name)
                }
            }
            for p in cls.propList where p.isStatic && p.isAuto {
                if let e = p.initExpr {
                    statics[name]!["$" + p.name]!.value = try coerce(try eval(e, f), p.type, p.line, p.name)
                }
            }
        }
        // 3. find Main
        let candidates = program.classOrder.compactMap { program.classes[$0] }.filter { c in
            c.methods["Main"]?.contains { $0.isStatic } == true
        }
        guard let mainCls = candidates.first(where: { $0.name == "Program" }) ?? candidates.first,
              let m = mainCls.methods["Main"]?.first(where: { $0.isStatic }) else {
            throw rt("לא נמצאה הפונקציה Main", 1)
        }
        let args: [Value] = m.params.isEmpty ? [] : [.array(ArrayObj(base: "string", dims: [0], elems: []))]
        _ = try callUser(m, args: args, this: nil, line: m.line)
    }

    func defaultValue(_ t: TypeRef) -> Value {
        if t.rank > 0 { return .null }
        switch t.name {
        case "int": return .int(0)
        case "double": return .double(0)
        case "bool": return .bool(false)
        case "char": return .char(0)
        case "string", "Random": return .null
        default: return program.classes[t.name] != nil ? .null : .unassigned
        }
    }

    // MARK: Types / coercion

    func typeOf(_ v: Value, _ line: Int) throws -> TypeRef {
        switch v {
        case .int: return TypeRef(name: "int", rank: 0)
        case .double: return TypeRef(name: "double", rank: 0)
        case .bool: return TypeRef(name: "bool", rank: 0)
        case .char: return TypeRef(name: "char", rank: 0)
        case .string: return TypeRef(name: "string", rank: 0)
        case .array(let a): return TypeRef(name: a.base, rank: a.rank)
        case .random: return TypeRef(name: "Random", rank: 0)
        case .object(let o): return TypeRef(name: o.cls.name, rank: 0)
        case .void: throw rt("פונקציה מסוג void לא מחזירה ערך, אי אפשר לשים אותה במשתנה", line)
        default: throw rt("אי אפשר לדעת את הטיפוס של var מהערך הזה (null לא מספיק)", line)
        }
    }

    func coerce(_ v: Value, _ t: TypeRef, _ line: Int, _ what: String) throws -> Value {
        if case .void = v { throw rt("פונקציה מסוג void לא מחזירה ערך, אי אפשר להשתמש בה כך", line) }
        if t.rank > 0 {
            switch v {
            case .null: return v
            case .array(let a):
                if a.base == t.name && a.rank == t.rank { return v }
                throw rt("לא ניתן לשים מערך מסוג '\(TypeRef(name: a.base, rank: a.rank).description)' במשתנה מסוג '\(t.description)'", line)
            default:
                throw rt("לא ניתן לשים ערך מסוג '\(v.typeName)' במשתנה מערך '\(t.description)' ('\(what)')", line)
            }
        }
        if program.classes[t.name] != nil {
            switch v {
            case .null: return v
            case .object(let o):
                if o.cls.name == t.name { return v }
                throw rt("לא ניתן לשים אובייקט מסוג '\(o.cls.name)' במשתנה מסוג '\(t.name)' ('\(what)')", line)
            default:
                throw rt("לא ניתן לשים ערך מסוג '\(v.typeName)' במשתנה מסוג '\(t.name)' ('\(what)')", line)
            }
        }
        switch (t.name, v) {
        case ("int", .int), ("double", .double), ("bool", .bool), ("char", .char), ("string", .string), ("string", .null),
             ("Random", .random), ("Random", .null):
            return v
        case ("int", .char(let c)): return .int(Int32(c))
        case ("double", .int(let n)): return .double(Double(n))
        case ("double", .char(let c)): return .double(Double(c))
        case ("int", .double):
            throw rt("לא ניתן לשים double במשתנה int ('\(what)'). הערך עלול לאבד את החלק העשרוני. אם זה מכוון כתוב (int) לפני הערך", line)
        case ("char", .int):
            throw rt("לא ניתן לשים int במשתנה char ('\(what)'). אם זה מכוון כתוב (char) לפני הערך", line)
        default:
            throw rt("לא ניתן לשים ערך מסוג '\(v.typeName)' במשתנה מסוג '\(t.description)' ('\(what)')", line)
        }
    }

    // MARK: Statements

    func execStmts(_ stmts: [Stmt], _ f: Frame) throws -> Flow {
        for s in stmts {
            let fl = try exec(s, f)
            if case .normal = fl { continue }
            return fl
        }
        return .normal
    }

    func execBlock(_ stmts: [Stmt], _ f: Frame) throws -> Flow {
        f.push()
        defer { f.pop() }
        return try execStmts(stmts, f)
    }

    func evalBool(_ e: Expr, _ f: Frame, _ what: String) throws -> Bool {
        let v = try eval(e, f)
        guard case .bool(let b) = v else {
            throw rt("\(what) חייב להיות מסוג bool (אמת/שקר), אבל קיבלתי \(v.typeName)", e.line)
        }
        return b
    }

    func exec(_ s: Stmt, _ f: Frame) throws -> Flow {
        if debug != nil {
            switch s.kind {
            case .block, .empty, .forS: break
            default: try debugPause(s.line)
            }
        }
        switch s.kind {
        case .empty: return .normal
        case .expr(let e):
            _ = try eval(e, f)
            return .normal
        case .varDecl(let type, let isConst, let decls):
            for d in decls {
                if f.lookup(d.name) != nil {
                    throw rt("המשתנה '\(d.name)' כבר הוגדר בתחום הזה", s.line)
                }
                var t = type
                var v: Value = .unassigned
                if let e = d.initExpr {
                    v = try eval(e, f)
                    if t.name == "var" { t = try typeOf(v, s.line) }
                    v = try coerce(v, t, s.line, d.name)
                }
                f.scopes[f.scopes.count - 1].define(d.name, VarBox(type: t, value: v, isConst: isConst))
            }
            return .normal
        case .block(let b): return try execBlock(b, f)
        case .ifS(let c, let th, let el):
            if try evalCond(c, f, "if", "התנאי של if") {
                return try execScoped(th, f)
            } else if let el = el {
                return try execScoped(el, f)
            }
            return .normal
        case .whileS(let c, let body):
            var iter = 0
            while true {
                if iter > 0 { try debugPause(s.line) }
                iter += 1
                if !(try evalCond(c, f, "while", "התנאי של while")) { break }
                try tick()
                let fl = try execScoped(body, f)
                switch fl {
                case .brk: return .normal
                case .ret: return fl
                default: break
                }
            }
            return .normal
        case .doWhile(let body, let c):
            repeat {
                try tick()
                let fl = try execScoped(body, f)
                switch fl {
                case .brk: return .normal
                case .ret: return fl
                default: break
                }
            } while try evalCond(c, f, "do", "התנאי של do-while")
            return .normal
        case .forS(let inits, let cond, let updates, let body):
            f.push()
            defer { f.pop() }
            for st in inits { _ = try exec(st, f) }
            var iter = 0
            while true {
                try tick()
                if iter > 0 || inits.isEmpty { try debugPause(s.line) }
                iter += 1
                if let c = cond, !(try evalCond(c, f, "for", "התנאי של for")) { break }
                let fl = try execScoped(body, f)
                switch fl {
                case .brk: return .normal
                case .ret: return fl
                default: break
                }
                if !updates.isEmpty { try debugPause(s.line) }
                for u in updates { _ = try eval(u, f) }
            }
            return .normal
        case .foreachS(let type, let name, let collE, let body):
            let coll = try eval(collE, f)
            var items: [Value]
            switch coll {
            case .array(let a): items = a.elems
            case .string(let str): items = str.utf16.map { .char($0) }
            case .null: throw rt("אי אפשר לעבור עם foreach על null", s.line)
            default: throw rt("foreach עובד רק על מערך או מחרוזת, לא על \(coll.typeName)", s.line)
            }
            if f.lookup(name) != nil { throw rt("המשתנה '\(name)' כבר הוגדר בתחום הזה", s.line) }
            var iter = 0
            for item in items {
                try tick()
                if iter > 0 { try debugPause(s.line) }
                iter += 1
                f.push()
                var t = type
                if t.name == "var" { t = try typeOf(item, s.line) }
                let v = try coerce(item, t, s.line, name)
                f.scopes[f.scopes.count - 1].define(name, VarBox(type: t, value: v, isConst: true))
                let fl = try execScoped(body, f)
                f.pop()
                switch fl {
                case .brk: return .normal
                case .ret: return fl
                default: break
                }
            }
            return .normal
        case .switchS(let subjE, let sections):
            let v = try eval(subjE, f)
            var matched: Int? = nil
            outer: for (i, sec) in sections.enumerated() {
                for lab in sec.labels {
                    guard let lab = lab else { continue }
                    let lv = try eval(lab, f)
                    if try valuesEqual(v, lv, lab.line) { matched = i; break outer }
                }
            }
            if matched == nil {
                matched = sections.firstIndex { $0.labels.contains { $0 == nil } }
            }
            guard let idx = matched else { return .normal }
            f.push()
            defer { f.pop() }
            let fl = try execStmts(sections[idx].body, f)
            if case .brk = fl { return .normal }
            return fl
        case .breakS: return .brk
        case .continueS: return .cont
        case .returnS(let e):
            if let e = e { return .ret(try eval(e, f)) }
            return .ret(.void)
        }
    }

    /// Runs a sub-statement of if/while/for in its own scope.
    func execScoped(_ s: Stmt, _ f: Frame) throws -> Flow {
        if case .block = s.kind { return try exec(s, f) }
        f.push()
        defer { f.pop() }
        return try exec(s, f)
    }

    // MARK: Calls

    func pickMethod(_ name: String, _ ms: [MethodDecl], _ args: [Value], _ line: Int) throws -> MethodDecl {
        let cands = ms.filter { $0.params.count == args.count }
        if cands.isEmpty {
            throw rt("לפונקציה '\(name)' צריך לשלוח \(ms[0].params.count) פרמטרים, אבל נשלחו \(args.count)", line)
        }
        if cands.count == 1 { return cands[0] }
        for m in cands {
            var ok = true
            for (p, a) in zip(m.params, args) {
                if (try? coerce(a, p.type, line, p.name)) == nil { ok = false; break }
            }
            if ok { return m }
        }
        return cands[0]
    }

    func callUser(_ m: MethodDecl, args: [Value], this: ObjectRef?, line: Int) throws -> Value {
        depth += 1
        defer { depth -= 1 }
        if depth > maxDepth {
            throw rt("הפונקציה קראה לעצמה יותר מדי פעמים (stack overflow). בדוק שיש תנאי עצירה ברקורסיה", line)
        }
        try tick()
        let f = Frame(cls: program.classes[m.owner], thisObj: this)
        f.label = frameTitle(m)
        callStack.append(f)
        defer { callStack.removeLast() }
        f.push()
        for (p, a) in zip(m.params, args) {
            f.scopes[0].define(p.name, VarBox(type: p.type, value: try coerce(a, p.type, line, p.name), isConst: false))
        }
        f.push()
        let flow: Flow
        do {
            flow = try execStmts(m.body, f)
            if debug != nil, m.endLine > 0 { try debugPause(m.endLine) }
            if callStack.count == 1 { captureEnd(m.endLine, "מצב בסוף התוכנית", isError: false) }
        } catch {
            if let ce = error as? CSError, ce.kind == .runtime { captureEnd(ce.line, "מצב בזמן השגיאה", isError: true) }
            f.pop()
            throw error
        }
        f.pop()
        let isVoid = m.ret.name == "void" && m.ret.rank == 0
        if case .ret(let v) = flow {
            if isVoid {
                if case .void = v { return .void }
                throw rt("הפונקציה '\(m.name)' מוגדרת void ולכן אסור לה להחזיר ערך", line)
            }
            if case .void = v { throw rt("הפונקציה '\(m.name)' חייבת להחזיר ערך מסוג \(m.ret.description)", line) }
            return try coerce(v, m.ret, line, "ערך מוחזר")
        }
        if !isVoid {
            throw rt("הפונקציה '\(m.name)' הסתיימה בלי return. היא חייבת להחזיר ערך מסוג \(m.ret.description)", m.line)
        }
        return .void
    }

    // MARK: Objects

    func nullRef(_ what: String, _ line: Int) -> CSError {
        rt("ניסית להשתמש ב-'\(what)' של אובייקט שהוא null (NullReferenceException). האם יצרת את האובייקט עם new?", line)
    }

    func privateError(_ name: String, _ owner: String, _ line: Int) -> CSError {
        rt("'\(name)' הוא private במחלקה \(owner), ולכן אי אפשר להשתמש בו מחוץ למחלקה. כדי לאפשר זאת כתוב public לפניו", line)
    }

    func canAccess(_ isPrivate: Bool, owner: String, _ f: Frame) -> Bool {
        !isPrivate || f.cls?.name == owner
    }

    func instantiate(_ cls: ClassDecl, _ args: [Value], _ f: Frame, _ line: Int) throws -> Value {
        let obj = ObjectRef(cls: cls)
        let initFrame = Frame(cls: cls, thisObj: obj)
        initFrame.push()
        for fd in cls.fields where !fd.isStatic {
            var v = defaultValue(fd.type)
            if let e = fd.initExpr { v = try coerce(try eval(e, initFrame), fd.type, fd.line, fd.name) }
            let b = VarBox(type: fd.type, value: v, isConst: false)
            b.isPrivate = fd.isPrivate
            obj.fields[fd.name] = b
        }
        for p in cls.propList where !p.isStatic && p.isAuto {
            var v = defaultValue(p.type)
            if let e = p.initExpr { v = try coerce(try eval(e, initFrame), p.type, p.line, p.name) }
            obj.fields["$" + p.name] = VarBox(type: p.type, value: v, isConst: false)
        }
        if cls.ctors.isEmpty {
            if !args.isEmpty {
                throw rt("למחלקה \(cls.name) אין בנאי עם פרמטרים, אבל נשלחו \(args.count) ערכים", line)
            }
            return .object(obj)
        }
        let cands = cls.ctors.filter { $0.params.count == args.count }
        if cands.isEmpty {
            let counts = Set(cls.ctors.map { $0.params.count }).sorted().map(String.init).joined(separator: " או ")
            throw rt("לבנאי של \(cls.name) צריך לשלוח \(counts) פרמטרים, אבל נשלחו \(args.count)", line)
        }
        let ctor = try pickMethod(cls.name, cands, args, line)
        if !canAccess(ctor.isPrivate, owner: cls.name, f) { throw privateError(cls.name + " (הבנאי)", cls.name, line) }
        try runCtor(ctor, args, obj, line, chainDepth: 0)
        return .object(obj)
    }

    func runCtor(_ ctor: MethodDecl, _ args: [Value], _ obj: ObjectRef, _ line: Int, chainDepth: Int) throws {
        if chainDepth > 20 { throw rt("הבנאים קוראים אחד לשני במעגל (this(...))", line) }
        depth += 1
        defer { depth -= 1 }
        try tick()
        let f = Frame(cls: obj.cls, thisObj: obj)
        f.label = frameTitle(ctor)
        callStack.append(f)
        defer { callStack.removeLast() }
        f.push()
        for (p, a) in zip(ctor.params, args) {
            f.scopes[0].define(p.name, VarBox(type: p.type, value: try coerce(a, p.type, line, p.name), isConst: false))
        }
        if let chain = ctor.chainArgs {
            let cargs = try chain.map { try eval($0, f) }
            let others = obj.cls.ctors.filter { $0 !== ctor && $0.params.count == cargs.count }
            guard !others.isEmpty else {
                throw rt("אין בנאי ב-\(obj.cls.name) עם \(cargs.count) פרמטרים כמו ב-this(...)", ctor.line)
            }
            let target = try pickMethod(obj.cls.name, others, cargs, ctor.line)
            try runCtor(target, cargs, obj, ctor.line, chainDepth: chainDepth + 1)
        }
        f.push()
        do {
            _ = try execStmts(ctor.body, f)
            if debug != nil, ctor.endLine > 0 { try debugPause(ctor.endLine) }
        } catch { f.pop(); throw error }
        f.pop()
    }

    func str(_ v: Value, _ line: Int) throws -> String {
        if case .object(let o) = v {
            if let m = o.cls.methods["ToString"]?.first(where: { $0.params.isEmpty && !$0.isStatic }) {
                let r = try callUser(m, args: [], this: o, line: line)
                if case .string(let s) = r { return s }
                return ""
            }
            return o.cls.name
        }
        return display(v)
    }

    // MARK: Properties

    func getProp(_ p: PropertyDecl, _ obj: ObjectRef?, _ f: Frame, _ line: Int) throws -> Value {
        guard p.hasGet else { throw rt("לתכונה '\(p.name)' אין get, אי אפשר לקרוא ממנה", line) }
        if (p.isPrivate || p.getPrivate) && f.cls?.name != p.owner { throw privateError(p.name, p.owner, line) }
        if !p.isStatic && obj == nil {
            throw rt("'\(p.name)' שייכת לאובייקט. צריך ליצור אובייקט כדי להשתמש בה (או להוסיף static)", line)
        }
        if p.isAuto {
            let box = p.isStatic ? statics[p.owner]!["$" + p.name]! : obj!.fields["$" + p.name]!
            return box.value
        }
        let frame = Frame(cls: program.classes[p.owner], thisObj: p.isStatic ? nil : obj)
        frame.label = "\(p.owner).\(p.name) (get)"
        callStack.append(frame)
        defer { callStack.removeLast() }
        frame.push()
        let flow = try execBlock(p.getter ?? [], frame)
        if case .ret(let v) = flow { return try coerce(v, p.type, line, p.name) }
        throw rt("ה-get של '\(p.name)' חייב להחזיר ערך עם return", line)
    }

    func setProp(_ p: PropertyDecl, _ obj: ObjectRef?, _ value: Value, _ f: Frame, _ line: Int) throws -> Value {
        guard p.hasSet else { throw rt("לתכונה '\(p.name)' אין set, אי אפשר לשנות אותה (היא לקריאה בלבד)", line) }
        if (p.isPrivate || p.setPrivate) && f.cls?.name != p.owner {
            throw rt("ה-set של '\(p.name)' הוא private, ולכן אפשר לשנות אותה רק מתוך המחלקה \(p.owner)", line)
        }
        if !p.isStatic && obj == nil {
            throw rt("'\(p.name)' שייכת לאובייקט. צריך ליצור אובייקט כדי להשתמש בה (או להוסיף static)", line)
        }
        let v = try coerce(value, p.type, line, p.name)
        if p.isAuto {
            let box = p.isStatic ? statics[p.owner]!["$" + p.name]! : obj!.fields["$" + p.name]!
            box.value = v
            return v
        }
        let frame = Frame(cls: program.classes[p.owner], thisObj: p.isStatic ? nil : obj)
        frame.label = "\(p.owner).\(p.name) (set)"
        callStack.append(frame)
        defer { callStack.removeLast() }
        frame.push()
        frame.scopes[0].define("value", VarBox(type: p.type, value: v, isConst: false))
        _ = try execBlock(p.setter ?? [], frame)
        return v
    }

    // MARK: Names and members

    func isVariableName(_ n: String, _ f: Frame) -> Bool {
        if f.lookup(n) != nil { return true }
        if let o = f.thisObj, o.fields[n] != nil || o.cls.props[n] != nil { return true }
        if let c = f.cls, statics[c.name]?[n] != nil || c.props[n] != nil { return true }
        return false
    }

    func isStaticName(_ n: String, _ f: Frame) -> Bool {
        if isVariableName(n, f) { return false }
        return Interpreter.builtinClasses.contains(n) || program.classes[n] != nil
    }
    static let builtinClasses: Set<String> = ["Console", "Math", "int", "double", "string", "char", "bool", "Convert", "Random"]
    static let sharedRandom = RandomObj(seed: nil)

    func nameLValue(_ n: String, _ f: Frame, _ line: Int) throws -> LValue {
        if let b = f.lookup(n) { return .box(b, n) }
        if let o = f.thisObj {
            if let p = o.cls.props[n] { return .prop(p, p.isStatic ? nil : o) }
            if let b = o.fields[n] { return .box(b, n) }
        }
        if let c = f.cls {
            if let b = statics[c.name]?[n] { return .box(b, n) }
            if let p = c.props[n] { return .prop(p, nil) }
            if c.fields.contains(where: { $0.name == n }) || c.props[n] != nil {
                throw rt("'\(n)' שייך לאובייקט, ואי אפשר להשתמש בו מתוך פונקציה static בלי ליצור אובייקט. אפשר להוסיף static ל-\(n)", line)
            }
        }
        throw rt("השם '\(n)' לא קיים (לא הוגדר משתנה בשם הזה, או שהוא מחוץ לתחום שלו)", line)
    }

    func staticMemberLV(_ cn: String, _ name: String, _ f: Frame, _ line: Int) throws -> LValue {
        guard let c = program.classes[cn] else { throw rt("ל-\(cn) אין איבר בשם '\(name)'", line) }
        if let p = c.props[name] {
            if !p.isStatic { throw rt("'\(cn).\(name)' אינו static. צריך ליצור אובייקט כדי להשתמש בו", line) }
            return .prop(p, nil)
        }
        if let b = statics[cn]?[name] {
            if b.isPrivate && f.cls?.name != cn { throw privateError(name, cn, line) }
            return .box(b, name)
        }
        if c.fields.contains(where: { $0.name == name }) {
            throw rt("'\(cn).\(name)' אינו static. צריך ליצור אובייקט כדי להשתמש בו", line)
        }
        throw rt("במחלקה \(cn) אין שדה או תכונה בשם '\(name)'", line)
    }

    func objectMemberLV(_ o: ObjectRef, _ name: String, _ f: Frame, _ line: Int) throws -> LValue {
        if let p = o.cls.props[name] { return .prop(p, p.isStatic ? nil : o) }
        if let b = o.fields[name] {
            if b.isPrivate && f.cls?.name != o.cls.name { throw privateError(name, o.cls.name, line) }
            return .box(b, name)
        }
        if let b = statics[o.cls.name]?[name], !name.hasPrefix("$") {
            _ = b
            throw rt("'\(name)' הוא static, ולכן ניגשים אליו דרך שם המחלקה: \(o.cls.name).\(name)", line)
        }
        if o.cls.methods[name] != nil {
            throw rt("'\(name)' היא פונקציה. כדי להפעיל אותה צריך סוגריים: \(name)()", line)
        }
        throw rt("למחלקה \(o.cls.name) אין שדה, תכונה או פונקציה בשם '\(name)'", line)
    }

    func lvalue(_ target: Expr, _ f: Frame, _ line: Int) throws -> LValue {
        switch target.kind {
        case .name(let n):
            return try nameLValue(n, f, line)
        case .index(let arrE, let idxE):
            let av = try eval(arrE, f)
            let idx = try idxE.map { try eval($0, f) }
            guard case .array(let a) = av else {
                if case .string = av { throw rt("אי אפשר לשנות תו בתוך מחרוזת (string הוא לקריאה בלבד)", line) }
                throw rt("אי אפשר לגשת לאיבר במערך שהוא null (המערך עוד לא נוצר עם new)", line)
            }
            return .elem(a, try elementIndex(a, idx, line))
        case .member(let objE, let name):
            if case .name(let cn) = objE.kind, isStaticName(cn, f) {
                return try staticMemberLV(cn, name, f, line)
            }
            let ov = try eval(objE, f)
            switch ov {
            case .object(let o): return try objectMemberLV(o, name, f, line)
            case .null: throw nullRef(name, line)
            default: throw rt("ל-\(ov.typeName) אין שדה בשם '\(name)' שאפשר לשנות", line)
            }
        default:
            throw rt("אי אפשר לתת ערך לביטוי הזה", line)
        }
    }

    func typeOfLV(_ lv: LValue) -> TypeRef {
        switch lv {
        case .box(let b, _): return b.type
        case .elem(let a, _): return TypeRef(name: a.base, rank: 0)
        case .prop(let p, _): return p.type
        }
    }

    func readLV(_ lv: LValue, _ f: Frame, _ line: Int) throws -> Value {
        switch lv {
        case .box(let b, let n): return try readBox(b, n, line)
        case .elem(let a, let i): return a.elems[i]
        case .prop(let p, let o): return try getProp(p, o, f, line)
        }
    }

    @discardableResult
    func writeLV(_ lv: LValue, _ v: Value, _ f: Frame, _ line: Int) throws -> Value {
        switch lv {
        case .box(let b, let n):
            if b.isConst { throw rt("'\(n)' הוא קבוע ואי אפשר לשנות אותו", line) }
            b.value = try coerce(v, b.type, line, n)
            return b.value
        case .elem(let a, let i):
            a.elems[i] = try coerce(v, TypeRef(name: a.base, rank: 0), line, "איבר במערך")
            return a.elems[i]
        case .prop(let p, let o):
            return try setProp(p, o, v, f, line)
        }
    }

    func readBox(_ b: VarBox, _ n: String, _ line: Int) throws -> Value {
        if case .unassigned = b.value {
            throw rt("המשתנה '\(n)' משמש לפני שניתן לו ערך. תן לו ערך התחלתי, למשל  \(b.type.description) \(n) = 0;", line)
        }
        return b.value
    }

    // MARK: Expressions

    func eval(_ e: Expr, _ f: Frame) throws -> Value {
        switch e.kind {
        case .lit(let v): return v
        case .name(let n):
            if let b = f.lookup(n) { return try readBox(b, n, e.line) }
            return try readLV(try nameLValue(n, f, e.line), f, e.line)
        case .this:
            guard let o = f.thisObj else {
                throw rt("this אפשרי רק בתוך פונקציה של אובייקט (לא בתוך פונקציה static)", e.line)
            }
            return .object(o)
        case .interp(let pieces):
            var out = ""
            for p in pieces {
                switch p {
                case .text(let t): out += t
                case .expr(let ex, let fmt, let align):
                    var s = try formatValue(try eval(ex, f), fmt, ex.line)
                    if let a = align {
                        let w = abs(a)
                        let n = s.count
                        if n < w {
                            let pad = String(repeating: " ", count: w - n)
                            s = a > 0 ? pad + s : s + pad
                        }
                    }
                    out += s
                }
            }
            return .string(out)
        case .unary(let op, let x):
            let v = try eval(x, f)
            switch (op, v) {
            case ("-", .int(let n)): return .int(0 &- n)
            case ("-", .double(let d)): return .double(-d)
            case ("-", .char(let c)): return .int(-Int32(c))
            case ("+", .int), ("+", .double): return v
            case ("+", .char(let c)): return .int(Int32(c))
            case ("!", .bool(let b)): return .bool(!b)
            default: throw rt("לא ניתן להפעיל '\(op)' על ערך מסוג \(v.typeName)", e.line)
            }
        case .binary(let op, let l, let r):
            if op == "&&" || op == "||" {
                let a = try eval(l, f)
                guard case .bool(let ab) = a else { throw rt("'\(op)' דורש ערכי bool, אבל קיבלתי \(a.typeName)", e.line) }
                if op == "&&" && !ab { return .bool(false) }
                if op == "||" && ab { return .bool(true) }
                let b = try eval(r, f)
                guard case .bool(let bb) = b else { throw rt("'\(op)' דורש ערכי bool, אבל קיבלתי \(b.typeName)", e.line) }
                return .bool(bb)
            }
            return try binary(op, try eval(l, f), try eval(r, f), e.line)
        case .ternary(let c, let a, let b):
            return try evalCond(c, f, "?:", "התנאי של ?:") ? try eval(a, f) : try eval(b, f)
        case .cast(let t, let x):
            return try cast(try eval(x, f), t, e.line)
        case .assign(let op, let target, let rhsE):
            return try assign(op, target, rhsE, f, e.line)
        case .incdec(let target, let delta, let prefix):
            return try incdec(target, delta, prefix, f, e.line)
        case .index(let arrE, let idxE):
            let av = try eval(arrE, f)
            let idx = try idxE.map { try eval($0, f) }
            switch av {
            case .array(let a):
                return a.elems[try elementIndex(a, idx, e.line)]
            case .string(let s):
                guard idx.count == 1, let i = intLike(idx[0]) else { throw rt("האינדקס של מחרוזת חייב להיות מספר שלם", e.line) }
                let u = Array(s.utf16)
                guard i >= 0 && Int(i) < u.count else {
                    throw rt("האינדקס \(i) מחוץ לגבולות המחרוזת (אורך: \(u.count))", e.line)
                }
                return .char(u[Int(i)])
            case .null: throw rt("אי אפשר לגשת לאיבר במערך שהוא null (המערך עוד לא נוצר עם new)", e.line)
            default: throw rt("אפשר להשתמש ב-[ ] רק על מערך או מחרוזת, לא על \(av.typeName)", e.line)
            }
        case .newArray(let base, let sizeE):
            var dims: [Int] = []
            for se in sizeE {
                let v = try eval(se, f)
                guard let n = intLike(v) else { throw rt("גודל מערך חייב להיות מספר שלם", e.line) }
                if n < 0 { throw rt("גודל מערך לא יכול להיות שלילי (\(n))", e.line) }
                if n > 50_000_000 { throw rt("המערך גדול מדי", e.line) }
                dims.append(Int(n))
            }
            let total = dims.reduce(1, *)
            if total > 50_000_000 { throw rt("המערך גדול מדי", e.line) }
            let dv = defaultValue(TypeRef(name: base, rank: 0))
            return .array(ArrayObj(base: base, dims: dims, elems: Array(repeating: dv, count: total)))
        case .arrayLit(let base, let rank, let items):
            let et = TypeRef(name: base, rank: 0)
            if rank == 1 {
                var vals: [Value] = []
                for it in items { vals.append(try coerce(try eval(it, f), et, it.line, "איבר במערך")) }
                return .array(ArrayObj(base: base, dims: [vals.count], elems: vals))
            }
            var rows: [[Value]] = []
            for it in items {
                guard case .array(let r) = try eval(it, f) else { continue }
                rows.append(r.elems)
            }
            let cols = rows.first?.count ?? 0
            for r in rows where r.count != cols {
                throw rt("בכל שורות המטריצה חייב להיות אותו מספר איברים", e.line)
            }
            return .array(ArrayObj(base: base, dims: [rows.count, cols], elems: rows.flatMap { $0 }))
        case .newObject(let name, let argEs):
            let args = try argEs.map { try eval($0, f) }
            if let cls = program.classes[name] {
                return try instantiate(cls, args, f, e.line)
            }
            if args.count > 1 { throw rt("new Random() מקבל לכל היותר פרמטר אחד (seed)", e.line) }
            var seed: Int32? = nil
            if let a = args.first {
                guard let s = intLike(a) else { throw rt("ה-seed של Random חייב להיות מספר שלם", e.line) }
                seed = s
            }
            return .random(RandomObj(seed: seed))
        case .member(let obj, let name):
            return try evalMember(obj, name, f, e.line)
        case .call(let callee, let argEs):
            return try evalCall(callee, argEs, f, e.line)
        }
    }

    func elementIndex(_ a: ArrayObj, _ idx: [Value], _ line: Int) throws -> Int {
        if idx.count != a.rank {
            throw rt(a.rank == 1 ? "המערך הזה חד-מימדי, צריך אינדקס אחד: arr[i]" : "המטריצה הזאת דו-מימדית, צריך שני אינדקסים: mat[i, j]", line)
        }
        var flat = 0
        for (k, v) in idx.enumerated() {
            guard let i = intLike(v) else { throw rt("אינדקס של מערך חייב להיות מספר שלם, לא \(v.typeName)", line) }
            let len = a.dims[k]
            if i < 0 || Int(i) >= len {
                let which = a.rank == 1 ? "" : (k == 0 ? " של השורה" : " של העמודה")
                throw rt("האינדקס\(which) \(i) מחוץ לגבולות המערך. האינדקסים התקינים הם 0 עד \(len - 1) (אורך \(len))", line)
            }
            flat = k == 0 ? Int(i) : flat * len + Int(i)
        }
        return flat
    }

    func intLike(_ v: Value) -> Int32? {
        switch v {
        case .int(let n): return n
        case .char(let c): return Int32(c)
        default: return nil
        }
    }

    func dbl(_ v: Value) -> Double? {
        switch v {
        case .int(let n): return Double(n)
        case .char(let c): return Double(c)
        case .double(let d): return d
        default: return nil
        }
    }

    // MARK: Assignment

    func assign(_ op: String, _ target: Expr, _ rhsE: Expr, _ f: Frame, _ line: Int) throws -> Value {
        let lv = try lvalue(target, f, line)
        if op == "=" {
            return try writeLV(lv, try eval(rhsE, f), f, line)
        }
        let curV = try readLV(lv, f, line)
        let rhs = try eval(rhsE, f)
        var nv = try binary(String(op.dropLast()), curV, rhs, line)
        nv = try compoundFix(nv, typeOfLV(lv))
        return try writeLV(lv, nv, f, line)
    }

    func compoundFix(_ v: Value, _ t: TypeRef) throws -> Value {
        if t.rank == 0, t.name == "char", case .int(let n) = v { return .char(UInt16(truncatingIfNeeded: n)) }
        return v
    }

    func incdec(_ target: Expr, _ delta: Int, _ prefix: Bool, _ f: Frame, _ line: Int) throws -> Value {
        let lv = try lvalue(target, f, line)
        let old = try readLV(lv, f, line)
        let new: Value
        switch old {
        case .int(let n): new = .int(n &+ Int32(delta))
        case .double(let d): new = .double(d + Double(delta))
        case .char(let c): new = .char(UInt16(truncatingIfNeeded: Int(c) + delta))
        default: throw rt("'++' ו-'--' עובדים רק על מספרים, לא על \(old.typeName)", line)
        }
        try writeLV(lv, new, f, line)
        return prefix ? new : old
    }

    // MARK: Operators

    func cast(_ v: Value, _ t: TypeRef, _ line: Int) throws -> Value {
        switch (t.name, v) {
        case ("int", .int): return v
        case ("int", .char(let c)): return .int(Int32(c))
        case ("int", .double(let d)):
            if d.isNaN { return .int(Int32.min) }
            if d >= 2147483648 || d <= -2147483649 { return .int(Int32.min) }
            return .int(Int32(d.rounded(.towardZero)))
        case ("double", .int(let n)): return .double(Double(n))
        case ("double", .char(let c)): return .double(Double(c))
        case ("double", .double): return v
        case ("char", .char): return v
        case ("char", .int(let n)): return .char(UInt16(truncatingIfNeeded: n))
        case ("char", .double(let d)): return .char(UInt16(truncatingIfNeeded: Int(d.rounded(.towardZero))))
        case ("string", .string), ("string", .null): return v
        case ("bool", .bool): return v
        default: throw rt("אי אפשר להמיר \(v.typeName) ל-\(t.name) עם (\(t.name))", line)
        }
    }

    func valuesEqual(_ l: Value, _ r: Value, _ line: Int) throws -> Bool {
        switch (l, r) {
        case (.int(let a), .int(let b)): return a == b
        case (.bool(let a), .bool(let b)): return a == b
        case (.string(let a), .string(let b)): return a == b
        case (.char(let a), .char(let b)): return a == b
        case (.null, .null): return true
        case (.string, .null), (.null, .string), (.array, .null), (.null, .array): return false
        case (.array(let a), .array(let b)): return a === b
        case (.random(let a), .random(let b)): return a === b
        case (.random, .null), (.null, .random): return false
        case (.object(let a), .object(let b)): return a === b
        case (.object, .null), (.null, .object): return false
        default:
            if let a = dbl(l), let b = dbl(r) { return a == b }
            throw rt("אי אפשר להשוות בין \(l.typeName) ל-\(r.typeName)", line)
        }
    }

    func binary(_ op: String, _ l: Value, _ r: Value, _ line: Int) throws -> Value {
        switch op {
        case "==": return .bool(try valuesEqual(l, r, line))
        case "!=": return .bool(!(try valuesEqual(l, r, line)))
        case "+":
            if case .string = l { return .string(try str(l, line) + str(r, line)) }
            if case .string = r { return .string(try str(l, line) + str(r, line)) }
            return try arith(op, l, r, line)
        case "-", "*", "/", "%":
            return try arith(op, l, r, line)
        case "<", ">", "<=", ">=":
            if let a = intLike(l), let b = intLike(r) {
                switch op {
                case "<": return .bool(a < b)
                case ">": return .bool(a > b)
                case "<=": return .bool(a <= b)
                default: return .bool(a >= b)
                }
            }
            if let a = dbl(l), let b = dbl(r) {
                switch op {
                case "<": return .bool(a < b)
                case ">": return .bool(a > b)
                case "<=": return .bool(a <= b)
                default: return .bool(a >= b)
                }
            }
            throw rt("אי אפשר להשתמש ב-'\(op)' בין \(l.typeName) ל-\(r.typeName)", line)
        default:
            throw rt("האופרטור '\(op)' לא נתמך", line)
        }
    }

    func arith(_ op: String, _ l: Value, _ r: Value, _ line: Int) throws -> Value {
        if let a = intLike(l), let b = intLike(r) {
            switch op {
            case "+": return .int(a &+ b)
            case "-": return .int(a &- b)
            case "*": return .int(a &* b)
            case "/":
                if b == 0 { throw rt("חילוק באפס! אי אפשר לחלק מספר שלם ב-0 (DivideByZeroException)", line) }
                if a == Int32.min && b == -1 { return .int(Int32.min) }
                return .int(a / b)
            default:
                if b == 0 { throw rt("שארית חלוקה באפס! אי אפשר לעשות % עם 0 (DivideByZeroException)", line) }
                if b == -1 { return .int(0) }
                return .int(a % b)
            }
        }
        if let a = dbl(l), let b = dbl(r) {
            switch op {
            case "+": return .double(a + b)
            case "-": return .double(a - b)
            case "*": return .double(a * b)
            case "/": return .double(a / b)
            default: return .double(a.truncatingRemainder(dividingBy: b))
            }
        }
        throw rt("אי אפשר להשתמש ב-'\(op)' בין \(l.typeName) ל-\(r.typeName)", line)
    }

    // MARK: Member access and calls

    func evalMember(_ obj: Expr, _ name: String, _ f: Frame, _ line: Int) throws -> Value {
        if case .name(let cn) = obj.kind, isStaticName(cn, f) {
            switch (cn, name) {
            case ("Math", "PI"): return .double(Double.pi)
            case ("Math", "E"): return .double(M_E)
            case ("Random", "Shared"): return .random(Interpreter.sharedRandom)
            case ("int", "MaxValue"): return .int(Int32.max)
            case ("int", "MinValue"): return .int(Int32.min)
            case ("double", "MaxValue"): return .double(Double.greatestFiniteMagnitude)
            case ("double", "MinValue"): return .double(-Double.greatestFiniteMagnitude)
            default:
                if program.classes[cn] != nil {
                    return try readLV(try staticMemberLV(cn, name, f, line), f, line)
                }
                throw rt("ל-\(cn) אין איבר בשם '\(name)'", line)
            }
        }
        let v = try eval(obj, f)
        switch (v, name) {
        case (.array(let a), "Length"): return .int(Int32(a.elems.count))
        case (.string(let s), "Length"): return .int(Int32(s.utf16.count))
        case (.object(let o), _): return try readLV(try objectMemberLV(o, name, f, line), f, line)
        case (.null, _): throw nullRef(name, line)
        default: throw rt("ל-\(v.typeName) אין איבר בשם '\(name)'", line)
        }
    }

    func evalCall(_ callee: Expr, _ argEs: [Expr], _ f: Frame, _ line: Int) throws -> Value {
        switch callee.kind {
        case .name(let n):
            let args = try argEs.map { try eval($0, f) }
            guard let c = f.cls, let ms = c.methods[n] else {
                throw rt("הפונקציה '\(n)' לא הוגדרה", line)
            }
            let m = try pickMethod(n, ms, args, line)
            if !m.isStatic && f.thisObj == nil {
                throw rt("הפונקציה '\(n)' שייכת לאובייקט (אין לה static). צריך ליצור אובייקט כדי לקרוא לה, או להוסיף static", line)
            }
            return try callUser(m, args: args, this: m.isStatic ? nil : f.thisObj, line: line)
        case .member(let obj, let mname):
            if case .name(let cn) = obj.kind, isStaticName(cn, f) {
                let args = try argEs.map { try eval($0, f) }
                if let c = program.classes[cn] {
                    guard let ms = c.methods[mname] else {
                        throw rt("במחלקה \(cn) אין פונקציה בשם '\(mname)'", line)
                    }
                    let m = try pickMethod(mname, ms, args, line)
                    if !m.isStatic {
                        throw rt("'\(cn).\(mname)' אינה static. צריך ליצור אובייקט (new \(cn)(...)) ולקרוא לה דרכו", line)
                    }
                    if !canAccess(m.isPrivate, owner: cn, f) { throw privateError(mname, cn, line) }
                    return try callUser(m, args: args, this: nil, line: line)
                }
                return try callStatic(cn, mname, args, line)
            }
            let target = try eval(obj, f)
            let args = try argEs.map { try eval($0, f) }
            if case .object(let o) = target {
                guard let ms = o.cls.methods[mname] else {
                    if mname == "ToString", args.isEmpty { return .string(try str(target, line)) }
                    throw rt("למחלקה \(o.cls.name) אין פונקציה בשם '\(mname)'", line)
                }
                let m = try pickMethod(mname, ms, args, line)
                if !canAccess(m.isPrivate, owner: o.cls.name, f) { throw privateError(mname, o.cls.name, line) }
                if m.isStatic {
                    throw rt("'\(mname)' היא פונקציה static, ולכן קוראים לה דרך שם המחלקה: \(o.cls.name).\(mname)(...)", line)
                }
                return try callUser(m, args: args, this: o, line: line)
            }
            return try callInstance(target, mname, args, line)
        default:
            throw rt("אי אפשר לקרוא לביטוי הזה כאל פונקציה", line)
        }
    }
}
