import Foundation

enum ChineseScript: String, Codable, Sendable {
    case simplified, traditional

    // Only explicit edition labels count. Ordinary Chinese or Japanese
    // characters, a translation credit, and the user's locale are not evidence.
    private static let traditionalMarker = try? NSRegularExpression(
        pattern: #"繁中|繁[體体](?:中文|版|漢化|汉化)|中文繁[體体]|正體中文|\b(?:traditional[\s_-]+chinese|chinese[\s_(-]+traditional|zh[-_](?:hant|tw|hk|mo))\b|[\[【(（]\s*(?:cht|繁[體体]?)\s*[\]】)）]"#,
        options: .caseInsensitive)
    private static let simplifiedMarker = try? NSRegularExpression(
        pattern: #"[简簡]中|[简簡][体體](?:中文|版|汉化|漢化)|中文[简簡][体體]|\b(?:simplified[\s_-]+chinese|chinese[\s_(-]+simplified|zh[-_](?:hans|cn|sg))\b|[\[【(（]\s*(?:chs|[简簡][体體]?)\s*[\]】)）]"#,
        options: .caseInsensitive)

    static func marked(in text: String?) -> Self? {
        guard let text, !text.isEmpty else { return nil }
        let range = NSRange(text.startIndex..., in: text)
        let traditional = traditionalMarker?.firstMatch(in: text, range: range) != nil
        let simplified = simplifiedMarker?.firstMatch(in: text, range: range) != nil
        guard traditional != simplified else { return nil }
        return traditional ? .traditional : .simplified
    }
}

/// The canonical name stays stable for language filters and recommendation
/// matching. The regional image and spoken label are presentation details.
struct LanguageMark: Hashable, Sendable {
    let name: String
    let region: String?
    let script: ChineseScript?
    var label: String {
        switch script {
        case .traditional: "繁体中文"
        case .simplified: "简体中文"
        case nil: name
        }
    }

    private init(_ name: String, _ region: String? = nil, script: ChineseScript? = nil) {
        self.name = name
        self.region = region
        self.script = script
    }

    static func chinese(_ script: ChineseScript?) -> Self {
        Self("中文", script == .traditional ? "tw" : "cn", script: script)
    }

    static func resolve(_ raw: String) -> Self {
        let key = (raw.components(separatedBy: " | ").first ?? raw)
            .trimmingCharacters(in: .whitespacesAndNewlines).lowercased().replacingOccurrences(of: "_", with: "-")
        if key.hasPrefix("zh-hant-") || key.hasPrefix("zh-tw-") { return .chinese(.traditional) }
        if key.hasPrefix("zh-hans-") || key.hasPrefix("zh-cn-") { return .chinese(.simplified) }
        switch key {
        case "chinese", "zh", "zho", "chi", "中文": return .chinese(nil)
        case "zh-cn", "zh-sg", "zh-hans", "zh-chs", "chs", "简中", "简体", "簡體", "简体中文", "簡體中文",
             "simplified chinese", "chinese (simplified)", "chinese simplified": return .chinese(.simplified)
        case "zh-tw", "zh-hk", "zh-mo", "zh-hant", "zh-cht", "cht", "繁中", "繁体", "繁體", "繁体中文", "繁體中文",
             "正體中文", "traditional chinese", "chinese (traditional)", "chinese traditional": return .chinese(.traditional)
        case "english", "en", "eng", "en-gb", "英文": return Self("英文", "gb")
        case "en-us": return Self("英文", "us")
        case "japanese", "jp", "ja", "ja-jp", "jpn", "日文": return Self("日文", "jp")
        case "korean", "ko", "ko-kr", "kor", "韩文": return Self("韩文", "kr")
        case "spanish", "es", "es-es": return Self("西语", "es")
        case "french", "fr", "fr-fr": return Self("法语", "fr")
        case "portuguese", "pt", "pt-pt": return Self("葡语", "pt")
        case "pt-br": return Self("葡语", "br")
        case "german", "de", "de-de": return Self("德语", "de")
        case "russian", "ru", "ru-ru": return Self("俄语", "ru")
        case "thai", "th": return Self("泰语", "th")
        case "italian", "it": return Self("意语", "it")
        case "vietnamese", "vi": return Self("越南语", "vn")
        case "indonesian", "id": return Self("印尼语", "id")
        case "ukrainian", "uk": return Self("乌克兰语", "ua")
        case "hebrew", "he": return Self("希伯来语", "il")
        case "arabic", "ar": return Self("阿拉伯语", "sa")
        case "sanskrit", "sa": return Self("梵文", "in")
        case "khmer", "km": return Self("高棉语", "kh")
        case "romanian", "ro": return Self("罗马尼亚语", "ro")
        case "greek", "el": return Self("希腊语", "gr")
        case "turkish", "tr": return Self("土耳其语", "tr")
        case "czech", "cs": return Self("捷克语", "cz")
        case "textless", "textless narrative": return Self("无字")
        case "translated": return Self("译本")
        default: return Self(raw)
        }
    }
}

extension Tag {
    var languageMark: LanguageMark? { type == "language" ? LanguageMark.resolve(name) : nil }
    var localized: String { languageMark?.name ?? name }
}

extension Card {
    func languageMark(for tag: Tag) -> LanguageMark? {
        guard let mark = tag.languageMark else { return nil }
        if mark.name == "中文", mark.script == nil {
            return .chinese(chineseScript ?? ChineseScript.marked(in: title) ?? ChineseScript.marked(in: original))
        }
        return mark
    }

    var languageMarks: [LanguageMark] {
        languageTags.compactMap { languageMark(for: $0) }.filter { $0.name != "译本" }
    }

    var languageLabels: [String] { languageMarks.map(\.label) }
}
