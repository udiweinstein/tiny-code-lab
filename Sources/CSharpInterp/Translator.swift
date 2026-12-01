import Foundation

// Source-to-source translation between the C# and Java spellings of the teaching subset.
// The interpreter only understands C#; Java code is translated to C# (keeping every line
// where it was, so error line numbers stay correct) before it runs.

public struct TranslationResult {
    public var code: String
    public var warnings: [String]
}

/// `forExecution`: the result is only fed to the interpreter (never shown), so names can stay as written.
public func translateCode(_ source: String, from: Language, to: Language, forExecution: Bool = false) -> TranslationResult {
    if from == to { return TranslationResult(code: source, warnings: []) }
    let t = Translator(source: source, from: from)
    t.forExecution = forExecution
    return from == .csharp ? t.csToJava() : t.javaToCs()
}

// MARK: - Raw tokens (keep whitespace and comments)

struct RTok {
    enum Kind { case ident, number, string, char, interp, op }
    var text: String
    var kind: Kind
    var lead: String
}

func rawTokenize(_ src: String) -> (toks: [RTok], tail: String) {
    let s = Array(src)
    var i = 0
    var toks: [RTok] = []
    var lead = ""
    func idStart(_ c: Character) -> Bool { c == "_" || c.isLetter }
    func idPart(_ c: Character) -> Bool { c == "_" || c.isLetter || c.isNumber }
    let twoOps: Set<String> = ["++", "--", "+=", "-=", "*=", "/=", "%=", "==", "!=", "<=", ">=", "&&", "||", "=>", "->", "::", "<<", ">>"]
    while i < s.count {
        let c = s[i]
        if c == " " || c == "\t" || c == "\n" || c == "\r" { lead.append(c); i += 1; continue }
        if c == "/", i + 1 < s.count, s[i + 1] == "/" {
            while i < s.count, s[i] != "\n" { lead.append(s[i]); i += 1 }
            continue
        }
        if c == "/", i + 1 < s.count, s[i + 1] == "*" {
            lead += "/*"; i += 2
            while i < s.count {
                if s[i] == "*", i + 1 < s.count, s[i + 1] == "/" { lead += "*/"; i += 2; break }
                lead.append(s[i]); i += 1
            }
            continue
        }
        let start = i
        func push(_ kind: RTok.Kind) {
            toks.append(RTok(text: String(s[start..<i]), kind: kind, lead: lead))
            lead = ""
        }
        // strings: "..."  $"..."  @"..."  $@"..."
        var j = i
        var interp = false, verbatim = false
        while j < s.count, s[j] == "$" || s[j] == "@" {
            if s[j] == "$" { interp = true } else { verbatim = true }
            j += 1
        }
        if j < s.count, s[j] == "\"", j - i <= 2, (j > i || true) {
            i = j + 1
            if verbatim {
                while i < s.count {
                    if s[i] == "\"" { if i + 1 < s.count, s[i + 1] == "\"" { i += 2; continue }; i += 1; break }
                    i += 1
                }
            } else if interp {
                while i < s.count, s[i] != "\"" {
                    if s[i] == "\\" { i += 2; continue }
                    if s[i] == "{" {
                        if i + 1 < s.count, s[i + 1] == "{" { i += 2; continue }
                        i += 1
                        while i < s.count, s[i] != "}" {
                            if s[i] == "\"" { i += 1; while i < s.count, s[i] != "\"" { if s[i] == "\\" { i += 1 }; i += 1 } }
                            i += 1
                        }
                    }
                    i += 1
                }
                i += 1
            } else {
                while i < s.count, s[i] != "\"", s[i] != "\n" { if s[i] == "\\" { i += 1 }; i += 1 }
                i += 1
            }
            i = min(i, s.count)
            push(interp ? .interp : .string)
            continue
        }
        if c == "'" {
            i += 1
            while i < s.count, s[i] != "'", s[i] != "\n" { if s[i] == "\\" { i += 1 }; i += 1 }
            i = min(i + 1, s.count)
            push(.char)
            continue
        }
        if c.isNumber, c.isASCII {
            while i < s.count, s[i].isNumber || s[i] == "_" { i += 1 }
            if i + 1 < s.count, s[i] == ".", s[i + 1].isNumber { i += 1; while i < s.count, s[i].isNumber { i += 1 } }
            if i < s.count, s[i] == "e" || s[i] == "E" {
                var k = i + 1
                if k < s.count, s[k] == "+" || s[k] == "-" { k += 1 }
                if k < s.count, s[k].isNumber { i = k; while i < s.count, s[i].isNumber { i += 1 } }
            }
            while i < s.count, "fFdDlLmM".contains(s[i]) { i += 1 }
            push(.number)
            continue
        }
        if idStart(c) {
            while i < s.count, idPart(s[i]) { i += 1 }
            push(.ident)
            continue
        }
        if i + 1 < s.count, twoOps.contains(String(s[i...i + 1])) {
            i += 2
            push(.op)
            continue
        }
        i += 1
        push(.op)
    }
    return (toks, lead)
}

// MARK: - Translator

final class Translator {
    var toks: [RTok]
    var tail: String
    let from: Language
    var warnings: [String] = []
    var lineOf: [Int] = []

    // symbols found in a first pass
    var varType: [String: (name: String, rank: Int)] = [:]
    var methodNames: Set<String> = []
    var methodRet: [String: (name: String, rank: Int)] = [:]
    var classNames: Set<String> = []
    var scannerNames: Set<String> = []

    // output
    var out: [RTok] = []
    var carry = ""
    var forExecution = false
    var forceSpace = false
    var forceNoSpace = false
    var needScanner = false
    var needRandom = false

    init(source: String, from: Language) {
        let r = rawTokenize(source)
        toks = r.toks
        tail = r.tail
        self.from = from
        var ln = 1
        for t in toks { ln += t.lead.filter { $0 == "\n" }.count; lineOf.append(ln) }
        scanSymbols()
    }

    // MARK: helpers

    func txt(_ i: Int) -> String { i >= 0 && i < toks.count ? toks[i].text : "" }
    func isIdent(_ i: Int) -> Bool { i >= 0 && i < toks.count && toks[i].kind == .ident }

    func matchClose(_ i: Int) -> Int {
        let open = txt(i)
        let close = open == "(" ? ")" : open == "[" ? "]" : "}"
        var d = 0
        var k = i
        while k < toks.count {
            if toks[k].kind == .op {
                if toks[k].text == open { d += 1 }
                else if toks[k].text == close { d -= 1; if d == 0 { return k } }
            }
            k += 1
        }
        return toks.count - 1
    }

    /// Splits the argument list that starts at the "(" at `open`; returns ranges (start, endExclusive) and the index of ")".
    func splitArgs(_ open: Int) -> ([(Int, Int)], Int) {
        let close = matchClose(open)
        var args: [(Int, Int)] = []
        if close == open + 1 { return (args, close) }
        var d = 0
        var start = open + 1
        var k = open + 1
        while k < close {
            let t = toks[k]
            if t.kind == .op {
                if "([{".contains(t.text) { d += 1 }
                else if ")]}".contains(t.text) { d -= 1 }
                else if t.text == "," && d == 0 { args.append((start, k)); start = k + 1 }
            }
            k += 1
        }
        args.append((start, close))
        return (args, close)
    }

    func warn(_ i: Int, _ msg: String) {
        let line = i >= 0 && i < lineOf.count ? lineOf[i] : 0
        let w = "שורה \(line): \(msg)"
        if !warnings.contains(w) { warnings.append(w) }
    }

    func carryAdd(_ lead: String) {
        var l = lead
        while let last = l.last, last == " " || last == "\t" { l.removeLast() }
        if l.contains("\n") || l.contains("/") { carry += l }
    }

    func applyCarry(_ lead: String) -> String {
        var l = lead
        if forceSpace { forceSpace = false; if l.isEmpty { l = " " } }
        if forceNoSpace { forceNoSpace = false; if !l.contains("\n") { l = "" } }
        if carry.isEmpty { return l }
        let r = carry + l
        carry = ""
        return r
    }

