import Foundation

struct Entry: Codable, Hashable, Sendable {
    var card: Card
    var favorite = false
    var page = 0
    var lastVisible: Int?
    var lastRead: Date?
    // Marking a title unread clears this round, but is distinct from
    // deleting its reading history across the user's devices.
    var unreadAt: Date?
    var savedAt: Date?
    var importedAt: Date?
    var fileLabels: FileLabels?
    var terms: [TranslationTerm]?
    var bookmarks: Set<Int> = []
    var groupFrom: Int?
    var preset: ReaderSettings?
    var coverPage: ComicPage?
    var laterAt: Date?
    var readingSeconds: TimeInterval?
    var sourceMissing: Bool?
    var readingEvidence: ReadingEvidence?
    var wasFavorite: Bool?
    var wasDownloaded: Bool?
    var downloaded = false
    var offline: OfflineCoverage?
    var hasLocalPages: Bool { downloaded || (offline?.saved.isEmpty == false) }
    // Nil only on pre-1.5 snapshots. Capture legacy completion before
    // changing a page count or starting another pass.
    var roundFinished: Bool?
    var completionCount: Int?
    var lastFinished: Date?
    var stripOffset: Double?
    var continuationImage: Artwork?
    var pinnedAt: Date?
    var hiddenFromContinue: Bool?
    var finished: Bool { roundFinished ?? (card.pageCount > 0 && max(page, lastVisible ?? page) >= card.pageCount) }
    var completions: Int { completionCount ?? (finished ? 1 : 0) }

    mutating func migrateReading() {
        guard roundFinished == nil else { return }
        if finished {
            completionCount = max(1, completionCount ?? 0)
            lastFinished = lastFinished ?? lastRead
        }
        roundFinished = finished
    }

    mutating func resetReading(clearHistory: Bool, now: Date = .now) {
        migrateReading()
        unreadAt = clearHistory ? nil : now
        page = 0
        lastVisible = nil
        lastRead = nil
        roundFinished = false
        stripOffset = nil
        continuationImage = nil
        readingEvidence = nil
        if clearHistory {
            readingSeconds = nil
            lastFinished = nil
            completionCount = nil
            pinnedAt = nil
            hiddenFromContinue = nil
        }
    }
}

enum ShelfSection: String, CaseIterable, Codable, Hashable, Sendable {
    case active = "在读", favorites = "收藏", later = "待读", device = "本机", bookmarks = "书签", history = "历史"
}

enum Reaction: String, Codable, Sendable {
    case like, skip, block, seen
}

struct Deck: Codable, Equatable, Sendable {
    var cards: [Card] = []
    var index = 0
    var batch = 0
    var furthest: Int?
    var issuedDay: Int?
    var reasons: [String: [String]]?
    // Only the selected cards need provenance. Older snapshots have none.
    struct Origins: Codable, Equatable, Sendable {
        struct Row: Codable, Equatable, Sendable {
            let today, week, total: Int
            let related: Bool
        }
        let seed: BookID?
        let fetched: Date
        var rows: [String: Row]
    }
    var origins: Origins?
    var lastShown: Int { min(cards.count - 1, max(index, furthest ?? index)) }
    var shown: [Card] { Array(cards.prefix(lastShown + 1)) }
    var current: Card? { cards.indices.contains(index) ? cards[index] : nil }

    /// List responses contain IDs. Fill one lookup batch, starting with the
    /// visible recommendation, without making a detail request for each book.
    var pendingTagIDs: Set<Int> {
        guard let current, current.id.remote != nil, !current.tagsComplete else { return [] }
        var ids = Set<Int>()
        for card in cards.dropFirst(index) where card.id.remote != nil {
            let known = Set(card.tags.map(\.id))
            for id in card.tagIDs where id > 0 && !known.contains(id) {
                ids.insert(id)
                if ids.count >= 100 { return ids }
            }
        }
        return ids
    }

