import AppKit
import ApplicationServices
import Carbon.HIToolbox

// The same predicate is used for synthetic identities and real AX references.
struct FocusSample<ID: Equatable>: Equatable {
    var window: ID
    var ownerWindow: ID
    var editor: ID
    var hit: ID
    var windowPID: pid_t
    var editorPID: pid_t
    var windowFrame: CGRect
    var editorFrame: CGRect
    var role: String
    var subrole: String?
    var enabled: Bool
    var focused: Bool
    var writable: Bool
    var protected: Bool
    var count: Int
    var selection: NSRange
    var singleSelection: NSRange

    func validate(_ target: WindowTarget, click: CGPoint) throws {
        guard target.eligible, windowPID == target.pid, editorPID == target.pid,
              window == ownerWindow, editor == hit,
              windowFrame == target.bounds, windowFrame.contains(click),
              editorFrame.size.width > 0, editorFrame.size.height > 0,
              editorFrame.maxX.isFinite, editorFrame.maxY.isFinite,
              editorFrame.contains(click), role == kAXTextAreaRole, subrole == nil,
              enabled, focused, writable, !protected,
              selection == singleSelection, selection.length == 0,
              selection.location >= 0, selection.location <= count, count < NSNotFound
        else { throw SurfaceError("请在普通可编辑文本区内确认点击，只保留一个插入点。") }
    }
}

struct FocusRecord<ID: Equatable> {
    let target: WindowTarget
    let click: CGPoint
    let sample: FocusSample<ID>

    init(_ target: WindowTarget, click: CGPoint, sample: FocusSample<ID>) throws {
        try sample.validate(target, click: click)
        self.target = target
        self.click = click
        self.sample = sample
    }

    func check(_ current: WindowTarget, sample new: FocusSample<ID>) throws {
        try new.validate(current, click: click)
        guard target == current, sample == new
        else { throw SurfaceError("窗口、文本区或插入点已变化，请重新确认点击。") }
    }
}

@MainActor
enum InputFocus {
    private struct Reference: Equatable {
        let element: AXUIElement
        static func == (a: Self, b: Self) -> Bool { CFEqual(a.element, b.element) }
    }

    private static var saved: FocusRecord<Reference>?

    static func clear() { saved = nil }

    static func record(_ target: WindowTarget, click: CGPoint) throws {
        clear()
        saved = try FocusRecord(target, click: click, sample: read(target, click: click))
    }

    static func check(_ target: WindowTarget) throws {
        let prior = saved
        clear()
        guard let prior, target == prior.target else { throw SurfaceError("请先确认点击目标文本区。") }
        try prior.check(target, sample: read(target, click: prior.click))
        saved = prior
    }

