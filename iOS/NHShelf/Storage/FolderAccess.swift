import Foundation

/// iOS directory and single-archive permissions come from the Files picker. Bookmarks are
/// resolved for each operation. Neither live scopes nor absolute child URLs
/// are kept in a manifest, and this type has no write operations.
enum FolderAccess {
    static func checkArchiveCopy(_ url: URL) throws {
        guard url.isFileURL, ["zip", "cbz"].contains(url.pathExtension.lowercased()),
              let v = try? url.resourceValues(forKeys: [.isRegularFileKey, .isDirectoryKey, .isSymbolicLinkKey, .isAliasFileKey]),
              v.isRegularFile == true, v.isDirectory == false, v.isSymbolicLink != true, v.isAliasFile != true
        else { throw ShelfError.unsupportedArchive }
    }

    static func resolve(_ folder: FolderMount) throws -> (url: URL, stale: Bool) {
        var stale = false
        guard let url = try? URL(resolvingBookmarkData: folder.bookmark, options: [.withoutUI],
                                 relativeTo: nil, bookmarkDataIsStale: &stale), url.isFileURL else {
            throw ShelfError.folderAccess
        }
        return (url, stale)
    }

    static func scoped<T>(_ root: URL, _ operation: (URL, Bool) throws -> T) throws -> T {
        try Task.checkCancellation()
        guard root.isFileURL else { throw ShelfError.folderAccess }
        let granted = root.startAccessingSecurityScopedResource()
        defer { if granted { root.stopAccessingSecurityScopedResource() } }
        #if os(iOS)
        // URLs inside our own container (including isolated XCTest fixtures)
        // don't carry a sandbox extension.
        if !granted {
            let home = URL(fileURLWithPath: NSHomeDirectory()).resolvingSymlinksInPath().path
            guard root.resolvingSymlinksInPath().path.hasPrefix(home + "/") else { throw ShelfError.folderAccess }
        }
        #endif
        let attrs = try? root.resourceValues(forKeys: [.isDirectoryKey, .isRegularFileKey, .isSymbolicLinkKey, .isAliasFileKey])
        let archive = attrs?.isRegularFile == true && ["cbz", "zip"].contains(root.pathExtension.lowercased())
        guard attrs?.isDirectory == true || archive, attrs?.isSymbolicLink != true, attrs?.isAliasFile != true else {
            throw ShelfError.folderAccess
        }
        return try operation(root, archive)
    }

    static func coordinated<T>(_ url: URL, metadataOnly: Bool = false, _ read: (URL) throws -> T) throws -> T {
        try Task.checkCancellation()
        var coordinatorError: NSError?
        var output: Result<T, Error>?
        let options: NSFileCoordinator.ReadingOptions = metadataOnly ? [.withoutChanges, .immediatelyAvailableMetadataOnly] : .withoutChanges
        NSFileCoordinator().coordinate(readingItemAt: url, options: options, error: &coordinatorError) { item in
            output = Result {
                try Task.checkCancellation()
                let attributes = try item.resourceValues(forKeys: [.isSymbolicLinkKey, .isAliasFileKey])
                guard attributes.isSymbolicLink != true, attributes.isAliasFile != true else { throw ShelfError.folderAccess }
                return try read(item)
            }
        }
        guard coordinatorError == nil, let output else { throw ShelfError.folderAccess }
        return try output.get()
    }

    static func child(_ path: [String], of root: URL) throws -> URL {
        var result = root
        for (index, part) in path.enumerated() {
            guard !part.isEmpty, !part.hasPrefix("."), !part.contains("/"), !part.contains("\0"),
                  !part.contains("\\"), part != "__MACOSX" else { throw ShelfError.folderChanged }
            result.appendPathComponent(part, isDirectory: index + 1 < path.count)
            if let attributes = try? result.resourceValues(forKeys: [.isSymbolicLinkKey, .isAliasFileKey]) {
                guard attributes.isSymbolicLink != true, attributes.isAliasFile != true else { throw ShelfError.folderChanged }
            } else if index + 1 != path.count || !hasPlaceholder(result) { throw ShelfError.folderChanged }
        }
        return result
    }

    static let keys: Set<URLResourceKey> = [.isSymbolicLinkKey, .isAliasFileKey, .isRegularFileKey,
        .isDirectoryKey, .isPackageKey, .fileSizeKey, .contentModificationDateKey, .isHiddenKey,
        .isUbiquitousItemKey, .ubiquitousItemDownloadingStatusKey]

    static func hasPlaceholder(_ url: URL) -> Bool {
        let stub = url.deletingLastPathComponent().appendingPathComponent(".\(url.lastPathComponent).icloud", isDirectory: false)
        guard let attrs = try? stub.resourceValues(forKeys: [.isRegularFileKey, .isAliasFileKey, .isSymbolicLinkKey]) else { return false }
        return attrs.isRegularFile == true && attrs.isAliasFile != true && attrs.isSymbolicLink != true
    }