    mutating func addTags(_ tags: [Tag]) {
        let byID = Dictionary(tags.map { ($0.id, $0) }, uniquingKeysWith: { first, _ in first })
        for i in cards.indices where cards[i].id.remote != nil && !cards[i].tagsComplete {
            var seen = Set(cards[i].tags.map(\.id))
            let additional = cards[i].tagIDs.compactMap { seen.insert($0).inserted ? byID[$0] : nil }
            cards[i].tags.append(contentsOf: additional)
        }
    }

    mutating func move(_ delta: Int) {
        guard cards.indices.contains(index + delta) else { return }
        index += delta
    }

    mutating func remove(_ id: BookID) {
        guard let offset = cards.firstIndex(where: { $0.id == id }) else { return }
        let end = lastShown
        cards.remove(at: offset)
        if offset < index { index -= 1 }
        index = max(0, min(index, cards.count - 1))
        furthest = offset <= end ? end - 1 : end
        reasons?[id.key] = nil
        origins?.rows[id.key] = nil
    }

    mutating func updateTail(_ ranked: [RecommendationChoice]) {
        let prefix = shown
        let keys = Set(prefix.map(\.id.key))
        var notes = (reasons ?? [:]).filter { keys.contains($0.key) }
        for choice in ranked { notes[choice.card.id.key] = choice.reasons }
        cards = prefix + ranked.map(\.card)
        reasons = notes
    }
}

enum TransferState: String, Codable, Sendable {
    case queued = "等待中", active = "下载中", paused = "已暂停", failed = "下载失败"
}

struct Transfer: Identifiable, Codable, Hashable, Sendable {
    var card: Card
    var state: TransferState = .queued
    var message: String?
    var retryAfter: Date?
    var fraction: Double = 0
    var fromPage: Int?
    var savedPages: Int?
    var saved: Int { min(max(0,savedPages ?? 0),max(0,card.pageCount)) }
    var id: BookID { card.id }
}

struct Library: Codable, Equatable, Sendable {
    var entries: [String: Entry] = [:]
    var explore = Exploration()
    var transfers: [Transfer] = []
    var settings = ReaderSettings()
    var lastFavoriteSync: Date?
    // The service returns a sequence, not individual favorite timestamps.
    // Nil keeps the date-based order of snapshots created before 1.2.
    private(set) var favoriteOrder: [String]?
    var linkedFolders: [FolderMount]?
    var folderCovers: [String: BookID]?
    var recentSearches: [String]?
    var recentTags: [Tag]?
    var starredTags: [Tag]?
    var follows: [FollowRule]?
    var following: FollowSnapshot?
    var bookLists: [BookList]?
    var exploreVisits: [ExploreVisit]?
    var pauseExploreHistory: Bool?
    var versionGraph: VersionGraph?
    var versionLanguage: String?
    var shelfSection: ShelfSection?
    var shelfPositions: [String: ShelfSpot]?
    var shelfStyles: [String: ShelfStyle]?
    private var savedProfiles: [ReaderProfile]?
    var readerProfiles: [ReaderProfile] {
        get { savedProfiles ?? [] }
        set { savedProfiles = newValue.isEmpty ? nil : newValue }
    }
    var lastTab = 0
    var version = 1

    subscript(id: BookID) -> Entry? {
        get { entries[id.key] }
        set { entries[id.key] = newValue }
    }

    mutating func update(_ card: Card, _ edit: (inout Entry) -> Void) {
        // Only a successful scan may put a mounted title back on the shelf.
        // A menu or detail opened before a refresh can still send an action.
        if card.id.folder != nil {
            guard let current = self[card.id], current.sourceMissing != true,
                  current.card.cover == card.cover else { return }
        }
        let previous = self[card.id]
        var entry = previous ?? Entry(card: card)
        if !entry.downloaded && entry.offline == nil && card.id.folder == nil {
            let prior = entry.card
            if card.tags.count >= prior.tags.count || card.pageCount > prior.pageCount {
                var updated = card
                if card.id.remote != nil {
                    if card.pageCount <= 0 { updated.pageCount = prior.pageCount }
                    if card.tagIDs.isEmpty { updated.tagIDs = prior.tagIDs }
                    updated.mediaID = card.mediaID ?? prior.mediaID
                    if !prior.tags.isEmpty && !updated.tagsComplete {
                        updated.resolve(using: Dictionary(prior.tags.map { ($0.id, $0) }, uniquingKeysWith: { a, _ in a }))
                    }
                }
                entry.card = updated
            } else if prior.mediaID == nil {
                entry.card.mediaID = card.mediaID
            }
        }
        edit(&entry)
        self[card.id] = entry
        if let graph = versionGraph,
           previous?.card.title != entry.card.title || previous?.card.volume != entry.card.volume,
           graph.needsReview(card.id) || graph.sources(for: card.id).contains(where: { id in
               self[id].map { EditionIndex.differentParts(entry.card,$0.card) } == true
           }) {
            indexVersions()
        }
    }

