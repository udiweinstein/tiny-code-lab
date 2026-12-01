import Foundation

public func parseProgram(_ source: String) throws -> Program {
    var lexer = Lexer(source)
    let toks = try lexer.tokenize()
    var names = Set<String>()
    for (i, t) in toks.enumerated() where t.tok == .kw("class") && i + 1 < toks.count {
        if case .ident(let n) = toks[i + 1].tok { names.insert(n) }
    }
    return try Parser(toks, classNames: names).parseProgram()
}

final class Parser {
    var toks: [Token]
    var p = 0

    static let typeKeywords: Set<String> = ["int", "double", "char", "string", "bool", "var", "void"]
    static let castTypes: Set<String> = ["int", "double", "char", "string", "bool"]
    static let knownTypes: Set<String> = ["int", "double", "char", "string", "bool", "var", "void", "Random"]

    let classNames: Set<String>

    init(_ t: [Token], classNames: Set<String> = []) { toks = t; self.classNames = classNames }

    var cur: Token { toks[p] }
    func peekTok(_ n: Int = 1) -> Tok { toks[min(p + n, toks.count - 1)].tok }
    var prevLine: Int { p > 0 ? toks[p - 1].line : cur.line }

    @discardableResult
    func advance() -> Token { let t = toks[p]; if p < toks.count - 1 { p += 1 }; return t }

    func syntax(_ m: String, _ line: Int? = nil) -> CSError {
        CSError(kind: .syntax, message: m, line: line ?? cur.line)
    }
    func isOp(_ s: String) -> Bool { if case .op(let o) = cur.tok, o == s { return true }; return false }
    func isKw(_ s: String) -> Bool { if case .kw(let k) = cur.tok, k == s { return true }; return false }
    func accept(_ s: String) -> Bool { if isOp(s) { advance(); return true }; return false }
    func acceptKw(_ s: String) -> Bool { if isKw(s) { advance(); return true }; return false }

    func expectOp(_ s: String) throws {
        if isOp(s) { advance(); return }
        if s == ";" {
            throw syntax("חסר ';' בסוף השורה (נמצא במקומו \(tokDescription(cur.tok)))", prevLine)
        }
        throw syntax("חסר '\(s)' (נמצא במקומו \(tokDescription(cur.tok)))")
    }
    func expectKw(_ s: String) throws {
        if isKw(s) { advance(); return }
        throw syntax("ציפיתי ל-'\(s)' אבל מצאתי \(tokDescription(cur.tok))")
    }
    func expectIdent(_ what: String) throws -> String {
        if case .ident(let n) = cur.tok { advance(); return n }
        throw syntax("ציפיתי ל\(what) אבל מצאתי \(tokDescription(cur.tok))")
    }

    // MARK: Program

    func parseProgram() throws -> Program {
        let prog = Program()
        while isKw("using") {
            while !isOp(";") && cur.tok != .eof { advance() }
            try expectOp(";")
        }
        while cur.tok != .eof {
            try parseClass(prog)
        }
        if prog.classes.isEmpty {
            throw syntax("הקוד חייב להיות בתוך class, למשל: class Program { ... }", 1)
        }
        let hasMain = prog.classes.values.contains { $0.methods["Main"]?.contains { $0.isStatic } == true }
        guard hasMain else {
            throw syntax("לא נמצאה הפונקציה  static void Main()  — כאן התוכנית מתחילה", 1)
        }
        return prog
    }

    static let unsupportedModifiers: [String: String] = [
        "virtual": "ירושה (virtual)", "abstract": "מחלקות מופשטות (abstract)", "sealed": "sealed",
        "base": "ירושה (base)", "interface": "ממשקים (interface)", "struct": "struct", "enum": "enum",
    ]