    // A File Provider can expose the actual filename and size before the
    // content is resident. Never open a file merely to determine its state.
    static func needsDownload(_ url: URL, _ attrs: URLResourceValues) -> Bool {
        if attrs.ubiquitousItemDownloadingStatus == .notDownloaded { return true }
        if attrs.isUbiquitousItem == true && attrs.ubiquitousItemDownloadingStatus == nil { return true }
        var info = stat()
        return url.withUnsafeFileSystemRepresentation { path in
            guard let path, lstat(path, &info) == 0 else { return true }
            return info.st_flags & UInt32(SF_DATALESS) != 0
        }
    }

    struct Item {
        let url: URL
        let attrs: URLResourceValues
        let placeholder: Bool
        var remote: Bool { placeholder || FolderAccess.needsDownload(url, attrs) }
    }

    static func children(_ url: URL) throws -> [Item] {
        let urls = try FileManager.default.contentsOfDirectory(at: url, includingPropertiesForKeys: Array(keys))
        let names = Set(urls.map(\.lastPathComponent))
        return try urls.compactMap { file -> Item? in
            try Task.checkCancellation()
            let name = file.lastPathComponent
            let stub = name.hasPrefix(".") && name.hasSuffix(".icloud")
            guard stub || !name.hasPrefix(".") else { return nil }
            let values = try file.resourceValues(forKeys: keys)
            guard values.isSymbolicLink != true, values.isAliasFile != true else { return nil }
            if stub {
                let original = String(name.dropFirst().dropLast(".icloud".count))
                guard values.isRegularFile == true, !original.isEmpty, !original.hasPrefix("."),
                      !names.contains(original) else { return nil }
                return Item(url: url.appendingPathComponent(original, isDirectory: false), attrs: values, placeholder: true)
            }
            return values.isHidden == true ? nil : Item(url: file, attrs: values, placeholder: false)
        }.sorted { $0.url.lastPathComponent.localizedStandardCompare($1.url.lastPathComponent) == .orderedAscending }
    }

    static func fileVersion(_ url: URL, _ attrs: URLResourceValues) -> String {
        let name = url.lastPathComponent
        return "\(name.utf8.count):\(name):\(attrs.fileSize ?? 0):\(attrs.contentModificationDate?.timeIntervalSince1970 ?? 0)"
    }
}

