import Foundation

enum FeedbackEvent: String, Codable, CaseIterable, Sendable {
    case hold = "长按预览", page = "翻页", jump = "跳页", heart = "收藏", download = "加入下载"
    case bookmark = "书签", navigate = "切换栏目"

    var symbol: String {
        switch self {
        case .hold: "hand.tap"
        case .page: "book"
        case .jump: "arrow.turn.down.right"
        case .heart: "heart"
        case .download: "arrow.down.circle"
        case .bookmark: "bookmark"
        case .navigate: "rectangle.split.3x1"
        }
    }

    struct Pulse: Equatable, Sendable {
        var intensity: Float
        var sharpness: Float
        var time: TimeInterval = 0
    }

    func pulses(options: AppOptions) -> [Pulse] {
        guard options.haptics, !options.mutedFeedback.contains(self) else { return [] }
        let strength = Float(options.hapticStrength)
        func pulse(_ gain: Float, _ sharpness: Float, _ time: TimeInterval = 0) -> Pulse {
            Pulse(intensity: min(1, max(0, gain * strength)), sharpness: sharpness, time: time)
        }
        switch self {
        case .hold: return [pulse(0.78, 0.25)]
        case .page: return [pulse(0.43, 0.70)]
        case .jump: return [pulse(0.65, 0.48)]
        case .heart: return [pulse(1, 0.32), pulse(0.60, 0.25, 0.095)]
        case .download: return [pulse(0.48, 0.9), pulse(0.82, 0.42, 0.065)]
        case .bookmark: return [pulse(0.7, 0.95)]
        case .navigate: return [pulse(0.4, 0.45)]
        }
    }
}

/// The original setting was a single string in a set, both in UserDefaults
/// and in portable backups. Preserve a disabled preference through either path.
@propertyWrapper
struct MutedFeedback: Codable, Equatable, Sendable {
    var wrappedValue: Set<FeedbackEvent>
    init(wrappedValue: Set<FeedbackEvent>) { self.wrappedValue = wrappedValue }
    init(from decoder: Decoder) throws {
        let keys = try Set<String>(from: decoder)
        wrappedValue = Set(keys.compactMap(FeedbackEvent.init(rawValue:)))
        if keys.contains("翻页与跳页") { wrappedValue.formUnion([.page, .jump]) }
    }
    func encode(to encoder: Encoder) throws { try wrappedValue.encode(to: encoder) }
}
