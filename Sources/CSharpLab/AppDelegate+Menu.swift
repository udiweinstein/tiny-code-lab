import AppKit

/// The application: owns the code windows (any number) and the menu bar.
final class AppDelegate: NSObject, NSApplicationDelegate {
    var controllers: [LabWindowController] = []

    func applicationDidFinishLaunching(_ notification: Notification) {
        buildMenu()
        let first = openWindow(from: nil, primary: true)
        DispatchQueue.main.asyncAfter(deadline: .now() + 3) { Updater.check(manual: false, window: first.window) }
    }

    @discardableResult
    func openWindow(from other: NSWindow?, primary: Bool = false) -> LabWindowController {
        let c = LabWindowController()
        c.owner = self
        c.isPrimary = primary
        c.cascadeFrom = other
        controllers.append(c)
        c.start()
        return c
    }

    func closed(_ c: LabWindowController) {
        // keep the controller alive until the window has finished closing
        DispatchQueue.main.async { [weak self] in self?.controllers.removeAll { $0 === c } }
    }

    func applicationShouldTerminateAfterLastWindowClosed(_ sender: NSApplication) -> Bool { true }

    /// Quit: ask about unsaved code in every window.
    func applicationShouldTerminate(_ sender: NSApplication) -> NSApplication.TerminateReply {
        for c in controllers where !c.confirmClose() { return .terminateCancel }
        return .terminateNow
    }

    func applicationWillTerminate(_ notification: Notification) {
        controllers.forEach { $0.interpreter?.stopRequested = true }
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
            item("Check for Updates…", #selector(LabWindowController.checkForUpdates)),
            .separator(),
            item("Hide Tiny Code Lab", #selector(NSApplication.hide(_:)), "h"),
            .separator(),
            item("Quit Tiny Code Lab", #selector(NSApplication.terminate(_:)), "q"),
        ])
        submenu("File", [
            item("New Window", #selector(LabWindowController.newWindow), "n"),
            item("Open…", #selector(LabWindowController.openFile), "o"),
            .separator(),
            item("Save", #selector(LabWindowController.saveFile), "s"),
            item("Save As…", #selector(LabWindowController.saveFileAs), "s", [.command, .shift]),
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
            item("C#", #selector(LabWindowController.chooseCSharp), "1"),
            item("Java", #selector(LabWindowController.chooseJava), "2"),
        ])
        submenu("Code", [
            item("Format Code", #selector(LabWindowController.formatCode), "f", [.command, .shift]),
            item("Auto Complete", #selector(LabWindowController.toggleCompletion), ""),
            item("Insert Print + Read", #selector(LabWindowController.insertPrintAndRead), ""),
            item("Insert for Loop", #selector(LabWindowController.insertForLoop), ""),
        ])
        submenu("Debug", [
            item("Start Step-by-Step", #selector(LabWindowController.startDebug), "r", [.command, .shift]),
            item("Step", #selector(LabWindowController.stepInto), "'"),
            item("Step Over", #selector(LabWindowController.stepOver), ";"),
            item("Continue", #selector(LabWindowController.continueRun), ""),
            item("Show/Hide Output", #selector(LabWindowController.toggleOutput), ""),
            item("Show/Hide Memory", #selector(LabWindowController.toggleMemory), ""),
            item("Show/Hide Trace Table", #selector(LabWindowController.toggleTrace), ""),
        ])
        submenu("Run", [
            item("Run", #selector(LabWindowController.runProgram), "r"),
            item("Stop", #selector(LabWindowController.stopProgram), "."),
        ])
        submenu("View", [
            item("Bigger Text", #selector(LabWindowController.zoomIn), "+"),
            item("Smaller Text", #selector(LabWindowController.zoomOut), "-"),
            item("Actual Size", #selector(LabWindowController.zoomReset), "0"),
            .separator(),
            item("Show Snippet Bar", #selector(LabWindowController.toggleSnippetBar), ""),
        ])
        submenu("Window", [
            item("Minimize", #selector(NSWindow.performMiniaturize(_:)), "m"),
            item("Zoom", #selector(NSWindow.performZoom(_:))),
        ])
        NSApp.windowsMenu = main.items.last?.submenu
        NSApp.mainMenu = main
    }
}

