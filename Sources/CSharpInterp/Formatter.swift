import Foundation

/// Puts every block brace and every statement on its own line (Allman style), re-indents
/// with 4 spaces, trims trailing spaces and collapses runs of blank lines. Also used for Java.
public func formatCSharp(_ source: String) -> String {
    let lines = splitBraces(source.replacingOccurrences(of: "\r\n", with: "\n")).components(separatedBy: "\n")
    var out: [String] = []
    var depth = 0
    var extra = 0
    var inBlockComment = false
    var pendingSwitch = false
    var switches: [(openDepth: Int, inCase: Bool)] = []
    var blank = 0

    func openBrace() {
        depth += 1
        if pendingSwitch { switches.append((depth, false)); pendingSwitch = false }
    }
    func closeBrace() {
        if let top = switches.last, depth - (top.inCase ? 1 : 0) == top.openDepth {
            if top.inCase { depth -= 1 }
            switches.removeLast()
        }
        depth = max(0, depth - 1)
    }

    for raw in lines {
        let trimmed = raw.trimmingCharacters(in: .whitespaces)
        if trimmed.isEmpty {
            blank += 1
            if blank <= 1 && !out.isEmpty { out.append("") }
            continue
        }
        blank = 0

        // Strip strings and comments to get just the structural code.
        var code = ""
        let chars = Array(trimmed)
        var i = 0
        let startedInComment = inBlockComment
        while i < chars.count {
            let c = chars[i]
            if inBlockComment {
                if c == "*", i + 1 < chars.count, chars[i + 1] == "/" { inBlockComment = false; i += 2; continue }
                i += 1; continue
            }
            if c == "/", i + 1 < chars.count, chars[i + 1] == "/" { break }
            if c == "/", i + 1 < chars.count, chars[i + 1] == "*" { inBlockComment = true; i += 2; continue }
            if c == "\"" {
                i += 1
                while i < chars.count, chars[i] != "\"" { if chars[i] == "\\" { i += 1 }; i += 1 }
                i += 1; code += " "; continue
            }
            if c == "'" {
                i += 1
                while i < chars.count, chars[i] != "'" { if chars[i] == "\\" { i += 1 }; i += 1 }
                i += 1; code += " "; continue
            }
            code.append(c); i += 1
        }
        let t = code.trimmingCharacters(in: .whitespaces)

        if startedInComment && t.isEmpty {
            // Inside a block comment: keep relative text, align to current depth.
            out.append(String(repeating: "    ", count: depth + extra) + (trimmed.hasPrefix("*") ? " " : "") + trimmed)
            continue
        }

        let isLabel = !switches.isEmpty && (t.hasPrefix("case ") || t.hasPrefix("default:") || t.hasPrefix("default :") || t == "default")
        if isLabel, let top = switches.last, top.inCase {
            depth -= 1
            switches[switches.count - 1].inCase = false
        }
        if t.hasPrefix("switch") { pendingSwitch = true }

        var rest = Substring(t)
        while let f = rest.first, f == "}" || f == " " {
            if f == "}" { closeBrace() }
            rest = rest.dropFirst()
        }
        let startsWithBrace = t.hasPrefix("{")
        let level = max(0, depth + (startsWithBrace ? max(extra - 1, 0) : extra))
        out.append(String(repeating: "    ", count: level) + trimmed)

        for ch in rest {
            if ch == "{" { openBrace() } else if ch == "}" { closeBrace() }
        }
        if isLabel, !switches.isEmpty {
            depth += 1
            switches[switches.count - 1].inCase = true
        }

        let isHeader: Bool = {
            if t.hasSuffix("{") || t.hasSuffix(";") || t.hasSuffix("}") { return false }
            if t == "else" || t == "do" { return true }
            let hs = ["if", "for", "foreach", "while", "else if"]
            return hs.contains { t.hasPrefix($0 + " (") || t.hasPrefix($0 + "(") } && t.hasSuffix(")")
        }()
        if isHeader { extra += 1 } else { extra = 0 }
    }
    while out.last == "" { out.removeLast() }
    return out.joined(separator: "\n") + "\n"
}

