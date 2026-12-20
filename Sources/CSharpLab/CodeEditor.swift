import AppKit
import CSharpInterp

func dynamicColor(light: NSColor, dark: NSColor) -> NSColor {
    NSColor(name: nil) { appearance in
        appearance.bestMatch(from: [.darkAqua, .aqua]) == .darkAqua ? dark : light
    }
}

// MARK: - Text view with auto-indent

final class CodeTextView: NSTextView {
    let completion = CompletionController()
    var language: Language = .csharp { didSet { completion.language = language } }

    override init(frame frameRect: NSRect, textContainer container: NSTextContainer?) {
        super.init(frame: frameRect, textContainer: container)
        completion.textView = self
    }

    required init?(coder: NSCoder) { fatalError() }

    /// Replaces the word being typed (used when accepting a suggestion).
    func replaceWord(_ range: NSRange, with text: String, expandSnippet snippet: Bool) {
        super.insertText(text, replacementRange: range)
        if snippet { _ = expandSnippet() }
    }

    /// Inserts a multi-line snippet at the caret, indented like the current line.
    /// "¦" marks where the caret should end up.
    func insertSnippet(_ template: String) {
        let ns = string as NSString
        let sel = selectedRange()
        let lineRange = ns.lineRange(for: NSRange(location: sel.location, length: 0))
        let before = ns.substring(with: NSRange(location: lineRange.location, length: sel.location - lineRange.location))
        let indent = String(before.prefix(while: { $0 == " " || $0 == "\t" }))
        var lead = ""
        var at = sel
        if !before.trimmingCharacters(in: .whitespaces).isEmpty {
            // caret is after some code: start the snippet on a new line
            lead = "\n" + indent
        }
        let body = template.components(separatedBy: "\n").joined(separator: "\n" + indent)
        let full = lead + body
        let caretOffset = (full as NSString).range(of: "¦").location
        let text = full.replacingOccurrences(of: "¦", with: "")
        completion.hide()
        super.insertText(text, replacementRange: at)
        at.length = 0
        if caretOffset != NSNotFound { setSelectedRange(NSRange(location: sel.location + caretOffset, length: 0)) }
    }

    override func moveUp(_ sender: Any?) {
        if completion.isVisible { completion.move(-1) } else { super.moveUp(sender) }
    }

    override func moveDown(_ sender: Any?) {
        if completion.isVisible { completion.move(1) } else { super.moveDown(sender) }
    }

    override func cancelOperation(_ sender: Any?) {
        if completion.isVisible { completion.hide() } else { completion.update(force: true) }
    }

    override func keyDown(with event: NSEvent) {
        if event.modifierFlags.contains(.control), event.charactersIgnoringModifiers == " " {
            completion.update(force: true)
            return
        }
        // Windows-style Home/End: start/end of the line (Ctrl: start/end of the whole text), Shift extends the selection
        if event.keyCode == 115 || event.keyCode == 119 {
            let flags = event.modifierFlags
            let shift = flags.contains(.shift)
            let whole = flags.contains(.control) || flags.contains(.command)
            let home = event.keyCode == 115
            completion.hide()
            switch (home, whole, shift) {
            case (true, false, false): moveToBeginningOfLine(nil)
            case (true, false, true): moveToBeginningOfLineAndModifySelection(nil)
            case (true, true, false): moveToBeginningOfDocument(nil)
            case (true, true, true): moveToBeginningOfDocumentAndModifySelection(nil)
            case (false, false, false): moveToEndOfLine(nil)
            case (false, false, true): moveToEndOfLineAndModifySelection(nil)
            case (false, true, false): moveToEndOfDocument(nil)
            case (false, true, true): moveToEndOfDocumentAndModifySelection(nil)
            }
            scrollRangeToVisible(selectedRange())
            return
        }
        super.keyDown(with: event)
    }

    override func deleteBackward(_ sender: Any?) {
        super.deleteBackward(sender)
        if completion.isVisible { completion.update(force: false) }
    }

    override func mouseDown(with event: NSEvent) {
        completion.hide()
        super.mouseDown(with: event)
    }

    override func resignFirstResponder() -> Bool {
        completion.hide()
        return super.resignFirstResponder()
    }

