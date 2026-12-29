import Foundation
import CryptoKit

actor LocalBooks {
    let paths: Paths

    init(paths: Paths) { self.paths = paths }

    func read(_ id: BookID) throws -> Book { try paths.localBook(id) }

    func installSample(_ source: Book, progress: @Sendable (Double) -> Void) throws -> Book {
        try install(source.card, count: source.pages.count) { index in
            guard case .bundled(let tile) = source.pages[index].image else { throw ShelfError.invalidBook }
            let data = try self.paths.samples.data(tile)
            progress(Double(index + 1) / Double(source.pages.count))
            return data
        }
    }

    func installArchive(_ url: URL, card: Card? = nil, title: String? = nil) throws -> Book {
        let file = try FileHandle(forReadingFrom: url)
        defer { try? file.close() }
        let archive = try ComicArchive(url: url, file: file)
        if let expected = card?.pageCount, expected > 0, expected != archive.entries.count {
            throw ShelfError.corruptArchive
        }
        var header = card ?? newCard(title: title ?? url.deletingPathExtension().lastPathComponent)
        archive.metadata?.apply(to: &header)
        header.archiveKey = archive.listingKey
        return try install(header, count: archive.entries.count, original: url) { try ComicArchive.contents(archive.entries[$0], from: file) }
    }

    private func newCard(title: String) -> Card {
        let id = BookID.local(UUID())
        return Card(id: id, title: title.isEmpty ? "本机作品" : title, cover: .stored(id, 1), pageCount: 0)
    }

    /// A missing private directory, checksum list or index needs a fresh
    /// manifest. Never infer identity from a filename or the number of pages.
    func rebuildImport(_ card: Card, from archive: ComicArchive) throws -> OfflineCoverage {
        guard case .local(let uuid) = card.id, card.contentKey != nil else { throw ShelfError.differentEdition }
        let fm = FileManager.default
        let stage = paths.staging.appendingPathComponent(UUID().uuidString + ".unpacking")
        defer { try? fm.removeItem(at: stage) }
        let ready = Paths(profile: paths.profile, sandbox: stage)
        try ready.prepare()
        _ = try install(card, count: archive.entries.count, rebuilding: ready) { try archive.contents(at: $0) }
        try Task.checkCancellation()
        let journal = try RecoveryJournal(paths: paths,targets: [.book(uuid)])
        do {
            try journal.replace(paths: paths,source: ready,installIdentity: {})
        } catch {
            try RecoveryJournal.recover(paths)
            throw error
        }
        return paths.availablePages(card.id,total: card.pageCount)
    }

    private func install(_ card: Card, count: Int, original: URL? = nil, rebuilding: Paths? = nil,
                         load: (Int) throws -> Data) throws -> Book {
        guard (1...Limits.pageCount).contains(count) else { throw ShelfError.oversized }
        let fm = FileManager.default
        let destination = (rebuilding ?? paths).book(card.id)
        if fm.fileExists(atPath: destination.path) { return try paths.localBook(card.id) }
        let temp = paths.staging.appendingPathComponent(UUID().uuidString + ".unpacking")
        try fm.createDirectory(at: temp, withIntermediateDirectories: true)
        defer { try? fm.removeItem(at: temp) }
        var pages = [ComicPage]()
        var fingerprint = SHA256()
        var digests = [Int:String]()
        try prepareSpace(count,archive: false)
        var size = 0
        for index in 0..<count {
            try Task.checkCancellation()
            let page: ComicPage = try autoreleasepool {
                let data = try load(index)
                size += data.count
                guard size <= Limits.archiveBytes else { throw ShelfError.oversized }
                let info = try PictureCodec.info(data, verify: true)
                let digest = Data(SHA256.hash(data: data))
                fingerprint.update(data: digest)
                digests[index+1] = digest.base64EncodedString()
                try data.write(to: temp.appendingPathComponent("\(index + 1).page"), options: .atomic)
                let artwork = Artwork.stored(card.id, index + 1)
                return ComicPage(number: index + 1, width: info.width, height: info.height,
                                 image: artwork, thumbnail: artwork)
            }
            pages.append(page)
        }
        var local = card
        // Retain the original cover for online titles. ShelfStore prefers the
        // local first page while the copy exists, including after a cold launch.
        if card.id.isImport { local.cover = .stored(card.id, 1) }
        local.pageCount = count
        local.contentKey = Data(fingerprint.finalize()).base64EncodedString()
        if let width = pages.map(\.width).sorted().dropFirst(count/2).first { local.definition = "\(width) px" }
        let result = Book(card: local, pages: pages)
        try JSONEncoder().encode(result).write(to: temp.appendingPathComponent("Book.json"), options: .atomic)
        try JSONEncoder().encode(digests).write(to: temp.appendingPathComponent("Checksums.json"), options: .atomic)
        try Task.checkCancellation()
        if rebuilding != nil {
            guard local.contentKey == card.contentKey else { throw ShelfError.differentEdition }
        } else if card.id.isImport {
            try Self.makeCopy(result, from: temp, original: original, paths: paths)
        }
        try fm.moveItem(at: temp, to: destination)
        return result
    }

    // The visible file is portable. Keep the validated page cache private so
    // edits in Files cannot change an active reader or its saved identity.
    static func makeCopy(_ book: Book, from directory: URL, original: URL? = nil, paths: Paths,
                         permission: CachePrivacy? = nil, ticket: Int? = nil) throws {
        let fm = FileManager.default
        let target = paths.imports.appendingPathComponent(Paths.copyName(book.card))
        guard !fm.fileExists(atPath: target.path) else { return }
        try fm.createDirectory(at: paths.imports, withIntermediateDirectories: true)
        let temp = paths.staging.appendingPathComponent(UUID().uuidString + ".cbz")
        defer { try? fm.removeItem(at: temp) }
        if let original {
            try FolderAccess.checkArchiveCopy(original)
            try fm.copyItem(at: original, to: temp)
        } else {
            var reader = StoredPageReader()
            try ComicArchive.write(to: temp, count: book.pages.count) { n in
                let bytes = try reader.read(directory,number: n)
                return (bytes, try PictureCodec.info(bytes).ext)
            }
        }
        try Task.checkCancellation()
        guard permission?.permits(ticket) != false else { throw CancellationError() }
        try fm.moveItem(at: temp, to: target)
    }

    // External URLs exist only for the coordinated read. No persistent security scope or bookmarks.
    private func coordinated<T>(_ url: URL, read: (URL) throws -> T) throws -> T {
        let allowed = url.startAccessingSecurityScopedResource()
        defer { if allowed { url.stopAccessingSecurityScopedResource() } }
        var error: NSError?
        var outcome: Result<T, Error>?
        NSFileCoordinator().coordinate(readingItemAt: url, options: .withoutChanges, error: &error) { local in
            outcome = Result { try read(local) }
        }
        if let error { throw error }
        guard let outcome else { throw ShelfError.disk }
        return try outcome.get()
    }

    private func readImage(_ url: URL) throws -> Data {
        let attrs = try url.resourceValues(forKeys: [.fileSizeKey, .isSymbolicLinkKey, .isRegularFileKey])
        guard attrs.isRegularFile == true, attrs.isSymbolicLink != true else { throw ShelfError.invalidImage }
        guard (attrs.fileSize ?? 0) <= Limits.imageBytes else { throw ShelfError.oversized }
        return try Data(contentsOf: url, options: .mappedIfSafe)
    }

    func importImages(_ urls: [URL]) throws -> Book {
        let sorted = urls.sorted { $0.lastPathComponent.localizedStandardCompare($1.lastPathComponent) == .orderedAscending }
        guard let first = sorted.first else { throw ShelfError.emptyImport }
        return try install(newCard(title: first.deletingPathExtension().lastPathComponent), count: sorted.count) { index in
            try self.coordinated(sorted[index]) { try self.readImage($0) }
        }
    }

    func importFile(_ url: URL, archiveOnly: Bool = false) throws -> Book {
        try coordinated(url) { local in
            if archiveOnly { try FolderAccess.checkArchiveCopy(local) }
            let attrs = try local.resourceValues(forKeys: [.isDirectoryKey, .isSymbolicLinkKey])
            guard attrs.isSymbolicLink != true else { throw ShelfError.unsupportedArchive }
            if attrs.isDirectory == true {
                var files: [URL] = []
                let keys: [URLResourceKey] = [.isRegularFileKey, .isSymbolicLinkKey]
                guard let enumerator = FileManager.default.enumerator(at: local, includingPropertiesForKeys: keys,
                    options: [.skipsHiddenFiles, .skipsPackageDescendants]) else { throw ShelfError.disk }
                for case let file as URL in enumerator {
                    try Task.checkCancellation()
                    let values = try file.resourceValues(forKeys: Set(keys))
                    if values.isSymbolicLink == true { enumerator.skipDescendants(); continue }
                    if values.isRegularFile == true && ComicArchive.extensions.contains(file.pathExtension.lowercased()) {
                        files.append(file)
                        if files.count > Limits.pageCount { throw ShelfError.oversized }
                    }
                }
                guard !files.isEmpty else { throw ShelfError.emptyImport }
                files.sort { $0.path.localizedStandardCompare($1.path) == .orderedAscending }
                return try install(newCard(title: url.lastPathComponent), count: files.count) { index in
                    try self.readImage(files[index])
                }
            }
            return try installArchive(local, title: url.deletingPathExtension().lastPathComponent)
        }
    }

    func removeCopy(_ id: BookID) throws {
        let fm = FileManager.default
        let source = paths.book(id)
        // Until Library.json catches up, only a confirmed removal is
        // distinguishable from an accidentally lost private directory.
        if id.isImport { try Data().write(to: paths.removalReceipt(id), options: .atomic) }
        guard fm.fileExists(atPath: source.path) else { return }
        let retired = paths.staging.appendingPathComponent(UUID().uuidString + ".removing")
        // Rename first so a power loss during cleanup cannot expose half a book.
        // The source is always a private Books subdirectory, never a picker URL.
        do { try fm.moveItem(at: source, to: retired) }
        catch {
            if id.isImport { try? fm.removeItem(at: paths.removalReceipt(id)) }
            throw error
        }
        try? fm.removeItem(at: retired)
    }

    func clearExports() throws {
        let fm = FileManager.default
        for folder in try fm.contentsOfDirectory(at: paths.exports, includingPropertiesForKeys: nil) {
            try fm.removeItem(at: folder)
        }
    }

    func export(_ id: BookID) throws -> URL {
        let book = try paths.localBook(id)
        let directory = paths.exports.appendingPathComponent(UUID().uuidString)
        try FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true)
        let name = String(book.card.title.prefix(50)).components(separatedBy: CharacterSet(charactersIn: "/:\\\0"))
            .joined(separator: "-")
        let target = directory.appendingPathComponent(name.isEmpty ? "NHShelf" : name).appendingPathExtension("cbz")
        var reader = StoredPageReader()
        do {
            try ComicArchive.write(to: target, count: book.pages.count) { number in
                let bytes = try reader.read(self.paths.book(id),number: number)
                return (bytes, try PictureCodec.info(bytes).ext)
            }
        } catch {
            try? FileManager.default.removeItem(at: directory)
            throw error
        }
        return target
    }
}
