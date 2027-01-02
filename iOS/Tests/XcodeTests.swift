#if os(iOS)
import XCTest
import SwiftUI
import UIKit
import WebKit
import UniformTypeIdentifiers
@testable import NHShelf

final class NHShelfTests: XCTestCase {
    @MainActor func testDetailPreviewContinuity() {
        typealias Key = DetailScreen.LoadKey
        let online = Key(id: .site(1), offline: nil, downloaded: false, missing: false, retry: 0)
        let partial = Key(id: .site(1), offline: OfflineCoverage(total: 4, saved: [2]),
                          downloaded: false, missing: false, retry: 0)
        let expanded = Key(id: .site(1), offline: OfflineCoverage(total: 4, saved: [2, 3]),
                           downloaded: false, missing: false, retry: 0)
        let complete = Key(id: .site(1), offline: nil, downloaded: true, missing: false, retry: 0)
        XCTAssertTrue(partial.canKeepPreview(from: online))
        XCTAssertTrue(expanded.canKeepPreview(from: partial))
        XCTAssertTrue(complete.canKeepPreview(from: expanded))
        XCTAssertFalse(partial.canKeepPreview(from: expanded))
        XCTAssertFalse(online.canKeepPreview(from: complete))
        XCTAssertFalse(online.canKeepPreview(from: partial))
        XCTAssertFalse(Key(id: .site(2), offline: nil, downloaded: false, missing: false, retry: 0)
            .canKeepPreview(from: online))
        XCTAssertFalse(Key(id: .site(1), offline: nil, downloaded: false, missing: true, retry: 1)
            .canKeepPreview(from: online))
    }

    @MainActor func testFollowRaces() async throws { try await Checks.followRaces() }
    @MainActor func testSyncSnapshots() async throws { try await Checks.syncSnapshots() }
    @MainActor func testResumeSyncAfterPrivacy() async throws { try await Checks.resumeSyncAfterPrivacy() }
    @MainActor func testRecoverImports() async throws { try await Checks.recoverImports() }
    @MainActor func testReadingIntentSync() async throws { try await Checks.readingIntentSync() }
    @MainActor func testEncryptedExchange() async throws { try await Checks.encryptedExchange() }
    @MainActor func testSyncMerge() async throws { try await Checks.syncMerge() }
    @MainActor func testRecovery() async throws { try await Checks.recovery() }
    @MainActor func testPrivateSession() async throws { try await Checks.privateSession() }
    @MainActor func testLockLifecycle() async throws { try await Checks.lockLifecycle() }
    @MainActor func testDownloadPriorities() async throws { try await Checks.downloadPriorities() }
    @MainActor func testOfflineRanges() async throws { try await Checks.offlineRanges() }
    @MainActor func testReadingQueues() async throws { try await Checks.readingQueues() }
    @MainActor func testVisualAids() async throws { try await Checks.visualAids() }
    @MainActor func testReviseDialogue() async throws { try await Checks.reviseDialogue() }
    @MainActor func testDifficultText() async throws { try await Checks.difficultText() }
    @MainActor func testLocalIdentity() async throws { try await Checks.localIdentity() }
    @MainActor func testFollowAndLists() async throws { try await Checks.followAndLists() }
    @MainActor func testVersionRelations() async throws { try await Checks.versionRelations() }
    @MainActor func testShelfContinuity() async throws { try await Checks.shelfContinuity() }
    @MainActor func testExploreContinuity() async throws { try await Checks.exploreContinuity() }
    @MainActor func testDirectoryAndPriority() async throws { try await Checks.directoryAndPriority() }
    @MainActor func testReadingContinuity() async throws { try await Checks.readingContinuity() }
    @MainActor func testWebsiteLoginSelection() async throws {
        let session = OfficialLoginSession()
        XCTAssertFalse(session.browser.configuration.websiteDataStore.isPersistent)
        XCTAssertTrue(OfficialLoginSession.canImport(OfficialLoginSession.settings))
        for address in ["https://nhentai.net/login", "https://nhentai.net/user/settings/fake",
                        "https://nhentai.net.evil.invalid/user/settings", "http://nhentai.net/user/settings",
                        "https://example.com@nhentai.net/user/settings", "https://nhentai.net:8443/user/settings"] {
            XCTAssertFalse(OfficialLoginSession.canImport(URL(string: address)))
        }
        for value in ["", "first second third", "https://example.com/not-a-key", String(repeating: "A", count: 513)] {
            XCTAssertFalse(OfficialLoginSession.validSelection(value))
        }
        let marker = UUID().uuidString
        XCTAssertTrue(OfficialLoginSession.validSelection(marker))
        let browser = session.browser
        let html = "<html><head><meta http-equiv='Content-Security-Policy' content=\"default-src 'none'\"></head><body><code>\(marker)</code></body></html>"
        browser.loadHTMLString(html, baseURL: OfficialLoginSession.settings)
        for _ in 0..<100 {
            if !browser.isLoading && browser.url != nil { break }
            try await Task.sleep(for: .milliseconds(50))
        }
        let empty = await session.selectedKey()
        XCTAssertNil(empty)
        _ = try await browser.evaluateJavaScript("const r=document.createRange(); r.selectNodeContents(document.querySelector('code')); window.getSelection().addRange(r);")
        let selected = await session.selectedKey()
        XCTAssertEqual(selected, marker)
        let unrelated = await session.issuedKey()
        XCTAssertNil(unrelated)
        _ = try await browser.evaluateJavaScript("""
            document.body.innerHTML = '<section>New API Key <input class="api-key" type="password" value="\(marker)"><code hidden>\(marker)</code></section>';
            """)
        let hidden = await session.issuedKey()
        XCTAssertNil(hidden)
        _ = try await browser.evaluateJavaScript("document.querySelector('code').hidden = false; void 0;")
        let issued = await session.issuedKey()
        XCTAssertEqual(issued, marker)
        _ = try await browser.evaluateJavaScript("document.querySelector('section').insertAdjacentHTML('beforeend','<code>\(UUID().uuidString)</code>')")
        let ambiguous = await session.issuedKey()
        XCTAssertNil(ambiguous)
        _ = try await browser.evaluateJavaScript("""
            document.body.innerHTML = '<section><button>Generate a new API key</button><code>\(marker)</code></section>';
            """)
        let old = await session.issuedKey()
        XCTAssertNil(old)
        _ = try await browser.evaluateJavaScript("""
            document.body.innerHTML = '<section>API Key created<input readonly value="\(marker)"></section>';
            """)
        let readonly = await session.issuedKey()
        XCTAssertEqual(readonly, marker)
    }

