// SPDX-License-Identifier: BSD-3-Clause
import AppKit
import ServiceManagement
import CryptoKit

enum Operation: Int, CaseIterable {
    case restartWindows, restartMac, nextWindows, nextMac, clear, status
    var command: String {
        switch self {
        case .restartWindows, .nextWindows: return "win"
        case .restartMac, .nextMac: return "mac"
        case .clear: return "clear"
        case .status: return "status"
        }
    }
    var restart: Bool { self == .restartWindows || self == .restartMac }
    var title: String {
        switch self {
        case .restartWindows: return "重启到 Windows"
        case .restartMac: return "重启到 macOS"
        case .nextWindows: return "下次启动 Windows"
        case .nextMac: return "下次启动 macOS"
        case .clear: return "取消一次性指定"
        case .status: return "查看下次启动目标…"
        }
    }
    var symbol: String {
        switch self {
        case .restartWindows: return "arrow.right.circle"
        case .restartMac: return "arrow.clockwise"
        case .nextWindows: return "display"
        case .nextMac: return "desktopcomputer"
        case .clear: return "xmark.circle"
        case .status: return "magnifyingglass"
        }
    }
}

struct Problem: LocalizedError {
    let errorDescription: String?
    init(_ message: String) { errorDescription = message }
}

func script(_ code: String) throws -> String {
    var error: NSDictionary?
    guard let source = NSAppleScript(source: code) else { throw Problem("无法创建系统脚本。") }
    let result = source.executeAndReturnError(&error)
    if let issue = error {
        let id = (issue[NSAppleScript.errorNumber] as? NSNumber)?.intValue ?? 0
        if id == -128 { throw CancellationError() }
        throw Problem((issue[NSAppleScript.errorMessage] as? String) ?? "系统操作失败，错误码 \(id)。")
    }
    return result.stringValue ?? ""
}

func adminScript(_ op: Operation) throws -> String {
    guard let root = Bundle.main.resourceURL else { throw Problem("应用包不完整。") }
    // Both files are pinned by the local build. Verify them again inside the elevated shell.
    for (name, expected) in [("helper.py", helperSHA), ("profile.json", profileSHA)] {
        let data = try Data(contentsOf: root.appendingPathComponent(name))
        let hash = SHA256.hash(data: data).map { String(format: "%02x", $0) }.joined()
        guard hash == expected else { throw Problem("本地组件已变更，请先验证应用。") }
    }
    let dir = root.path.replacingOccurrences(of: "\\", with: "\\\\").replacingOccurrences(of: "\"", with: "\\\"")
    return """
    set folderName to quoted form of "\(dir)"
    set task to "cd " & folderName & " && test $(/usr/bin/shasum -a 256 helper.py | /usr/bin/cut -c1-64) = \(helperSHA) && test $(/usr/bin/shasum -a 256 profile.json | /usr/bin/cut -c1-64) = \(profileSHA) && exec /usr/bin/python3 -I -S helper.py \(op.command)"
    do shell script task with administrator privileges
    """
}

let rebootScript = "tell application \"System Events\" to restart"

final class Delegate: NSObject, NSApplicationDelegate, NSMenuDelegate {
    private let menu = NSMenu()
    private var item: NSStatusItem!
    private var login: NSMenuItem!
    private var busy = false

