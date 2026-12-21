import SwiftUI
import Combine
import Carbon.HIToolbox

// Only intercept Escape outside our app for the short, user-confirmed handoff.
// No event tap, input monitoring permission or background keyboard hook.
@MainActor private enum Escape {
    static var handler: EventHandlerRef?
    static var hot: EventHotKeyRef?
    static var stop: (() -> Void)?
    static var serial: UInt32 = 0
    static func register(_ cancel: @escaping () -> Void) throws {
        unregister()
        let error = SurfaceError("无法临时启用 Esc 停止键，未执行。")
        if handler == nil {
            var type = EventTypeSpec(eventClass: OSType(kEventClassKeyboard),eventKind: UInt32(kEventHotKeyPressed))
            let status = InstallEventHandler(GetApplicationEventTarget(), { _, event, _ in
                var key = EventHotKeyID()
                guard let event, Thread.isMainThread,
                      GetEventParameter(event,EventParamName(kEventParamDirectObject),EventParamType(typeEventHotKeyID),
                        nil,MemoryLayout<EventHotKeyID>.size,nil,&key) == noErr, key.signature == 0x53574445
                else { return OSStatus(eventNotHandledErr) }
                return MainActor.assumeIsolated {
                    if key.id == Escape.serial { Escape.stop?() }
                    return noErr
                }
            },1,&type,nil,&handler)
            guard status == noErr else { throw error }
        }
        serial &+= 1
        let key = EventHotKeyID(signature:0x53574445,id:serial)
        guard RegisterEventHotKey(UInt32(kVK_Escape),0,key,GetApplicationEventTarget(),0,&hot) == noErr
        else { throw error }
        stop = cancel
    }
    static func unregister() {
        if let hot { UnregisterEventHotKey(hot) }
        hot = nil
        stop = nil
    }
}

private struct Height: PreferenceKey {
    static let defaultValue: CGFloat = 0
    static func reduce(value: inout CGFloat, nextValue: () -> CGFloat) { value = nextValue() }
}

private struct Bar: View {
    @ObservedObject var model: Session
    @ObservedObject var voice: Dictation
    private let lang = AppLanguage.english
    var resize: (CGFloat) -> Void
    @FocusState private var typing: Bool
    private let mint = Color(red:0.07, green:0.54, blue:0.48)

