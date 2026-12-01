import Foundation

enum InterpRaw: Equatable {
    case text(String)
    case code(String)
}

enum Tok: Equatable {
    case ident(String)
    case kw(String)
    case int(Int)
    case double(Double)
    case string(String)
    case char(UInt16)
    case interp([InterpRaw])
    case op(String)
    case eof
}

struct Token {
    let tok: Tok
    let line: Int
}

func tokDescription(_ t: Tok) -> String {
    switch t {
    case .ident(let s), .kw(let s): return "'\(s)'"
    case .int(let n): return "'\(n)'"
    case .double(let d): return "'\(d)'"
    case .string, .interp: return "מחרוזת"
    case .char: return "תו"
    case .op(let o): return "'\(o)'"
    case .eof: return "סוף הקובץ"
    }
}

struct Lexer {
    static let keywords: Set<String> = [
        "using", "namespace", "class", "static", "void", "int", "double", "char", "string", "bool",
        "const", "var", "if", "else", "switch", "case", "break", "default", "for", "while", "do",
        "foreach", "in", "continue", "return", "new", "true", "false", "null",
        "public", "private", "protected", "internal", "readonly", "this", "override",
        "virtual", "abstract", "sealed", "base", "interface", "struct", "enum",
    ]
    static let twoCharOps: Set<String> = ["=>", "++", "--", "+=", "-=", "*=", "/=", "%=", "==", "!=", "<=", ">=", "&&", "||"]
    static let oneCharOps: Set<Unicode.Scalar> = Set("+-*/%=<>!?:;,.()[]{}&|^".unicodeScalars)

    let s: [Unicode.Scalar]
    var i = 0
    var line: Int

    init(_ src: String, line: Int = 1) {
        s = Array(src.unicodeScalars)
        self.line = line
    }

    func err(_ m: String) -> CSError { CSError(kind: .syntax, message: m, line: line) }
    func peek(_ o: Int = 0) -> Unicode.Scalar? { i + o < s.count ? s[i + o] : nil }
    static func isIdStart(_ c: Unicode.Scalar) -> Bool { c == "_" || c.properties.isAlphabetic }
    static func isIdPart(_ c: Unicode.Scalar) -> Bool { isIdStart(c) || isDigit(c) }
    static func isDigit(_ c: Unicode.Scalar) -> Bool { c.value >= 48 && c.value <= 57 }

    mutating func tokenize() throws -> [Token] {
        var out: [Token] = []
        while let c = peek() {
            if c == "\n" { line += 1; i += 1; continue }
            if c.properties.isWhitespace { i += 1; continue }
            if c == "/" && peek(1) == "/" {
                while let d = peek(), d != "\n" { i += 1 }
                continue
            }
            if c == "/" && peek(1) == "*" {
                i += 2
                var closed = false
                while let d = peek() {
                    if d == "*" && peek(1) == "/" { i += 2; closed = true; break }
                    if d == "\n" { line += 1 }
                    i += 1
                }
                if !closed { throw err("הערה שנפתחה ב-/* לא נסגרה עם */") }
                continue
            }
            let startLine = line
            if c == "$" && peek(1) == "\"" {
                i += 2
                out.append(Token(tok: .interp(try readInterp()), line: startLine))
                continue
            }
            if c == "@" && peek(1) == "\"" {
                i += 2
                var str = ""
                while true {
                    guard let d = peek() else { throw err("מחרוזת לא נסגרה (חסר \")") }
                    if d == "\"" {
                        if peek(1) == "\"" { str += "\""; i += 2; continue }
                        i += 1; break
                    }
                    if d == "\n" { line += 1 }
                    str.unicodeScalars.append(d); i += 1
                }
                out.append(Token(tok: .string(str), line: startLine))
                continue
            }
            if c == "\"" {
                i += 1
                var str = ""
                while true {
                    guard let d = peek(), d != "\n" else { throw err("מחרוזת לא נסגרה (חסר \" בסוף המחרוזת)") }
                    if d == "\"" { i += 1; break }
                    if d == "\\" { i += 1; str.unicodeScalars.append(try readEscape()); continue }
                    str.unicodeScalars.append(d); i += 1
                }
                out.append(Token(tok: .string(str), line: startLine))
                continue
            }
            if c == "'" {
                i += 1
                guard let d = peek(), d != "\n" else { throw err("תו לא תקין") }
                var ch: Unicode.Scalar
                if d == "\\" { i += 1; ch = try readEscape() } else { ch = d; i += 1 }
                guard peek() == "'" else { throw err("ליטרל של תו חייב להכיל תו אחד בלבד, בין גרשיים בודדים, למשל 'a'") }
                i += 1
                guard ch.value <= 0xFFFF else { throw err("תו לא נתמך") }
                out.append(Token(tok: .char(UInt16(ch.value)), line: startLine))
                continue
            }
            if Lexer.isDigit(c) {
                var j = i
                func dig(_ k: Int) -> Bool { k < s.count && Lexer.isDigit(s[k]) }
                while dig(j) { j += 1 }
                var isD = false
                if j < s.count, s[j] == ".", dig(j + 1) {
                    isD = true; j += 1
                    while dig(j) { j += 1 }
                }
                if j < s.count, s[j] == "e" || s[j] == "E" {
                    if dig(j + 1) { isD = true; j += 1; while dig(j) { j += 1 } }
                    else if j + 2 < s.count, s[j + 1] == "+" || s[j + 1] == "-", dig(j + 2) {
                        isD = true; j += 2; while dig(j) { j += 1 }
                    }
                }
                var text = ""
                text.unicodeScalars.append(contentsOf: s[i..<j])
                if j < s.count, s[j] == "d" || s[j] == "D" { isD = true; j += 1 }
                i = j
                if isD {
                    out.append(Token(tok: .double(Double(text) ?? 0), line: startLine))
                } else {
                    guard let n = Int(text), n <= 2147483648 else { throw err("המספר \(text) גדול מדי עבור int") }
                    out.append(Token(tok: .int(n), line: startLine))
                }
                continue
            }
            if Lexer.isIdStart(c) {
                var name = ""
                while let d = peek(), Lexer.isIdPart(d) { name.unicodeScalars.append(d); i += 1 }
                out.append(Token(tok: Lexer.keywords.contains(name) ? .kw(name) : .ident(name), line: startLine))
                continue
            }
            if let d = peek(1) {
                var two = ""
                two.unicodeScalars.append(c); two.unicodeScalars.append(d)
                if Lexer.twoCharOps.contains(two) {
                    i += 2
                    out.append(Token(tok: .op(two), line: startLine))
                    continue
                }
            }
            if Lexer.oneCharOps.contains(c) {
                i += 1
                out.append(Token(tok: .op(String(c)), line: startLine))
                continue
            }
            throw err("התו '\(c)' לא מוכר בשפה")
        }
        out.append(Token(tok: .eof, line: line))
        return out
    }

