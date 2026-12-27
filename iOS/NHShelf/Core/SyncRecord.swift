import Foundation

/// A sync record contains only the selected value and a small public
/// catalog reference. Never serialize Entry, Artwork or Library here.
struct SyncBook: Codable, Sendable, Equatable {
    let code: String
    let title: String?
    let count: Int
    let media: String?
    let thumbnail: String?
    let tile: Int?

    init?(_ card: Card) {
        guard (1...Limits.pageCount).contains(card.pageCount) else { return nil }
        count = card.pageCount
        switch card.id {
        case .site(let number) where number > 0:
            code = card.id.key
            title = String(card.title.prefix(512))
            media = card.mediaID.flatMap { $0.count < 64 && $0.allSatisfy(\.isNumber) ? $0 : nil }
            if case .remote(let path,_) = card.cover, SyncBook.safeThumbnail(path) { thumbnail = path }
            else { thumbnail = nil }
            tile = nil
        case .sample:
            code = card.id.key
            title = String(card.title.prefix(512))
            media = nil
            thumbnail = nil
            if case .bundled(let index) = card.cover { tile = index } else { tile = nil }
        case .local, .mounted:
            // Two independent imports can match by actual decoded content.
            // Don't transfer a filename, provider URL, local UUID or grant.
            guard let hash = card.contentKey, Data(base64Encoded: hash)?.count == 32 else { return nil }
            code = "copy-" + hash.cacheID
            title = nil
            tile = nil
            thumbnail = nil
            media = nil
        default: return nil
        }
    }

    private static func safeThumbnail(_ path: String) -> Bool {
        !path.isEmpty && path.count < 512 && !path.contains("..") &&
        path.utf8.allSatisfy { (48...57).contains($0) || (65...90).contains($0) ||
            (97...122).contains($0) || [45,46,47,95].contains($0) }
    }

    func resolve(in index: [String:Card], profile: String) -> Card? {
        if let card = index[code] {
            guard card.pageCount == count, media == nil || card.mediaID == nil || media == card.mediaID else { return nil }
            return card
        }
        guard let title, title.count <= 512, (1...Limits.pageCount).contains(count) else { return nil }
        if code.hasPrefix("site-"), let n = Int(code.dropFirst(5)), n > 0, BookID.site(n).key == code,
           profile != Profile.demo.key {
            let path = thumbnail.flatMap { Self.safeThumbnail($0) ? $0 : nil } ?? ""
            return Card(id: .site(n), title: title, cover: .remote(path: path, thumbnail: true),
                        pageCount: count, mediaID: media)
        }
        if code.hasPrefix("sample-"), let n = Int(code.dropFirst(7)), n >= 0, BookID.sample(n).key == code,
           profile == Profile.demo.key {
            return Card(id: .sample(n),title: title,cover: .bundled(max(0,tile ?? 0)),pageCount: count)
        }
        return nil
    }
}

struct SyncReading: Codable, Equatable, Sendable {
    let page: Int
    let through: Int?
    let date: Date
    let offset: Double?
    let finished: Bool
    let completions: Int
    let lastFinished: Date?

    init?(_ entry: Entry) {
        guard entry.page >= 0, entry.page <= entry.card.pageCount,
              let date = entry.page == 0 ? entry.unreadAt : entry.lastRead else { return nil }
        page = entry.page
        through = entry.lastVisible
        self.date = date
        offset = entry.stripOffset
        finished = entry.finished
        completions = entry.completions
        lastFinished = entry.lastFinished
    }

    /// Reopening a position can change lastRead and the second visible page
    /// without moving the reading anchor. Do not give that a new causal clock.
    func samePosition(as other: SyncReading) -> Bool {
        page == other.page && finished == other.finished && completions == other.completions &&
        lastFinished == other.lastFinished && abs((offset ?? 0) - (other.offset ?? 0)) < 0.001
    }

    func apply(to item: inout Entry) {
        guard page >= 0, page <= item.card.pageCount else { return }
        if let existing = SyncReading(item), existing.samePosition(as: self), existing.date > date { return }
        if page == 0 {
            item.resetReading(clearHistory: false, now: date)
            item.completionCount = max(0,completions)
            item.lastFinished = lastFinished
            return
        }
        item.unreadAt = nil
        if item.page != page { item.continuationImage = nil }
        item.page = page
        item.lastVisible = min(item.card.pageCount,max(page,through ?? page))
        item.lastRead = date
        item.stripOffset = offset.map { min(1,max(0,$0)) }
        item.roundFinished = finished
        item.completionCount = max(0,completions)
        item.lastFinished = lastFinished
    }
}