    func connectedMount(for id: BookID) -> FolderMount? {
        guard let folder = id.folder else { return nil }
        return folders.first { $0.id == folder }
    }

    var continuing: [Entry] {
        let candidates = items(.active).filter { $0.hiddenFromContinue != true }
        return candidates.sorted { ($0.pinnedAt ?? .distantPast) > ($1.pinnedAt ?? .distantPast) }
    }

    mutating func record(_ card: Card, page: Int, lastVisible: Int? = nil, now: Date = Date(),
                         completed: Bool? = nil, stripOffset: Double? = nil, thumbnail: Artwork? = nil) {
        guard card.pageCount > 0 else { return }
        update(card) {
            $0.migrateReading()
            let end = completed ?? (max(page, lastVisible ?? page) >= card.pageCount)
            if end && !$0.finished {
                $0.completionCount = $0.completions + 1
                $0.lastFinished = now
            }
            $0.roundFinished = end
            $0.stripOffset = stripOffset.flatMap { $0.isFinite ? max(0, min(1, $0)) : nil }
            $0.continuationImage = thumbnail
            $0.page = min(max(1, page), max(1, card.pageCount))
            $0.lastVisible = min(card.pageCount, max($0.page, lastVisible ?? page))
            $0.unreadAt = nil
            $0.lastRead = now
        }
    }

    mutating func markFavorite(_ card: Card, _ value: Bool, now: Date = Date(), discovered: Bool = false) {
        let wasFavorite = self[card.id]?.favorite == true
        if discovered && value && !wasFavorite { prepareFavoriteOrder() }
        update(card) {
            if value && !$0.favorite { $0.savedAt = discovered ? nil : now }
            if !value { $0.savedAt = nil }
            if value || $0.favorite { $0.wasFavorite = true }
            $0.favorite = value
        }
        guard wasFavorite != value, self[card.id]?.favorite == value, favoriteOrder != nil else { return }
        if !value { favoriteOrder?.removeAll { $0 == card.id.key } }
        else if discovered { favoriteOrder?.append(card.id.key) }
        else {
            favoriteOrder?.removeAll { $0 == card.id.key }
            favoriteOrder?.insert(card.id.key, at: 0)
        }
    }

    /// Old snapshots store only dates. Capture their *displayed* order even
    /// when the first sync on this version contains no new memberships.
    var currentFavoriteOrder: [String] {
        favoriteOrder ?? favoriteKeys(pinned: nil) { _ in true }
    }

    private mutating func prepareFavoriteOrder() {
        if favoriteOrder == nil { favoriteOrder = currentFavoriteOrder }
    }

    // A full Entry contains reading, file and download state. Sort the small
    // keys and timestamps instead of moving thousands of entire entries
    // during the first scroll of a shelf that predates explicit ordering.
    private func favoriteKeys(pinned: [String]?, including: (Entry) -> Bool) -> [String] {
        if let order = pinned ?? favoriteOrder {
            var remaining = Set<String>()
            remaining.reserveCapacity(order.count)
            for (key, entry) in entries where entry.favorite && including(entry) {
                remaining.insert(key)
            }
            var existing = [String]()
            existing.reserveCapacity(remaining.count)
            for key in order where remaining.remove(key) != nil { existing.append(key) }
            guard !remaining.isEmpty else { return existing }
            return remaining.sorted { a, b in
                let lhs = entries[a]?.savedAt ?? .distantPast, rhs = entries[b]?.savedAt ?? .distantPast
                return lhs == rhs ? a < b : lhs > rhs
            } + existing
        }
        var dates = [(key: String, date: Date)]()
        for (key, entry) in entries where entry.favorite && including(entry) {
            dates.append((key, entry.savedAt ?? .distantPast))
        }
        dates.sort { $0.date == $1.date ? $0.key < $1.key : $0.date > $1.date }
        return dates.map(\.key)
    }

