import Foundation

/// Compile twice with the real sharing and storage code of each revision.
/// Each pass receives the same disposable key through stdin, never argv, disk or defaults.
@main struct UpgradeFixture {
    static func verify(_ assertion: Bool,_ message: String) throws {
        guard assertion else { throw CocoaError(.fileReadCorruptFile, userInfo:[NSLocalizedDescriptionKey:message]) }
    }

    static func main() async throws {
        let key = FileHandle.standardInput.readDataToEndOfFile()
        try verify(key.count == 32, "fixture key")
        let base = URL(fileURLWithPath:CommandLine.arguments[1],isDirectory:true)
        let root = base.appendingPathComponent("origin")
        let fm = FileManager.default
        let paths = Paths(profile:.demo,sandbox:root)
        let disk = DiskShelf(paths:paths)
        let local = LocalBooks(paths:paths)
        let folder = base.appendingPathComponent("只读挂载")
        let stamp = Date(timeIntervalSince1970:1_720_000_000)
        #if LEGACY_14
        try verify(!fm.fileExists(atPath:root.path), "a new fixture must not overwrite a library")
        var shelf = try await disk.open(demo:true)
        try fm.createDirectory(at:folder,withIntermediateDirectories:false)
        let archive = folder.appendingPathComponent("海风 第 1 卷.cbz")
        try ComicArchive.write(to:archive,count:6) { (try paths.samples.data($0 + 3),"png") }
        let index = try await FolderScanner().index(url:folder,in:[])
        shelf.attach(index)
        try verify(index.cards.count == 1,"mount")
        let mounted = index.cards[0]
        shelf.record(mounted,page:3,now:stamp)
        shelf[mounted.id]?.bookmarks = [2,4]
        let imported = try await local.importFile(archive)
        shelf.update(imported.card) { $0.downloaded = true; $0.bookmarks = [1,3,6] }
        shelf.record(imported.card,page:6,now:stamp)
        shelf.markFavorite(imported.card,true,now:stamp.addingTimeInterval(12))
        let downloaded = try await local.installSample(DemoCatalog.book(0)) { _ in }
        shelf.update(downloaded.card) { $0.downloaded = true; $0.readingSeconds = 912 }
        shelf.record(downloaded.card,page:2,lastVisible:3,now:stamp)
        shelf.transfers = [Transfer(card: DemoCatalog.card(2),state:.active,fraction:0.42),
                           Transfer(card: DemoCatalog.card(8),state:.paused,fraction:0.2)]
        shelf.recentSearches = ["海风", "星图"]
        shelf.settings.mode = .spread
        shelf.settings.order = .backward
        var override = shelf.settings
        override.mode = .continuous
        shelf[imported.id]?.preset = override
        if let preset = ReaderProfile("合成方案",settings:override,existing:[]) { shelf.readerProfiles = [preset] }
        shelf.explore.react(.like,now:stamp)
        shelf.shelfSection = .later
        shelf.lastTab = HomeTab.shelf.rawValue
        var options = AppOptions()
        options.appearance = "深色"
        options.accent = .ocean
        options.mutedFeedback = [.page]
        options.hapticStrength = 0.43
        try await disk.save(shelf,revision:1,options:options)
        let snapshot = PortableShelf(profile:paths.profile.key,library:shelf,options:options,credential:nil)
        let sealed = try snapshot.seal(using:key)
        try sealed.write(to:paths.portable,options:.withoutOverwriting)
        print("PASS  1.4.0 (5) 写入真实旧格式，含导入 CBZ、挂载凭据、离线样本、阅读方案、队列和带恢复码的加密备份")
        #else
        let code = key.base64EncodedString()
        let original = try Data(contentsOf:paths.portable)
        let old = try await PortableShelf.load(folder:paths.documents,code:code)
        try verify(old.inventory == nil && old.credential == nil,"legacy envelope")
        try verify(old.options.appearance == "深色" && old.options.accent == .ocean &&
                   old.options.mutedFeedback == [.page] && old.options.hapticStrength == 0.43,"device options")
        let audit = try await BackupAudit.verify(folder:paths.documents,code:code)
        try verify(audit.valid && audit.legacy && audit.verifiedImports == 1,"archive validation")
        var shelf = try await disk.open(demo:false)
        guard let imported = shelf.entries.values.first(where: { $0.card.id.isImport }),
              let mounted = shelf.entries.values.first(where: { $0.card.id.folder != nil }),
              let mount = shelf.folders.first else { throw ShelfError.invalidBook }
        let id = imported.card.id
        let tid = BookID.sample(0)
        let expected = old.library
        func checkMigration(_ shelf: Library) throws {
            try verify(shelf[id]?.completions == 1 && shelf[id]?.lastFinished == stamp &&
                       shelf[id]?.finished == true && shelf[id]?.bookmarks == [1,3,6],"completion")
            try verify(shelf[tid]?.page == 2 && shelf[tid]?.lastVisible == 3 && shelf[tid]?.finished == false &&
                       shelf[tid]?.readingSeconds == 912 && shelf[tid]?.downloaded == true,"spread")
            try verify(shelf[.sample(3)]?.page == 4 && shelf.currentFavoriteOrder == expected.currentFavoriteOrder &&
                       shelf.currentFavoriteOrder.count == 3 && shelf[id]?.favorite == true,"favorites")
            try verify(shelf.transfers.map(\.state) == [.paused,.paused] &&
                       shelf.transfers.map(\.fraction) == [0.42,0.2],"transfers")
            try verify(shelf.recentSearches == ["海风","星图"] && shelf.shelfSection == .later &&
                       shelf.lastTab == HomeTab.shelf.rawValue,"last screen")
            try verify(shelf.settings.mode == .spread && shelf.settings.order == .backward &&
                       shelf.readerProfiles.first?.name == "合成方案" &&
                       shelf[id]?.preset?.mode == .continuous,"settings")
            try verify(shelf.explore.votes == expected.explore.votes && !shelf.explore.votes.isEmpty &&
                       shelf.explore.deck == expected.explore.deck,"recommendations")
            try verify(shelf[mounted.card.id]?.page == 3 && shelf[mounted.card.id]?.bookmarks == [2,4],"mounted")
        }
        try checkMigration(shelf)
        let resolved = try FolderAccess.resolve(mount)
        try verify(resolved.url.resolvingSymlinksInPath().path == folder.resolvingSymlinksInPath().path,"bookmark")
        let refresh = try await FolderScanner().index(replacing:mount,in:shelf.folders,existing:shelf.entries)
        shelf.attach(refresh)
        try checkMigration(shelf)
        try await disk.save(shelf,revision:1,publish:false)
        for _ in 0..<2 {
            let next = DiskShelf(paths:paths)
            let again = try await next.open(demo:false)
            try checkMigration(again)
            try await next.save(again,revision:1,publish:false)
        }
        try verify(try await local.read(id).pages.count == 6,"imported book")
        try verify(try await local.read(tid).pages.count == 4,"sample download")
        try verify(try Data(contentsOf:paths.page(id,4)) == paths.samples.data(7),"import bytes")
        print("PASS  1.5.0 (6) 首次升级、挂载重扫、保存并两次重开。第 2–3 页、读完计次、书签、收藏顺序、触感、阅读覆盖、反馈、历史和两项队列保持")
        let other = base.appendingPathComponent("restored")
        let plan = try await RecoveryPlan.prepare(folder:paths.documents,code:code,sandbox:other)
        try verify(plan.reauthorize == 1 && plan.redownload == 1,"restore disclosure")
        _ = try await plan.commit()
        let recovered = try await DiskShelf(paths:plan.paths).open(demo:false)
        try verify(recovered[id]?.bookmarks == [1,3,6] && recovered[id]?.completions == 1 &&
                   recovered.currentFavoriteOrder == shelf.currentFavoriteOrder &&
                   recovered[id]?.downloaded == true && recovered[tid]?.downloaded != true,"restore state")
        try verify(try Data(contentsOf:plan.paths.page(id,6)) == paths.samples.data(9),"restored page")
        try verify(try Data(contentsOf:paths.portable) == original,"legacy file modified")
        print("PASS  1.4 旧恢复码校验、预览、恢复到另一空目录与离线页面逐字节抽验。原包未改，提示 1 项补下载、1 项需重新授权")
        #endif
    }
}
