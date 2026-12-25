import Foundation
import Combine

@MainActor struct DesktopPorts {
    var lookup: (String) throws -> [LaunchChoice]? = { try Launcher.resolve($0) }
    var open: (LaunchChoice) async throws -> Void = { try await $0.open() }
    var windows: () async throws -> [WindowTarget] = { try await WindowSurface.list() }
    var capture: (WindowTarget) async throws -> WindowFrame = { try await WindowSurface.capture($0) }
    var preflight: (SurfaceAction,WindowFrame) throws -> Void = { try WindowSurface.preflight($0,on:$1) }
    var activate: (WindowTarget) throws -> Void = { try WindowSurface.activate($0) }
    var wait: (WindowTarget) async throws -> Void = { try await WindowSurface.waitForFocus($0) }
    var perform: (SurfaceAction,WindowFrame) async throws -> WindowSurface.Delivery = { try await WindowSurface.perform($0,on:$1) }
    var reset: () -> Void = { WindowSurface.reset() }
    var armEscape: () throws -> Void = { throw SurfaceError("无法启用 Esc 停止键。") }
    var disarm: () -> Void = {}
    var hide: () -> Void = {}
    var show: () -> Void = {}
}

struct Review: Identifiable {
    let id = UUID()
    let text: String
    enum Item {
        case open([LaunchChoice])
        case window(WindowFrame,Proposal)
    }
    let item: Item
}

@MainActor final class Session: ObservableObject {
    @Published private(set) var text = ""
    @Published private(set) var message = ""
    @Published private(set) var target: WindowTarget?
    @Published private(set) var windows: [WindowTarget]?
    @Published private(set) var review: Review?
    @Published private(set) var busy = false
    @Published var locale = "en-US"
    let voice = Dictation()
    var io = DesktopPorts()
    private var block = DraftGuard()
    private var job: Task<Void,Never>?
    private var revision = UUID()
    private var away = false
    private var dispatching = false
    private var cached: (WindowTarget,VisionPolicy)?
    private var expiry: Task<Void,Never>?

    private func dropPixels() {
        expiry?.cancel()
        expiry = nil
        cached = nil
    }
    private func policy(for window: WindowTarget) -> VisionPolicy {
        let engine = cached.flatMap { $0.0 == window ? $0.1 : nil } ?? VisionPolicy()
        dropPixels()
        cached = (window,engine)
        expiry = Task { [weak self] in
            do { try await Task.sleep(for:.seconds(30)) } catch { return }
            self?.dropPixels()
        }
        return engine
    }
    func resigned() {
        guard !dispatching else { return }
        let interrupted = busy || review != nil || windows != nil
        invalidate()
        io.reset()
        dropPixels()
        if voice.listening { voice.cancel() }
        else if interrupted { message = "已切换应用，请重新预览。" }
    }

