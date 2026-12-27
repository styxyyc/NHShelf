import Foundation
import CryptoKit

enum OfflineCapacity {
    static func check(available: Int64?, bytes: Int64) throws {
        // Unknown capacity is not a failure. The atomic writes still handle
        // ENOSPC, including space taken by another app during the transfer.
        guard let available else { return }
        guard available >= 32*1024*1024, bytes >= 0, bytes <= available - 32*1024*1024 else {
            throw ShelfError.insufficientSpace
        }
    }

    static func require(at url: URL, bytes: Int64) throws {
        let values = try? url.resourceValues(forKeys: [.volumeAvailableCapacityForImportantUsageKey])
        try check(available: values?.volumeAvailableCapacityForImportantUsage, bytes: bytes)
    }
}

extension Paths {
    func sourceInfo(_ id: BookID) -> URL { book(id).appendingPathComponent("Source.json") }
    func digests(_ id: BookID) -> URL { book(id).appendingPathComponent("Checksums.json") }

    func pageSource(_ id: BookID) throws -> Book {
        let data = try Data(contentsOf: sourceInfo(id))
        let source = try JSONDecoder().decode(Book.self, from: data).checked(for: id)
        guard source.pages.allSatisfy({ page in
            switch page.image {
            case .remote(_,false): id.remote != nil
            case .bundled: if case .sample = id { true } else { false }
            default: false
            }
        }) else { throw ShelfError.invalidBook }
        return source
    }

    /// Only the private, profile-scoped book directory can supply local pages.
    func availablePages(_ id: BookID, total: Int) -> OfflineCoverage {
        let names = (try? FileManager.default.contentsOfDirectory(atPath: book(id).path)) ?? []
        let pages = names.compactMap { name -> Int? in
            guard name.hasSuffix(".page"), let number = Int(name.dropLast(5)), name == "\(number).page" else { return nil }
            return number
        }
        return OfflineCoverage(total: total, saved: Set(pages))
    }

    func mixedBook(_ id: BookID, coverage: OfflineCoverage) throws -> Book {
        var source = try (try? pageSource(id)) ?? localBook(id)
        guard source.pages.count == coverage.total else { throw ShelfError.invalidBook }
        for i in source.pages.indices {
            let page = source.pages[i]
            if coverage.saved.contains(page.number) {
                let file = Artwork.stored(id,page.number)
                source.pages[i] = ComicPage(number: page.number, width: page.width, height: page.height, image: file, thumbnail: file)
            } else { source.pages[i].offlineMissing = true }
        }
        return source
    }
}

/// A replaced PNG can still decode. Validate the exact bytes handed to the
/// renderer, page actions, public CBZ copy and export. Keep at most one book's
/// index in memory, invalidating it on atomic replacements and repairs.
struct StoredPageReader: Sendable {
    private struct FileStamp: Equatable, Sendable {
        let inode: UInt64
        let modified: Date
        let size: Int

        static func read(_ url: URL, limit: Int) throws -> Self? {
            let values: [FileAttributeKey:Any]
            do { values = try FileManager.default.attributesOfItem(atPath: url.path) }
            catch let error as CocoaError where error.code == .fileReadNoSuchFile || error.code == .fileNoSuchFile { return nil }
            guard values[.type] as? FileAttributeType == .typeRegular,
                  let number = values[.systemFileNumber] as? NSNumber,
                  let size = values[.size] as? NSNumber, (1...limit).contains(size.intValue),
                  let modified = values[.modificationDate] as? Date else { throw ShelfError.badOfflinePage }
            return Self(inode: number.uint64Value,modified: modified,size: size.intValue)
        }
    }

    private struct Stamp: Equatable, Sendable {
        let directory: URL
        let manifest: FileStamp?
        let index: FileStamp?
    }

    private struct Manifest: Decodable {
        struct Header: Decodable { let contentKey: String?; let pageCount: Int }
        let card: Header
    }

    private var stamp: Stamp?
    private var sums: [Int:String] = [:]

    static func key(_ sums: [Int:String], count: Int) throws -> String {
        guard (1...Limits.pageCount).contains(count), sums.count == count else { throw ShelfError.badOfflinePage }
        var hash = SHA256()
        for number in 1...count {
            guard let encoded = sums[number], let digest = Data(base64Encoded: encoded),
                  digest.count == SHA256.Digest.byteCount else { throw ShelfError.badOfflinePage }
            hash.update(data: digest)
        }
        return Data(hash.finalize()).base64EncodedString()
    }

    static func checksums(_ directory: URL) throws -> [Int:String] {
        var reader = StoredPageReader()
        try reader.refresh(directory)
        return reader.sums
    }

