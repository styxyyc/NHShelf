import Foundation
#if canImport(NHShelf)
@testable import NHShelf
#endif

extension Checks {
    @MainActor static func syncSnapshots() async throws {
        let base = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at:base) }
        let paths = Paths(profile:.guest,sandbox:base)
        try paths.prepare()
        let stamp = Date(timeIntervalSince1970:1_800_000_000)
        let id = BookID.site(422)
        let card = Card(id:id,title:"合成同步",cover:.remote(path:"422/t.png",thumbnail:true),pageCount:100)
        var shelf = Library()
        shelf.record(card,page:38,now:stamp)
        let store = ShelfStore(profile:.guest,service:RangeCatalog(),disk:DiskShelf(paths:paths),library:shelf)
        let sync = store.readingSync
        let first = sync.revision(of:store)
        let prepared = try await SyncReplica(profile:.guest).capturing(store.persistentSnapshot,history:true)
        var tablet = SyncReplica(profile:.guest)
        let initial = prepared.document(history:true)
        try tablet.merge(initial,history:true)
        var other = Library()
        tablet.apply(to:&other,history:true)
        other.record(card,page:57,now:stamp.addingTimeInterval(10))
        other[id]?.bookmarks.insert(57)
        tablet.capture(other,history:true)
        let packet = tablet.document(history:true)
        try check(first.current && first === sync.revision(of:store),"stable snapshot reused")
        let old = store.library
        async let late = prepared.reconciled(with:[packet],shelf:old,history:true,recapture:false,
                                            review:false,resolution:nil)
        store.library[id]?.bookmarks.insert(8)
        try check(!first.current, "a nested bookmark edit invalidates a pending update before save")
        let second = sync.revision(of:store)
        store.library.record(card,page:6,now:stamp.addingTimeInterval(20))
        try check(!second.current,"active rereading invalidates the prior snapshot")
        let third = sync.revision(of:store)
        store.library[id]?.downloaded = true
        try check(!third.current, "a local-only change cannot be overwritten by the next shelf")
        let stale = try await late
        try check(stale.shelf?[id]?.page == 57 && store.library[id]?.page == 6, "working copy only")
        let current = sync.revision(of:store)
        let updated = try await prepared.reconciled(with:[packet],shelf:store.library,history:true,
                                                     recapture: first !== current,review:false,resolution:nil)
        guard current.current, let combined = updated.shelf, let sent = updated.outgoing else {
            throw CheckFailure(description:"a fresh update must be applicable")
        }
        store.library = combined
        try check(!current.current && combined[id]?.page == 6 && combined[id]?.bookmarks == [8,57] &&
                  combined[id]?.downloaded == true,"computed changes preserve concurrent edits")
        let same = try await updated.replica.reconciled(with:[packet,sent],shelf:store.library,
                                                       history:true,recapture:false,review:false,resolution:nil)
        try check(same.shelf == nil && same.outgoing == nil,"an unchanged exchange does not rewrite library or packet")
        await store.deactivate()
    }

    static func syncLists() throws {
        for a in 0..<5 {
            for b in 0..<5 where a != b { try concurrentListEdits(a,b) }
        }
        print("书单同步 · 5 册 · 20 种两端离线移除顺序 · 160 种重连后插入位置")
    }

    private static func concurrentListEdits(_ a: Int, _ b: Int) throws {
        let stamp = Date(timeIntervalSince1970: 1_800_000_000)
        var source = Library(), target = Library()
        let ids = (31...35).map { n in
            let card = Card(id: .site(n),title: "合成卷 \(n)",cover: .remote(path: "\(n)/t.png",thumbnail: true),pageCount: 12)
            source.update(card) { _ in }
            return card.id
        }
        // Use explicit, reverse-sorted identifiers to catch accidental
        // ordering by UUID on the first import.
        let group = UUID(uuidString: "B1111111-1111-4111-8111-111111111111")!
        let other = UUID(uuidString: "A2222222-2222-4222-8222-222222222222")!
        source.lists = [BookList(id: group, title: "按卷", items: ids),
                        BookList(id: other, title: "另选", items: [ids[b]])]
        var left = SyncReplica(profile: .guest), right = SyncReplica(profile: .guest)
        left.capture(source,history: false,now: stamp)
        let initial = left.document(history: false)
        try right.merge(initial,history: false)
        right.apply(to: &target,history: false)
        try check(target.lists == source.lists, "the user’s list order survives initial synchronization")
        // Removing a volume shifts *all* subsequent positions. Those shifts
        // must not reinsert a different title removed on the other device.
        source.lists[0].items.remove(at: a)
        guard let index = target.lists.firstIndex(where: { $0.id == group }) else {
            throw CheckFailure(description: "remote book list missing")
        }
        target.lists[index].items.remove(at: b)
        left.capture(source,history: false,now: stamp.addingTimeInterval(20))
        right.capture(target,history: false,now: stamp.addingTimeInterval(10))
        let phone = left.document(history: false), tablet = right.document(history: false)
        try right.merge(phone,history: false)
        try left.merge(tablet,history: false)
        for old in [initial,phone,tablet] {
            try left.merge(old,history: false)
            try right.merge(old,history: false)
        }
        left.apply(to: &source,history: false)
        right.apply(to: &target,history: false)
        let remaining = ids.filter { $0 != ids[a] && $0 != ids[b] }
        try check(source.lists.first { $0.id == group }?.items == remaining &&
                  target.lists.first { $0.id == group }?.items == remaining,
                  "offline removal outranks incidental rank shifts on both devices")
        try check(source.lists == target.lists, "merged lists agree on order after offline removals")
        try check(source.lists[1].items == [ids[b]], "another list keeps a removed title")
        try check(!right.capture(target,history: false), "no phantom changes when merely reconnecting")
        for book in [ids[a],ids[b]] {
            for offset in 0...remaining.count {
                var edited = target, mirror = source, author = right, receiver = left
                edited.lists[0].items.insert(book,at: offset)
                try check(author.capture(edited,history:false,now: stamp.addingTimeInterval(25)), "missing re-add")
                try receiver.merge(author.document(history:false),history:false)
                receiver.apply(to:&mirror,history:false)
                try check(mirror.lists == edited.lists, "re-added volume at \(offset) after removing \(a) and \(b)")
            }
        }
        let sorted = Array(remaining.reversed()) + [ids[b]]
        target.lists[0].items = sorted
        target.lists.swapAt(0,1)
        right.capture(target,history: false,now: stamp.addingTimeInterval(30))
        try left.merge(right.document(history: false),history: false)
        try left.merge(phone,history: false)
        left.apply(to: &source,history: false)
        try check(source.lists == target.lists && source.lists[1].items == sorted,
                  "subsequent explicit re-add, manual volume sort, and list sort must propagate")
    }

    private static func syncEditionConflicts() throws {
        // A site number can be reissued with a different page sequence.
        // Two independent offline shelves may describe it differently.
        let profile = Profile.account(83)
        let stamp = Date(timeIntervalSince1970:1_800_000_000)
        let id = BookID.site(186)
        let a = Card(id:id,title:"旧版",cover:.bundled(1),pageCount:100,mediaID:"5501")
        let b = Card(id:id,title:"新排版",cover:.bundled(2),pageCount:60,mediaID:"5502")
        var earlier = Library(), newer = Library()
        earlier.record(a,page:38,now:stamp)
        earlier[id]?.bookmarks = [4,99]
        newer.record(b,page:6,now:stamp.addingTimeInterval(30))
        newer[id]?.bookmarks = [8]
        var phone = SyncReplica(profile:profile), pad = SyncReplica(profile:profile)
        phone.capture(earlier,history:true)
        pad.capture(newer,history:true)
        let oldPacket = phone.document(history:true), recentPacket = pad.document(history:true)
        var markOnlyEdition: String?
        for packets in [[oldPacket,recentPacket],[recentPacket,oldPacket]] {
            var replica = SyncReplica(profile:profile), blank = Library()
            for packet in packets { try replica.merge(packet,history:true) }
            replica.apply(to:&blank,history:true)
            try check(blank[id]?.card.mediaID == b.mediaID && blank[id]?.page == 6 &&
                      blank[id]?.bookmarks == [8] && blank[id]?.card.pageCount == 60,
                      "a fresh installation must never combine different editions of a reused number")
            try check(!replica.capture(blank,history:true) &&
                      replica.document(history:true).records[.bookmark(id.key,99)]?.value == .present,
                      "unavailable editions are preserved and do not publish false removals")
            try check(replica.conflicts.contains(where: { $0.field == .reading(id.key) && $0.versionsDiffer }),
                      "a version conflict is identified before choosing a side")
            var olderDevice = earlier
            replica.apply(to:&olderDevice,history:true)
            try check(olderDevice[id]?.card.mediaID == a.mediaID && olderDevice[id]?.bookmarks == [4,99] &&
                      olderDevice[id]?.page == 38, "local media and page count constrain every incoming field")
            var distinct = b, kept = Library()
            distinct.mediaID = "9003"
            kept.record(distinct,page:15,now:stamp)
            replica.apply(to:&kept,history:true)
            try check(kept[id]?.page == 15 && kept[id]?.bookmarks.isEmpty == true,
                      "matching page counts alone cannot override a different media ID")
            var marks = SyncReplica(profile:profile), withoutHistory = Library()
            for packet in packets { try marks.merge(packet,history:false) }
            marks.apply(to:&withoutHistory,history:false)
            let media = withoutHistory[id]?.card.mediaID
            let expected: Set<Int> = media == a.mediaID ? [4,99] : [8]
            try check((media == a.mediaID || media == b.mediaID) && withoutHistory[id]?.page == 0 &&
                      withoutHistory[id]?.bookmarks == expected && (markOnlyEdition == nil || media == markOnlyEdition),
                      "a bookmark-only first exchange must be consistent in either delivery order")
            markOnlyEdition = media
        }
    }

    private static func syncedVolume() throws {
        let local = Card(id:.local(UUID()),title:"月夜 第1卷",cover:.bundled(1),pageCount:64,sourceGalleryID:501)
        let foreign = Card(id:.site(501),title:"月夜 第2卷",cover:.bundled(2),pageCount:32,mediaID:"5502")
        var tablet = Library(), phone = Library()
        tablet.update(local) { $0.downloaded = true }
        tablet.indexVersions()
        try check(tablet.versions.related(local.id,foreign.id), "local file cites a missing site entry")
        phone.record(foreign,page:11)
        var mine = SyncReplica(profile:.account(83)), peer = SyncReplica(profile:.account(83))
        mine.capture(tablet,history:true)
        peer.capture(phone,history:true)
        try mine.merge(peer.document(history:true),history:true)
        mine.apply(to:&tablet,history:true)
        try check(!tablet.versions.related(local.id,foreign.id) && tablet[foreign.id]?.page == 11 &&
                  tablet[local.id]?.downloaded == true, "synchronized metadata corrects a mistaken association")
    }

    static func syncMerge() async throws {
        try syncedVolume()
        try syncEditionConflicts()
        try syncLists()
        let profile = Profile.account(83)
        let stamp = Date(timeIntervalSince1970: 1_800_000_000)
        let card = Card(id: .site(88),title: "潮汐",cover: .remote(path: "88/cover.png",thumbnail: true),
                        pageCount: 100, mediaID: "88")
        let id = card.id
        var left = Library(), right = Library()
        var phone = SyncReplica(profile: profile)
        var tablet = SyncReplica(profile: profile)
        left.record(card,page: 38, now: stamp, stripOffset: 0.32)
        left[id]?.downloaded = true
        left[id]?.bookmarks = [11]
        left.markFavorite(card,true)
        left[id]?.laterAt = stamp
        var reading = ReaderSettings()
        reading.mode = .continuous
        reading.order = .backward
        left[id]?.preset = reading
        left.lists = [BookList(title: "海", items: [id])]
        left.explore.options.variety = 37
        left.explore.restoreVote(id.key,reaction: .like,vote: Vote(card: card,time: stamp))
        left.recentSearches = ["local-query"]
        left.folders = [FolderMount(id: "source-id",name: "external-secret",bookmark: Data("folder-grant".utf8),
                                   fingerprint: "physical-path",scanned: stamp,count: 1, skipped: 0)]
        let mounted = MountedSource(folder: "source-id",path: ["private-path"],kind: .images,revision: "revision")
        let separate = Card(id: mounted.id,title: "不出设备",cover: .mounted(mounted,1),pageCount: 10)
        left.record(separate, page: 2)
        phone.capture(left, history: true, now: stamp)
        let first = phone.document(history: true)
        let data = try JSONEncoder().encode(first)
        for text in ["local-query","source-id","private-path","physical-path","folder-grant","external-secret","不出设备",
                     "bookmarks.plist","Recovery.key","API Key"] {
            try check(!data.contains(Data(text.utf8)), "sync excludes device data")
        }
        tablet.capture(right,history: true,now: stamp)
        try tablet.merge(first, history: true)
        tablet.apply(to: &right,history: true)
        try check(right[id]?.page == 38 && right[id]?.stripOffset == 0.32 && right[id]?.bookmarks == [11] &&
                  right[id]?.laterAt == stamp && right[id]?.preset?.mode == .continuous &&
                  right.lists == left.lists && right.explore.options.variety == 37 && right.explore.feedback[id.key] == .like,
                  "phone 38 to tablet, preset, later, list and tastes")
        try check(right[id]?.downloaded == false && right[id]?.favorite == false && right.folders.isEmpty,
                  "no copied files, permissions or remote favorite mutations")
        let beforeOffline = tablet.document(history: true)
        right.record(card,page: 57,now: stamp.addingTimeInterval(12))
        right[id]?.bookmarks.insert(28)
        tablet.capture(right,history: true,now: stamp.addingTimeInterval(12))
        left[id]?.bookmarks.insert(39)
        left.record(card,page: 6,now: stamp.addingTimeInterval(33))
        phone.capture(left,history: true,now: stamp.addingTimeInterval(33))
        let packet = phone.document(history: true)
        try phone.merge(tablet.document(history: true),history: true)
        try tablet.merge(packet,history: true)
        phone.apply(to: &left,history: true)
        tablet.apply(to: &right,history: true)
        try check(right[id]?.page == 6 && left[id]?.page == 6 && right[id]?.bookmarks == [11,28,39] &&
                  left[id]?.bookmarks == right[id]?.bookmarks, "later intentional reread wins and offline marks union")
        guard let conflict = phone.conflicts.first(where: { $0.field == .reading(id.key) }) else {
            throw CheckFailure(description: "concurrent positions must remain recoverable")
        }
        let dormant = try await phone.reconciled(with:[],shelf:left,history:false,recapture:false,
                                                 review:false,resolution:(conflict.id,true))
        try check(!dormant.replica.pendingChoices(history:false).contains { $0.field.history } &&
                  dormant.replica.pendingChoices(history:true).contains { $0.id == conflict.id } &&
                  dormant.replica.document(history:true).records[.reading(id.key)] == conflict.kept &&
                  dormant.outgoing?.records.keys.contains(where: { $0.history }) == false,
                  "a delayed conflict selection cannot change a reading record while history is off")
        phone.resolve(conflict.id, alternative: true, history:true, now: stamp.addingTimeInterval(50))
        phone.apply(to: &left,history: true)
        try tablet.merge(phone.document(history: true),history: true)
        tablet.apply(to: &right,history: true)
        try check(left[id]?.page == 57 && right[id]?.page == 57 && phone.conflicts.isEmpty,
                  "restore alternate page and reconcile")
        right[id]?.bookmarks.remove(11)
        right[id]?.laterAt = nil
        right.lists = []
        right.record(card,page: 4,now: stamp.addingTimeInterval(60))
        tablet.capture(right,history: true,now: stamp.addingTimeInterval(60))
        try phone.merge(tablet.document(history: true),history: true)
        try phone.merge(beforeOffline,history: true)
        try phone.merge(beforeOffline,history: true)
        phone.apply(to: &left,history: true)
        try check(left[id]?.page == 4 && left[id]?.bookmarks == [28,39] && left[id]?.laterAt == nil &&
                  left.lists.isEmpty && left[id]?.favorite == true && left[id]?.downloaded == true,
                  "deletions survive duplicate, obsolete records and preserve local data")
        var prior = Library()
        prior.record(card,page: 88,now: stamp.addingTimeInterval(-60))
        prior[id]?.bookmarks = [11,51]
        phone.rebase(prior,history: true)
        phone.apply(to: &prior,history: true)
        try check(prior[id]?.page == 4 && prior[id]?.bookmarks == [28,39,51] && !phone.conflicts.isEmpty,
                  "a restored library contributes new items and cannot undo newer positions and deletions")
        let limited = phone.document(history: false)
        var isolated = SyncReplica(profile: profile)
        var noHistory = Library()
        try isolated.merge(limited,history: true)
        isolated.apply(to: &noHistory,history: true)
        try check(noHistory[id]?.page == 0 && noHistory[id]?.bookmarks == [28,39,51], "respect history opt-out")
        do {
            var wrong = SyncReplica(profile: .account(84))
            try wrong.merge(first,history: true)
            throw CheckFailure(description: "profile mismatch")
        } catch ShelfError.syncMismatch {}
    }
}