    // WindowSurface verifies the frontmost CGWindowID and occlusion. Bind its global
    // point to the exact AX editor and focused window without walking AX children.
    private static func read(_ target: WindowTarget, click: CGPoint) throws -> FocusSample<Reference> {
        let failure = SurfaceError("无法安全核对焦点和插入点，请重新点击受支持的文本区。")
        let deadline = ContinuousClock.now + .milliseconds(180)
        func frontmost() -> Bool {
            guard let app = NSWorkspace.shared.frontmostApplication else { return false }
            return app.processIdentifier == target.pid && app.launchDate == target.launched
                && app.bundleIdentifier == target.bundleID && !IsSecureEventInputEnabled()
        }
        guard target.eligible, target.bounds.contains(click), frontmost() else { throw failure }
        func limit(_ object: AXUIElement) throws {
            guard .now < deadline, AXUIElementSetMessagingTimeout(object, 0.045) == .success
            else { throw failure }
        }
        func attribute(_ object: AXUIElement, _ key: String, optional: Bool = false) throws -> CFTypeRef? {
            guard .now < deadline else { throw failure }
            var result: CFTypeRef?
            let status = AXUIElementCopyAttributeValue(object, key as CFString, &result)
            if optional && (status == .attributeUnsupported || (key == kAXSubroleAttribute && status == .noValue)) {
                return nil
            }
            guard status == .success, let result else { throw failure }
            return result
        }
        func element(_ object: AXUIElement, _ key: String) throws -> AXUIElement {
            guard let value = try attribute(object, key), CFGetTypeID(value) == AXUIElementGetTypeID()
            else { throw failure }
            return value as! AXUIElement
        }
        func pid(_ object: AXUIElement) throws -> pid_t {
            var id: pid_t = 0
            guard AXUIElementGetPid(object, &id) == .success, id == target.pid else { throw failure }
            return id
        }
        func decode<T>(_ raw: CFTypeRef?, _ kind: AXValueType, _ initial: T) throws -> T {
            guard let raw, CFGetTypeID(raw) == AXValueGetTypeID() else { throw failure }
            let value = raw as! AXValue
            var result = initial
            guard AXValueGetType(value) == kind,
                  withUnsafeMutablePointer(to: &result, { AXValueGetValue(value, kind, $0) })
            else { throw failure }
            return result
        }
        func frame(_ object: AXUIElement) throws -> CGRect {
            let origin = try decode(attribute(object, kAXPositionAttribute), .cgPoint, CGPoint.zero)
            let size = try decode(attribute(object, kAXSizeAttribute), .cgSize, CGSize.zero)
            return CGRect(origin: origin, size: size)
        }

        let app = AXUIElementCreateApplication(target.pid)
        try limit(app)
        let window = try element(app, kAXFocusedWindowAttribute)
        let editor = try element(app, kAXFocusedUIElementAttribute)
        try limit(window)
        try limit(editor)
        let windowPID = try pid(window), editorPID = try pid(editor)
        let owner = try element(editor, kAXWindowAttribute)
        var hit: AXUIElement?
        guard CFEqual(window, owner), .now < deadline,
              AXUIElementCopyElementAtPosition(app, Float(click.x), Float(click.y), &hit) == .success,
              let hit, CFEqual(hit, editor),
              let role = try attribute(editor, kAXRoleAttribute) as? String, role == kAXTextAreaRole,
              try attribute(editor, kAXSubroleAttribute, optional: true) == nil
        else { throw failure }

        func flag(_ key: String, fallback: Bool? = nil) throws -> Bool {
            guard let raw = try attribute(editor, key, optional: fallback != nil) else {
                guard let fallback else { throw failure }
                return fallback
            }
            guard CFGetTypeID(raw) == CFBooleanGetTypeID(), let value = raw as? Bool else { throw failure }
            return value
        }
        // Only test writability. Never request AXValue, AXSelectedText or text for a range.
        var settable = DarwinBoolean(false)
        guard try !flag("AXProtectedContent", fallback: false), try flag(kAXIsEditableAttribute, fallback: true),
              try flag(kAXEnabledAttribute), try flag(kAXFocusedAttribute), .now < deadline,
              AXUIElementIsAttributeSettable(editor, kAXValueAttribute as CFString, &settable) == .success,
              settable.boolValue else { throw failure }

        let windowFrame = try frame(window), editorFrame = try frame(editor)
        guard let number = try attribute(editor, kAXNumberOfCharactersAttribute),
              CFGetTypeID(number) == CFNumberGetTypeID(), let count = number as? Int,
              let ranges = try attribute(editor, kAXSelectedTextRangesAttribute) as? [AnyObject],
              ranges.count == 1 else { throw failure }
        let only = try decode(ranges[0], .cfRange, CFRange())
        let range = try decode(attribute(editor, kAXSelectedTextRangeAttribute), .cfRange, CFRange())
        guard CFEqual(try element(app, kAXFocusedUIElementAttribute), editor),
              CFEqual(try element(app, kAXFocusedWindowAttribute), window), frontmost(), .now < deadline
        else { throw failure }
        return FocusSample(window: Reference(element: window), ownerWindow: Reference(element: owner),
                           editor: Reference(element: editor), hit: Reference(element: hit),
                           windowPID: windowPID, editorPID: editorPID,
                           windowFrame: windowFrame, editorFrame: editorFrame, role: role, subrole: nil,
                           enabled: true, focused: true, writable: true, protected: false, count: count,
                           selection: NSRange(location: range.location, length: range.length),
                           singleSelection: NSRange(location: only.location, length: only.length))
    }
}
