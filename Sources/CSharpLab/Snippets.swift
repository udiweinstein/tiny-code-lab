import AppKit

/// One ready-made code entry: a free name, the button label, the code text and whether it shows in the bar.
/// `text` may contain "¦" to mark where the caret ends up.
struct SnippetRecord: Codable, Equatable {
    var id = UUID().uuidString
    var name: String
    var label: String
    var text: String
    /// Optional short word: typing it in the code and pressing Tab inserts this entry (empty = none).
    var command: String? = nil
    var enabled = true
    /// Set for the four original entries (they keep their language-aware smart behaviour until the text is edited).
    var builtin: String? = nil
}

enum SnippetStore {
    static let key = "snippets.v1"

    static func defaults() -> [SnippetRecord] {
        [
            SnippetRecord(name: "הדפס + קלט", label: "הדפס + קלט",
                          text: "Console.WriteLine(\"message\");\nint num = int.Parse(Console.ReadLine());¦",
                          builtin: "printread"),
            SnippetRecord(name: "לולאת for", label: "for",
                          text: "for (int i = 0; i < ¦; i++)\n{\n    \n}",
                          command: "for", enabled: false, builtin: "for"),
            SnippetRecord(name: "מערך שלמים", label: "מערך",
                          text: "int[] arr = { 5, -3, 12, 0, 47, -18, 7, 12, 100, -1 };¦",
                          builtin: "array"),
            SnippetRecord(name: "פעולה להדפסת מערך", label: "הדפסת מערך",
                          text: "static void PrintArray(int[] arr)\n{\n    for (int i = 0; i < arr.Length; i++)\n    {\n        Console.Write(arr[i] + \" \");\n    }\n    Console.WriteLine();\n}¦",
                          builtin: "printarray"),
            SnippetRecord(name: "קטע חדש", label: "חדש",
                          text: "if()\n{\n\n}",
                          command: "if", enabled: false),
        ]
    }

    static func load() -> [SnippetRecord] {
        if let d = UserDefaults.standard.data(forKey: key),
           let list = try? JSONDecoder().decode([SnippetRecord].self, from: d) {
            return list
        }
        return defaults()
    }

    static func save(_ list: [SnippetRecord]) {
        if let d = try? JSONEncoder().encode(list) { UserDefaults.standard.set(d, forKey: key) }
    }
}

/// The table editor window for the snippet list.
final class SnippetEditor: NSObject, NSTableViewDataSource, NSTableViewDelegate, NSTextViewDelegate, NSWindowDelegate {
    var records: [SnippetRecord]
    var onChange: (([SnippetRecord]) -> Void)?
    var onTry: ((SnippetRecord) -> Void)?

    let window: NSWindow
    private let table = NSTableView()
    private let codeView = NSTextView()
    private var loading = false

    init(records: [SnippetRecord]) {
        self.records = records
        window = NSWindow(contentRect: NSRect(x: 0, y: 0, width: 920, height: 470),
                          styleMask: [.titled, .closable, .resizable, .miniaturizable],
                          backing: .buffered, defer: false)
        super.init()
        window.title = "עריכת קוד מוכן"
        window.minSize = NSSize(width: 740, height: 360)
        window.isReleasedWhenClosed = false
        window.delegate = self
        build()
        window.center()
    }

    private func button(_ title: String, _ sel: Selector, symbol: String? = nil) -> NSButton {
        let b = NSButton(title: title, target: self, action: sel)
        b.bezelStyle = .rounded
        if let s = symbol {
            b.image = NSImage(systemSymbolName: s, accessibilityDescription: nil)
            b.imagePosition = .imageLeading
        }
        return b
    }

