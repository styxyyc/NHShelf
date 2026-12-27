import Foundation
#if canImport(NHShelf)
@testable import NHShelf
#endif

extension Checks {
    static func storage() async throws {
        let sandbox = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: sandbox) }
        let paths = Paths(profile: .demo, sandbox: sandbox)
        let xml = "<ComicInfo><Title>卷一</Title><Writer>阿良, 阿晴</Writer><Penciller>阿良</Penciller><Tags>旅行，星空</Tags></ComicInfo>"
        let metadata = ComicMetadata(Data(xml.utf8))
        var named = Card(id: .local(UUID()), title: "Title[123456]", cover: .bundled(0), pageCount: 1)
        ComicMetadata(Data("<ComicInfo><Tags>artist:River Studio,tag:Travel</Tags></ComicInfo>".utf8))?.apply(to: &named)
        try check(named.galleryNumber == 123456 && named.author == "River Studio" &&
                  named.tags.first?.siteQuery == "artist:\"river studio\"", "typed local author and bracketed gallery number")
        var local = Card(id: .local(UUID()), title: "book", cover: .bundled(0), pageCount: 1)
        metadata?.apply(to: &local)
        try check(local.tagSections.map(\.title) == ["作者", "标签"] && local.tagIDs.count == 4 &&
                  local.tagIDs.allSatisfy { $0 < 0 } && local.original == "卷一", "local labels are deduplicated and cannot be online IDs")
        var remote = Card(id: .site(1), title: "Remote", cover: .bundled(0), pageCount: 1)
        metadata?.apply(to: &remote)
        try check(remote.tags.isEmpty && remote.original == nil, "file metadata cannot overwrite a remote card")
        try check(ComicMetadata(Data(("<!DOCTYPE ComicInfo>" + xml).utf8)) == nil &&
                  ComicMetadata(Data(repeating: 65, count: ComicMetadata.limit + 1)) == nil &&
                  ComicMetadata(Data("<ComicInfo><Title>X".utf8)) == nil, "ignore malformed or oversized metadata")
        let disk = DiskShelf(paths: paths)
        let books = LocalBooks(paths: paths)
        var shelf = try await disk.open(demo: true)
        let sample = DemoCatalog.book(0)
        let installed = try await books.installSample(sample) { _ in }
        shelf.update(installed.card) { $0.downloaded = true; $0.card = installed.card; $0.bookmarks = [2,3] }
        shelf.record(installed.card, page: 3)
        try await disk.save(shelf, revision: 4)
        try await disk.save(Library(), revision: 3)
        let images = ImagePipeline(paths: paths, catalog: DemoCatalog())
        try await disk.clearLists()
        try await images.clear()
        let opened = try await DiskShelf(paths: paths).open(demo: false)
        try check(opened[sample.id]?.page == 3 && opened[sample.id]?.bookmarks == [2,3], "cold start after purge")
        let offline = try await LocalBooks(paths: paths).read(sample.id)
        let start = ContinuousClock.now
        let bitmap = try await images.picture(offline.pages[2].image, pixels: 1536)
        try check(bitmap.height == 1536 && bitmap.width == 1024, "offline read")
        print("演示数据 / 离线单页解码  \(start.duration(to: .now))")
        let exported = try await books.export(sample.id)
        let archive = try ComicArchive(url: exported)
        try check(archive.entries.count == 4, "export page count")
        let imported = try await books.installArchive(exported)
        try check(imported.pages.count == 4 && imported.id != sample.id, "CBZ import")
        for i in 1...4 {
            let expected = try Data(contentsOf: paths.page(sample.id, i))
            let restored = try Data(contentsOf: paths.page(imported.id, i))
            try check(expected == restored, "lossless roundtrip \(i)")
            try check(restored.count >= 16 && String(decoding: restored[12..<16], as: UTF8.self) == "IHDR",
                      "CBZ contains standard PNG data, without a platform-specific CgBI header")
        }
        var damaged = try Data(contentsOf: exported)
        damaged[65] ^= 1
        let url = sandbox.appendingPathComponent("broken.zip")
        try damaged.write(to: url)
        try expectError(.corruptArchive) { _ = try ComicArchive(url: url).contents(at: 0) }
        // Simulate termination after the directory rename but before the snapshot write.
        shelf.markFavorite(sample.card, true)
        shelf.update(imported.card) { $0.downloaded = true; $0.bookmarks = [1] }
        let secret = try AccessKey(UUID().uuidString)
        try await disk.enableBackup(key: secret)
        try await disk.save(shelf, revision: 5)
        let visible = paths.imports.appendingPathComponent(Paths.copyName(imported.card))
        try check(try Data(contentsOf: visible) == Data(contentsOf: exported), "original CBZ is preserved in Files")
        try await checkFolderBackup(paths: paths, shelf: shelf, card: imported.card, secret: secret)
        let encrypted = try Data(contentsOf: paths.portable)
        try check(encrypted.range(of: secret.data) == nil, "no plaintext API key in Files")
        let code = try await disk.recoveryCode()
        do {
            _ = try await PortableShelf.load(folder: paths.documents, code: Data(repeating: 0, count: 32).base64EncodedString())
            throw CheckFailure(description: "wrong code accepted")
        } catch ShelfError.badBackup {}
        let backup = try await PortableShelf.load(folder: paths.documents, code: code)
        let cleanPaths = Paths(profile: .demo, sandbox: sandbox.appendingPathComponent("reinstalled"))
        try cleanPaths.prepare()
        let replacement = LocalBooks(paths: cleanPaths)
        let recovered = try await replacement.restoreImports(backup, from: paths.documents)
        try check(backup.credential == secret.data && recovered[imported.id]?.bookmarks == [1] &&
                  recovered[sample.id]?.page == 3 && recovered[sample.id]?.downloaded == false,
                  "restore identity, key, bookmarks and reading progress")
        try check(try await replacement.read(imported.id).pages.count == 4, "restored CBZ is readable")
        try await books.removeCopy(sample.id)
        try await books.removeCopy(imported.id)
        let reloaded = DiskShelf(paths: paths)
        let cleaned = try await reloaded.open(demo: false)
        try check(cleaned[imported.id] == nil, "removed import must not be resurrected")
        let repeated = try await DiskShelf(paths: paths).open(demo: false)
        try check(repeated[imported.id] == nil,"repeated interruption keeps the confirmed removal")
        try await reloaded.save(cleaned,revision: 1)
        try check(!FileManager.default.fileExists(atPath: paths.removalReceipt(imported.id).path),
                  "remove the pending deletion marker only after snapshot commit")
        try check(cleaned[sample.id]?.downloaded == false && cleaned[sample.id]?.favorite == true
                  && cleaned[sample.id]?.bookmarks == [2,3] && cleaned[sample.id]?.page == 3
                  && cleaned[sample.id]?.card.cover == sample.card.cover, "removing a download retains source and progress")
        try check(FileManager.default.fileExists(atPath: exported.path), "picker source must remain untouched")
        let other = try await DiskShelf(paths: Paths(profile: .guest, sandbox: sandbox)).open(demo: false)
        try check(other.entries.isEmpty, "guest scope")
        #if os(macOS)
        let fixtures = URL(fileURLWithPath: FileManager.default.currentDirectoryPath).appendingPathComponent(".build")
        if FileManager.default.fileExists(atPath: fixtures.appendingPathComponent("deflate.cbz").path) {
            let deflated = try ComicArchive(url: fixtures.appendingPathComponent("deflate.cbz"))
            try check(deflated.entries.map(\.name) == ["2.png","10.png"], "numeric file order")
            let scan = try await FolderScanner().index(url: fixtures.appendingPathComponent("deflate.cbz"), in: [])
            var mounted = Library()
            var prior = scan.cards[0]
            prior.tags = []
            prior.tagIDs = []
            prior.pageCount = 0
            prior.archiveIndexed = nil
            mounted.attach(FolderIndex(folder: scan.folder, cards: [prior]))
            mounted.attach(scan)
            try check(mounted.shelf(.device, folder: nil, query: "月海", sort: .title).first?.card.id == prior.id,
                      "unopened archive searchable after upgrading an existing mount")
            let labeled = try await books.installArchive(fixtures.appendingPathComponent("deflate.cbz"))
            try check(labeled.card.original == "潮汐来信" && labeled.card.author == "月海" &&
                      labeled.card.languages == ["中文"] && labeled.card.tagSections.map(\.title) == ["作者", "类型", "语言", "标签", "系列", "出版"],
                      "deflated ComicInfo is indexed for offline search")
            try check(try deflated.contents(at: 0) == SampleArt.bundled.data(12), "deflated archive")
            try expectError(.unsupportedArchive) { _ = try ComicArchive(url: fixtures.appendingPathComponent("unsafe.zip")) }
        }
        #endif
    }
}