    func copy(_ i: Int) {
        var t = toks[i]
        t.lead = applyCarry(t.lead)
        out.append(t)
    }

    func drop(_ i: Int) { carryAdd(toks[i].lead) }

    func emit(_ text: String, _ kind: RTok.Kind = .ident, lead: String = "") {
        out.append(RTok(text: text, kind: kind, lead: applyCarry(lead)))
    }

    /// Emits a word with the lead of source token `i` (so spacing stays natural).
    func emitAt(_ i: Int, _ text: String, _ kind: RTok.Kind = .ident) {
        out.append(RTok(text: text, kind: kind, lead: applyCarry(toks[i].lead)))
    }

    func lowerFirst(_ s: String) -> String { s.prefix(1).lowercased() + s.dropFirst() }
    func upperFirst(_ s: String) -> String { s.prefix(1).uppercased() + s.dropFirst() }

    // MARK: symbol scan

    var typeWords: Set<String> {
        from == .csharp ? Set(["int", "double", "char", "string", "bool", "var", "void", "Random"]).union(classNames)
                        : Set(["int", "double", "char", "String", "boolean", "var", "void", "Random", "Scanner"]).union(classNames)
    }

    func normType(_ n: String) -> String {
        switch n { case "String": return "string"; case "boolean": return "bool"; default: return n }
    }

    func scanSymbols() {
        for (i, t) in toks.enumerated() where t.text == "class" && isIdent(i + 1) { classNames.insert(toks[i + 1].text) }
        let tw = typeWords
        let keywordsNotTypes: Set<String> = ["return", "new", "else", "case", "in", "throw"]
        var i = 0
        while i < toks.count {
            let t = toks[i]
            guard t.kind == .ident, tw.contains(t.text), !keywordsNotTypes.contains(t.text), txt(i - 1) != ".", txt(i - 1) != "new" else { i += 1; continue }
            var j = i + 1
            var rank = 0
            if from == .csharp {
                if txt(j) == "[", txt(j + 1) == "]" { rank = 1; j += 2 }
                else if txt(j) == "[", txt(j + 1) == ",", txt(j + 2) == "]" { rank = 2; j += 3 }
            } else {
                if txt(j) == "[", txt(j + 1) == "]" {
                    rank = 1; j += 2
                    if txt(j) == "[", txt(j + 1) == "]" { rank = 2; j += 2 }
                }
            }
            guard isIdent(j), !["in", "new"].contains(txt(j)) else { i += 1; continue }
            let name = toks[j].text
            let follow = txt(j + 1)
            if follow == "(" {
                if !["void", "return"].contains(t.text) || t.text == "void" {
                    methodNames.insert(name)
                    methodRet[name] = (normType(t.text), rank)
                }
            } else if ["=", ";", ",", ")", ":", "in"].contains(follow) {
                var type = normType(t.text)
                var r = rank
                if type == "var", follow == "=" {
                    let k = j + 2
                    if toks.indices.contains(k) {
                        if toks[k].kind == .string || toks[k].kind == .interp { type = "string" }
                        else if txt(k) == "new", isIdent(k + 1) {
                            type = normType(toks[k + 1].text)
                            if txt(k + 2) == "[" {
                                let close = matchClose(k + 2)
                                var dims = 1
                                if from == .csharp {
                                    if toks[(k + 3)..<max(k + 3, close)].contains(where: { $0.text == "," }) || txt(k + 3) == "," { dims = 2 }
                                } else if txt(close + 1) == "[" { dims = 2 }
                                r = dims
                            }
                        }
                    }
                }
                if varType[name] == nil { varType[name] = (type, r) }
                if type == "Scanner" { scannerNames.insert(name) }
            }
            i = j + 1
        }
    }

    // MARK: kinds of expressions

    /// What kind of thing is the expression that ends right before token `dot`? ("string", array, other)
    func ownerKind(beforeDot dot: Int) -> (name: String, rank: Int)? {
        let p = dot - 1
        guard p >= 0 else { return nil }
        let t = toks[p]
        if t.kind == .string || t.kind == .interp { return ("string", 0) }
        if t.kind == .ident { return varType[t.text] }
        if t.text == "]" {
            var d = 0, k = p
            while k >= 0 {
                if toks[k].text == "]" { d += 1 } else if toks[k].text == "[" { d -= 1; if d == 0 { break } }
                k -= 1
            }
            if k > 0, isIdent(k - 1), let v = varType[toks[k - 1].text] {
                if v.rank == 1 { return (v.name, 0) }
                if v.rank == 2 { return (v.name, 1) }
            }
            return nil
        }
        if t.text == ")" {
            var d = 0, k = p
            while k >= 0 {
                if toks[k].text == ")" { d += 1 } else if toks[k].text == "(" { d -= 1; if d == 0 { break } }
                k -= 1
            }
            if k > 0, isIdent(k - 1) {
                let name = toks[k - 1].text
                if let r = methodRet[name], isIdent(k - 1), txt(k - 2) != "." { return r }
                let stringMethods: Set<String> = ["ToUpper", "ToLower", "Trim", "Substring", "ToString", "ReadLine", "Replace",
                                                  "toUpperCase", "toLowerCase", "trim", "substring", "toString", "nextLine", "next", "replace", "valueOf", "format"]
                if stringMethods.contains(name) { return ("string", 0) }
            }
        }
        return nil
    }

    // MARK: output

    func finish(prefix: String = "") -> TranslationResult {
        var s = prefix
        for t in out { s += t.lead + t.text }
        s += carry + tail
        return TranslationResult(code: s, warnings: warnings)
    }

    func isMemberContext(_ stack: [Bool]) -> Bool { stack.last == true }

    static let memberModifiers: Set<String> = ["static", "const", "readonly", "override", "final", "abstract", "virtual", "sealed",
                                               "public", "private", "protected", "internal", "async", "extern"]

    /// True when token i begins a class member (field, method, constructor) that has no access modifier.
    func memberWithoutAccess(_ i: Int) -> Bool {
        guard isIdent(i) else { return false }
        let p = txt(i - 1)
        guard i == 0 || ["{", "}", ";"].contains(p) || (i >= 2 && txt(i - 2) == "@") else { return false }
        var j = i
        while isIdent(j), Translator.memberModifiers.contains(txt(j)) {
            if ["public", "private", "protected", "internal"].contains(txt(j)) { return false }
            j += 1
        }
        return txt(j) != "class" && txt(j) != "using" && isIdent(j)
    }

    /// "[modifiers] Scanner name = new Scanner(...)" starting at token i (a declaration the C# side does not need).
    func isScannerDeclaration(_ i: Int) -> Bool {
        var j = i
        while ["public", "private", "protected", "static", "final"].contains(txt(j)) { j += 1 }
        return txt(j) == "Scanner" && isIdent(j + 1) && txt(j + 2) == "=" && txt(j + 3) == "new" && txt(j + 4) == "Scanner"
    }

    func isSwitchBrace(_ i: Int) -> Bool {
        guard txt(i - 1) == ")" else { return false }
        var d = 0, k = i - 1
        while k >= 0 {
            if toks[k].text == ")" { d += 1 } else if toks[k].text == "(" { d -= 1; if d == 0 { break } }
            k -= 1
        }
        return k > 0 && txt(k - 1) == "switch"
    }

    func isClassBrace(_ i: Int) -> Bool {
        var j = i - 1
        while j >= 0, !["{", "}", ";"].contains(toks[j].text) {
            if toks[j].text == "class" { return true }
            j -= 1
        }
        return false
    }

    func openerIndex(inOut k: Int) -> Int {
        let close = out[k].text
        let open = close == ")" ? "(" : close == "]" ? "[" : "{"
        var d = 0
        var j = k
        while j >= 0 {
            if out[j].kind == .op {
                if out[j].text == close { d += 1 } else if out[j].text == open { d -= 1; if d == 0 { return j } }
            }
            j -= 1
        }
        return 0
    }

