import Foundation
import CoreGraphics

// Standalone, synthetic fixtures only. Never invoke list, capture, activate, perform or permission APIs.
@main struct SurfaceTests {
    static func main() throws {
        var passed = 0
        func check(_ value: Bool, line: Int = #line) {
            if !value { fatalError("SurfaceTests failed on line \(line)") }
            passed += 1
        }
        func rejects(_ operation: @autoclosure () throws -> Void, line: Int = #line) {
            do { try operation(); check(false, line: line) }
            catch is SurfaceError { passed += 1 }
            catch { fatalError("Unexpected failure at \(line)") }
        }
        let bounds = CGRect(x: -1800, y: -75, width: 1440, height: 801)
        func target(_ bundle: String = "com.apple.TextEdit") -> WindowTarget {
            WindowTarget(id: 7, pid: 8, app: "Fixture", title: "Document", bounds: bounds,
                         bundleID: bundle, launched: Date(timeIntervalSince1970: 123))
        }
        let t = target()
        check(t.eligible)
        for id in ["com.apple.Terminal", "com.apple.systempreferences", "dev.warp.Warp-Stable", "com.apple.Passwords", "com.googlecode.iterm2"] {
            check(!target(id).eligible)
        }
        let front = SurfaceLayer(id: 7, pid: 8, bounds: bounds, level: 0, alpha: 1)
        let moved = SurfaceLayer(id: 7, pid: 8, bounds: bounds.offsetBy(dx: 1, dy: 0), level: 0, alpha: 1)
        let wrong = SurfaceLayer(id: 7, pid: 55, bounds: bounds, level: 0, alpha: 1)
        let popup = SurfaceLayer(id: 9, pid: 99, bounds: bounds.insetBy(dx: 10, dy: 10), level: 4, alpha: 0.2)
        let sibling = SurfaceLayer(id: 10, pid: 8, bounds: bounds.offsetBy(dx: 1800, dy: 0), level: 0, alpha: 1)
        try SurfaceLayer.validate([front, popup], target: t, dispatching: true)
        try SurfaceLayer.validate([popup, front], target: t, dispatching: false)
        for layers in [[], [wrong], [moved], [popup, front], [sibling, front]] {
            rejects(try SurfaceLayer.validate(layers, target: t, dispatching: true))
        }
        let ctx = CGContext(data: nil, width: 1440, height: 801, bitsPerComponent: 8, bytesPerRow: 5760,
                            space: CGColorSpace(name: CGColorSpace.sRGB)!,
                            bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue)!
        func frame(_ who: WindowTarget) throws -> WindowFrame {
            try WindowFrame(target: who, source: ctx.makeImage()!)
        }
        ctx.setFillColor(red: 0, green: 0, blue: 1, alpha: 1)
        ctx.fill(CGRect(origin: .zero, size: bounds.size))
        check((try? frame(t)) == nil)
        ctx.setFillColor(red: 1, green: 1, blue: 0, alpha: 1)
        ctx.fill(CGRect(x: 0, y: 600, width: 1440, height: 201))
        let f = try frame(t)
        check(f.contentRect == CGRect(x: 0, y: 49, width: 1440, height: 801))
        check(f.bgra.count == 1440*900*4)
        check(f.bgra[48*5760+2] == 0 && f.bgra[49*5760+2] == 255)
        check(f.bgra[849*5760] == 255 && f.bgra[850*5760] == 0)
        let p = CGPoint(x: 720, y: 449)
        check(try f.global(p) == CGPoint(x: -1079.5, y: 325.5))
        for pixel in [CGPoint(x: 100, y: 4), CGPoint(x: 45, y: 70), CGPoint(x: 1440, y: 400),
                      CGPoint(x: CGFloat.nan, y: 0), CGPoint(x: 200, y: 850)] {
            check((try? f.global(pixel)) == nil)
        }
        check(WindowFrame.content(in: CGRect(x: 0, y: 0, width: 600, height: 1200))
              == CGRect(x: 495, y: 0, width: 450, height: 900))
        check(try f.matches(frame(t), around: p))
        check(try !f.matches(frame(target("example.other")), around: p))
        ctx.fill(CGRect(x: 720, y: 400, width: 1, height: 1))
        check(try !f.matches(frame(t), around: p))
        ctx.fill(CGRect(x: 200, y: 400, width: 100, height: 100))
        check(try !f.matches(frame(t), around: nil))
        let type = SurfaceAction.type("中文🙂")
        try type.validate()
        for text in ["", "x\n", "\r", "\t", "\u{2028}", "\u{0}", String(repeating: "🙂", count: 11)] {
            rejects(try SurfaceAction.type(text).validate())
        }
        for lines in [0, 9, -9, Int.min] { rejects(try SurfaceAction.scroll(p, lines).validate()) }
        try SurfaceAction.scroll(p, -8).validate()
        let ticket = WindowSurface.Ticket(target: t, counts: [4])
        let prior = (t, f.captured - .seconds(1))
        try ticket.validate(action: type, frame: f, counts: [4], prior: prior)
        rejects(try ticket.validate(action: type, frame: f, counts: [4], prior: nil))
        rejects(try ticket.validate(action: type, frame: f, counts: [5], prior: prior))
        rejects(try ticket.validate(action: type, frame: f, counts: [4], prior: (target("other"), prior.1)))
        rejects(try ticket.validate(action: type, frame: f, counts: [4], prior: (t, f.captured - .seconds(30))))
        rejects(try ticket.validate(action: .click(p), frame: f, counts: [4], prior: nil, now: ticket.started + .seconds(4)))
        print("SurfaceTests PASS \(passed) checks and valid control cases, synthetic only")
    }
}
