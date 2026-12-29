import AppKit
import Carbon.HIToolbox
import ScreenCaptureKit

enum SurfaceAction {
    case click(CGPoint)
    case scroll(CGPoint, Int) // positive lines scroll up
    case type(String)

    var point: CGPoint? {
        switch self {
        case let .click(p), let .scroll(p, _): return p
        case .type: return nil
        }
    }

    func validate() throws {
        switch self {
        case .click: break
        case .scroll(_, let lines):
            guard (-8...8).contains(lines), lines != 0 else { throw SurfaceError("每次只能滚动 1 至 8 行。") }
        case .type(let text):
            guard (1...20).contains(text.utf16.count),
                  text.unicodeScalars.allSatisfy({ !CharacterSet.controlCharacters.contains($0)
                      && !CharacterSet.newlines.contains($0) && !$0.properties.isNoncharacterCodePoint })
            else { throw SurfaceError("请输入单行短文本，限 20 个 UTF-16 单位，不含控制符。") }
        }
    }
}

struct SurfaceError: LocalizedError {
    let errorDescription: String?
    init(_ message: String) { errorDescription = message }
}

struct WindowTarget: Identifiable, Equatable {
    let id: CGWindowID
    let pid: pid_t
    let app: String
    let title: String
    let bounds: CGRect
    let bundleID: String
    let launched: Date

    var eligible: Bool {
        let key = (bundleID + " " + app).lowercased()
        let excluded = ["terminal", "iterm", "dev.warp", "ghostty", "wezterm", "alacritty",
                        "kitty", "hyperterm", "tabby", "termius", "securecrt", "xterm", "终端",
                        "scripteditor", "automator", "installer", "shortcuts", "console", "脚本编辑器",
                        "systempreferences", "systemsettings", "systemuiserver", "loginwindow",
                        "keychain", "password", "bitwarden", "keepass", "dashlane", "securityagent",
                        "authenticator", "wallet", "钥匙串", "密码"]
        return id != 0 && pid > 0 && !bundleID.isEmpty &&
            bounds.width >= 160 && bounds.height >= 100 && !bounds.isInfinite &&
            !excluded.contains(where: key.contains) &&
            !["密码", "password", "passcode", "passkey", "authentication"].contains(where: title.lowercased().contains)
    }
}

// WindowServer returns windows front to back in global, top-left logical points.
struct SurfaceLayer {
    let id: CGWindowID
    let pid: pid_t
    let bounds: CGRect
    let level: Int
    let alpha: Double

    static func validate(_ layers: [SurfaceLayer], target: WindowTarget, dispatching: Bool) throws {
        for layer in layers where layer.alpha > 0 {
            if layer.id == target.id {
                guard layer.pid == target.pid, layer.bounds == target.bounds, layer.level == 0
                else { throw SurfaceError("窗口身份或位置已变，请刷新窗口列表。") }
                return
            }
            if dispatching && (layer.pid == target.pid && layer.level == 0 || layer.bounds.intersects(target.bounds)) {
                throw SurfaceError("目标被遮挡或同应用的其他窗口在前，请整理窗口后重试。")
            }
        }
        throw SurfaceError("目标窗口已隐藏或关闭，请重新选择。")
    }
}

struct WindowFrame {
    // Copies share one immutable capture. Every new capture, including
    // a reused pixel allocation, receives a different identity.
    final class Identity: Sendable {}
    let identity = Identity()
    let target: WindowTarget
    let image: CGImage
    let bgra: Data
    let contentRect: CGRect
    let captured = ContinuousClock.now

    static func content(in bounds: CGRect) -> CGRect {
        let scale = min(1440 / bounds.width, 900 / bounds.height)
        let w = (bounds.width * scale).rounded(), h = (bounds.height * scale).rounded()
        return CGRect(x: floor((1440 - w) / 2), y: floor((900 - h) / 2), width: w, height: h)
    }