    /// Start (index in `out`) of the postfix expression that ends at out[last].
    func receiverStart(_ last: Int) -> Int {
        var k = last
        while k >= 0 {
            if out[k].text == ")" || out[k].text == "]" {
                k = openerIndex(inOut: k)
                k -= 1
                if k < 0 { return 0 }
                if out[k].text == ")" || out[k].text == "]" { continue }
            }
            if k - 2 >= 0, out[k - 1].text == "." { k -= 2; continue }
            return k
        }
        return 0
    }

    // MARK: format strings

    /// C# composite format ("{0} {1:F2}") -> Java printf format. nil when it cannot be converted.
    func csFormatToJava(_ raw: String, newline: Bool) -> String? {
        guard raw.hasPrefix("\""), raw.hasSuffix("\""), raw.count >= 2 else { return nil }
        let body = Array(raw.dropFirst().dropLast())
        var out = ""
        var i = 0
        var nextIndex = 0
        while i < body.count {
            let c = body[i]
            if c == "\\" { out.append(c); if i + 1 < body.count { out.append(body[i + 1]) }; i += 2; continue }
            if c == "%" { out += "%%"; i += 1; continue }
            if c == "{" {
                if i + 1 < body.count, body[i + 1] == "{" { out += "{"; i += 2; continue }
                guard let close = body[i...].firstIndex(of: "}") else { return nil }
                var inner = String(body[(i + 1)..<close])
                var spec: String? = nil
                if let ci = inner.firstIndex(of: ":") { spec = String(inner[inner.index(after: ci)...]); inner = String(inner[..<ci]) }
                var width = ""
                if let ci = inner.firstIndex(of: ",") { width = String(inner[inner.index(after: ci)...]).trimmingCharacters(in: .whitespaces); inner = String(inner[..<ci]) }
                guard let idx = Int(inner.trimmingCharacters(in: .whitespaces)), idx == nextIndex else { return nil }
                nextIndex += 1
                var conv = "s"
                var prec = ""
                var flags = ""
                if let sp = spec, !sp.isEmpty {
                    let k = sp.prefix(1).uppercased()
                    let n = String(sp.dropFirst())
                    switch k {
                    case "F": conv = "f"; prec = "." + (n.isEmpty ? "2" : n)
                    case "N": conv = "f"; prec = "." + (n.isEmpty ? "2" : n); flags = ","
                    case "D": conv = "d"; if let w = Int(n), w > 0 { flags = "0"; width = width.isEmpty ? String(w) : width }
                    default: break
                    }
                }
                var spec2 = "%" + flags
                if width.hasPrefix("-") { spec2 = "%-" + flags + width.dropFirst() } else { spec2 += width }
                out += spec2 + prec + conv
                i = close + 1
                continue
            }
            if c == "}" { if i + 1 < body.count, body[i + 1] == "}" { out += "}"; i += 2; continue } }
            out.append(c)
            i += 1
        }
        if newline { out += "%n" }
        return "\"" + out + "\""
    }

    /// Java printf format -> C# composite format. nil when it cannot be converted.
    func javaFormatToCs(_ raw: String) -> String? {
        guard raw.hasPrefix("\""), raw.hasSuffix("\""), raw.count >= 2 else { return nil }
        let body = Array(raw.dropFirst().dropLast())
        var out = ""
        var i = 0
        var idx = 0
        while i < body.count {
            let c = body[i]
            if c == "\\" { out.append(c); if i + 1 < body.count { out.append(body[i + 1]) }; i += 2; continue }
            if c == "{" { out += "{{"; i += 1; continue }
            if c == "}" { out += "}}"; i += 1; continue }
            if c == "%" {
                var j = i + 1
                var flags = ""
                while j < body.count, "-0+, #".contains(body[j]) { flags.append(body[j]); j += 1 }
                var width = ""
                while j < body.count, body[j].isNumber { width.append(body[j]); j += 1 }
                var prec = ""
                if j < body.count, body[j] == "." { j += 1; while j < body.count, body[j].isNumber { prec.append(body[j]); j += 1 } }
                guard j < body.count else { return nil }
                let conv = body[j]
                i = j + 1
                switch conv {
                case "n": out += "\\n"
                case "%": out += "%"
                case "d", "s", "c", "b", "f":
                    var w = width
                    if flags.contains("-"), !w.isEmpty { w = "-" + w }
                    var spec = ""
                    if conv == "f" { spec = (flags.contains(",") ? "N" : "F") + (prec.isEmpty ? "6" : prec) }
                    else if conv == "d" {
                        if flags.contains(",") { spec = "N0" }
                        else if flags.contains("0"), !width.isEmpty { spec = "D" + width; w = "" }
                    }
                    out += "{\(idx)" + (w.isEmpty ? "" : "," + w) + (spec.isEmpty ? "" : ":" + spec) + "}"
                    idx += 1
                default: return nil
                }
                continue
            }
            out.append(c)
            i += 1
        }
        return "\"" + out + "\""
    }
}

// MARK: - C# -> Java

extension Translator {
    static let csMember: [String: String] = [
        "ToUpper": "toUpperCase", "ToLower": "toLowerCase", "Trim": "trim", "Substring": "substring", "IndexOf": "indexOf",
        "LastIndexOf": "lastIndexOf", "Contains": "contains", "StartsWith": "startsWith", "EndsWith": "endsWith",
        "Replace": "replace", "Equals": "equals", "Split": "split", "ToString": "toString", "Next": "nextInt", "NextDouble": "nextDouble",
    ]
    static let csQualified: [String: String] = [
        "int.Parse": "Integer.parseInt", "double.Parse": "Double.parseDouble", "int.MaxValue": "Integer.MAX_VALUE",
        "int.MinValue": "Integer.MIN_VALUE", "double.MaxValue": "Double.MAX_VALUE", "double.MinValue": "Double.MIN_VALUE",
        "Convert.ToInt32": "Integer.parseInt", "Convert.ToDouble": "Double.parseDouble", "Convert.ToString": "String.valueOf",
        "char.IsDigit": "Character.isDigit", "char.IsLetter": "Character.isLetter", "char.IsUpper": "Character.isUpperCase",
        "char.IsLower": "Character.isLowerCase", "char.IsWhiteSpace": "Character.isWhitespace",
        "char.ToUpper": "Character.toUpperCase", "char.ToLower": "Character.toLowerCase", "string.Join": "String.join",
        "Math.Abs": "Math.abs", "Math.Max": "Math.max", "Math.Min": "Math.min", "Math.Pow": "Math.pow", "Math.Sqrt": "Math.sqrt",
        "Math.Floor": "Math.floor", "Math.Ceiling": "Math.ceil", "Math.Round": "Math.round", "Math.Sign": "Math.signum",
        "Math.Sin": "Math.sin", "Math.Cos": "Math.cos", "Math.Tan": "Math.tan", "Math.Log": "Math.log", "Math.Log10": "Math.log10",
        "Math.Exp": "Math.exp", "Math.Cbrt": "Math.cbrt", "Math.Asin": "Math.asin", "Math.Acos": "Math.acos", "Math.Atan": "Math.atan",
        "Math.Atan2": "Math.atan2", "Math.PI": "Math.PI", "Math.E": "Math.E", "Environment.Exit": "System.exit",
    ]
    static let csWarnQualified: [String: String] = [
        "Math.Clamp": "Math.Clamp אין ל-Java מקבילה פשוטה (בדוק ידנית)", "Math.Truncate": "Math.Truncate אין ל-Java מקבילה פשוטה",
        "Math.Log2": "Math.Log2 אין ל-Java מקבילה פשוטה", "string.IsNullOrEmpty": "string.IsNullOrEmpty: כתוב בדיקה ידנית (s == null || s.isEmpty())",
        "int.TryParse": "int.TryParse אין ל-Java מקבילה", "Console.Clear": "Console.Clear אין ל-Java מקבילה",
        "Console.ReadKey": "Console.ReadKey אין ל-Java מקבילה", "Random.Shared": "Random.Shared אין ל-Java; צור Random עם new Random()",
    ]