    private mutating func refresh(_ directory: URL) throws {
        let manifest = directory.appendingPathComponent("Book.json")
        let index = directory.appendingPathComponent("Checksums.json")
        let current = try Stamp(directory: directory,manifest: FileStamp.read(manifest,limit: Limits.archiveBytes),
                                index: FileStamp.read(index,limit: Limits.pageCount * 128))
        guard stamp != current else { return }
        let values: [Int:String]
        if current.index != nil {
            guard let decoded = try? JSONDecoder().decode([Int:String].self,from: Data(contentsOf: index)),
                  decoded.count <= Limits.pageCount else { throw ShelfError.badOfflinePage }
            values = decoded
        } else { values = [:] }
        // 1.4 books lack a fingerprint. A 1.5 full book must never silently
        // downgrade to that format if the checksum file disappears.
        if current.manifest != nil {
            guard let card = try? JSONDecoder().decode(Manifest.self,from: Data(contentsOf: manifest)).card else {
                throw ShelfError.badOfflinePage
            }
            if let expected = card.contentKey, try Self.key(values,count: card.pageCount) != expected {
                throw ShelfError.badOfflinePage
            }
        }
        stamp = current
        sums = values
    }

    mutating func read(_ directory: URL, number: Int) throws -> Data {
        try refresh(directory)
        let page = directory.appendingPathComponent("\(number).page")
        guard try FileStamp.read(page,limit: Limits.imageBytes) != nil else { throw ShelfError.badOfflinePage }
        let bytes = try Data(contentsOf: page,options: .mappedIfSafe)
        if let expected = sums[number], Data(SHA256.hash(data: bytes)).base64EncodedString() != expected {
            throw ShelfError.badOfflinePage
        }
        return bytes
    }
}

extension LocalBooks {
    func read(_ id: BookID, coverage: OfflineCoverage) throws -> Book {
        try paths.mixedBook(id, coverage: coverage)
    }

    func prepareSpace(_ pages: Int, archive: Bool) throws {
        let amount = Int64(min(max(1,pages),Limits.pageCount)) * (archive ? 524288 : 262144)
        try OfflineCapacity.require(at: paths.root, bytes: min(amount,Int64(Limits.archiveBytes)))
    }

    func coverage(_ id: BookID, total: Int) -> OfflineCoverage {
        paths.availablePages(id, total: total)
    }

    private func expected(_ id: BookID) throws -> [Int:String] {
        try StoredPageReader.checksums(paths.book(id))
    }

    private func validFiles(_ id: BookID, count: Int, checksums: inout [Int:String]) throws -> OfflineCoverage {
        let candidate = paths.availablePages(id, total: count)
        var verified = Set<Int>()
        for n in candidate.saved {
            try Task.checkCancellation()
            let url = paths.page(id,n)
            autoreleasepool {
                guard let info = try? url.resourceValues(forKeys: [.isRegularFileKey,.isSymbolicLinkKey,.fileSizeKey]),
                      info.isRegularFile == true, info.isSymbolicLink != true, (info.fileSize ?? 0) <= Limits.imageBytes,
                      let bytes = try? Data(contentsOf: url, options: .mappedIfSafe),
                      (try? PictureCodec.info(bytes, verify: true)) != nil else { return }
                let digest = Data(SHA256.hash(data: bytes)).base64EncodedString()
                guard checksums[n] == nil || checksums[n] == digest else { return }
                checksums[n] = digest
                verified.insert(n)
            }
        }
        return OfflineCoverage(total: count,saved: verified)
    }

    func inspect(_ id: BookID, total: Int) throws -> OfflineCoverage {
        var sums: [Int:String]
        do { sums = try expected(id) }
        catch ShelfError.badOfflinePage { return OfflineCoverage(total: total,saved: []) }
        return try validFiles(id,count: total,checksums: &sums)
    }

    /// Rebuild a missing page index locally, but only if *every* page and
    /// the original whole-book fingerprint still agree. Never adopt a new
    /// digest for a replacement image simply because that image decodes.
    func restoreIndexIfNeeded(_ id: BookID) throws -> Card? {
        guard let book = try? paths.localBook(id), let key = book.card.contentKey else { return nil }
        do { _ = try expected(id); return nil }
        catch ShelfError.badOfflinePage {
            var sums = [Int:String]()
            let valid = try validFiles(id,count: book.pages.count,checksums: &sums)
            guard valid.complete, try StoredPageReader.key(sums,count: book.pages.count) == key else {
                throw ShelfError.differentEdition
            }
            try Task.checkCancellation()
            try JSONEncoder().encode(sums).write(to: paths.digests(id),options: .atomic)
            return book.card
        }
    }

