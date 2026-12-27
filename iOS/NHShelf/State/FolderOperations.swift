import Foundation

extension ShelfStore {
    @discardableResult
    func indexFolder(_ url: URL? = nil, replacing folder: FolderMount? = nil, automatic: Bool = false) async -> Bool {
        guard active, !Task.isCancelled else { return false }
        guard !indexing else {
            if !automatic { notice = Notice(title: "正在更新挂载目录，请稍后重试") }
            return false
        }
        indexing = true
        defer { indexing = false }
        do {
            let scan = try await scanner.index(url: url, replacing: folder, in: library.folders, existing: library.entries)
            try Task.checkCancellation()
            guard active else { return false }
            library.attach(scan)
            if library.explore.seed?.id.onDeviceOnly == true || library.explore.mode == .favorites { tastesChanged() }
            folderErrors[scan.folder.id] = nil
            await mounted.replaceFolders(library.folders)
            guard active else { return false }
            if url != nil, folder == nil {
                selectedFolder = scan.folder.id
                importRevision += 1
            }
            try await flush()
            return true
        } catch {
            guard active, !Task.isCancelled else { return false }
            if let folder { folderErrors[folder.id] = ShelfError.message(error) }
            if !automatic { report(error) }
            return false
        }
    }

    func refreshFolders(manual: Bool) async {
        guard manual || options.refreshFolders else { return }
        for folder in library.folders {
            guard active, !Task.isCancelled, !indexing else { return }
            if !manual, Date().timeIntervalSince(folder.scanned) < 300 { continue }
            await indexFolder(replacing: folder, automatic: true)
        }
    }

    func unmount(_ folder: FolderMount) async {
        guard active, !indexing else { return }
        indexing = true
        defer { indexing = false }
        library.detach(folder)
        tastesChanged()
        folderErrors[folder.id] = nil
        if selectedFolder == folder.id { selectedFolder = nil }
        await mounted.replaceFolders(library.folders)
        await images.memoryWarning()
        do { try await flush() } catch { report(error) }
    }
}
