import AppKit
import CSharpInterp

// IntelliSense-style completion: a small popup under the caret that appears while typing.

struct CompletionItem {
    enum Kind { case keyword, type, cls, method, property, variable, snippet }
    let text: String
    let kind: Kind
    let detail: String
}

func isIdentChar(_ c: unichar) -> Bool {
    guard let u = Unicode.Scalar(c) else { return false }
    return u.properties.isAlphabetic || u == "_" || ("0"..."9").contains(u)
}

// MARK: - Candidate data

enum CompletionData {
    static let keywords = ["using", "namespace", "class", "static", "void", "const", "if", "else", "switch", "case", "break", "default",
                           "for", "while", "do", "foreach", "in", "continue", "return", "new", "true", "false", "null", "public", "private", "this", "override"]
    static let types = ["int", "double", "char", "string", "bool", "var"]
    static let classes = ["Console", "Math", "Convert", "Random"]

    static let staticMembers: [String: [(String, String, CompletionItem.Kind)]] = [
        "Console": [
            ("WriteLine", "(value) — מדפיס ויורד שורה", .method), ("Write", "(value) — מדפיס בלי לרדת שורה", .method),
            ("ReadLine", "() → string — קורא שורה", .method), ("Clear", "() — מנקה את החלון", .method),
        ],
        "Math": [
            ("Abs", "(x) — ערך מוחלט", .method), ("Max", "(a, b)", .method), ("Min", "(a, b)", .method),
            ("Pow", "(x, y) → double", .method), ("Sqrt", "(x) → double", .method), ("Floor", "(x) → double", .method),
            ("Ceiling", "(x) → double", .method), ("Round", "(x) → double", .method), ("Truncate", "(x) → double", .method),
            ("Sign", "(x) → int", .method), ("Sin", "(x)", .method), ("Cos", "(x)", .method), ("Tan", "(x)", .method),
            ("Log", "(x) / (x, base)", .method), ("Log10", "(x)", .method), ("Log2", "(x)", .method), ("PI", "double", .property),
            ("E", "double", .property), ("Exp", "(x) → e^x", .method), ("Cbrt", "(x) → שורש שלישי", .method),
            ("Asin", "(x)", .method), ("Acos", "(x)", .method), ("Atan", "(x)", .method), ("Atan2", "(y, x)", .method),
            ("Clamp", "(value, min, max)", .method),
        ],
        "int": [("Parse", "(string) → int", .method), ("MaxValue", "int", .property), ("MinValue", "int", .property)],
        "double": [("Parse", "(string) → double", .method), ("MaxValue", "double", .property), ("MinValue", "double", .property)],
        "char": [
            ("IsDigit", "(c) → bool", .method), ("IsLetter", "(c) → bool", .method), ("IsUpper", "(c) → bool", .method),
            ("IsLower", "(c) → bool", .method), ("IsWhiteSpace", "(c) → bool", .method),
            ("ToUpper", "(c) → char", .method), ("ToLower", "(c) → char", .method),
        ],
        "string": [("IsNullOrEmpty", "(s) → bool", .method)],
        "Random": [("Shared", "Random — מופע משותף", .property)],
        "Convert": [("ToInt32", "(value) → int", .method), ("ToDouble", "(value) → double", .method)],
    ]

    static let stringMembers: [(String, String, CompletionItem.Kind)] = [
        ("Length", "int — אורך המחרוזת", .property), ("ToUpper", "() → string", .method), ("ToLower", "() → string", .method),
        ("Trim", "() → string", .method), ("Substring", "(start, length) → string", .method), ("IndexOf", "(text) → int", .method),
        ("Contains", "(text) → bool", .method), ("StartsWith", "(text) → bool", .method), ("EndsWith", "(text) → bool", .method),
        ("Replace", "(old, new) → string", .method), ("Split", "(separator) → string[]", .method), ("Equals", "(other) → bool", .method),
        ("ToString", "() → string", .method),
    ]
    static let arrayMembers: [(String, String, CompletionItem.Kind)] = [
        ("Length", "int — מספר האיברים", .property), ("GetLength", "(dimension) → int", .method),
    ]
    static let randomMembers: [(String, String, CompletionItem.Kind)] = [
        ("Next", "() / (max) / (min, max) → int", .method), ("NextDouble", "() → double בין 0 ל-1", .method),
    ]
    static let otherMembers: [(String, String, CompletionItem.Kind)] = [("ToString", "() → string", .method)]