    func jsStringFromVerbatim(_ raw: String, _ i: Int) -> String {
        var body = raw
        if body.hasPrefix("$") { body.removeFirst() }
        body.removeFirst(2)         // @"
        body.removeLast()
        if body.contains("\n") { warn(i, "מחרוזת @\"...\" מרובת שורות הומרה בצורה חלקית") }
        let esc = body.replacingOccurrences(of: "\\", with: "\\\\").replacingOccurrences(of: "\"\"", with: "\\\"")
            .replacingOccurrences(of: "\n", with: "\\n")
        return "\"" + esc + "\""
    }

    func convertInterp(_ raw: String, _ i: Int) -> String {
        var s = Array(raw)
        s.removeFirst(2)        // $"
        if !s.isEmpty { s.removeLast() }
        var pieces: [String] = []
        var text = ""
        var k = 0
        func flushText() { if !text.isEmpty { pieces.append("\"" + text + "\""); text = "" } }
        while k < s.count {
            let c = s[k]
            if c == "\\" { text.append(c); if k + 1 < s.count { text.append(s[k + 1]) }; k += 2; continue }
            if c == "{" {
                if k + 1 < s.count, s[k + 1] == "{" { text += "{"; k += 2; continue }
                var code = ""
                k += 1
                while k < s.count, s[k] != "}" {
                    if s[k] == "\"" {
                        code.append(s[k]); k += 1
                        while k < s.count, s[k] != "\"" { if s[k] == "\\" { code.append(s[k]); k += 1 }; code.append(s[k]); k += 1 }
                    }
                    if k < s.count { code.append(s[k]); k += 1 }
                }
                k += 1
                flushText()
                // split ",width" and ":format"
                var depth = 0
                var colon: Int? = nil
                let cc = Array(code)
                for (n, ch) in cc.enumerated() {
                    if "([{".contains(ch) { depth += 1 } else if ")]}".contains(ch) { depth -= 1 }
                    else if ch == ":" && depth == 0 { colon = n; break }
                }
                var exprText = colon.map { String(cc[0..<$0]) } ?? code
                let spec = colon.map { String(cc[($0 + 1)...]) }
                var width = ""
                var d2 = 0
                var ec = Array(exprText)
                for (n, ch) in ec.enumerated() {
                    if "([{".contains(ch) { d2 += 1 } else if ")]}".contains(ch) { d2 -= 1 }
                    else if ch == "," && d2 == 0 { width = String(ec[(n + 1)...]).trimmingCharacters(in: .whitespaces); ec = Array(ec[0..<n]); break }
                }
                exprText = String(ec)
                let inner = fragment(exprText)
                if spec == nil && width.isEmpty {
                    let simple = inner.range(of: "^[A-Za-z_][A-Za-z0-9_.]*$", options: .regularExpression) != nil
                    pieces.append(simple ? inner : "(" + inner + ")")
                } else {
                    var fmt = "%"
                    var conv = "s", prec = "", flags = ""
                    if let sp = spec, !sp.isEmpty {
                        let kd = sp.prefix(1).uppercased(), n = String(sp.dropFirst())
                        if kd == "F" { conv = "f"; prec = "." + (n.isEmpty ? "2" : n) }
                        else if kd == "N" { conv = "f"; prec = "." + (n.isEmpty ? "2" : n); flags = "," }
                        else if kd == "D" { conv = "d"; if let w = Int(n), w > 0 { flags = "0"; width = String(w) } }
                    }
                    fmt += flags + width + prec + conv
                    pieces.append("String.format(\"\(fmt)\", \(inner))")
                }
                continue
            }
            if c == "}" { if k + 1 < s.count, s[k + 1] == "}" { text += "}"; k += 2; continue } }
            text.append(c)
            k += 1
        }
        flushText()
        if pieces.isEmpty { return "\"\"" }
        if !pieces[0].hasPrefix("\"") { pieces.insert("\"\"", at: 0) }
        return pieces.joined(separator: " + ")
    }

    /// Translates a code fragment (an expression from inside an interpolated string).
    func fragment(_ code: String) -> String {
        let sub = Translator(source: code, from: .csharp)
        sub.varType = varType.merging(sub.varType) { a, _ in a }
        sub.methodNames = methodNames.union(sub.methodNames)
        sub.methodRet = methodRet.merging(sub.methodRet) { a, _ in a }
        sub.classNames = classNames
        let r = sub.csToJava(fragment: true)
        if sub.needScanner { needScanner = true }
        if sub.needRandom { needRandom = true }
        warnings.append(contentsOf: r.warnings.filter { !warnings.contains($0) })
        return r.code.trimmingCharacters(in: .whitespacesAndNewlines)
    }