    /// Set by the app: finds a ready-made-code entry whose "command" is the given word.
    var commandLookup: ((String) -> SnippetRecord?)?
    var onCommand: ((SnippetRecord) -> Void)?

    /// word + Tab -> the ready-made code whose command is that word (replaces the word).
    func expandCommand() -> Bool {
        let sel = selectedRange()
        guard sel.length == 0, let lookup = commandLookup else { return false }
        let ns = string as NSString
        var start = sel.location
        while start > 0, let u = Unicode.Scalar(ns.character(at: start - 1)), u.properties.isAlphabetic || u == "_" || ("0"..."9").contains(u) {
            start -= 1
        }
        guard start < sel.location else { return false }
        if start > 0, ns.character(at: start - 1) == 46 { return false } // after a dot
        let range = NSRange(location: start, length: sel.location - start)
        guard let rec = lookup(ns.substring(with: range)) else { return false }
        completion.hide()
        super.insertText("", replacementRange: range)
        onCommand?(rec)
        return true
    }

    override func insertTab(_ sender: Any?) {
        if expandCommand() { return }
        if completion.isVisible { completion.accept(); return }
        if expandSnippet() { return }
        super.insertText("    ", replacementRange: selectedRange())
    }

    /// cw + Tab -> Console.WriteLine();   cr + Tab -> Console.ReadLine();
    func expandSnippet() -> Bool {
        let sel = selectedRange()
        guard sel.length == 0 else { return false }
        let ns = string as NSString
        var start = sel.location
        while start > 0, let u = Unicode.Scalar(ns.character(at: start - 1)), u.properties.isAlphabetic || u == "_" || ("0"..."9").contains(u) {
            start -= 1
        }
        let word = ns.substring(with: NSRange(location: start, length: sel.location - start)).lowercased()
        let isJava = language == .java
        guard word == "cw" || word == "cr" || (isJava && word == "sout") else { return false }
        if start > 0, ns.character(at: start - 1) == 46 { return false } // after a dot
        let range = NSRange(location: start, length: sel.location - start)
        if word == "cw" || word == "sout" {
            let call = isJava ? "System.out.println(" : "Console.WriteLine("
            super.insertText(call + ");", replacementRange: range)
            setSelectedRange(NSRange(location: start + call.count, length: 0))
        } else {
            let lineStart = ns.lineRange(for: NSRange(location: start, length: 0)).location
            let before = ns.substring(with: NSRange(location: lineStart, length: start - lineStart)).trimmingCharacters(in: .whitespaces)
            let inExpression = before.hasSuffix("(") || before.hasSuffix("+")
            let read = isJava ? "sc.nextLine()" : "Console.ReadLine()"
            super.insertText(inExpression ? read : read + ";", replacementRange: range)
        }
        return true
    }

    override func insertNewline(_ sender: Any?) {
        if completion.isVisible { completion.accept(); return }
        let ns = string as NSString
        let sel = selectedRange()
        let loc = sel.location
        let lineStart = ns.lineRange(for: NSRange(location: loc, length: 0)).location
        let before = ns.substring(with: NSRange(location: lineStart, length: loc - lineStart))
        let indent = String(before.prefix(while: { $0 == " " || $0 == "\t" }))
        let trimmed = before.trimmingCharacters(in: .whitespaces)
        let extra = trimmed.hasSuffix("{") ? "    " : ""
        let nextChar = (loc + sel.length < ns.length) ? ns.substring(with: NSRange(location: loc + sel.length, length: 1)) : ""
        if trimmed.hasSuffix("{") && nextChar == "}" {
            let text = "\n" + indent + extra + "\n" + indent
            super.insertText(text, replacementRange: sel)
            setSelectedRange(NSRange(location: loc + 1 + indent.count + extra.count, length: 0))
        } else {
            super.insertText("\n" + indent + extra, replacementRange: sel)
        }
    }

    override func insertText(_ string: Any, replacementRange: NSRange) {
        if let s = string as? String, s == "}", selectedRange().length == 0 {
            let ns = self.string as NSString
            let loc = selectedRange().location
            let lineStart = ns.lineRange(for: NSRange(location: loc, length: 0)).location
            let before = ns.substring(with: NSRange(location: lineStart, length: loc - lineStart))
            if before.count >= 4, before.allSatisfy({ $0 == " " }) {
                super.insertText("}", replacementRange: NSRange(location: loc - 4, length: 4))
                completion.hide()
                return
            }
        }
        super.insertText(string, replacementRange: replacementRange)
        completion.afterTyping((string as? String) ?? "")
    }
}