    // ---- Java
    static let javaKeywords = ["import", "class", "static", "final", "if", "else", "switch", "case", "break", "default", "for", "while", "do",
                               "continue", "return", "new", "true", "false", "null", "public", "private", "protected", "this"]
    static let javaTypes = ["int", "double", "char", "boolean", "String", "var"]
    static let javaClasses = ["System", "Math", "Integer", "Double", "Character", "Scanner", "Random"]
    static let javaStatic: [String: [(String, String, CompletionItem.Kind)]] = [
        "System": [("out", "PrintStream — פלט", .property), ("in", "InputStream — קלט", .property), ("exit", "(code)", .method)],
        "out": [("println", "(value) — מדפיס ויורד שורה", .method), ("print", "(value) — מדפיס בלי לרדת שורה", .method),
                ("printf", "(format, args...)", .method)],
        "Math": [
            ("abs", "(x)", .method), ("max", "(a, b)", .method), ("min", "(a, b)", .method), ("pow", "(x, y) → double", .method),
            ("sqrt", "(x) → double", .method), ("floor", "(x) → double", .method), ("ceil", "(x) → double", .method),
            ("round", "(x)", .method), ("random", "() → double", .method), ("signum", "(x)", .method), ("sin", "(x)", .method),
            ("cos", "(x)", .method), ("tan", "(x)", .method), ("log", "(x)", .method), ("log10", "(x)", .method),
            ("exp", "(x)", .method), ("cbrt", "(x)", .method), ("PI", "double", .property), ("E", "double", .property),
        ],
        "Integer": [("parseInt", "(String) → int", .method), ("MAX_VALUE", "int", .property), ("MIN_VALUE", "int", .property),
                    ("toString", "(int) → String", .method)],
        "Double": [("parseDouble", "(String) → double", .method), ("MAX_VALUE", "double", .property), ("MIN_VALUE", "double", .property)],
        "Character": [("isDigit", "(c) → boolean", .method), ("isLetter", "(c) → boolean", .method), ("isUpperCase", "(c) → boolean", .method),
                      ("isLowerCase", "(c) → boolean", .method), ("isWhitespace", "(c) → boolean", .method),
                      ("toUpperCase", "(c) → char", .method), ("toLowerCase", "(c) → char", .method)],
        "String": [("valueOf", "(x) → String", .method), ("format", "(format, args...)", .method), ("join", "(sep, items...)", .method)],
    ]
    static let javaStringMembers: [(String, String, CompletionItem.Kind)] = [
        ("length", "() → int", .method), ("charAt", "(index) → char", .method), ("substring", "(begin, end) → String", .method),
        ("indexOf", "(text) → int", .method), ("contains", "(text) → boolean", .method), ("startsWith", "(text) → boolean", .method),
        ("endsWith", "(text) → boolean", .method), ("equals", "(other) → boolean", .method), ("isEmpty", "() → boolean", .method),
        ("toUpperCase", "() → String", .method), ("toLowerCase", "() → String", .method), ("trim", "() → String", .method),
        ("replace", "(old, new) → String", .method), ("split", "(separator) → String[]", .method), ("toCharArray", "() → char[]", .method),
    ]
    static let javaArrayMembers: [(String, String, CompletionItem.Kind)] = [("length", "int — מספר האיברים", .property)]
    static let javaRandomMembers: [(String, String, CompletionItem.Kind)] = [
        ("nextInt", "(bound) / (min, max) → int", .method), ("nextDouble", "() → double בין 0 ל-1", .method),
    ]
    static let javaScannerMembers: [(String, String, CompletionItem.Kind)] = [
        ("nextLine", "() → String — שורה שלמה", .method), ("next", "() → String — מילה", .method), ("nextInt", "() → int", .method),
        ("nextDouble", "() → double", .method), ("hasNext", "() → boolean", .method), ("hasNextLine", "() → boolean", .method),
        ("close", "()", .method),
    ]
}

// MARK: - Controller

final class CompletionController: NSObject, NSTableViewDataSource, NSTableViewDelegate {
    final class Panel: NSPanel {
        override var canBecomeKey: Bool { false }
        override var canBecomeMain: Bool { false }
    }

