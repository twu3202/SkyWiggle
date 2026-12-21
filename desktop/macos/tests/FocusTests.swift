import Foundation
import CoreGraphics

// No real AX objects, windows, input, capture or permission checks.
@main struct FocusTests {
    static func main() throws {
        let frame = CGRect(x: -1000, y: -32, width: 900, height: 720)
        let click = CGPoint(x: -820, y: 100)
        func target(_ id: CGWindowID = 42, launched: TimeInterval = 5) -> WindowTarget {
            WindowTarget(id: id, pid: 17, app: "Fixture", title: "Document", bounds: frame,
                         bundleID: "org.example.fixture", launched: Date(timeIntervalSince1970: launched))
        }
        let t = target()
        let caret = NSRange(location: "🙂中".utf16.count, length: 0)
        let sample = FocusSample(window: 1, ownerWindow: 1, editor: 2, hit: 2, windowPID: 17,
                                 editorPID: 17, windowFrame: frame, editorFrame: frame.insetBy(dx: 60, dy: 50),
                                 role: "AXTextArea", subrole: nil, enabled: true, focused: true, writable: true,
                                 protected: false, count: 8, selection: caret, singleSelection: caret)
        let record = try FocusRecord(t, click: click, sample: sample)
        try record.check(t, sample: sample)
        var passed = 0
        func reject(_ action: @autoclosure () throws -> Void, line: Int = #line) {
            do { try action(); fatalError("Accepted unsafe focus at line \(line)") }
            catch is SurfaceError { passed += 1 }
            catch { fatalError("Unexpected error at line \(line)") }
        }
        func invalid(_ edit: (inout FocusSample<Int>) -> Void) {
            var bad = sample
            edit(&bad)
            reject(try bad.validate(t, click: click))
            reject(try record.check(t, sample: bad))
        }
        invalid { $0.windowPID += 1 }
        invalid { $0.editorPID += 1 }
        invalid { $0.ownerWindow += 1 }
        invalid { $0.hit += 1 }
        invalid { $0.windowFrame.origin.y += 1 }
        invalid { $0.editorFrame = .zero }
        invalid { $0.editorFrame.size.width = .infinity }
        invalid { $0.editorFrame.size.height = -500 }
        invalid { $0.role = "AXTextField" }
        invalid { $0.subrole = "AXSecureTextField" }
        invalid { $0.subrole = "AXUnknown" }
        invalid { $0.protected = true }
        invalid { $0.focused = false }
        invalid { $0.enabled = false }
        invalid { $0.writable = false }
        invalid { $0.selection.length = 1; $0.singleSelection = $0.selection }
        invalid { $0.singleSelection.location += 1 }
        invalid { $0.selection.location = -1; $0.singleSelection = $0.selection }
        invalid { $0.count = 2 }
        invalid { $0.count = NSNotFound }
        reject(try sample.validate(t, click: CGPoint(x: -999, y: 100)))
        reject(try sample.validate(t, click: CGPoint(x: CGFloat.nan, y: 100)))
        reject(try record.check(target(43), sample: sample))
        reject(try record.check(target(launched: 7), sample: sample))
        func changed(_ edit: (inout FocusSample<Int>) -> Void) throws {
            var other = sample
            edit(&other)
            try other.validate(t, click: click)
            reject(try record.check(t, sample: other))
        }
        try changed { $0.window += 1; $0.ownerWindow = $0.window }
        try changed { $0.editor += 1; $0.hit = $0.editor }
        try changed { $0.editorFrame.origin.y += 1 }
        try changed { $0.selection.location += 1; $0.singleSelection = $0.selection }
        try changed { $0.count += 1 }
        print("FocusTests PASS \(passed) rejections and valid control cases, synthetic only")
    }
}
