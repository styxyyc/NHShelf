#if os(iOS)
import XCTest
import UIKit
import UniformTypeIdentifiers
@testable import NHShelf

extension NHShelfTests {
    @MainActor func testDropImport() async throws {
        let fm = FileManager.default
        let root = fm.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? fm.removeItem(at: root) }
        let paths = Paths(profile:.demo, sandbox:root)
        try paths.prepare()
        let store = ShelfStore(profile:.demo, service:DemoCatalog(), disk:DiskShelf(paths:paths),library:Library())
        let archive = root.appendingPathComponent("潮汐.cbz")
        try ComicArchive.write(to:archive,count:3) { (try SampleArt.bundled.data($0),"png") }
        let pages = [root.appendingPathComponent("10.png"),root.appendingPathComponent("2.png")]
        for (i,url) in pages.enumerated() { try SampleArt.bundled.data(4+i).write(to:url) }
        func provider(_ url: URL,_ type: UTType,_ name: String? = nil) -> NSItemProvider {
            let result = NSItemProvider()
            result.suggestedName = name ?? url.lastPathComponent
            result.registerFileRepresentation(for:type,visibility:.all,openInPlace:false) { completion in
                completion(url,false,nil)
                return nil
            }
            return result
        }
        let cbz = provider(archive,.zip,"../../潮汐.cbz")
        let remote = NSItemProvider(object: NSURL(string:"https://example.invalid/never.cbz")!)
        XCTAssertFalse(BookDrop.accepts([remote]))
        XCTAssertFalse(BookDrop.accepts([provider(root,.folder)]))
        XCTAssertFalse(BookDrop.accepts([provider(pages[0],.pdf)]))
        XCTAssertTrue(BookDrop.accepts([cbz]))
        let batch = [cbz] + pages.map { provider($0,.png) }
        await BookDrop.perform(batch,store:store,allowed:{ false })
        XCTAssertEqual(store.importRevision,0)
        await BookDrop.perform(batch,store:store,allowed:{ true })
        XCTAssertNil(store.notice)
        XCTAssertEqual(store.importRevision,2)
        XCTAssertEqual(store.library.shelfSection,.device)
        XCTAssertEqual(store.library.lastTab, HomeTab.shelf.rawValue)
        let cards = store.library.entries.values.map(\.card)
        let comic = try XCTUnwrap(cards.first { $0.pageCount == 3 })
        let images = try XCTUnwrap(cards.first { $0.pageCount == 2 })
        XCTAssertEqual(comic.title,"潮汐")
        XCTAssertEqual(try Data(contentsOf:paths.page(images.id,1)),try SampleArt.bundled.data(5))
        XCTAssertEqual(try Data(contentsOf:paths.page(images.id,2)),try SampleArt.bundled.data(4))
        XCTAssertEqual(try ComicArchive(url:archive).entries.count,3)
        store.privateMode = true
        await BookDrop.perform([cbz],store:store,allowed:{ true })
        XCTAssertEqual(store.importRevision,2)
        store.privateMode = false
        let broken = root.appendingPathComponent("空.zip")
        try Data("empty zip".utf8).write(to:broken)
        await BookDrop.perform([provider(broken,.zip)],store:store,allowed:{ true })
        XCTAssertNotNil(store.notice)
        XCTAssertEqual(store.importRevision,2)
        try await store.flush()
    }
}
#endif
