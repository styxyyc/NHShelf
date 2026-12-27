// Shared by the app and the offline Core Graphics exporter.
enum IconStyle: String, CaseIterable, Sendable {
    case classic = "经典", n = "书脊 N", turn = "翻阅", stack = "叠册", single = "精装"
    var key: String {
        switch self {
        case .classic: "Classic"
        case .n: "Spine"
        case .turn: "Turn"
        case .stack: "Stack"
        case .single: "Bound"
        }
    }
}

struct ApplicationIcon: Hashable, CaseIterable, Sendable {
    var style: IconStyle

    static let original = Self(style: .classic)
    static let allCases = IconStyle.allCases.map(Self.init(style:))

    var title: String { style.rawValue + " · 珊瑚红" }
    var rawValue: String { style == .classic ? "AppIcon" : style.key + "Coral" }
    var alternateName: String? { self == .original ? nil : rawValue }
    static func resolve(_ name: String?) -> Self {
        allCases.first { $0.alternateName == name } ?? .original
    }
}