/// Adds line breaks around block braces and after statements. Array initializers, `{ get; set; }`,
/// `for(;;)` headers, strings and comments stay as they are.
private func splitBraces(_ source: String) -> String {
    let s = Array(source.unicodeScalars)
    let n = s.count
    var out: [Unicode.Scalar] = []
    var inline: [Bool] = []          // per open brace: true = stays on its line
    var paren = 0
    var property = false             // inside an inline { get; set; }
    var last: Unicode.Scalar = " "   // last code character (not space, not comment)
    var i = 0

    func at(_ k: Int) -> Unicode.Scalar { k < n ? s[k] : "\0" }
    func copy(to end: Int) { out.append(contentsOf: s[i..<min(end, n)]); i = min(end, n) }
    func skipBlanks(_ k: Int) -> Int { var j = k; while at(j) == " " || at(j) == "\t" { j += 1 }; return j }

    /// End (exclusive) of the string literal whose opening quote is at `q`.
    func stringEnd(_ q: Int) -> Int {
        var verbatim = false, interp = false
        var p = q - 1
        while p >= 0, s[p] == "@" || s[p] == "$" { if s[p] == "@" { verbatim = true } else { interp = true }; p -= 1 }
        var j = q + 1, hole = 0
        while j < n {
            let c = s[j]
            if c == "\n" && !verbatim { return j }
            if c == "\\" && !verbatim { j += 2; continue }
            if interp && c == "{" { if hole == 0 && at(j + 1) == "{" { j += 2; continue }; hole += 1 }
            else if interp && c == "}" && hole > 0 { hole -= 1 }
            else if c == "\"" {
                if hole > 0 { j = stringEnd(j); continue }
                if verbatim && at(j + 1) == "\"" { j += 2; continue }
                return j + 1
            }
            j += 1
        }
        return n
    }
    func newLineBeforeBrace() {
        var k = out.count - 1
        while k >= 0, out[k] == " " || out[k] == "\t" { k -= 1 }
        if k >= 0 && out[k] != "\n" { out.removeSubrange((k + 1)...); out.append("\n") }
    }
    func breakAfter() {
        let j = skipBlanks(i)
        if j >= n || s[j] == "\n" || (s[j] == "/" && (at(j + 1) == "/" || at(j + 1) == "*")) { return }
        out.append("\n"); i = j
    }
    func isAutoProperty(_ open: Int) -> Bool {
        var j = open + 1
        var body = String.UnicodeScalarView()
        while j < n && s[j] != "}" && s[j] != "{" { body.append(s[j]); j += 1 }
        if at(j) != "}" { return false }
        return String(body).range(of: "^\\s*((public|private|protected|internal)?\\s*(get|set)\\s*;\\s*)+$", options: .regularExpression) != nil
    }

    while i < n {
        let c = s[i]
        if c == "/" && at(i + 1) == "/" {
            var j = i; while j < n && s[j] != "\n" { j += 1 }
            copy(to: j); continue
        }
        if c == "/" && at(i + 1) == "*" {
            var j = i + 2; while j < n && !(s[j] == "*" && at(j + 1) == "/") { j += 1 }
            copy(to: j + 2); continue
        }
        if c == "\"" { last = c; copy(to: stringEnd(i)); continue }
        if c == "'" {
            var j = i + 1; while j < n && s[j] != "'" && s[j] != "\n" { if s[j] == "\\" { j += 1 }; j += 1 }
            last = c; copy(to: j + 1); continue
        }
        if c == "(" || c == "[" { paren += 1 }
        if c == ")" || c == "]" { paren = max(0, paren - 1) }
        if c == "{" {
            let stays = last == "=" || last == "]" || last == "," || last == "(" || inline.last == true || isAutoProperty(i)
            if isAutoProperty(i) { property = true }
            inline.append(stays)
            last = c
            if stays { copy(to: i + 1); continue }
            paren = 0
            newLineBeforeBrace(); copy(to: i + 1); breakAfter(); continue
        }
        if c == "}" {
            let stays = inline.popLast() ?? false
            last = c
            if stays {
                copy(to: i + 1)
                // the next member goes on its own line, unless the property has an initial value
                if property { property = false; if at(skipBlanks(i)) != "=" && at(skipBlanks(i)) != "}" { breakAfter() } }
                continue
            }
            newLineBeforeBrace(); copy(to: i + 1)
            let next = at(skipBlanks(i))
            if next != ";" && next != "," && next != ")" { breakAfter() }
            continue
        }
        if c == ";" {
            last = c; copy(to: i + 1)
            if paren == 0 && inline.last != true { breakAfter() }
            continue
        }
        if c != " " && c != "\t" && c != "\n" { last = c }
        copy(to: i + 1)
    }
    var view = String.UnicodeScalarView()
    view.append(contentsOf: out)
    return String(view)
}
