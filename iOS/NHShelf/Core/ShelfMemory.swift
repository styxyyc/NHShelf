import Foundation

/// Keep a short neighborhood, never a whole order, so a deletion or a resort
/// does not throw the reader back to the first row.
struct ShelfSpot: Codable, Equatable, Sendable {
    let key: String
    let index: Int
    let neighbors: [String]
    let offset: Double

    init(keys: [String], index: Int, offset: Double) {
        self.index = index
        key = keys[index]
        self.offset = offset.isFinite ? max(-1, min(1, offset)) : 0
        neighbors = [1,-1,2,-2,3,-3].compactMap {
            let n = index + $0
            return keys.indices.contains(n) ? keys[n] : nil
        }
    }

    func resolve(in keys: [String]) -> String? {
        guard !keys.isEmpty else { return nil }
        if keys.indices.contains(index), keys[index] == key { return key }
        if keys.contains(key) { return key }
        if let found = neighbors.first(where: { keys.contains($0) }) { return found }
        return keys[max(0, min(index, keys.count - 1))]
    }
}

enum ShelfFilter: String, Codable, CaseIterable, Sendable {
    case all = "全部", unread = "未读", reading = "阅读中", completed = "已读完", downloaded = "已下载", favorite = "已收藏"
    func matches(_ entry: Entry) -> Bool {
        switch self {
        case .all: true
        case .unread: entry.page == 0 && !entry.finished
        case .reading: entry.page > 0 && !entry.finished
        case .completed: entry.finished
        case .downloaded: entry.downloaded
        case .favorite: entry.favorite
        }
    }
}

struct ShelfStyle: Codable, Equatable, Sendable {
    var sort: ShelfSort
    var layout: CoverLayout
    var filter = ShelfFilter.all
    var collapseVersions: Bool?

    static func availableOrders(for page: ShelfSection, hidingReading: Bool) -> [ShelfSort] {
        // In bookmarks and files, "recent" is last read. Favorites and the
        // reading queue use the user's explicit addition dates instead.
        guard hidingReading else { return ShelfSort.allCases }
        return page == .favorites || page == .later ? [.recent, .title, .pages] : [.title, .pages]
    }

    static func availableFilters(hidingReading: Bool) -> [ShelfFilter] {
        hidingReading ? [.all, .downloaded, .favorite] : ShelfFilter.allCases
    }

    func hidingReading(in page: ShelfSection) -> ShelfStyle {
        var result = self
        if !Self.availableOrders(for: page, hidingReading: true).contains(sort) { result.sort = .title }
        if !Self.availableFilters(hidingReading: true).contains(filter) { result.filter = .all }
        return result
    }
}

extension Library {
    func style(for page: ShelfSection, defaults: AppOptions) -> ShelfStyle {
        shelfStyles?[page.rawValue] ?? ShelfStyle(sort: defaults.shelfSort, layout: defaults.layout)
    }
}