extension Checks {
    static func encryptedExchange() async throws {
        let fm = FileManager.default
        let root = fm.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? fm.removeItem(at: root) }
        let phone = Paths(profile: .guest, sandbox: root.appendingPathComponent("phone"))
        let tablet = Paths(profile: .guest, sandbox: root.appendingPathComponent("tablet"))
        try phone.prepare()
        try tablet.prepare()
        let shared = root.appendingPathComponent("relay")
        try fm.createDirectory(at: shared,withIntermediateDirectories: true)
        let secret = SyncFolder.newSecret()
        let a = try BackupLocation.make(shared,paths: phone)
        let b = try BackupLocation.make(shared,paths: tablet)
        let first = try SyncFolder(profile: phone.profile.key,location: a,secret: secret)
        let second = try SyncFolder(profile: tablet.profile.key,location: b,secret: secret)
        let gate = CachePrivacy()
        try await first.create(permission: gate,ticket: gate.ticket)
        let card = Card(id: .site(881),title: "两端书名",cover: .remote(path:"881/cover.jpg",thumbnail:true),pageCount: 90)
        var snapshot = Library()
        snapshot.record(card,page: 38)
        var left = SyncReplica(profile: phone.profile)
        var right = SyncReplica(profile: tablet.profile)
        left.capture(snapshot,history: true)
        let state = SyncConnection(location: a,replica: left,history: true,keyID: UUID().uuidString)
        try await SyncStorage(phone).save(state,permission: gate,ticket: gate.ticket)
        let reopened = try await SyncStorage(phone).load()
        try check(reopened?.replica.device == left.device, "device identity survives restart")
        try await first.write(left.document(history: true),permission: gate,ticket: gate.ticket)
        let files = try fm.contentsOfDirectory(at: shared.appendingPathComponent("NHshelf-接续"),includingPropertiesForKeys:nil)
        try check(files.count == 2, "one device file and one owner record")
        for file in files {
            let bytes = try Data(contentsOf: file)
            try check(!bytes.contains(Data(card.title.utf8)) && !bytes.contains(secret), "no cleartext book or code")
        }
        for packet in try await second.read() { try right.merge(packet,history: true) }
        var other = Library()
        right.apply(to: &other,history: true)
        try check(other[card.id]?.page == 38,"real folder read")
        other.record(card,page: 3)
        right.capture(other,history:true)
        let old = gate.ticket
        gate.set(true)
        do {
            try await second.write(right.document(history: true),permission: gate,ticket: old)
            throw CheckFailure(description: "privacy writes blocked")
        } catch is CancellationError {}
        gate.set(false)
        do {
            try await second.write(right.document(history: true),permission: gate,ticket: old)
            throw CheckFailure(description: "late task may not write")
        } catch is CancellationError {}
        try await second.write(right.document(history: true),permission: gate,ticket: gate.ticket)
        for packet in try await first.read() { try left.merge(packet,history: true) }
        left.apply(to:&snapshot,history:true)
        try check(snapshot[card.id]?.page == 3, "bidirectional disk exchange")
        for wrong in [try SyncFolder(profile: phone.profile.key, location:a,secret:SyncFolder.newSecret()),
                      try SyncFolder(profile: Profile.account(96).key, location:b,secret:secret)] {
            do { _ = try await wrong.read(); throw CheckFailure(description:"wrong secret or wrong library") }
            catch ShelfError.syncMismatch {}
        }
        let own = shared.appendingPathComponent("NHshelf-接续/" + left.device + ".nhsync")
        var damaged = try Data(contentsOf: own)
        damaged[damaged.count-2] ^= 1
        try damaged.write(to: own,options:.atomic)
        do { _ = try await second.read(); throw CheckFailure(description: "corrupt channel accepted") }
        catch ShelfError.syncMismatch {}
        try await SyncStorage(phone).stop()
        try check(try await SyncStorage(phone).load() == nil && fm.fileExists(atPath: own.path), "stop keeps remote files")
    }
}