    func skipModifiers() throws -> Set<String> {
        var mods: Set<String> = []
        while case .kw(let k) = cur.tok {
            if ["public", "private", "protected", "internal", "static", "const", "readonly", "override"].contains(k) {
                mods.insert(k); advance()
            } else if let what = Parser.unsupportedModifiers[k] {
                throw syntax("\(what) עדיין לא נתמך בסביבה הזאת")
            } else { break }
        }
        return mods
    }

    func parseClass(_ prog: Program) throws {
        _ = try skipModifiers()
        guard isKw("class") else {
            throw syntax("ציפיתי להגדרת class אבל מצאתי \(tokDescription(cur.tok)). כל הקוד צריך להיות בתוך class")
        }
        advance()
        let nameLine = cur.line
        let cname = try expectIdent("שם של מחלקה")
        if prog.classes[cname] != nil { throw syntax("המחלקה '\(cname)' הוגדרה פעמיים", nameLine) }
        if isOp(":") { throw syntax("ירושה (class \(cname) : ...) עדיין לא נתמכת בסביבה הזאת") }
        let cls = ClassDecl(name: cname)
        prog.classes[cname] = cls
        prog.classOrder.append(cname)
        try expectOp("{")
        while !isOp("}") {
            if cur.tok == .eof { throw syntax("חסר '}' בסוף המחלקה '\(cname)'") }
            try parseMember(cls)
        }
        try expectOp("}")
    }

    func parseParams() throws -> [Param] {
        try expectOp("(")
        var params: [Param] = []
        if !isOp(")") {
            repeat {
                let t = try parseType()
                try checkType(t, cur.line, allowVoid: false)
                let pn = try expectIdent("שם של פרמטר")
                params.append(Param(type: t, name: pn))
            } while accept(",")
        }
        try expectOp(")")
        return params
    }