    private func action(_ op: Operation) {
        let entry = NSMenuItem(title: op.title + (op.restart ? "…" : ""), action: #selector(performAction(_:)), keyEquivalent: "")
        entry.image = NSImage(systemSymbolName: op.symbol, accessibilityDescription: nil)
        entry.target = self
        entry.tag = op.rawValue
        menu.addItem(entry)
    }
    private func hint(_ text: String) {
        let entry = NSMenuItem(title: text, action: nil, keyEquivalent: "")
        entry.isEnabled = false
        menu.addItem(entry)
    }
    func makeMenu() {
        menu.delegate = self
        hint("双系统切换  ·  常规启动 macOS  5 分钟")
        action(.restartWindows)
        action(.restartMac)
        menu.addItem(.separator())
        hint("仅指定下一次  ·  10 秒后进入")
        action(.nextWindows)
        action(.nextMac)
        action(.clear)
        action(.status)
        menu.addItem(.separator())
        login = menu.addItem(withTitle: "登录时打开", action: #selector(toggleLogin), keyEquivalent: "")
        login.target = self
        menu.addItem(withTitle: "退出双系统切换", action: #selector(NSApplication.terminate(_:)), keyEquivalent: "q")
    }
    func menuWillOpen(_ menu: NSMenu) {
        login.state = SMAppService.mainApp.status == .enabled ? .on : .off
    }
    func applicationDidFinishLaunching(_ notification: Notification) {
        makeMenu()
        item = NSStatusBar.system.statusItem(withLength: NSStatusItem.squareLength)
        item.button?.image = NSImage(systemSymbolName: "arrow.left.arrow.right.circle", accessibilityDescription: "双系统切换")
        item.button?.imagePosition = .imageOnly
        item.button?.toolTip = "DualBoot Bridge · 选择下一次启动的系统"
        item.menu = menu
        if CommandLine.arguments.contains("--login"), [.notRegistered, .notFound].contains(SMAppService.mainApp.status) {
            do { try SMAppService.mainApp.register() }
            catch { NSLog("Login item registration failed: %@", error.localizedDescription) }
        }
    }
    func applicationShouldHandleReopen(_ sender: NSApplication, hasVisibleWindows flag: Bool) -> Bool {
        item?.button?.performClick(nil)
        return true
    }
    @objc func toggleLogin() {
        do {
            let service = SMAppService.mainApp
            if service.status == .enabled { try service.unregister() }
            else if service.status == .requiresApproval { SMAppService.openSystemSettingsLoginItems() }
            else { try service.register() }
            if service.status == .requiresApproval { SMAppService.openSystemSettingsLoginItems() }
        } catch { _ = alert("登录项设置未完成", error.localizedDescription) }
    }
    private func alert(_ title: String, _ message: String, confirm: String? = nil) -> Bool {
        NSApp.activate(ignoringOtherApps: true)
        let panel = NSAlert()
        panel.messageText = title
        panel.informativeText = message
        panel.addButton(withTitle: confirm ?? "好")
        if confirm != nil {
            panel.addButton(withTitle: "取消").keyEquivalent = "\u{1b}"
        }
        return panel.runModal() == .alertFirstButtonReturn
    }
    @objc func performAction(_ sender: NSMenuItem) {
        guard let op = Operation(rawValue: sender.tag), !busy else { return }
        busy = true
        defer { busy = false }
        if op.restart && !alert(op.title + "？", "请先保存工作。验证后会请求系统正常重启。请从测试 EFI 启动，倒计时 10 秒，按方向键可改选。若取消系统重启，指定仍保留到下次启动。", confirm: "保存选择并重启") { return }
        let result: String
        do {
            result = try script(adminScript(op)).trimmingCharacters(in: .whitespacesAndNewlines)
            let expected = op == .clear ? "default" : op.command
            guard ["default", "mac", "win"].contains(result), op == .status || result == expected else {
                throw Problem("未收到预期的回读结果。")
            }
        } catch is CancellationError { return }
        catch {
            _ = alert("未能确认启动目标，未请求重启", error.localizedDescription + "\n可用「查看下次启动目标」检查。")
            return
        }
        let detail = result == "default" ? "macOS · 5 分钟" : (result == "win" ? "Windows" : "macOS") + " · 10 秒"
        if op.restart {
            do { _ = try script(rebootScript) }
            catch { _ = alert("已指定 \(detail)，请手动重启", "如需撤销，可点「取消一次性指定」。\n" + error.localizedDescription) }
        } else {
            _ = alert("下次启动   " + detail, "从测试 EFI 启动时生效。方向键可改选，回车立即进入。")
        }
    }
    func verifyMenu() throws {
        makeMenu()
        let actions = menu.items.filter { $0.action == #selector(performAction(_:)) }
        precondition(actions.map(\.tag) == Operation.allCases.map(\.rawValue))
        precondition(Operation.allCases.map(\.command) == ["win", "mac", "win", "mac", "clear", "status"])
        precondition(Operation.allCases.map(\.restart) == [true,true,false,false,false,false])
        for op in Operation.allCases {
            var e: NSDictionary?
            let s = try adminScript(op)
            guard NSAppleScript(source: s)?.compileAndReturnError(&e) == true else { throw Problem("AppleScript compile error \(String(describing: e))") }
            print(op.title, op.command, op.restart)
        }
        print("PASS menu bindings, resource hashes, administrator scripts")
    }
}

let app = NSApplication.shared
let delegate = Delegate()
app.setActivationPolicy(.accessory)
if CommandLine.arguments.contains("--check-menu") {
    do { try delegate.verifyMenu() } catch { print(error.localizedDescription); exit(1) }
} else if CommandLine.arguments.contains("--login-status") {
    print(SMAppService.mainApp.status.rawValue)
} else {
    app.delegate = delegate
    app.run()
}