extension Checks {
    static func readingIntentSync() async throws {
        let t = Date(timeIntervalSince1970: 1_800_000_000)
        let card = Card(id: .site(91), title: "小册", cover: .remote(path: "g/91/t.jpg", thumbnail: true), pageCount: 100)
        let id = card.id
        var a = Library(), b = Library()
        var phone = SyncReplica(profile: .guest), pad = SyncReplica(profile: .guest)
        a.record(card, page: 83, now: t)
        b.record(card, page: 19, now: t.addingTimeInterval(-30))
        phone.capture(a, history: true, now: t)
        pad.capture(b, history: false, now: t)
        try pad.merge(phone.document(history: true), history: false)
        pad.apply(to: &b, history: false)
        try check(b[id]?.page == 19 && pad.document(history: false).records.isEmpty, "history remains private")
        pad = try JSONDecoder().decode(SyncReplica.self, from: JSONEncoder().encode(pad))
        pad.capture(b, history: true, now: t.addingTimeInterval(1))
        try pad.merge(phone.document(history: true), history: true)
        pad.apply(to: &b, history: true)
        try check(b[id]?.page == 83, "late history opt-in cannot redate stale progress")
        try phone.merge(pad.document(history: true), history: true)
        phone.apply(to: &a, history: true)
        b.record(card, page: 5, now: t.addingTimeInterval(7))
        pad.capture(b, history: true)
        a.record(card, page: 83, lastVisible: 84, now: t.addingTimeInterval(10))
        try check(!phone.capture(a, history: true), "reopening the same page or rotating is not a reading decision")
        try phone.merge(pad.document(history: true), history: true)
        phone.apply(to: &a, history: true)
        try check(a[id]?.page == 5, "the new reading decision wins")
        a.record(card, page: 100, now: t.addingTimeInterval(12))
        phone.capture(a, history: true)
        try pad.merge(phone.document(history: true), history: true)
        pad.apply(to: &b, history: true)
        b[id]?.readingSeconds = 45
        a[id]?.resetReading(clearHistory: false)
        phone.capture(a, history: true)
        try pad.merge(phone.document(history: true), history: true)
        pad.apply(to: &b, history: true)
        try check(b[id]?.page == 0 && b[id]?.lastRead == nil && b[id]?.completions == 1 &&
                  b[id]?.lastFinished == a[id]?.lastFinished && b[id]?.readingSeconds == 45,
                  "mark unread retains past completions and does not delete device time")
        try check(!pad.capture(b, history: true), "idempotent unread")
        b.record(card, page: 6, now: t.addingTimeInterval(30), stripOffset: 0.2)
        pad.capture(b, history: true)
        b.record(card, page: 6, now: t.addingTimeInterval(33), stripOffset: 0.6)
        try check(pad.capture(b, history: true), "intentional same-page strip movement is transmitted")
        try phone.merge(pad.document(history: true), history: true)
        phone.apply(to: &a, history: true)
        try check(a[id]?.page == 6 && a[id]?.stripOffset == 0.6 && a[id]?.completions == 1, "reread after mark unread")
        a[id]?.resetReading(clearHistory: true)
        phone.capture(a, history: true)
        try pad.merge(phone.document(history: true), history: true)
        pad.apply(to: &b, history: true)
        try check(b[id]?.completions == 0 && b[id]?.page == 0 && b[id]?.readingSeconds == nil,
                  "explicit history deletion still propagates")
    }
}