    func csToJava(fragment: Bool = false) -> TranslationResult {
        struct Brace { var isClass: Bool; var outIndex: Int; var usesScanner: Bool }
        var stack: [Brace] = []
        var replaceText: [Int: String] = [:]         // token index -> replacement text
        var commaToBracket = Set<Int>()
        var insertBefore: [Int: [String]] = [:]
        var inToColon = Set<Int>()
        var chainClose: [Int: Bool] = [:]
        var scannerClasses: [Int] = []               // out indices of class "{" that need a Scanner field
        var thisChain: [Int] = []                    // C# ": this(...)" tokens waiting for the "{"
        var pendingChainBrace = false
        var skip = Set<Int>()

        func markScanner() {
            needScanner = true
            if let idx = stack.lastIndex(where: { $0.isClass }) { stack[idx].usesScanner = true }
        }

        var i = 0
        while i < toks.count {
            if skip.contains(i) { drop(i); i += 1; continue }
            let t = toks[i]
            let text = t.text

            if let r = replaceText[i] {
                if r == "; }" { emitAt(i, ";", .op); emit("}", .op, lead: " ") } else { emitAt(i, r, t.kind) }
                i += 1
                continue
            }
            if let ins = insertBefore[i] {
                for (n, w) in ins.enumerated() { emit(w, w == "." || w == "(" || w == ")" ? .op : .ident, lead: n == 0 ? "" : "") }
            }

            if !fragment, stack.last?.isClass == true, memberWithoutAccess(i) {
                emit("private", lead: toks[i].lead)
                toks[i].lead = " "
            }

            // using ...;
            if text == "using", stack.isEmpty, !fragment {
                var j = i
                while j < toks.count, toks[j].text != ";" { drop(j); j += 1 }
                if j < toks.count { drop(j) }
                i = j + 1
                continue
            }
            if text == "namespace" { warn(i, "namespace אין צורך ב-Java (הוסר רק אם תמחק ידנית)") }

            // ---- Console / System
            if text == "Console", txt(i + 1) == ".", isIdent(i + 2) {
                let m = txt(i + 2)
                if m == "WriteLine" || m == "Write" {
                    let nl = m == "WriteLine"
                    let (args, _) = splitArgs(i + 3)
                    var printf = false
                    if args.count >= 2, args[0].1 - args[0].0 == 1, toks[args[0].0].kind == .string, toks[args[0].0].text.contains("{"),
                       let conv = csFormatToJava(toks[args[0].0].text, newline: nl) {
                        replaceText[args[0].0] = conv
                        printf = true
                    } else if args.count >= 2 {
                        warn(i, "Console.\(m) עם כמה ערכים - בדוק את ההמרה")
                    }
                    emitAt(i, "System"); emit(".", .op); emit("out"); emit(".", .op)
                    emit(printf ? "printf" : (nl ? "println" : "print"))
                    i += 3
                    continue
                }
                if m == "ReadLine" {
                    markScanner()
                    emitAt(i, "sc"); emit(".", .op); emit("nextLine")
                    i += 3
                    continue
                }
            }
            // string.Format("{0}..", a, b)  ->  String.format("%s..", a, b)
            if text == "string", txt(i + 1) == ".", txt(i + 2) == "Format", txt(i + 3) == "(" {
                let (args, _) = splitArgs(i + 3)
                if args.count >= 1, args[0].1 - args[0].0 == 1, toks[args[0].0].kind == .string,
                   let conv = csFormatToJava(toks[args[0].0].text, newline: false) {
                    replaceText[args[0].0] = conv
                } else { warn(i, "string.Format - בדוק את ההמרה") }
                emitAt(i, "String"); emit(".", .op); emit("format")
                i += 3
                continue
            }
            // qualified static members
            if t.kind == .ident, txt(i + 1) == ".", isIdent(i + 2), txt(i - 1) != "." {
                let key = text + "." + txt(i + 2)
                if let mapped = Translator.csQualified[key] {
                    let parts = mapped.split(separator: ".").map(String.init)
                    emitAt(i, parts[0]); emit(".", .op); emit(parts[1])
                    i += 3
                    continue
                }
                if let w = Translator.csWarnQualified[key] { warn(i, w) }
            }

            // ---- keywords and types
            switch text {
            case "Program" where t.kind == .ident && classNames.contains("Program") && !classNames.contains("Main") && !fragment:
                emitAt(i, "Main"); i += 1; continue
            case "class" where t.kind == .ident && txt(i + 1) == "Program" && !classNames.contains("Main") && out.last?.text != "public" && !fragment:
                emitAt(i, "public"); emit("class", lead: " "); i += 1; continue
            case "string" where t.kind == .ident && txt(i - 1) != ".": emitAt(i, "String"); i += 1; continue
            case "bool" where t.kind == .ident: emitAt(i, "boolean"); i += 1; continue
            case "readonly": emitAt(i, "final"); i += 1; continue
            case "internal":
                if i + 1 < toks.count, !toks[i + 1].lead.contains("\n") { toks[i + 1].lead = t.lead } else { drop(i) }
                i += 1
                continue
            case "const":
                if stack.last?.isClass == true { emitAt(i, "static"); emit("final", lead: " ") } else { emitAt(i, "final") }
                i += 1
                continue
            case "Random" where t.kind == .ident && txt(i - 1) != ".": needRandom = true
            case "foreach":
                if txt(i + 1) == "(" {
                    let close = matchClose(i + 1)
                    var d = 0, j = i + 2
                    var inIdx: Int? = nil
                    while j < close {
                        if toks[j].kind == .op { if "([{".contains(toks[j].text) { d += 1 } else if ")]}".contains(toks[j].text) { d -= 1 } }
                        if d == 0, toks[j].text == "in", toks[j].kind == .ident { inIdx = j; break }
                        j += 1
                    }
                    if let ii = inIdx {
                        inToColon.insert(ii)
                        if close - ii == 2, isIdent(ii + 1), let v = varType[toks[ii + 1].text], v.name == "string", v.rank == 0 {
                            insertBefore[close] = [".", "toCharArray", "(", ")"]
                        }
                    }
                    emitAt(i, "for")
                    i += 1
                    continue
                }
            case "in" where inToColon.contains(i): emitAt(i, ":", .op); i += 1; continue
            case "override":
                // put @Override on its own line before the modifiers of this member
                var k = out.count
                while k > 0, !["{", "}", ";"].contains(out[k - 1].text) { k -= 1 }
                let indent: String = {
                    guard k < out.count else { return "" }
                    let l = out[k].lead
                    if let r = l.lastIndex(of: "\n") { return String(l[l.index(after: r)...]) }
                    return l
                }()
                let origLead = k < out.count ? out[k].lead : ""
                out.insert(RTok(text: "@Override", kind: .ident, lead: origLead), at: k)
                if k + 1 < out.count { out[k + 1].lead = "\n" + indent }
                drop(i)
                i += 1
                continue
            default: break
            }

            // ---- strings
            if t.kind == .interp { emitAt(i, convertInterp(text, i), .string); i += 1; continue }
            if t.kind == .string, text.hasPrefix("@") { emitAt(i, jsStringFromVerbatim(text, i), .string); i += 1; continue }

            // ---- identifiers after a dot
            if t.kind == .ident, txt(i - 1) == "." {
                if text == "Length" {
                    if let k = ownerKind(beforeDot: i - 1), k.name == "string", k.rank == 0 {
                        emitAt(i, "length"); emit("(", .op); emit(")", .op)
                    } else { emitAt(i, "length") }
                    i += 1
                    continue
                }
                if text == "GetLength", txt(i + 1) == "(", txt(i + 3) == ")" {
                    if txt(i + 2) == "0" { emitAt(i, "length"); i += 4; continue }
                    if txt(i + 2) == "1" {
                        let dotLead = out.last?.text == "." ? out.removeLast().lead : ""
                        emit("[", .op, lead: dotLead); emit("0", .number); emit("]", .op); emit(".", .op); emit("length")
                        i += 4
                        continue
                    }
                }
                if text == "Substring", txt(i + 1) == "(" {
                    let (args, close) = splitArgs(i + 1)
                    if args.count == 2 {
                        func raw(_ r: (Int, Int)) -> [RTok] {
                            (r.0..<r.1).map { var t = toks[$0]; if $0 == r.0 { t.lead = "" } else if t.lead.contains("\n") { t.lead = " " }; return t }
                        }
                        let a = raw(args[0]), b = raw(args[1])
                        emitAt(i, "substring"); emit("(", .op)
                        out.append(contentsOf: a); emit(",", .op)
                        if a.count == 1, a[0].text == "0" {
                            out.append(contentsOf: b.enumerated().map { var t = $0.element; if $0.offset == 0 { t.lead = " " }; return t })
                        } else {
                            out.append(contentsOf: a.enumerated().map { var t = $0.element; if $0.offset == 0 { t.lead = " " }; return t })
                            emit("+", .op, lead: " ")
                            let wrapB = b.count > 1
                            if wrapB { emit("(", .op, lead: " ") }
                            out.append(contentsOf: b.enumerated().map { var t = $0.element; if $0.offset == 0 && !wrapB { t.lead = " " }; return t })
                            if wrapB { emit(")", .op) }
                        }
                        emit(")", .op)
                        i = close + 1
                        continue
                    }
                }
                if let m = Translator.csMember[text] {
                    emitAt(i, m)
                    if text == "ToString", txt(i + 1) == "(", txt(i + 2) == ")" , let k = ownerKind(beforeDot: i - 1), ["int", "double", "char", "bool"].contains(k.name), k.rank == 0 {
                        warn(i, "ב-Java אי אפשר לקרוא ToString על מספר: כתוב String.valueOf(x)")
                    }
                    i += 1
                    continue
                }
                if methodNames.contains(text), varType[text] == nil, text != "Main", text != "ToString" {
                    emitAt(i, lowerFirst(text)); i += 1; continue
                }
            }

            // ---- declarations
            if t.kind == .ident, txt(i - 1) != ".", methodNames.contains(text), varType[text] == nil, txt(i + 1) == "(" {
                if text == "Main", out.last?.text == "void" {
                    // static void Main()  ->  public static void main(String[] args)
                    var k = out.count - 2
                    while k >= 0, ["static", "public", "private", "protected", "final"].contains(out[k].text) { k -= 1 }
                    let runStart = k + 1
                    if let pIdx = out[runStart..<out.count - 1].firstIndex(where: { $0.text == "private" }) {
                        let lead = out[pIdx].lead
                        out.remove(at: pIdx)
                        if pIdx == runStart, runStart < out.count { out[runStart].lead = lead }
                    }
                    if !out[runStart..<out.count - 1].contains(where: { $0.text == "public" }) {
                        let lead = out[runStart].lead
                        out.insert(RTok(text: "public", kind: .ident, lead: lead), at: runStart)
                        out[runStart + 1].lead = " "
                    }
                    emitAt(i, "main")
                    if txt(i + 2) == ")" {
                        emit("(", .op); emit("String"); emit("[", .op); emit("]", .op); emit("args", lead: " "); emit(")", .op)
                        i += 3
                    } else { i += 1 }
                    continue
                }
                if text == "ToString" { emitAt(i, "toString"); i += 1; continue }
                emitAt(i, lowerFirst(text)); i += 1; continue
            }
            if t.kind == .ident, txt(i - 1) != ".", methodNames.contains(text), varType[text] == nil, text != "Main", text != "ToString",
               classNames.contains(text) == false, txt(i + 1) == "(" {
                emitAt(i, lowerFirst(text)); i += 1; continue
            }

            // ---- brackets
            if text == "[" {
                if txt(i + 1) == ",", txt(i + 2) == "]" {          // int[,]  ->  int[][]
                    emitAt(i, "[", .op); emit("]", .op); emit("[", .op); emit("]", .op)
                    i += 3
                    continue
                }
                let close = matchClose(i)
                var d = 0
                var k = i + 1
                while k < close {
                    if toks[k].kind == .op {
                        if "([{".contains(toks[k].text) { d += 1 } else if ")]}".contains(toks[k].text) { d -= 1 }
                        else if toks[k].text == "," && d == 0 { commaToBracket.insert(k) }
                    }
                    k += 1
                }
            }
            if text == ",", commaToBracket.contains(i) {
                emitAt(i, "]", .op); emit("[", .op)
                forceNoSpace = true
                i += 1
                continue
            }

            // ---- braces: classes, properties, constructor chains
            if text == "{" {
                let isCls = isClassBrace(i)
                if !isCls, stack.last?.isClass == true, i > 0, isIdent(i - 1) {
                    // possible property:  Type Name { get; set; }
                    let close = matchClose(i)
                    let inner = toks[(i + 1)..<close].map { $0.text }
                    let accessorWords: Set<String> = ["get", "set", ";", "private", "public", "protected", "internal"]
                    if !inner.isEmpty, inner.allSatisfy({ accessorWords.contains($0) }), inner.contains("get") {
                        for j in i...close { drop(j) }
                        if txt(close + 1) != "=" { emit(";", .op) }
                        i = close + 1
                        continue
                    } else if inner.contains("get") || inner.contains("set") {
                        warn(i, "תכונה עם get/set מותאמים אין ב-Java: כתוב שדה ופונקציות getX()/setX()")
                    }
                }
                copy(i)
                stack.append(Brace(isClass: isCls, outIndex: out.count - 1, usesScanner: false))
                if pendingChainBrace {
                    pendingChainBrace = false
                    let ind: String = {
                        // indentation of the line that holds the constructor header
                        var k = out.count - 2          // out.last is the "{" we just copied
                        while k >= 0 {
                            if let r = out[k].lead.lastIndex(of: "\n") { return String(out[k].lead[out[k].lead.index(after: r)...]) }
                            k -= 1
                        }
                        return ""
                    }()
                    emit("this", lead: "\n" + ind + "    ")
                    for j in thisChain { emit(toks[j].text, toks[j].kind, lead: toks[j].lead.contains("\n") ? " " : toks[j].lead) }
                    emit(";", .op)
                }
                i += 1
                continue
            }
            if text == "}" {
                if let b = stack.popLast(), b.isClass, b.usesScanner { scannerClasses.append(b.outIndex) }
                copy(i)
                i += 1
                continue
            }
            if text == ":", txt(i - 1) == ")", txt(i + 1) == "this", txt(i + 2) == "(" {
                let close = matchClose(i + 2)
                thisChain = Array((i + 2)...close)
                pendingChainBrace = true
                for j in i...close { drop(j) }
                i = close + 1
                continue
            }
            if text == "=>", out.last?.text == ")", stack.last?.isClass == true {
                // expression-bodied method
                var isVoid = false
                let op = openerIndex(inOut: out.count - 1)
                if op >= 2, out[op - 2].text == "void" { isVoid = true }
                var j = i + 1
                var d = 0
                while j < toks.count {
                    if toks[j].kind == .op {
                        if "([{".contains(toks[j].text) { d += 1 } else if ")]}".contains(toks[j].text) { d -= 1 }
                        else if toks[j].text == ";" && d == 0 { break }
                    }
                    j += 1
                }
                emitAt(i, "{", .op)
                if !isVoid { emit("return", lead: " ") }
                // body tokens are copied by the main loop; the ';' that ends it becomes "; }"
                replaceText[j] = "; }"
                i += 1
                continue
            }
            if text == "=>" { warn(i, "ביטוי עם => (lambda או תכונה) אין המרה אוטומטית ל-Java") }

            copy(i)
            i += 1
        }

        // Scanner field for classes that read input
        for idx in scannerClasses.sorted(by: >) {
            let ws = ["static", "Scanner", "sc", "=", "new", "Scanner", "(", "System", ".", "in", ")", ";"]
            var ins: [RTok] = []
            for (n, w) in ws.enumerated() {
                let kind: RTok.Kind = ["=", "(", ".", ")", ";"].contains(w) ? .op : .ident
                let lead = n == 0 ? "\n    " : (["(", ".", ")", ";", "System", "in"].contains(w) ? "" : " ")
                ins.append(RTok(text: w, kind: kind, lead: lead))
            }
            out.insert(contentsOf: ins, at: idx + 1)
        }
        var prefix = ""
        if !fragment {
            if needRandom { prefix += "import java.util.Random;\n" }
            if needScanner { prefix += "import java.util.Scanner;\n" }
            if !prefix.isEmpty { prefix += "\n" }
        }
        // no blank lines at the top of the file
        if !fragment, let first = out.first {
            out[0].lead = String(first.lead.drop(while: { $0 == "\n" || $0 == "\r" || $0 == " " || $0 == "\t" }))
        }
        return finish(prefix: prefix)
    }
}