    func parseMember(_ cls: ClassDecl) throws {
        let line = cur.line
        let mods = try skipModifiers()
        let isStatic = mods.contains("static")
        let isConst = mods.contains("const")
        let isPrivate = !(mods.contains("public") || mods.contains("internal"))

        // constructor: ClassName(...)
        if case .ident(let n) = cur.tok, n == cls.name, peekTok() == .op("(") {
            advance()
            let params = try parseParams()
            if isStatic { throw syntax("בנאי לא יכול להיות static", line) }
            var chain: [Expr]? = nil
            if accept(":") {
                if isKw("base") { throw syntax("ירושה (base) עדיין לא נתמכת בסביבה הזאת") }
                try expectKw("this")
                try expectOp("(")
                var args: [Expr] = []
                if !isOp(")") { repeat { args.append(try parseExpr()) } while accept(",") }
                try expectOp(")")
                chain = args
            }
            guard isOp("{") else { throw syntax("חסר '{' בתחילת גוף הבנאי") }
            let body = try parseBlockBody()
            let ctorEnd = prevLine
            let ctor = MethodDecl(name: ".ctor", params: params, ret: TypeRef(name: "void", rank: 0), body: body,
                                  line: line, isStatic: false, isPrivate: isPrivate, owner: cls.name)
            ctor.chainArgs = chain
            ctor.endLine = ctorEnd
            cls.ctors.append(ctor)
            return
        }

        let type = try parseType()
        let nameLine = cur.line
        guard case .ident(let name) = cur.tok else {
            if isOp("(") {
                throw syntax("לפונקציה חסר טיפוס מוחזר (למשל void). אם זה בנאי, השם שלו חייב להיות בדיוק כמו שם המחלקה '\(cls.name)'", line)
            }
            throw syntax("ציפיתי לשם אחרי הטיפוס אבל מצאתי \(tokDescription(cur.tok))")
        }
        advance()

        // method
        if isOp("(") {
            let params = try parseParams()
            try checkType(type, line, allowVoid: true)
            if mods.contains("override") && name != "ToString" {
                throw syntax("override נתמך כרגע רק עבור ToString() (ירושה עדיין לא נתמכת)", nameLine)
            }
            var body: [Stmt]
            var endLine = 0
            if isOp("=>") {
                advance()
                let e = try parseExpr()
                try expectOp(";")
                let isVoid = type.name == "void" && type.rank == 0
                body = [Stmt(isVoid ? .expr(e) : .returnS(e), e.line)]
                endLine = e.line
            } else {
                guard isOp("{") else { throw syntax("חסר '{' בתחילת גוף הפונקציה '\(name)'") }
                body = try parseBlockBody()
                endLine = prevLine
            }
            if name == "Main" && !isStatic { throw syntax("הפונקציה Main חייבת להיות static", nameLine) }
            let md = MethodDecl(name: name, params: params, ret: type, body: body,
                                line: nameLine, isStatic: isStatic, isPrivate: isPrivate, owner: cls.name)
            md.endLine = endLine
            cls.methods[name, default: []].append(md)
            return
        }

        // property
        if isOp("{") || isOp("=>") {
            try checkType(type, line, allowVoid: false)
            if type.name == "var" { throw syntax("var אפשרי רק בתוך פונקציה", nameLine) }
            let prop = PropertyDecl(name: name, type: type, owner: cls.name, isStatic: isStatic, isPrivate: isPrivate, line: nameLine)
            if accept("=>") {
                let e = try parseExpr()
                try expectOp(";")
                prop.hasGet = true; prop.isAuto = false
                prop.getter = [Stmt(.returnS(e), e.line)]
            } else {
                try parsePropertyAccessors(prop)
                if accept("=") {
                    guard prop.isAuto else { throw syntax("ערך התחלתי אפשרי רק לתכונה אוטומטית { get; set; }", nameLine) }
                    prop.initExpr = try parseExpr()
                    try expectOp(";")
                }
            }
            if cls.props[name] != nil { throw syntax("התכונה '\(name)' הוגדרה פעמיים", nameLine) }
            cls.props[name] = prop
            cls.propList.append(prop)
            return
        }

        // field(s)
        try checkType(type, line, allowVoid: false)
        if type.name == "var" { throw syntax("var אפשרי רק בתוך פונקציה", nameLine) }
        var curName = name
        var curLine = nameLine
        while true {
            var ini: Expr? = nil
            if accept("=") { ini = try parseInitializer(type) }
            else if isConst { throw syntax("לקבוע (const) חייב להיות ערך התחלתי", curLine) }
            cls.fields.append(FieldDecl(type: type, name: curName, initExpr: ini, isConst: isConst,
                                        isStatic: isStatic || isConst, isPrivate: isPrivate, line: curLine))
            if accept(",") {
                curLine = cur.line
                curName = try expectIdent("שם של משתנה")
                continue
            }
            break
        }
        try expectOp(";")
    }

    func parsePropertyAccessors(_ prop: PropertyDecl) throws {
        try expectOp("{")
        var sawCustom = false
        var sawAuto = false
        while !isOp("}") {
            var accessorPrivate = false
            if case .kw(let k) = cur.tok, ["private", "protected", "public", "internal"].contains(k) {
                accessorPrivate = (k == "private" || k == "protected")
                advance()
            }
            guard case .ident(let acc) = cur.tok, acc == "get" || acc == "set" else {
                throw syntax("בתוך { } של תכונה ציפיתי ל-get או set אבל מצאתי \(tokDescription(cur.tok))")
            }
            advance()
            var body: [Stmt]? = nil
            if accept(";") {
                sawAuto = true
            } else if isOp("{") {
                body = try parseBlockBody()
                sawCustom = true
            } else if isOp("=>") {
                advance()
                let e = try parseExpr()
                try expectOp(";")
                body = [Stmt(acc == "get" ? .returnS(e) : .expr(e), e.line)]
                sawCustom = true
            } else {
                throw syntax("אחרי '\(acc)' ציפיתי ל-';' או לגוף בתוך { }")
            }
            if acc == "get" { prop.hasGet = true; prop.getPrivate = accessorPrivate; prop.getter = body }
            else { prop.hasSet = true; prop.setPrivate = accessorPrivate; prop.setter = body }
        }
        try expectOp("}")
        if sawCustom && sawAuto { throw syntax("אי אפשר לערבב get; אוטומטי עם set מותאם (או להפך) באותה תכונה", prop.line) }
        prop.isAuto = !sawCustom
        if !prop.hasGet && !prop.hasSet { throw syntax("לתכונה '\(prop.name)' חייב להיות get או set", prop.line) }
    }

