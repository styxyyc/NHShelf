// Used only by bridge_sync.py, appended to a temporary XCTest target.
// The host supplies a stage marker inside two disposable data containers.
extension NHShelfTests {
    @MainActor func testDeviceExchange() async throws {
        let fm = FileManager.default
        let base = URL.applicationSupportDirectory.appendingPathComponent("NHBridge-PROBE_RUN_ID", isDirectory:true)
        let stage = try String(contentsOf:base.appendingPathComponent("stage"),encoding:.utf8)
        let folder = base.appendingPathComponent("provider",isDirectory:true)
        let pairing = base.appendingPathComponent("join.once")
        let paths = Paths(profile:.guest,sandbox:base.appendingPathComponent("isolated"))
        let disk = DiskShelf(paths:paths)
        let store = ShelfStore(profile:.guest,service:RangeCatalog(),disk:disk,library:try await disk.open(demo:false))
        let sync = store.readingSync
        let card = Card(id:.site(188),title:"风过河岸",cover:.remote(path:"galleries/188/cover.jpg",thumbnail:true),pageCount:100)
        let id = card.id
        func position(_ page:Int, marks:Set<Int>, later:Bool, list:String, file:StaticString = #filePath,line:UInt = #line) throws {
            let item = try XCTUnwrap(store.library[id],file:file,line:line)
            XCTAssertEqual(item.page,page,file:file,line:line)
            XCTAssertFalse(item.finished,file:file,line:line)
            XCTAssertEqual(item.bookmarks,marks,file:file,line:line)
            XCTAssertEqual(item.laterAt != nil,later,file:file,line:line)
            XCTAssertEqual(store.library.lists.map(\.title),[list],file:file,line:line)
            XCTAssertEqual(store.library.lists.first?.items,[id],file:file,line:line)
        }
        if stage != "create" && stage != "join" {
            await sync.foreground(store)
            XCTAssertNotNil(sync.link?.lastSuccess)
            XCTAssertNil(sync.error)
        }
        switch stage {
        case "create":
            XCTAssertEqual(UIDevice.current.userInterfaceIdiom,.phone)
            store.record(card,page:38,stripOffset:0.375)
            store.bookmark(card,page:4)
            store.later(card,add:true)
            store.library.markFavorite(card,true)
            let list = try XCTUnwrap(store.createList("共读"))
            store.editList(list,cards:[card],adding:true)
            try await store.flush()
            await sync.connect(store,folder:folder,joining:false,code:"",history:true)
            XCTAssertNotNil(sync.link?.lastSuccess)
            // A one-use pairing handoff, separate from the emulated provider.
            // It never goes into output, the XCTest log or a result attachment.
            try Data(sync.code().utf8).write(to:pairing,options:[.atomic,.completeFileProtection])
        case "join":
            XCTAssertEqual(UIDevice.current.userInterfaceIdiom,.pad)
            let code = try String(contentsOf:pairing,encoding:.utf8)
            try fm.removeItem(at:pairing)
            await sync.connect(store,folder:folder,joining:true,code:code,history:true)
            XCTAssertNotNil(sync.link?.lastSuccess)
            try position(38,marks:[4],later:true,list:"共读")
            XCTAssertEqual(store.library[id]?.stripOffset,0.375)
            XCTAssertFalse(store.isFavorite(id))
            let before = try Data(contentsOf:paths.syncConnection)
            store.privateMode = true
            store.record(card,page:88)
            await sync.run(store)
            store.privateMode = false
            store.read(card,at:100,preview:true)
            store.record(card,page:100)
            await sync.run(store)
            store.reader = nil
            XCTAssertTrue(try Data(contentsOf:paths.syncConnection)==before)
            try position(38,marks:[4],later:true,list:"共读")
            store.record(card,page:57)
            store.bookmark(card,page:57)
            await sync.run(store)
            try position(57,marks:[4,57],later:true,list:"共读")
        case "offline":
            try position(38,marks:[4],later:true,list:"共读")
            XCTAssertTrue(store.isFavorite(id))
            store.record(card,page:6)
            store.bookmark(card,page:8)
            store.bookmark(card,page:4)
            await sync.run(store)
            try position(6,marks:[8],later:true,list:"共读")
        case "merge":
            try position(57,marks:[4,57],later:true,list:"共读")
            await sync.run(store)
            try position(6,marks:[8,57],later:true,list:"共读")
            let conflict = try XCTUnwrap(sync.link?.replica.conflicts.first { $0.field == .reading(id.key) })
            if case .reading(let old) = conflict.alternative.value { XCTAssertEqual(old.page,57) }
            else { XCTFail("未保留并发位置") }
            store.bookmark(card,page:57)
            store.later(card,add:false)
            let list = try XCTUnwrap(store.library.lists.first?.id)
            XCTAssertTrue(store.renameList(list,to:"已重读"))
            await sync.run(store)
            try position(6,marks:[8],later:false,list:"已重读")
        case "receive":
            try position(6,marks:[8],later:true,list:"共读")
            await sync.run(store)
            try position(6,marks:[8],later:false,list:"已重读")
        case "stale":
            try position(6,marks:[8],later:false,list:"已重读")
            await sync.run(store)
            try position(6,marks:[8],later:false,list:"已重读")
            store.bookmark(card,page:8)
            await sync.run(store)
            try position(6,marks:[],later:false,list:"已重读")
        case "restore":
            try position(6,marks:[8],later:false,list:"已重读")
            let choice = try XCTUnwrap(sync.link?.replica.conflicts.first { $0.field == .reading(id.key) })
            await sync.run(store,resolution:(choice.id,true))
            try position(57,marks:[],later:false,list:"已重读")
            XCTAssertFalse(store.isFavorite(id))
        case "finish":
            try position(6,marks:[],later:false,list:"已重读")
            await sync.run(store)
            try position(57,marks:[],later:false,list:"已重读")
            XCTAssertTrue(store.isFavorite(id))
        default: XCTFail("未知阶段")
        }
        XCTAssertNil(sync.error)
        let connection = try XCTUnwrap(sync.link)
        XCTAssertNotNil(connection.lastSuccess)
        try await store.flush()
        if stage == "restore" || stage == "finish" {
            await sync.stop()
            XCTAssertNil(sync.link)
            XCTAssertTrue(try connection.secureItem.read() == nil)
        }
        await store.deactivate()
        print("NH_BRIDGE_PASS " + stage)
    }
}
