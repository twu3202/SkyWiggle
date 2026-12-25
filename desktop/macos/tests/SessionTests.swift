import Foundation
import CoreGraphics

// Ignore cancellation inside a simulated port, like a late OS callback.
@MainActor private final class Gate {
    private var continuation: CheckedContinuation<Void, Never>?
    var waiting: Bool { continuation != nil }
    private(set) var returned = false
    func pause() async {
        await withCheckedContinuation { continuation = $0 }
        returned = true
    }
    func release() {
        precondition(waiting)
        continuation?.resume()
        continuation = nil
    }
}

@main @MainActor struct SessionTests {
    static var passed = 0
    static func check(_ value: Bool, line: Int = #line) {
        guard value else { fatalError("SessionTests failed at line \(line)") }
        passed += 1
    }
    static func until(_ condition: () -> Bool, line: Int = #line) async {
        let deadline = ContinuousClock.now + .seconds(5)
        while !condition() {
            guard ContinuousClock.now < deadline else { fatalError("SessionTests timeout at line \(line)") }
            await Task.yield()
        }
    }

    static func main() async throws {
        func window(_ x: CGFloat) -> WindowTarget {
            WindowTarget(id: 7, pid: 8, app: "Fixture", title: "Draft",
                         bounds: CGRect(x: x, y: 20, width: 800, height: 600),
                         bundleID: "org.example.fixture", launched: Date(timeIntervalSince1970: 123))
        }
        let target = window(-900), moved = window(-899)
        let ctx = CGContext(data: nil, width: 800, height: 600, bitsPerComponent: 8, bytesPerRow: 3200,
                            space: CGColorSpace(name: CGColorSpace.sRGB)!,
                            bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue)!
        ctx.setFillColor(gray: 1, alpha: 1)
        ctx.fill(CGRect(x: 0, y: 0, width: 400, height: 600))
        let image = ctx.makeImage()!
        let frame = try WindowFrame(target: target, source: image)
        let changed = try WindowFrame(target: moved, source: image)
        let center = CGPoint(x: 720, y: 450)
        let s = Session()
        var events = [String](), actions = [SurfaceAction]()
        var armed = false, captures = 0, resets = 0
        var current = frame
        // Only resolve the fixture home (tests/) and validate it. Never open it.
        let home = URL(fileURLWithPath: "tests", isDirectory: true).standardizedFileURL
        s.io = DesktopPorts(
            lookup: { try Launcher.resolve($0, home: home, apps: { [] }, handler: { _ in nil }) },
            open: { choice in
                check(armed && choice.detail == home.path)
                try choice.validate()
                events.append("open")
            },
            windows: { [target] },
            capture: { who in
                check(who == target)
                captures += 1
                return current
            },
            activate: { who in
                check(armed && who == target)
                events.append("activate")
            },
            wait: { who in
                check(armed && who == target)
                events.append("wait")
            },
            perform: { action, reviewed in
                check(armed && reviewed.target == target)
                try action.validate()
                guard reviewed.matches(current, around: action.point) else { throw SurfaceError("changed") }
                actions.append(action)
                events.append("perform")
                return .sent
            },
            reset: { resets += 1 },
            armEscape: { check(!armed); armed = true; events.append("arm") },
            disarm: { if armed { armed = false; events.append("disarm") } },
            hide: { events.append("hide") },
            show: { events.append("show") }
        )
        let ports = s.io
        func choose() async {
            s.chooseWindow()
            await until { !s.busy }
            check(s.windows == [target])
            s.select(moved)
            check(s.target == nil)
            s.select(target)
            check(s.target == target && s.windows == nil)
        }
        func submit(_ text: String) async {
            s.edit(text)
            s.submit()
            await until { !s.busy }
        }
        func reviewID(line: Int = #line) -> UUID {
            guard let r = s.review else { fatalError("No review at \(line): \(s.message)") }
            check(r.text == s.text)
            return r.id
        }
        func pick() async -> UUID {
            await submit("选点")
            s.point(center, id: reviewID())
            return reviewID()
        }

        // Exercise the joiner and parser together, with no speech service.
        let veto = try DraftVeto(url: URL(fileURLWithPath: "resources/NegModel.json"))
        for parts in [["Click","6"],["Click on the number","6"],["点击","6"]] {
            var transcript = DictationTranscript(veto: veto)
            for (i, part) in parts.enumerated() {
                try transcript.add(part, start: Double(i), end: Double(i+1), final: true)
            }
            let (joined, denied) = try transcript.confirmed()
            let parsed = try Request.parse(joined)
            check(!denied && parsed == .digit(6))
        }

        // Selection is required. Unrecognized or denied intents never request pixels.
        await submit("选点")
        check(s.review == nil && !s.message.isEmpty && captures == 0)
        await choose()
        for text in ["不要向下滚动", "点击「支付」", "点击1再点击2"] {
            await submit(text)
            check(s.review == nil && !s.message.isEmpty && captures == 0)
        }
        await submit("输入「你好」")
        check(s.review == nil && !s.message.isEmpty && captures == 1)

        // A preview, another Return, editing and undoing the edit cannot dispatch.
        await submit("选点")
        let empty = reviewID()
        s.confirm(empty)
        check(!s.busy && s.review?.id == empty)
        s.point(center, id: empty)
        let stale = reviewID()
        s.point(.zero, id: stale)
        s.confirm(stale)
        check(s.review == nil)
        check(!s.busy && !s.message.isEmpty && events.isEmpty)
        let beforeBlur = await pick()
        s.resigned()
        s.confirm(beforeBlur)
        check(s.review == nil && !s.busy && !armed && events.isEmpty)
        s.edit("选点")
        s.listen()
        s.voice.cancel()
        s.submit()
        await until { !s.busy }
        check(s.review != nil && events.isEmpty)
        let beforeEdit = await pick()
        s.edit("向下滚动")
        s.edit("选点")
        s.confirm(beforeEdit)
        check(s.review == nil && events.isEmpty)
        let beforeReturn = await pick()
        s.submit()
        await until { !s.busy }
        let fresh = reviewID()
        s.confirm(beforeReturn)
        s.point(center, id: beforeReturn)
        check(s.review?.id == fresh && events.isEmpty)
        s.point(center, id: fresh)
        let click = reviewID()
        s.confirm(fresh)
        check(!s.busy && events.isEmpty)
        s.confirm(click)
        check(armed && events == ["arm","activate","hide"])
        s.resigned()
        s.confirm(click)
        await until { !s.busy }
        s.confirm(click)
        check(events == ["arm","activate","hide","wait","perform","disarm","show"])
        check(!armed && s.text.isEmpty && s.review == nil && actions.count == 1)
        guard case .click(center) = actions[0] else { fatalError("wrong click") }

        // Run the actual native model on the synthetic frame, then relocate the scroll.
        events = []
        await submit("在左边向下滚动")
        let invalidScroll = reviewID()
        s.point(.zero, id: invalidScroll)
        check(s.review == nil && !s.message.isEmpty)
        s.point(center, id: invalidScroll)
        s.confirm(invalidScroll)
        check(s.review == nil && !s.busy && events.isEmpty)
        await submit("在左边向下滚动")
        let scroll = reviewID()
        guard case .window(_, let proposal) = s.review?.item,
              case .scroll(let p, -3) = proposal.action else { fatalError("missing scroll") }
        check(p.x < center.x && p.y == center.y && events.isEmpty)
        s.point(center, id: scroll)
        s.confirm(scroll)
        check(events.isEmpty)
        s.confirm(reviewID())
        await until { !s.busy }
        check(actions.count == 2 && !armed)
        guard case .scroll(center, -3) = actions.last else { fatalError("wrong scroll") }
        events = []
        actions = []

        // A sent click is never replayed if its optional caret check fails.
        let caret = Gate()
        s.io.perform = { action, _ in
            actions.append(action)
            await caret.pause()
            return .caretUnavailable
        }
        s.confirm(await pick())
        await until { caret.waiting }
        check(armed && s.busy && !events.contains("show"))
        caret.release()
        await until { !s.busy }
        check(actions.count == 1 && s.text.isEmpty && events.last == "show")
        check(s.message == "点击已发送，无法验证插入点。")
        events = []
        actions = []
        let late = Gate()
        s.io.perform = { action, _ in
            actions.append(action)
            await late.pause()
            return .sent
        }
        s.confirm(await pick())
        await until { late.waiting }
        s.stop()
        late.release()
        await until { late.returned }
        check(!armed && actions.count == 1 && !events.contains("show") && s.target == nil)
        s.io = ports
        await choose()
        actions = []
        events = []

        // Injection failures must revoke the pending confirmation and avoid dispatch.
        current = changed
        await submit("选点")
        check(s.review == nil && !s.message.isEmpty)
        current = frame
        s.io.capture = { _ in throw SurfaceError("permission") }
        await submit("选点")
        check(s.review == nil && s.message == "permission")
        s.io = ports
        s.io.armEscape = { throw SurfaceError("hotkey") }
        let badKey = await pick()
        let oldResets = resets
        s.confirm(badKey)
        s.confirm(badKey)
        check(s.review == nil && !s.busy && !armed && s.message == "hotkey")
        check(resets > oldResets && events.isEmpty && actions.isEmpty)
        s.io = ports
        s.io.activate = { _ in throw SurfaceError("activation denied") }
        s.confirm(await pick())
        await until { !s.busy }
        check(s.message == "activation denied" && !armed && actions.isEmpty)
        check(events == ["arm","disarm"])
        events = []
        s.io = ports
        let pending = await pick()
        current = changed
        s.confirm(pending)
        await until { !s.busy }
        check(s.message == "changed" && actions.isEmpty && s.text == "选点")
        check(events == ["arm","activate","hide","wait","disarm","show"])
        current = frame
        events = []

        // Esc while awaiting focus. Resume only after a newer confirmation is armed.
        let focus = Gate(), opening = Gate()
        s.io.wait = { _ in await focus.pause() }
        s.confirm(await pick())
        await until { focus.waiting }
        check(armed && s.busy)
        s.stop()
        check(!armed && !s.busy && s.target == nil && s.review == nil)
        check(actions.isEmpty && !events.contains("show"))
        events = []
        s.io = ports
        s.io.open = { choice in
            await opening.pause()
            try await ports.open(choice)
        }
        await submit("打开主目录")
        let open = reviewID()
        s.confirm(open, index: -1)
        s.confirm(open, index: 1)
        check(events.isEmpty && !s.busy)
        s.confirm(open)
        await until { opening.waiting }
        focus.release()
        await until { focus.returned }
        check(armed && s.busy && s.message.isEmpty && actions.isEmpty && events == ["arm"])
        opening.release()
        await until { !s.busy }
        check(events == ["arm","open","disarm"] && !armed && s.text.isEmpty)

        // A cancelled capture cannot publish pixels or erase a different review.
        s.io = ports
        events = []
        await choose()
        let capture = Gate()
        s.io.capture = { _ in await capture.pause(); return frame }
        s.edit("选点")
        s.submit()
        await until { capture.waiting }
        s.stop(hide: false)
        await submit("打开主目录")
        let latest = reviewID()
        capture.release()
        await until { capture.returned }
        check(s.review?.id == latest && s.message.isEmpty && !s.busy)
        s.stop()
        s.confirm(latest)
        check(s.review == nil && events == ["hide"] && actions.isEmpty)

        // A stale error must not clear a newly selected window or report failure.
        let listing = Gate()
        s.io.windows = { await listing.pause(); throw SurfaceError("late error") }
        s.chooseWindow()
        await until { listing.waiting }
        s.stop(hide: false)
        s.io = ports
        await choose()
        let selected = s.message, resetCount = resets
        listing.release()
        await until { listing.returned }
        check(s.target == target && s.message == selected && resets == resetCount)
        print("SessionTests: \(passed) checks passed (synthetic, injected ports)")
    }
}
