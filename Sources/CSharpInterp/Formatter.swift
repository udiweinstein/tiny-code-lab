import Foundation

/// Re-indents C# code (4 spaces, Allman braces untouched), trims trailing spaces
/// and collapses runs of blank lines. Does not move braces between lines.
public func formatCSharp(_ source: String) -> String {
    let lines = source.replacingOccurrences(of: "\r\n", with: "\n").components(separatedBy: "\n")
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
