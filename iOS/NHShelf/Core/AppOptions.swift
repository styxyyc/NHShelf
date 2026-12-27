import Foundation

enum HomeTab: Int, CaseIterable, Codable, Sendable {
    case discover, explore, shelf, downloads, profile

    var title: String {
        switch self {
        case .discover: "发现"
        case .explore: "探索"
        case .shelf: "书架"
        case .downloads: "下载"
        case .profile: "我的"
        }
    }
    var icon: String {
        switch self {
        case .discover: "safari"
        case .explore: "sparkles"
        case .shelf: "books.vertical"
        case .downloads: "arrow.down.circle"
        case .profile: "person.crop.circle"
        }
    }
}

enum NavigationDock: String, CaseIterable, Codable, Sendable {
    case system = "系统", left = "左侧", right = "右侧"
}

enum CoverLayout: String, CaseIterable, Codable, Sendable {
    case standard = "标准", large = "大封面", compact = "紧凑", list = "列表"
    var symbol: String {
        switch self {
        case .standard: "square.grid.3x3"
        case .large: "square.grid.2x2"
        case .compact: "rectangle.grid.3x2"
        case .list: "list.bullet"
        }
    }
    func width(wide: Bool) -> Double {
        switch self {
        case .large: wide ? 206 : 146
        case .compact: wide ? 122 : 76
        default: wide ? 158 : 102
        }
    }
}

enum ThemeColor: String, CaseIterable, Codable, Sendable {
    case coral = "莓红", ocean = "海蓝", fern = "青绿", iris = "鸢紫", amber = "琥珀"
}

enum ShelfSort: String, CaseIterable, Codable, Sendable {
    case recent = "最近", title = "标题", pages = "页数", progress = "进度"
}

/// Device preferences never include credentials, bookmarks, search terms or
/// other account data. Each test run uses its own UserDefaults suite.
struct AppOptions: Codable, Equatable, Sendable {
    var appearance = "跟随系统"
    var accent = ThemeColor.coral
    var startup: HomeTab?
    var collapseNavigation = true
    var dock = NavigationDock.system
    var haptics = true
    static let hapticRange = 0.05...2.0
    var hapticStrength = 0.7
    var actionHints = true
    @MutedFeedback var mutedFeedback: Set<FeedbackEvent> = []
    var pullToExit = true
    var twoFingerExit = false
    var toolbarSwipe = true
    var showNextBook = true
    var continueReading = true
    var useLastPage: Bool?
    var dimFinished: Bool?
    var layout = CoverLayout.standard
    var showMetadata = true
    var showLanguage = true
    var showHeart = true
    var showProgress = true
    var twoLineTitles = true
    var coverOpensReader = false
    // Leave the key absent for the default, so old portable settings and
    // device preferences decode to the same compact detail view.
    private var expandTags: Bool?
    var expandDetailTags: Bool {
        get { expandTags == true }
        set { expandTags = newValue ? true : nil }
    }
    var shelfSort = ShelfSort.recent
    var keepHistory = true
    var keepSearches = true
    var autoPage = true
    var autoSyncFavorites = true
    var refreshFolders = true
    var preloadExplore = true
    var imageCacheMB = 384
    var showDownloadBadge = true
    private var wirelessOnly: Bool?
    var downloadWiFi: Bool {
        get { wirelessOnly == true }
        set { wirelessOnly = newValue ? true : nil }
    }

    private static let key = "NHshelf.preferences.v1"
    static func load(_ defaults: UserDefaults) -> Self {
        var result = Self()
        if let data = defaults.data(forKey: key),
           let values = try? JSONSerialization.jsonObject(with: data) as? [String: Any],
           let base = try? JSONEncoder().encode(Self()),
           let missing = try? JSONSerialization.jsonObject(with: base) as? [String: Any],
           let merged = try? JSONSerialization.data(withJSONObject: values.merging(missing) { old, _ in old }),
           let saved = try? JSONDecoder().decode(Self.self, from: merged) {
            result = saved
        } else {
            result.appearance = defaults.string(forKey: "appearance") ?? result.appearance
            if defaults.bool(forKey: "largeCovers") { result.layout = .large }
        }
        if !["跟随系统", "浅色", "深色"].contains(result.appearance) { result.appearance = "跟随系统" }
        result.hapticStrength = min(hapticRange.upperBound, max(hapticRange.lowerBound, result.hapticStrength))
        if ![64, 128, 256, 384, 512, 1024, 2048].contains(result.imageCacheMB) { result.imageCacheMB = 384 }
        return result
    }

    func save(_ defaults: UserDefaults) {
        if let data = try? JSONEncoder().encode(self) { defaults.set(data, forKey: Self.key) }
    }
}