    init(target: WindowTarget, source: CGImage) throws {
        self.target = target
        let rect = Self.content(in: target.bounds)
        contentRect = rect
        guard rect.width >= 80, rect.height >= 64,
              let space = CGColorSpace(name: CGColorSpace.sRGB),
              let ctx = CGContext(data: nil, width: 1440, height: 900, bitsPerComponent: 8,
                                  bytesPerRow: 5760, space: space,
                                  bitmapInfo: CGImageAlphaInfo.premultipliedFirst.rawValue
                                      | CGBitmapInfo.byteOrder32Little.rawValue)
        else { throw SurfaceError("窗口比例异常或无法分配图像。") }
        ctx.setFillColor(red: 0, green: 0, blue: 0, alpha: 1)
        ctx.fill(CGRect(x: 0, y: 0, width: 1440, height: 900))
        // CGContext draws from bottom-left. Odd padding leaves one extra pixel at bottom/right.
        ctx.draw(source, in: CGRect(x: rect.minX, y: 900 - rect.maxY, width: rect.width, height: rect.height))
        guard let bytes = ctx.data, let result = ctx.makeImage() else { throw SurfaceError("无法读取画面。") }
        image = result
        bgra = Data(bytes: bytes, count: 5760 * 900)
        guard hasDetail else { throw SurfaceError("画面空白或细节不足，已停止。") }
    }

    func global(_ pixel: CGPoint) throws -> CGPoint {
        let rect = contentRect, bounds = target.bounds
        guard pixel.x.isFinite, pixel.y.isFinite, rect.contains(pixel) else {
            throw SurfaceError("落点在画面外或补白区。")
        }
        let x = (floor(pixel.x) + 0.5 - rect.minX) * bounds.width / rect.width
        let y = (floor(pixel.y) + 0.5 - rect.minY) * bounds.height / rect.height
        guard x >= 4, y >= 4, x < bounds.width - 4, y < bounds.height - 4, x >= 90 || y >= 42
        else { throw SurfaceError("落点靠近窗口边缘或系统窗口按钮，已停止。") }
        return CGPoint(x: bounds.minX + x, y: bounds.minY + y)
    }

    private var hasDetail: Bool {
        bgra.withUnsafeBytes { (buf: UnsafeRawBufferPointer) -> Bool in
            var hist = [Int](repeating: 0, count: 256)
            for y in stride(from: Int(contentRect.minY) + 4, to: Int(contentRect.maxY) - 4, by: 4) {
                for x in stride(from: Int(contentRect.minX) + 4, to: Int(contentRect.maxX) - 4, by: 4) {
                    let i = (y * 1440 + x) * 4
                    hist[(Int(buf[i]) + 2 * Int(buf[i+1]) + Int(buf[i+2])) / 4] += 1
                }
            }
            let tail = max(20, hist.reduce(0, +) / 2000)
            var lo = 0, hi = 255, a = hist[0], b = hist[255]
            while lo < 255 && a < tail { lo += 1; a += hist[lo] }
            while hi > 0 && b < tail { hi -= 1; b += hist[hi] }
            return hi - lo >= 18
        }
    }

    func matches(_ next: WindowFrame, around point: CGPoint?) -> Bool {
        guard target == next.target, contentRect == next.contentRect else { return false }
        let rect = contentRect
        if let p = point, (try? global(p)) == nil { return false }
        return bgra.withUnsafeBytes { (a: UnsafeRawBufferPointer) -> Bool in
            next.bgra.withUnsafeBytes { (b: UnsafeRawBufferPointer) -> Bool in
                // Exact neighborhood, including controls in the title bar.
                if let p = point {
                    let left = max(0, Int(p.x) - 35), right = min(1440, Int(p.x) + 36)
                    for y in max(0, Int(p.y) - 22)..<min(900, Int(p.y) + 23) {
                        let i = (y * 1440 + left) * 4
                        if memcmp(a.baseAddress! + i, b.baseAddress! + i, (right - left) * 4) != 0 { return false }
                    }
                }
                // Activation recolors window chrome. Allow a blinking caret elsewhere.
                let start = Int(ceil(rect.minY + 42 * rect.height / target.bounds.height))
                var changed = 0
                for y in stride(from: start, to: Int(rect.maxY), by: 4) {
                    for x in stride(from: Int(rect.minX), to: Int(rect.maxX), by: 4) {
                        let i = (y * 1440 + x) * 4
                        let delta = abs(Int(a[i]) - Int(b[i])) + abs(Int(a[i+1]) - Int(b[i+1]))
                            + abs(Int(a[i+2]) - Int(b[i+2]))
                        if delta > 48 { changed += 1 }
                        if changed > 32 { return false }
                    }
                }
                return true
            }
        }
    }
}

