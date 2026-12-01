import AppKit
import CSharpInterp

let starterCSharp = """
using System;

class Program
{
    static void Main()
    {
        Console.WriteLine("Hello, World!");
    }
}

"""

let starterJava = """
public class Main {
    public static void main(String[] args) {
        System.out.println("Hello, World!");
    }
}

"""

func starter(for language: Language) -> String { language == .java ? starterJava : starterCSharp }

final class AppDelegate: NSObject, NSApplicationDelegate, NSWindowDelegate, DebugDelegate {
    var window: NSWindow!
    let editor = EditorPane()
    let console = ConsolePane()
    var runButton: NSButton!
    var stopButton: NSButton!
    var formatButton: NSButton!
    var completeButton: NSButton!
    var snippets: [SnippetRecord] = SnippetStore.load()
    var snippetRow: NSStackView!
    var snippetEditButton: NSButton!
    var snippetEditor: SnippetEditor?
    var snippetContainer: NSView!
    var snippetHeight: NSLayoutConstraint!
    var showSnippetBar = true
    var snippetMenuItem: NSMenuItem?
    var debugButton: NSButton!
    var stepButton: NSButton!
    var overButton: NSButton!
    var autoButton: NSButton!
    var continueButton: NSButton!
    var memoryButton: NSButton!
    var traceButton: NSButton!
    var outputButton: NSButton!
    // which of the four things are visible (the code is always visible, top-left)
    var showOutput = true
    var showMemory = false
    var showTrace = false
    var appliedLayout: (output: Bool, memory: Bool, trace: Bool)? = nil
    var leftSplit: NSSplitView!
    var recorder: TraceRecorder?
    let memoryView = MemoryView(frame: NSRect(x: 0, y: 0, width: 500, height: 400))
    let memoryScroll = NSScrollView()
    let traceView = TraceView(frame: NSRect(x: 0, y: 0, width: 500, height: 400))
    let traceScroll = NSScrollView()
    var rightSplit: NSSplitView!
    var mainSplit: NSSplitView!
    var debugging = false
    var autoPlaying = false
    var resumeSem: DispatchSemaphore?
    var pendingAction: DebugAction = .stepInto
    var completionEnabled = true
    var completeMenuItem: NSMenuItem?
    var interpreter: Interpreter?
    var running = false
    var currentURL: URL?
    var language: Language = .csharp
    var languageControl: NSSegmentedControl!
    var translationWarnings: [String] = []
    var savedText = starterCSharp
    var fontSize: CGFloat = 14

    func applicationDidFinishLaunching(_ notification: Notification) {
        buildMenu()
        buildWindow()
        DispatchQueue.main.asyncAfter(deadline: .now() + 3) { [weak self] in Updater.check(manual: false, window: self?.window) }
        let d = UserDefaults.standard
        if d.object(forKey: "fontSize") != nil { fontSize = CGFloat(d.double(forKey: "fontSize")) }
        applyFontSize()
        if d.object(forKey: "completionEnabled") != nil { completionEnabled = d.bool(forKey: "completionEnabled") }
        applyCompletionState()
        updateButtons()
        if d.string(forKey: "language") == "java" { language = .java }
        editor.language = language
        memoryView.language = language
        traceView.language = language
        languageControl.selectedSegment = language == .java ? 1 : 0
        applyLanguageUI()
        editor.text = d.string(forKey: "lastCode") ?? starter(for: language)
        savedText = editor.text
        editor.onChange = { [weak self] in
            guard let self = self else { return }
            UserDefaults.standard.set(self.editor.text, forKey: "lastCode")
        }
        window.makeKeyAndOrderFront(nil)
        window.makeFirstResponder(editor.textView)
        NSApp.activate(ignoringOtherApps: true)
    }

    func applicationShouldTerminateAfterLastWindowClosed(_ sender: NSApplication) -> Bool { true }

    func applicationWillTerminate(_ notification: Notification) {
        interpreter?.stopRequested = true
    }

    // MARK: Window