    weak var textView: CodeTextView?
    let panel: Panel
    let table = NSTableView()
    let scroll = NSScrollView()
    var items: [CompletionItem] = []
    var wordStart = 0
    let rowHeight: CGFloat = 22
    let panelWidth: CGFloat = 360

    var isVisible: Bool { panel.isVisible }
    var enabled = true { didSet { if !enabled { hide() } } }
    var language: Language = .csharp

    private var isJava: Bool { language == .java }
    private var dKeywords: [String] { isJava ? CompletionData.javaKeywords : CompletionData.keywords }
    private var dTypes: [String] { isJava ? CompletionData.javaTypes : CompletionData.types }
    private var dClasses: [String] { isJava ? CompletionData.javaClasses : CompletionData.classes }
    private var dStatic: [String: [(String, String, CompletionItem.Kind)]] { isJava ? CompletionData.javaStatic : CompletionData.staticMembers }
    private var dString: [(String, String, CompletionItem.Kind)] { isJava ? CompletionData.javaStringMembers : CompletionData.stringMembers }
    private var dArray: [(String, String, CompletionItem.Kind)] { isJava ? CompletionData.javaArrayMembers : CompletionData.arrayMembers }
    private var dRandom: [(String, String, CompletionItem.Kind)] { isJava ? CompletionData.javaRandomMembers : CompletionData.randomMembers }
    private var baseTypeNames: [String] {
        isJava ? ["int", "double", "char", "boolean", "String", "var", "void", "Random", "Scanner"]
               : ["int", "double", "char", "string", "bool", "var", "void", "Random"]
    }

    override init() {
        panel = Panel(contentRect: NSRect(x: 0, y: 0, width: 360, height: 100),
                      styleMask: [.borderless, .nonactivatingPanel], backing: .buffered, defer: true)
        super.init()
        panel.isReleasedWhenClosed = false
        panel.hasShadow = true
        panel.isOpaque = false
        panel.backgroundColor = .clear

        let fx = NSVisualEffectView()
        fx.material = .menu
        fx.state = .active
        fx.wantsLayer = true
        fx.layer?.cornerRadius = 8
        fx.layer?.masksToBounds = true
        fx.layer?.borderWidth = 0.5
        fx.layer?.borderColor = NSColor.separatorColor.cgColor
        panel.contentView = fx

        let col = NSTableColumn(identifier: NSUserInterfaceItemIdentifier("c"))
        col.resizingMask = .autoresizingMask
        table.addTableColumn(col)
        table.headerView = nil
        table.rowHeight = rowHeight
        table.intercellSpacing = .zero
        table.backgroundColor = .clear
        table.allowsEmptySelection = false
        table.selectionHighlightStyle = .regular
        table.dataSource = self
        table.delegate = self
        table.target = self
        table.action = #selector(rowClicked)
        scroll.documentView = table
        scroll.hasVerticalScroller = true
        scroll.drawsBackground = false
        scroll.automaticallyAdjustsContentInsets = false
        scroll.contentInsets = NSEdgeInsetsZero
        scroll.translatesAutoresizingMaskIntoConstraints = false
        fx.addSubview(scroll)
        NSLayoutConstraint.activate([
            scroll.topAnchor.constraint(equalTo: fx.topAnchor, constant: 4),
            scroll.bottomAnchor.constraint(equalTo: fx.bottomAnchor, constant: -4),
            scroll.leadingAnchor.constraint(equalTo: fx.leadingAnchor),
            scroll.trailingAnchor.constraint(equalTo: fx.trailingAnchor),
        ])
    }

    // MARK: Triggering

    /// Called after the user typed text.
    func afterTyping(_ s: String) {
        guard s.count == 1, let u = s.unicodeScalars.first else { hide(); return }
        if u == "." || isIdentChar(unichar(u.value & 0xFFFF)) { update(force: false) } else { hide() }
    }

    func hide() {
        guard panel.isVisible else { return }
        panel.parent?.removeChildWindow(panel)
        panel.orderOut(nil)
    }

