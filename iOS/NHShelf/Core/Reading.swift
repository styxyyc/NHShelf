import Foundation

enum LayoutMode: String, CaseIterable, Codable, Sendable {
    case automatic = "自动", single = "单页", spread = "双页", continuous = "条漫"
    var symbol: String {
        switch self {
        case .automatic: "rectangle.2.swap"
        case .single: "rectangle.portrait"
        case .spread: "book"
        case .continuous: "scroll"
        }
    }
}

enum ReadingOrder: String, CaseIterable, Codable, Sendable {
    case forward = "从左向右", backward = "从右向左"
}

enum CanvasTone: String, CaseIterable, Codable, Sendable {
    case night = "黑色", paper = "纸白", adaptive = "随封面"
}

enum TapZones: String, CaseIterable, Codable, Sendable {
    case standard = "两侧翻页", narrow = "窄边翻页", disabled = "仅滑动翻页"
    var fraction: Double {
        switch self {
        case .standard: 0.30
        case .narrow: 0.15
        case .disabled: 0
        }
    }
}

struct ReaderSettings: Codable, Hashable, Sendable {
    var mode: LayoutMode = .automatic
    var order: ReadingOrder = .forward
    var background: CanvasTone = .night
    var previews = true
    var hideOnOpen = false
    var keepAwake = false
    var fitWidth = false
    // Optional backing fields let an existing 1.0 shelf and its named presets load unchanged.
    private var zones: TapZones?
    private var counter: Bool?
    private var disableAnimation: Bool?
    private var disableMenu: Bool?
    private var disableProgress: Bool?
    private var shade: Double?
    private var neighbors: Int?
    private var pageDisplay: PageDisplay?
    var display: PageDisplay {
        get { pageDisplay ?? PageDisplay() }
        set { pageDisplay = newValue == PageDisplay() ? nil : newValue }
    }
    private var rest: Int?
    var breakMinutes: Int {
        get { min(180, max(0, rest ?? 0)) }
        set { rest = newValue <= 0 ? nil : min(180,newValue) }
    }
    private var translationOptions: ReaderTranslationOptions?
    var translation: ReaderTranslationOptions {
        get { translationOptions ?? ReaderTranslationOptions() }
        set { translationOptions = newValue == ReaderTranslationOptions() ? nil : newValue }
    }
    var preloadDistance: Int {
        get { min(3, max(0, neighbors ?? 2)) }
        set { neighbors = newValue == 2 ? nil : min(3, max(0, newValue)) }
    }
    var showProgressBar: Bool {
        get { disableProgress != true }
        set { disableProgress = newValue ? nil : true }
    }
    var tapZones: TapZones {
        get { zones ?? .standard }
        set { zones = newValue == .standard ? nil : newValue }
    }
    var showCounter: Bool {
        get { counter == true }
        set { counter = newValue ? true : nil }
    }
    var animateTurns: Bool {
        get { disableAnimation != true }
        set { disableAnimation = newValue ? nil : true }
    }
    var holdForMenu: Bool {
        get { disableMenu != true }
        set { disableMenu = newValue ? nil : true }
    }
    var dimming: Double {
        get { min(0.7, max(0, shade ?? 0)) }
        set { shade = newValue > 0 ? min(0.7, newValue) : nil }
    }

    var navigationOrder: ReadingOrder { mode == .continuous ? .forward : order }

    func usesPairs(width: Double, height: Double) -> Bool {
        mode == .spread || (mode == .automatic && width >= 560 && width > height)
    }
}

struct ReaderProfile: Identifiable, Codable, Hashable, Sendable {
    let id: UUID
    let name: String
    let settings: ReaderSettings

    init?(_ name: String, settings: ReaderSettings, existing: [ReaderProfile]) {
        let normalized = name.trimmingCharacters(in: .whitespacesAndNewlines)
        guard (1...24).contains(normalized.count),
              !existing.contains(where: { $0.name.localizedCaseInsensitiveCompare(normalized) == .orderedSame })
        else { return nil }
        self.id = UUID()
        self.name = normalized
        self.settings = settings
    }
}

/// Pages are one-based throughout the app. A jump to the right half of a spread
/// remains anchored to that page when the device returns to portrait.
struct PagePlan: Equatable, Sendable {
    let groups: [[Int]]
    private let positions: [Int]
    let order: ReadingOrder

    init(pages: [ComicPage], paired: Bool, order: ReadingOrder, groupFrom: Int? = nil) {
        self.order = order
        var groups = [[Int]]()
        var positions = [0]
        var index = 0
        while index < pages.count {
            let page = pages[index]
            let canPair = paired && !page.landscape && (page.number != 1 || groupFrom == 1)
                && index + 1 < pages.count && !pages[index + 1].landscape
                && pages[index + 1].number != groupFrom
            let pair = canPair ? [page.number, pages[index + 1].number] : [page.number]
            positions.append(contentsOf: repeatElement(groups.count, count: pair.count))
            groups.append(pair)
            index += pair.count
        }
        self.groups = groups
        self.positions = positions
    }