    func testLayoutAndNavigation() throws { try Checks.reading() }
    func testAPIBoundaries() async throws { try await Checks.network() }
    func testTranslationLayout() async throws { try await Checks.translationLayout() }
    func testPrintedText() async throws { try await Checks.recognizePage() }
    @MainActor func testRankingSourcesAndCache() async throws { try await Checks.rankings() }
    func testLanguageFlags() async throws { try await Checks.languageFlags() }
    @MainActor func testFlagAssetsAndSizing() throws {
        for region in "cn tw jp gb us kr es fr pt br de ru th it vn id ua il sa in kh ro gr tr cz".split(separator: " ") {
            let key = String(region)
            XCTAssertNotNil(UIImage(named: "Flag-" + key), key)
            for width in [CGFloat(15), 21] {
                let renderer = ImageRenderer(content: LanguageFlag(region: key, width: width))
                renderer.scale = 3
                let image = try XCTUnwrap(renderer.uiImage)
                XCTAssertEqual(image.size, CGSize(width: width, height: width * 2 / 3), key)
            }
        }
    }
    @MainActor func testDiscoveryCovers() async throws { try await Checks.discoveryCovers() }
    @MainActor func testReaderCache() async throws { try await Checks.pageCache() }
    @MainActor func testSlowPageReversal() async throws { try await Checks.slowPages() }
    @MainActor func testLargePageCacheAndZoom() async throws { try await Checks.largePages() }
    @MainActor func testReaderViewportPreloading() async throws { try await Checks.viewports() }
    #if DEBUG
    @MainActor func testSyncController() async throws {
        let fm = FileManager.default
        let base = fm.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? fm.removeItem(at: base) }
        let folder = base.appendingPathComponent("independent")
        try fm.createDirectory(at: folder, withIntermediateDirectories: true)
        let a = Paths(profile: .guest, sandbox: base.appendingPathComponent("phone"))
        let b = Paths(profile: .guest, sandbox: base.appendingPathComponent("tablet"))
        func make(_ paths: Paths) async throws -> ShelfStore {
            let disk = DiskShelf(paths: paths)
            return ShelfStore(profile: paths.profile,service: RangeCatalog(),disk: disk,
                              library: try await disk.open(demo:false))
        }
        let phone = try await make(a), pad = try await make(b)
        let card = Card(id: .site(188), title: "新卷", cover: .remote(path:"galleries/188/cover.jpg", thumbnail:true),pageCount:100)
        let id = card.id
        phone.record(card,page:38)
        try await phone.flush()
        await phone.readingSync.connect(phone,folder:folder,joining:false,code:"",history:true)
        let one = try XCTUnwrap(phone.readingSync.link)
        defer { one.secureItem.removeFixture() }
        XCTAssertNotNil(one.lastSuccess)
        let code = try phone.readingSync.code()
        await pad.readingSync.connect(pad,folder:folder,joining:true,code:code,history:true)
        let two = try XCTUnwrap(pad.readingSync.link)
        defer { two.secureItem.removeFixture() }
        XCTAssertEqual(pad.library[id]?.page,38)
        let original = try Data(contentsOf: b.syncConnection)
        pad.privateMode = true
        pad.record(card,page:88)
        await pad.readingSync.run(pad)
        XCTAssertEqual(try Data(contentsOf: b.syncConnection),original)
        pad.privateMode = false
        pad.read(card,at:100,preview:true)
        pad.record(card,page:100)
        await pad.readingSync.run(pad)
        pad.reader = nil
        XCTAssertEqual(pad.library[id]?.page,38)
        pad.bookmark(card,page:4)
        pad.record(card,page:5)
        await pad.readingSync.run(pad)
        phone.bookmark(card,page:8)
        await phone.readingSync.run(phone)
        XCTAssertEqual(phone.library[id]?.page,5)
        XCTAssertEqual(phone.library[id]?.bookmarks,[4,8])
        await pad.deactivate()
        let restart = try await make(b)
        await restart.readingSync.foreground(restart)
        await restart.readingSync.run(restart)
        XCTAssertEqual(restart.readingSync.link?.replica.device,two.replica.device)
        XCTAssertEqual(restart.library[id]?.bookmarks,[4,8])
        restart.library[id]?.bookmarks.remove(4)
        await restart.readingSync.run(restart)
        await phone.readingSync.run(phone)
        XCTAssertEqual(phone.library[id]?.bookmarks,[8])
        await restart.readingSync.stop()
        await phone.readingSync.stop()
        XCTAssertNil(try one.secureItem.read())
        XCTAssertNil(try two.secureItem.read())
        await restart.deactivate()
        await phone.deactivate()
    }

    func testAutomaticBackupUnlock() async throws {
        let fm = FileManager.default
        let root = fm.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        let app = root.appendingPathComponent("first-install")
        let external = root.appendingPathComponent("independent")
        defer { try? fm.removeItem(at: root) }
        try fm.createDirectory(at: external, withIntermediateDirectories: true)
        let disk = DiskShelf(paths: Paths(profile: .guest, sandbox: app))
        var library = try await disk.open(demo: false)
        try await disk.enableBackup(key: nil)
        let code = try await disk.recoveryCode()
        let raw = try XCTUnwrap(Data(base64Encoded: code))
        let item = BackupEnvelope.item(BackupEnvelope.header(raw))
        XCTAssertNil(try item.read())
        defer { item.removeFixture() }
        try await disk.selectBackup(external, shelf: library, options: AppOptions())
        let available = await disk.backup.location?.automaticUnlock
        XCTAssertEqual(available, true)
        library.recentSearches = ["fixture"]
        try await disk.save(library, revision: 1)
        await disk.backup.flush()
        try fm.removeItem(at: app)
        let restored = try await PortableShelf.load(folder: external, code: "")
        XCTAssertEqual(restored.library.recentSearches, ["fixture"])
    }
    #endif

    func testLocalLibraryAndArchives() async throws { try await Checks.storage() }
    @MainActor func testMountedFolders() async throws {
        XCTAssertEqual(MountPicker.directory.contentTypes, [.folder])
        XCTAssertTrue(MountPicker.add.contentTypes.contains(.folder))
        for kind in [MountPicker.add, .directory, .archive] { XCTAssertFalse(kind.asCopy) }
        XCTAssertTrue(MountPicker.importArchive.asCopy)
        XCTAssertFalse(MountPicker.importArchive.contentTypes.contains { UTType.folder.conforms(to: $0) })
        for ext in ["cbz", "zip"] {
            let type = try XCTUnwrap(UTType(filenameExtension: ext))
            for kind in [MountPicker.add, .archive, .importArchive] {
                XCTAssertTrue(kind.contentTypes.contains { type.conforms(to: $0) }, "Files must enable .\(ext)")
            }
        }
        try await Checks.folders()
    }
    func testMountIdentity() throws { try Checks.folderIdentity() }
    @MainActor func testCloudFolders() async throws { try await Checks.cloudFolders() }
    @MainActor func testShelfTransitions() async throws { try await Checks.state() }
    @MainActor func testStableFavoriteOrder() async throws { try await Checks.favoriteOrder() }
    func testRepeatedFavoriteSync() throws { try Checks.repeatedFavoriteSync() }
    func testRecommendationRules() throws { try Checks.recommendationRules() }
    @MainActor func testRemovedCandidates() async throws { try await Checks.removedCandidates() }
    @MainActor func testDetachedCandidate() async throws { try await Checks.detachedCandidate() }
    @MainActor func testRecommendationOrigins() async throws { try await Checks.recommendationOrigins() }
    @MainActor func testSavedWeeklyRanks() async throws { try await Checks.savedWeeklyRanks() }
    @MainActor func testInterruptedFavorites() async throws { try await Checks.interruptedFavorites() }
    @MainActor func testRankingMidnight() async throws { try await Checks.rankingTransitions(.midnight) }
    @MainActor func testRankingOffline() async throws { try await Checks.rankingTransitions(.offline) }
    @MainActor func testRankingRefresh() async throws { try await Checks.rankingTransitions(.refresh) }
    @MainActor func testRankingAppend() async throws { try await Checks.rankingTransitions(.append) }
    @MainActor func testRankingTags() async throws { try await Checks.rankingTransitions(.tags) }
    @MainActor func testQueueFlow() async throws { try await Checks.queueFlow() }
    @MainActor func testFirstFavoritePage() async throws { try await Checks.firstFavoritePage() }
    @MainActor func testSourceRaces() async throws { try await Checks.sourceRaces() }
    func testRecommendationCache() async throws { try await Checks.recommendationCache() }
    @MainActor func testPreferencesAndPrivacy() async throws { try await Checks.preferences() }
    @MainActor func testCoverCommands() async throws {
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: root) }
        let card = Card(id: .site(4018), title: "试读本", cover: .bundled(1), pageCount: 24)
        let next = DemoCatalog.card(2)
        var library = Library()
        library.record(card, page: 6)
        library.markFavorite(card, true)
        let store = ShelfStore(profile: .demo, service: DemoCatalog(),
                               disk: DiskShelf(paths: Paths(profile: .demo, sandbox: root)), library: library)
        let navigation = BookNavigation()
        func menu() -> BookMenu {
            BookMenu(card: card, store: store, details: { navigation.show(card) }, source: ReadingSequence([card, next]))
        }
        let book = menu()
        XCTAssertEqual(book.link?.absoluteString, "https://nhentai.net/g/4018/")
        XCTAssertEqual(book.read.title, "继续阅读")
        XCTAssertEqual(book.primary.map(\.title), ["查看详情","固定到继续阅读","从继续阅读隐藏","以这本书探索",
                                                  "取消收藏","加入书单","加入待读","下载"])
        XCTAssertEqual(book.more.map(\.title), ["从头阅读","无痕阅读","标为读完","标为未读"])
        let commands = [book.read] + book.primary + book.more
        XCTAssertEqual(Set(commands.map(\.id)).count, commands.count)
        XCTAssertTrue(commands.allSatisfy(\.enabled))
        try XCTUnwrap(commands.first { $0.id == "details" }).perform()
        XCTAssertEqual(navigation.path.count, 1)
        book.read.perform()
        XCTAssertEqual(store.reader?.page, 6)
        XCTAssertEqual(store.reader?.next?.id, next.id)
        store.reader = nil
        try XCTUnwrap(commands.first { $0.id == "restart" }).perform()
        XCTAssertEqual(store.reader?.page, 1)
        XCTAssertEqual(store.reader?.next?.id, next.id)
        store.reader = nil
        try XCTUnwrap(commands.first { $0.id == "pin" }).perform()
        XCTAssertTrue(menu().primary.contains { $0.title == "取消固定" })
        try XCTUnwrap(commands.first { $0.id == "hide" }).perform()
        XCTAssertFalse(menu().primary.contains { $0.id == "pin" })
        XCTAssertTrue(menu().primary.contains { $0.title == "恢复到继续阅读" })
        try XCTUnwrap(commands.first { $0.id == "later" }).perform()
        XCTAssertTrue(menu().primary.contains { $0.title == "移出待读" })
        store.library[card.id]?.downloaded = true
        XCTAssertFalse(menu().primary.contains { $0.id == "download" })
        store.privateMode = true
        let hidden = menu()
        XCTAssertEqual(hidden.read.title, "阅读")
        XCTAssertFalse(hidden.primary.contains { ["hide","pin"].contains($0.id) })
        XCTAssertEqual(hidden.more.map(\.id), ["private"])
        hidden.read.perform()
        XCTAssertEqual(store.reader?.privateReading, true)
        XCTAssertEqual(store.reader?.page, 1)
        store.reader = nil
        store.privateMode = false
        XCTAssertEqual(store.library[card.id]?.page, 6)
        XCTAssertNil(BookMenu(card: next, store: store, details: {}, source: nil).link)
        await store.deactivate()
    }
    @MainActor func testExtendedTagLayout() throws {
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: root) }
        let store = ShelfStore(profile: .demo, service: DemoCatalog(),
                               disk: DiskShelf(paths: Paths(profile: .demo, sandbox: root)), library: DemoCatalog.initialLibrary)
        var card = DemoCatalog.card(4)
        card.title = String(repeating: "一个带有长标题的测试作品 ", count: 6)
        card.original = String(repeating: "Summer collection ", count: 5)
        card.tags.append(Tag(id: 950, type: "artist", name: String(repeating: "LongAuthor", count: 9), count: 45202))
        for id in 960...984 { card.tags.append(Tag(id: id, type: "tag", name: "测试标签 \(id)")) }
        for (width, type) in [(CGFloat(440), DynamicTypeSize.large), (410, .accessibility3), (820, .xxxLarge),
                              (956, .accessibility5), (1180, .large)] {
            let content = VStack {
                DetailHero(card: card)
                TagRows(card: card, detail: true).padding(.horizontal, 18)
            }.environment(store).environment(BookNavigation())
                .environment(\.shelfWide, width >= 680).dynamicTypeSize(type)
            let host = UIHostingController(rootView: content)
            let size = host.sizeThatFits(in: CGSize(width: width, height: 18_000))
            XCTAssertTrue(size.height.isFinite && size.height > 300)
            XCTAssertLessThanOrEqual(size.width, width + 1, "tag or action overflowing at \(width) / \(type)")
        }
    }
    @MainActor func testPhoneAndTabletIconCatalogs() throws {
        // Bundle.infoDictionary resolves the current device's ~ipad override.
        // Inspect the actual plist to verify both variants in the same build.
        let bytes = try Data(contentsOf: Bundle.main.bundleURL.appendingPathComponent("Info.plist"))
        let plist = try XCTUnwrap(PropertyListSerialization.propertyList(from: bytes, format: nil) as? [String: Any])
        for key in ["CFBundleIcons", "CFBundleIcons~ipad"] {
            let icons = try XCTUnwrap(plist[key] as? [String: Any], key)
            let alternatives = try XCTUnwrap(icons["CFBundleAlternateIcons"] as? [String: Any])
            XCTAssertEqual(Set(alternatives.keys), Set(ApplicationIcon.allCases.compactMap(\.alternateName)))
        }
        XCTAssertEqual(ApplicationIcon.allCases.count, 5)
        XCTAssertEqual(Set(ApplicationIcon.allCases.map(\.rawValue)).count, 5)
        XCTAssertEqual(ApplicationIcon.resolve(nil), .original)
        XCTAssertEqual(ApplicationIcon.resolve("Moon"), .original)
        XCTAssertTrue(ApplicationIcon.allCases.compactMap(\.alternateName).allSatisfy { $0.hasSuffix("Coral") })
        for item in ApplicationIcon.allCases {
            XCTAssertEqual(ApplicationIcon.resolve(item.alternateName), item)
            for mode in [UIUserInterfaceStyle.light, .dark] {
                let traits = UITraitCollection(userInterfaceStyle: mode)
                XCTAssertNotNil(UIImage(named: "Preview" + item.rawValue, in: .main, compatibleWith: traits))
            }
        }
    }
}
#endif
