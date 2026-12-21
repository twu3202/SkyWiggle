import AppKit
import UniformTypeIdentifiers

private struct LaunchFailure: LocalizedError {
    let errorDescription: String?
    init(_ message: String) { errorDescription = message }
    static let syntax = LaunchFailure("请给出一个应用名称，或从主目录、下载、桌面等位置开始的文件夹。")
    static let changed = LaunchFailure("目标已变化或确认已过期，请重新提交。")
}

struct LaunchChoice {
    let title: String
    let detail: String
    let folder: Bool
    fileprivate let verify: @MainActor () throws -> Void
    private let expires = ContinuousClock.now + .seconds(30)

    fileprivate init(_ title: String, _ path: URL, folder: Bool, verify: @escaping @MainActor () throws -> Void) {
        self.title = title
        self.detail = path.path
        self.folder = folder
        self.verify = verify
    }

    @MainActor func validate() throws {
        try Task.checkCancellation()
        guard ContinuousClock.now < expires else { throw LaunchFailure.changed }
        try verify()
    }

    // Only called by the UI after confirmation of this specific candidate.
    @MainActor func open() async throws {
        try validate()
        let config = NSWorkspace.OpenConfiguration()
        config.activates = true
        let target = URL(fileURLWithPath: detail, isDirectory: true)
        if folder {
            let finder = URL(fileURLWithPath: "/System/Library/CoreServices/Finder.app", isDirectory: true)
            _ = try await NSWorkspace.shared.open([target], withApplicationAt: finder, configuration: config)
        } else {
            _ = try await NSWorkspace.shared.openApplication(at: target, configuration: config)
        }
    }
}

