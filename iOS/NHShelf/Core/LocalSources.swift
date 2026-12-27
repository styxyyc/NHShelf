import Foundation
import CryptoKit

extension String {
    var cacheID: String {
        SHA256.hash(data: Data(utf8)).map { String(format: "%02x", $0) }.joined()
    }
}

struct FolderMount: Identifiable, Hashable, Codable, Sendable {
    let id: String
    var name: String
    var bookmark: Data
    var fingerprint: String
    var scanned: Date
    var count: Int
    var skipped: Int
    var singleArchive: Bool?
}

struct MountedSource: Hashable, Codable, Sendable {
    enum Kind: String, Codable, Sendable { case images, archive }
    let folder: String
    let path: [String]
    let kind: Kind
    // A content fingerprint is part of the artwork key, never the book ID.
    // Replacing a file invalidates old bitmaps while retaining reading state.
    let revision: String
    // The provider may change the file size and date when a placeholder downloads.
    var cloudOnly: Bool?
    var stableItem: String?

    var id: BookID {
        .mounted(folder: folder, item: stableItem ?? (kind.rawValue + "/" + path.joined(separator: "/")).cacheID)
    }
    var format: String {
        kind == .archive ? ((path.last ?? "") as NSString).pathExtension.uppercased() : "图片"
    }
    var parent: [String] { Array(path.dropLast()) }
}

struct FolderIndex: Sendable {
    var folder: FolderMount
    let cards: [Card]
}

extension Library {
    var folders: [FolderMount] {
        get { linkedFolders ?? [] }
        set { linkedFolders = newValue.isEmpty ? nil : newValue }
    }

    mutating func attach(_ index: FolderIndex) {
        let folder = index.folder
        if let position = folders.firstIndex(where: { $0.id == folder.id }) {
            folders[position] = folder
        } else { folders.append(folder) }
        let present = Set(index.cards.map(\.id))
        hideMissing(in: folder.id, keeping: present)
        for card in index.cards {
            var entry = self[card.id] ?? Entry(card: card)
            var fresh = card
            if fresh.pageCount == 0, fresh.cover == entry.card.cover {
                fresh.pageCount = entry.card.pageCount
                fresh.sourceGalleryID = entry.card.sourceGalleryID
                fresh.original = entry.card.original
                fresh.tags = entry.card.tags
                fresh.tagIDs = entry.card.tagIDs
            }
            if fresh.cover != entry.card.cover {
                if let previous = entry.coverPage, let source = fresh.mountedSource,
                   fresh.fileIdentity != nil && fresh.fileIdentity == entry.card.fileIdentity,
                   previous.number <= fresh.pageCount {
                    let art = Artwork.mounted(source, previous.number)
                    entry.coverPage = ComicPage(number: previous.number, width: previous.width, height: previous.height,
                                                image: art, thumbnail: art)
                } else { entry.coverPage = nil }
                entry.continuationImage = nil
                entry.migrateReading()
            }
            entry.sourceMissing = nil
            entry.migrateReading()
            if fresh.pageCount > entry.card.pageCount { entry.roundFinished = false }
            entry.refreshLabels(from: fresh)
            entry.clampProgress()
            self[card.id] = entry
        }
        indexVersions()
        if follows != nil { mergeFollows(index.cards) }
    }

    mutating func detach(_ folder: FolderMount) {
        folders.removeAll { $0.id == folder.id }
        hideMissing(in: folder.id, keeping: [])
    }

    private mutating func hideMissing(in folder: String, keeping present: Set<BookID>) {
        let missing = entries.values.map(\.card.id).filter { $0.folder == folder && !present.contains($0) }
        for id in missing {
            guard var entry = self[id] else { continue }
            explore.removeSource(id)
            // No access token remains after unmount. Retain user edits by stable
            // relative identity so a temporarily missing book can return.
            if entry.hasEdits || referenced(id) {
                entry.sourceMissing = true
                self[id] = entry
            } else { self[id] = nil }
        }
    }

    func nextInFolder(after card: Card) -> Card? {
        folderQueue(after: card).first
    }

