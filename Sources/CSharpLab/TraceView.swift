import AppKit
import CSharpInterp

/// Trace table.
/// Columns: one per variable (grouped by function), one per condition (True / False), and the output of the step.
/// One row per executed statement; values are shown AFTER the statement ran.
final class TraceView: NSView {
    override var isFlipped: Bool { true }
    var language: Language = .csharp { didSet { needsDisplay = true } }

    private struct VarColumn {
        let group: String
        let name: String
        var key: String { group + "\u{1}" + name }
        var width: CGFloat = 60
    }
    private struct CondColumn {
        let id: Int
        let line: Int
        let kind: String
        var width: CGFloat = 70
    }
    private struct Row {
        enum Kind { case start, normal, end, error }
        let kind: Kind
        let line: Int?
        let values: [String: String]
        let conds: [Int: Bool]
        let output: String
        var changed: Set<String>
    }

    private var varCols: [VarColumn] = []
    private var groupOrder: [String] = []
    private var condCols: [CondColumn] = []
    private var rows: [Row] = []
    private var lines: [String] = []
    private var lastLine: Int? = nil
    private var lastSnapLine: Int? = nil
    private var truncated = false
    private let maxRows = 400
    private var outputW: CGFloat = 120

    private let groupH: CGFloat = 26
    private let nameH: CGFloat = 24
    private let rowH: CGFloat = 24
    private let pad: CGFloat = 8
    private let numW: CGFloat = 28
    private let lineW: CGFloat = 38
    private let instrW: CGFloat = 128

    private let canvas = dynamicColor(light: NSColor(white: 0.985, alpha: 1), dark: NSColor(white: 0.11, alpha: 1))
    private let card = dynamicColor(light: .white, dark: NSColor(white: 0.16, alpha: 1))
    private let stripe = dynamicColor(light: NSColor(white: 0.96, alpha: 1), dark: NSColor(white: 0.19, alpha: 1))
    private let changedBg = dynamicColor(light: NSColor(red: 1.0, green: 0.93, blue: 0.55, alpha: 1), dark: NSColor(red: 0.42, green: 0.36, blue: 0.08, alpha: 1))
    private let headBg = dynamicColor(light: NSColor(white: 0.93, alpha: 1), dark: NSColor(white: 0.22, alpha: 1))
    private let trueColor = dynamicColor(light: NSColor(red: 0.05, green: 0.50, blue: 0.20, alpha: 1), dark: NSColor(red: 0.45, green: 0.85, blue: 0.55, alpha: 1))
    private let falseColor = dynamicColor(light: NSColor(red: 0.78, green: 0.15, blue: 0.15, alpha: 1), dark: NSColor(red: 1.0, green: 0.50, blue: 0.48, alpha: 1))

    override init(frame frameRect: NSRect) { super.init(frame: frameRect) }
    required init?(coder: NSCoder) { fatalError() }

