#if canImport(NHShelfRust)
import Foundation

/// File exchange on an isolated snapshot. The caller keeps the returned baseline
/// alongside the corresponding copy, separately for each account and public alias.
struct PublicShelf: Sendable {
    let owner: Profile
    let alias: String
    let device: String

    private typealias Row = [String: Any]

    private func packet(_ records: [Row]) throws -> Data {
        try JSONSerialization.data(withJSONObject: ["version": 1, "profile": alias, "records": records])
    }

    private func merge(_ local: Data, _ incoming: Data, delta: Bool = false) throws -> Data {
        guard let result = AppleCore.exchange(local, incoming, delta: delta) else { throw ShelfError.syncMismatch }
        return result
    }

    // Only index canonical records returned by nh_exchange. Identifiers cannot contain '/'.
    private func index(_ data: Data) throws -> [String: Row] {
        guard let doc = try JSONSerialization.jsonObject(with: data) as? Row,
              let rows = doc["records"] as? [Row] else { throw ShelfError.badBackup }
        var result = [String: Row]()
        for row in rows {
            guard let work = row["work"] as? String, let edition = row["edition"] as? String,
                  let field = row["field"] as? String else { throw ShelfError.badBackup }
            result["\(work)/\(edition)/\(field)"] = row
        }
        return result
    }

    static func edition(_ card: Card) -> String? {
        guard (1...20_000).contains(card.pageCount) else { return nil }
        var media = card.mediaID
        if media == nil, case .remote(let path, _) = card.cover {
            let parts = path.split(separator: "/")
            if parts.count == 3, parts[0] == "galleries" { media = String(parts[1]) }
        }
        let pages = "pages-\(card.pageCount)"
        guard let media else { return pages }
        guard (1...64).contains(media.utf8.count), media.utf8.allSatisfy({ (48...57).contains($0) }) else { return nil }
        return "media-\(media)-\(pages)"
    }

    func inspect(_ data: Data, library: Library) throws -> String {
        guard let doc = try JSONSerialization.jsonObject(with: data) as? Row,
              doc["version"] as? Int == 1 else { throw ExchangeIssue("仅支持公共书架版本 1。") }
        guard let profile = doc["profile"] as? String, profile == alias else {
            throw ExchangeIssue("文件账号与当前书库不一致，未导入。")
        }
        var missing = Set<String>(), unmatched = 0
        for row in try index(data).values {
            guard let key = row["work"] as? String else { continue }
            guard let card = library.entries[key]?.card, card.id.remote != nil else { missing.insert(key); continue }
            if row["field"] as? String == "reading", row["edition"] as? String != Self.edition(card) { unmatched += 1 }
        }
        return "未匹配作品 \(missing.count) · 版本不符 \(unmatched)"
    }

    private func finished(_ row: Row, page: Int, total: Int) -> Bool {
        if let ext = row["extensions"] as? Row, let flag = ext["appleFinished"] as? Bool,
           ext["appleRevision"] as? Int == row["revision"] as? Int,
           ext["appleDevice"] as? String == row["device"] as? String { return flag }
        return page == total
    }

    func export(_ snapshot: PortableShelf, previous: Data? = nil, delta: Bool = false) throws -> Data {
        guard snapshot.profile == owner.key else { throw ShelfError.syncMismatch }
        let empty = try packet([])
        let base = try merge(empty, previous ?? empty)
        let prior = try index(base)
        var changes = [Row]()
        for entry in snapshot.library.entries.values {
            let card = entry.card
            guard let id = card.id.remote, (1...999_999_999).contains(id) else { continue }
            let work = card.id.key
            func set(_ field: String, _ version: String, _ value: Any?, completion: Bool? = nil) {
                let old = prior["\(work)/\(version)/\(field)"]
                let revision = (old?["revision"] as? Int ?? 0) + 1
                var ext = old?["extensions"] as? Row ?? [:]
                if let completion {
                    if let old, let position = old["value"] as? [String: Int],
                       position == value as? [String: Int],
                       finished(old, page: entry.page, total: card.pageCount) == completion { return }
                    ext["appleFinished"] = completion
                    ext["appleRevision"] = revision
                    ext["appleDevice"] = device
                } else if (old?["value"] is Bool || old?["value"] is Row) == (value != nil) { return }
                changes.append(["work": work, "edition": version, "field": field, "device": device,
                                "revision": revision, "value": value ?? NSNull(), "extensions": ext])
            }
            set("favorite", "work", entry.favorite ? true : nil)
            set("later", "work", entry.laterAt == nil ? nil : true)
            guard let version = Self.edition(card) else { continue }
            if entry.page == 0 {
                set("reading", version, nil)
            } else {
                let old = prior["\(work)/\(version)/reading"]?["value"] as? [String: Int]
                let high = max(entry.page, entry.lastVisible ?? 0, old?["furthest"] ?? 0,
                               entry.completions > 0 ? card.pageCount : 0)
                set("reading", version, ["page": entry.page, "total": card.pageCount, "furthest": high],
                    completion: entry.finished)
            }
        }
        return try merge(base, packet(changes), delta: delta)
    }

    func receive(_ incoming: Data, into snapshot: PortableShelf, previous: Data? = nil,
                 now: Date = .now) throws -> (library: Library, baseline: Data) {
        let local = try export(snapshot, previous: previous)
        let merged = try merge(local, incoming)
        let rows = try index(merged)
        var library = snapshot.library
        for entry in snapshot.library.entries.values {
            let card = entry.card
            guard let id = card.id.remote, (1...999_999_999).contains(id) else { continue }
            let work = card.id.key
            if let flag = rows["\(work)/work/favorite"], entry.favorite != (flag["value"] is Bool) {
                library.markFavorite(card, !entry.favorite, now: now)
            }
            if let later = rows["\(work)/work/later"], (entry.laterAt != nil) != (later["value"] is Bool) {
                library[card.id]?.laterAt = entry.laterAt == nil ? now : nil
            }
            guard let version = Self.edition(card), let row = rows["\(work)/\(version)/reading"] else { continue }
            if row["value"] is NSNull {
                if entry.page != 0 { library[card.id]?.resetReading(clearHistory: false, now: now) }
                continue
            }
            guard let pos = row["value"] as? [String: Int], let page = pos["page"],
                  pos["total"] == card.pageCount else { throw ShelfError.differentEdition }
            let complete = finished(row, page: page, total: card.pageCount)
            if page != entry.page || complete != entry.finished {
                library.record(card, page: page, now: now, completed: complete)
            }
        }
        return (library, merged)
    }
}
#endif
