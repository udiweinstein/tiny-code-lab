import AppKit
import CSharpInterp

/// Draws the call stack (left) and the heap (right) with arrows from references to objects.
final class MemoryView: NSView {
    override var isFlipped: Bool { true }

    private var snapshot: MemSnapshot?
    private var previous: [String: MemValue] = [:]
    private var previousHeap: Set<Int> = []
    private var changed: Set<String> = []
    private var newHeap: Set<Int> = []

    private struct Box {
        var rect: NSRect
        var title: String
        var tint: NSColor
        var rows: [MemVar]
        var heapID: Int?
        var emphasize = false
        var isNew = false
        var emptyText: String? = nil
    }
    private var stackBoxes: [Box] = []
    private var staticBoxes: [Box] = []
    private var heapBoxes: [Box] = []
    private var stackHeaderY: CGFloat = 0
    private var staticHeaderY: CGFloat? = nil
    private var heapX: CGFloat = 0
    private var colW: CGFloat = 200

    private let pad: CGFloat = 12
    private let headerH: CGFloat = 24
    private let titleH: CGFloat = 26
    private let rowH: CGFloat = 23
    private let gapY: CGFloat = 12
    private let gapX: CGFloat = 52
    var fontSize: CGFloat = 12 { didSet { needsDisplay = true } }
    var language: Language = .csharp { didSet { needsDisplay = true } }

    /// Types are stored C#-style; Java shows String / boolean.
    private func typeLabel(_ t: String) -> String {
        guard language == .java else { return t }
        let parts = t.split(separator: "[", maxSplits: 1, omittingEmptySubsequences: false)
        var base = String(parts[0])
        if base == "string" { base = "String" } else if base == "bool" { base = "boolean" }
        return parts.count > 1 ? base + "[" + parts[1] : base
    }

    private let cardBg = dynamicColor(light: .white, dark: NSColor(white: 0.17, alpha: 1))
    private let canvasBg = dynamicColor(light: NSColor(white: 0.965, alpha: 1), dark: NSColor(white: 0.12, alpha: 1))
    private let changedBg = dynamicColor(light: NSColor(red: 1.0, green: 0.93, blue: 0.55, alpha: 1), dark: NSColor(red: 0.42, green: 0.36, blue: 0.08, alpha: 1))
    private let arrowColor = dynamicColor(light: NSColor(red: 0.35, green: 0.25, blue: 0.75, alpha: 0.9), dark: NSColor(red: 0.62, green: 0.55, blue: 1.0, alpha: 0.95))

    override init(frame frameRect: NSRect) {
        super.init(frame: frameRect)
    }
    required init?(coder: NSCoder) { fatalError() }