    func index(for page: Int) -> Int {
        positions[min(max(1, page), positions.count - 1)]
    }

    func spread(at page: Int) -> [Int] {
        guard !groups.isEmpty else { return [] }
        let spread = groups[index(for: page)]
        return order == .forward ? spread : spread.reversed()
    }

    func turn(from page: Int, forward: Bool) -> Int? {
        let next = index(for: page) + (forward ? 1 : -1)
        guard groups.indices.contains(next) else { return nil }
        return groups[next].first
    }

    func turn(from page: Int, tappedRight: Bool) -> Int? {
        turn(from: page, forward: tappedRight == (order == .forward))
    }

    func label(at page: Int) -> String {
        let numbers = spread(at: page).sorted().map(String.init).joined(separator: "–")
        return "\(numbers) / \(positions.count - 1)"
    }
}

/// A stable set of decode sizes keeps split-window dragging from generating
/// a separate bitmap and cache entry for each point of the resize.
enum ReaderSizing {
    static func pixelBudget(width: Double, height: Double, scale: Double) -> Int {
        let target = max(width, height) * scale * 1.12
        return [1600, 2048, 2560, 3072, 3584].first { Double($0) >= target } ?? 4096
    }

    /// Both full screens have fewer than 3.9 million pixels. For a fitted
    /// page we can retain a little oversampling and still keep a full spread,
    /// six neighbors and a recently visited page within the bitmap budget.
    /// Long strips and panoramas keep their longer edge. Zoom uses the full limit.
    static func fittedPixels(for page: ComicPage, limit: Int) -> Int {
        let ratio = min(page.aspect, 1 / page.aspect)
        let edge = Int((4_600_000 / ratio).squareRoot())
        return max(page.width, page.height) <= edge ? limit : min(edge, limit)
    }
}

/// Continuous pages scale uniformly with the available width. Store their
/// cumulative heights in width units, so resizing never walks the whole book.
struct StripPlan: Sendable {
    private let offsets: [Double]
    init(pages: [ComicPage]) {
        var result = [0.0]
        result.reserveCapacity(pages.count + 1)
        for page in pages { result.append(result[result.count - 1] + 1 / page.aspect) }
        offsets = result
    }
    var count: Int { offsets.count - 1 }
    func y(_ index: Int, width: Double) -> Double { offsets[min(max(0, index), count)] * width }

    func index(at position: Double, width: Double) -> Int {
        let units = position / max(1, width)
        var low = 0
        var high = count
        while high - low > 1 {
            let middle = low + (high - low) / 2
            if offsets[middle] <= units { low = middle } else { high = middle }
        }
        return low
    }
}

struct StripAnchor: Sendable {
    static let focus = 0.32
    private let units: Double
    private let atStart: Bool
    private let atEnd: Bool

    init(top: Double, viewport: Double, width: Double, total: Double) {
        units = (top + viewport * Self.focus) / max(1, width)
        atStart = top <= 0.5
        atEnd = top + viewport >= total - 0.5
    }

    func top(viewport: Double, width: Double, total: Double) -> Double {
        let last = max(0, total - viewport)
        if atStart { return 0 }
        if atEnd { return last }
        return min(last, max(0, units * width - viewport * Self.focus))
    }
}

enum GesturePolicy {
    enum Tap: Equatable { case controls, previous, next }

    static func action(fraction: Double, order: ReadingOrder, zoomed: Bool, zones: TapZones = .standard) -> Tap {
        guard !zoomed, zones != .disabled, fraction < zones.fraction || fraction > 1 - zones.fraction else { return .controls }
        return (fraction > 0.70) == (order == .forward) ? .next : .previous
    }

    static func exploreDelta(start: Double, width: Double, dx: Double, dy: Double, touches: Int, velocity: Double = 0, cardWidth: Double? = nil) -> Int {
        let distance = min(80, max(36, (cardWidth ?? width) * 0.19))
        let flick = abs(dx) >= 20 && abs(velocity) >= 420 && dx.sign == velocity.sign
        if abs(velocity) > 380 && dx.sign != velocity.sign && abs(dx) < distance * 1.6 { return 0 }
        guard touches == 1, start > 28, start < width - 28,
              flick || abs(dx) >= distance,
              abs(dx) > abs(dy) * 1.5 else { return 0 }
        return dx < 0 ? 1 : -1
    }