@MainActor
enum WindowSurface {
    static var canCapture: Bool { CGPreflightScreenCaptureAccess() }
    static var canPost: Bool { CGPreflightPostEventAccess() }
    @discardableResult static func requestCapture() -> Bool { CGRequestScreenCaptureAccess() }
    @discardableResult static func requestPost() -> Bool { CGRequestPostEventAccess() }

    private static func checkCapture() throws {
        try Task.checkCancellation()
        guard canCapture else { throw SurfaceError("请先允许屏幕录制，授权后可能需重新启动。") }
    }

    private static func target(for window: SCWindow) -> WindowTarget? {
        guard window.windowLayer == 0, window.isOnScreen, let owner = window.owningApplication,
              owner.processID != getpid(),
              let app = NSRunningApplication(processIdentifier: owner.processID),
              app.activationPolicy == .regular, !app.isTerminated, !app.isHidden,
              let date = app.launchDate, app.bundleIdentifier == owner.bundleIdentifier else { return nil }
        let target = WindowTarget(id: window.windowID, pid: owner.processID, app: owner.applicationName,
                                  title: window.title ?? "", bounds: window.frame,
                                  bundleID: owner.bundleIdentifier, launched: date)
        return target.eligible ? target : nil
    }

    private static func shareable() async throws -> SCShareableContent {
        try checkCapture()
        let content = try await SCShareableContent.excludingDesktopWindows(true, onScreenWindowsOnly: true)
        try checkCapture()
        return content
    }

    static func list() async throws -> [WindowTarget] {
        try await shareable().windows.compactMap { target(for: $0) }
    }

    private static func verify(_ target: WindowTarget, dispatching: Bool) throws -> NSRunningApplication {
        try checkCapture()
        guard target.eligible, target.pid != getpid(),
              let app = NSRunningApplication(processIdentifier: target.pid),
              app.launchDate == target.launched, app.bundleIdentifier == target.bundleID,
              app.activationPolicy == .regular, !app.isTerminated, !app.isHidden
        else { throw SurfaceError("目标应用已变化，请刷新并重新选择。") }
        if dispatching {
            guard app.isActive, NSWorkspace.shared.frontmostApplication == app
            else { throw SurfaceError("请先让所选窗口位于最前方。") }
            var display: CGDirectDisplayID = 0
            var count: UInt32 = 0
            guard CGGetDisplaysWithPoint(target.bounds.origin, 1, &display, &count) == .success, count == 1,
                  CGDisplayBounds(display).contains(target.bounds)
            else { throw SurfaceError("请让窗口完整显示在同一块屏幕内。") }
        }
        guard let windows = CGWindowListCopyWindowInfo([.optionOnScreenOnly, .excludeDesktopElements], 0)
            as? [[String: Any]] else { throw SurfaceError("无法验证窗口遮挡。") }
        var layers = [SurfaceLayer]()
        for w in windows {
            guard let id = w[kCGWindowNumber as String] as? CGWindowID,
                  let pid = w[kCGWindowOwnerPID as String] as? pid_t,
                  let level = w[kCGWindowLayer as String] as? Int,
                  let alpha = w[kCGWindowAlpha as String] as? Double,
                  let raw = w[kCGWindowBounds as String] as? NSDictionary,
                  let rect = CGRect(dictionaryRepresentation: raw)
            else { throw SurfaceError("无法确认窗口几何信息。") }
            layers.append(SurfaceLayer(id: id, pid: pid, bounds: rect, level: level, alpha: alpha))
            if id == target.id { break }
        }
        try SurfaceLayer.validate(layers, target: target, dispatching: dispatching)
        return app
    }

    static func capture(_ target: WindowTarget) async throws -> WindowFrame {
        let content = try await shareable()
        guard let window = content.windows.first(where: { $0.windowID == target.id }),
              self.target(for: window) == target
        else { throw SurfaceError("窗口已变化，请刷新并重新选择。") }
        let filter = SCContentFilter(desktopIndependentWindow: window)
        let config = SCStreamConfiguration()
        let rect = WindowFrame.content(in: target.bounds)
        config.width = Int(rect.width)
        config.height = Int(rect.height)
        config.pixelFormat = kCVPixelFormatType_32BGRA
        config.ignoreShadowsSingleWindow = true
        config.showsCursor = false
        config.scalesToFit = true
        config.preservesAspectRatio = false
        if #available(macOS 14.2, *) { config.includeChildWindows = false }
        let image = try await SCScreenshotManager.captureImage(contentFilter: filter, configuration: config)
        _ = try verify(target, dispatching: false)
        guard image.width == config.width, image.height == config.height
        else { throw SurfaceError("截图大小不匹配，已停止。") }
        return try WindowFrame(target: target, source: image)
    }

