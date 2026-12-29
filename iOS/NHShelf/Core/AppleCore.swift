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