extension Checks {
    static func checkFolderBackup(paths: Paths, shelf: Library, card: Card, secret: AccessKey) async throws {
        let fm = FileManager.default
        let external = paths.root.deletingLastPathComponent().appendingPathComponent("外部备份")
        try fm.createDirectory(at: external, withIntermediateDirectories: true)
        let backup = FolderBackup(paths: paths, remember: { _, _ in })
        let key = Data(repeating: 7, count: 32)
        var snapshot = PortableShelf(profile: paths.profile.key, library: shelf, options: AppOptions(), credential: secret.data)
        let first = try snapshot.seal(using: key)
        do {
            try await backup.connect(paths.documents, key: key, encrypted: first, shelf: shelf)
            throw CheckFailure(description: "app-owned directory accepted as external backup")
        } catch ShelfError.backupInsideApp {}
        try await backup.connect(external, key: key, encrypted: first, shelf: shelf)
        let copy = external.appendingPathComponent("导入作品").appendingPathComponent(Paths.copyName(card))
        let index = external.appendingPathComponent(BackupEnvelope.filename)
        let initial = try Data(contentsOf: index)
        let stamp = try copy.resourceValues(forKeys: [.contentModificationDateKey]).contentModificationDate
        try check(try ComicArchive(url: copy).entries.count == card.pageCount, "folder backup contains CBZ")
        try check(initial.range(of: secret.data) == nil && initial.range(of: key) == nil, "encrypted external snapshot")
        let unlocked = try BackupEnvelope.unlock(initial, code: "", cached: { $0 == BackupEnvelope.header(key) ? key : nil })
        try check(unlocked.0.credential == secret.data, "automatic keychain unlock")
        do {
            _ = try BackupEnvelope.unlock(initial, code: "", cached: { _ in nil })
            throw CheckFailure(description: "backup opened without key")
        } catch ShelfError.needRecoveryCode {}
        let permission = CachePrivacy()
        let reopened = FolderBackup(paths: paths, privacy: permission, remember: { _, _ in })
        let lastWrite = await reopened.location?.lastSuccess
        let clock = ContinuousClock()
        let scheduled = clock.now
        snapshot.library.record(card, page: 2)
        let interim = try snapshot.seal(using: key)
        await reopened.schedule(key: key, encrypted: interim, shelf: snapshot.library)
        snapshot.library.record(card, page: 3)
        let expectedLatest = try snapshot.seal(using: key)
        await reopened.schedule(key: key, encrypted: expectedLatest, shelf: snapshot.library)
        try check(try Data(contentsOf:index) == initial,"back-to-back saves must be coalesced")
        let expectedFile = BackupEnvelope.header(key) + expectedLatest
        let interimFile = BackupEnvelope.header(key) + interim
        // A timer's deadline is not the completion of the file coordinator.
        // Observe the real automatic write, with no forced flush or retry.
        let deadline = scheduled.advanced(by:.seconds(7))
        while clock.now < deadline {
            let current = await reopened.location
            try check(current?.error == nil, "error during automatic save")
            let bytes = try Data(contentsOf:index)
            try check(bytes != interimFile, "the intermediate position was published")
            if current?.lastSuccess != lastWrite && bytes == expectedFile { break }
            try await Task.sleep(for:.milliseconds(35))
        }
        print("自动备份合并写入，含 2 秒等待",scheduled.duration(to:clock.now))
        let published = await reopened.location
        try check(try published?.lastSuccess != lastWrite && published?.error == nil &&
                  Data(contentsOf:index) == expectedFile,"automatic save did not publish the exact final snapshot")
        let latest = try await PortableShelf.load(folder: external, code: key.base64EncodedString())
        try check(latest.library[card.id]?.page == 3, "bookmark on restart and automatic coalesced save")
        try check(try copy.resourceValues(forKeys: [.contentModificationDateKey]).contentModificationDate == stamp,
                  "do not recopy unchanged CBZ")
        let saved = try Data(contentsOf: index)
        await reopened.schedule(key: key, encrypted: first, shelf: shelf)
        permission.set(true)
        await reopened.flush()
        try check(try Data(contentsOf: index) == saved, "private reading cancels pending publication")
        do {
            try await reopened.connect(external, key: key, encrypted: first, shelf: shelf)
            throw CheckFailure(description: "connection published while private")
        } catch is CancellationError {}
        await reopened.schedule(key: key, encrypted: first, shelf: shelf)
        permission.set(false)
        await reopened.flush()
        try check(try Data(contentsOf: index) == saved, "leaving private mode does not publish a stale snapshot")
        await reopened.schedule(key: key, encrypted: first, shelf: shelf)
        permission.set(true)
        permission.set(false)
        await reopened.flush()
        try check(try Data(contentsOf: index) == saved, "generation protects a fast privacy round trip")
        do {
            try await backup.connect(external, key: Data(repeating: 1, count: 32), encrypted: first, shelf: shelf)
            throw CheckFailure(description: "foreign backup overwritten")
        } catch ShelfError.backupConflict {}
        try await reopened.stop()
        await reopened.schedule(key: key, encrypted: first, shelf: shelf)
        await reopened.flush()
        try check(try Data(contentsOf: index) == saved, "stop preserves the last external backup")
        let old = CredentialVault.Record(account: Account(id: 12, username: "first"), secret: secret.data)
        var directory = try CredentialVault.Directory(data: PropertyListEncoder().encode(old))
        try check(try directory.credentials()?.0.id == 12, "existing account migrated")
        let second = Account(id: 24, username: "second")
        directory.select(second, key: try AccessKey("other-key"))
        directory.select(second, key: try AccessKey("renewed-key"))
        let roundTrip = try CredentialVault.Directory(data: PropertyListEncoder().encode(directory))
        try check(try roundTrip.credentials()?.1.data == Data("renewed-key".utf8) && roundTrip.records.count == 2,
                  "replace key without duplicating account")
        directory.forget(24)
        try check(try directory.credentials() == nil && directory.credentials(12)?.1.data == secret.data,
                  "logout does not erase other saved accounts")
    }
}