    // Record only event counts, never key contents. Check the entire switch-and-recapture interval.
    private static func inputCounts() throws -> [UInt32] {
        let source = CGEventSourceStateID.hidSystemState
        let flags: CGEventFlags = [.maskControl, .maskAlternate, .maskCommand, .maskShift, .maskSecondaryFn]
        guard CGEventSource.flagsState(source).intersection(flags).isEmpty,
              NSEvent.pressedMouseButtons == 0, !IsSecureEventInputEnabled()
        else { throw SurfaceError("有按键、鼠标按下或安全输入已开启，已停止。") }
        let types: [CGEventType] = [.keyDown, .keyUp, .flagsChanged, .mouseMoved, .scrollWheel,
                                    .leftMouseDown, .leftMouseUp, .leftMouseDragged,
                                    .rightMouseDown, .rightMouseUp, .rightMouseDragged,
                                    .otherMouseDown, .otherMouseUp, .otherMouseDragged]
        return types.map { CGEventSource.counterForEventType(source, eventType: $0) }
    }

    struct Ticket {
        let target: WindowTarget
        let counts: [UInt32]
        let started = ContinuousClock.now

        func validate(action: SurfaceAction, frame: WindowFrame, counts current: [UInt32],
                      prior: (target: WindowTarget, time: ContinuousClock.Instant)?,
                      now: ContinuousClock.Instant = .now) throws {
            guard target == frame.target, frame.captured <= started, started.duration(to: now) < .seconds(4),
                  frame.captured.duration(to: now) < .seconds(30)
            else { throw SurfaceError("窗口或确认已变化，请重新预览。") }
            guard current == counts else { throw SurfaceError("检测到手动输入，已交还控制。") }
            if case .type = action {
                guard let prior, prior.target == target,
                      prior.time <= frame.captured, prior.time.duration(to: now) < .seconds(30)
                else { throw SurfaceError("请先在同一窗口的普通文本区确认点击，核对插入位置后在 30 秒内输入。") }
            }
        }
    }
    private static var armed: Ticket?
    private static var clicked: (target: WindowTarget, time: ContinuousClock.Instant)?
    private static var generation = UUID()

    static func preflight(_ action: SurfaceAction, on frame: WindowFrame) throws {
        try action.validate()
        if let point = action.point { _ = try frame.global(point) }
        try Ticket(target:frame.target,counts:[]).validate(action:action,frame:frame,counts:[],prior:clicked)
    }

    static func reset() {
        InputFocus.clear()
        armed = nil
        clicked = nil
        generation = UUID()
    }

    // Call synchronously in the explicit confirmation handler, before hiding the control panel.
    static func activate(_ target: WindowTarget) throws {
        armed = nil
        generation = UUID()
        guard canPost else { throw SurfaceError("请先为 SkyWiggle 允许辅助功能权限。") }
        let ticket = Ticket(target: target, counts: try inputCounts())
        let app = try verify(target, dispatching: false)
        if !app.isActive {
            guard NSApp.isActive else { throw SurfaceError("焦点已变化，已停止。") }
            NSApp.yieldActivation(to: app)
            guard app.activate(from: .current, options: [])
            else { throw SurfaceError("无法切换至目标应用。") }
        }
        armed = ticket
    }

    static func waitForFocus(_ target: WindowTarget) async throws {
        let token = generation
        guard let ticket = armed, ticket.target == target else { throw SurfaceError("请重新确认操作。") }
        let deadline = ContinuousClock.now + .milliseconds(350)
        do {
            while ContinuousClock.now < deadline {
                try Task.checkCancellation()
                guard token == generation, armed != nil, canPost, canCapture,
                      try inputCounts() == ticket.counts else {
                    throw SurfaceError("用户已接管或权限已变化。")
                }
                let front = NSWorkspace.shared.frontmostApplication?.processIdentifier
                if front == target.pid {
                    _ = try verify(target, dispatching: true)
                    return
                }
                guard front == nil || front == getpid() else { throw SurfaceError("已切换到其他应用，已停止。") }
                try await Task.sleep(until: min(deadline, .now + .milliseconds(10)), clock: .continuous)
            }
            throw SurfaceError("切换窗口超时，请先激活所选窗口。")
        } catch {
            if token == generation { reset() }
            throw error
        }
    }

