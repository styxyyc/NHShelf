import Foundation

struct BookList: Codable, Identifiable, Equatable, Sendable {
    var id = UUID()
    var title: String
    var items = [BookID]()
}

enum SmartList: String, CaseIterable, Codable, Sendable {
    case unread = "收藏未读", almost = "已读八成", paused = "超过 30 天未继续"
    case offline = "完整离线", imports = "近 7 天导入", reread = "多次读完"

    var symbol: String {
        switch self {
        case .unread: "heart"
        case .almost: "chart.pie"
        case .paused: "pause.circle"
        case .offline: "checkmark.icloud"
        case .imports: "square.and.arrow.down"
        case .reread: "repeat"
        }
    }

    func includes(_ entry: Entry, now: Date) -> Bool {
        guard entry.sourceMissing != true else { return false }
        switch self {
        case .unread: return entry.favorite && entry.page == 0 && !entry.finished
        case .almost:
            return !entry.finished && entry.card.pageCount > 0 && entry.page > 0 &&
                Double(max(entry.page, entry.lastVisible ?? 0)) / Double(entry.card.pageCount) >= 0.8
        case .paused:
            guard !entry.finished, entry.page > 0, let last = entry.lastRead else { return false }
            return now.timeIntervalSince(last) > 30*86400
        case .offline:
            return entry.downloaded && entry.card.pageCount > 0
        case .imports:
            guard entry.card.id.isImport, let imported = entry.importedAt else { return false }
            return (0..<7*86400).contains(now.timeIntervalSince(imported))
        case .reread: return entry.completions >= 2
        }
    }
}

struct FollowSnapshot: Codable, Equatable, Sendable {
    var cards = [Card]()
    var checked = [String: Date]()
    var more = [String: Int]()
}

extension FollowRule {
    /// The narrowest site tag limits requests. Local-only labels never
    /// produce a network query. Match the remaining terms in memory.
    var siteTag: Tag? {
        tags.filter { $0.id > 0 }.min {
            let a = $0.count ?? .max, b = $1.count ?? .max
            return a == b ? $0.id < $1.id : a < b
        }
    }
}

extension Library {
    var lists: [BookList] {
        get { bookLists ?? [] }
        set { bookLists = newValue.isEmpty ? nil : newValue }
    }

    func listCards(_ id: UUID) -> [Card] {
        guard let list = lists.first(where: { $0.id == id }) else { return [] }
        return list.items.compactMap { self[$0] }.filter { $0.sourceMissing != true }.map(\.card)
    }

    func smartList(_ filter: SmartList, now: Date = .now, hidingReading: Bool = false) -> [Card] {
        guard !hidingReading || filter == .offline else { return [] }
        return entries.values.filter { filter.includes($0, now: now) }.sorted { a, b in
            if hidingReading { return Card.titleAscending(a.card, b.card) }
            let first = (filter == .imports ? a.importedAt : a.lastRead) ?? .distantPast
            let second = (filter == .imports ? b.importedAt : b.lastRead) ?? .distantPast
            return first == second ? Card.titleAscending(a.card,b.card) : first > second
        }.map(\.card)
    }

    var hasNewFollows: Bool {
        guard let rules = follows, let cards = following?.cards else { return false }
        return cards.contains { card in
            guard let date = card.uploadDate else { return false }
            return rules.contains { rule in
                guard let seen = rule.seenThrough, date > seen else { return false }
                return rule.matches(card)
            }
        }
    }

    mutating func markFollowsSeen(at stamp: Date = .now) {
        guard var rules = follows else { return }
        for i in rules.indices { rules[i].seenThrough = stamp }
        follows = rules
    }

    mutating func mergeFollows(_ newCards: [Card]) {
        guard let rules = follows, !rules.isEmpty else { following = nil; return }
        var feed = following ?? FollowSnapshot()
        var ids = Set<BookID>()
        let combined = (newCards + feed.cards).filter { card in
            if card.id.onDeviceOnly, self[card.id] == nil || self[card.id]?.sourceMissing == true { return false }
            return ids.insert(card.id).inserted && rules.contains { $0.matches(card) }
        }
        feed.cards = Array(combined.sorted {
            let a = $0.uploadDate ?? .distantPast, b = $1.uploadDate ?? .distantPast
            if a != b { return a > b }
            if let x = $0.id.remote, let y = $1.id.remote { return x > y }
            return $0.id.key < $1.id.key
        }.prefix(1200))
        let keys = Set(rules.compactMap { $0.siteTag.map { String($0.id) } })
        feed.more = feed.more.filter { keys.contains($0.key) }
        feed.checked = feed.checked.filter { keys.contains($0.key) }
        following = feed
    }
}
