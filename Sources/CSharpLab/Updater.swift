import AppKit

/// Checks GitHub for a newer release. Only the public releases page is contacted; nothing about the user is sent.
enum Updater {
    static let repo = "udiweinstein/tiny-code-lab"
    static let lastCheckKey = "lastUpdateCheck"

    static var currentVersion: String {
        (Bundle.main.infoDictionary?["CFBundleShortVersionString"] as? String) ?? "0"
    }

    /// true if `a` is a newer version than `b` (numeric, dotted, a leading "v" is ignored)
    static func isNewer(_ a: String, than b: String) -> Bool {
        func parts(_ s: String) -> [Int] {
            s.trimmingCharacters(in: CharacterSet(charactersIn: "vV ")).split(separator: ".").map { Int($0) ?? 0 }
        }
        let x = parts(a), y = parts(b)
        for i in 0..<max(x.count, y.count) {
            let p = i < x.count ? x[i] : 0, q = i < y.count ? y[i] : 0
            if p != q { return p > q }
        }
        return false
    }

    /// `manual` = the user asked: always report the result. Otherwise only speak up when there is a new version.
    static func check(manual: Bool, window: NSWindow?) {
        let d = UserDefaults.standard
        if !manual {
            let last = d.double(forKey: lastCheckKey)
            if Date().timeIntervalSince1970 - last < 24 * 3600 { return }
        }
        guard let url = URL(string: "https://api.github.com/repos/\(repo)/releases/latest") else { return }
        var req = URLRequest(url: url, timeoutInterval: 10)
        req.setValue("TinyCodeLab", forHTTPHeaderField: "User-Agent")
        req.setValue("application/vnd.github+json", forHTTPHeaderField: "Accept")
        URLSession.shared.dataTask(with: req) { data, _, _ in
            var tag: String?
            var page: String?
            if let data = data, let obj = try? JSONSerialization.jsonObject(with: data) as? [String: Any] {
                tag = obj["tag_name"] as? String
                page = obj["html_url"] as? String
            }
            DispatchQueue.main.async {
                if tag != nil { d.set(Date().timeIntervalSince1970, forKey: lastCheckKey) }
                guard let tag = tag else {
                    if manual { show("לא ניתן לבדוק עדכונים", "בדוק את החיבור לאינטרנט ונסה שוב.", nil, window) }
                    return
                }
                if isNewer(tag, than: currentVersion) {
                    show("יש גרסה חדשה: \(tag)", "הגרסה שלך: \(currentVersion). אפשר להוריד את החדשה מדף הפרויקט.",
                         page.flatMap(URL.init(string:)) ?? URL(string: "https://github.com/\(repo)/releases/latest"), window)
                } else if manual {
                    show("הגרסה שלך מעודכנת", "Tiny Code Lab \(currentVersion) היא הגרסה האחרונה.", nil, window)
                }
            }
        }.resume()
    }

    private static func show(_ title: String, _ text: String, _ download: URL?, _ window: NSWindow?) {
        let a = NSAlert()
        a.messageText = title
        a.informativeText = text
        if download != nil {
            a.addButton(withTitle: "פתח את דף ההורדה")
            a.addButton(withTitle: "אחר כך")
        }
        let handle: (NSApplication.ModalResponse) -> Void = { r in
            if r == .alertFirstButtonReturn, let u = download { NSWorkspace.shared.open(u) }
        }
        if let w = window { a.beginSheetModal(for: w, completionHandler: handle) } else { handle(a.runModal()) }
    }
}
