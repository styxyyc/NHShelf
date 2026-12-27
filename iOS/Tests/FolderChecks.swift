import Foundation
#if canImport(NHShelf)
@testable import NHShelf
#endif

extension Checks {
    static func folderIdentity() throws {
        func sample(_ scope: String) throws -> MountIdentity {
            let xml = try PropertyListSerialization.data(fromPropertyList:
                ["Entitlements": ["application-identifier": "TEAMID1234." + scope]], format: .xml, options: 0)
            return MountIdentity(identifier: "dev.nhshelf.reader", profile: Data([0x30, 0x82]) + xml + Data([0, 0]))
        }
        try check(try sample("dev.nhshelf.reader").matches == true, "explicit profile identifier")
        try check(try sample("dev.nhshelf.*").matches == true, "wildcard prefix")
        try check(try sample("*").matches == true, "universal wildcard")
        try check(try sample("dev.nhshelf.other").matches == false, "different profile")
        try check(try sample("dev.nh.*").matches == false, "dot boundary")
        try check(MountIdentity(identifier: "dev.nhshelf.reader", profile: nil).matches == nil, "absent profile")
        try check(MountIdentity(identifier: "dev.nhshelf.reader", profile: Data("not a profile".utf8)).matches == nil,
                  "unreadable profile is inconclusive")
    }