    func checkType(_ t: TypeRef, _ line: Int, allowVoid: Bool) throws {
        if t.name == "void" && !allowVoid { throw syntax("'void' אינו טיפוס של משתנה", line) }
        if t.name == "void" && t.rank > 0 { throw syntax("מערך של void לא קיים", line) }
        if !Parser.knownTypes.contains(t.name) && !classNames.contains(t.name) {
            let unsupported: Set<String> = ["long", "float", "decimal", "short", "byte", "object", "List", "Dictionary", "uint", "ulong"]
            if unsupported.contains(t.name) {
                throw syntax("הטיפוס '\(t.name)' עדיין לא נתמך בסביבה הזאת", line)
            }
            throw syntax("הטיפוס '\(t.name)' לא מוכר. טיפוסים נתמכים: int, double, char, string, bool, Random והמחלקות שהגדרת", line)
        }
    }

    func parseType() throws -> TypeRef {
        var name: String
        switch cur.tok {
        case .kw(let k) where Parser.typeKeywords.contains(k): name = k
        case .ident(let n): name = n
        default: throw syntax("ציפיתי לטיפוס (למשל int) אבל מצאתי \(tokDescription(cur.tok))")
        }
        advance()
        var rank = 0
        if isOp("["), peekTok() == .op("]") {
            advance(); advance(); rank = 1
        } else if isOp("["), peekTok() == .op(","), peekTok(2) == .op("]") {
            advance(); advance(); advance(); rank = 2
        }
        if rank > 0, isOp("["), peekTok() == .op("]") {
            throw syntax("מערכים מקוננים ([][]) לא נתמכים. השתמש ב-type[,] למטריצה")
        }
        return TypeRef(name: name, rank: rank)
    }

    // MARK: Statements

    func parseBlockBody() throws -> [Stmt] {
        try expectOp("{")
        var out: [Stmt] = []
        while !isOp("}") {
            if cur.tok == .eof { throw syntax("חסר '}' — יש '{' שלא נסגר") }
            out.append(try parseStatement())
        }
        try expectOp("}")
        return out
    }

    func isDeclStart() -> Bool {
        let save = p
        defer { p = save }
        switch cur.tok {
        case .kw(let k) where Parser.typeKeywords.contains(k) && k != "void": break
        case .ident: break
        default: return false
        }
        guard (try? parseType()) != nil else { return false }
        guard case .ident = cur.tok else { return false }
        switch peekTok() {
        case .op("="), .op(";"), .op(","): return true
        case .kw("in"): return true
        default: return false
        }
    }

    func parseInitializer(_ type: TypeRef) throws -> Expr {
        if isOp("{") {
            guard type.rank > 0 else { throw syntax("סוגריים מסולסלים {...} מותרים רק באתחול של מערך") }
            return try parseArrayInit(type.name, type.rank)
        }
        return try parseExpr()
    }

    func parseDeclaration(requireSemicolon: Bool) throws -> Stmt {
        let line = cur.line
        let isConst = acceptKw("const")
        let type = try parseType()
        try checkType(type, line, allowVoid: false)
        var decls: [Declarator] = []
        repeat {
            let nline = cur.line
            let name = try expectIdent("שם של משתנה")
            var ini: Expr? = nil
            if accept("=") { ini = try parseInitializer(type) }
            if ini == nil {
                if isConst { throw syntax("לקבוע (const) חייב להיות ערך התחלתי", nline) }
                if type.name == "var" { throw syntax("למשתנה מסוג var חייב להיות ערך התחלתי, כדי שאדע מה הטיפוס", nline) }
            }
            if type.name == "var", let i = ini, case .arrayLit = i.kind { throw syntax("עם var צריך לכתוב new int[] {...}", nline) }
            decls.append(Declarator(name: name, initExpr: ini))
        } while accept(",")
        if requireSemicolon { try expectOp(";") }
        return Stmt(.varDecl(type, isConst, decls), line)
    }