    private func inStringOrComment(_ ns: NSString, _ caret: Int) -> Bool {
        let lineStart = ns.lineRange(for: NSRange(location: caret, length: 0)).location
        let line = Array(ns.substring(with: NSRange(location: lineStart, length: caret - lineStart)))
        var inStr = false
        var inChar = false
        var i = 0
        while i < line.count {
            let c = line[i]
            if !inStr && !inChar && c == "/" && i + 1 < line.count && line[i + 1] == "/" { return true }
            if inStr || inChar {
                if c == "\\" { i += 2; continue }
                if inStr && c == "\"" { inStr = false }
                if inChar && c == "'" { inChar = false }
            } else if c == "\"" { inStr = true } else if c == "'" { inChar = true }
            i += 1
        }
        return inStr || inChar
    }

    func update(force: Bool) {
        guard enabled else { hide(); return }
        guard let tv = textView, tv.selectedRange().length == 0 else { hide(); return }
        let ns = tv.string as NSString
        let caret = tv.selectedRange().location
        var start = caret
        while start > 0, isIdentChar(ns.character(at: start - 1)) { start -= 1 }
        let prefix = ns.substring(with: NSRange(location: start, length: caret - start))
        let afterDot = start > 0 && ns.character(at: start - 1) == 46
        if inStringOrComment(ns, caret) { hide(); return }
        if let f = prefix.unicodeScalars.first, ("0"..."9").contains(f) { hide(); return }
        if prefix.isEmpty && !afterDot && !force { hide(); return }

        var list = candidates(tv.string, ns, start, afterDot)
        let p = prefix.lowercased()
        if !p.isEmpty {
            let starts = list.filter { $0.text.lowercased().hasPrefix(p) }
            let contains = list.filter { !$0.text.lowercased().hasPrefix(p) && $0.text.lowercased().contains(p) }
            list = starts + (p.count >= 2 ? contains : [])
        }
        // don't keep showing when the only suggestion is exactly what was typed
        if list.count == 1, list[0].text == prefix { hide(); return }
        if list.isEmpty { hide(); return }
        items = Array(list.prefix(60))
        wordStart = start
        table.reloadData()
        table.selectRowIndexes(IndexSet(integer: 0), byExtendingSelection: false)
        table.scrollRowToVisible(0)
        position(tv, start)
    }

    private func position(_ tv: CodeTextView, _ start: Int) {
        let rows = min(items.count, 10)
        let h = CGFloat(rows) * rowHeight + 18
        let r = tv.firstRect(forCharacterRange: NSRange(location: start, length: 0), actualRange: nil)
        var origin = NSPoint(x: r.minX, y: r.minY - h - 2)
        if let screen = tv.window?.screen ?? NSScreen.main, origin.y < screen.visibleFrame.minY {
            origin.y = r.maxY + 2
        }
        panel.setFrame(NSRect(x: origin.x, y: origin.y, width: panelWidth, height: h), display: true)
        if !panel.isVisible {
            tv.window?.addChildWindow(panel, ordered: .above)
            panel.orderFront(nil)
        }
    }

    // MARK: Candidates

    struct ClassInfo { let name: String; let body: NSRange }
    struct Member { let name: String; let type: String; let detail: String; let isStatic: Bool; let isPublic: Bool; let isMethod: Bool }

    /// Same text with comments and string contents blanked out (same length), so brace scanning is reliable.
    private func blanked(_ text: String) -> String {
        var out = Array(text.utf16)
        let n = out.count
        var i = 0
        func blank(_ k: Int) { if out[k] != 10 { out[k] = 32 } }
        while i < n {
            let c = out[i]
            if c == 47, i + 1 < n, out[i + 1] == 47 {          // //
                while i < n, out[i] != 10 { blank(i); i += 1 }
            } else if c == 47, i + 1 < n, out[i + 1] == 42 {   // /* */
                while i < n, !(out[i] == 42 && i + 1 < n && out[i + 1] == 47) { blank(i); i += 1 }
                if i < n { blank(i); i += 1 }
                if i < n { blank(i); i += 1 }
            } else if c == 34 {                                // "..."
                i += 1
                while i < n, out[i] != 34, out[i] != 10 { if out[i] == 92 { blank(i); i += 1 }; if i < n { blank(i) }; i += 1 }
                i += 1
            } else { i += 1 }
        }
        return String(decoding: out, as: UTF16.self)
    }

