import Foundation

// English UI only. Choose the next speech language from system preferences,
// without storing settings or switching languages during a turn.
enum AppLanguage {
    case english, chinese
    var rawValue: String { self == .english ? "en" : "zh-Hans" }
    func text(_ english: String, _ chinese: String) -> String {
        self == .english ? english : chinese
    }
    static func speechLocale(_ languages: [String]) -> String {
        for code in languages {
            switch Locale(identifier: code).language.languageCode?.identifier {
            case "zh": return "zh-CN"
            case "en": return "en-US"
            default: break
            }
        }
        return "en-US"
    }
}