enum SyncField: Codable, Hashable, Sendable {
    case reading(String), bookmark(String,Int), later(String), preset(String), grouping(String)
    case pinned(String), hidden(String)
    case list(UUID), listPosition(UUID), member(UUID,String)
    case preferences, reaction(String)
    var history: Bool {
        switch self {
        case .reading, .pinned, .hidden: true
        default: false
        }
    }
    var code: String? {
        switch self {
        case .reading(let s),.bookmark(let s,_),.later(let s),.preset(let s),.grouping(let s),
             .pinned(let s),.hidden(let s),.member(_,let s),.reaction(let s): s
        default: nil
        }
    }
    var listID: UUID? {
        switch self {
        case .list(let id), .listPosition(let id), .member(let id,_): id
        default: nil
        }
    }
    var title: String {
        switch self {
        case .reading: "阅读进度"
        case .bookmark(_,let page): "第 \(page) 页书签"
        case .later: "待读"
        case .preset: "单书设置"
        case .grouping: "双页起点"
        case .pinned: "固定续读"
        case .hidden: "隐藏续读"
        case .list: "自定义书单"
        case .listPosition: "书单顺序"
        case .member: "书单成员"
        case .preferences: "推荐偏好"
        case .reaction: "探索反馈"
        }
    }
}

enum SyncValue: Codable, Sendable, Equatable {
    case reading(SyncReading), present, date(Date), preset(ReaderSettings), number(Int), name(String)
    case preferences(ExplorePreferences), reaction(Reaction,Date?,Set<Int>?,String?)

    var label: String {
        switch self {
        case .reading(let place): place.page == 0 ? "标为未读" : "第 \(place.page) 页" + (place.finished ? " · 读完" : "")
        case .present: "保留"
        case .date(let date): date.formatted(date: .abbreviated,time: .shortened)
        case .preset(let settings): settings.mode.rawValue + " · " + settings.order.rawValue
        case .number(let index): "位置 \(index)"
        case .name(let name): name
        case .preferences(let prefs): "\(prefs.batchSize) 本 · 多样性 \(prefs.variety)%"
        case .reaction(let reaction,_,_,_):
            switch reaction {
            case .like: "喜欢"
            case .skip: "少看"
            case .block: "屏蔽"
            case .seen: "已看过"
            }
        }
    }
}

struct SyncProjection {
    var values = [SyncField:SyncValue]()
    var references = [String:SyncBook]()
    var index = [String:Card]()

    init(_ library: Library, history: Bool) {
        var known = [BookID:String]()
        // Duplicated local imports with identical bytes remain independent.
        var ambiguous = Set<String>()
        for entry in library.entries.values {
            guard let ref = SyncBook(entry.card) else { continue }
            if index[ref.code] != nil { ambiguous.insert(ref.code) }
            index[ref.code] = entry.card
            references[ref.code] = ref
        }
        for id in ambiguous { index[id] = nil; references[id] = nil }
        for (key,card) in index {
            guard let entry = library[card.id] else { continue }
            known[card.id] = key
            if history {
                if let mark = SyncReading(entry) { values[.reading(key)] = .reading(mark) }
                if let pinned = entry.pinnedAt { values[.pinned(key)] = .date(pinned) }
                if entry.hiddenFromContinue == true { values[.hidden(key)] = .present }
            }
            for mark in entry.bookmarks where mark > 0 && mark <= card.pageCount {
                values[.bookmark(key,mark)] = .present
            }
            if let later = entry.laterAt { values[.later(key)] = .date(later) }
            if let preset = entry.preset { values[.preset(key)] = .preset(preset) }
            if let group = entry.groupFrom { values[.grouping(key)] = .number(group) }
        }
        for (offset,list) in library.lists.enumerated() {
            values[.list(list.id)] = .name(list.title)
            values[.listPosition(list.id)] = .number(offset+1)
            for (position,member) in list.items.enumerated() {
                if let key = known[member] { values[.member(list.id,key)] = .number(position+1) }
            }
        }
        let options = library.explore.options
        if options != ExplorePreferences() { values[.preferences] = .preferences(options) }
        for (key,reaction) in library.explore.feedback {
            let vote = library.explore.votes[key]
            guard let card = vote?.card ?? library.entries[key]?.card, let ref = SyncBook(card),
                  !ambiguous.contains(ref.code) else { continue }
            references[ref.code] = ref
            values[.reaction(ref.code)] = .reaction(reaction,vote?.time,vote?.lessTagIDs,vote?.language)
        }
    }
}