    private func classInfos(_ clean: String) -> [ClassInfo] {
        let ns = clean as NSString
        guard let rx = try? NSRegularExpression(pattern: "\\bclass\\s+([A-Za-z_][A-Za-z_0-9]*)[^{]*\\{") else { return [] }
        var out: [ClassInfo] = []
        for m in rx.matches(in: clean, range: NSRange(location: 0, length: ns.length)) {
            let open = m.range.location + m.range.length
            var depth = 1
            var i = open
            while i < ns.length, depth > 0 {
                let c = ns.character(at: i)
                if c == 123 { depth += 1 } else if c == 125 { depth -= 1 }
                i += 1
            }
            out.append(ClassInfo(name: ns.substring(with: m.range(at: 1)), body: NSRange(location: open, length: max(0, i - 1 - open))))
        }
        return out
    }

    private func members(of info: ClassInfo, _ clean: String) -> [Member] {
        let ns = clean as NSString
        var res: [Member] = []
        var i = info.body.location
        let end = NSMaxRange(info.body)
        var head = ""

        func analyze(_ raw: String) {
            let h = raw.trimmingCharacters(in: .whitespacesAndNewlines)
            if h.isEmpty { return }
            if let paren = h.firstIndex(of: "(") {
                let words = h[..<paren].split(whereSeparator: { $0 == " " || $0 == "\n" || $0 == "\t" }).map(String.init)
                guard words.count >= 2 else { return }          // constructor
                let name = words[words.count - 1], type = words[words.count - 2]
                let mods = Set(words.dropLast(2))
                var params = ""
                if let close = h.lastIndex(of: ")") { params = String(h[h.index(after: paren)..<close]) }
                res.append(Member(name: name, type: type, detail: "(\(params)) → \(type)",
                                  isStatic: mods.contains("static"), isPublic: isJava ? !mods.contains("private") : mods.contains("public"), isMethod: true))
            } else {
                let words = h.split(whereSeparator: { $0 == " " || $0 == "\n" || $0 == "\t" }).map(String.init)
                guard words.count >= 2 else { return }
                let name = words[words.count - 1], type = words[words.count - 2]
                let mods = Set(words.dropLast(2))
                res.append(Member(name: name, type: type, detail: type,
                                  isStatic: mods.contains("static") || mods.contains("const"), isPublic: isJava ? !mods.contains("private") : mods.contains("public"), isMethod: false))
            }
        }

        while i < end {
            let c = ns.character(at: i)
            if c == 123 {                                   // { ... } : method body or property accessors
                analyze(head); head = ""
                var d = 1
                i += 1
                while i < end, d > 0 {
                    let ch = ns.character(at: i)
                    if ch == 123 { d += 1 } else if ch == 125 { d -= 1 }
                    i += 1
                }
                continue
            }
            if c == 59 { analyze(head); head = ""; i += 1; continue }
            if c == 61 {                                    // = or => : skip the initializer / expression
                analyze(head); head = ""
                var d = 0
                i += 1
                while i < end {
                    let ch = ns.character(at: i)
                    if ch == 123 || ch == 40 || ch == 91 { d += 1 } else if ch == 125 || ch == 41 || ch == 93 { d -= 1 }
                    else if ch == 59, d <= 0 { break }
                    i += 1
                }
                i += 1
                continue
            }
            if let u = Unicode.Scalar(c) { head.unicodeScalars.append(u) }
            i += 1
        }
        return res
    }