extension Checks {
    @MainActor static func resumeSyncAfterPrivacy() async throws {
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: root) }
        let paths = Paths(profile: .guest,sandbox: root)
        let disk = DiskShelf(paths: paths)
        let shelf = try await disk.open(demo: false)
        let prior = SyncConnection(location: BackupLocation(name:"合成目录",bookmark:Data()),
                                   replica:SyncReplica(profile:.guest),history:true,
                                   lastSuccess:Date(),keyID:UUID().uuidString)
        let access = CachePrivacy()
        try await SyncStorage(paths).save(prior,permission:access,ticket:access.ticket)
        let data = try Data(contentsOf:paths.syncConnection)
        for preview in [false,true] {
            let store = ShelfStore(profile:.guest,service:DemoCatalog(),disk:DiskShelf(paths:paths),library:shelf)
            if preview { store.read(DemoCatalog.card(0),preview:true) }
            else { store.privateMode = true }
            await store.readingSync.foreground(store)
            try check(store.readingSync.link == nil, "do not load a new connection into a restricted session")
            if preview { store.reader = nil }
            else { store.privateMode = false }
            let deadline = ContinuousClock.now.advanced(by:.milliseconds(700))
            while store.readingSync.link == nil && ContinuousClock.now < deadline {
                try await Task.sleep(for:.milliseconds(15))
            }
            try check(store.readingSync.link?.replica.device == prior.replica.device,
                      "resume the saved connection after leaving the initial private session without reopening Settings")
            store.readingSync.pause()
            try check(try Data(contentsOf:paths.syncConnection)==data, "loading a connection cannot publish edits")
            await store.deactivate()
        }
    }
}