    func folderQueue(after card: Card) -> [Card] {
        guard let source = card.mountedSource else { return [] }
        let siblings = entries.values.filter {
            $0.sourceMissing != true && $0.card.id.folder == source.folder && $0.card.mountedSource?.parent == source.parent
        }.map(\.card).sorted(by: Card.titleAscending)
        guard let i = siblings.firstIndex(where: { $0.id == card.id }) else { return [] }
        return Array(siblings.dropFirst(i + 1))
    }
}

extension Card {
    // Standard filename ordering handles 2 and 10, but Chinese collation orders
    // 第二卷 before 第一卷. Only normalize explicit volume/chapter ordinals.
    private static let zhNumber: NumberFormatter = {
        let formatter = NumberFormatter()
        formatter.locale = Locale(identifier: "zh_CN")
        formatter.numberStyle = .spellOut
        return formatter
    }()

    private var sequenceTitle: String {
        guard let prefix = title.firstIndex(of: "第") else { return title }
        let start = title.index(after: prefix)
        let number = title[start...].prefix(15).prefix { "零〇一二三四五六七八九十百千两".contains($0) }
        guard !number.isEmpty, number.endIndex < title.endIndex,
              "卷集章节话册期部回".contains(title[number.endIndex]),
              let value = Self.zhNumber.number(from: String(number)) else { return title }
        return title.replacingCharacters(in: number.startIndex..<number.endIndex, with: value.stringValue)
    }

    static func titleAscending(_ lhs: Card, _ rhs: Card) -> Bool {
        let order = lhs.sequenceTitle.localizedStandardCompare(rhs.sequenceTitle)
        return order == .orderedSame ? lhs.id.key < rhs.id.key : order == .orderedAscending
    }
}

extension Entry {
    mutating func clampProgress() {
        let total = card.pageCount
        guard total > 0 else { return }
        if page > total { stripOffset = nil; continuationImage = nil }
        page = max(0, min(page, total))
        if let lastVisible { self.lastVisible = min(lastVisible, total) }
        bookmarks = bookmarks.filter { (1...total).contains($0) }
        if let groupFrom, groupFrom > total { self.groupFrom = nil }
        if let coverPage, coverPage.number > total { self.coverPage = nil }
    }
}

/// A navigation value keeps the array's copy-on-write snapshot. Hash only the
/// navigation identity, even in a collection containing thousands of cards.
struct ReadingSequence: Hashable, Sendable {
    private let token = UUID()
    private let cards: [Card]
    private let series: Bool
    init(_ cards: [Card], series: Bool = false) {
        self.cards = cards
        self.series = series
    }
    static func == (a: Self, b: Self) -> Bool { a.token == b.token }
    func hash(into hasher: inout Hasher) { hasher.combine(token) }
    func after(_ current: Card) -> [Card] {
        let items = series ? cards.sorted(by: Card.volumeAscending) : cards
        guard let i = items.firstIndex(where: { $0.id == current.id }) else { return [] }
        var used = Set(items.prefix(i+1).map(\.id))
        return items.dropFirst(i+1).filter { used.insert($0.id).inserted }
    }
}

extension Card {
    static func volumeAscending(_ a: Card, _ b: Card) -> Bool {
        if let left = a.volume, let right = b.volume {
            let order = left.localizedStandardCompare(right)
            if order != .orderedSame { return order == .orderedAscending }
        } else if (a.volume == nil) != (b.volume == nil) { return a.volume != nil }
        return titleAscending(a,b)
    }
}

extension Library {
    func localQueue(after card: Card) -> [Card] {
        if card.mountedSource != nil { return folderQueue(after: card) }
        let series = card.tags.filter { $0.type.lowercased() == "series" }
        guard series.count == 1, let name = series.first?.name, !name.isEmpty else { return [] }
        let others = entries.values.filter { entry in
            entry.sourceMissing != true && entry.card.tags.contains { $0.type.lowercased() == "series" && $0.name == name }
        }.map(\.card)
        return ReadingSequence(others, series: true).after(card)
    }
}