    func buildWindow() {
        window = NSWindow(contentRect: NSRect(x: 0, y: 0, width: 1100, height: 800),
                          styleMask: [.titled, .closable, .miniaturizable, .resizable],
                          backing: .buffered, defer: false)
        window.title = "Tiny Code Lab"
        window.minSize = NSSize(width: 980, height: 420)
        window.setFrameAutosaveName("MainWindow")
        window.delegate = self
        if !window.setFrameUsingName("MainWindow") { window.center() }
        // make sure the window is tall enough (also for an older saved size)
        if let vis = (window.screen ?? NSScreen.main)?.visibleFrame {
            var f = window.frame
            let wanted = min(800, vis.height)
            if f.height < wanted {
                f.origin.y = max(vis.minY, f.maxY - wanted)
                f.size.height = wanted
                window.setFrame(f, display: false)
            }
        }

        let content = NSView()
        window.contentView = content

        runButton = NSButton(title: "  הרץ", target: self, action: #selector(runProgram))
        runButton.image = NSImage(systemSymbolName: "play.fill", accessibilityDescription: nil)
        runButton.imagePosition = .imageLeading
        runButton.bezelStyle = .rounded
        runButton.bezelColor = .systemGreen
        runButton.keyEquivalent = "r"
        runButton.keyEquivalentModifierMask = .command
        runButton.toolTip = "הרץ את התוכנית (⌘R)"

        stopButton = NSButton(title: "  עצור", target: self, action: #selector(stopProgram))
        stopButton.image = NSImage(systemSymbolName: "stop.fill", accessibilityDescription: nil)
        stopButton.imagePosition = .imageLeading
        stopButton.bezelStyle = .rounded
        stopButton.isEnabled = false
        stopButton.toolTip = "עצור את התוכנית (⌘.)"

        formatButton = NSButton(title: "  סדר קוד", target: self, action: #selector(formatCode))
        formatButton.image = NSImage(systemSymbolName: "text.alignleft", accessibilityDescription: nil)
        formatButton.imagePosition = .imageLeading
        formatButton.bezelStyle = .rounded
        formatButton.toolTip = "סדר את ההזחות של הקוד (⇧⌘F)"

        completeButton = NSButton(title: "  השלם", target: self, action: #selector(toggleCompletion))
        completeButton.imagePosition = .imageLeading
        completeButton.bezelStyle = .rounded

        func smallButton(_ title: String, _ symbol: String, _ action: Selector, _ tip: String) -> NSButton {
            let b = NSButton(title: "  " + title, target: self, action: action)
            b.image = NSImage(systemSymbolName: symbol, accessibilityDescription: nil)
            b.imagePosition = .imageLeading
            b.bezelStyle = .rounded
            b.toolTip = tip
            return b
        }
        debugButton = smallButton("הרץ בשלבים", "shoeprints.fill", #selector(startDebug), "מריץ את התוכנית צעד אחרי צעד ומראה את המחסנית והערימה (⇧⌘R)")
        stepButton = smallButton("צעד", "arrow.turn.down.right", #selector(stepInto), "מבצע שורה אחת. אם יש קריאה לפונקציה נכנס לתוכה (⌘')")
        overButton = smallButton("מעל", "arrow.right.to.line", #selector(stepOver), "מבצע שורה אחת. קריאה לפונקציה מתבצעת כולה בצעד אחד (⌘;)")
        autoButton = smallButton("אוטומטי", "play.circle", #selector(toggleAuto), "צעדים אוטומטיים, אחד כל כחצי שנייה")
        continueButton = smallButton("המשך", "forward.end.fill", #selector(continueRun), "מריץ את שאר התוכנית בלי לעצור")
        outputButton = smallButton("פלט", "terminal", #selector(toggleOutput), "מציג או מסתיר את חלון הפלט")
        memoryButton = smallButton("זיכרון", "memorychip", #selector(toggleMemory), "מציג או מסתיר את המחסנית והערימה")
        traceButton = smallButton("טבלת מעקב", "tablecells", #selector(toggleTrace), "מציג או מסתיר את טבלת המעקב: ערכי המשתנים, התנאים והפלט אחרי כל פקודה")

        languageControl = NSSegmentedControl(labels: ["C#", "Java"], trackingMode: .selectOne, target: self, action: #selector(languageChanged(_:)))
        languageControl.segmentStyle = .rounded
        languageControl.selectedSegment = 0
        languageControl.toolTip = "שפת התכנות. במעבר בין השפות הקוד שבעורך מומר אוטומטית"
        let gap0 = NSView()
        gap0.translatesAutoresizingMaskIntoConstraints = false
        gap0.widthAnchor.constraint(equalToConstant: 10).isActive = true

        let gap2 = NSView()
        gap2.translatesAutoresizingMaskIntoConstraints = false
        gap2.widthAnchor.constraint(equalToConstant: 14).isActive = true

        let gap = NSView()
        gap.translatesAutoresizingMaskIntoConstraints = false
        gap.widthAnchor.constraint(equalToConstant: 14).isActive = true
        let bar = NSStackView(views: [languageControl, gap0, runButton, debugButton, stopButton, gap, formatButton, completeButton, gap2,
                                      stepButton, overButton, autoButton, continueButton, outputButton, memoryButton, traceButton])
        bar.orientation = .horizontal
        bar.spacing = 8
        bar.edgeInsets = NSEdgeInsets(top: 6, left: 10, bottom: 6, right: 10)
        bar.translatesAutoresizingMaskIntoConstraints = false

        let sep = NSBox()
        sep.boxType = .separator
        sep.translatesAutoresizingMaskIntoConstraints = false

        // second row (under the language selector): ready-made code snippets
        snippetRow = NSStackView()
        snippetRow.orientation = .horizontal
        snippetRow.spacing = 8
        snippetRow.edgeInsets = NSEdgeInsets(top: 4, left: 4, bottom: 4, right: 10)
        snippetRow.translatesAutoresizingMaskIntoConstraints = false
        let snippetScroll = NSScrollView()
        snippetScroll.hasHorizontalScroller = true
        snippetScroll.hasVerticalScroller = false
        snippetScroll.autohidesScrollers = true
        snippetScroll.drawsBackground = false
        snippetScroll.borderType = .noBorder
        snippetScroll.horizontalScrollElasticity = .automatic
        snippetScroll.translatesAutoresizingMaskIntoConstraints = false
        snippetScroll.documentView = snippetRow
        snippetEditButton = NSButton(title: "", target: self, action: #selector(openSnippetEditor))
        snippetEditButton.image = NSImage(systemSymbolName: "pencil", accessibilityDescription: nil)
        snippetEditButton.bezelStyle = .texturedRounded
        snippetEditButton.toolTip = "עריכת רשימת הקוד המוכן: הוספה, מחיקה, עריכה והסתרה"
        snippetEditButton.translatesAutoresizingMaskIntoConstraints = false
        let sep2 = NSBox()
        sep2.boxType = .separator
        sep2.translatesAutoresizingMaskIntoConstraints = false
        snippetContainer = NSView()
        snippetContainer.translatesAutoresizingMaskIntoConstraints = false
        snippetContainer.addSubview(snippetScroll)
        snippetContainer.addSubview(snippetEditButton)
        snippetContainer.addSubview(sep2)
        snippetHeight = snippetContainer.heightAnchor.constraint(equalToConstant: 34)

        let split = NSSplitView()
        split.isVertical = true
        split.dividerStyle = .thin
        split.translatesAutoresizingMaskIntoConstraints = false
        memoryScroll.documentView = memoryView
        memoryScroll.hasVerticalScroller = true
        memoryScroll.hasHorizontalScroller = true
        memoryScroll.drawsBackground = false
        traceScroll.documentView = traceView
        traceScroll.hasVerticalScroller = true
        traceScroll.hasHorizontalScroller = true
        traceScroll.drawsBackground = false
        for sv in [memoryScroll, traceScroll] { sv.autoresizingMask = [.width, .height] }
        leftSplit = NSSplitView()
        leftSplit.isVertical = false
        leftSplit.dividerStyle = .thin
        rightSplit = NSSplitView()
        rightSplit.isVertical = false
        rightSplit.dividerStyle = .thin
        mainSplit = split

        content.addSubview(bar)
        content.addSubview(sep)
        content.addSubview(snippetContainer)
        content.addSubview(split)
        bar.setContentHuggingPriority(.required, for: .vertical)
        bar.setContentCompressionResistancePriority(.required, for: .vertical)
        NSLayoutConstraint.activate([
            bar.heightAnchor.constraint(equalToConstant: 36),
            bar.topAnchor.constraint(equalTo: content.topAnchor),
            bar.leadingAnchor.constraint(equalTo: content.leadingAnchor),
            bar.trailingAnchor.constraint(lessThanOrEqualTo: content.trailingAnchor),
            sep.topAnchor.constraint(equalTo: bar.bottomAnchor),
            sep.leadingAnchor.constraint(equalTo: content.leadingAnchor),
            sep.trailingAnchor.constraint(equalTo: content.trailingAnchor),
            snippetContainer.topAnchor.constraint(equalTo: sep.bottomAnchor),
            snippetContainer.leadingAnchor.constraint(equalTo: content.leadingAnchor),
            snippetContainer.trailingAnchor.constraint(equalTo: content.trailingAnchor),
            snippetHeight,
            snippetEditButton.leadingAnchor.constraint(equalTo: snippetContainer.leadingAnchor, constant: 10),
            snippetEditButton.centerYAnchor.constraint(equalTo: snippetContainer.centerYAnchor),
            snippetScroll.topAnchor.constraint(equalTo: snippetContainer.topAnchor),
            snippetScroll.leadingAnchor.constraint(equalTo: snippetEditButton.trailingAnchor, constant: 4),
            snippetScroll.trailingAnchor.constraint(equalTo: snippetContainer.trailingAnchor),
            snippetScroll.bottomAnchor.constraint(equalTo: sep2.topAnchor),
            snippetRow.topAnchor.constraint(equalTo: snippetScroll.contentView.topAnchor),
            snippetRow.leadingAnchor.constraint(equalTo: snippetScroll.contentView.leadingAnchor),
            snippetRow.heightAnchor.constraint(equalTo: snippetScroll.contentView.heightAnchor),
            sep2.leadingAnchor.constraint(equalTo: snippetContainer.leadingAnchor),
            sep2.trailingAnchor.constraint(equalTo: snippetContainer.trailingAnchor),
            sep2.bottomAnchor.constraint(equalTo: snippetContainer.bottomAnchor),
            split.topAnchor.constraint(equalTo: snippetContainer.bottomAnchor),
            split.leadingAnchor.constraint(equalTo: content.leadingAnchor),
            split.trailingAnchor.constraint(equalTo: content.trailingAnchor),
            split.bottomAnchor.constraint(equalTo: content.bottomAnchor),
        ])
        content.layoutSubtreeIfNeeded()
        if UserDefaults.standard.object(forKey: "showSnippetBar") != nil { showSnippetBar = UserDefaults.standard.bool(forKey: "showSnippetBar") }
        rebuildSnippetBar()
        applySnippetBar()
        applyLayout()
        console.onNeedsVisible = { [weak self] in
            guard let self = self, !self.showOutput else { return }
            self.showOutput = true
            self.applyLayout()
            self.updateButtons()
        }
    }

    func applyFontSize() {
        editor.fontSize = fontSize
        console.fontSize = fontSize
        UserDefaults.standard.set(Double(fontSize), forKey: "fontSize")
    }

    // MARK: Running

    func setRunning(_ r: Bool) {
        running = r
        updateButtons()
    }

    func updateButtons() {
        runButton.isEnabled = !running
        debugButton.isEnabled = !running
        stopButton.isEnabled = running
        // the step controls only exist while running step by step
        for b in [stepButton, overButton, autoButton, continueButton] { b!.isHidden = !debugging }
        let paused = debugging && resumeSem != nil
        stepButton.isEnabled = paused
        overButton.isEnabled = paused
        continueButton.isEnabled = paused
        autoButton.isEnabled = debugging
        autoButton.bezelColor = autoPlaying ? .systemGreen : nil
        autoButton.image = NSImage(systemSymbolName: autoPlaying ? "pause.circle" : "play.circle", accessibilityDescription: nil)
        outputButton.bezelColor = showOutput ? .systemGreen : nil
        memoryButton.bezelColor = showMemory ? .systemGreen : nil
        traceButton.bezelColor = showTrace ? .systemGreen : nil
    }

    @objc func runProgram() { startRun(debug: false) }
    @objc func startDebug() { startRun(debug: true) }

    func startRun(debug: Bool) {
        guard !running else { return }
        editor.clearErrorLine()
        editor.clearCurrentLine()
        console.reset()
        memoryView.reset()
        traceView.reset(sourceLines: editor.text.components(separatedBy: "\n"))
        let prog: Program
        translationWarnings = []
        var source = editor.text
        if language == .java {
            // Java is a different spelling of the same teaching language: translate (line by line) and run
            let r = translateCode(source, from: .java, to: .csharp, forExecution: true)
            source = r.code
            translationWarnings = r.warnings
        }
        do {
            prog = try parseProgram(source)
        } catch let e as CSError {
            console.showSyntaxError(e)
            console.showNote(translationWarnings)
            editor.markErrorLine(e.line)
            return
        } catch { return }

        let interp = Interpreter(program: prog, io: console)
        interpreter = interp
        interp.onFinish = { [weak self] snap in
            DispatchQueue.main.async {
                self?.memoryView.update(snap, highlight: false)
                self?.traceView.add(snap)
            }
        }
        debugging = debug
        autoPlaying = false
        resumeSem = nil
        if debug {
            interp.debug = self
            if !showMemory && !showTrace { showMemory = true; applyLayout() }
            editor.textView.isEditable = false
        } else {
            // a normal run also fills the trace table (first 300 steps, without stopping)
            let rec = TraceRecorder(app: self)
            recorder = rec
            interp.debug = rec
            interp.captureEndAlways = true
        }
        setRunning(true)
        console.startRun()
        let t = Thread { [weak self] in
            var err: CSError? = nil
            do { try interp.run() } catch let e as CSError { err = e } catch {}
            DispatchQueue.main.async { self?.finished(err) }
        }
        t.stackSize = 1 << 29
        t.qualityOfService = .userInitiated
        t.start()
    }

    func finished(_ err: CSError?) {
        console.endRun(error: err)
        if let e = err, e.kind != .stopped {
            editor.markErrorLine(e.line)
            console.showNote(translationWarnings)
        }
        debugging = false
        autoPlaying = false
        resumeSem = nil
        editor.clearCurrentLine()
        editor.textView.isEditable = true
        setRunning(false)
        interpreter = nil
    }

    @objc func stopProgram() {
        guard running else { return }
        interpreter?.stopRequested = true
        autoPlaying = false
        console.cancelInput()
        if let sem = resumeSem {
            resumeSem = nil
            pendingAction = .stop
            sem.signal()
        }
    }

    // MARK: Step-by-step execution

    /// Called on the interpreter thread; blocks until the user presses a step button.
    func paused(_ snapshot: MemSnapshot) -> DebugAction {
        let sem = DispatchSemaphore(value: 0)
        DispatchQueue.main.async { [weak self] in self?.showPause(snapshot, sem) }
        sem.wait()
        return pendingAction
    }

    func showPause(_ snap: MemSnapshot, _ sem: DispatchSemaphore) {
        guard debugging else { pendingAction = .stop; sem.signal(); return }
        resumeSem = sem
        console.flush()
        memoryView.update(snap)
        traceView.add(snap)
        editor.markCurrentLine(snap.line)
        updateButtons()
        if autoPlaying {
            DispatchQueue.main.asyncAfter(deadline: .now() + 0.55) { [weak self] in
                guard let self = self, self.autoPlaying, self.resumeSem === sem else { return }
                self.resume(.stepInto)
            }
        }
    }

    func resume(_ action: DebugAction) {
        guard let sem = resumeSem else { return }
        resumeSem = nil
        pendingAction = action
        if action == .run { autoPlaying = false }
        editor.clearCurrentLine()
        updateButtons()
        sem.signal()
    }

    @objc func stepInto() { autoPlaying = false; resume(.stepInto) }
    @objc func stepOver() { autoPlaying = false; resume(.stepOver) }
    @objc func continueRun() { resume(.run) }

    @objc func toggleAuto() {
        guard debugging else { return }
        autoPlaying.toggle()
        updateButtons()
        if autoPlaying { resume(.stepInto) }
    }

    @objc func toggleOutput() { showOutput.toggle(); applyLayout(); updateButtons() }
    @objc func toggleMemory() { showMemory.toggle(); applyLayout(); updateButtons() }
    @objc func toggleTrace() { showTrace.toggle(); applyLayout(); updateButtons() }

    /// Lays out the four things. The code is always top-left.
    /// All four visible: output goes under the code, memory and trace table share the right side.
    /// Otherwise: the right side shows whatever is selected, with the output at the bottom (where it always was).
    func applyLayout() {
        let editorHadFocus = window?.firstResponder === editor.textView
        let outputUnderCode = showOutput && showMemory && showTrace

        func clear(_ sv: NSSplitView) {
            for v in sv.arrangedSubviews { sv.removeArrangedSubview(v); v.removeFromSuperview() }
        }
        clear(mainSplit); clear(leftSplit); clear(rightSplit)

        leftSplit.addArrangedSubview(editor.scrollView)
        if outputUnderCode { leftSplit.addArrangedSubview(console.scrollView) }

        var right: [NSView] = []
        if showMemory { right.append(memoryScroll) }
        if showTrace { right.append(traceScroll) }
        if showOutput && !outputUnderCode { right.append(console.scrollView) }
        for v in right { rightSplit.addArrangedSubview(v) }
        for v in [memoryScroll, traceScroll, console.scrollView] { v.isHidden = false }

        mainSplit.addArrangedSubview(leftSplit)
        if !right.isEmpty { mainSplit.addArrangedSubview(rightSplit) }
        if mainSplit.arrangedSubviews.count == 2 {
            mainSplit.setHoldingPriority(NSLayoutConstraint.Priority(250), forSubviewAt: 0)
            mainSplit.setHoldingPriority(NSLayoutConstraint.Priority(251), forSubviewAt: 1)
        }
        mainSplit.layoutSubtreeIfNeeded()

        let changed = appliedLayout.map { $0.output != showOutput || $0.memory != showMemory || $0.trace != showTrace } ?? true
        if changed {
            if !right.isEmpty {
                let onlyOutput = right.count == 1 && !showMemory && !showTrace
                let fraction: CGFloat = onlyOutput ? 0.55 : (showTrace ? 0.30 : 0.42)
                mainSplit.setPosition(mainSplit.bounds.width * fraction, ofDividerAt: 0)
            }
            if outputUnderCode {
                leftSplit.layoutSubtreeIfNeeded()
                leftSplit.setPosition(leftSplit.bounds.height * 0.62, ofDividerAt: 0)
            }
            if right.count == 2 {
                rightSplit.layoutSubtreeIfNeeded()
                let panelAndOutput = showOutput && !outputUnderCode
                rightSplit.setPosition(rightSplit.bounds.height * (panelAndOutput ? 0.62 : 0.5), ofDividerAt: 0)
            }
        }
        appliedLayout = (showOutput, showMemory, showTrace)
        if editorHadFocus { window?.makeFirstResponder(editor.textView) }
        console.focusIfWaiting()
    }

    // MARK: Files

    func confirmDiscard() -> Bool {
        if editor.text == savedText { return true }
        let a = NSAlert()
        a.messageText = "להמשיך בלי לשמור?"
        a.informativeText = "יש שינויים בקוד שלא נשמרו לקובץ."
        a.addButton(withTitle: "המשך בלי לשמור")
        a.addButton(withTitle: "ביטול")
        return a.runModal() == .alertFirstButtonReturn
    }

    @objc func newFile() {
        guard confirmDiscard() else { return }
        currentURL = nil
        let code = starter(for: language)
        editor.text = code
        savedText = code
        applyLanguageUI()
        UserDefaults.standard.set(code, forKey: "lastCode")
    }

    @objc func openFile() {
        guard confirmDiscard() else { return }
        let p = NSOpenPanel()
        p.allowedContentTypes = [.init(filenameExtension: "cs") ?? .plainText, .init(filenameExtension: "java") ?? .plainText, .plainText]
        p.canChooseDirectories = false
        guard p.runModal() == .OK, let url = p.url else { return }
        guard let s = try? String(contentsOf: url, encoding: .utf8) else {
            NSSound.beep()
            return
        }
        let fileLanguage: Language = url.pathExtension.lowercased() == "java" ? .java : .csharp
        if fileLanguage != language {
            language = fileLanguage
            UserDefaults.standard.set(language.rawValue, forKey: "language")
        }
        currentURL = url
        editor.language = language
        editor.text = s
        savedText = s
        applyLanguageUI()
        UserDefaults.standard.set(s, forKey: "lastCode")
    }

    @objc func saveFile() {
        if let url = currentURL { write(to: url) } else { saveFileAs() }
    }

    @objc func saveFileAs() {
        let p = NSSavePanel()
        p.allowedContentTypes = [.init(filenameExtension: language == .java ? "java" : "cs") ?? .plainText]
        p.nameFieldStringValue = currentURL?.lastPathComponent ?? (language == .java ? "Main.java" : "Program.cs")
        guard p.runModal() == .OK, let url = p.url else { return }
        write(to: url)
    }

    func write(to url: URL) {
        do {
            try editor.text.write(to: url, atomically: true, encoding: .utf8)
            currentURL = url
            savedText = editor.text
            applyLanguageUI()
        } catch {
            let a = NSAlert(error: error)
            a.runModal()
        }
    }

    @objc func formatCode() {
        window.makeFirstResponder(editor.textView)
        editor.formatCode()
    }

    @objc func toggleCompletion() {
        completionEnabled.toggle()
        UserDefaults.standard.set(completionEnabled, forKey: "completionEnabled")
        applyCompletionState()
    }

    func applyCompletionState() {
        editor.textView.completion.enabled = completionEnabled
        completeButton.bezelColor = completionEnabled ? .systemGreen : nil
        completeButton.image = NSImage(systemSymbolName: completionEnabled ? "checkmark.circle.fill" : "xmark.circle", accessibilityDescription: nil)
        completeButton.toolTip = completionEnabled
            ? "השלמה אוטומטית דולקת: הצעות קופצות תוך כדי הקלדה (Tab/Enter לבחירה, Ctrl+Space לפתיחה ידנית). לחץ כדי לכבות. טיפ: cw או cr + Tab"
            : "השלמה אוטומטית כבויה. לחץ כדי להדליק"
        completeMenuItem?.state = completionEnabled ? .on : .off
    }

    // MARK: Snippet bar (editable list)

    func rebuildSnippetBar() {
        for v in snippetRow.arrangedSubviews { snippetRow.removeArrangedSubview(v); v.removeFromSuperview() }
        let label = NSTextField(labelWithString: "הוספת קוד מוכן:")
        label.font = NSFont.systemFont(ofSize: 11)
        label.textColor = .secondaryLabelColor
        snippetRow.addArrangedSubview(label)
        let symbols = ["printread": "text.insert", "for": "repeat", "array": "list.number",
                       "printarray": "text.line.first.and.arrowtriangle.forward"]
        for (i, r) in snippets.enumerated() where r.enabled {
            let title = r.label.isEmpty ? r.name : r.label
            let b = NSButton(title: "  " + title, target: self, action: #selector(insertRecord(_:)))
            b.tag = i
            b.bezelStyle = .rounded
            if let id = r.builtin, let sym = symbols[id] {
                b.image = NSImage(systemSymbolName: sym, accessibilityDescription: nil)
                b.imagePosition = .imageLeading
            } else {
                b.title = title
            }
            b.toolTip = r.name + (r.text.isEmpty ? "" : "\n\n" + String(r.text.prefix(300)))
            snippetRow.addArrangedSubview(b)
        }
    }

    @objc func checkForUpdates() { Updater.check(manual: true, window: window) }

    @objc func openSnippetEditor() {
        if snippetEditor == nil {
            let ed = SnippetEditor(records: snippets)
            ed.onChange = { [weak self] list in
                self?.snippets = list
                self?.rebuildSnippetBar()
            }
            ed.onTry = { [weak self] r in
                self?.window.makeKeyAndOrderFront(nil)
                self?.performSnippet(r)
            }
            snippetEditor = ed
        } else {
            snippetEditor?.records = snippets
        }
        snippetEditor?.show()
    }

    @objc func insertRecord(_ sender: NSButton) {
        guard sender.tag >= 0, sender.tag < snippets.count else { return }
        performSnippet(snippets[sender.tag])
    }

    func performSnippet(_ r: SnippetRecord) {
        switch r.builtin {
        case "printread": insertPrintAndRead()
        case "for": insertForLoop()
        case "array": insertArraySnippet()
        case "printarray": insertPrintArraySnippet()
        default:
            window.makeFirstResponder(editor.textView)
            editor.insertSnippet(r.text)
        }
    }

    @objc func insertPrintAndRead() {
        if language == .java {
            var snippet = "System.out.println(\"message\");\nint num = sc.nextInt();¦"
            if !editor.text.contains("new Scanner(") { snippet = "Scanner sc = new Scanner(System.in);\n" + snippet }
            editor.insertSnippet(snippet)
            if !editor.text.contains("import java.util.") { editor.insertImport("import java.util.Scanner;") }
        } else {
            editor.insertSnippet("Console.WriteLine(\"message\");\nint num = int.Parse(Console.ReadLine());¦")
        }
    }

    @objc func insertForLoop() {
        if language == .java {
            editor.insertSnippet("for (int i = 0; i < ¦; i++) {\n    \n}")
        } else {
            editor.insertSnippet("for (int i = 0; i < ¦; i++)\n{\n    \n}")
        }
    }

    /// An int array with varied values, inserted where the caret is.
    @objc func insertArraySnippet() {
        let text = editor.text
        func used(_ name: String) -> Bool {
            text.range(of: "\\b\(name)\\b", options: .regularExpression) != nil
        }
        let name = ["arr", "nums", "numbers", "data"].first { !used($0) } ?? "arr2"
        editor.insertSnippet("int[] \(name) = { 5, -3, 12, 0, 47, -18, 7, 12, 100, -1 };¦")
    }

    /// The PrintArray method (takes an int array and prints its values), inserted where the caret is.
    @objc func insertPrintArraySnippet() {
        let isJava = language == .java
        let call = isJava ? "printArray" : "PrintArray"
        if editor.text.range(of: "static\\s+void\\s+\(call)\\s*\\(", options: .regularExpression) != nil {
            NSSound.beep()          // already defined
            return
        }
        if isJava {
            editor.insertSnippet("""
            static void printArray(int[] arr) {
                for (int i = 0; i < arr.length; i++) {
                    System.out.print(arr[i] + " ");
                }
                System.out.println();
            }¦
            """)
        } else {
            editor.insertSnippet("""
            static void PrintArray(int[] arr)
            {
                for (int i = 0; i < arr.Length; i++)
                {
                    Console.Write(arr[i] + " ");
                }
                Console.WriteLine();
            }¦
            """)
        }
    }

    // MARK: Language

    @objc func chooseCSharp() { changeLanguage(.csharp, convert: true) }
    @objc func chooseJava() { changeLanguage(.java, convert: true) }

    @objc func languageChanged(_ sender: NSSegmentedControl) {
        changeLanguage(sender.selectedSegment == 1 ? .java : .csharp, convert: true)
    }

    func applyLanguageUI() {
        languageControl.selectedSegment = language == .java ? 1 : 0
        editor.language = language
        memoryView.language = language
        traceView.language = language
        if snippetRow != nil { rebuildSnippetBar() }
        window?.title = (currentURL.map { $0.lastPathComponent + " — " } ?? "") + "Tiny Code Lab"
    }

    func changeLanguage(_ new: Language, convert: Bool) {
        guard new != language else { applyLanguageUI(); return }
        guard !running else {
            NSSound.beep()
            applyLanguageUI()
            return
        }
        let old = language
        var warnings: [String] = []
        language = new
        UserDefaults.standard.set(new.rawValue, forKey: "language")
        currentURL = nil
        applyLanguageUI()
        if convert {
            let r = translateCode(editor.text, from: old, to: new)
            warnings = r.warnings
            editor.replaceAll(with: r.code)
        }
        if !warnings.isEmpty { showConversionWarnings(warnings, to: new) }
    }

    func showConversionWarnings(_ warnings: [String], to new: Language) {
        let a = NSAlert()
        a.messageText = "חלק מהקוד לא הומר אוטומטית"
        a.informativeText = "הקוד הוסב ל-\(new == .java ? "Java" : "C#"), אבל כדאי לבדוק את המקומות הבאים:\n\n"
            + warnings.prefix(8).map { "• " + $0 }.joined(separator: "\n")
            + (warnings.count > 8 ? "\n• ועוד \(warnings.count - 8)…" : "")
            + "\n\n(אפשר לבטל את ההמרה עם ⌘Z ולחזור לשפה הקודמת.)"
        a.addButton(withTitle: "הבנתי")
        a.runModal()
    }

    @objc func zoomIn() { fontSize = min(40, fontSize + 1); applyFontSize() }
    @objc func zoomOut() { fontSize = max(9, fontSize - 1); applyFontSize() }
    @objc func zoomReset() { fontSize = 14; applyFontSize() }

    /// View > Show Snippet Bar: the second toolbar row with the ready-made code buttons.
    @objc func toggleSnippetBar() {
        showSnippetBar.toggle()
        UserDefaults.standard.set(showSnippetBar, forKey: "showSnippetBar")
        applySnippetBar()
    }

    func applySnippetBar() {
        snippetContainer.isHidden = !showSnippetBar
        snippetHeight.constant = showSnippetBar ? 34 : 0
        snippetMenuItem?.state = showSnippetBar ? .on : .off
    }

    // MARK: Menu

    func buildMenu() {
        let main = NSMenu()
        func item(_ title: String, _ action: Selector?, _ key: String = "", _ mods: NSEvent.ModifierFlags = .command, target: AnyObject? = nil) -> NSMenuItem {
            let i = NSMenuItem(title: title, action: action, keyEquivalent: key)
            i.keyEquivalentModifierMask = mods
            if let t = target { i.target = t }
            return i
        }
        func submenu(_ title: String, _ items: [NSMenuItem]) {
            let m = NSMenu(title: title)
            items.forEach { m.addItem($0) }
            let host = NSMenuItem(title: title, action: nil, keyEquivalent: "")
            host.submenu = m
            main.addItem(host)
        }
        submenu("Tiny Code Lab", [
            item("About Tiny Code Lab", #selector(NSApplication.orderFrontStandardAboutPanel(_:))),
            item("Check for Updates…", #selector(checkForUpdates), target: self),
            .separator(),
            item("Hide Tiny Code Lab", #selector(NSApplication.hide(_:)), "h"),
            .separator(),
            item("Quit Tiny Code Lab", #selector(NSApplication.terminate(_:)), "q"),
        ])
        submenu("File", [
            item("New", #selector(newFile), "n", target: self),
            item("Open…", #selector(openFile), "o", target: self),
            .separator(),
            item("Save", #selector(saveFile), "s", target: self),
            item("Save As…", #selector(saveFileAs), "s", [.command, .shift], target: self),
            .separator(),
            item("Close Window", #selector(NSWindow.performClose(_:)), "w"),
        ])
        submenu("Edit", [
            item("Undo", Selector(("undo:")), "z"),
            item("Redo", Selector(("redo:")), "z", [.command, .shift]),
            .separator(),
            item("Cut", #selector(NSText.cut(_:)), "x"),
            item("Copy", #selector(NSText.copy(_:)), "c"),
            item("Paste", #selector(NSText.paste(_:)), "v"),
            item("Select All", #selector(NSText.selectAll(_:)), "a"),
            .separator(),
            item("Find…", #selector(NSResponder.performTextFinderAction(_:)), "f"),
        ])
        (main.items.last?.submenu?.items.last).map { $0.tag = Int(NSTextFinder.Action.showFindInterface.rawValue) }
        submenu("Language", [
            item("C#", #selector(chooseCSharp), "1", target: self),
            item("Java", #selector(chooseJava), "2", target: self),
        ])
        submenu("Code", [
            item("Format Code", #selector(formatCode), "f", [.command, .shift], target: self),
            item("Auto Complete", #selector(toggleCompletion), "", target: self),
            item("Insert Print + Read", #selector(insertPrintAndRead), "", target: self),
            item("Insert for Loop", #selector(insertForLoop), "", target: self),
        ])
        completeMenuItem = main.items.last?.submenu?.items.first(where: { $0.title == "Auto Complete" })
        submenu("Debug", [
            item("Start Step-by-Step", #selector(startDebug), "r", [.command, .shift], target: self),
            item("Step", #selector(stepInto), "'", target: self),
            item("Step Over", #selector(stepOver), ";", target: self),
            item("Continue", #selector(continueRun), "", target: self),
            item("Show/Hide Output", #selector(toggleOutput), "", target: self),
            item("Show/Hide Memory", #selector(toggleMemory), "", target: self),
            item("Show/Hide Trace Table", #selector(toggleTrace), "", target: self),
        ])
        submenu("Run", [
            item("Run", #selector(runProgram), "r", target: self),
            item("Stop", #selector(stopProgram), ".", target: self),
        ])
        submenu("View", [
            item("Bigger Text", #selector(zoomIn), "+", target: self),
            item("Smaller Text", #selector(zoomOut), "-", target: self),
            item("Actual Size", #selector(zoomReset), "0", target: self),
            .separator(),
            item("Show Snippet Bar", #selector(toggleSnippetBar), "", target: self),
        ])
        snippetMenuItem = main.items.last?.submenu?.items.first(where: { $0.title == "Show Snippet Bar" })
        submenu("Window", [
            item("Minimize", #selector(NSWindow.performMiniaturize(_:)), "m"),
            item("Zoom", #selector(NSWindow.performZoom(_:))),
        ])
        NSApp.mainMenu = main
    }
}

/// Records every step of a normal run (non-blocking) so the trace table is filled without stepping.
final class TraceRecorder: DebugDelegate {
    weak var app: AppDelegate?
    private var count = 0
    private let limit = 300
    init(app: AppDelegate) { self.app = app }

    func paused(_ snapshot: MemSnapshot) -> DebugAction {
        count += 1
        DispatchQueue.main.async { [weak app] in app?.traceView.add(snapshot) }
        if count >= limit {
            DispatchQueue.main.async { [weak app] in app?.traceView.markTruncated() }
            return .run
        }
        return .stepInto
    }
}