    var body: some View {
        VStack(alignment:.leading,spacing:9) {
            HStack(spacing:12) {
                Image("Worm").resizable().scaledToFit().frame(width:30,height:30)
                    .accessibilityHidden(true).allowsHitTesting(false)
                TextField("Try “open browser”  ·  ⌘L to choose a window",text:Binding(get:{ model.text },set:model.edit))
                    .textFieldStyle(.plain).font(.system(size:17)).focused($typing)
                    .onSubmit { model.submit() }
                    .disabled(model.busy || voice.listening)
                if model.busy {
                    ProgressView().controlSize(.small)
                    Button { model.stop() } label: { Image(systemName:"stop.fill") }
                        .help(lang.text("Stop and Hide  Esc", "停止并收起  Esc"))
                } else {
                    Button(action:model.listen) {
                        Image(systemName:voice.listening ? "stop.circle.fill" : "mic.fill")
                            .foregroundStyle(voice.listening ? Color.red : Color.secondary)
                    }.help(voice.listening ? lang.text("Cancel Dictation", "取消听写")
                                            : lang.text("Dictate on Device", "本地听写"))
                    if voice.listening {
                        Button(lang.text("Finish", "定稿"),action:voice.finish).disabled(!voice.canFinish)
                    } else {
                        Button(action:model.submit) {
                            Image(systemName:"arrow.up.circle.fill").font(.system(size:27))
                                .foregroundStyle(model.text.isEmpty ? Color.secondary : mint)
                        }.disabled(model.text.isEmpty).help(lang.text("Preview Action  ↩", "预览操作  ↩"))
                    }
                }
            }.font(.system(size:16)).buttonStyle(.plain).frame(height:36)
            if voice.listening {
                Text(voice.recording
                     ? lang.text("Listening… Pause, then press Return to finish.", "正在听写 · 停顿后按回车定稿")
                     : lang.text("Preparing or checking dictation…", "正在准备或核对听写…"))
                    .font(.callout).foregroundStyle(.secondary)
            } else if !model.message.isEmpty {
                Text(lang.translate(model.message))
                    .font(.callout).lineLimit(4).fixedSize(horizontal:false,vertical:true)
            }
            if let choices = model.windows {
                Divider()
                Text(lang.text("Choose a fully visible, standard window. Only the selected window will be read.",
                               "只读取你选中的窗口 · 请选择普通、完整可见的窗口")).font(.caption)
                ScrollView {
                    VStack(spacing:2) {
                        ForEach(choices) { w in
                            Button { model.select(w); typing = true } label: {
                                HStack {
                                    Text(w.app).fontWeight(.semibold)
                                    Text(w.title).lineLimit(1).truncationMode(.middle)
                                    Spacer()
                                    Image(systemName:"chevron.right")
                                }.frame(height:29).contentShape(Rectangle())
                            }.buttonStyle(.plain).help("\(w.app) · \(w.title)")
                        }
                    }
                }.frame(height:min(CGFloat(choices.count)*31,218))
            }
            if let review = model.review {
                Divider()
                switch review.item {
                case .open(let items):
                    ForEach(items.indices,id:\.self) { i in
                        HStack {
                            VStack(alignment:.leading,spacing:2) {
                                Text(items[i].folder ? lang.translate(items[i].title) : items[i].title)
                                    .fontWeight(.medium).lineLimit(1)
                                Text(items[i].detail).font(.caption).lineLimit(2).truncationMode(.middle)
                            }.help(items[i].detail)
                            Spacer()
                            Button(lang.text("Confirm Open", "确认打开")) { model.confirm(review.id,index:i) }
                                .tint(mint).buttonStyle(.borderedProminent).fixedSize()
                        }
                    }
                case .window(let frame,let proposal):
                    HStack {
                        Text(frame.target.app).fontWeight(.semibold)
                        Text(frame.target.title).lineLimit(1).truncationMode(.middle)
                        Spacer()
                        Text(lang.translate(proposal.origin)).font(.caption).lineLimit(1)
                    }.help("\(frame.target.app) · \(frame.target.title)")
                    GeometryReader { proxy in
                        let size = proxy.size
                        ZStack(alignment:.topLeading) {
                            Image(decorative:frame.image,scale:1).resizable().frame(width:size.width,height:size.height)
                            if let p = proposal.action?.point {
                                Circle().stroke(.white,lineWidth:4).frame(width:17,height:17)
                                    .overlay(Circle().stroke(.red,lineWidth:2))
                                    .position(x:p.x * size.width/1440,y:p.y * size.height/900)
                            }
                        }.contentShape(Rectangle())
                         .onTapGesture(coordinateSpace:.local) { p in
                            if case .type = proposal.action { return }
                            model.point(CGPoint(x:p.x*1440/size.width,y:p.y*900/size.height),id:review.id)
                         }
                    }.frame(width:528,height:330).clipShape(RoundedRectangle(cornerRadius:9))
                    HStack {
                        Text(lang.translate(proposal.description)).fontWeight(.medium).fixedSize(horizontal:false,vertical:true)
                        Spacer()
                        Button(lang.text("Cancel", "取消")) { model.info("") }.fixedSize()
                        Button("Confirm Action") {
                            if WindowSurface.canPost { model.confirm(review.id) }
                            else {
                                model.info(WindowSurface.requestPost() ? "Access granted. Preview again." : "请在系统设置中允许辅助功能，必要时重启应用。")
                            }
                        }.fixedSize()
                            .disabled(proposal.action == nil).tint(mint).buttonStyle(.borderedProminent)
                    }
                    Text(lang.text("After confirming, release the mouse and keyboard. Esc stops pending actions.",
                                   "确认后请松开键鼠。Esc 停止未发出的操作。")).font(.caption).foregroundStyle(.secondary)
                }
            }
        }
        .padding(.horizontal,16).padding(.vertical,12).frame(width:560).fixedSize(horizontal:false,vertical:true)
        .environment(\.locale, Locale(identifier:lang.rawValue))
        .background(.regularMaterial,in:RoundedRectangle(cornerRadius:22,style:.continuous))
        .overlay(RoundedRectangle(cornerRadius:22,style:.continuous).stroke(.primary.opacity(0.12)))
        .background(GeometryReader { Color.clear.preference(key:Height.self,value:$0.size.height) })
        .onPreferenceChange(Height.self,perform:resize)
        .onAppear { typing = true }
        .onReceive(NotificationCenter.default.publisher(for:NSWindow.didBecomeKeyNotification)) { _ in typing = true }
        .onChange(of:voice.listening) { _, value in if !value { typing = true } }
        .onChange(of:model.busy) { _, value in if !value { typing = true } }
    }
}

private final class BarPanel: NSPanel {
    override var canBecomeKey: Bool { true }
    override var canBecomeMain: Bool { true }
}