    enum Delivery { case sent, caretUnavailable }

    static func perform(_ action: SurfaceAction, on frame: WindowFrame) async throws -> Delivery {
        let prior = clicked, token = generation, pending = armed
        clicked = nil
        armed = nil
        guard let ticket = pending, ticket.target == frame.target else { throw SurfaceError("请重新确认操作。") }
        try action.validate()

        func check() throws {
            try Task.checkCancellation()
            guard token == generation, canPost
            else { throw SurfaceError("确认已过期或执行权限不可用。") }
            if case .type = action { try InputFocus.check(ticket.target) }
            _ = try verify(ticket.target, dispatching: true)
            try ticket.validate(action: action, frame: frame, counts: inputCounts(), prior: prior)
        }

        try check()
        let events = try makeEvents(action, on: frame)
        let current = try await capture(ticket.target)
        guard frame.matches(current, around: action.point) else { throw SurfaceError("画面已变化，请重新预览。") }
        try check()
        try Task.checkCancellation()
        // Dispatch a complete down/up pair without suspension. No global fallback or retry.
        for event in events { event.postToPid(ticket.target.pid) }
        InputFocus.clear()
        guard case .click(let pixel) = action else { return .sent }
        let sent = ContinuousClock.now, deadline = sent + .milliseconds(300)
        // The pair has already been sent. Keep the panel hidden and Esc armed
        // until sampling finishes. Never retry a click to obtain a caret.
        func stillCurrent() -> Bool {
            !Task.isCancelled && token == generation && armed == nil && canPost && canCapture &&
                (try? inputCounts()) == ticket.counts &&
                (try? verify(ticket.target, dispatching: true)) != nil && .now < deadline
        }
        do {
            try await Task.sleep(until: sent + .milliseconds(75), clock: .continuous)
            guard stillCurrent() else { return .caretUnavailable }
            // read() has a separate 180 ms budget for accessibility calls.
            try InputFocus.record(ticket.target, click: frame.global(pixel))
            guard stillCurrent() else {
                if token == generation { InputFocus.clear() }
                return .caretUnavailable
            }
            clicked = (ticket.target, sent)
            return .sent
        } catch {
            if token == generation { InputFocus.clear() }
            return .caretUnavailable
        }
    }

    private static func makeEvents(_ action: SurfaceAction, on frame: WindowFrame) throws -> [CGEvent] {
        let failure = SurfaceError("无法创建系统输入事件。")
        guard let source = CGEventSource(stateID: .privateState) else { throw failure }
        switch action {
        case .click(let pixel):
            let p = try frame.global(pixel)
            return try [CGEventType.leftMouseDown, .leftMouseUp].map { kind in
                guard let e = CGEvent(mouseEventSource: source, mouseType: kind,
                                      mouseCursorPosition: p, mouseButton: .left) else { throw failure }
                e.flags = []
                e.setIntegerValueField(.mouseEventClickState, value: 1)
                e.setIntegerValueField(.mouseEventWindowUnderMousePointer, value: Int64(frame.target.id))
                e.setIntegerValueField(.mouseEventWindowUnderMousePointerThatCanHandleThisEvent, value: Int64(frame.target.id))
                return e
            }
        case let .scroll(pixel, lines):
            guard let e = CGEvent(scrollWheelEvent2Source: source, units: .line, wheelCount: 1,
                                  wheel1: Int32(lines), wheel2: 0, wheel3: 0) else { throw failure }
            e.flags = []
            e.location = try frame.global(pixel)
            return [e]
        case let .type(text):
            let units = Array(text.utf16)
            return try [true, false].map { down in
                guard let e = CGEvent(keyboardEventSource: source, virtualKey: 0, keyDown: down)
                else { throw failure }
                e.flags = []
                e.keyboardSetUnicodeString(stringLength: units.count, unicodeString: units)
                return e
            }
        }
    }
}
