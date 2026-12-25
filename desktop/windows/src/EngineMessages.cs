using System;
using System.Text.RegularExpressions;

namespace Wiggle {
// Translate complete engine messages at the display boundary. Never pass a
// command, path, app name or window title by itself through this method.
internal static class EngineMessages {
    static string Count(string digits,string unit){
        return digits+" "+unit+(digits=="1"?"":"s");
    }

    // Match the entire template, preserving the embedded value verbatim.
    static string Value(string text,string prefix,string suffix=""){
        if(text.Length<=prefix.Length+suffix.Length ||
           !text.StartsWith(prefix,StringComparison.Ordinal) ||
           !text.EndsWith(suffix,StringComparison.Ordinal))return null;
        return text.Substring(prefix.Length,text.Length-prefix.Length-suffix.Length);
    }

    public static string English(string text){
        if(String.IsNullOrEmpty(text))return text;
        switch(text){
        // FastSpeech.cs
        case "识别器未及时读取，已停止。":return "Stopped because the speech recognizer fell behind.";
        case "听到取消或否定，已停止。":return "Stopped after hearing a cancellation or a negative command.";
        case "语音引擎启动超时。":return "The speech engine took too long to start.";

        // Core.cs
        case "目标已关闭、最小化或不可操作。请重新选择。":return "The target window closed, was minimized or is unavailable. Select it again.";
        case "无法读取窗口位置。":return "Could not read the window position.";
        case "请把窗口完整移入屏幕，并适当调整大小。":return "Move the entire window onto the screen and resize it as needed.";
        case "窗口层次变化，请重试。":return "The window order changed. Try again.";
        case "无法验证窗口遮挡。":return "Could not check whether another window covers the target.";
        case "窗口被遮挡。请先移开悬浮窗或通知。":return "Another window covers the target. Move any overlays or notifications out of the way.";
        case "无法检测接管。":return "Could not detect manual control.";
        case "落点被遮挡或已超出目标窗口。":return "The target point is covered or outside the target window.";
        case "应用没有响应或权限不同，已停止。":return "Stopped because the app did not respond or has different permissions.";
        case "控件已经变化。":return "The control changed.";
        case "按下后控件已关闭，结果未知。":return "The control closed after the mouse button went down. The result is unknown.";
        case "落点不在选定窗口。":return "The point is outside the selected window.";
        case "系统未接收完整的鼠标输入，请检查目标窗口。":return "Windows did not receive all mouse input. Check the target window.";
        case "不支持的画面尺寸。":return "Unsupported image size.";
        case "画面为空白或不可读取，未发送输入。":return "The image is blank or unreadable. No input was sent.";
        case "落点在补白区，已停止。":return "Stopped because the point falls in the image padding.";
        case "目标已变化，停止滚动。":return "The target changed. Scrolling stopped.";
        case "识别到否定或停止，未执行。":return "Detected a negative command or a stop request. No action was taken.";
        case "每次最多 4 步。":return "Use up to 4 steps at a time.";
        case "多步只支持滚动。点击需单独预览确认。":return "Only scrolling supports multiple steps. Preview and confirm each click separately.";
        case "编号应在 1 至 49 之间。":return "Choose a number from 1 to 49.";
        case "没有匹配指令。试试「向下滚动」「点击6键」「点击文字设置」或「点击编号3」。":return "No matching command. Try “scroll down”, “click 6”, “click \"Settings\"” or “click #3”.";
        case "视觉模型不可用。":return "The vision model is unavailable.";
        case "无法定位区域。":return "Could not locate the region.";
        case "系统未提供离线文字识别。":return "Offline text recognition is unavailable on this device.";
        case "画面上有多个同名目标，请改用编号。":return "Several targets have the same label. Choose one by number.";
        case "不同尺度找到多个落点，改用编号。":return "Different image scales gave different points. Choose a target by number.";
        case "可能为较长文字的一部分或有多个候选，改用编号。":return "The text may be part of a longer label or match multiple targets. Choose a target by number.";
        case "找不到唯一的文字目标。可改用「读取编号」。":return "Could not identify a single text target. Try selecting it by number.";
        case "请先读取目标窗口的编号。":return "Show the numbers for the target window first.";
        case "编号位置已经变化，请重新读取。":return "The numbered target moved. Refresh the numbers.";
        case "模型运行失败。":return "The model failed to run.";
        case "无法确认数字按键，请手动选点。":return "Could not verify a digit key. Run “scan” and select a point manually.";
        case "模型没有确认目标或方向，已停止。":return "Stopped because the model could not verify the target or direction.";

        // LiveRun.cs
        case "回读时窗口已变，已停止。":return "Stopped because the window changed while checking the result.";
        case "预览过期或画面已变，请重新预览。":return "The preview expired or the screen changed. Preview again.";
        case "动作与预览不匹配。":return "The action does not match the preview.";
        case "预览过期、画面或落点已变化，请重新预览。":return "The preview expired or the image or target point changed. Preview again.";
        case "请先激活控制面板或已选窗口。":return "Activate the control panel or the selected window first.";
        case "检测到手动输入，已接管。":return "Manual input detected. You have control.";
        case "焦点已改变，已交还控制。":return "Focus changed. You have control.";
        case "窗口移动或大小改变，已停止。":return "Stopped because the window moved or changed size.";
        case "无法激活目标。请先点目标窗口，或退出管理员模式。":return "Could not activate the target. Click its window first or exit administrator mode.";
        case "目标焦点已改变。":return "The target lost focus.";
        case "未就绪。":return "Not ready.";
        case "系统鼠标一次仅允许一步。":return "The system mouse supports one step at a time.";
        case "目标窗口不匹配。":return "The target window does not match.";
        case "目标位于边缘，已停止。":return "Stopped because the target is at the edge of the window.";
        case "点击位置已变化，请重试。":return "The click location changed. Try again.";

        // Voice.cs
        case "本机缺少普通话离线识别器，请改用文字。":return "Offline Mandarin recognition is unavailable on this device. Type your command instead.";
        case "未听清或听到取消，未执行。":return "Speech was unclear or a cancellation was detected. No action was taken.";
        case "语音置信度不足，未执行。":return "Speech recognition confidence was too low. No action was taken.";
        case "有否定或停止的可能，未执行。":return "You may have given a negative command or asked to stop. No action was taken.";
        case "两个识别结果过于接近，未执行。":return "Two possible interpretations were too close to call. No action was taken.";
        case "每次只听一句。":return "Speak one command at a time.";
        case "监听已超时，未执行。":return "Listening timed out. No action was taken.";

        // Pipeline.cs
        case "画面来源已改变。":return "The image source changed.";
        case "等待有效画面或推理超时。":return "Timed out waiting for a usable image or model result.";
        case "候选已撤回。":return "The proposed action was withdrawn.";
        case "画面或意图已改变，请重新预览。":return "The image or intended action changed. Preview again.";
        case "提交前画面已变化或过期，已取消。":return "Canceled because the image changed or expired before submission.";

        // Ground.cs
        case "发现多个可能的操作按钮。":return "Several buttons could match this action.";
        case "标签长度无效。":return "Invalid label length.";
        case "没有找到唯一可见标签。":return "Could not find a single visible match for the label.";

        // Plan.cs
        case "窗口名为空。":return "The window name is empty.";
        case "内容为空、过长或有控制字符。":return "The text is empty, too long or contains control characters.";
        case "请限定目标窗口。":return "Specify the target windows.";
        case "输入一条简短目标。":return "Enter a short goal.";
        case "检测到否定、接管或敏感操作。":return "Detected a negative command, a request to take control or a sensitive action.";
        case "窗口名或文字引号不完整。":return "Check the quotation marks around the window name or text.";
        case "请用《窗口名》指明目标。":return "Identify the target using 《window name》.";
        case "暂不支持这个目标。":return "This goal is not supported yet.";
        case "请用「文字」指定内容或标签。":return "Put the text or label in quotes, like “text”.";
        case "一句中多个值不明确，请分句。":return "Several values in one clause are ambiguous. Split them into separate clauses.";
        case "同一窗口有重复目标，已停止。":return "Stopped because the same goal appears twice for one window.";
        case "本次支持 1 至 6 个清晰目标。":return "Specify 1 to 6 distinct goals.";
        case "切换未生效。":return "The window did not switch.";
        case "窗口变化，已停止。":return "Stopped because the window changed.";
        case "操作未确认，不会重发。":return "Could not confirm the action. It will not be sent again.";
        case "没有看到面板展开。":return "The panel did not appear to expand.";
        case "输入后未看到变化。":return "No visible change after typing.";
        case "点击后未看到变化。":return "No visible change after clicking.";
        case "超出动作上限。":return "Action limit exceeded.";
        case "没有新画面。":return "No new image is available.";
        case "已输入，未确认唯一的计数按钮。":return "Text entered. Could not identify a single count button.";
        case "未找到可用的输入区。":return "No usable input field was found.";
        case "选项状态不清。":return "Could not determine the option state.";
        case "未找到目标旁的复选框。":return "No checkbox was found next to the target.";
        case "没有可确认的复选框或设置入口。":return "Could not identify a checkbox or a way to open settings.";

        // Gpu.cs
        case "Qwen 离线校对没有就绪，请关闭其他实例后重启。未发送输入。":return "Offline Qwen verification is not ready. Close other instances and restart. No input was sent.";

        // Concurrent.cs
        case "检测到续说、撤销或校对变化，已停止。":return "Stopped because you continued speaking, withdrew the command or the verification result changed.";
        case "听写过长，请分句。":return "Dictation is too long. Split it into shorter phrases.";
        case "没有检测到人声。":return "No speech detected.";

        // Capture.cs
        case "采集窗口已移动或大小已改变。":return "The captured window moved or changed size.";
        case "不支持的采集缓冲区。":return "Unsupported capture buffer.";
        case "窗口画面为空白或不可读取。":return "The window image is blank or unreadable.";

        // LiveVideo.cs
        case "上一轮采集还在关闭。持续出现时请退出并重新打开。":return "The previous capture is still closing. Restart the app if this continues.";
        case "视频时钟无效。":return "Invalid video clock.";
        case "视频源中断，已停止。":return "Stopped because the video source was interrupted.";
        case "采集尚未停止，已取消鼠标操作。":return "Capture is still running. Mouse input was canceled.";

        // Clauses.cs
        case "分句包含取消、停止或纠正，已停止后续步骤。":return "A clause included a cancellation, stop request or correction. Canceled the remaining steps.";
        case "首句识别已改变，已停止后续步骤。":return "The interpretation of the first clause changed. Canceled the remaining steps.";
        case "滚动方向有冲突，已停止后续步骤。":return "The scroll directions conflict. Canceled the remaining steps.";
        case "语音识别已中止。":return "Speech recognition stopped.";
        case "未听清，已停止后续步骤。":return "Speech was unclear. Canceled the remaining steps.";
        case "口令不完整或包含纠正，已停止后续步骤。":return "The command was incomplete or included a correction. Canceled the remaining steps.";
        case "可能有取消或否定，已停止后续步骤。":return "Possible cancellation or negative command detected. Canceled the remaining steps.";
        case "识别结果有歧义，已停止后续步骤。":return "Speech recognition was ambiguous. Canceled the remaining steps.";
        case "终稿首步已改变或缺少后句，已停止后续步骤。":return "The final transcript changed the first step or omitted a later clause. Canceled the remaining steps.";
        case "语音被拒绝，已停止后续步骤。":return "The recognizer rejected the speech. Canceled the remaining steps.";
        case "分句监听超时，已停止后续步骤。":return "Listening for the next clause timed out. Canceled the remaining steps.";
        case "分句识别启动超时。":return "The recognizer took too long to start listening for clauses.";

        // DesktopActions.cs
        case "窗口标题已改变或无法核实，请刷新后重新授权。":return "The window title changed or could not be verified. Refresh the list and authorize the window again.";
        case "只支持已选的顶层窗口。":return "Only selected top-level windows are supported.";
        case "控制面板身份不符。":return "The control panel identity does not match.";
        case "请先选择允许的窗口。":return "Select the windows you want to authorize first.";
        case "窗口授权无效。":return "Invalid window authorization.";
        case "不能重复授权同一窗口。":return "The same window cannot be authorized twice.";
        case "请保持控制面板或已选窗口在前台。":return "Keep the control panel or a selected window in the foreground.";
        case "请先切换到已授权窗口。":return "Switch to an authorized window first.";
        case "检测到手动输入，已停止。":return "Stopped because manual input was detected.";
        case "已选窗口身份、位置或大小改变。":return "The selected window changed identity, position or size.";
        case "前台窗口已改变。":return "The foreground window changed.";
        case "窗口正在操作菜单、捕获鼠标或切换焦点。":return "The window is using a menu, capturing the mouse or switching focus.";
        case "本轮已停止。":return "This run has stopped.";
        case "输入焦点已改变。":return "Input focus changed.";
        case "每轮最多 12 步。":return "Use up to 12 steps per run.";
        case "窗口未获授权。":return "This window is not authorized.";
        case "系统拒绝切换前台，请手动选择窗口后重试。":return "Windows blocked the switch. Select the window manually and try again.";
        case "切换期间焦点改变或超时。":return "Focus changed or the window switch timed out.";
        case "画面尺寸或格式已改变。":return "The image size or format changed.";
        case "操作前画面已变化，请重新预览。":return "The image changed before the action. Preview again.";
        case "窗口内容空白或无法读取。":return "The window content is blank or unreadable.";
        case "应用拒绝消息、没有响应或权限不同，已停止。":return "Stopped because the app rejected the message, did not respond or has different permissions.";
        case "无法确认控件类型。":return "Could not verify the control type.";
        case "目标控件已改变或不属于活动窗口。":return "The target control changed or does not belong to the active window.";
        case "只支持可见的子控件。":return "Only visible child controls are supported.";
        case "仅支持客户区顶部的 WinForms 菜单条，不会用普通按钮代替。":return "Only a WinForms menu bar at the top of the client area is supported. Regular buttons cannot substitute for it.";
        case "密码框、只读或受限文本框不支持输入。":return "Cannot type in password, read-only or restricted fields.";
        case "仅支持原生按钮或文本框。":return "Only native buttons and text fields are supported.";
        case "落点已变化或不在子控件客户区。":return "The point moved or falls outside the child control's client area.";
        case "按下后输入焦点意外改变。":return "Input focus changed unexpectedly after the mouse button went down.";
        case "按下后控件改变。":return "The control changed after the mouse button went down.";
        case "松开前控件改变。":return "The control changed before the mouse button was released.";
        case "请使用当前窗口最新采集的图片。":return "Use the latest image of the current window.";
        case "落点越界或靠近窗口边缘。":return "The point is outside the window or too close to the edge.";
        case "落点与已授权的控件类型不符。":return "The control at this point does not match the authorized type.";
        case "不支持该按钮类型或选项状态。":return "Unsupported button type or option state.";
        case "按钮状态或位置已改变。":return "The button state or position changed.";
        case "点击后焦点意外改变。":return "Focus changed unexpectedly after the click.";
        case "点击未使目标文本框获得焦点。":return "The click did not give focus to the target text field.";
        case "检测到选区或无法验证插入点。":return "Text is selected or the insertion point could not be verified.";
        case "语音输入仅允许一次授权和一个窗口。":return "Voice input allows one authorization for one window.";
        case "请先让测试窗口的原生输入框获得焦点。":return "Focus the native text field in the test window first.";
        case "无法核实目标控件。":return "Could not verify the target control.";
        case "测试窗口只能有一个输入框。":return "The test window must have exactly one text field.";
        case "只允许空白且不自动转换大小写的原生 EDIT。":return "Use an empty native EDIT control with automatic case conversion off.";
        case "无法核实输入框边界。":return "Could not verify the text field boundaries.";
        case "输入框未完整显示。":return "The text field is only partly visible.";
        case "输入框发生变化。":return "The text field changed.";
        case "本轮已经授权。":return "This run is already authorized.";
        case "需要新的单次授权和画面。":return "A new one-time authorization and a fresh image are required.";
        case "仅允许 1 至 32 字的短文本。":return "Enter 1 to 32 characters.";
        case "仅支持汉字、英文字母、数字和空格。":return "Use only Chinese characters, English letters, digits and spaces.";
        case "输入位置越界。":return "The input point is out of bounds.";
        case "视觉位置与当前焦点不一致。":return "The point in the image does not match the focused field.";
        case "只支持 1 至 128 字的单行短文本。":return "Enter a single line of 1 to 128 characters.";
        case "不支持控制符、换行、组合代理项或不可见格式指令。":return "Control characters, line breaks, UTF-16 surrogates and invisible formatting are unsupported.";
        case "请先点击目标文本框，避免写入其他控件。":return "Click the target text field first to avoid typing in another control.";
        case "请先让已授权文本框获得焦点。":return "Focus the authorized text field first.";
        case "只支持原生 Unicode Edit 或 RichEdit 文本框。":return "Only native Unicode Edit and RichEdit text fields are supported.";
        case "语音输入前文本框已变化。":return "The text field changed before voice input.";
        case "文本过长或文本框容量不足。":return "The text is too long or exceeds the field's capacity.";
        case "文本框、内容、插入点改变或输入超时。":return "The field, text or insertion point changed, or typing timed out.";
        case "字符发送前输入目标已变化。":return "The input target changed before the character was sent.";
        case "无法确认字符输入，已停止。":return "Stopped because character input could not be verified.";
        case "窗口层次变化，无法核实菜单。":return "The window order changed. Could not verify the menu.";
        case "只允许客户区菜单，系统菜单和窗口边框不可操作。":return "Only menus in the client area are allowed. System menus and window borders are off limits.";
        case "请先关闭已有弹出窗口。":return "Close any open pop-up windows first.";
        case "菜单位置或状态已改变。":return "The menu position or state changed.";
        case "已发送一次菜单点击，未确认弹出窗口。请核对，不会重试。":return "Sent one menu click. Could not confirm a pop-up. Check the result. The click will not be repeated.";

        // LocalDictation.cs
        case "正在关闭上一次听写。":return "The previous dictation session is still closing.";
        case "无法加载离线中文模型，请检查安装包或用键盘输入。":return "Could not load the offline Chinese model. Check the installation package or type your command.";
        case "校对模型尚未就绪，不会发送输入。":return "The verification model is not ready. No input will be sent.";
        case "控制权已切换，不开始监听。":return "Control changed hands. Listening did not start.";
        case "声音积压，练习已停止。":return "Practice stopped because of an audio backlog.";
        case "疑似否定、取消或语音积压，已停止。":return "Stopped because of a possible negative command, cancellation or audio backlog.";
        case "听写存在改口或未通过校对，未执行。":return "The dictation contained a correction or failed verification. No action was taken.";
        case "语音队列有积压或数据不完整。":return "Audio is backed up or incomplete.";
        case "未收到有效校对结果，未执行。":return "No valid verification result was received. No action was taken.";
        case "没听清，请重试。":return "Could not hear you clearly. Try again.";
        case "录音中断，已试写，请核对练习框。":return "Recording stopped after a test write. Check the practice field.";
        case "听写超时，未执行。":return "Dictation timed out. No action was taken.";
        case "录音中断，已丢弃草稿。":return "Recording was interrupted. The draft was discarded.";

        // AuthorizedUI.cs
        case "检测到风险、否定或改口，已停止。":return "Stopped after detecting a risky action, negative command or correction.";
        case "指令含有否定或歧义，已停止。":return "Stopped because the command was negative or ambiguous.";
        case "只支持“输入”加 1 至 32 字单行纯文字。":return "Say “输入” followed by a single line of 1 to 32 plain text characters.";
        case "请仅说一个明确的输入目标。":return "Say just one clear typing goal.";
        case "不支持此目标。":return "This goal is unsupported.";
        case "首稿与校对都需要以“完毕”收尾。":return "Both the draft and the verified transcript must end with “完毕”.";
        case "离屏练习纸定位失败。":return "Could not locate the off-screen practice pad.";
        case "没有定位到可用的输入框。":return "Could not locate a usable text field.";
        case "检测到手动操作或前台变化，已停止。":return "Stopped because manual input or a foreground window change was detected.";
        case "检测到否定或校对失败，已停止。":return "Stopped because a negative command was detected or verification failed.";
        case "可能还会续说或需要撤回，已取消自动输入。可改用语音填入核对草稿。":return "You may still be speaking or withdrawing the command. Automatic typing was canceled. Review the draft using dictation.";
        case "这次停顿可能还会续说，未写入。请用语音填入核对。":return "You may still be speaking. Nothing was typed. Review the draft using dictation.";
        case "校对时仍有否定或歧义，已停止。":return "Stopped because verification still showed a negative or ambiguous command.";
        case "未通过语音判停和校对。":return "The end-of-speech and verification checks did not pass.";
        case "校对不属于本轮。":return "The verification result belongs to another run.";
        case "未取得有效校对。":return "Could not obtain a valid verification result.";
        case "没有同一轮的有效校对。":return "No valid verification result for this run.";
        case "校对修改了内容且语义未完整，已停止。":return "Stopped because verification changed the text and the meaning was incomplete.";
        case "本次首稿已过期。":return "The initial draft expired.";
        case "请先选择可丢弃的测试窗口。":return "Select a disposable test window first.";
        case "已取消。":return "Canceled.";

        // AppCatalog.cs
        case "没有找到可直接启动的默认应用，请在 Windows 中设置默认应用，或输入应用全名。":return "No default app could be launched directly. Set a default in Windows or enter the full app name.";
        case "Windows 应用目录不可用，请稍后重试。":return "The Windows app list is unavailable. Try again later.";
        case "Windows 应用目录为空，未启动。":return "The Windows app list is empty. No app was launched.";
        case "应用列表已变化，请重新提交。":return "The app list changed. Submit again.";
        case "默认应用已变化，请重新提交。":return "The default app changed. Submit again.";
        case "需要登录桌面才能打开应用。":return "Sign in to the Windows desktop to open apps.";
        case "系统没有接受应用启动请求。":return "Windows did not accept the launch request.";

        // FolderNavigation.cs
        case "请指定完整的本地文件夹路径。":return "Enter a full local folder path.";
        case "请指定存在的本地固定磁盘。":return "Choose an existing local fixed drive.";
        case "文件夹名称无效。":return "Invalid folder name.";
        case "目录不存在、不可访问或是链接。请核对路径。":return "The folder is missing, inaccessible or a link. Check the path.";
        case "请补充盘符，例如「打开 D 盘里的资料文件夹」。":return "Include the drive letter, as in “open D:\\Docs”.";
        case "无法直接打开链接或受限目录。":return "Cannot directly open links or restricted folders.";
        case "目标是文件，只支持打开目录。":return "The target is a file. Only folders can be opened.";
        case "目录确认已过期，请重新提交。":return "Folder confirmation expired. Submit again.";
        case "请在登录后的 Windows 桌面使用。":return "Sign in to the Windows desktop first.";

        // BarChecks.cs
        case "模拟不可用":return "Simulation unavailable.";

        // ActionPoint.Method
        case "视觉编号":return "Numbered target";
        case "滚动直达":return "Direct scroll";
        case "系统离线文字定位":return "Windows offline OCR";
        case "手动修正":return "Manual adjustment";

        case "已请求打开文件资源管理器。":return "Asked Windows to open File Explorer.";
        }

        string name=Value(text,"已打开 ");
        if(name!=null)return "Opened "+name;
        name=Value(text,"已请求打开 ","，未能确认窗口。请查看任务栏。");
        if(name!=null)return "Asked Windows to open “"+name+"”. Could not verify the window. Check the taskbar.";
        name=Value(text,"已请求打开 ","，未能确认窗口，请查看资源管理器。");
        if(name!=null)return "Asked Windows to open “"+name+"”. Could not verify the window. Check File Explorer.";
        name=Value(text,"找不到文件夹「","」，请核对名称和盘符。");
        if(name!=null)return "Folder “"+name+"” was not found. Check the name and drive letter.";
        name=Value(text,"找不到已授权的窗口：");
        if(name!=null)return "No authorized window matches “"+name+"”.";
        name=Value(text,"窗口名不唯一：");
        if(name!=null)return "Multiple windows match “"+name+"”.";
        string status=Value(text,"未通过语音判停和校对。GPU 状态 ");
        if(status!=null)return "The end-of-speech and verification checks did not pass. GPU status "+status;

        // Turn.Receipt and DesktopActions.Receipt count dispatches. Neither
        // receipt confirms the effect of a dispatch in the target app.
        const string partial=" The last step may be incomplete. Check the result first.";
        Match turn=Regex.Match(text,@"\A(?:尚无完整派发。|已派发 ([0-9]+) 步。)(末步可能已部分执行，请先核对。)?\z");
        if(turn.Success){
            string sent=turn.Groups[1].Success?"Dispatched "+Count(turn.Groups[1].Value,"step")+".":"No step was fully dispatched.";
            return sent+(turn.Groups[2].Success?partial:"");
        }
        Match desktop=Regex.Match(text,@"\A已派发 ([0-9]+) 步，含 ([0-9]+) 个字符。(末步可能部分完成，请先核对。|请以目标应用显示为准。)\z");
        if(desktop.Success){
            return "Dispatched "+Count(desktop.Groups[1].Value,"step")+", including "+Count(desktop.Groups[2].Value,"character")+"."+
                (desktop.Groups[3].Value=="请以目标应用显示为准。"?" Check the result in the target app.":partial);
        }
        return text;
    }
}
}
