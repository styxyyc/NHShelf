#if canImport(NHShelfRust)
import Foundation
import NHShelfRust

enum AppleCore {
    static var version: String { NHSHELF_CORE_VERSION }

    // Keep the opaque handle scoped and serialize access. Never expose borrowed bytes.
    final class Book {
        private let handle: OpaquePointer
        init(_ url: URL) throws {
            var book: OpaquePointer?
            guard nh_open(url.path, &book) == 0, let book else { throw ShelfError.corruptArchive }
            handle = book
        }
        deinit { nh_close(handle) }
        var count: Int { nh_count(handle) }
        func read(_ index: Int, nameOnly: Bool = false) throws -> Data {
            guard (0..<count).contains(index) else { throw ShelfError.corruptArchive }
            var length = 0
            guard let bytes = nh_get(handle, index, nameOnly, &length) else { throw ShelfError.corruptArchive }
            return Data(bytes: bytes, count: length)
        }
    }

    private static func copyText(_ pointer: UnsafeMutablePointer<CChar>?) -> Data? {
        guard let pointer else { return nil }
        defer { nh_text_free(pointer) }
        return Data(bytes: pointer, count: strlen(pointer))
    }

    // Only use the shared scalar fields when they reproduce the original XML.
    // Unsupported tags, repeated keys, whitespace changes and CDATA stay with XMLParser.
    static func comicInfo(_ data: Data, xml: String) -> [String: String]? {
        guard xml.hasPrefix("<ComicInfo>"), xml.hasSuffix("</ComicInfo>"),
              let json = data.withUnsafeBytes({ bytes in
                  copyText(nh_comic_info(bytes.bindMemory(to: UInt8.self).baseAddress, bytes.count))
              }),
              let decoded = try? JSONDecoder().decode([String: String].self, from: json) else { return nil }
        let fields = decoded.filter { !$0.value.isEmpty && $0.key != "PageCount" }
        guard !fields.isEmpty, xml.filter({ $0 == "<" }).count == 2 * (fields.count + 1) else { return nil }
        for (key, value) in fields {
            let escaped = value.replacingOccurrences(of: "&", with: "&amp;")
                .replacingOccurrences(of: "<", with: "&lt;")
            guard xml.contains("<\(key)>\(escaped)</\(key)>") else { return nil }
        }
        return fields
    }

    static let abiVersion = nh_abi_version()

    // Swift has already validated the local header, bounds and declared size.
    static func inflate(_ data: Data, size: Int, crc: UInt32) throws -> Data {
        guard (1...Limits.imageBytes).contains(size) else { throw ShelfError.oversized }
        var result = Data(count: size)
        let valid = result.withUnsafeMutableBytes { output in
            data.withUnsafeBytes { input in
                nh_unpack(input.bindMemory(to: UInt8.self).baseAddress, input.count, true,
                          output.bindMemory(to: UInt8.self).baseAddress, output.count, crc)
            }
        }
        guard valid else { throw ShelfError.corruptArchive }
        return result
    }

    static func crc32(_ data: Data, previous: UInt32 = 0) -> UInt32 {
        data.withUnsafeBytes { nh_crc32(previous, $0.bindMemory(to: UInt8.self).baseAddress, $0.count) }
    }

    static func coverPage(count: Int, saved: Int?) -> Int {
        nh_cover_index(max(0, count), max(0, saved ?? 0)) + 1
    }

    // The shared normalizer removes punctuation. Only use it for plain words.
    static func plainMatch(_ field: String, _ query: String) -> Bool {
        func plain(_ text: String) -> Bool {
            !text.isEmpty && text.utf8.allSatisfy { (48...57).contains($0) || (65...90).contains($0) || (97...122).contains($0) }
        }
        guard plain(query), plain(field) else { return field.localizedStandardContains(query) }
        return nh_search(field, query, false)
    }

    #if NHSHELF_DISCOVERY
    static func discovery<Request: Encodable, Reply: Decodable>(_ request: Request, as: Reply.Type) -> Reply? {
        guard abiVersion == 1, let payload = try? JSONEncoder().encode(request),
              let bytes = payload.withUnsafeBytes({ buffer in
                  copyText(nh_discovery(buffer.bindMemory(to: UInt8.self).baseAddress, buffer.count))
              }) else { return nil }
        return try? JSONDecoder().decode(Reply.self, from: bytes)
    }

    #if DEBUG && targetEnvironment(simulator)
    @TaskLocal static var observePage: (@Sendable () -> Void)?
    #endif

    struct DiscoveryRow: Encodable {
        let id: String
        let hidden: Bool
    }

    static func chart(_ entries: [(Int, Bool)], offset: Int) -> [[Int]]? {
        page(entries.map { DiscoveryRow(id: String($0.0), hidden: $0.1) }, offset: offset)
    }

    static func page(_ entries: [DiscoveryRow], offset: Int = 0, seen: [String] = []) -> [[Int]]? {
        struct Page: Encodable {
            let op = "page"
            let distinct = true
            let offset: Int
            let rows: [DiscoveryRow]
            let seen: [String]
        }
        let page = Page(offset: offset, rows: entries, seen: seen)
        guard let slots = discovery(page, as: [[Int]].self),
              slots.allSatisfy({ $0.count == 2 && entries.indices.contains($0[0]) && $0[1] == offset + $0[0] + 1 })
        else { return nil }
        #if DEBUG && targetEnvironment(simulator)
        observePage?()
        #endif
        return slots
    }
    #endif

    static func listing(_ data: Data, hot: Bool) -> Data? {
        data.withUnsafeBytes { bytes in
            copyText(nh_listing(bytes.bindMemory(to: UInt8.self).baseAddress, bytes.count, hot))
        }
    }

    static func matchesRange(offset: Int, end: Int, total: Int, body: Int) -> Bool {
        nh_range_matches(Int64(offset), Int64(total), Int64(offset), Int64(end), Int64(total), Int64(body))
    }

    static func exchange(_ local: Data, _ incoming: Data, delta: Bool) -> Data? {
        local.withUnsafeBytes { a in
            incoming.withUnsafeBytes { b in
                copyText(nh_exchange(a.bindMemory(to: UInt8.self).baseAddress, a.count,
                                     b.bindMemory(to: UInt8.self).baseAddress, b.count, delta))
            }
        }
    }
}
#endif