@MainActor private final class DesktopDelegate: NSObject, NSApplicationDelegate {
    private let model = Session()
    private let panel = BarPanel(contentRect:NSRect(x:0,y:0,width:560,height:60),styleMask:[.borderless],
                                 backing:.buffered,defer:false)
    private var keys: Any?
    private func size(_ h: CGFloat) {
        guard h > 10, let bounds = (panel.screen ?? NSScreen.main)?.visibleFrame else { return }
        var f = panel.frame
        f.origin.y = max(bounds.minY,min(f.maxY,bounds.maxY)-ceil(h))
        f.size.height = ceil(h)
        if f != panel.frame { panel.setFrame(f,display:true); panel.invalidateShadow() }
    }
    private func show() {
        NSApp.activate()
        panel.makeKeyAndOrderFront(nil)
    }
    private func installMenu() {
        let lang = AppLanguage.english
        let menu = NSMenu()
        let app = NSMenu(title: "SkyWiggle")
        app.addItem(withTitle:"Hide SkyWiggle",action:#selector(hideBar),keyEquivalent:"h").target = self
        app.addItem(withTitle:"Quit SkyWiggle",action:#selector(NSApplication.terminate(_:)),keyEquivalent:"q").target = NSApp
        menu.addItem(withTitle:"SkyWiggle",action:nil,keyEquivalent:"").submenu = app
        let edit = NSMenu(title: lang.text("Edit", "编辑"))
        for (en,zh,selector,key) in [("Undo","撤销","undo:","z"), ("Redo","重做","redo:","Z"),
                                    ("Cut","剪切","cut:","x"), ("Copy","拷贝","copy:","c"),
                                    ("Paste","粘贴","paste:","v"), ("Select All","全选","selectAll:","a")] {
            edit.addItem(withTitle:lang.text(en,zh),action:NSSelectorFromString(selector),keyEquivalent:key)
        }
        menu.addItem(withTitle:edit.title,action:nil,keyEquivalent:"").submenu = edit
        NSApp.mainMenu = menu
    }
    func applicationDidFinishLaunching(_ notification: Notification) {
        installMenu()
        model.locale = AppLanguage.speechLocale(Locale.preferredLanguages)
        panel.title = "SkyWiggle Desktop"
        panel.isFloatingPanel = true
        panel.level = .floating
        panel.isOpaque = false
        panel.backgroundColor = .clear
        panel.hasShadow = true
        panel.isMovableByWindowBackground = true
        panel.hidesOnDeactivate = false
        panel.isReleasedWhenClosed = false
        panel.center()
        let bar = Bar(model:model,voice:model.voice) { [weak self] h in
            DispatchQueue.main.async { self?.size(h) }
        }
        let host = NSHostingView(rootView:bar)
        host.sizingOptions = []
        panel.contentView = host
        model.io.hide = { [weak self] in self?.panel.orderOut(nil) }
        model.io.show = { [weak self] in self?.panel.orderFrontRegardless() }
        model.io.armEscape = { [weak self] in
            guard NSApp.isActive else { throw SurfaceError("请先返回输入栏并重新预览。") }
            try Escape.register { [weak self] in self?.model.stop() }
        }
        model.io.disarm = { Escape.unregister() }
        keys = NSEvent.addLocalMonitorForEvents(matching:.keyDown) { [weak self] event in
            if event.keyCode == kVK_Escape { self?.model.stop(); return nil }
            if event.keyCode == kVK_Return || event.keyCode == kVK_ANSI_KeypadEnter,
                let self, self.model.voice.listening { self.model.voice.finish(); return nil }
            if event.keyCode == kVK_ANSI_L, event.modifierFlags.intersection(.deviceIndependentFlagsMask) == .command {
                guard let self, !self.model.busy, !self.model.voice.listening else { return nil }
                if WindowSurface.canCapture { self.model.chooseWindow() }
                else {
                    self.model.info(WindowSurface.requestCapture() ? "已允许读取。请按 ⌘L 选择窗口。" : "请在系统设置中允许屏幕录制，必要时重启应用。")
                }
                return nil
            }
            return event
        }
        show()
    }
    @objc private func hideBar() { model.stop() }
    @objc private func showBar() {
        if model.busy { model.stop(hide:false) }
        show()
    }
    func applicationShouldHandleReopen(_ sender:NSApplication,hasVisibleWindows flag:Bool) -> Bool {
        showBar()
        return false
    }
    func applicationDidResignActive(_ notification:Notification) {
        model.resigned()
    }
    func applicationWillTerminate(_ notification:Notification) {
        model.stop(hide:false)
        if let keys { NSEvent.removeMonitor(keys) }
        if let handler = Escape.handler { RemoveEventHandler(handler) }
    }
}

@main enum DesktopApp {
    @MainActor static func main() {
        let application = NSApplication.shared
        let owner = DesktopDelegate()
        application.setActivationPolicy(.regular)
        application.delegate = owner
        withExtendedLifetime(owner) { application.run() }
    }
}