/// Scans metadata only. Page bytes are fetched by MountedBooks on demand.
/// Keep scans off the reader actor so refreshing a large folder does not stall page turns.
actor FolderScanner {
    func index(url: URL? = nil, replacing old: FolderMount? = nil, in folders: [FolderMount],
               existing: [String: Entry] = [:]) throws -> FolderIndex {
        let selection: (url: URL, stale: Bool)
        if let url { selection = (url, true) }
        else if let old { selection = try FolderAccess.resolve(old) }
        else { throw ShelfError.folderAccess }
        return try FolderAccess.scoped(selection.url) { root, archive in
            if let old, (old.singleArchive == true) != archive { throw ShelfError.folderChanged }
            let fingerprint = root.standardizedFileURL.resolvingSymlinksInPath().path.cacheID
            let id = old?.id ?? fingerprint
            guard !folders.contains(where: {
                $0.id != old?.id && ($0.id == id || $0.fingerprint == fingerprint)
            }) else { throw ShelfError.duplicateFolder }
            let bookmark: Data
            if !selection.stale, let old { bookmark = old.bookmark }
            else {
                guard let data = try? root.bookmarkData(options: .minimalBookmark, includingResourceValuesForKeys: nil,
                                                       relativeTo: nil) else { throw ShelfError.folderAccess }
                bookmark = data
            }
            let name = root.lastPathComponent.isEmpty ? "文件夹" : root.lastPathComponent
            let index = try FolderAccess.coordinated(root, metadataOnly: true) { location in
                let folder = FolderMount(id: id, name: name, bookmark: bookmark, fingerprint: fingerprint,
                                         scanned: Date(), count: 0, skipped: 0, singleArchive: archive ? true : nil)
                return try scan(location, folder: folder)
            }
            // Coordinate file reads only after releasing the metadata-only directory read.
            var cards = index.restoringIdentities(existing).cards
            for i in cards.indices {
                try Task.checkCancellation()
                guard let source = cards[i].mountedSource, source.kind == .archive, source.cloudOnly != true else { continue }
                if let cached = existing[cards[i].id.key]?.unedited, cached.cover == cards[i].cover,
                   cached.archiveIndexed == true, cached.archiveKey != nil {
                    let identity = cards[i].fileIdentity
                    cards[i] = cached
                    cards[i].fileIdentity = identity
                    continue
                }
                do {
                    let file = archive ? root : try FolderAccess.child(source.path, of: root)
                    let listing = try FolderAccess.coordinated(file) { url in
                        let attrs = try url.resourceValues(forKeys: FolderAccess.keys)
                        guard attrs.isRegularFile == true, !FolderAccess.needsDownload(url, attrs),
                              FolderAccess.fileVersion(url, attrs).cacheID == source.revision else { throw ShelfError.folderChanged }
                        return try ComicArchive(url: url)
                    }
                    cards[i].pageCount = listing.entries.count
                    cards[i].archiveKey = listing.listingKey
                    listing.metadata?.apply(to: &cards[i])
                    cards[i].archiveIndexed = true
                } catch {
                    // Inaccessible or damaged archives must not hide their siblings.
                    try Task.checkCancellation()
                }
            }
            return FolderIndex(folder: index.folder, cards: cards)
        }
    }

    private func scan(_ root: URL, folder: FolderMount) throws -> FolderIndex {
        var folder = folder
        var pending: [(URL, [String])] = []
        var cards: [Card] = []
        var seen = Set<BookID>()
        func add(_ path: [String], _ title: String, _ kind: MountedSource.Kind, _ revision: String, _ count: Int, remote: Bool) throws {
            let source = MountedSource(folder: folder.id, path: path, kind: kind, revision: revision.cacheID, cloudOnly: remote ? true : nil)
            let id = source.id
            guard seen.insert(id).inserted else { throw ShelfError.folderChanged }
            var card = Card(id: id, title: title, cover: .mounted(source, 1), pageCount: count)
            // Only stat already local entries inside the coordinated directory.
            // Creation time limits accidental inode reuse after deleting a file.
            if !remote {
                let file = folder.singleArchive == true ? root : path.reduce(root) { $0.appendingPathComponent($1) }
                if let values = try? FileManager.default.attributesOfItem(atPath: file.path),
                   let device = values[.systemNumber] as? NSNumber,
                   let inode = values[.systemFileNumber] as? NSNumber, inode.uint64Value > 0,
                   let birth = values[.creationDate] as? Date {
                    card.fileIdentity = "\(device)/\(inode)/\(birth.timeIntervalSince1970)".cacheID
                }
            }
            cards.append(card)
        }
        if folder.singleArchive == true {
            let attrs = try root.resourceValues(forKeys: FolderAccess.keys)
            guard attrs.isRegularFile == true else { throw ShelfError.folderChanged }
            guard (attrs.fileSize ?? 0) <= Limits.archiveBytes else { throw ShelfError.oversized }
            try add([folder.name], root.deletingPathExtension().lastPathComponent, .archive,
                    FolderAccess.fileVersion(root, attrs), 0, remote: FolderAccess.needsDownload(root, attrs))
        } else { pending.append((root, [])) }
        while let (directory, path) = pending.popLast() {
            try Task.checkCancellation()
            guard path.count <= 128 else { throw ShelfError.oversized }
            var versions = [String]()
            var totalBytes = 0
            var pageNames = [String]()
            var cloudPages = false
            var metadata: ComicMetadata?
            for entry in try FolderAccess.children(directory) {
                try Task.checkCancellation()
                let item = entry.url
                let name = item.lastPathComponent
                if name == "__MACOSX" || name.contains("\\") { continue }
                let attrs = entry.attrs
                if attrs.isDirectory == true {
                    if attrs.isPackage != true { pending.append((item, path + [name])) }
                    continue
                }
                guard attrs.isRegularFile == true else { continue }
                let ext = item.pathExtension.lowercased()
                let size = attrs.fileSize ?? 0
                if name.lowercased() == "comicinfo.xml", size <= ComicMetadata.limit, !entry.remote {
                    if let file = try? FileHandle(forReadingFrom: item) {
                        defer { try? file.close() }
                        if let data = try? file.read(upToCount: ComicMetadata.limit + 1) { metadata = ComicMetadata(data) }
                    }
                } else if ComicArchive.extensions.contains(ext) {
                    guard size <= Limits.imageBytes else { folder.skipped += 1; continue }
                    if entry.remote { cloudPages = true }
                    pageNames.append(name)
                    versions.append(FolderAccess.fileVersion(item, attrs))
                    totalBytes += size
                } else if ["cbz", "zip"].contains(ext) {
                    guard size <= Limits.archiveBytes else { folder.skipped += 1; continue }
                    try add(path + [name], item.deletingPathExtension().lastPathComponent, .archive,
                            FolderAccess.fileVersion(item, attrs), 0, remote: entry.remote)
                }
            }
            if !versions.isEmpty {
                if versions.count > Limits.pageCount || totalBytes > Limits.archiveBytes { folder.skipped += 1 }
                else {
                    let revision = cloudPages ? pageNames.joined(separator: "\0") : versions.joined(separator: "\n")
                    try add(path, path.last ?? folder.name, .images, revision, versions.count, remote: cloudPages)
                    metadata?.apply(to: &cards[cards.count - 1])
                }
            }
        }
        folder.count = cards.count
        folder.scanned = Date()
        return FolderIndex(folder: folder, cards: cards)
    }
}