// MARK: - Java -> C#

extension Translator {
    static let javaMember: [String: String] = [
        "toUpperCase": "ToUpper", "toLowerCase": "ToLower", "trim": "Trim", "substring": "Substring", "indexOf": "IndexOf",
        "contains": "Contains", "startsWith": "StartsWith", "endsWith": "EndsWith", "replace": "Replace",
        "equals": "Equals", "split": "Split", "toString": "ToString", "nextInt": "Next", "nextDouble": "NextDouble",
    ]
    static let javaQualified: [String: String] = [
        "Integer.parseInt": "int.Parse", "Double.parseDouble": "double.Parse", "Integer.MAX_VALUE": "int.MaxValue",
        "Integer.MIN_VALUE": "int.MinValue", "Double.MAX_VALUE": "double.MaxValue", "Double.MIN_VALUE": "double.MinValue",
        "Integer.toString": "Convert.ToString", "Double.toString": "Convert.ToString", "String.valueOf": "Convert.ToString",
        "Character.isDigit": "char.IsDigit", "Character.isLetter": "char.IsLetter", "Character.isUpperCase": "char.IsUpper",
        "Character.isLowerCase": "char.IsLower", "Character.isWhitespace": "char.IsWhiteSpace",
        "Character.toUpperCase": "char.ToUpper", "Character.toLowerCase": "char.ToLower",
        "Math.abs": "Math.Abs", "Math.max": "Math.Max", "Math.min": "Math.Min", "Math.pow": "Math.Pow", "Math.sqrt": "Math.Sqrt",
        "Math.floor": "Math.Floor", "Math.ceil": "Math.Ceiling", "Math.round": "Math.Round", "Math.signum": "Math.Sign",
        "Math.sin": "Math.Sin", "Math.cos": "Math.Cos", "Math.tan": "Math.Tan", "Math.log": "Math.Log", "Math.log10": "Math.Log10",
        "Math.exp": "Math.Exp", "Math.cbrt": "Math.Cbrt", "Math.asin": "Math.Asin", "Math.acos": "Math.Acos", "Math.atan": "Math.Atan",
        "Math.atan2": "Math.Atan2", "Math.PI": "Math.PI", "Math.E": "Math.E",
    ]