    func parseStatement() throws -> Stmt {
        let line = cur.line
        if isOp("{") { return Stmt(.block(try parseBlockBody()), line) }
        if accept(";") { return Stmt(.empty, line) }
        if case .kw(let k) = cur.tok {
            switch k {
            case "if":
                advance()
                try expectOp("(")
                let c = try parseExpr()
                try expectOp(")")
                let th = try parseStatement()
                var el: Stmt? = nil
                if acceptKw("else") { el = try parseStatement() }
                return Stmt(.ifS(c, th, el), line)
            case "while":
                advance()
                try expectOp("(")
                let c = try parseExpr()
                try expectOp(")")
                return Stmt(.whileS(c, try parseStatement()), line)
            case "do":
                advance()
                let body = try parseStatement()
                try expectKw("while")
                try expectOp("(")
                let c = try parseExpr()
                try expectOp(")")
                try expectOp(";")
                return Stmt(.doWhile(body, c), line)
            case "for": return try parseFor()
            case "foreach":
                advance()
                try expectOp("(")
                let t = try parseType()
                try checkType(t, line, allowVoid: false)
                let name = try expectIdent("שם של משתנה")
                try expectKw("in")
                let coll = try parseExpr()
                try expectOp(")")
                return Stmt(.foreachS(t, name, coll, try parseStatement()), line)
            case "switch": return try parseSwitch()
            case "break": advance(); try expectOp(";"); return Stmt(.breakS, line)
            case "continue": advance(); try expectOp(";"); return Stmt(.continueS, line)
            case "return":
                advance()
                if accept(";") { return Stmt(.returnS(nil), line) }
                let e = try parseExpr()
                try expectOp(";")
                return Stmt(.returnS(e), line)
            case "const": return try parseDeclaration(requireSemicolon: true)
            case "else": throw syntax("'else' בלי 'if' לפניו")
            case "case", "default": throw syntax("'\(k)' מותר רק בתוך switch")
            default: break
            }
        }
        if isDeclStart() { return try parseDeclaration(requireSemicolon: true) }
        let e = try parseExpr()
        try checkExprStatement(e)
        try expectOp(";")
        return Stmt(.expr(e), line)
    }

    func checkExprStatement(_ e: Expr) throws {
        switch e.kind {
        case .assign, .incdec, .call: return
        default: throw syntax("זו לא פקודה תקינה. ביטוי כמו זה לא עושה כלום (אולי חסר '=' או קריאה לפונקציה?)", e.line)
        }
    }

    func parseFor() throws -> Stmt {
        let line = cur.line
        advance()
        try expectOp("(")
        var inits: [Stmt] = []
        if !isOp(";") {
            if isDeclStart() {
                inits.append(try parseDeclaration(requireSemicolon: false))
            } else {
                repeat {
                    let e = try parseExpr()
                    try checkExprStatement(e)
                    inits.append(Stmt(.expr(e), e.line))
                } while accept(",")
            }
        }
        try expectOp(";")
        var cond: Expr? = nil
        if !isOp(";") { cond = try parseExpr() }
        try expectOp(";")
        var updates: [Expr] = []
        if !isOp(")") {
            repeat {
                let e = try parseExpr()
                try checkExprStatement(e)
                updates.append(e)
            } while accept(",")
        }
        try expectOp(")")
        let body = try parseStatement()
        return Stmt(.forS(inits, cond, updates, body), line)
    }

