import Foundation

// MARK: - Errors

public struct CSError: Error {
    public enum Kind { case syntax, runtime, stopped }
    public let kind: Kind
    public let message: String
    public let line: Int
    public init(kind: Kind, message: String, line: Int) {
        self.kind = kind; self.message = message; self.line = line
    }
}

// MARK: - Language (the editor language; programs always run as C#)

public enum Language: String {
    case csharp, java
}

// MARK: - Types and values

public struct TypeRef: Equatable {
    var name: String
    var rank: Int          // 0 = scalar, 1 = T[], 2 = T[,]
    var isArray: Bool { rank > 0 }
    var element: TypeRef { TypeRef(name: name, rank: 0) }
    var description: String { name + (rank == 0 ? "" : rank == 1 ? "[]" : "[,]") }
}

final class ArrayObj {
    var elems: [Value]
    let base: String
    let dims: [Int]
    init(base: String, dims: [Int], elems: [Value]) {
        self.base = base; self.dims = dims; self.elems = elems
    }
    var rank: Int { dims.count }
}

/// A System.Random object (splitmix64 generator).
final class RandomObj {
    var state: UInt64
    init(seed: Int32?) {
        if let s = seed { state = UInt64(bitPattern: Int64(s)) &* 0x9E37_79B9_7F4A_7C15 &+ 0x1234_5678 }
        else { state = UInt64.random(in: 0...UInt64.max) }
    }
    func next64() -> UInt64 {
        state = state &+ 0x9E37_79B9_7F4A_7C15
        var z = state
        z = (z ^ (z >> 30)) &* 0xBF58_476D_1CE4_E5B9
        z = (z ^ (z >> 27)) &* 0x94D0_49BB_1331_11EB
        return z ^ (z >> 31)
    }
    /// Integer in [lo, hi)
    func next(_ lo: Int32, _ hi: Int32) -> Int32 {
        let range = UInt64(Int64(hi) - Int64(lo))
        if range == 0 { return lo }
        return Int32(Int64(lo) + Int64(next64() % range))
    }
    func nextDouble() -> Double { Double(next64() >> 11) / Double(1 << 53) }
}

enum Value {
    case int(Int32)
    case double(Double)
    case bool(Bool)
    case char(UInt16)
    case string(String)
    case array(ArrayObj)
    case random(RandomObj)
    case object(ObjectRef)
    case null
    case unassigned
    case void

    var typeName: String {
        switch self {
        case .int: return "int"
        case .double: return "double"
        case .bool: return "bool"
        case .char: return "char"
        case .string: return "string"
        case .array(let a): return TypeRef(name: a.base, rank: a.rank).description
        case .random: return "Random"
        case .object(let o): return o.cls.name
        case .null: return "null"
        case .unassigned: return "unassigned"
        case .void: return "void"
        }
    }
}

// MARK: - AST

enum InterpPiece {
    case text(String)
    case expr(Expr, String?, Int?)   // expression, format, alignment
}

final class Expr {
    let kind: ExprKind
    let line: Int
    init(_ k: ExprKind, _ l: Int) { kind = k; line = l }
}

enum ExprKind {
    case lit(Value)
    case interp([InterpPiece])
    case name(String)
    case unary(String, Expr)
    case binary(String, Expr, Expr)
    case ternary(Expr, Expr, Expr)
    case assign(String, Expr, Expr)
    case incdec(Expr, Int, Bool)          // target, delta, isPrefix
    case call(Expr, [Expr])
    case member(Expr, String)
    case index(Expr, [Expr])
    case newArray(String, [Expr])         // base type, sizes
    case arrayLit(String, Int, [Expr])    // base type, rank, items
    case cast(TypeRef, Expr)
    case newObject(String, [Expr])        // new Random(...) / new Student(...)
    case this
}

struct Declarator {
    let name: String
    let initExpr: Expr?
}

struct SwitchSection {
    let labels: [Expr?]      // nil = default
    let body: [Stmt]
}

final class Stmt {
    let kind: StmtKind
    let line: Int
    init(_ k: StmtKind, _ l: Int) { kind = k; line = l }
}

enum StmtKind {
    case varDecl(TypeRef, Bool, [Declarator])
    case expr(Expr)
    case block([Stmt])
    case ifS(Expr, Stmt, Stmt?)
    case whileS(Expr, Stmt)
    case doWhile(Stmt, Expr)
    case forS([Stmt], Expr?, [Expr], Stmt)
    case foreachS(TypeRef, String, Expr, Stmt)
    case switchS(Expr, [SwitchSection])
    case breakS
    case continueS
    case returnS(Expr?)
    case empty
}

struct Param {
    let type: TypeRef
    let name: String
}

final class MethodDecl {
    let name: String
    let params: [Param]
    let ret: TypeRef
    let body: [Stmt]
    let line: Int
    let isStatic: Bool
    let isPrivate: Bool
    let owner: String
    var chainArgs: [Expr]? = nil          // constructor: ": this(args)"
    var endLine = 0                       // line of the closing brace (for the debugger)
    init(name: String, params: [Param], ret: TypeRef, body: [Stmt], line: Int, isStatic: Bool, isPrivate: Bool, owner: String) {
        self.name = name; self.params = params; self.ret = ret; self.body = body; self.line = line
        self.isStatic = isStatic; self.isPrivate = isPrivate; self.owner = owner
    }
}

struct FieldDecl {
    let type: TypeRef
    let name: String
    let initExpr: Expr?
    let isConst: Bool
    let isStatic: Bool
    let isPrivate: Bool
    let line: Int
}

final class PropertyDecl {
    let name: String
    let type: TypeRef
    let owner: String
    let isStatic: Bool
    let isPrivate: Bool
    var hasGet = false
    var hasSet = false
    var getPrivate = false
    var setPrivate = false
    var isAuto = true
    var getter: [Stmt]? = nil
    var setter: [Stmt]? = nil
    var initExpr: Expr? = nil
    let line: Int
    init(name: String, type: TypeRef, owner: String, isStatic: Bool, isPrivate: Bool, line: Int) {
        self.name = name; self.type = type; self.owner = owner
        self.isStatic = isStatic; self.isPrivate = isPrivate; self.line = line
    }
}

final class ClassDecl {
    let name: String
    var fields: [FieldDecl] = []
    var methods: [String: [MethodDecl]] = [:]
    var ctors: [MethodDecl] = []
    var props: [String: PropertyDecl] = [:]
    var propList: [PropertyDecl] = []
    init(name: String) { self.name = name }
}

final class ObjectRef {
    let cls: ClassDecl
    var fields: [String: VarBox] = [:]
    init(cls: ClassDecl) { self.cls = cls }
}

public final class Program {
    var classes: [String: ClassDecl] = [:]
    var classOrder: [String] = []
}

// MARK: - IO

public protocol ConsoleIO: AnyObject {
    func write(_ s: String)
    func readLine() -> String?
    func clear()
}