private extension String {
    func matchesLaunch(_ regex: String) -> Bool {
        range(of: regex, options: [.regularExpression, .caseInsensitive]) != nil
    }
    func replacingLaunch(_ regex: String, _ replacement: String = "") -> String {
        replacingOccurrences(of: regex, with: replacement, options: [.regularExpression, .caseInsensitive])
    }
    var launchTrim: String { trimmingCharacters(in: .whitespaces) }
    var launchKey: String {
        folding(options: [.caseInsensitive, .widthInsensitive], locale: Locale(identifier: "en_US_POSIX"))
            .replacingLaunch(" +", " ").launchTrim
    }
    var displaySafe: Bool { !matchesLaunch(#"[\p{Cc}\p{Cf}\p{Zl}\p{Zp}]"#) }
}

enum LaunchRole {
    case browser, email, text, pdf

    init?(_ name: String) {
        switch name.launchKey.replacingOccurrences(of: " ", with: "") {
        case "网页", "浏览器", "网页浏览器", "网络浏览器", "上网的浏览器", "上网用的浏览器",
             "browser", "webbrowser", "internetbrowser", "webpage": self = .browser
        case "邮件客户端", "邮件应用", "电子邮件", "mailclient": self = .email
        case "文本编辑器", "texteditor": self = .text
        case "pdf阅读器", "pdfreader": self = .pdf
        default: return nil
        }
    }

    // Query Launch Services only. Neither the lookup key nor user text is sent to the application.
    @MainActor func handler() -> URL? {
        switch self {
        case .browser: return NSWorkspace.shared.urlForApplication(toOpen: URL(string: "https://example.invalid/")!)
        case .email: return NSWorkspace.shared.urlForApplication(toOpen: URL(string: "mailto:")!)
        case .text: return NSWorkspace.shared.urlForApplication(toOpen: UTType.plainText)
        case .pdf: return NSWorkspace.shared.urlForApplication(toOpen: UTType.pdf)
        }
    }
}

private enum LaunchRequest {
    case app(String), folder([String])

    private static func root(_ name: String) -> [String]? {
        switch name.launchKey {
        case "主目录", "个人目录", "用户主目录", "home": return []
        case "下载", "downloads": return ["Downloads"]
        case "桌面", "desktop": return ["Desktop"]
        case "文稿", "文档", "documents": return ["Documents"]
        case "图片", "pictures": return ["Pictures"]
        case "影片", "视频", "movies": return ["Movies"]
        case "音乐", "music": return ["Music"]
        case "公共", "public": return ["Public"]
        default: return nil
        }
    }

    // Validate the complete component before looking up any installed name.
    private static func allowed(_ name: String) -> Bool {
        let other = #"别|不|勿|取消|停止|算了|撤销|怎么|如何|然后|接着|再|之后|并|或者?|以及|顺便|打开|启动|开启|关闭|删除|输入|搜索|点击|菜单|滚动|脚本|终端|命令|参数|[吗呢了吧]$"#
            + #"|\b(?:not|never|cancel|stop|and|or|then|with|open|launch|start|run|execute|script|cmd|shell|terminal|powershell|bash|zsh|sh|https?|www|url)\b"#
        return !name.isEmpty && name.utf8.count <= 255
            && name.matchesLaunch(#"^[\p{L}\p{Nd}_]+(?:\+{1,2}|#)?(?:[ -][\p{L}\p{Nd}_]+(?:\+{1,2}|#)?)*$"#)
            && !name.launchKey.matchesLaunch(other)
    }

    static func parse(_ raw: String) throws -> Self? {
        guard raw.utf8.count <= 2048 else { throw LaunchFailure.syntax }
        var s = raw.replacingLaunch("[ 　]+", " ").launchTrim
            .replacingLaunch(#"(?<=\p{Han}) (?=\p{Han})"#)
        let zh = #"(?:请|麻烦)?(?:你|您)?(?:能不能|可不可以|可否|能否|能|可以)?(?:帮我|帮忙|给我)?先?"#
        let en = #"(?:can you |could you |would you )?(?:please )?"#
        let action = #"(?:打开|启动|开启|进入|前往|转到|开(?!始|关))(?:一下)? *|(?:open(?: up)?|launch|start|go to|navigate to|enter)(?: |$)"#
        guard s.matchesLaunch("^(?:\(zh)(?:把.+(?:打开|启动|开启)|\(action))|\(en)(?:\(action)))") else { return nil }
        guard raw.displaySafe, raw.count <= 512 else { throw LaunchFailure.syntax }
        if s.matchesLaunch("[?？]$") && !s.matchesLaunch("能否|能不能|可以|可否|好吗|行吗|吗[?？]$|^(?:can|could|would) you ") {
            throw LaunchFailure.syntax
        }
        s = s.replacingLaunch(#"(?:吧|好吗|行吗|可以吗|吗| for me|,? please)? *[。.!！?？]?$"#)
            .replacingLaunch("^(?:\(zh)把 *)(.+?) *(?:打开|启动|开启)(?:一下)?$", "打开$1")
            .replacingLaunch("^(?:\(zh)|\(en))(?=\(action))")
        let steps = s.replacingLaunch(#" *(?:[,，。] *(?:然后|接着|再|之后|(?:and )?then )?|然后|接着|再|之后| (?:and )?then ) *(?="# + action + ")", "\n")
            .components(separatedBy: "\n")
        var manager = false
        var parts: [String]?
        for (index, step) in steps.enumerated() {
            guard step.matchesLaunch("^(?:\(action))") else { throw LaunchFailure.syntax }
            let launchOnly = step.matchesLaunch("^(?:启动|launch |start )")
            let target = step.replacingLaunch("^(?:\(action))").launchTrim
                .replacingLaunch(#"^(?:一个|个|我的|(?:a|an|the|my) ) *"#)
            guard !target.isEmpty else { throw LaunchFailure.syntax }
            if ["访达","文件管理器","文件资源管理器","资源管理器","finder","file manager","file explorer"].contains(target.launchKey) {
                guard index == 0 else { throw LaunchFailure.syntax }
                manager = true
                continue
            }
            let segments = target.replacingLaunch(#" *(?:里[面边]?的|下[面边]?的|中的|内的) *"#, "\n")
                .components(separatedBy: "\n")
            for segment in segments {
                let name = segment.launchTrim.replacingLaunch(#"^(?:folder|directory) |(?:文件夹|目录| folder| directory)$"#).launchTrim
                let component = root(segment) != nil ? segment : name
                guard allowed(component) else { throw LaunchFailure.syntax }
                if let base = root(component), parts == nil || parts == [] {
                    guard !launchOnly, !base.isEmpty || parts == nil else { throw LaunchFailure.syntax }
                    parts = base
                } else if parts != nil {
                    guard !launchOnly else { throw LaunchFailure.syntax }
                    parts?.append(component)
                } else {
                    guard !manager, steps.count == 1, segments.count == 1, segment == name,
                          !step.matchesLaunch("^(?:进入|前往|转到|enter |go to |navigate to )") else { throw LaunchFailure.syntax }
                    let role = name.replacingLaunch(#"^(?:新的?|系统默认的?|默认的?|default |new ) *"#)
                    if LaunchRole(role) != nil { return .app(role) }
                    guard !name.matchesLaunch(#"^(?:系统默认|默认|default )|^(?:应用|软件|程序|app|application|the|a|an|my|new|default)$"#)
                    else { throw LaunchFailure.syntax }
                    return .app(name)
                }
            }
        }
        guard let path = parts ?? (manager ? [] : nil), path.count <= 12 else { throw LaunchFailure.syntax }
        return .folder(path)
    }
}

private struct LaunchIdentity: Equatable {
    let device: dev_t
    let inode: ino_t
    let created: time_t
    let nanos: Int
    let modified: time_t
    let modifiedNanos: Int

    init?(_ url: URL, file: Bool = false) {
        var info = stat()
        guard lstat(url.path, &info) == 0,
              info.st_mode & S_IFMT == (file ? S_IFREG : S_IFDIR) else { return nil }
        device = info.st_dev
        inode = info.st_ino
        created = info.st_birthtimespec.tv_sec
        nanos = info.st_birthtimespec.tv_nsec
        // Rewriting a file can preserve the inode. Directory contents may change normally.
        modified = file ? info.st_mtimespec.tv_sec : 0
        modifiedNanos = file ? info.st_mtimespec.tv_nsec : 0
    }

    static func directory(_ url: URL) -> LaunchIdentity? {
        guard let id = LaunchIdentity(url),
              let flags = try? url.resourceValues(forKeys: [.volumeIsLocalKey, .isPackageKey, .isHiddenKey, .isAliasFileKey]),
              flags.volumeIsLocal == true, flags.isPackage == false, flags.isHidden == false,
              flags.isAliasFile != true else { return nil }
        return id
    }
}

struct LaunchApp {
    let url: URL
    let title: String
    let names: Set<String>
    fileprivate let identity: [LaunchIdentity]

    fileprivate func rank(_ query: String) -> Int? {
        if names.contains(query) { return 0 }
        guard query.count >= 2 else { return nil }
        let phrase = #"(?:^|[ ()\[\]-]|(?<=\p{Han}))"# + NSRegularExpression.escapedPattern(for: query)
            + #"(?=$|[ ()\[\]-]|\p{Han})"#
        for label in names {
            if label.contains(query), label.matchesLaunch(phrase) { return 1 }
            let words = label.split { $0 == " " || $0 == "-" }
            if words.count > 1 && words.compactMap(\.first).map(String.init).joined() == query { return 1 }
        }
        return nil
    }

    private static func metadata(_ path: URL) -> [String: Any]? {
        guard LaunchIdentity(path, file: true) != nil,
              let size = try? path.resourceValues(forKeys: [.fileSizeKey]).fileSize, size <= 1_048_576,
              let data = try? Data(contentsOf: path) else { return nil }
        return (try? PropertyListSerialization.propertyList(from: data, format: nil)) as? [String: Any]
    }

    fileprivate static func read(_ url: URL) -> LaunchApp? {
        let contents = url.appending(path: "Contents", directoryHint: .isDirectory)
        let bin = contents.appending(path: "MacOS", directoryHint: .isDirectory)
        let plist = contents.appending(path: "Info.plist", directoryHint: .notDirectory)
        guard url.isFileURL, url.pathExtension.lowercased() == "app", url.path.displaySafe,
              (try? url.resourceValues(forKeys: [.volumeIsLocalKey]).volumeIsLocal) == true,
              let app = LaunchIdentity(url), let contentID = LaunchIdentity(contents), let binID = LaunchIdentity(bin),
              let plistID = LaunchIdentity(plist, file: true), let info = metadata(plist),
              info["CFBundlePackageType"] as? String == "APPL",
              info["LSBackgroundOnly"] as? Bool != true, info["LSUIElement"] as? Bool != true,
              let executable = info["CFBundleExecutable"] as? String, executable.displaySafe,
              !executable.contains("/"), !executable.hasPrefix("."),
              !executable.matchesLaunch(#"^(applet|droplet|Automator Application Stub)$"#) else { return nil }
        let binary = bin.appending(component: executable, directoryHint: .notDirectory)
        guard let binaryID = LaunchIdentity(binary, file: true),
              FileManager.default.isExecutableFile(atPath: binary.path),
              let handle = try? FileHandle(forReadingFrom: binary) else { return nil }
        defer { try? handle.close() }
        // Mach-O and universal binaries only. In particular, reject script launchers.
        guard let header = try? handle.read(upToCount: 4),
              [[0xcf,0xfa,0xed,0xfe], [0xca,0xfe,0xba,0xbe], [0xca,0xfe,0xba,0xbf]].contains(Array(header)) else { return nil }

        func labels(_ values: [String: Any]) -> [String] {
            ["CFBundleDisplayName", "CFBundleName"].compactMap { values[$0] as? String }
                .filter { !$0.isEmpty && $0.displaySafe && $0.count <= 128 }
        }
        let base = url.deletingPathExtension().lastPathComponent
        var names = labels(info) + [base]
        let resources = contents.appending(path: "Resources", directoryHint: .isDirectory)
        if LaunchIdentity(resources) != nil {
            let preferred = Locale.preferredLanguages.prefix(2)
            let languages = Set(["en", "zh_CN", "zh-Hans", "zh-Hant"] + preferred + preferred.map { String($0.prefix(2)) })
            for language in languages {
                let local = resources.appending(component: language + ".lproj", directoryHint: .isDirectory)
                if LaunchIdentity(local) != nil, let strings = metadata(local.appending(path: "InfoPlist.strings", directoryHint: .notDirectory)) {
                    names += labels(strings)
                }
            }
        }
        guard !names.contains(where: { $0.matchesLaunch(#"脚本|终端|安装程序|卸载|\b(terminal|script|installer|uninstall|automator|iterm2?)\b"#) }) else { return nil }
        return LaunchApp(url: url, title: names[0], names: Set(names.map(\.launchKey)),
                         identity: [app, contentID, binID, plistID, binaryID])
    }

    static func index(_ roots: [URL]) -> [LaunchApp] {
        var found = [LaunchApp]()
        func visit(_ directory: URL, _ depth: Int) {
            guard LaunchIdentity.directory(directory) != nil,
                  let children = try? FileManager.default.contentsOfDirectory(at: directory, includingPropertiesForKeys: nil, options: [.skipsHiddenFiles]) else { return }
            for child in children {
                if child.pathExtension.lowercased() == "app" {
                    if LaunchIdentity(child) != nil, let app = read(child.resolvingSymlinksInPath()) { found.append(app) }
                } else if depth > 0 {
                    visit(child, depth - 1)
                }
            }
        }
        for root in roots { visit(root, 2) }
        return found
    }
}

@MainActor enum Launcher {
    private static var cached: (ContinuousClock.Instant, [LaunchApp])?

    private static func installed() -> [LaunchApp] {
        if let (deadline, list) = cached, ContinuousClock.now < deadline { return list }
        let home = FileManager.default.homeDirectoryForCurrentUser
        let roots = ["/Applications", "/System/Applications", "/System/Cryptexes/App/System/Applications"]
            .map { URL(fileURLWithPath: $0, isDirectory: true).resolvingSymlinksInPath() }
            + [home.appending(path: "Applications", directoryHint: .isDirectory)]
        let list = LaunchApp.index(roots)
        cached = (.now + .seconds(30), list)
        return list
    }

    static func resolve(_ text: String) throws -> [LaunchChoice]? {
        try resolve(text, home: FileManager.default.homeDirectoryForCurrentUser,
                    apps: installed, handler: { $0.handler() })
    }

    static func resolve(_ text: String, home: URL, apps: () -> [LaunchApp],
                        handler: @escaping @MainActor (LaunchRole) -> URL?) throws -> [LaunchChoice]? {
        guard let request = try LaunchRequest.parse(text) else { return nil }
        switch request {
        case let .folder(parts):
            var urls = [home]
            for part in parts { urls.append(urls.last!.appending(component: part, directoryHint: .isDirectory)) }
            func check() throws -> [LaunchIdentity] {
                try urls.map { path in
                    guard let id = LaunchIdentity.directory(URL(fileURLWithPath: path.path, isDirectory: true)) else {
                        throw LaunchFailure("找不到可访问的本地普通目录，不能打开文件、链接或软件包。")
                    }
                    return id
                }
            }
            let identities = try check()
            let path = urls.last!
            return [LaunchChoice("访达 · " + (parts.last ?? "主目录"), path, folder: true) {
                guard try check() == identities else { throw LaunchFailure.changed }
            }]
        case let .app(name):
            let role = LaunchRole(name)
            let matches: [LaunchApp]
            if let role {
                guard let selected = handler(role), selected.isFileURL else { throw LaunchFailure("没有设置可用的默认应用。") }
                let url = selected.resolvingSymlinksInPath()
                matches = apps().filter { $0.url.path == url.path }
            } else {
                let query = name.launchKey
                let ranked = apps().compactMap { app in app.rank(query).map { (app, $0) } }
                let best = ranked.map(\.1).min()
                matches = ranked.filter { $0.1 == best }.map(\.0)
            }
            guard !matches.isEmpty else { throw LaunchFailure("未找到可直接打开的应用，请核对安装位置或应用全名。") }
            guard matches.count <= 8 else { throw LaunchFailure("候选过多，请输入更完整的应用名称。") }
            return matches.sorted { $0.url.path < $1.url.path }.map { app in
                LaunchChoice(app.title, app.url, folder: false) {
                    if let role {
                        guard let selected = handler(role), selected.isFileURL,
                              selected.resolvingSymlinksInPath().path == app.url.path else { throw LaunchFailure.changed }
                    }
                    guard app.url.resolvingSymlinksInPath().path == app.url.path,
                          let fresh = LaunchApp.read(app.url), fresh.identity == app.identity,
                          fresh.title == app.title, fresh.names == app.names else { throw LaunchFailure.changed }
                }
            }
        }
    }
}