    func terminates(_ s: Stmt) -> Bool {
        switch s.kind {
        case .breakS, .returnS, .continueS: return true
        case .block(let b): return b.last.map(terminates) ?? false
        default: return false
        }
    }

    func parseSwitch() throws -> Stmt {
        let line = cur.line
        advance()
        try expectOp("(")
        let subject = try parseExpr()
        try expectOp(")")
        try expectOp("{")
        var sections: [SwitchSection] = []
        while !isOp("}") {
            var labels: [Expr?] = []
            while true {
                if acceptKw("case") {
                    labels.append(try parseTernary())
                    try expectOp(":")
                } else if acceptKw("default") {
                    labels.append(nil)
                    try expectOp(":")
                } else { break }
            }
            if labels.isEmpty { throw syntax("בתוך switch צריך לכתוב case או default, ולא \(tokDescription(cur.tok))") }
            var body: [Stmt] = []
            while !isOp("}") && !isKw("case") && !isKw("default") {
                if cur.tok == .eof { throw syntax("חסר '}' בסוף ה-switch") }
                body.append(try parseStatement())
            }
            if let last = body.last, !terminates(last) {
                throw syntax("חסר break בסוף ה-case. ב-C# אי אפשר 'ליפול' ל-case הבא", last.line)
            }
            if body.isEmpty && (isOp("}")) {
                throw syntax("חסר break (או return) בסוף ה-case האחרון", prevLine)
            }
            sections.append(SwitchSection(labels: labels, body: body))
        }
        try expectOp("}")
        return Stmt(.switchS(subject, sections), line)
    }

    // MARK: Expressions

    func parseExpr() throws -> Expr { try parseAssignment() }

    func parseAssignment() throws -> Expr {
        let lhs = try parseTernary()
        if case .op(let o) = cur.tok, ["=", "+=", "-=", "*=", "/=", "%="].contains(o) {
            let line = cur.line
            switch lhs.kind {
            case .name, .index, .member: break
            default: throw syntax("אפשר לתת ערך (=) רק למשתנה או לאיבר של מערך", line)
            }
            advance()
            let rhs = try parseAssignment()
            return Expr(.assign(o, lhs, rhs), line)
        }
        return lhs
    }

    func parseTernary() throws -> Expr {
        let c = try parseBinary(0)
        if isOp("?") {
            let line = cur.line
            advance()
            let a = try parseExpr()
            try expectOp(":")
            let b = try parseExpr()
            return Expr(.ternary(c, a, b), line)
        }
        return c
    }

    static let levels: [[String]] = [["||"], ["&&"], ["==", "!="], ["<", ">", "<=", ">="], ["+", "-"], ["*", "/", "%"]]

    func parseBinary(_ level: Int) throws -> Expr {
        if level == Parser.levels.count { return try parseUnary() }
        var l = try parseBinary(level + 1)
        while case .op(let o) = cur.tok, Parser.levels[level].contains(o) {
            let line = cur.line
            advance()
            let r = try parseBinary(level + 1)
            l = Expr(.binary(o, l, r), line)
        }
        return l
    }

    func checkTarget(_ e: Expr) throws {
        switch e.kind {
        case .name, .index, .member: return
        default: throw syntax("++ ו-- אפשר להפעיל רק על משתנה, תכונה או איבר של מערך", e.line)
        }
    }

    func parseUnary() throws -> Expr {
        let line = cur.line
        if case .op(let o) = cur.tok {
            if o == "-" || o == "+" || o == "!" {
                advance()
                if o == "-", case .int(let n) = cur.tok, n == 2147483648 {
                    advance()
                    return Expr(.lit(.int(Int32.min)), line)
                }
                return Expr(.unary(o, try parseUnary()), line)
            }
            if o == "++" || o == "--" {
                advance()
                let t = try parseUnary()
                try checkTarget(t)
                return Expr(.incdec(t, o == "++" ? 1 : -1, true), line)
            }
            if o == "(", case .kw(let k) = peekTok(1), Parser.castTypes.contains(k), peekTok(2) == .op(")") {
                advance(); advance(); advance()
                let operand = try parseUnary()
                return Expr(.cast(TypeRef(name: k, rank: 0), operand), line)
            }
        }
        return try parsePostfix()
    }