    mutating func orderConfirmedFavorites(_ prefix: [BookID]) {
        let confirmed = Set(prefix)
        let rest = currentFavoriteOrder.compactMap { entries[$0]?.card.id }
            .filter { $0.remote != nil && !confirmed.contains($0) }
        // Include every unseen remote favorite, preserving its relative order.
        reconcileFavorites(prefix + rest)
    }

    /// A complete membership list is required. Local books retain their slots.
    mutating func reconcileFavorites(_ serviceOrder: [BookID]) {
        prepareFavoriteOrder()
        let membership = Set(serviceOrder)
        var next = serviceOrder.makeIterator()
        var merged = [String]()
        for key in favoriteOrder ?? [] {
            guard var item = entries[key], item.favorite else { continue }
            if item.card.id.remote == nil { merged.append(key) }
            else if membership.contains(item.card.id) {
                if let id = next.next() { merged.append(id.key) }
            } else {
                item.wasFavorite = true
                item.favorite = false
                item.savedAt = nil
                entries[key] = item
            }
        }
        while let id = next.next() { merged.append(id.key) }
        favoriteOrder = merged
    }

    /// For a source-backed title only the files are removed. Imported titles
    /// have no source the app may reopen once the picker permission expires.
    mutating func forgetCopy(_ id: BookID) {
        if id.isImport {
            self[id] = nil
            versions.split(id, remember: false)
            if let indices = bookLists?.indices { for i in indices { bookLists?[i].items.removeAll { $0 == id } } }
            mergeFollows([])
            favoriteOrder?.removeAll { $0 == id.key }
            explore.removeSource(id)
        }
        else {
            if self[id]?.downloaded == true { self[id]?.wasDownloaded = true }
            self[id]?.downloaded = false
            self[id]?.offline = nil
            if case .stored = self[id]?.coverPage?.image { self[id]?.coverPage = nil }
            if case .stored = self[id]?.continuationImage { self[id]?.continuationImage = nil }
        }
    }

    private func matching(_ section: ShelfSection, folder: String? = nil) -> [Entry] {
        entries.values.filter { entry in
            // A temporarily absent book on a connected mount keeps a route
            // back to retry / reauthorize. Detaching the mount still hides it.
            guard entry.sourceMissing != true ||
                    (section == .active && connectedMount(for: entry.card.id) != nil) else { return false }
            if section == .device, let folder, entry.card.id.folder != folder { return false }
            return switch section {
            case .active: entry.page > 0 && !entry.finished
            case .later: entry.laterAt != nil
            case .favorites: entry.favorite
            case .device: entry.hasLocalPages || entry.card.id.folder != nil
            case .bookmarks: !entry.bookmarks.isEmpty
            case .history: entry.lastRead != nil
            }
        }
    }

    func items(_ section: ShelfSection) -> [Entry] {
        if section == .favorites {
            return favoriteKeys(pinned: nil) { $0.sourceMissing != true }.compactMap { entries[$0] }
        }
        return ordered(matching(section), by: section)
    }

    private func ordered(_ items: [Entry], by section: ShelfSection) -> [Entry] {
        return items.sorted {
            let a = section == .later ? $0.laterAt : $0.lastRead
            let b = section == .later ? $1.laterAt : $1.lastRead
            if a == b { return Card.titleAscending($0.card, $1.card) }
            return a ?? .distantPast > b ?? .distantPast
        }
    }