// MARK: - Line numbers

final class LineNumberRuler: NSRulerView {
    weak var tv: NSTextView?
    var fontSize: CGFloat = 12 { didSet { needsDisplay = true } }
    var currentLine: Int? { didSet { needsDisplay = true } }

    init(scrollView: NSScrollView, textView: NSTextView) {
        tv = textView
        super.init(scrollView: scrollView, orientation: .verticalRuler)
        clientView = textView
        ruleThickness = 44
        NotificationCenter.default.addObserver(self, selector: #selector(refresh), name: NSText.didChangeNotification, object: textView)
        scrollView.contentView.postsBoundsChangedNotifications = true
        NotificationCenter.default.addObserver(self, selector: #selector(refresh), name: NSView.boundsDidChangeNotification, object: scrollView.contentView)
    }

    required init(coder: NSCoder) { fatalError() }

    @objc func refresh() { needsDisplay = true }

    override func drawHashMarksAndLabels(in rect: NSRect) {
        guard let tv = tv, let lm = tv.layoutManager, let tc = tv.textContainer else { return }
        dynamicColor(light: NSColor(white: 0.96, alpha: 1), dark: NSColor(white: 0.14, alpha: 1)).setFill()
        bounds.fill()
        let attrs: [NSAttributedString.Key: Any] = [
            .font: NSFont.monospacedDigitSystemFont(ofSize: max(10, fontSize - 2), weight: .regular),
            .foregroundColor: NSColor.secondaryLabelColor,
        ]
        let text = tv.string as NSString
        let visible = tv.visibleRect
        let glyphRange = lm.glyphRange(forBoundingRect: visible, in: tc)
        let charRange = lm.characterRange(forGlyphRange: glyphRange, actualGlyphRange: nil)
        var i = text.lineRange(for: NSRange(location: min(charRange.location, text.length), length: 0)).location
        var lineNo = 1
        var k = 0
        while k < i { if text.character(at: k) == 10 { lineNo += 1 }; k += 1 }

        func draw(_ n: Int, _ r: NSRect) {
            let y = convert(NSPoint(x: 0, y: r.minY + tv.textContainerOrigin.y), from: tv).y
            let s = NSAttributedString(string: "\(n)", attributes: attrs)
            let size = s.size()
            s.draw(at: NSPoint(x: ruleThickness - 8 - size.width, y: y + (r.height - size.height) / 2))
            if n == currentLine {
                NSColor.systemOrange.setFill()
                let m = NSBezierPath()
                let cy = y + r.height / 2
                m.move(to: NSPoint(x: 4, y: cy - 5)); m.line(to: NSPoint(x: 13, y: cy)); m.line(to: NSPoint(x: 4, y: cy + 5)); m.close()
                m.fill()
            }
        }

        while true {
            if i >= text.length {
                if text.length == 0 || text.character(at: text.length - 1) == 10 {
                    let r = lm.extraLineFragmentRect
                    if r.height > 0 { draw(lineNo, r) }
                }
                break
            }
            let lr = text.lineRange(for: NSRange(location: i, length: 0))
            let gi = lm.glyphIndexForCharacter(at: i)
            let r = lm.lineFragmentRect(forGlyphAt: gi, effectiveRange: nil)
            draw(lineNo, r)
            lineNo += 1
            i = NSMaxRange(lr)
            if r.minY > visible.maxY { break }
        }
    }
}

// MARK: - Syntax highlighting

final class Highlighter {
    struct Rule { let regex: NSRegularExpression; let color: NSColor }
    let rules: [Rule]
    let language: Language
    let classColor = dynamicColor(light: NSColor(red: 0.02, green: 0.46, blue: 0.46, alpha: 1), dark: NSColor(red: 0.35, green: 0.84, blue: 0.80, alpha: 1))

    init(language: Language = .csharp) {
        self.language = language
        let kw = dynamicColor(light: NSColor(red: 0.67, green: 0.05, blue: 0.57, alpha: 1), dark: NSColor(red: 0.99, green: 0.37, blue: 0.64, alpha: 1))
        let ty = dynamicColor(light: NSColor(red: 0.11, green: 0.43, blue: 0.69, alpha: 1), dark: NSColor(red: 0.42, green: 0.74, blue: 0.99, alpha: 1))
        let cls = dynamicColor(light: NSColor(red: 0.02, green: 0.46, blue: 0.46, alpha: 1), dark: NSColor(red: 0.35, green: 0.84, blue: 0.80, alpha: 1))
        let num = dynamicColor(light: NSColor(red: 0.11, green: 0.0, blue: 0.81, alpha: 1), dark: NSColor(red: 0.82, green: 0.75, blue: 0.40, alpha: 1))
        let str = dynamicColor(light: NSColor(red: 0.77, green: 0.10, blue: 0.09, alpha: 1), dark: NSColor(red: 0.99, green: 0.42, blue: 0.36, alpha: 1))
        let com = dynamicColor(light: NSColor(red: 0.0, green: 0.46, blue: 0.0, alpha: 1), dark: NSColor(red: 0.42, green: 0.55, blue: 0.45, alpha: 1))
        func rx(_ p: String) -> NSRegularExpression { try! NSRegularExpression(pattern: p) }
        let keywords = language == .java
            ? "import|package|class|static|final|if|else|switch|case|break|default|for|while|do|continue|return|new|true|false|null|public|private|protected|this|extends|implements|interface|abstract|try|catch|finally|throw|throws"
            : "using|namespace|class|static|const|if|else|switch|case|break|default|for|while|do|foreach|in|continue|return|new|true|false|null|public|private|protected|internal|readonly|this|override"
        let types = language == .java ? "int|double|char|boolean|String|var|void" : "int|double|char|string|bool|var|void"
        let libs = language == .java ? "System|Math|Integer|Double|Character|Scanner|Random" : "Console|Math|Convert"
        rules = [
            Rule(regex: rx("\\b\\d+(\\.\\d+)?([eE][+-]?\\d+)?d?\\b"), color: num),
            Rule(regex: rx("\\b(\(keywords))\\b"), color: kw),
            Rule(regex: rx("\\b(\(types))\\b"), color: ty),
            Rule(regex: rx("\\b(\(libs))\\b"), color: cls),
            Rule(regex: rx("[$@]?\"(?:\\\\.|[^\"\\\\\\n])*\""), color: str),
            Rule(regex: rx("'(?:\\\\.|[^'\\\\\\n])'"), color: str),
            Rule(regex: rx("//[^\\n]*"), color: com),
            Rule(regex: rx("/\\*[\\s\\S]*?\\*/"), color: com),
        ]
    }

    func apply(to tv: NSTextView) {
        guard let lm = tv.layoutManager else { return }
        let ns = tv.string as NSString
        let full = NSRange(location: 0, length: ns.length)
        lm.removeTemporaryAttribute(.foregroundColor, forCharacterRange: full)
        var classNames: [String] = []
        if let crx = try? NSRegularExpression(pattern: "\\bclass\\s+([A-Za-z_][A-Za-z_0-9]*)") {
            crx.enumerateMatches(in: tv.string, range: full) { m, _, _ in
                if let r = m?.range(at: 1) { classNames.append(ns.substring(with: r)) }
            }
        }
        let classAlt = classNames.joined(separator: "|")
        let userClass = classNames.isEmpty ? nil : try? NSRegularExpression(pattern: "\\b(\(classAlt))\\b")
        for (i, rule) in rules.enumerated() {
            if i == 4, let rx = userClass {          // before strings and comments, so those still win
                rx.enumerateMatches(in: tv.string, range: full) { m, _, _ in
                    if let r = m?.range { lm.addTemporaryAttribute(.foregroundColor, value: classColor, forCharacterRange: r) }
                }
            }
            rule.regex.enumerateMatches(in: tv.string, range: full) { m, _, _ in
                if let r = m?.range { lm.addTemporaryAttribute(.foregroundColor, value: rule.color, forCharacterRange: r) }
            }
        }
    }
}

// MARK: - Editor pane

final class EditorPane: NSObject, NSTextViewDelegate {
    let scrollView = NSScrollView()
    let textView: CodeTextView
    let ruler: LineNumberRuler
    var highlighter = Highlighter()
    var language: Language = .csharp {
        didSet {
            highlighter = Highlighter(language: language)
            textView.language = language
            highlighter.apply(to: textView)
        }
    }
    var onChange: (() -> Void)?
    private var errorRange: NSRange?

    var fontSize: CGFloat = 14 {
        didSet {
            textView.font = NSFont.monospacedSystemFont(ofSize: fontSize, weight: .regular)
            ruler.fontSize = fontSize
        }
    }

    var text: String {
        get { textView.string }
        set {
            textView.string = newValue
            clearErrorLine()
            highlighter.apply(to: textView)
            ruler.needsDisplay = true
        }
    }

    override init() {
        let storage = NSTextStorage()
        let lm = NSLayoutManager()
        storage.addLayoutManager(lm)
        let tc = NSTextContainer(size: NSSize(width: CGFloat.greatestFiniteMagnitude, height: CGFloat.greatestFiniteMagnitude))
        tc.widthTracksTextView = false
        lm.addTextContainer(tc)
        textView = CodeTextView(frame: .zero, textContainer: tc)
        ruler = LineNumberRuler(scrollView: scrollView, textView: textView)
        super.init()

        textView.minSize = NSSize(width: 0, height: 0)
        textView.maxSize = NSSize(width: CGFloat.greatestFiniteMagnitude, height: CGFloat.greatestFiniteMagnitude)
        textView.isVerticallyResizable = true
        textView.isHorizontallyResizable = true
        textView.autoresizingMask = [.width]
        textView.isRichText = false
        textView.allowsUndo = true
        textView.isAutomaticQuoteSubstitutionEnabled = false
        textView.isAutomaticDashSubstitutionEnabled = false
        textView.isAutomaticTextReplacementEnabled = false
        textView.isAutomaticSpellingCorrectionEnabled = false
        textView.isContinuousSpellCheckingEnabled = false
        textView.isGrammarCheckingEnabled = false
        textView.isAutomaticLinkDetectionEnabled = false
        textView.isAutomaticDataDetectionEnabled = false
        textView.smartInsertDeleteEnabled = false
        textView.usesFindBar = true
        textView.baseWritingDirection = .leftToRight
        textView.textContainerInset = NSSize(width: 4, height: 8)
        textView.textColor = .labelColor
        textView.backgroundColor = .textBackgroundColor
        textView.insertionPointColor = .labelColor
        textView.font = NSFont.monospacedSystemFont(ofSize: fontSize, weight: .regular)
        textView.delegate = self

        scrollView.documentView = textView
        scrollView.hasVerticalScroller = true
        scrollView.hasHorizontalScroller = true
        scrollView.verticalRulerView = ruler
        scrollView.hasVerticalRuler = true
        scrollView.rulersVisible = true
        scrollView.drawsBackground = true
        scrollView.backgroundColor = .textBackgroundColor
    }

    func textDidChange(_ notification: Notification) {
        errorRange = nil
        highlighter.apply(to: textView)
        onChange?()
    }

    func insertSnippet(_ template: String) {
        textView.window?.makeFirstResponder(textView)
        textView.insertSnippet(template)
    }

    /// Inserts text at a position (undoable). The caret moves along when the insertion is above it.
    func insertText(_ s: String, at loc: Int) {
        let keep = textView.selectedRange()
        let r = NSRange(location: loc, length: 0)
        if textView.shouldChangeText(in: r, replacementString: s) {
            textView.textStorage?.replaceCharacters(in: r, with: s)
            textView.didChangeText()
        }
        let shift = loc <= keep.location ? (s as NSString).length : 0
        textView.setSelectedRange(NSRange(location: keep.location + shift, length: keep.length))
    }

    /// Adds an import line at the top of the file (undoable).
    func insertImport(_ line: String) {
        let r = NSRange(location: 0, length: 0)
        let keep = textView.selectedRange()
        if textView.shouldChangeText(in: r, replacementString: line + "\n\n") {
            textView.textStorage?.replaceCharacters(in: r, with: line + "\n\n")
            textView.didChangeText()
        }
        textView.setSelectedRange(NSRange(location: keep.location + line.count + 2, length: keep.length))
    }

    /// Replaces the whole text so that Undo (⌘Z) brings the old text back.
    func replaceAll(with new: String) {
        let full = NSRange(location: 0, length: (textView.string as NSString).length)
        if textView.shouldChangeText(in: full, replacementString: new) {
            textView.textStorage?.replaceCharacters(in: full, with: new)
            textView.didChangeText()
        }
        clearErrorLine()
        textView.setSelectedRange(NSRange(location: 0, length: 0))
    }

    func showCompletions() {
        textView.window?.makeFirstResponder(textView)
        textView.completion.update(force: true)
    }

    // MARK: Format

    func formatCode() {
        let old = textView.string
        let new = formatCSharp(old)
        guard new != old else { return }
        // keep the caret on the same line / same place inside the line
        let ns = old as NSString
        let loc = min(textView.selectedRange().location, ns.length)
        let lineRange = ns.lineRange(for: NSRange(location: loc, length: 0))
        var lineNo = 0
        var k = 0
        while k < lineRange.location { if ns.character(at: k) == 10 { lineNo += 1 }; k += 1 }
        let lineText = ns.substring(with: lineRange)
        let leading = lineText.prefix(while: { $0 == " " || $0 == "\t" }).count
        let col = max(0, (loc - lineRange.location) - leading)

        let full = NSRange(location: 0, length: ns.length)
        if textView.shouldChangeText(in: full, replacementString: new) {
            textView.textStorage?.replaceCharacters(in: full, with: new)
            textView.didChangeText()
        }
        let nn = new as NSString
        var idx = 0
        var cur = 0
        while cur < lineNo && idx < nn.length {
            idx = NSMaxRange(nn.lineRange(for: NSRange(location: idx, length: 0)))
            cur += 1
        }
        let nl = nn.lineRange(for: NSRange(location: min(idx, nn.length), length: 0))
        let nLeading = nn.substring(with: nl).prefix(while: { $0 == " " }).count
        let target = min(nl.location + nLeading + col, nn.length)
        textView.setSelectedRange(NSRange(location: target, length: 0))
    }

    func markErrorLine(_ line: Int) {
        clearErrorLine()
        guard line >= 1 else { return }
        let ns = textView.string as NSString
        var idx = 0
        var cur = 1
        while cur < line && idx < ns.length {
            idx = NSMaxRange(ns.lineRange(for: NSRange(location: idx, length: 0)))
            cur += 1
        }
        guard idx <= ns.length else { return }
        let r = ns.lineRange(for: NSRange(location: min(idx, max(0, ns.length - 1)), length: 0))
        errorRange = r
        textView.layoutManager?.addTemporaryAttribute(.backgroundColor, value: NSColor.systemRed.withAlphaComponent(0.22), forCharacterRange: r)
        textView.scrollRangeToVisible(r)
    }

    private var currentRange: NSRange?

    /// Highlights the line the debugger is about to run.
    func markCurrentLine(_ line: Int) {
        clearCurrentLine()
        let ns = textView.string as NSString
        var idx = 0
        var cur = 1
        while cur < line && idx < ns.length {
            idx = NSMaxRange(ns.lineRange(for: NSRange(location: idx, length: 0)))
            cur += 1
        }
        guard idx <= ns.length, ns.length > 0 else { return }
        let r = ns.lineRange(for: NSRange(location: min(idx, ns.length - 1), length: 0))
        currentRange = r
        ruler.currentLine = line
        textView.layoutManager?.addTemporaryAttribute(.backgroundColor, value: NSColor.systemYellow.withAlphaComponent(0.35), forCharacterRange: r)
        textView.scrollRangeToVisible(r)
    }

    func clearCurrentLine() {
        if let r = currentRange, NSMaxRange(r) <= (textView.string as NSString).length {
            textView.layoutManager?.removeTemporaryAttribute(.backgroundColor, forCharacterRange: r)
        }
        currentRange = nil
        ruler.currentLine = nil
    }

    func clearErrorLine() {
        if let lm = textView.layoutManager {
            lm.removeTemporaryAttribute(.backgroundColor, forCharacterRange: NSRange(location: 0, length: (textView.string as NSString).length))
        }
        errorRange = nil
    }
}
