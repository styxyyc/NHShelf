import Foundation
import ImageIO

/// The bounded manifest cache stores relative file names or ZIP offsets, never
/// an open file, a security-scoped URL, or the contents of a comic.
actor MountedBooks {
    private enum Manifest {
        case images([String])
        case archive([ComicArchive.Entry], ComicMetadata?)
        var count: Int {
            switch self {
            case .images(let names): names.count
            case .archive(let entries, _): entries.count
            }
        }
    }
    private var folders: [FolderMount]
    private var recent: [(MountedSource, Manifest)] = []

    private let requestDownload: @Sendable (URL) throws -> Void

    init(folders: [FolderMount] = [], requestDownload: @escaping @Sendable (URL) throws -> Void = {
        try FileManager.default.startDownloadingUbiquitousItem(at: $0)
    }) {
        self.folders = folders
        self.requestDownload = requestDownload
    }

    // Check residency again on every access. Files can be evicted after a scan.
    private func readFile<T>(_ url: URL, allowDownload: Bool, _ read: (URL) throws -> T) throws -> T {
        let values = try? url.resourceValues(forKeys: FolderAccess.keys)
        let stub = values == nil && FolderAccess.hasPlaceholder(url)
        guard stub || (values?.isRegularFile == true && values?.isSymbolicLink != true && values?.isAliasFile != true)
            else { throw ShelfError.folderChanged }
        let remote = values.map { FolderAccess.needsDownload(url, $0) } ?? stub
        if remote {
            guard allowDownload else { throw ShelfError.cloudOnly }
            // Other File Providers materialize dataless files on a coordinated read.
            if stub || values?.isUbiquitousItem == true || values?.ubiquitousItemDownloadingStatus == .notDownloaded {
                do { try requestDownload(url) } catch { throw ShelfError.cloudOnly }
            }
        }
        do { return try FolderAccess.coordinated(url, read) }
        catch ShelfError.folderAccess where remote { throw ShelfError.cloudOnly }
    }

    func replaceFolders(_ folders: [FolderMount]) {
        self.folders = folders
        recent.removeAll()
    }

    private func access<T>(_ source: MountedSource, _ work: (URL) throws -> T) throws -> T {
        guard let folder = folders.first(where: { $0.id == source.folder }) else { throw ShelfError.folderAccess }
        let root = try FolderAccess.resolve(folder).url
        return try FolderAccess.scoped(root) { url, archive in
            guard archive == (folder.singleArchive == true) else { throw ShelfError.folderChanged }
            if archive {
                guard source.kind == .archive, source.path == [folder.name] else { throw ShelfError.folderChanged }
                return try work(url)
            }
            return try work(FolderAccess.child(source.path, of: url))
        }
    }

    private func manifest(_ source: MountedSource, at local: URL, handle: FileHandle? = nil) throws -> Manifest {
        var key = source
        if source.kind == .archive {
            let attrs = try local.resourceValues(forKeys: FolderAccess.keys)
            guard attrs.isRegularFile == true else { throw ShelfError.folderChanged }
            guard (attrs.fileSize ?? 0) <= Limits.archiveBytes else { throw ShelfError.oversized }
            let revision = FolderAccess.fileVersion(local, attrs).cacheID
            if source.cloudOnly == true {
                key = MountedSource(folder: source.folder, path: source.path, kind: .archive, revision: revision)
            } else if revision != source.revision { throw ShelfError.folderChanged }
        }
        // Sequential reads normally reuse the most recent verified manifest.
        if let last = recent.last, last.0 == key { return last.1 }
        if let i = recent.firstIndex(where: { $0.0 == key }) {
            let entry = recent.remove(at: i)
            recent.append(entry)
            return entry.1
        }
        let value: Manifest
        switch source.kind {
        case .archive:
            guard let handle else { throw ShelfError.corruptArchive }
            let archive = try ComicArchive(url: local, file: handle)
            value = .archive(archive.entries, archive.metadata)
        case .images:
            var names: [String] = []
            var versions: [String] = []
            for entry in try FolderAccess.children(local) where ComicArchive.extensions.contains(entry.url.pathExtension.lowercased()) {
                try Task.checkCancellation()
                let url = entry.url
                let attrs = entry.attrs
                guard attrs.isRegularFile == true, attrs.isSymbolicLink != true, attrs.isAliasFile != true,
                      !url.lastPathComponent.contains("\\"), (attrs.fileSize ?? 0) <= Limits.imageBytes else { continue }
                names.append(url.lastPathComponent)
                versions.append(FolderAccess.fileVersion(url, attrs))
                guard names.count <= Limits.pageCount else { throw ShelfError.oversized }
            }
            let signature = source.cloudOnly == true ? names.joined(separator: "\0") : versions.joined(separator: "\n")
            guard !names.isEmpty, signature.cacheID == source.revision else {
                throw ShelfError.folderChanged
            }
            value = .images(names)
        }
        recent.append((key, value))
        while recent.count > 24 || recent.reduce(0, { $0 + $1.1.count }) > 30_000 { recent.removeFirst() }
        return value
    }

    func data(_ source: MountedSource, number: Int, allowDownload: Bool = true) throws -> Data {
        guard (1...Limits.pageCount).contains(number) else { throw ShelfError.invalidBook }
        return try access(source) { location in
            switch source.kind {
            case .archive:
                return try readFile(location, allowDownload: allowDownload) { file in
                    let handle = try FileHandle(forReadingFrom: file)
                    defer { try? handle.close() }
                    guard case .archive(let entries, _) = try manifest(source, at: file, handle: handle),
                          entries.indices.contains(number - 1) else { throw ShelfError.folderChanged }
                    return try ComicArchive.contents(entries[number - 1], from: handle)
                }
            case .images:
                let file = try FolderAccess.coordinated(location, metadataOnly: true) { directory in
                    guard case .images(let names) = try manifest(source, at: directory),
                          names.indices.contains(number - 1) else { throw ShelfError.folderChanged }
                    return try FolderAccess.child([names[number - 1]], of: directory)
                }
                return try readFile(file, allowDownload: allowDownload) { url in
                    let attrs = try url.resourceValues(forKeys: [.fileSizeKey, .isRegularFileKey])
                    guard attrs.isRegularFile == true, (attrs.fileSize ?? 0) <= Limits.imageBytes else {
                        throw ShelfError.oversized
                    }
                    let handle = try FileHandle(forReadingFrom: url)
                    defer { try? handle.close() }
                    guard let data = try handle.read(upToCount: Limits.imageBytes + 1),
                          data.count <= Limits.imageBytes else { throw ShelfError.invalidImage }
                    return data
                }
            }
        }
    }

    func open(_ card: Card, allowDownload: Bool = true) throws -> Book {
        guard let source = card.mountedSource, card.id == source.id else { throw ShelfError.invalidBook }
        return try access(source) { location in
            switch source.kind {
            case .archive:
                return try readFile(location, allowDownload: allowDownload) { file in
                    let archive = try FileHandle(forReadingFrom: file)
                    defer { try? archive.close() }
                    let listing = try manifest(source, at: file, handle: archive)
                    return try makeBook(card, source, listing, file, archive)
                }
            case .images:
                let listing = try FolderAccess.coordinated(location, metadataOnly: true) { try manifest(source, at: $0) }
                return try makeBook(card, source, listing, location, nil)
            }
        }
    }

    private func makeBook(_ card: Card, _ source: MountedSource, _ listing: Manifest, _ local: URL,
                          _ archive: FileHandle?) throws -> Book {
        var pages: [ComicPage] = []
        pages.reserveCapacity(listing.count)
        for i in 0..<listing.count {
            try Task.checkCancellation()
            let size: (Int, Int)? = try autoreleasepool {
                switch listing {
                case .images(let names):
                    let url = try FolderAccess.child([names[i]], of: local)
                    return try? readFile(url, allowDownload: false) { fileURL in
                        let file = try FileHandle(forReadingFrom: fileURL)
                        defer { try? file.close() }
                        return Self.dimensions(try file.read(upToCount: 16384))
                    }
                case .archive(let entries, _):
                    guard let archive else { throw ShelfError.corruptArchive }
                    return Self.dimensions(try ComicArchive.contents(entries[i], from: archive, headerOnly: true))
                }
            }
            let art = Artwork.mounted(source, i + 1)
            pages.append(ComicPage(number: i + 1, width: size?.0 ?? 2, height: size?.1 ?? 3, image: art, thumbnail: art))
        }
        var updated = card
        if case .archive(_, let metadata) = listing { metadata?.apply(to: &updated) }
        updated.pageCount = pages.count
        return try Book(card: updated, pages: pages).checked(for: card.id)
    }

    private static func dimensions(_ data: Data?) -> (Int, Int)? {
        guard let data, !data.isEmpty else { return nil }
        // A partial IDAT makes ImageIO report a PNG read error for every page.
        // Use IHDR for layout only. Leave EXIF orientation and full decoding to ImageIO.
        if data.count >= 33, data.starts(with: [137,80,78,71,13,10,26,10,0,0,0,13,73,72,68,82]),
           data.range(of: Data("eXIf".utf8)) == nil {
            let width = data[16..<20].reduce(0) { $0 * 256 + Int($1) }
            let height = data[20..<24].reduce(0) { $0 * 256 + Int($1) }
            guard (1...100_000).contains(width), (1...100_000).contains(height),
                  width * height <= 90_000_000 else { return nil }
            return (width, height)
        }
        let input = CGImageSourceCreateIncremental(nil)
        CGImageSourceUpdateData(input, data as CFData, false)
        guard let attributes = CGImageSourceCopyPropertiesAtIndex(input, 0, nil) as? [CFString: Any],
              let width = attributes[kCGImagePropertyPixelWidth] as? Int, (1...100_000).contains(width),
              let height = attributes[kCGImagePropertyPixelHeight] as? Int, (1...100_000).contains(height),
              width * height <= 90_000_000 else { return nil }
        let rotated = (5...8).contains(attributes[kCGImagePropertyOrientation] as? Int ?? 1)
        return rotated ? (height, width) : (width, height)
    }
}