    override func viewDidMoveToSuperview() {
        super.viewDidMoveToSuperview()
        guard let clip = enclosingScrollView?.contentView else { return }
        clip.postsBoundsChangedNotifications = true
        clip.postsFrameChangedNotifications = true
        clip.copiesOnScroll = false
        NotificationCenter.default.addObserver(self, selector: #selector(scrolled), name: NSView.boundsDidChangeNotification, object: clip)
        NotificationCenter.default.addObserver(self, selector: #selector(scrolled), name: NSView.frameDidChangeNotification, object: clip)
    }

    @objc private func scrolled() { relayout(); needsDisplay = true }

    // MARK: Data

    func reset(sourceLines: [String]) {
        varCols = []; groupOrder = []; condCols = []; rows = []
        lines = sourceLines
        lastLine = nil; lastSnapLine = nil
        truncated = false
        relayout()
        needsDisplay = true
    }

    func markTruncated() {
        truncated = true
        relayout()
        needsDisplay = true
    }

    private func text(for v: MemValue, in snap: MemSnapshot) -> String {
        switch v {
        case .text(let t): return t
        case .unassigned: return "?"
        case .ref(let id):
            guard let o = snap.heap.first(where: { $0.id == id }) else { return "#\(id)" }
            if o.kind == .array {
                let shown = o.rows.prefix(8).map { r -> String in
                    if case .text(let t) = r.value { return t }
                    if case .ref(let x) = r.value { return "#\(x)" }
                    return "?"
                }
                return "[" + shown.joined(separator: ", ") + (o.rows.count > 8 ? ", …" : "") + "]"
            }
            return "\(o.title) #\(id)"
        }
    }

    func add(_ snap: MemSnapshot) {
        let isEnd = snap.note?.contains("בסוף") == true
        let isError = snap.note?.contains("שגיאה") == true
        // the pause at the closing brace and the end snapshot show the same thing
        if isEnd, lastSnapLine == snap.line { return }

        var vals: [String: String] = [:]
        func take(_ frames: [MemFrame]) {
            for f in frames {
                for v in f.vars where v.name != "this" && !(v.name == "args" && f.title.lowercased().hasPrefix("main")) {
                    let col = VarColumn(group: f.title, name: v.name)
                    if !varCols.contains(where: { $0.key == col.key }) {
                        if !groupOrder.contains(f.title) { groupOrder.append(f.title) }
                        varCols.append(col)
                    }
                    vals[col.key] = text(for: v.value, in: snap)
                }
            }
        }
        take(snap.frames)
        take(snap.statics)

        var conds: [Int: Bool] = [:]
        for c in snap.conds {
            if !condCols.contains(where: { $0.id == c.id }) { condCols.append(CondColumn(id: c.id, line: c.line, kind: c.kind)) }
            conds[c.id] = c.result
        }

        var changed = Set<String>()
        if let p = rows.last?.values { for (k, v) in vals where p[k] != v { changed.insert(k) } }

        let kind: Row.Kind
        var line: Int? = lastLine
        if rows.isEmpty { kind = .start; line = nil }
        else if isError { kind = .error; line = snap.line }
        else if isEnd { kind = .end; line = nil }
        else { kind = .normal }
        rows.append(Row(kind: kind, line: line, values: vals, conds: conds, output: snap.output, changed: changed))
        if rows.count > maxRows { rows.removeFirst() }
        lastLine = snap.line
        lastSnapLine = snap.line
        relayout()
        needsDisplay = true
        scrollToLatest()
    }

    private func scrollToLatest() {
        let y = groupH + nameH + CGFloat(rows.count) * rowH
        scroll(NSPoint(x: enclosingScrollView?.contentView.bounds.origin.x ?? 0,
                       y: max(0, y - (enclosingScrollView?.contentSize.height ?? 300) + 30)))
    }

    // MARK: Condition headers

    /// The condition as the student wrote it, taken from the source line.
    private func conditionTitle(_ c: CondColumn) -> String {
        guard c.line >= 1, c.line <= lines.count else { return "תנאי (שורה \(c.line))" }
        let src = lines[c.line - 1]
        if c.kind == "?:" {
            guard let q = src.firstIndex(of: "?") else { return "?:" }
            var left = Array(src[..<q])
            // drop everything up to the last plain "=" (assignment) or "return"
            var cut = 0
            for (i, ch) in left.enumerated() where ch == "=" {
                let prev: Character = i > 0 ? left[i - 1] : " "
                let next: Character = i + 1 < left.count ? left[i + 1] : " "
                if !"=<>!+-*/%".contains(prev), next != "=" { cut = i + 1 }
            }
            left = Array(left[cut...])
            var s = String(left).trimmingCharacters(in: .whitespaces)
            if s.hasPrefix("return ") { s = String(s.dropFirst(7)) }
            return s.isEmpty ? "?:" : s
        }
        let keyword = c.kind == "do" ? "while" : c.kind
        guard let r = src.range(of: "\\b\(keyword)\\s*\\(", options: .regularExpression) else { return "תנאי (שורה \(c.line))" }
        var depth = 0
        var content = ""
        var started = false
        for ch in src[src.index(before: r.upperBound)...] {
            if ch == "(" { depth += 1; if depth == 1 { started = true; continue } }
            if ch == ")" { depth -= 1; if depth == 0 { break } }
            if started { content.append(ch) }
        }
        if c.kind == "for" {
            var parts: [String] = [""]
            var d = 0
            for ch in content {
                if "([{".contains(ch) { d += 1 } else if ")]}".contains(ch) { d -= 1 }
                if ch == ";" && d == 0 { parts.append("") } else { parts[parts.count - 1].append(ch) }
            }
            let cond = parts.count > 1 ? parts[1].trimmingCharacters(in: .whitespaces) : ""
            return cond.isEmpty ? "true" : cond
        }
        return content.trimmingCharacters(in: .whitespaces)
    }

    // MARK: Layout

    private func orderedVarColumns() -> [VarColumn] {
        varCols.enumerated().sorted { a, b in
            let ga = groupOrder.firstIndex(of: a.element.group) ?? 0, gb = groupOrder.firstIndex(of: b.element.group) ?? 0
            return ga != gb ? ga < gb : a.offset < b.offset
        }.map { $0.element }
    }

    private func measure(_ s: String, _ font: NSFont) -> CGFloat {
        NSAttributedString(string: s, attributes: [.font: font]).size().width
    }

    private func relayout() {
        let mono = NSFont.monospacedSystemFont(ofSize: 12, weight: .regular)
        let bold = NSFont.monospacedSystemFont(ofSize: 12, weight: .semibold)
        for i in varCols.indices {
            var w = measure(varCols[i].name, bold) + 20
            for r in rows { if let v = r.values[varCols[i].key] { w = max(w, measure(v, mono) + 18) } }
            varCols[i].width = min(200, max(46, w - 4))
        }
        for i in condCols.indices {
            condCols[i].width = min(150, max(62, measure(conditionTitle(condCols[i]), bold) + 16))
        }
        var ow: CGFloat = measure("פלט", bold) + 24
        for r in rows where !r.output.isEmpty { ow = max(ow, measure(display(r.output), mono) + 18) }
        outputW = min(260, max(96, ow))

        var total = pad + numW + lineW + instrW + outputW
        for c in varCols { total += c.width }
        for c in condCols { total += c.width }
        let visible = enclosingScrollView?.contentSize ?? NSSize(width: 480, height: 300)
        let h = groupH + nameH + CGFloat(rows.count) * rowH + (truncated ? 28 : 0) + 20
        let size = NSSize(width: max(visible.width, total + pad), height: max(visible.height, h))
        if frame.size != size { setFrameSize(size) }
    }

    private func display(_ out: String) -> String {
        out.replacingOccurrences(of: "\n", with: "↵")
    }

    // MARK: Drawing

    override func draw(_ dirtyRect: NSRect) {
        canvas.setFill()
        bounds.fill()
        let vcols = orderedVarColumns()
        let mono = NSFont.monospacedSystemFont(ofSize: 12, weight: .regular)
        let monoBold = NSFont.monospacedSystemFont(ofSize: 12, weight: .semibold)
        let small = NSFont.systemFont(ofSize: 11, weight: .semibold)

        if rows.isEmpty {
            let hint = "טבלת מעקב: שורה לכל פקודה שבוצעה, עם עמודה לכל משתנה, לכל תנאי (True / False) ולפלט.\nלחץ על \"הרץ\" או \"הרץ בשלבים\" כדי למלא אותה."
            NSAttributedString(string: hint,
                               attributes: [.font: NSFont.systemFont(ofSize: 13), .foregroundColor: NSColor.tertiaryLabelColor])
                .draw(in: NSRect(x: 14, y: 60, width: bounds.width - 28, height: 70))
            return
        }

        // x positions
        let leftW = pad + numW + lineW + instrW
        var vx: [CGFloat] = []
        var x = leftW
        for c in vcols { vx.append(x); x += c.width }
        let condStart = x
        var cx: [CGFloat] = []
        for c in condCols { cx.append(x); x += c.width }
        let outX = x
        let tableRight = outX + outputW

        // rows
        let firstY = groupH + nameH
        for (i, r) in rows.enumerated() {
            let y = firstY + CGFloat(i) * rowH
            if y + rowH < dirtyRect.minY || y > dirtyRect.maxY { continue }
            ((i % 2 == 0) ? card : stripe).setFill()
            NSRect(x: pad, y: y, width: tableRight - pad, height: rowH).fill()
            for (ci, c) in vcols.enumerated() where r.changed.contains(c.key) {
                changedBg.setFill()
                NSRect(x: vx[ci], y: y, width: c.width, height: rowH).fill()
            }
            let ty = y + (rowH - 15) / 2
            func put(_ s: String, _ font: NSFont, _ color: NSColor, x: CGFloat, w: CGFloat, align: NSTextAlignment = .left) {
                let p = NSMutableParagraphStyle()
                p.lineBreakMode = .byTruncatingTail
                p.alignment = align
                NSAttributedString(string: s, attributes: [.font: font, .foregroundColor: color, .paragraphStyle: p])
                    .draw(with: NSRect(x: x, y: ty, width: w, height: 16), options: [.usesLineFragmentOrigin, .truncatesLastVisibleLine])
            }
            put("\(i + 1)", mono, .secondaryLabelColor, x: pad + 4, w: numW - 8, align: .right)
            switch r.kind {
            case .start:
                put("התחלה", NSFont.systemFont(ofSize: 12, weight: .medium), .secondaryLabelColor, x: pad + numW + 6, w: lineW + instrW - 10)
            case .end:
                put("■ סוף התוכנית", NSFont.systemFont(ofSize: 12, weight: .medium), .systemGreen, x: pad + numW + 6, w: lineW + instrW - 10)
            case .error, .normal:
                if let ln = r.line {
                    put(r.kind == .error ? "⚠ \(ln)" : "\(ln)", mono, r.kind == .error ? .systemRed : .secondaryLabelColor,
                        x: pad + numW + 4, w: lineW - 8, align: .right)
                    if ln >= 1, ln <= lines.count {
                        let src = lines[ln - 1].trimmingCharacters(in: .whitespaces)
                        put(r.kind == .error ? "שגיאה כאן: " + src : src, mono, r.kind == .error ? .systemRed : .labelColor,
                            x: pad + numW + lineW + 4, w: instrW - 10)
                    }
                }
            }
            for (ci, c) in vcols.enumerated() {
                guard let v = r.values[c.key] else { continue }
                let isChanged = r.changed.contains(c.key)
                let color: NSColor = v == "null" ? .tertiaryLabelColor : (v.hasPrefix("\"") ? .systemRed : .labelColor)
                put(v, isChanged ? monoBold : mono, color, x: vx[ci] + 6, w: c.width - 10)
            }
            for (ci, c) in condCols.enumerated() {
                guard let res = r.conds[c.id] else { continue }
                (res ? trueColor : falseColor).withAlphaComponent(0.14).setFill()
                NSRect(x: cx[ci], y: y, width: c.width, height: rowH).fill()
                put(res ? "True" : "False", monoBold, res ? trueColor : falseColor, x: cx[ci], w: c.width, align: .center)
            }
            if !r.output.isEmpty {
                put(display(r.output), mono, .labelColor, x: outX + 6, w: outputW - 10)
            }
            if i == rows.count - 1 {
                NSColor.controlAccentColor.setFill()
                NSRect(x: pad, y: y, width: 3, height: rowH).fill()
            }
        }
        if truncated {
            NSAttributedString(string: "… הטבלה נעצרה אחרי \(rows.count) צעדים. השתמש ב\"הרץ בשלבים\" כדי לראות כל צעד.",
                               attributes: [.font: NSFont.systemFont(ofSize: 11), .foregroundColor: NSColor.secondaryLabelColor])
                .draw(at: NSPoint(x: pad + 6, y: firstY + CGFloat(rows.count) * rowH + 6))
        }

        // vertical grid lines
        NSColor.separatorColor.setFill()
        let gridBottom = firstY + CGFloat(rows.count) * rowH
        func vline(_ x: CGFloat) { NSRect(x: x, y: groupH, width: 0.5, height: gridBottom - groupH).fill() }
        vline(pad + numW); vline(pad + numW + lineW); vline(leftW)
        for (ci, c) in vcols.enumerated() { vline(vx[ci] + c.width - 0.5) }
        if !condCols.isEmpty { vline(condStart - 0.5) }
        for (ci, c) in condCols.enumerated() { vline(cx[ci] + c.width - 0.5) }
        vline(outX - 0.5)

        // sticky header (drawn last, at the top of the visible area)
        let top = visibleRect.minY
        headBg.setFill()
        NSRect(x: pad, y: top, width: tableRight - pad, height: groupH + nameH).fill()
        func head(_ s: String, _ font: NSFont, _ color: NSColor, x: CGFloat, y: CGFloat, w: CGFloat, align: NSTextAlignment = .left) {
            let p = NSMutableParagraphStyle(); p.lineBreakMode = .byTruncatingTail; p.alignment = align
            NSAttributedString(string: s, attributes: [.font: font, .foregroundColor: color, .paragraphStyle: p])
                .draw(with: NSRect(x: x, y: y, width: w, height: 16), options: [.usesLineFragmentOrigin, .truncatesLastVisibleLine])
        }
        head("#", small, .secondaryLabelColor, x: pad + 4, y: top + groupH + 4, w: numW - 8, align: .right)
        head("שורה", small, .secondaryLabelColor, x: pad + numW + 4, y: top + groupH + 4, w: lineW - 8, align: .right)
        head("הפקודה שבוצעה", small, .secondaryLabelColor, x: pad + numW + lineW + 6, y: top + groupH + 4, w: instrW - 10)
        let groupFont = NSFont.systemFont(ofSize: 11, weight: .bold)
        // variable groups
        var gi = 0
        while gi < vcols.count {
            let g = vcols[gi].group
            var gj = gi
            var w: CGFloat = 0
            while gj < vcols.count, vcols[gj].group == g { w += vcols[gj].width; gj += 1 }
            NSColor.systemBlue.withAlphaComponent(0.18).setFill()
            NSRect(x: vx[gi], y: top, width: w, height: groupH).fill()
            head(language == .java && g == "Main()" ? "main()" : g, groupFont, .labelColor, x: vx[gi] + 6, y: top + 5, w: w - 10)
            gi = gj
        }
        for (ci, c) in vcols.enumerated() { head(c.name, monoBold, .labelColor, x: vx[ci] + 6, y: top + groupH + 3, w: c.width - 10) }
        // conditions
        if !condCols.isEmpty {
            NSColor.systemOrange.withAlphaComponent(0.22).setFill()
            NSRect(x: condStart, y: top, width: outX - condStart, height: groupH).fill()
            head("תנאים", groupFont, .labelColor, x: condStart + 6, y: top + 5, w: outX - condStart - 10)
            for (ci, c) in condCols.enumerated() {
                head(conditionTitle(c), monoBold, .labelColor, x: cx[ci] + 6, y: top + groupH + 3, w: c.width - 10)
            }
        }
        // output
        NSColor.systemGreen.withAlphaComponent(0.2).setFill()
        NSRect(x: outX, y: top, width: outputW, height: groupH).fill()
        head("פלט", groupFont, .labelColor, x: outX + 6, y: top + 5, w: outputW - 10)
        head("פלט של הפקודה", small, .secondaryLabelColor, x: outX + 6, y: top + groupH + 4, w: outputW - 10)
        NSColor.separatorColor.setFill()
        NSRect(x: pad, y: top + groupH + nameH - 0.5, width: tableRight - pad, height: 0.5).fill()
    }
}