    private func candidates(_ text: String, _ ns: NSString, _ wordStart: Int, _ afterDot: Bool) -> [CompletionItem] {
        func make(_ list: [(String, String, CompletionItem.Kind)]) -> [CompletionItem] {
            list.map { CompletionItem(text: $0.0, kind: $0.2, detail: $0.1) }
        }
        let clean = blanked(text)
        let infos = classInfos(clean)
        let classNames = infos.map { $0.name }
        let enclosing = infos.first { NSLocationInRange(wordStart, $0.body) }

        func memberItems(_ info: ClassInfo, wantStatic: Bool, includePrivate: Bool) -> [CompletionItem] {
            members(of: info, clean)
                .filter { $0.isStatic == wantStatic && (includePrivate || $0.isPublic) }
                .map { CompletionItem(text: $0.name, kind: $0.isMethod ? .method : .property, detail: $0.detail) }
        }

        if afterDot {
            var s = wordStart - 1          // index of the dot
            let end = s
            while s > 0, isIdentChar(ns.character(at: s - 1)) { s -= 1 }
            let owner = ns.substring(with: NSRange(location: s, length: end - s))
            if owner.isEmpty { return make(dString + dArray) }
            if owner == "this", let enc = enclosing { return memberItems(enc, wantStatic: false, includePrivate: true) }
            let declared = declaredType(of: owner, in: text, classes: classNames)
            if declared == nil {
                if let info = infos.first(where: { $0.name == owner }) {
                    return memberItems(info, wantStatic: true, includePrivate: enclosing?.name == owner)
                }
                if let m = dStatic[owner] { return make(m) }
                return make(dString + dArray)
            }
            let t = declared!
            if t.rank > 0 { return make(dArray) }
            if t.name == "string" || t.name == "String" { return make(dString) }
            if t.name == "Random" { return make(dRandom) }
            if t.name == "Scanner" { return make(CompletionData.javaScannerMembers) }
            if t.name == "var" { return make(dString + dArray) }
            if let info = infos.first(where: { $0.name == t.name }) {
                return memberItems(info, wantStatic: false, includePrivate: enclosing?.name == t.name)
            }
            return make(CompletionData.otherMembers)
        }

        var out: [CompletionItem] = []
        out.append(CompletionItem(text: "cw", kind: .snippet, detail: isJava ? "System.out.println();" : "Console.WriteLine();"))
        out.append(CompletionItem(text: "cr", kind: .snippet, detail: isJava ? "sc.nextLine();" : "Console.ReadLine();"))
        if isJava { out.append(CompletionItem(text: "sout", kind: .snippet, detail: "System.out.println();")) }
        out += dClasses.map { CompletionItem(text: $0, kind: .cls, detail: "class") }
        out += dTypes.map { CompletionItem(text: $0, kind: .type, detail: "type") }
        out += dKeywords.map { CompletionItem(text: $0, kind: .keyword, detail: "keyword") }
        var seen = Set(out.map { $0.text })
        for n in classNames where seen.insert(n).inserted {
            out.append(CompletionItem(text: n, kind: .cls, detail: "class"))
        }
        if let enc = enclosing {
            for m in members(of: enc, clean) where seen.insert(m.name).inserted {
                out.append(CompletionItem(text: m.name, kind: m.isMethod ? .method : .property, detail: m.detail))
            }
        }
        // local variables and parameters declared in the file
        let typeAlt = (baseTypeNames + classNames).joined(separator: "|")
        let range = NSRange(location: 0, length: ns.length)
        if let rx = try? NSRegularExpression(pattern: "\\b(?:\(typeAlt))(?:\\[,?\\])?\\s+([A-Za-z_][A-Za-z_0-9]*)\\s*(\\()?") {
            rx.enumerateMatches(in: text, range: range) { m, _, _ in
                guard let m = m else { return }
                let nameR = m.range(at: 1)
                if NSLocationInRange(wordStart, NSRange(location: nameR.location, length: nameR.length + 1)) { return }
                let name = ns.substring(with: nameR)
                guard seen.insert(name).inserted else { return }
                let isMethod = m.range(at: 2).location != NSNotFound
                out.append(CompletionItem(text: name, kind: isMethod ? .method : .variable, detail: isMethod ? "function" : "variable"))
            }
        }
        out.sort { $0.text.lowercased() < $1.text.lowercased() }
        return out
    }

    private func declaredType(of name: String, in text: String, classes: [String]) -> TypeInfo? {
        let esc = NSRegularExpression.escapedPattern(for: name)
        let alt = (baseTypeNames + classes).joined(separator: "|")
        guard let rx = try? NSRegularExpression(pattern: "\\b(\(alt))(\\[,?\\])?\\s+\(esc)\\b(\\s*=\\s*([^;]*))?") else { return nil }
        guard let m = rx.firstMatch(in: text, range: NSRange(location: 0, length: (text as NSString).length)) else { return nil }
        let ns = text as NSString
        var t = ns.substring(with: m.range(at: 1))
        var rank = 0
        if m.range(at: 2).location != NSNotFound { rank = ns.substring(with: m.range(at: 2)).contains(",") ? 2 : 1 }
        if t == "var", m.range(at: 4).location != NSNotFound {
            let initText = ns.substring(with: m.range(at: 4)).trimmingCharacters(in: .whitespaces)
            if initText.hasPrefix("\"") || initText.hasPrefix("$\"") { t = "string" }
            else if let nx = try? NSRegularExpression(pattern: "^new\\s+([A-Za-z_][A-Za-z_0-9]*)\\s*([(\\[])"),
                    let nm = nx.firstMatch(in: initText, range: NSRange(location: 0, length: (initText as NSString).length)) {
                let it = initText as NSString
                t = it.substring(with: nm.range(at: 1))
                if it.substring(with: nm.range(at: 2)) == "[" { rank = initText.contains(",") ? 2 : 1 }
            }
        }
        return TypeInfo(name: t, rank: rank)
    }