    func shelf(_ section: ShelfSection, folder: String?, query: String, sort: ShelfSort,
               directory: [String]? = nil, pinnedFavorites: [String]? = nil) -> [Entry] {
        let needle = query.trimmingCharacters(in: .whitespacesAndNewlines)
        let number: Int?
        if case .book(let id, _) = try? Lookup.parse(needle) { number = id } else { number = nil }
        #if canImport(NHShelfRust)
        let plainSearch = !needle.isEmpty && entries.count <= 100 &&
            ["zh", "en", "ja"].contains(Locale.current.language.languageCode?.identifier ?? "")
        #endif
        func matches(_ field: String) -> Bool {
            #if canImport(NHShelfRust)
            if plainSearch {
                return AppleCore.plainMatch(field, needle)
            }
            #endif
            return field.localizedStandardContains(needle)
        }
        func includes(_ item: Entry) -> Bool {
            if let directory, item.card.mountedSource?.parent != directory { return false }
            guard !needle.isEmpty else { return true }
            let card = item.card
            return matches(card.title) || card.original.map(matches) == true ||
                card.tags.contains(where: { matches($0.localized) || matches($0.name) }) ||
                card.mountedSource?.path.joined(separator: "/").localizedStandardContains(needle) == true ||
                (number != nil && card.galleryNumber.map { $0 == number || String($0).contains(needle) } == true)
        }
        if section == .favorites, sort == .recent {
            if directory == nil, needle.isEmpty, pinnedFavorites == nil { return items(.favorites) }
            return favoriteKeys(pinned: pinnedFavorites) { $0.sourceMissing != true && includes($0) }
                .compactMap { entries[$0] }
        }
        let candidates = matching(section, folder: folder)
        let matches = directory == nil && needle.isEmpty ? candidates : candidates.filter(includes)
        switch sort {
        case .recent: return ordered(matches, by: section)
        case .title: return matches.sorted { Card.titleAscending($0.card, $1.card) }
        case .pages:
            return matches.sorted {
                if $0.card.pageCount == $1.card.pageCount { return $0.card.id.key < $1.card.id.key }
                return $0.card.pageCount > $1.card.pageCount
            }
        case .progress:
            return matches.sorted {
                let a = Double($0.lastVisible ?? $0.page) / Double(max(1, $0.card.pageCount))
                let b = Double($1.lastVisible ?? $1.page) / Double(max(1, $1.card.pageCount))
                return a == b ? $0.card.id.key < $1.card.id.key : a > b
            }
        }
    }
}

struct Filters: Hashable, Sendable {
    enum Progress: String, CaseIterable { case all = "全部", unread = "未读", active = "在读", done = "读完" }
    enum State: String, CaseIterable {
        case all = "全部", favorite = "已收藏", missing = "未收藏", downloaded = "已下载", pending = "下载中"
    }
    enum Sort: String, CaseIterable {
        case original = "默认", favorites = "收藏最多", longest = "页数最多", shortest = "页数最少", title = "标题"
    }

    var language = ""
    var author = ""
    var include = ""
    var exclude = ""
    var keyword = ""
    var minPages: Int?
    var maxPages: Int?
    var minLikes: Int?
    var maxLikes: Int?
    var state: State = .all
    var progress: Progress = .all
    var sort: Sort = .original

    var valid: Bool {
        (minPages ?? 0) >= 0 && (minLikes ?? 0) >= 0 &&
        (minPages ?? 0) <= (maxPages ?? Int.max) && (minLikes ?? 0) <= (maxLikes ?? Int.max)
    }
    var needsTags: Bool { !author.isEmpty || !include.isEmpty || !exclude.isEmpty || !language.isEmpty }