    override func viewDidMoveToSuperview() {
        super.viewDidMoveToSuperview()
        enclosingScrollView?.contentView.postsFrameChangedNotifications = true
        if let clip = enclosingScrollView?.contentView {
            NotificationCenter.default.addObserver(self, selector: #selector(superviewResized), name: NSView.frameDidChangeNotification, object: clip)
        }
    }

    @objc private func superviewResized() { relayout(); needsDisplay = true }

    // MARK: Updating

    func reset() {
        snapshot = nil
        previous = [:]
        previousHeap = []
        changed = []
        newHeap = []
        relayout()
        needsDisplay = true
    }

    func update(_ snap: MemSnapshot, highlight: Bool = true) {
        var cur: [String: MemValue] = [:]
        for f in snap.frames { for v in f.vars { cur[v.key] = v.value } }
        for f in snap.statics { for v in f.vars { cur[v.key] = v.value } }
        for h in snap.heap { for v in h.rows { cur[v.key] = v.value } }
        changed = highlight ? Set(cur.filter { previous[$0.key] != $0.value }.map { $0.key }) : []
        let ids = Set(snap.heap.map { $0.id })
        newHeap = (previous.isEmpty || !highlight) ? [] : ids.subtracting(previousHeap)
        previous = cur
        previousHeap = ids
        snapshot = snap
        relayout()
        needsDisplay = true
    }

    // MARK: Layout

    private func boxHeight(_ rows: Int) -> CGFloat { titleH + CGFloat(max(rows, 1)) * rowH + 4 }

    private func relayout() {
        let avail = max(enclosingScrollView?.contentSize.width ?? 480, 420)
        colW = min(300, max(150, (avail - 2 * pad - gapX) / 2))
        let stackX = pad
        heapX = pad + colW + gapX
        stackBoxes = []; staticBoxes = []; heapBoxes = []
        staticHeaderY = nil
        var y = pad + headerH
        if let s = snapshot {
            for (i, f) in s.frames.enumerated().reversed() {
                let h = boxHeight(f.vars.count)
                var b = Box(rect: NSRect(x: stackX, y: y, width: colW, height: h), title: f.title,
                            tint: NSColor.systemBlue.withAlphaComponent(i == s.frames.count - 1 ? 0.38 : 0.2), rows: f.vars,
                            heapID: nil, emphasize: i == s.frames.count - 1)
                if f.vars.isEmpty { b.emptyText = "(אין משתנים)" }
                stackBoxes.append(b)
                y += h + gapY
            }
            if !s.statics.isEmpty {
                y += 6
                staticHeaderY = y
                y += headerH
                for f in s.statics {
                    let h = boxHeight(f.vars.count)
                    staticBoxes.append(Box(rect: NSRect(x: stackX, y: y, width: colW, height: h), title: f.title,
                                           tint: NSColor.systemGray.withAlphaComponent(0.25), rows: f.vars, heapID: nil))
                    y += h + gapY
                }
            }
        }
        var hy = pad + headerH
        if let s = snapshot {
            for o in s.heap {
                let h = boxHeight(o.rows.count)
                let tint: NSColor = o.kind == .array ? .systemOrange : .systemGreen
                var b = Box(rect: NSRect(x: heapX, y: hy, width: colW, height: h), title: "\(typeLabel(o.title))   #\(o.id)",
                            tint: tint.withAlphaComponent(newHeap.contains(o.id) ? 0.45 : 0.2), rows: o.rows, heapID: o.id,
                            emphasize: false, isNew: newHeap.contains(o.id))
                if o.rows.isEmpty { b.emptyText = o.kind == .random ? "(מחולל מספרים)" : "(ריק)" }
                heapBoxes.append(b)
                hy += h + gapY
            }
        }
        let visible = enclosingScrollView?.contentSize ?? NSSize(width: avail, height: 300)
        let total = NSSize(width: max(visible.width, heapX + colW + pad), height: max(visible.height, max(y, hy) + pad))
        if frame.size != total { setFrameSize(total) }
    }

    // MARK: Drawing

    override func draw(_ dirtyRect: NSRect) {
        canvasBg.setFill()
        bounds.fill()

        func header(_ text: String, x: CGFloat, y: CGFloat) {
            NSAttributedString(string: text, attributes: [
                .font: NSFont.systemFont(ofSize: 12, weight: .bold), .foregroundColor: NSColor.secondaryLabelColor,
            ]).draw(at: NSPoint(x: x, y: y + 3))
        }
        header("מחסנית (Stack)", x: pad, y: pad)
        header("ערימה (Heap)", x: heapX, y: pad)
        if let y = staticHeaderY { header("משתנים סטטיים", x: pad, y: y) }

        guard let snap = snapshot else {
            let msg = NSAttributedString(string: "לחץ על \"בשלבים\" כדי לראות איך המחסנית והערימה משתנות\nבכל צעד של התוכנית",
                                         attributes: [.font: NSFont.systemFont(ofSize: 13), .foregroundColor: NSColor.tertiaryLabelColor])
            msg.draw(in: NSRect(x: pad, y: pad + 60, width: bounds.width - 2 * pad, height: 60))
            return
        }
        if heapBoxes.isEmpty {
            NSAttributedString(string: "(אין אובייקטים בערימה)", attributes: [
                .font: NSFont.systemFont(ofSize: 12), .foregroundColor: NSColor.tertiaryLabelColor,
            ]).draw(at: NSPoint(x: heapX, y: pad + headerH + 4))
        }

        var heapRects: [Int: NSRect] = [:]
        for b in heapBoxes { if let id = b.heapID { heapRects[id] = b.rect } }
        var arrows: [(NSPoint, Int)] = []

        for b in stackBoxes + staticBoxes + heapBoxes { drawBox(b, arrows: &arrows) }
        for (p, id) in arrows { drawArrow(from: p, to: heapRects[id]) }

        // step counter in the corner
        let stepText = NSAttributedString(string: snap.note ?? "צעד \(snap.step)", attributes: [
            .font: NSFont.monospacedDigitSystemFont(ofSize: 11, weight: .medium), .foregroundColor: NSColor.tertiaryLabelColor,
        ])
        stepText.draw(at: NSPoint(x: bounds.width - stepText.size().width - 10, y: pad + 4))
    }

    private func drawBox(_ b: Box, arrows: inout [(NSPoint, Int)]) {
        let r = b.rect
        let path = NSBezierPath(roundedRect: r, xRadius: 7, yRadius: 7)
        cardBg.setFill()
        path.fill()

        NSGraphicsContext.saveGraphicsState()
        path.addClip()
        b.tint.setFill()
        NSRect(x: r.minX, y: r.minY, width: r.width, height: titleH).fill()
        for (i, v) in b.rows.enumerated() where changed.contains(v.key) {
            changedBg.setFill()
            NSRect(x: r.minX, y: r.minY + titleH + CGFloat(i) * rowH, width: r.width, height: rowH).fill()
        }
        NSColor.separatorColor.setFill()
        for i in 0...b.rows.count where i > 0 {
            NSRect(x: r.minX, y: r.minY + titleH + CGFloat(i) * rowH - 0.5, width: r.width, height: 0.5).fill()
        }
        NSGraphicsContext.restoreGraphicsState()

        (b.emphasize ? NSColor.systemBlue : NSColor.separatorColor).setStroke()
        path.lineWidth = b.emphasize ? 1.5 : 1
        path.stroke()

        let titleAttrs: [NSAttributedString.Key: Any] = [
            .font: NSFont.monospacedSystemFont(ofSize: fontSize, weight: .bold), .foregroundColor: NSColor.labelColor,
        ]
        drawText(NSAttributedString(string: language == .java && b.title == "Main()" ? "main()" : b.title, attributes: titleAttrs),
                 in: NSRect(x: r.minX + 8, y: r.minY + (titleH - fontSize - 4) / 2, width: r.width - 16, height: titleH))

        if let e = b.emptyText, b.rows.isEmpty {
            drawText(NSAttributedString(string: e, attributes: [.font: NSFont.systemFont(ofSize: 11), .foregroundColor: NSColor.tertiaryLabelColor]),
                     in: NSRect(x: r.minX + 8, y: r.minY + titleH + 5, width: r.width - 16, height: rowH))
            return
        }

        let mono = NSFont.monospacedSystemFont(ofSize: fontSize, weight: .regular)
        for (i, v) in b.rows.enumerated() {
            let ry = r.minY + titleH + CGFloat(i) * rowH
            let textY = ry + (rowH - fontSize - 3) / 2
            let left = NSMutableAttributedString()
            if !v.type.isEmpty {
                left.append(NSAttributedString(string: typeLabel(v.type) + " ", attributes: [.font: NSFont.systemFont(ofSize: fontSize - 1), .foregroundColor: NSColor.secondaryLabelColor]))
            }
            left.append(NSAttributedString(string: v.name, attributes: [.font: NSFont.monospacedSystemFont(ofSize: fontSize, weight: .semibold), .foregroundColor: NSColor.labelColor]))
            let leftW = (r.width - 16) * 0.5
            drawText(left, in: NSRect(x: r.minX + 8, y: textY, width: leftW, height: rowH))

            let valueArea = NSRect(x: r.minX + 8 + leftW, y: textY, width: r.width - 16 - leftW, height: rowH)
            switch v.value {
            case .text(let t):
                let isNull = t == "null"
                let color: NSColor = isNull ? .tertiaryLabelColor : (t.hasPrefix("\"") ? .systemRed : .labelColor)
                let s = NSAttributedString(string: t, attributes: [.font: mono, .foregroundColor: color])
                let w = min(s.size().width, valueArea.width)
                drawText(s, in: NSRect(x: valueArea.maxX - w, y: textY, width: w, height: rowH))
            case .unassigned:
                let s = NSAttributedString(string: "?", attributes: [.font: mono, .foregroundColor: NSColor.tertiaryLabelColor])
                drawText(s, in: NSRect(x: valueArea.maxX - s.size().width, y: textY, width: 20, height: rowH))
            case .ref(let id):
                let cy = ry + rowH / 2
                let cx = r.maxX - 14
                arrowColor.setFill()
                NSBezierPath(ovalIn: NSRect(x: cx - 4, y: cy - 4, width: 8, height: 8)).fill()
                let s = NSAttributedString(string: "#\(id)", attributes: [.font: NSFont.monospacedSystemFont(ofSize: fontSize - 1, weight: .medium), .foregroundColor: arrowColor])
                drawText(s, in: NSRect(x: cx - 8 - s.size().width, y: textY, width: s.size().width + 2, height: rowH))
                arrows.append((NSPoint(x: cx + 4, y: cy), id))
            }
        }
    }

    private func drawText(_ s: NSAttributedString, in rect: NSRect) {
        let m = NSMutableAttributedString(attributedString: s)
        let p = NSMutableParagraphStyle()
        p.lineBreakMode = .byTruncatingTail
        m.addAttribute(.paragraphStyle, value: p, range: NSRange(location: 0, length: m.length))
        m.draw(with: rect, options: [.usesLineFragmentOrigin, .truncatesLastVisibleLine])
    }

    private func drawArrow(from p: NSPoint, to target: NSRect?) {
        guard let t = target else { return }
        let end = NSPoint(x: t.minX, y: t.minY + titleH / 2)
        let path = NSBezierPath()
        path.move(to: p)
        let dx = max(36, abs(end.x - p.x) * 0.5)
        path.curve(to: end, controlPoint1: NSPoint(x: p.x + dx, y: p.y), controlPoint2: NSPoint(x: end.x - dx, y: end.y))
        arrowColor.setStroke()
        path.lineWidth = 1.6
        path.lineCapStyle = .round
        path.stroke()
        let head = NSBezierPath()
        head.move(to: end)
        head.line(to: NSPoint(x: end.x - 9, y: end.y - 5))
        head.line(to: NSPoint(x: end.x - 9, y: end.y + 5))
        head.close()
        arrowColor.setFill()
        head.fill()
    }
}