    struct TypeInfo { let name: String; let rank: Int }

    // MARK: Navigation & accepting

    func move(_ delta: Int) {
        guard !items.isEmpty else { return }
        let cur = table.selectedRow
        let next = max(0, min(items.count - 1, cur + delta))
        table.selectRowIndexes(IndexSet(integer: next), byExtendingSelection: false)
        table.scrollRowToVisible(next)
    }

    @objc func rowClicked() { accept() }

    func accept() {
        guard let tv = textView, table.selectedRow >= 0, table.selectedRow < items.count else { hide(); return }
        let item = items[table.selectedRow]
        let caret = tv.selectedRange().location
        let range = NSRange(location: wordStart, length: max(0, caret - wordStart))
        hide()
        tv.window?.makeFirstResponder(tv)
        tv.replaceWord(range, with: item.text, expandSnippet: item.kind == .snippet)
    }

    // MARK: Table

    func numberOfRows(in tableView: NSTableView) -> Int { items.count }

    func tableView(_ tableView: NSTableView, viewFor tableColumn: NSTableColumn?, row: Int) -> NSView? {
        let id = NSUserInterfaceItemIdentifier("row")
        let cell = (tableView.makeView(withIdentifier: id, owner: nil) as? CompletionRow) ?? CompletionRow()
        cell.identifier = id
        cell.item = items[row]
        return cell
    }
}

// MARK: - Row view

final class CompletionRow: NSTableCellView {
    var item: CompletionItem? { didSet { needsDisplay = true } }
    override var backgroundStyle: NSView.BackgroundStyle { didSet { needsDisplay = true } }

    static func badge(_ k: CompletionItem.Kind) -> (String, NSColor) {
        switch k {
        case .keyword: return ("K", .systemPurple)
        case .type: return ("T", .systemBlue)
        case .cls: return ("C", .systemTeal)
        case .method: return ("M", .systemPink)
        case .property: return ("P", .systemOrange)
        case .variable: return ("V", .systemIndigo)
        case .snippet: return ("S", .systemGreen)
        }
    }

    override func draw(_ dirtyRect: NSRect) {
        guard let item = item else { return }
        let selected = backgroundStyle == .emphasized
        let (letter, color) = CompletionRow.badge(item.kind)
        let badgeRect = NSRect(x: 8, y: (bounds.height - 16) / 2, width: 16, height: 16)
        (selected ? NSColor.white.withAlphaComponent(0.9) : color).setFill()
        NSBezierPath(roundedRect: badgeRect, xRadius: 4, yRadius: 4).fill()
        let la: [NSAttributedString.Key: Any] = [
            .font: NSFont.systemFont(ofSize: 10, weight: .bold),
            .foregroundColor: selected ? color : NSColor.white,
        ]
        let ls = NSAttributedString(string: letter, attributes: la)
        let lsz = ls.size()
        ls.draw(at: NSPoint(x: badgeRect.midX - lsz.width / 2, y: badgeRect.midY - lsz.height / 2))

        let font = NSFont.monospacedSystemFont(ofSize: 13, weight: .regular)
        let main = NSAttributedString(string: item.text, attributes: [
            .font: font, .foregroundColor: selected ? NSColor.white : NSColor.labelColor,
        ])
        let msz = main.size()
        main.draw(at: NSPoint(x: 32, y: (bounds.height - msz.height) / 2))

        let detail = NSAttributedString(string: item.detail, attributes: [
            .font: NSFont.systemFont(ofSize: 11),
            .foregroundColor: selected ? NSColor.white.withAlphaComponent(0.85) : NSColor.secondaryLabelColor,
        ])
        let dsz = detail.size()
        let x = max(32 + msz.width + 12, bounds.width - dsz.width - 10)
        detail.draw(in: NSRect(x: x, y: (bounds.height - dsz.height) / 2, width: bounds.width - x - 6, height: dsz.height))
    }
}