    /// Resumable, sparse downloads. Page files are committed individually.
    /// Book.json remains the original, all-pages-present compatibility format.
    func saveRange(_ source: Book, from start: Int, images: ImagePipeline,
                   progress: @Sendable (Int,Int) -> Void) async throws -> (Card, OfflineCoverage) {
        let id = source.id
        var book = try source.checked(for: id)
        guard !id.isImport, id.folder == nil, book.pages.indices.contains(start-1) else { throw ShelfError.invalidBook }
        let count = book.pages.count, folder = paths.book(id)
        let previous = (try? paths.pageSource(id)) ?? (try? paths.localBook(id))
        if let previous {
            guard previous.pages.count == count,
                  previous.card.mediaID == nil || previous.card.mediaID == book.card.mediaID else {
                throw ShelfError.differentEdition
            }
            for (old,new) in zip(previous.pages, book.pages) {
                if case .remote = old.image, old.image != new.image { throw ShelfError.differentEdition }
            }
        }
        var sums = try expected(id)
        var valid = try validFiles(id,count: count,checksums: &sums).saved
        let pending = (start...count).filter { !valid.contains($0) }
        try prepareSpace(pending.count,archive: false)
        try FileManager.default.createDirectory(at: folder,withIntermediateDirectories: true)
        book.related = []
        book.favorited = nil
        try JSONEncoder().encode(book).write(to: paths.sourceInfo(id),options: .atomic)
        progress(valid.count,count)
        func checkpoint() throws {
            try JSONEncoder().encode(sums).write(to: paths.digests(id), options: .atomic)
        }
        do {
            for n in pending {
                try Task.checkCancellation()
                let data = try await images.original(book.pages[n-1].image, intent: .download)
                try Task.checkCancellation()
                _ = try PictureCodec.info(data,verify: true)
                let digest = Data(SHA256.hash(data: data)).base64EncodedString()
                // An existing verified page belongs to this edition. A repair
                // never silently mixes a new edition into the saved one.
                guard sums[n] == nil || sums[n] == digest else { throw ShelfError.differentEdition }
                try OfflineCapacity.require(at: paths.root, bytes: Int64(data.count))
                try data.write(to: paths.page(id,n),options: .atomic)
                sums[n] = digest
                valid.insert(n)
                if valid.count % 16 == 0 { try checkpoint() }
                progress(valid.count,count)
            }
            try checkpoint()
        } catch {
            try? checkpoint()
            throw error
        }
        let coverage = OfflineCoverage(total: count,saved: valid)
        if coverage.complete {
            var complete = try paths.mixedBook(id,coverage: coverage)
            complete.card.contentKey = try StoredPageReader.key(sums,count: count)
            try JSONEncoder().encode(complete).write(to: folder.appendingPathComponent("Book.json"),options: .atomic)
            return (complete.card, coverage)
        }
        return (book.card, coverage)
    }

    /// Imported books have no remote authority. Repair only from an intact,
    /// verified matching CBZ copy in the app's own public imports directory.
    func recoverImport(_ card: Card) throws -> OfflineCoverage {
        let id = card.id
        guard id.isImport else { throw ShelfError.invalidBook }
        let copy = paths.imports.appendingPathComponent(Paths.copyName(card))
        try FolderAccess.checkArchiveCopy(copy)
        let archive = try ComicArchive(url: copy)
        guard archive.entries.count == card.pageCount else { throw ShelfError.differentEdition }
        let sums = (try? expected(id)) ?? [:]
        let manifest = try? paths.localBook(id)
        if manifest?.pages.count != card.pageCount || sums.count != card.pageCount ||
            (1...card.pageCount).contains(where: { sums[$0] == nil }) {
            return try rebuildImport(card, from: archive)
        }
        let coverage = try inspect(id, total: card.pageCount)
        for n in coverage.missing {
            try Task.checkCancellation()
            let page = try archive.contents(at: n-1)
            _ = try PictureCodec.info(page, verify: true)
            guard sums[n] == Data(SHA256.hash(data: page)).base64EncodedString() else { throw ShelfError.differentEdition }
        }
        for n in coverage.missing {
            try Task.checkCancellation()
            let page = try archive.contents(at: n-1)
            guard sums[n] == Data(SHA256.hash(data: page)).base64EncodedString() else { throw ShelfError.differentEdition }
            try OfflineCapacity.require(at: paths.root,bytes: Int64(page.count))
            try page.write(to: paths.page(id,n),options: .atomic)
        }
        return try inspect(id,total: card.pageCount)
    }
}