    func results(_ cards: [Card], in library: Library) -> [Card] {
        guard valid else { return [] }
        func words(_ value: String) -> [String] {
            value.components(separatedBy: CharacterSet(charactersIn: ",，、\n"))
                .map { $0.trimmingCharacters(in: .whitespaces) }.filter { !$0.isEmpty }
        }
        let required = words(include), rejected = words(exclude)
        let filtered = cards.filter { card in
            let entry = library[card.id]
            let title = "\(card.title) \(card.original ?? "") \(card.id.remote.map(String.init) ?? "")"
            guard keyword.isEmpty || title.localizedStandardContains(keyword),
                  language.isEmpty || card.languages.contains(language),
                  (minPages ?? 0)...(maxPages ?? Int.max) ~= card.pageCount,
                  (minLikes ?? 0)...(maxLikes ?? Int.max) ~= card.favorites else { return false }
            if !author.isEmpty && !card.tags.contains(where: {
                ($0.type == "artist" || $0.type == "group") && $0.name.localizedStandardContains(author)
            }) { return false }
            func contains(_ word: String) -> Bool {
                card.tags.contains { $0.name.localizedStandardContains(word) || $0.localized.localizedStandardContains(word) }
            }
            guard required.allSatisfy(contains),
                  rejected.isEmpty || (card.tagsComplete && !rejected.contains(where: contains)) else { return false }
            switch state {
            case .favorite: guard entry?.favorite == true else { return false }
            case .missing: guard entry?.favorite != true else { return false }
            case .downloaded: guard entry?.downloaded == true else { return false }
            case .pending: guard library.transfers.contains(where: { $0.id == card.id }) else { return false }
            case .all: break
            }
            switch progress {
            case .all: return true
            case .unread: return (entry?.page ?? 0) == 0
            case .active: return (entry?.page ?? 0) > 0 && entry?.finished != true
            case .done: return entry?.finished == true
            }
        }
        switch sort {
        case .original: return filtered
        case .favorites: return filtered.sorted { $0.favorites > $1.favorites }
        case .longest: return filtered.sorted { $0.pageCount > $1.pageCount }
        case .shortest: return filtered.sorted { $0.pageCount < $1.pageCount }
        case .title: return filtered.sorted(by: Card.titleAscending)
        }
    }
}

/// Ordered for display, matched as a set. Positive site IDs and locally
/// extracted ComicInfo tags can meet through the typed, exact site query.
struct FollowRule: Codable, Hashable, Identifiable, Sendable {
    let id: UUID
    let tags: [Tag]
    var seenThrough: Date?
    init(tags: [Tag], now: Date = Date()) {
        id = UUID()
        self.tags = tags
        seenThrough = now
    }
    var title: String { tags.map(\.localized).joined(separator: " + ") }
    var keys: Set<String> { Set(tags.map(\.ruleKey)) }
    func matches(_ card: Card) -> Bool {
        !tags.isEmpty && tags.allSatisfy { tag in
            (tag.id > 0 && card.tagIDs.contains(tag.id)) || card.tags.contains { $0.ruleKey == tag.ruleKey }
        }
    }
}

extension Tag {
    var ruleKey: String { siteQuery ?? "\(type.lowercased()):\(name.lowercased())" }
    var titleForMenu: String { languageMark?.label ?? localized }
    var typedName: String { type + ":" + name }
}

struct OfflineCoverage: Hashable, Codable, Sendable {
    let total: Int
    private(set) var saved: Set<Int>

    init(total: Int, saved: Set<Int>) {
        self.total = min(Limits.pageCount, max(1,total))
        self.saved = saved.filter { $0 >= 1 && $0 <= min(Limits.pageCount, total) }
    }
    var missing: [Int] {
        guard total > 0 && total <= Limits.pageCount else { return [] }
        return (1...total).filter { !saved.contains($0) }
    }
    var complete: Bool { total > 0 && saved.count == total && missing.isEmpty }
    var label: String {
        guard !saved.isEmpty else { return "未保存页面" }
        var ranges = [String]()
        var lower = 0, upper = 0
        func name() -> String { lower == upper ? "\(lower)" : "\(lower)–\(upper)" }
        for page in saved.sorted() {
            if page != upper+1 || lower == 0 {
                if lower != 0 { ranges.append(name()) }
                lower = page
            }
            upper = page
        }
        ranges.append(name())
        let summary = ranges.prefix(5).joined(separator: "、")
        return "第 \(summary) 页" + (ranges.count > 5 ? "等 \(saved.count) 页" : "")
    }
}