    func parsePostfix() throws -> Expr {
        var e = try parsePrimary()
        while true {
            let line = cur.line
            if isOp(".") {
                advance()
                guard case .ident(let n) = cur.tok else {
                    throw syntax("אחרי '.' ציפיתי לשם אבל מצאתי \(tokDescription(cur.tok))")
                }
                advance()
                e = Expr(.member(e, n), line)
            } else if isOp("(") {
                advance()
                var args: [Expr] = []
                if !isOp(")") {
                    repeat { args.append(try parseExpr()) } while accept(",")
                }
                try expectOp(")")
                e = Expr(.call(e, args), line)
            } else if isOp("[") {
                advance()
                var idx: [Expr] = []
                repeat { idx.append(try parseExpr()) } while accept(",")
                try expectOp("]")
                e = Expr(.index(e, idx), line)
            } else if isOp("++") || isOp("--") {
                try checkTarget(e)
                let d = isOp("++") ? 1 : -1
                advance()
                e = Expr(.incdec(e, d, false), line)
            } else {
                break
            }
        }
        return e
    }

    func parsePrimary() throws -> Expr {
        let line = cur.line
        switch cur.tok {
        case .int(let n):
            if n > Int(Int32.max) { throw syntax("המספר \(n) גדול מדי עבור int") }
            advance()
            return Expr(.lit(.int(Int32(n))), line)
        case .double(let d): advance(); return Expr(.lit(.double(d)), line)
        case .string(let s): advance(); return Expr(.lit(.string(s)), line)
        case .char(let c): advance(); return Expr(.lit(.char(c)), line)
        case .interp(let raw):
            advance()
            return Expr(.interp(try buildInterp(raw, line)), line)
        case .kw(let k):
            switch k {
            case "true": advance(); return Expr(.lit(.bool(true)), line)
            case "false": advance(); return Expr(.lit(.bool(false)), line)
            case "null": advance(); return Expr(.lit(.null), line)
            case "new": return try parseNew()
            case "this": advance(); return Expr(.this, line)
            case "int", "double", "string", "char", "bool":
                if peekTok() == .op(".") { advance(); return Expr(.name(k), line) }
                throw syntax("כאן ציפיתי לערך או משתנה, אבל מצאתי את הטיפוס '\(k)'")
            default:
                throw syntax("כאן ציפיתי לביטוי אבל מצאתי \(tokDescription(cur.tok))")
            }
        case .ident(let n):
            advance()
            // System.Console.WriteLine(...) is the same as Console.WriteLine(...)
            if n == "System", isOp("."), case .ident(let next) = peekTok() {
                advance(); advance()
                return Expr(.name(next), line)
            }
            return Expr(.name(n), line)
        case .op("("):
            advance()
            let e = try parseExpr()
            try expectOp(")")
            return e
        default:
            throw syntax("כאן ציפיתי לביטוי (ערך, משתנה או חישוב) אבל מצאתי \(tokDescription(cur.tok))")
        }
    }