    private func invalidate() {
        revision = UUID()
        dispatching = false
        job?.cancel()
        job = nil
        io.disarm()
        busy = false
        windows = nil
        review = nil
        message = ""
    }
    func stop(hide: Bool = true) {
        invalidate()
        voice.cancel()
        block.stop(text)
        if block.refuse(text) { message = DraftGuard.message }
        io.reset()
        target = nil
        dropPixels()
        away = false
        if hide { io.hide() }
    }
    func edit(_ value: String) {
        guard !voice.listening, !busy, text != value else { return }
        invalidate()
        text = value
        block.edit(value)
        if block.refuse(value) { message = DraftGuard.message }
    }
    func info(_ s: String) {
        guard !voice.listening, !busy else { return }
        invalidate()
        message = s
    }
    func listen() {
        if voice.listening { voice.cancel(); return }
        guard !busy else { return }
        invalidate()
        let saved = text
        let before = block
        var received = false
        block.begin(saved)
        voice.start(locale:locale) { [weak self] partial in
            received = true
            self?.block.hold(partial)
            self?.text = partial
        } completion: { [weak self] outcome in
            guard let self else { return }
            switch outcome {
            case .finished(let final,let denied):
                self.text = final
                self.block.finish(final,blocked:denied)
                self.message = denied ? DraftGuard.message : "请核对听写内容，按回车查看操作。"
            case .cancelled, .failed:
                self.text = saved
                if received { self.block.stop(saved) }
                else { self.block = before; self.block.stop(saved) }
                if case .failed(let reason) = outcome { self.message = reason }
                else { self.message = self.block.refuse(saved) ? DraftGuard.message : "已结束听写。需要授权时，请授权后重新点击麦克风。" }
            }
        }
    }
    private func run(_ operation: @MainActor @escaping () async throws -> Void) {
        let token = revision
        busy = true
        job = Task {
            do {
                try Task.checkCancellation()
                try await operation()
            } catch {
                guard token == revision else { return }
                io.reset()
                message = error.localizedDescription
                review = nil
            }
            guard token == revision else { return }
            io.disarm()
            dispatching = false
            job = nil
            busy = false
            if away { away = false; io.show() }
        }
    }
    func chooseWindow() {
        guard !busy, !voice.listening else { return }
        invalidate()
        io.reset()
        target = nil
        dropPixels()
        run {
            let items = try await self.io.windows()
            try Task.checkCancellation()
            guard !items.isEmpty else { throw SurfaceError("没有可用的普通窗口。") }
            self.windows = items
        }
    }
    func select(_ window: WindowTarget) {
        guard !busy, windows?.contains(window) == true else { return }
        invalidate()
        io.reset()
        target = window
        message = "已选择 \(window.app) · \(window.title)。回车可预览。"
    }
    func submit() {
        if voice.listening { voice.finish(); return }
        guard !busy, !text.isEmpty else { return }
        guard !block.refuse(text) else { info(DraftGuard.message); return }
        invalidate()
        let submitted = text
        run {
            if let choices = try self.io.lookup(submitted) {
                try Task.checkCancellation()
                self.review = Review(text:submitted,item:.open(choices))
                return
            }
            let request = try Request.parse(submitted)
            guard let target = self.target else { throw SurfaceError("先按 ⌘L 选择目标窗口。") }
            let frame = try await self.io.capture(target)
            try Task.checkCancellation()
            guard frame.target == target else { throw SurfaceError("目标窗口已变化，请重新选择。") }
            let proposed = try await self.policy(for:target).propose(request,on:frame)
            try Task.checkCancellation()
            if let event = proposed.action { try self.io.preflight(event,frame) }
            self.review = Review(text:submitted,item:.window(frame,proposed))
        }
    }
    func point(_ p: CGPoint, id: UUID) {
        guard !busy, let review, review.id == id, case .window(let frame,let proposal) = review.item else { return }
        do {
            let moved = try proposal.moved(to:p,in:frame)
            self.review = Review(text:text,item:.window(frame,moved))
            message = ""
        } catch {
            self.review = nil
            message = error.localizedDescription + " 请按回车重新预览。"
        }
    }
    // Only the separate, explicit confirmation control can enter this path.
    func confirm(_ id: UUID, index: Int = 0) {
        guard let review, review.id == id, !busy, !voice.listening, review.text == text,
              !block.refuse(text) else { return }
        let action: @MainActor () async throws -> Void
        switch review.item {
        case .open(let choices):
            guard choices.indices.contains(index) else { return }
            let item = choices[index]
            action = {
                self.io.reset()
                self.target = nil
                self.dropPixels()
                try await self.io.open(item)
                try Task.checkCancellation()
                self.message = "已请求打开 \(item.title)，请核对结果。"
            }
        case .window(let frame,let proposal):
            guard let event = proposal.action, frame.target == target else { return }
            action = {
                try await self.io.wait(frame.target)
                try Task.checkCancellation()
                let delivery = try await self.io.perform(event,frame)
                try Task.checkCancellation()
                if delivery == .caretUnavailable {
                    self.message = "点击已发送，无法验证插入点。"
                    return
                }
                self.message = "已发送至 \(frame.target.app)，未验证结果。"
            }
        }
        invalidate()
        do {
            try io.armEscape()
            dispatching = true
            if case .window(let frame,let proposal) = review.item, let event = proposal.action {
                try io.preflight(event,frame)
                try io.activate(frame.target)
                away = true
                io.hide()
            }
        } catch {
            dispatching = false
            io.disarm()
            io.reset()
            message = error.localizedDescription
            return
        }
        run {
            try await action()
            try Task.checkCancellation()
            self.text = ""
            self.block.edit("")
        }
    }
}