    static func toolbarForward(dx: Double, dy: Double, order: ReadingOrder) -> Bool? {
        guard abs(dx) >= 42, abs(dx) > abs(dy) * 1.6 else { return nil }
        return (dx < 0) == (order == .forward)
    }

    static func canExit(zoomed: Bool, top: Double, vx: Double, vy: Double, touches: Int) -> Bool {
        touches == 1 && !zoomed && top <= 0.5 && vy > 0 && vy > abs(vx) * 1.8
    }

    static func finishExit(dx: Double, dy: Double, vy: Double, height: Double) -> Bool {
        dy > abs(dx) * 1.5 && (dy > min(140, max(86, height * 0.16)) || (dy > 54 && vy > 1150))
    }
}

/// A rendered image has a lifetime. A former visit to the same page is
/// not proof that the current tile is readable after a resize or a retry.
struct PagePresentation: Sendable {
    let number: Int
    let id: UUID
    let visible: Bool
}

struct PresentedPages {
    private var visible: [Int:Set<UUID>] = [:]

    mutating func apply(_ event: PagePresentation) {
        if event.visible { visible[event.number,default: []].insert(event.id) }
        else {
            visible[event.number]?.remove(event.id)
            if visible[event.number]?.isEmpty == true { visible[event.number] = nil }
        }
    }

    func contains(_ page: Int) -> Bool { visible[page] != nil }
}

/// Navigation is transient. Only a deliberate reading path may create a
/// checkpoint. Layout changes have no representation in this state machine.
struct ReadingVisit: Hashable, Sendable {
    private(set) var page: Int
    let total: Int
    private(set) var preview: Bool
    private(set) var returnPage: Int?
    private(set) var completed: Bool
    private(set) var lastVisible: Int
    private(set) var moved = false
    var canCommit: Bool { !preview && returnPage == nil }

    init(page: Int, total: Int, preview: Bool = false) {
        self.total = max(1, total)
        self.page = min(max(1, page), self.total)
        self.lastVisible = self.page
        self.preview = preview
        completed = total == 1 && !preview
    }

    mutating func seek(to target: Int) {
        let n = min(total, max(1, target))
        guard n != page else { return }
        if returnPage == nil && !preview { returnPage = page }
        page = n
        if page == returnPage { returnPage = nil }
    }

    mutating func goBack() {
        guard let returnPage else { return }
        page = returnPage
        self.returnPage = nil
    }

    mutating func confirm() {
        preview = false
        returnPage = nil
        completed = total == 1
        lastVisible = page
        moved = true
    }

    mutating func turn(to target: Int, through last: Int) {
        let n = min(total, max(1, target))
        guard n != page else { return }
        let forward = n > page
        page = n
        lastVisible = min(total, max(n, last))
        returnPage = nil
        moved = true
        if !preview && forward && lastVisible == total { completed = true }
    }
}

extension StripPlan {
    func fraction(page: Int, top: Double, width: Double, viewport: Double) -> Double {
        let y0 = y(page - 1, width: width)
        let length = max(1, y(page, width: width) - y0)
        return min(1, max(0, (top + viewport * StripAnchor.focus - y0) / length))
    }

    func restoredTop(page: Int, fraction: Double?, width: Double, viewport: Double) -> Double {
        let y0 = y(page - 1, width: width)
        let relative = fraction.map { min(1, max(0, $0)) * (y(page, width: width) - y0) - viewport * StripAnchor.focus } ?? 0
        return max(0, min(y0 + relative, y(count, width: width) - viewport))
    }
}

enum PageEffect: String, Codable, Hashable, CaseIterable, Sendable {
    case original = "原图", warm = "暖纸", grayscale = "灰度", negative = "暗色反转", automatic = "跟随系统"
}

struct PageDisplay: Codable, Hashable, Sendable {
    var trim = false
    var panels = false
    var mono = PageEffect.original
    var color = PageEffect.original
    var dimWhite = false

    func effect(color isColor: Bool, dark: Bool) -> PageEffect {
        let selected = isColor ? color : mono
        if isColor && selected == .negative { return .original }
        if selected == .automatic { return dark ? (isColor ? .warm : .negative) : .original }
        return selected
    }
}

struct BreakClock: Sendable {
    private var accumulated: TimeInterval = 0
    private var start: Date?
    mutating func set(active: Bool, now: Date = .now) {
        if active {
            if start == nil { start = now }
        } else if let start {
            accumulated += max(0, now.timeIntervalSince(start))
            self.start = nil
        }
    }
    mutating func restart(now: Date = .now) {
        accumulated = 0
        if start != nil { start = now }
    }
    func remaining(minutes: Int, now: Date = .now) -> TimeInterval {
        max(0, Double(minutes)*60 - accumulated - (start.map { max(0, now.timeIntervalSince($0)) } ?? 0))
    }
}
