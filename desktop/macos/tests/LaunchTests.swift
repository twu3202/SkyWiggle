import Foundation

// Compile with src/Launch.swift only. No live catalog, Launch Services lookup, or dispatch.
@main struct LaunchTests {
    private struct Failure: Error { let message: String }
    @MainActor static func main() {
        do { try run() }
        catch { print("LaunchTests failed", error); exit(1) }
    }
    @MainActor static func run() throws {
        let fm = FileManager.default
        let home = fm.temporaryDirectory.resolvingSymlinksInPath().appending(path: UUID().uuidString, directoryHint: .isDirectory)
        func folder(_ name: String) throws -> URL {
            let path = home.appending(path: name, directoryHint: .isDirectory)
            try fm.createDirectory(at: path, withIntermediateDirectories: true)
            return path
        }
        let root = try folder("Apps")
        defer { try? fm.removeItem(at: home) }
        let downloads = try folder("Downloads")
        let project = try folder("Project/资料")
        _ = try folder("Documents/Archive")
        try Data().write(to: home.appending(path: "File"))
        try fm.createSymbolicLink(at: home.appending(path: "Link"), withDestinationURL: downloads)
        try fm.createSymbolicLink(at: root.appending(path: "Alias.app"), withDestinationURL: project)

        // A four-byte stub passes the file-type check but cannot execute.
        func fixture(_ path: String, _ label: String, _ translated: String, script: Bool = false) throws -> URL {
            let app = try folder("Apps/\(path).app")
            let bin = try folder("Apps/\(path).app/Contents/MacOS")
            let local = try folder("Apps/\(path).app/Contents/Resources/zh-Hans.lproj")
            let info = ["CFBundlePackageType": "APPL", "CFBundleExecutable": "Stub", "CFBundleName": label]
            try PropertyListEncoder().encode(info).write(to: app.appending(path: "Contents/Info.plist"))
            try PropertyListEncoder().encode(["CFBundleDisplayName": translated]).write(to: local.appending(path: "InfoPlist.strings"))
            let stub = bin.appending(path: "Stub")
            try Data(script ? [35,33,32,32] : [0xcf,0xfa,0xed,0xfe]).write(to: stub)
            try fm.setAttributes([.posixPermissions: 0o700], ofItemAtPath: stub.path)
            return app
        }
        let first = try fixture("Nova", "Aurora Writer", "星空编辑器")
        let second = try fixture("Other/Notes", "Cloud Writer", "云笔记")
        let draw = try fixture("Draw", "Writerly", "画板")
        let pens = try fixture("Pens", "Drawing Studio", "画板")
        let cloud = try fixture("Sky", "Cloud", "新云")
        _ = try fixture("Broken", "Broken", "伪应用", script: true)
        _ = try fixture("Unsafe", "Script Editor", "脚本编辑器")
        _ = try fixture("Sky/Inside", "Nested", "内嵌")
        try fm.moveItem(at: root.appending(path: "Sky/Inside.app"), to: cloud.appending(path: "Contents/Inside.app"))
        let apps = LaunchApp.index([root])
        guard apps.count == 5 else { throw Failure(message: "catalog \(apps.map(\.title))") }
        var lookup: URL? = second
        var reads = 0, checks = 0
        func resolve(_ text: String) throws -> [LaunchChoice]? {
            try Launcher.resolve(text, home: home, apps: { reads += 1; return apps }, handler: { role in
                role == .browser ? lookup : nil
            })
        }
        func expect(_ text: String, _ paths: URL...) throws {
            checks += 1
            let choices: [LaunchChoice]
            do { choices = try resolve(text) ?? [] }
            catch { throw Failure(message: "\(text): \(error)") }
            guard choices.map(\.detail).sorted() == paths.map(\.path).sorted() else { throw Failure(message: text) }
            for choice in choices { try choice.validate() }
        }
        func reject(_ text: String) throws {
            checks += 1
            if let choices = try? resolve(text) {
                throw Failure(message: "accepted \(text) -> \(choices.map(\.title))")
            }
        }
        func stale(_ choice: LaunchChoice) throws {
            checks += 1
            if (try? choice.validate()) != nil { throw Failure(message: "stale \(choice.title)") }
        }
        for text in ["输入你好", "滚动", "取消打开网页浏览器", "点击打开", "开始练习", "不要打开网页", "openbrowser", "把文本输入到搜索框"] {
            guard try resolve(text) == nil else { throw Failure(message: text) }
            checks += 1
        }
        try expect("打开文件管理器，然后打开下载文件夹", downloads)
        try expect("请 帮 我 打 开 访 达 ， 然 后 进 入 下 载 目 录 。", downloads)
        try expect("打开访达，然后打开主目录里的Project里的资料", project)
        try expect("打开访达", home)
        try expect("Please open Finder, then go to Downloads", downloads)
        try expect("Open the Documents folder and then enter Archive", home.appending(path: "Documents/Archive"))
        try expect("打开主目录，然后进入 Project，再打开资料", project)
        try expect("打开主目录里的下载文件夹", downloads)
        guard reads == 0 else { throw Failure(message: "unexpected scan") }
        for text in ["打开网页浏览器","打开系统默认浏览器","打开一个新网页","请帮我把浏览器打开","麻烦您开个网页吧！",
                     "可以帮我打开浏览器吗？","open the browser","launch my default browser.","Could you please open a web browser for me?"] {
            try expect(text, second)
        }
        for text in ["启动星空编辑器","打开 Aurora Writer","打开编辑器","Open Nova","open AW","打开Ｎｏｖａ"] {
            try expect(text, first)
        }
        try expect("open Writer", first, second)
        try expect("打开云笔记", second)
        try expect("打开画板", draw, pens)
        try expect("打开新云", cloud)
        try expect("Open Cloud", cloud)
        for text in ["打开", "打开应用", "别打开浏览器", "打开浏览器？", "打开浏览器了吗", "Open Wri", "open Note",
                     "打开访达再打开云笔记", "打开文件管理器，然后打开文件管理器", "打开主目录里的..",
                     "打开主目录里的File", "打开主目录里的Link", "打开主目录里的Link里的资料", "打开主目录里的Apps里的Nova.app",
                     "打开 /Applications/Nova.app", "打开文件夹", "打开主目录里的不存在", "打开主目录里的.hidden", "open ./Nova",
                     "打开终端", "打开脚本编辑器", "打开伪应用", "打开邮件客户端", "打开星空编辑器然后打开云笔记", "打开内嵌",
                     "打开主目录里的主目录", "打开默认画板", "打开星空编辑器\u{202e}", "打开 新云 --flag",
                     "打开星空编辑器并点击文件", "打开网页 https://example.invalid", "打开 file:///tmp", "启动 bash", "open --args"] {
            try reject(text)
        }
        for base in ["打开下载目录", "打开星空编辑器", "打开浏览器", "open Nova"] {
            for tail in ["\u{200b}", "\n", "\0", " --private", " -x", "; exit", " && ok", " | more", "/..", ".sh", "不要了", "然后删除文件"] {
                try reject(base + tail)
            }
        }
        let browser = try resolve("打开浏览器")![0]
        lookup = first
        try stale(browser)
        lookup = nil
        try reject("打开浏览器")
        lookup = URL(string: "https://example.invalid\(second.path)")
        try reject("打开浏览器")
        let previous = try resolve("打开云笔记")![0]
        let executable = second.appending(path: "Contents/MacOS/Stub")
        try fm.setAttributes([.modificationDate: Date(timeIntervalSince1970: 10)], ofItemAtPath: executable.path)
        try stale(previous)
        let chosen = try resolve("打开星空编辑器")![0]
        try fm.moveItem(at: first, to: root.appending(path: "Retired.app"))
        _ = try fixture("Nova", "Aurora Writer", "星空编辑器")
        try stale(chosen)
        let oldFolder = try resolve("打开下载文件夹")![0]
        try fm.moveItem(at: downloads, to: home.appending(path: "Old"))
        try fm.createSymbolicLink(at: downloads, withDestinationURL: project)
        try stale(oldFolder)
        print("LaunchTests passed \(checks) checks using temporary fixtures, no GUI dispatch")
    }
}
