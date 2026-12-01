import AppKit
import CSharpInterp

/// The output ("run") window. Also acts as the console for the interpreter:
/// the interpreter thread writes into a buffer and blocks while waiting for input.
final class ConsolePane: NSObject, NSTextViewDelegate, ConsoleIO {
    let scrollView = NSScrollView()
    let textView = NSTextView()

    private let lock = NSLock()
    private var pending = ""
    private var inputSem: DispatchSemaphore?
    private var inputResult: String?
    private var waiting = false
    private var inputStart = 0
    private var timer: Timer?

    var fontSize: CGFloat = 14 {
        didSet { textView.font = NSFont.monospacedSystemFont(ofSize: fontSize, weight: .regular) }
    }

    override init() {
        super.init()
        textView.isRichText = false
        textView.isEditable = false
        textView.isSelectable = true
        textView.allowsUndo = false
        textView.isAutomaticQuoteSubstitutionEnabled = false
        textView.isAutomaticDashSubstitutionEnabled = false
        textView.isAutomaticTextReplacementEnabled = false
        textView.isAutomaticSpellingCorrectionEnabled = false
        textView.isContinuousSpellCheckingEnabled = false
        textView.smartInsertDeleteEnabled = false
        textView.textContainerInset = NSSize(width: 8, height: 8)
        textView.font = NSFont.monospacedSystemFont(ofSize: fontSize, weight: .regular)
        textView.textColor = .labelColor
        textView.backgroundColor = dynamicColor(light: NSColor(white: 0.985, alpha: 1), dark: NSColor(white: 0.10, alpha: 1))
        textView.insertionPointColor = .labelColor
        textView.autoresizingMask = [.width]
        textView.isVerticallyResizable = true
        textView.isHorizontallyResizable = false
        textView.textContainer?.widthTracksTextView = true
        textView.delegate = self
        scrollView.documentView = textView
        scrollView.hasVerticalScroller = true
        scrollView.drawsBackground = true
        scrollView.backgroundColor = textView.backgroundColor
    }

    // MARK: Appending (main thread)

    private func append(_ s: String, color: NSColor = .labelColor) {
        guard !s.isEmpty else { return }
        let attrs: [NSAttributedString.Key: Any] = [
            .font: NSFont.monospacedSystemFont(ofSize: fontSize, weight: .regular),
            .foregroundColor: color,
        ]
        textView.textStorage?.append(NSAttributedString(string: s, attributes: attrs))
        textView.scrollToEndOfDocument(nil)
    }

    func flush() {
        lock.lock()
        let s = pending
        pending = ""
        lock.unlock()
        append(s)
    }

    private func endsWithNewline() -> Bool {
        let t = textView.string
        return t.isEmpty || t.hasSuffix("\n")
    }

    // MARK: Run lifecycle (main thread)

    func reset() {
        lock.lock(); pending = ""; lock.unlock()
        textView.string = ""
        inputStart = 0
        waiting = false
        textView.isEditable = false
    }

    func startRun() {
        timer?.invalidate()
        timer = Timer.scheduledTimer(withTimeInterval: 0.03, repeats: true) { [weak self] _ in self?.flush() }
    }

    func endRun(error: CSError?) {
        timer?.invalidate()
        timer = nil
        flush()
        cancelInput()
        if !endsWithNewline() { append("\n") }
        if let e = error {
            if e.kind == .stopped {
                append("\n■ \(e.message)\n", color: .secondaryLabelColor)
            } else {
                let kind = e.kind == .syntax ? "שגיאת תחביר" : "שגיאה"
                append("\n⚠ \(kind) בשורה \(e.line):\n\(e.message)\n", color: .systemRed)
            }
        } else {
            append("\n— התוכנית הסתיימה —\n", color: .secondaryLabelColor)
        }
    }

    func showNote(_ lines: [String]) {
        guard !lines.isEmpty else { return }
        append("\nהערות מההמרה ל-C# (ייתכן שקשורות לשגיאה):\n" + lines.map { "• " + $0 }.joined(separator: "\n") + "\n", color: .secondaryLabelColor)
    }

    func showSyntaxError(_ e: CSError) {
        append("⚠ שגיאת תחביר בשורה \(e.line):\n\(e.message)\n\nהתוכנית לא הורצה. תקן את השורה המסומנת ונסה שוב.\n", color: .systemRed)
    }

    // MARK: Input

    /// Called when the program waits for input while the output is hidden.
    var onNeedsVisible: (() -> Void)?

    private func beginInput() {
        onNeedsVisible?()
        waiting = true
        textView.isEditable = true
        inputStart = textView.textStorage?.length ?? 0
        textView.setSelectedRange(NSRange(location: inputStart, length: 0))
        textView.typingAttributes = [
            .font: NSFont.monospacedSystemFont(ofSize: fontSize, weight: .regular),
            .foregroundColor: dynamicColor(light: NSColor.systemBlue, dark: NSColor.systemTeal),
        ]
        textView.window?.makeFirstResponder(textView)
        textView.scrollToEndOfDocument(nil)
    }

    private func submit() {
        guard waiting else { return }
        let total = (textView.string as NSString)
        let text = total.substring(from: min(inputStart, total.length))
        waiting = false
        textView.isEditable = false
        textView.textStorage?.append(NSAttributedString(string: "\n"))
        lock.lock()
        inputResult = text
        let sem = inputSem
        lock.unlock()
        sem?.signal()
    }

    func cancelInput() {
        guard waiting else { return }
        waiting = false
        textView.isEditable = false
        lock.lock()
        inputResult = nil
        let sem = inputSem
        lock.unlock()
        sem?.signal()
    }

    func focusIfWaiting() {
        if waiting { textView.window?.makeFirstResponder(textView) }
    }

    // MARK: ConsoleIO (called from the interpreter thread)

    func write(_ s: String) {
        lock.lock(); pending += s; lock.unlock()
    }

    func readLine() -> String? {
        let sem = DispatchSemaphore(value: 0)
        lock.lock(); inputSem = sem; inputResult = nil; lock.unlock()
        DispatchQueue.main.async { [weak self] in
            self?.flush()
            self?.beginInput()
        }
        sem.wait()
        lock.lock(); let r = inputResult; lock.unlock()
        return r
    }

    func clear() {
        lock.lock(); pending = ""; lock.unlock()
        DispatchQueue.main.async { [weak self] in
            self?.textView.string = ""
            self?.inputStart = 0
        }
    }

    // MARK: NSTextViewDelegate

    func textView(_ textView: NSTextView, shouldChangeTextIn range: NSRange, replacementString: String?) -> Bool {
        guard waiting, range.location >= inputStart else { return false }
        if let r = replacementString, r.contains("\n") { return false }
        return true
    }

    func textView(_ textView: NSTextView, doCommandBy commandSelector: Selector) -> Bool {
        if commandSelector == #selector(NSResponder.insertNewline(_:)) {
            submit()
            return true
        }
        return false
    }
}