    @MainActor static func cloudFolders() async throws {
        let fm = FileManager.default
        let temp = fm.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? fm.removeItem(at: temp) }
        let root = temp.appendingPathComponent("书库")
        let pages = root.appendingPathComponent("图集")
        try fm.createDirectory(at: pages, withIntermediateDirectories: true)
        for name in [".甲.cbz.icloud", ".乙.zip.icloud", "图集/.1.jpg.icloud", "图集/.2.png.icloud", ".隐藏.cbz"] {
            try Data().write(to: root.appendingPathComponent(name))
        }
        let scan = try await FolderScanner().index(url: root, in: [])
        try check(Set(scan.cards.map(\.title)) == ["甲", "乙", "图集"], "cloud placeholders indexed without reading contents: \(scan.cards.map(\.title))")
        try check(scan.cards.allSatisfy { $0.mountedSource?.cloudOnly == true }, "identify remote works")
        let page = try SampleArt.bundled.data(0)
        let sample = temp.appendingPathComponent("fixture.cbz")
        try ComicArchive.write(to: sample, count: 1) { _ in (page, "png") }
        let archive = try Data(contentsOf: sample)
        let calls = temp.appendingPathComponent("requests")
        try fm.createDirectory(at: calls, withIntermediateDirectories: true)
        let mounted = MountedBooks(folders: [scan.folder]) { file in
            let name = file.lastPathComponent
            try Data().write(to: calls.appendingPathComponent(name), options: .withoutOverwriting)
            guard ["甲.cbz", "1.jpg"].contains(name) else { throw URLError(.notConnectedToInternet) }
            try (name == "甲.cbz" ? archive : page).write(to: file, options: .withoutOverwriting)
        }
        let images = ImagePipeline(paths: Paths(profile: .guest, sandbox: temp), catalog: DemoCatalog(), mounted: mounted)
        for card in scan.cards {
            do {
                _ = try await images.picture(card.cover, pixels: 640)
                throw CheckFailure(description: "cover fetched a remote book")
            } catch ShelfError.cloudOnly {}
        }
        try check(try fm.contentsOfDirectory(atPath: calls.path).isEmpty, "zero downloads during browsing")
        let first = scan.cards.first { $0.title == "甲" }!
        let other = scan.cards.first { $0.title == "乙" }!
        let photos = scan.cards.first { $0.title == "图集" }!
        let book = try await mounted.open(first)
        try check(try await images.original(book.pages[0].image) == page, "read materialized file")
        _ = try await images.picture(first.cover, pixels: 640)
        let opened = try await mounted.open(photos)
        try check(try fm.contentsOfDirectory(atPath: calls.path) == ["甲.cbz"], "only selected archive, no header downloads")
        try check(try await images.original(opened.pages[0].image) == page, "download selected image")
        try check(try Set(fm.contentsOfDirectory(atPath: calls.path)) == ["甲.cbz", "1.jpg"], "no sibling files or directories")
        let fresh = try await FolderScanner().index(replacing: scan.folder, in: [scan.folder])
        try check(Set(fresh.cards.map(\.id)) == Set(scan.cards.map(\.id)) && fresh.cards.count == 3, "no duplicate after hydration")
        do {
            _ = try await mounted.open(other)
            throw CheckFailure(description: "offline cloud file unexpectedly opened")
        } catch ShelfError.cloudOnly {}
        try check(try await images.original(first.cover) == page, "offline book does not break folder access")
    }

    @MainActor static func folders() async throws {
        let fm = FileManager.default
        let temp = fm.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? fm.removeItem(at: temp) }
        let root = temp.appendingPathComponent("外部目录", isDirectory: true)
        let photos = root.appendingPathComponent("分卷/第 2 卷", isDirectory: true)
        let next = root.appendingPathComponent("分卷/第 10 卷.cbz")
        let empty = temp.appendingPathComponent("空目录", isDirectory: true)
        try fm.createDirectory(at: photos, withIntermediateDirectories: true)
        try fm.createDirectory(at: empty, withIntermediateDirectories: true)
        let a = try SampleArt.bundled.data(0)
        let b = try SampleArt.bundled.data(1)
        let xml = "<ComicInfo><Writer>River Studio</Writer><Web>https://nhentai.net/g/123456/</Web></ComicInfo>"
        try Data(xml.utf8).write(to: photos.appendingPathComponent("ComicInfo.xml"))
        try a.write(to: photos.appendingPathComponent("2.png"))
        try b.write(to: photos.appendingPathComponent("10.png"))
        try a.write(to: root.appendingPathComponent("封面.png"))
        try a.write(to: root.appendingPathComponent(".ignore.png"))
        try a.write(to: temp.appendingPathComponent("outside.png"))
        try fm.createSymbolicLink(at: root.appendingPathComponent("link.png"), withDestinationURL: temp.appendingPathComponent("outside.png"))
        try ComicArchive.write(to: next, count: 2) { ($0 == 1 ? a : b, "png") }
        let originalArchive = try Data(contentsOf: next)
        let paths = Paths(profile: .guest, sandbox: temp)
        let disk = DiskShelf(paths: paths)
        let store = ShelfStore(profile: .guest, service: DemoCatalog(), disk: disk, library: try await disk.open(demo: false))
        store.indexing = true
        try check(await !store.indexFolder(root) && store.notice != nil, "manual choice must not be silently dropped during refresh")
        store.indexing = false
        store.notice = nil
        let fake = temp.appendingPathComponent("目录.cbz", isDirectory: true)
        try fm.createDirectory(at: fake, withIntermediateDirectories: true)
        try a.write(to: fake.appendingPathComponent("1.png"))
        try expectError(.unsupportedArchive) { try FolderAccess.checkArchiveCopy(fake) }
        try expectError(.unsupportedArchive) { try FolderAccess.checkArchiveCopy(root.appendingPathComponent("封面.png")) }
        try FolderAccess.checkArchiveCopy(next)
        try check(await store.indexFolder(root), "mount first folder \(store.notice?.title ?? "")")
        try check(await !store.indexFolder(root), "cannot mount same folder twice")
        store.notice = nil
        let cards = store.library.items(.device).map(\.card)
        guard let folder = store.library.folders.first,
              let pictures = cards.first(where: { $0.title == "第 2 卷" }),
              let archive = cards.first(where: { $0.title == "第 10 卷" }),
              let cover = cards.first(where: { $0.title == "外部目录" }) else {
            throw CheckFailure(description: "incomplete directory scan")
        }
        try check(cards.count == 3 && cover.pageCount == 1 && pictures.pageCount == 2, "group by directory, skip hidden and symlinks")
        for query in ["River Studio", "#123456"] {
            try check(store.library.shelf(.device, folder: folder.id, query: query, sort: .title).first?.card.id == pictures.id,
                      "sidecar searchable before opening")
        }
        try check(store.library.nextInFolder(after: pictures)?.id == archive.id, "natural sibling order")
        let children = store.library.shelf(.device, folder: folder.id, query: "", sort: .title, directory: ["分卷"])
        try check(children.map(\.card.id) == [pictures.id, archive.id], "filter works by parent directory")
        try check(store.library.shelf(.device, folder: folder.id, query: "分卷", sort: .recent).count == 2,
                  "search includes relative paths")
        var firstVolume = pictures, secondVolume = archive, lastVolume = cover
        firstVolume.title = "第一卷"
        secondVolume.title = "第二卷"
        lastVolume.title = "第十一卷"
        try check([lastVolume, secondVolume, firstVolume].sorted(by: Card.titleAscending).map(\.title) ==
                  ["第一卷", "第二卷", "第十一卷"], "Chinese volume order independent of the system locale")
        try check(try await store.images.original(pictures.cover) == a, "2 before 10")
        let book = try await store.book(archive.id)
        let size = try PictureCodec.info(a)
        try check(book.pages.count == 2 && book.pages[0].width == size.width && book.pages[0].height == size.height, "archive header probe")
        try check(try await store.images.original(book.pages[1].image) == b, "mounted archive is lossless")
        try check(try await store.book(pictures.id).pages.first?.width == size.width, "image folder header probe")
        store.record(pictures, page: 2)
        store.bookmark(pictures, page: 2)
        store.library.markFavorite(pictures, true)
        store.enqueue(pictures)
        try check(store.library.transfers.isEmpty && store.library[pictures.id]?.downloaded == false, "mount is not a download")
        try check(try fm.contentsOfDirectory(atPath: paths.books.path).isEmpty, "no copied book")
        try expectError(.folderChanged) { _ = try FolderAccess.child(["..", "outside.png"], of: root) }
        try expectError(.folderChanged) { _ = try FolderAccess.child(["link.png"], of: root) }
        try check(await store.indexFolder(empty), "empty folder supports future additions")
        await store.clearCache()
        await store.deactivate()

        let second = DiskShelf(paths: paths)
        let reopened = ShelfStore(profile: .guest, service: DemoCatalog(), disk: second, library: try await second.open(demo: false))
        try check(reopened.library.folders.count == 2, "multiple persisted mounts")
        try check(try await reopened.images.original(pictures.cover) == a, "resolve bookmark on cold start after cache purge")
        try b.write(to: photos.appendingPathComponent("1.png"), options: .atomic)
        await reopened.refreshFolders(manual: true)
        let changed = reopened.library[pictures.id]
        try check(changed?.card.pageCount == 3 && changed?.page == 2 && changed?.bookmarks == [2] && changed?.favorite == true,
                  "same path updates metadata and keeps state")
        try check(changed?.card.cover != pictures.cover, "new content invalidates old artwork")
        if let changed { try check(try await reopened.images.original(changed.card.cover) == b, "cover refresh") }
        var revoked = folder
        revoked.bookmark = Data([0, 1, 2])
        try check(await !reopened.indexFolder(replacing: revoked, automatic: true), "permission failure")
        try check(reopened.library[pictures.id]?.page == 2 && reopened.folderErrors[folder.id] != nil,
                  "permission failure cannot remove indexed books")
        try check(await reopened.indexFolder(root, replacing: revoked), "re-authorize")
        try check(reopened.folderErrors[folder.id] == nil, "clear permission issue")
        await reopened.unmount(folder)
        reopened.library.markFavorite(cover, true)
        try check(reopened.library[cover.id] == nil, "stale menu cannot recreate an unmounted title")
        try check(reopened.library.items(.device).isEmpty && reopened.library.items(.favorites).isEmpty, "detached items hidden")
        do {
            _ = try await reopened.images.original(cover.cover)
            throw CheckFailure(description: "detached folder still readable")
        } catch ShelfError.folderAccess {}
        try check(try Data(contentsOf: next) == originalArchive, "unmount preserves original")
        try check(await reopened.indexFolder(root), "mount again")
        try check(reopened.library[pictures.id]?.bookmarks == [2], "restore annotations when remounted")
        await reopened.deactivate()
        let other = try await DiskShelf(paths: Paths(profile: .account(11), sandbox: temp)).open(demo: false)
        try check(other.folders.isEmpty && other.entries.isEmpty, "mount isolated by profile")

        // A file selected in Files grants access to that archive only, never its parent.
        let zip = root.appendingPathComponent("单本.ZIP")
        try originalArchive.write(to: zip)
        let scanner = FolderScanner()
        for url in [next, zip] {
            let single = try await scanner.index(url: url, in: [])
            guard single.cards.count == 1, let card = single.cards.first, let source = card.mountedSource else {
                throw CheckFailure(description: "one selected archive is exactly one book")
            }
            let saved = try JSONDecoder().decode(FolderMount.self, from: JSONEncoder().encode(single.folder))
            let mounted = MountedBooks(folders: [saved])
            try check(try await mounted.open(card).pages.count == 2, "read a single archive after restoring its bookmark")
            try check(try await mounted.data(source, number: 2) == b, "read only the selected archive")
            let sibling = MountedSource(folder: source.folder, path: ["other.cbz"], kind: .archive, revision: source.revision)
            do {
                _ = try await mounted.data(sibling, number: 1)
                throw CheckFailure(description: "a single archive bookmark cannot grant sibling access")
            } catch ShelfError.folderChanged {}
            let refreshed = try await scanner.index(replacing: saved, in: [saved])
            try check(refreshed.cards.first?.id == card.id, "refresh preserves single archive identity")
            try check(try Data(contentsOf: url) == originalArchive, "original archive remains untouched")
        }
    }
}