    mutating func readEscape() throws -> Unicode.Scalar {
        guard let e = peek() else { throw err("רצף בריחה לא שלם") }
        i += 1
        switch e {
        case "n": return "\n"
        case "t": return "\t"
        case "r": return "\r"
        case "0": return "\0"
        case "\\": return "\\"
        case "'": return "'"
        case "\"": return "\""
        case "u":
            var hex = ""
            for _ in 0..<4 {
                guard let h = peek(), h.properties.isASCIIHexDigit else { throw err("רצף \\u חייב להיות ארבע ספרות הקסדצימליות") }
                hex.unicodeScalars.append(h); i += 1
            }
            return Unicode.Scalar(UInt32(hex, radix: 16)!) ?? "?"
        default: throw err("רצף בריחה לא מוכר: \\\(e)")
        }
    }

    mutating func readInterp() throws -> [InterpRaw] {
        var pieces: [InterpRaw] = []
        var text = ""
        while true {
            guard let c = peek(), c != "\n" else { throw err("מחרוזת לא נסגרה (חסר \" בסוף המחרוזת)") }
            if c == "\"" { i += 1; break }
            if c == "\\" { i += 1; text.unicodeScalars.append(try readEscape()); continue }
            if c == "{" {
                if peek(1) == "{" { text += "{"; i += 2; continue }
                i += 1
                if !text.isEmpty { pieces.append(.text(text)); text = "" }
                var code = ""
                while true {
                    guard let d = peek(), d != "\n" else { throw err("חסר '}' בתוך המחרוזת") }
                    if d == "}" { i += 1; break }
                    if d == "\"" {
                        code.unicodeScalars.append(d); i += 1
                        while let e = peek(), e != "\"", e != "\n" {
                            code.unicodeScalars.append(e)
                            if e == "\\" { i += 1; if let f = peek() { code.unicodeScalars.append(f) } }
                            i += 1
                        }
                        if let e = peek(), e == "\"" { code.unicodeScalars.append(e); i += 1 }
                        continue
                    }
                    code.unicodeScalars.append(d); i += 1
                }
                pieces.append(.code(code))
                continue
            }
            if c == "}" {
                if peek(1) == "}" { text += "}"; i += 2; continue }
                throw err("'}' בודד בתוך מחרוזת. כדי להדפיס אותו כתוב '}}'")
            }
            text.unicodeScalars.append(c); i += 1
        }
        if !text.isEmpty { pieces.append(.text(text)) }
        return pieces
    }
}
