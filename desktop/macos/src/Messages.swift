import Foundation

// Translate only messages owned by the app. Window names, requested text, labels
// and paths remain verbatim even when they contain another translatable phrase.
extension AppLanguage {
    private static let englishMessages = [
        "无法临时启用 Esc 停止键，未执行。":"Couldn’t enable Esc to stop. No action was sent.",
        "请先返回输入栏并重新预览。":"Return to the command bar and preview again.",
        "已允许读取。请按 ⌘L 选择窗口。":"Screen access granted. Press ⌘L to select a window.",
        "请在系统设置中允许屏幕录制，必要时重启应用。":"Allow Screen Recording in System Settings. Restart the app if needed.",
        "已允许发送输入。":"Input access granted.",
        "请在系统设置中允许辅助功能，必要时重启应用。":"Allow Accessibility in System Settings. Restart the app if needed.",
        "请给出一个应用名称，或从主目录、下载、桌面等位置开始的文件夹。":"Name an app or a folder starting in Home, Downloads or Desktop.",
        "目标已变化或确认已过期，请重新提交。":"The target changed or approval expired. Submit again.",
        "找不到可访问的本地普通目录，不能打开文件、链接或软件包。":"Choose an existing local folder. Files, links and packages are unsupported.",
        "没有设置可用的默认应用。":"No default app is available.",
        "未找到可直接打开的应用，请核对安装位置或应用全名。":"App unavailable. Check the full name and installation folder.",
        "候选过多，请输入更完整的应用名称。":"Too many matches. Enter a more specific app name.",
        "每次只能滚动 1 至 8 行。":"Scroll 1 to 8 lines per action.",
        "请输入单行短文本，限 20 个 UTF-16 单位，不含控制符。":"Use one line of up to 20 UTF-16 units without control characters.",
        "窗口身份或位置已变，请刷新窗口列表。":"The window changed or moved. Refresh the list.",
        "目标被遮挡或同应用的其他窗口在前，请整理窗口后重试。":"Uncover the target window and bring it to the front.",
        "目标窗口已隐藏或关闭，请重新选择。":"Window hidden or closed. Select another window.",
        "窗口比例异常或无法分配图像。":"Unexpected window dimensions or insufficient image memory.",
        "无法读取画面。":"Couldn’t read the image.",
        "画面空白或细节不足，已停止。":"Stopped because the image is blank or lacks detail.",
        "落点在画面外或补白区。":"Choose a point inside the window, clear of the padding.",
        "落点靠近窗口边缘或系统窗口按钮，已停止。":"Stopped near the window edge or system controls.",
        "请先允许屏幕录制，授权后可能需重新启动。":"Allow Screen Recording first. You may need to restart the app.",
        "目标应用已变化，请刷新并重新选择。":"Target app changed. Refresh and select it again.",
        "请先让所选窗口位于最前方。":"Bring the selected window to the front first.",
        "请让窗口完整显示在同一块屏幕内。":"Move the entire window onto one display.",
        "无法验证窗口遮挡。":"Couldn’t verify window visibility.",
        "无法确认窗口几何信息。":"Couldn’t verify the window bounds.",
        "窗口已变化，请刷新并重新选择。":"Window changed. Refresh and select it again.",
        "截图大小不匹配，已停止。":"Stopped because the frame size changed.",
        "有按键、鼠标按下或安全输入已开启，已停止。":"Stopped because a key or button is down, or Secure Input is on.",
        "窗口或确认已变化，请重新预览。":"Window or approval changed. Preview again.",
        "检测到手动输入，已交还控制。":"Manual input detected. You have control.",
        "请先在同一窗口的普通文本区确认点击，核对插入位置后在 30 秒内输入。":"Confirm a click in a multiline editor, check the caret and type within 30 seconds.",
        "请先为 SkyWiggle 允许辅助功能权限。":"Allow Accessibility for SkyWiggle first.",
        "焦点已变化，已停止。":"Focus changed. Stopped.",
        "无法切换至目标应用。":"Couldn’t activate the target app.",
        "请重新确认操作。":"Confirm the action again.",
        "用户已接管或权限已变化。":"Manual takeover or permissions changed.",
        "已切换到其他应用，已停止。":"Stopped after switching to a different app.",
        "切换窗口超时，请先激活所选窗口。":"Switch timed out. Activate the target window first.",
        "确认已过期或执行权限不可用。":"Approval expired or input access is unavailable.",
        "画面已变化，请重新预览。":"The view changed. Preview again.",
        "无法创建系统输入事件。":"Couldn’t create an input event.",
        "请在普通可编辑文本区内确认点击，只保留一个插入点。":"Click in a multiline editor with one caret and no selection.",
        "窗口、文本区或插入点已变化，请重新确认点击。":"Window, editor or caret changed. Confirm a new click.",
        "点击已发送，无法验证插入点。":"Click sent. Couldn’t verify the text insertion point.",
        "请先确认点击目标文本区。":"Confirm a click in the target editor first.",
        "无法安全核对焦点和插入点，请重新点击受支持的文本区。":"Couldn’t verify focus and caret. Click in a supported editor again.",
        "语音稿已锁定。请修改文字或重新听写，未执行。":"Draft locked. Edit the text or dictate again. No action was sent.",
        "缺少或损坏了听写校验文件，请重新安装应用。":"Missing or damaged dictation data. Reinstall SkyWiggle.",
        "本机不支持所选语言的离线识别，请改用键盘输入。":"Offline recognition is unavailable for this language. Type instead.",
        "需要麦克风权限。请在系统设置的“隐私与安全性”中允许访问麦克风。":"Allow microphone access in System Settings under Privacy & Security.",
        "麦克风输入中断或音频处理失败，请重新听写。":"Audio interrupted. Dictate again.",
        "没有听清，请重新听写。":"Couldn’t hear that. Try again.",
        "听写结果不完整，请重新听写。":"Incomplete transcript. Dictate again.",
        "离线听写需要 macOS 26 或更高版本，请使用键盘输入。":"Offline dictation requires macOS 26 or later. Type instead.",
        "听写超时，请重新听写。":"Dictation timed out. Try again.",
        "请指定单个操作。可试试“打开网页浏览器”、“向下滚动”、“点击「帮助」”或“选点”。":"Try one action. Open browser, Scroll down, Click “Help” or Pick.",
        "指令可能包含否定、改口或敏感操作，已停止。":"Stopped on a possible negative, correction or sensitive action.",
        "点击红圈位置":"Click the red marker",
        "请在预览中点选目标":"Pick a point in the preview",
        "不能在输入预览中更改焦点。":"Focus is locked during a typing preview.",
        "手动调整":"Adjusted by hand",
        "手动选点":"Pick a point",
        "视觉推理失败。":"Vision inference failed.",
        "未找到可靠落点":"No reliable target found",
        "请核对正文插入位置":"Check the caret position",
        "Looped Transformer · 请核对落点":"Looped Transformer · Check the marker",
        "Looped Transformer · 可点图调整位置":"Looped Transformer · Click to adjust",
        "无法启用 Esc 停止键。":"Couldn’t enable Esc to stop.",
        "已切换应用，请重新预览。":"App switched. Preview again.",
        "请核对听写内容，按回车查看操作。":"Review the transcript. Press Return to preview.",
        "已结束听写。需要授权时，请授权后重新点击麦克风。":"Dictation ended. If prompted, allow access and click the mic again.",
        "没有可用的普通窗口。":"No eligible windows found.",
        "先按 ⌘L 选择目标窗口。":"Press ⌘L to choose a target window.",
        "目标窗口已变化，请重新选择。":"Target window changed. Select it again."
    ]
    func translate(_ source: String) -> String {
        guard self == .english else { return source }
        if let result = Self.englishMessages[source] { return result }
        let retry = " 请按回车重新预览。"
        if source.hasSuffix(retry) {
            let reason = String(source.dropLast(retry.count))
            return (Self.englishMessages[reason] ?? reason) + " Press Return to preview again."
        }
        if source.hasPrefix("访达 · ") {
            return "Finder · " + (source == "访达 · 主目录" ? "Home" : String(source.dropFirst("访达 · ".count)))
        }
        if source == "未安装中文离线语音资源。请先在系统中安装，应用不会自动下载。" ||
           source == "未安装英文离线语音资源。请先在系统中安装，应用不会自动下载。" {
            return "Install the \(source.contains("中文") ? "Mandarin" : "English") offline speech assets in macOS or type instead."
        }
        let messages = [
            ("已发送至 ","，未验证结果。","Sent to ",". Check the result."),
            ("已选择 ","。回车可预览。","Selected ",". Press Return to preview."),
            ("已请求打开 ","，请核对结果。","Requested opening ",". Check the result."),
            ("输入「","」","Type “","”"),
            ("向上滚动 "," 行","Scroll up "," lines"),
            ("向下滚动 "," 行","Scroll down "," lines"),
            ("本机文字识别 · 请核对「","」","On-device OCR · Check “","”")
        ]
        for (prefix,suffix,start,end) in messages where source.hasPrefix(prefix) && source.hasSuffix(suffix) {
            let value = String(source.dropFirst(prefix.count).dropLast(suffix.count))
            return start + (prefix == "已请求打开 " && value.hasPrefix("访达 · ") ? translate(value) : value) + end
        }
        return source
    }
}