    func parseNew() throws -> Expr {
        let line = cur.line
        advance()
        var base: String
        switch cur.tok {
        case .kw(let k) where Parser.castTypes.contains(k): base = k
        case .ident(let n): base = n
        default: throw syntax("אחרי new ציפיתי לשם של טיפוס")
        }
        advance()
        if (base == "Random" || classNames.contains(base)) && isOp("(") {
            advance()
            var args: [Expr] = []
            if !isOp(")") { repeat { args.append(try parseExpr()) } while accept(",") }
            try expectOp(")")
            return Expr(.newObject(base, args), line)
        }
        if (!Parser.knownTypes.contains(base) && !classNames.contains(base)) || base == "var" {
            throw syntax("יצירת אובייקטים מהטיפוס '\(base)' עדיין לא נתמכת", line)
        }
        guard isOp("[") else {
            if base == "Random" || classNames.contains(base) {
                throw syntax("אחרי new \(base) חסרים סוגריים (). כדי ליצור אובייקט כתוב: new \(base)()", line)
            }
            throw syntax("אחרי new \(base) ציפיתי ל-[ (יצירת מערך), למשל new \(base)[5]")
        }
        advance()
        if isOp("]") || isOp(",") {
            var rank = 1
            if accept(",") { rank = 2 }
            try expectOp("]")
            guard isOp("{") else { throw syntax("אחרי new \(base)[] חייב להופיע {ערכים}, או שצריך לכתוב את גודל המערך בתוך [ ]") }
            return try parseArrayInit(base, rank)
        }
        var sizes: [Expr] = []
        repeat { sizes.append(try parseExpr()) } while accept(",")
        try expectOp("]")
        if sizes.count > 2 { throw syntax("מערכים עד שני ממדים נתמכים", line) }
        if isOp("[") { throw syntax("מערכים מקוננים ([][]) לא נתמכים", line) }
        if isOp("{") { return try parseArrayInit(base, sizes.count) }
        return Expr(.newArray(base, sizes), line)
    }

    func parseArrayInit(_ base: String, _ rank: Int) throws -> Expr {
        let line = cur.line
        try expectOp("{")
        var items: [Expr] = []
        while !isOp("}") {
            if rank == 2 {
                guard isOp("{") else { throw syntax("במערך דו-מימדי כל שורה צריכה להיות בתוך { }") }
                items.append(try parseArrayInit(base, 1))
            } else {
                items.append(try parseExpr())
            }
            if !accept(",") { break }
        }
        try expectOp("}")
        return Expr(.arrayLit(base, rank, items), line)
    }

    // MARK: Interpolated strings

    func buildInterp(_ raw: [InterpRaw], _ line: Int) throws -> [InterpPiece] {
        var out: [InterpPiece] = []
        for r in raw {
            switch r {
            case .text(let t): out.append(.text(t))
            case .code(let c):
                let (code, align, fmt) = splitInterp(c)
                var lx = Lexer(code, line: line)
                let ts = try lx.tokenize()
                let sub = Parser(ts, classNames: classNames)
                if sub.cur.tok == .eof { throw syntax("יש {} ריק בתוך מחרוזת", line) }
                let e = try sub.parseExpr()
                if sub.cur.tok != .eof { throw syntax("ביטוי לא תקין בתוך {\(c)}", line) }
                out.append(.expr(e, fmt, align))
            }
        }
        return out
    }

    func splitInterp(_ code: String) -> (String, Int?, String?) {
        let chars = Array(code)
        var depth = 0
        var inStr = false
        var colon: Int? = nil
        for (k, ch) in chars.enumerated() {
            if ch == "\"" { inStr.toggle() }
            if inStr { continue }
            if "([{".contains(ch) { depth += 1 }
            if ")]}".contains(ch) { depth -= 1 }
            if ch == ":" && depth == 0 { colon = k; break }
        }
        var exprPart = chars
        var fmt: String? = nil
        if let c = colon {
            exprPart = Array(chars[0..<c])
            fmt = String(chars[(c + 1)...])
        }
        var align: Int? = nil
        depth = 0
        inStr = false
        for (k, ch) in exprPart.enumerated() {
            if ch == "\"" { inStr.toggle() }
            if inStr { continue }
            if "([{".contains(ch) { depth += 1 }
            if ")]}".contains(ch) { depth -= 1 }
            if ch == "," && depth == 0 {
                align = Int(String(exprPart[(k + 1)...]).trimmingCharacters(in: .whitespaces))
                exprPart = Array(exprPart[0..<k])
                break
            }
        }
        return (String(exprPart), align, fmt)
    }
}