    func javaToCs() -> TranslationResult {
        struct Brace { var isClass: Bool; var isSwitch = false }
        var stack: [Brace] = []
        var closeBracket: [Int: String] = [:]          // ")" of charAt(..) -> "]"
        var inColon = Set<Int>()
        var skip = Set<Int>()
        var chainClose: [Int: Bool] = [:]
        var pendingOverride = false

        func isStatementStart(_ k: Int) -> Bool { k == 0 || [";", "{", "}"].contains(txt(k - 1)) }

        var i = 0
        while i < toks.count {
            if skip.contains(i) { drop(i); i += 1; continue }
            let t = toks[i]
            let text = t.text

            if let r = closeBracket[i] { emitAt(i, r, .op); i += 1; continue }

            if stack.last?.isClass == true, memberWithoutAccess(i), !isScannerDeclaration(i) {
                // Java: no modifier = visible to the whole file; C#: use internal
                emit("internal", lead: toks[i].lead)
                toks[i].lead = " "
            }

            // import / package
            if (text == "import" || text == "package"), stack.isEmpty {
                var j = i
                while j < toks.count, toks[j].text != ";" { drop(j); j += 1 }
                if j < toks.count { drop(j) }
                i = j + 1
                continue
            }
            // annotations
            if text == "@", isIdent(i + 1) {
                if txt(i + 1) == "Override" { pendingOverride = true }
                drop(i); drop(i + 1)
                i += 2
                continue
            }
            // Scanner declaration statement: drop it
            if isStatementStart(i), t.kind == .ident {
                var j = i
                while ["public", "private", "protected", "static", "final"].contains(txt(j)) { j += 1 }
                if txt(j) == "Scanner", isIdent(j + 1), txt(j + 2) == "=", txt(j + 3) == "new", txt(j + 4) == "Scanner" {
                    var e = j
                    while e < toks.count, toks[e].text != ";" { e += 1 }
                    for k in i...min(e, toks.count - 1) { drop(k) }
                    i = e + 1
                    continue
                }
            }
            // System.out.println(...)
            if text == "System", txt(i + 1) == ".", ["out", "err"].contains(txt(i + 2)), txt(i + 3) == ".", isIdent(i + 4) {
                let m = txt(i + 4)
                if m == "println" || m == "print" {
                    emitAt(i, "Console"); emit(".", .op); emit(m == "println" ? "WriteLine" : "Write")
                    i += 5
                    continue
                }
                if m == "printf" || m == "format" {
                    let (args, _) = splitArgs(i + 5)
                    if args.count >= 1, args[0].1 - args[0].0 == 1, toks[args[0].0].kind == .string, let conv = javaFormatToCs(toks[args[0].0].text) {
                        toks[args[0].0].text = conv        // replaced when the loop reaches it
                    } else { warn(i, "printf עם פורמט שאינו מחרוזת קבועה - בדוק את ההמרה") }
                    emitAt(i, "Console"); emit(".", .op); emit("Write")
                    i += 5
                    continue
                }
            }
            if text == "System", txt(i + 1) == ".", txt(i + 2) == "exit" { warn(i, "System.exit אין לו מקבילה בסביבה הזאת") }
            if text == "System", txt(i + 1) == ".", txt(i + 2) == "in" { warn(i, "System.in מותר רק בהגדרת Scanner") }

            // Scanner calls
            if t.kind == .ident, scannerNames.contains(text), txt(i + 1) == ".", isIdent(i + 2), txt(i - 1) != "." {
                let m = txt(i + 2)
                let emptyCall = txt(i + 3) == "(" && txt(i + 4) == ")"
                if (m == "nextLine" || m == "next") && emptyCall {
                    emitAt(i, "Console"); emit(".", .op); emit("ReadLine")
                    i += 3
                    continue
                }
                if (m == "nextInt" || m == "nextDouble") && emptyCall {
                    emitAt(i, m == "nextInt" ? "int" : "double"); emit(".", .op); emit("Parse"); emit("(", .op)
                    emit("Console"); emit(".", .op); emit("ReadLine"); emit("(", .op); emit(")", .op); emit(")", .op)
                    i += 5
                    continue
                }
                if m == "close", emptyCall, txt(i + 5) == ";" {
                    for k in i...(i + 5) { drop(k) }
                    i += 6
                    continue
                }
                warn(i, "\(text).\(m)() אין לו מקבילה (נתמכים: nextLine, next, nextInt, nextDouble)")
            }
            // qualified statics
            if t.kind == .ident, txt(i + 1) == ".", isIdent(i + 2), txt(i - 1) != "." {
                let key = text + "." + txt(i + 2)
                if key == "Math.random" {
                    emitAt(i, "Random"); emit(".", .op); emit("Shared"); emit(".", .op); emit("NextDouble")
                    i += 3
                    continue
                }
                if key == "String.format", txt(i + 3) == "(" {
                    let (args, _) = splitArgs(i + 3)
                    if args.count >= 1, args[0].1 - args[0].0 == 1, toks[args[0].0].kind == .string, let conv = javaFormatToCs(toks[args[0].0].text) {
                        toks[args[0].0].text = conv
                    } else { warn(i, "String.format - בדוק את ההמרה") }
                    emitAt(i, "string"); emit(".", .op); emit("Format")
                    i += 3
                    continue
                }
                if let mapped = Translator.javaQualified[key] {
                    let parts = mapped.split(separator: ".").map(String.init)
                    emitAt(i, parts[0]); emit(".", .op); emit(parts[1])
                    i += 3
                    continue
                }
            }

            // types, modifiers
            switch text {
            case "String" where t.kind == .ident && txt(i - 1) != ".": emitAt(i, "string"); i += 1; continue
            case "boolean" where t.kind == .ident: emitAt(i, "bool"); i += 1; continue
            case "Main" where t.kind == .ident && !forExecution: emitAt(i, "Program"); i += 1; continue
            case "main" where out.last?.text == "void" && txt(i + 1) == "(": emitAt(i, "Main"); i += 1; continue
            case "static" where stack.last?.isClass == true:
                // "final static int X = 1;"  ->  "const int X = 1;"
                var k = out.count - 1
                var readonlyAt: Int? = nil
                while k >= 0, ["readonly", "internal", "public", "private", "protected"].contains(out[k].text) {
                    if out[k].text == "readonly" { readonlyAt = k }
                    k -= 1
                }
                if let r = readonlyAt {
                    out.remove(at: r)
                    emitAt(i, "const")
                    i += 1
                    continue
                }
            case "final":
                if stack.last?.isClass == true {
                    var k = out.count - 1
                    var staticAt: Int? = nil
                    while k >= 0, ["static", "public", "private", "protected"].contains(out[k].text) {
                        if out[k].text == "static" { staticAt = k }
                        k -= 1
                    }
                    if let sa = staticAt {
                        let lead = out[sa].lead
                        out.remove(at: sa)
                        emit("const", lead: lead.isEmpty ? " " : lead)
                    } else { emitAt(i, "readonly") }
                } else {
                    var j = i + 1, hasInit = false
                    while j < toks.count, toks[j].text != ";" { if toks[j].text == "=" { hasInit = true; break }; j += 1 }
                    if hasInit { emitAt(i, "const") } else { drop(i) }
                }
                i += 1
                continue
            case "for" where txt(i + 1) == "(":
                let close = matchClose(i + 1)
                var d = 0, colon: Int? = nil, hasSemi = false
                var j = i + 2
                while j < close {
                    let tj = toks[j]
                    if tj.kind == .op {
                        if "([{".contains(tj.text) { d += 1 } else if ")]}".contains(tj.text) { d -= 1 }
                        else if tj.text == ";" && d == 0 { hasSemi = true }
                        else if tj.text == ":" && d == 0 && colon == nil { colon = j }
                    }
                    j += 1
                }
                if let c = colon, !hasSemi {
                    inColon.insert(c)
                    if close - c >= 5, txt(close - 1) == ")", txt(close - 2) == "(", txt(close - 3) == "toCharArray", txt(close - 4) == "." {
                        for k in (close - 4)...(close - 1) { skip.insert(k) }
                    }
                    emitAt(i, "foreach")
                    i += 1
                    continue
                }
            case ":" where inColon.contains(i): emitAt(i, "in"); i += 1; continue
            default: break
            }

            // after a dot
            if t.kind == .ident, txt(i - 1) == "." {
                if text == "length" {
                    if txt(i + 1) == "(", txt(i + 2) == ")" { emitAt(i, "Length"); i += 3; continue }
                    // array length (2-D arrays use GetLength)
                    var base: (name: String, rank: Int)? = nil
                    var isRow = false
                    let p = i - 2
                    if p >= 0 {
                        if toks[p].kind == .ident { base = varType[toks[p].text] }
                        else if toks[p].text == "]" {
                            var d = 0, k = p
                            while k >= 0 { if toks[k].text == "]" { d += 1 } else if toks[k].text == "[" { d -= 1; if d == 0 { break } }; k -= 1 }
                            if k > 0, isIdent(k - 1) { base = varType[toks[k - 1].text]; isRow = true }
                        }
                    }
                    if let b = base, b.rank == 2 {
                        if isRow, out.count >= 2, out.last?.text == ".", out[out.count - 2].text == "]" {
                            let dot = out.removeLast()
                            let opener = openerIndex(inOut: out.count - 1)
                            out.removeSubrange(opener..<out.count)       // drop the "[i]"
                            out.append(dot)
                        }
                        emitAt(i, "GetLength"); emit("(", .op); emit(isRow ? "1" : "0", .number); emit(")", .op)
                    } else { emitAt(i, "Length") }
                    i += 1
                    continue
                }
                if text == "charAt", txt(i + 1) == "(" {
                    let close = matchClose(i + 1)
                    let dotLead = out.last?.text == "." ? out.removeLast().lead : ""
                    emit("[", .op, lead: dotLead)
                    closeBracket[close] = "]"
                    drop(i)
                    i += 2           // charAt and "("
                    drop(i - 1)
                    continue
                }
                if text == "isEmpty", txt(i + 1) == "(", txt(i + 2) == ")", out.count >= 2 {
                    let dot = out.removeLast()
                    let start = receiverStart(out.count - 1)
                    out.insert(RTok(text: "(", kind: .op, lead: out[start].lead), at: start)
                    out[start + 1].lead = ""
                    out.append(dot)
                    emit("Length"); emit("==", .op, lead: " "); emit("0", .number, lead: " "); emit(")", .op)
                    i += 3
                    continue
                }
                if text == "equalsIgnoreCase" || text == "compareTo" || text == "lastIndexOf" || text == "nextBoolean" {
                    warn(i, "\(text) אין לו מקבילה ישירה בסביבה הזאת")
                }
                if text == "substring", txt(i + 1) == "(" {
                    let (args, close) = splitArgs(i + 1)
                    if args.count == 2 {
                        // Java substring(a, b) = C# Substring(a, b - a)
                        func raw(_ r: (Int, Int)) -> [RTok] {
                            (r.0..<r.1).map { var t = toks[$0]; if $0 == r.0 { t.lead = "" } else if t.lead.contains("\n") { t.lead = " " }; return t }
                        }
                        let a = raw(args[0]), b = raw(args[1])
                        emitAt(i, "Substring"); emit("(", .op)
                        out.append(contentsOf: a); emit(",", .op)
                        if a.count == 1, a[0].text == "0" {
                            out.append(contentsOf: b.enumerated().map { var t = $0.element; if $0.offset == 0 { t.lead = " " }; return t })
                        } else {
                            let wrapB = b.count > 1, wrapA = a.count > 1
                            if wrapB { emit("(", .op, lead: " ") }
                            out.append(contentsOf: b.enumerated().map { var t = $0.element; if $0.offset == 0 && !wrapB { t.lead = " " }; return t })
                            if wrapB { emit(")", .op) }
                            emit("-", .op, lead: " ")
                            if wrapA { emit("(", .op, lead: " ") }
                            out.append(contentsOf: a.enumerated().map { var t = $0.element; if $0.offset == 0 && !wrapA { t.lead = " " }; return t })
                            if wrapA { emit(")", .op) }
                        }
                        emit(")", .op)
                        i = close + 1
                        continue
                    }
                }
                if let m = Translator.javaMember[text] { emitAt(i, m); i += 1; continue }
                if methodNames.contains(text), varType[text] == nil, text != "main", text != "toString" {
                    emitAt(i, upperFirst(text)); i += 1; continue
                }
            }
            // method declarations / unqualified calls
            if t.kind == .ident, txt(i - 1) != ".", txt(i + 1) == "(", methodNames.contains(text), varType[text] == nil, text != "main" {
                if text == "toString" {
                    emitAt(i, "ToString")
                    if pendingOverride, !out.isEmpty {
                        // public String toString()  ->  public override string ToString()
                        let typeIdx = out.count - 2
                        if typeIdx >= 0 {
                            let lead = out[typeIdx].lead
                            out.insert(RTok(text: "override", kind: .ident, lead: lead), at: typeIdx)
                            out[typeIdx + 1].lead = " "
                        }
                        pendingOverride = false
                    }
                    i += 1
                    continue
                }
                emitAt(i, upperFirst(text)); i += 1; continue
            }

            // brackets: int[][]  ->  int[,]    new int[a][b]  ->  new int[a, b]    m[i][j] -> m[i, j]
            if text == "[" {
                if txt(i + 1) == "]", txt(i + 2) == "[", txt(i + 3) == "]" {
                    emitAt(i, "[", .op); emit(",", .op); emit("]", .op)
                    i += 4
                    continue
                }
                let close = matchClose(i)
                var chain = false
                if i > 0, isIdent(i - 1), let v = varType[toks[i - 1].text], v.rank == 2, txt(i - 2) != "new" { chain = true }
                if i > 1, isIdent(i - 1), txt(i - 2) == "new", txt(close + 1) == "[", txt(close + 2) != "]" { chain = true }
                if chain { chainClose[close] = true }
            }
            if text == "]", chainClose[i] == true, txt(i + 1) == "[", txt(i + 2) != "]" {
                emitAt(i, ",", .op)
                forceSpace = true
                i += 2                       // skip this "]" and the next "["
                drop(i - 1)
                // the next bracket's contents follow; give the first token a space
                continue
            }

            // constructor chain: first statement  this(...);
            if text == "{", txt(i + 1) == "this", txt(i + 2) == "(", txt(i - 1) == ")" {
                let close = matchClose(i + 2)
                if txt(close + 1) == ";" {
                    emit(":", .op, lead: " ")
                    emit("this"); emit("(", .op)
                    for k in (i + 3)..<close { emit(toks[k].text, toks[k].kind, lead: toks[k].lead.contains("\n") ? " " : toks[k].lead) }
                    emit(")", .op)
                    copy(i)
                    stack.append(Brace(isClass: false))
                    for k in (i + 1)...(close + 1) { drop(k) }
                    i = close + 2
                    continue
                }
            }
            if text == "{" { stack.append(Brace(isClass: isClassBrace(i), isSwitch: isSwitchBrace(i))) }
            if text == "}" {
                if let b = stack.popLast(), b.isSwitch {
                    // C# needs a break at the end of the last case too
                    var terminated = false
                    if let last = out.last {
                        if last.text == "}" { terminated = true }
                        else if last.text == ";" {
                            var k = out.count - 2
                            while k >= 0, ![";", "{", "}", ":"].contains(out[k].text) { k -= 1 }
                            let first = out[min(k + 1, out.count - 1)].text
                            terminated = ["break", "return", "continue", "throw"].contains(first)
                        }
                    }
                    if !terminated { emit("break", lead: " "); emit(";", .op) }
                }
            }

            copy(i)
            i += 1
        }
        if !forExecution, let first = out.first, !first.lead.contains("/") {
            out[0].lead = String(first.lead.drop(while: { $0 == "\n" || $0 == "\r" || $0 == " " || $0 == "\t" }))
        }
        return finish()
    }
}
