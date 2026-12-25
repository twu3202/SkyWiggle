import Foundation
import Combine

@main enum LanguageTests {
    @MainActor static func main() {
        var checks = 0
        func check(_ value: Bool, _ label: String) {
            guard value else { fatalError(label) }
            checks += 1
        }
        check(AppLanguage.speechLocale([]) == "en-US", "default")
        check(AppLanguage.speechLocale(["zh-Hans-CN","en-US"]) == "zh-CN", "Mandarin")
        check(AppLanguage.speechLocale(["en-GB","zh-Hans"]) == "en-US", "English")
        check(AppLanguage.speechLocale(["fr","zh-CN"]) == "zh-CN", "supported choice")
        check(AppLanguage.speechLocale(["fr"]) == "en-US", "fallback")
        let panel = try! String(contentsOfFile:"src/Panel.swift",encoding:.utf8)
        for token in ["NSStatusItem", "NSStatusBar", "Picker(", "LanguageSettings", "settings.language", "private var tools", "UserDefaults"] {
            check(!panel.contains(token), "unexpected configuration UI")
        }
        check(panel.contains("kVK_ANSI_L") && panel.contains("kVK_Escape"), "retain window selection and stop")
        let en = AppLanguage.english
        let zh = AppLanguage.chinese
        check(en.translate("向下滚动 3 行") == "Scroll down 3 lines", "direction")
        check(en.translate("输入「上海」") == "Type “上海”", "user text preserved")
        check(en.translate("已发送至 中文菜单，未验证结果。") == "Sent to 中文菜单. Check the result.", "app title preserved")
        check(en.translate("点击已发送，无法验证插入点。").hasPrefix("Click sent."), "post-click feedback")
        check(en.translate("访达 · 主目录") == "Finder · Home", "folder")
        check(en.translate("访达 · 项目") == "Finder · 项目", "folder name preserved")
        check(en.translate("没有听清，请重新听写。").hasPrefix("Couldn"), "voice warning")
        check(en.translate("无法读取画面。 请按回车重新预览。").hasSuffix("Press Return to preview again."), "retry")
        check(en.translate("permission denied") == "permission denied", "system errors")
        check(zh.translate("输入「上海」") == "输入「上海」", "Chinese original")
        print("PASS \(checks) language checks (no menus or OS preferences changed)")
    }
}