    private func build() {
        let content = window.contentView!

        // table
        func col(_ id: String, _ title: String, _ w: CGFloat, min: CGFloat) -> NSTableColumn {
            let c = NSTableColumn(identifier: NSUserInterfaceItemIdentifier(id))
            c.title = title
            c.width = w
            c.minWidth = min
            return c
        }
        table.addTableColumn(col("show", "מוצג", 50, min: 44))
        table.addTableColumn(col("name", "שם", 170, min: 80))
        table.addTableColumn(col("label", "תווית (על הכפתור)", 130, min: 80))
        table.addTableColumn(col("command", "פקודה (+TAB)", 90, min: 60))
        table.dataSource = self
        table.delegate = self
        table.rowHeight = 24
        table.allowsMultipleSelection = false
        table.usesAlternatingRowBackgroundColors = true
        let tableScroll = NSScrollView()
        tableScroll.documentView = table
        tableScroll.hasVerticalScroller = true
        tableScroll.borderType = .bezelBorder
        tableScroll.translatesAutoresizingMaskIntoConstraints = false

        // buttons under the table
        let add = button("הוסף", #selector(addRecord), symbol: "plus")
        let del = button("מחק", #selector(deleteRecord), symbol: "minus")
        let up = button("", #selector(moveUp), symbol: "arrow.up")
        let down = button("", #selector(moveDown), symbol: "arrow.down")
        let restore = button("החזר ברירת מחדל", #selector(restoreDefaults))
        let row1 = NSStackView(views: [add, del, up, down])
        row1.spacing = 6
        let exp = button("ייצוא לקובץ…", #selector(exportList), symbol: "square.and.arrow.up")
        let imp = button("ייבוא מקובץ…", #selector(importList), symbol: "square.and.arrow.down")
        let row2 = NSStackView(views: [restore, exp, imp])
        row2.spacing = 6
        let leftButtons = NSStackView(views: [row1, row2])
        leftButtons.orientation = .vertical
        leftButtons.alignment = .leading
        leftButtons.spacing = 6
        leftButtons.translatesAutoresizingMaskIntoConstraints = false

        // code editor
        let codeLabel = NSTextField(labelWithString: "הטקסט שיוכנס לקוד  (הסימן ¦ מציין איפה יעמוד הסמן אחרי ההכנסה)")
        codeLabel.font = NSFont.systemFont(ofSize: 11)
        codeLabel.textColor = .secondaryLabelColor
        codeLabel.translatesAutoresizingMaskIntoConstraints = false
        codeView.isRichText = false
        codeView.allowsUndo = true
        codeView.font = NSFont.monospacedSystemFont(ofSize: 13, weight: .regular)
        codeView.isAutomaticQuoteSubstitutionEnabled = false
        codeView.isAutomaticDashSubstitutionEnabled = false
        codeView.isAutomaticTextReplacementEnabled = false
        codeView.isAutomaticSpellingCorrectionEnabled = false
        codeView.isContinuousSpellCheckingEnabled = false
        codeView.smartInsertDeleteEnabled = false
        codeView.isHorizontallyResizable = false
        codeView.isVerticallyResizable = true
        codeView.autoresizingMask = [.width]
        codeView.textContainer?.widthTracksTextView = true
        codeView.textContainerInset = NSSize(width: 6, height: 6)
        codeView.delegate = self
        let codeScroll = NSScrollView()
        codeScroll.documentView = codeView
        codeScroll.hasVerticalScroller = true
        codeScroll.borderType = .bezelBorder
        codeScroll.translatesAutoresizingMaskIntoConstraints = false
        let tryButton = button("נסה בעורך", #selector(tryRecord), symbol: "play.fill")
        tryButton.toolTip = "מכניס את הקטע שנבחר לעורך הקוד הראשי, במקום הסמן"
        tryButton.translatesAutoresizingMaskIntoConstraints = false

        for v in [tableScroll, leftButtons, codeLabel, codeScroll, tryButton] { content.addSubview(v) }
        NSLayoutConstraint.activate([
            tableScroll.topAnchor.constraint(equalTo: content.topAnchor, constant: 12),
            tableScroll.leadingAnchor.constraint(equalTo: content.leadingAnchor, constant: 12),
            tableScroll.widthAnchor.constraint(equalToConstant: 490),
            leftButtons.topAnchor.constraint(equalTo: tableScroll.bottomAnchor, constant: 8),
            leftButtons.leadingAnchor.constraint(equalTo: tableScroll.leadingAnchor),
            leftButtons.bottomAnchor.constraint(equalTo: content.bottomAnchor, constant: -12),
            tableScroll.bottomAnchor.constraint(equalTo: leftButtons.topAnchor, constant: -8),

            codeLabel.topAnchor.constraint(equalTo: content.topAnchor, constant: 12),
            codeLabel.leadingAnchor.constraint(equalTo: tableScroll.trailingAnchor, constant: 14),
            codeLabel.trailingAnchor.constraint(lessThanOrEqualTo: content.trailingAnchor, constant: -12),
            codeScroll.topAnchor.constraint(equalTo: codeLabel.bottomAnchor, constant: 6),
            codeScroll.leadingAnchor.constraint(equalTo: codeLabel.leadingAnchor),
            codeScroll.trailingAnchor.constraint(equalTo: content.trailingAnchor, constant: -12),
            codeScroll.bottomAnchor.constraint(equalTo: tryButton.topAnchor, constant: -8),
            tryButton.trailingAnchor.constraint(equalTo: content.trailingAnchor, constant: -12),
            tryButton.bottomAnchor.constraint(equalTo: content.bottomAnchor, constant: -12),
        ])
        table.reloadData()
        if !records.isEmpty { table.selectRowIndexes(IndexSet(integer: 0), byExtendingSelection: false) }
        loadSelectedText()
    }

    func show() {
        window.makeKeyAndOrderFront(nil)
    }

    /// Shows a (possibly changed) list, e.g. when the window is opened again from another code window.
    func reload(_ list: [SnippetRecord]) {
        records = list
        table.reloadData()
        if !records.isEmpty { table.selectRowIndexes(IndexSet(integer: 0), byExtendingSelection: false) }
        loadSelectedText()
    }

    private func changed() {
        SnippetStore.save(records)
        onChange?(records)
    }

    private var selected: Int? {
        let r = table.selectedRow
        return r >= 0 && r < records.count ? r : nil
    }

    private func loadSelectedText() {
        loading = true
        if let r = selected {
            codeView.string = records[r].text
            codeView.isEditable = true
        } else {
            codeView.string = ""
            codeView.isEditable = false
        }
        loading = false
    }

    // MARK: Actions

    @objc private func addRecord() {
        records.append(SnippetRecord(name: "קטע חדש", label: "חדש", text: ""))
        changed()
        table.reloadData()
        let i = records.count - 1
        table.selectRowIndexes(IndexSet(integer: i), byExtendingSelection: false)
        table.scrollRowToVisible(i)
        loadSelectedText()
        table.editColumn(1, row: i, with: nil, select: true)
    }

    @objc private func deleteRecord() {
        guard let r = selected else { NSSound.beep(); return }
        records.remove(at: r)
        changed()
        table.reloadData()
        if !records.isEmpty {
            table.selectRowIndexes(IndexSet(integer: min(r, records.count - 1)), byExtendingSelection: false)
        }
        loadSelectedText()
    }

    private func move(_ d: Int) {
        guard let r = selected, r + d >= 0, r + d < records.count else { NSSound.beep(); return }
        records.swapAt(r, r + d)
        changed()
        table.reloadData()
        table.selectRowIndexes(IndexSet(integer: r + d), byExtendingSelection: false)
    }
    @objc private func moveUp() { move(-1) }
    @objc private func moveDown() { move(1) }

    @objc private func restoreDefaults() {
        let have = Set(records.compactMap { $0.builtin })
        let missing = SnippetStore.defaults().filter { $0.builtin != nil && !have.contains($0.builtin!) }
        guard !missing.isEmpty else {
            let a = NSAlert()
            a.messageText = "כל הקטעים המקוריים כבר ברשימה"
            a.informativeText = "קטע מקורי שערכת את הטקסט שלו נחשב קטע שלך. כדי לקבל שוב את המקורי, מחק את הקטע ולחץ שוב."
            a.beginSheetModal(for: window)
            return
        }
        records = missing + records
        changed()
        table.reloadData()
        table.selectRowIndexes(IndexSet(integer: 0), byExtendingSelection: false)
        loadSelectedText()
    }

    @objc private func exportList() {
        let panel = NSSavePanel()
        panel.nameFieldStringValue = "קוד מוכן.json"
        panel.allowedFileTypes = ["json"]
        panel.beginSheetModal(for: window) { [weak self] resp in
            guard resp == .OK, let url = panel.url, let self = self else { return }
            let enc = JSONEncoder()
            enc.outputFormatting = [.prettyPrinted, .withoutEscapingSlashes]
            do {
                try enc.encode(self.records).write(to: url)
            } catch {
                self.alert("הייצוא נכשל", error.localizedDescription)
            }
        }
    }

    @objc private func importList() {
        let panel = NSOpenPanel()
        panel.allowedFileTypes = ["json"]
        panel.allowsMultipleSelection = false
        panel.beginSheetModal(for: window) { [weak self] resp in
            guard resp == .OK, let url = panel.url, let self = self else { return }
            guard let data = try? Data(contentsOf: url),
                  var list = try? JSONDecoder().decode([SnippetRecord].self, from: data) else {
                self.alert("הייבוא נכשל", "הקובץ אינו רשימת קוד מוכן תקינה.")
                return
            }
            for i in list.indices { list[i].id = UUID().uuidString }
            let a = NSAlert()
            a.messageText = "ייבוא \(list.count) קטעים"
            a.informativeText = "להוסיף אותם לסוף הרשימה הקיימת, או להחליף את הרשימה כולה?"
            a.addButton(withTitle: "הוסף לרשימה")
            a.addButton(withTitle: "החלף את הרשימה")
            a.addButton(withTitle: "ביטול")
            a.beginSheetModal(for: self.window) { r in
                if r == .alertFirstButtonReturn { self.records += list }
                else if r == .alertSecondButtonReturn { self.records = list }
                else { return }
                self.changed()
                self.table.reloadData()
                if !self.records.isEmpty { self.table.selectRowIndexes(IndexSet(integer: 0), byExtendingSelection: false) }
                self.loadSelectedText()
            }
        }
    }

    private func alert(_ title: String, _ text: String) {
        let a = NSAlert()
        a.messageText = title
        a.informativeText = text
        a.beginSheetModal(for: window)
    }

    @objc private func tryRecord() {
        guard let r = selected else { NSSound.beep(); return }
        onTry?(records[r])
    }

    // MARK: Table

    func numberOfRows(in tableView: NSTableView) -> Int { records.count }

    func tableView(_ tableView: NSTableView, viewFor tableColumn: NSTableColumn?, row: Int) -> NSView? {
        guard let id = tableColumn?.identifier.rawValue, row < records.count else { return nil }
        let rec = records[row]
        if id == "show" {
            let b = NSButton(checkboxWithTitle: "", target: self, action: #selector(toggleShown(_:)))
            b.state = rec.enabled ? .on : .off
            return b
        }
        let tf = NSTextField()
        tf.isBordered = false
        tf.drawsBackground = false
        tf.isEditable = true
        tf.lineBreakMode = .byTruncatingTail
        tf.stringValue = id == "name" ? rec.name : id == "command" ? (rec.command ?? "") : rec.label
        tf.identifier = NSUserInterfaceItemIdentifier(id)
        tf.target = self
        tf.action = #selector(cellEdited(_:))
        return tf
    }

    @objc private func toggleShown(_ sender: NSButton) {
        let r = table.row(for: sender)
        guard r >= 0, r < records.count else { return }
        records[r].enabled = sender.state == .on
        changed()
    }

    @objc private func cellEdited(_ sender: NSTextField) {
        let r = table.row(for: sender)
        guard r >= 0, r < records.count else { return }
        switch sender.identifier?.rawValue {
        case "name": records[r].name = sender.stringValue
        case "command":
            // a command is a single word: letters, digits, underscore
            let c = sender.stringValue.trimmingCharacters(in: .whitespacesAndNewlines)
            records[r].command = c.isEmpty ? nil : c
            sender.stringValue = c
        default: records[r].label = sender.stringValue
        }
        changed()
    }

    func tableViewSelectionDidChange(_ notification: Notification) {
        loadSelectedText()
    }

    // MARK: Text

    func textDidChange(_ notification: Notification) {
        guard !loading, let r = selected else { return }
        records[r].text = codeView.string
        records[r].builtin = nil
        changed()
    }
}
