import Foundation
import Observation
import CoreGraphics

struct ReaderRequest: Identifiable {
    let id = UUID()
    let card: Card
    var initial: Book?
    var page: Int
    var settings: ReaderSettings
    var privateReading = false
    var preview = false
    var stripOffset: Double?
    var queue: [Card] = []
    var next: Card? { queue.first }
    var returnToList: (@MainActor () -> Void)?
}

struct Notice: Identifiable {
    let id = UUID()
    var title: String
    var retryFavorite: (Card, Bool)?
}

struct ActionHint: Equatable {
    let id = UUID()
    let message: String
    let symbol: String
    let undoable: Bool
}

@MainActor @Observable
final class ShelfStore {
    let identity = UUID()
    let profile: Profile
    let api: any Catalog
    let disk: DiskShelf
    #if os(iOS) && canImport(NHShelfRust)
    let windows: WindowsSync
    #endif
    let readingSync: ReadingSync
    let recommendations: RecommendationEngine
    let exploration = ExploreSession()
    let books: LocalBooks
    let mounted: MountedBooks
    let scanner = FolderScanner()
    var indexing = false
    var folderErrors: [String: String] = [:]
    var selectedFolder: String?
    @ObservationIgnored private(set) var shelfSpots = [String: ShelfSpot]()
    func recordShelfSpot(_ spot: ShelfSpot?, for page: ShelfSection) {
        guard active, shelfSpots[page.rawValue] != spot else { return }
        shelfSpots[page.rawValue] = spot
        if !privateMode { persist() }
    }
    func setShelfStyle(_ value: ShelfStyle, for page: ShelfSection) {
        guard active else { return }
        var saved = library.shelfStyles ?? [:]
        saved[page.rawValue] = privateMode ? value.hidingReading(in: page) : value
        library.shelfStyles = saved
        if !privateMode { persist() }
    }
    var shelfShortcut = 0
    var showMountManager = false
    var repeatedTab = 0
    var request: TabRequest?
    func shortcut(_ tab: HomeTab, _ destination: ShelfShortcut) {
        guard active, !readingBlocked, reader == nil else { return }
        select(tab)
        request = TabRequest(tab: tab, target: destination)
    }
    func tappedTab(_ tab: HomeTab) {
        if tab.rawValue == library.lastTab { repeatedTab &+= 1; navigationCollapsed = false }
        else { select(tab) }
    }
    let images: ImagePipeline
    private(set) var avatar: CGImage?
    private(set) var avatarError: String?
    private(set) var loadingAvatar = false
    @ObservationIgnored private var avatarUpdated: Date?
    @ObservationIgnored private var avatarTicket: UUID?

    func refreshAvatar(force: Bool = false) async {
        guard case .account(let id) = profile, active else { return }
        if !force, let avatarUpdated, Date().timeIntervalSince(avatarUpdated) < 300 { return }
        let ticket = UUID()
        avatarTicket = ticket
        loadingAvatar = true
        defer { if ticket == avatarTicket { loadingAvatar = false } }
        do {
            let bitmap = try await api.avatar(for: id)
            guard !Task.isCancelled, active, ticket == avatarTicket else { return }
            avatar = bitmap
            avatarUpdated = .now
            avatarError = nil
        } catch {
            guard !Task.isCancelled, active, ticket == avatarTicket else { return }
            if let site = error as? ShelfError, site == .missing {
                avatarError = "网站暂时找不到这张头像"
            } else { avatarError = "头像未更新 · " + ShelfError.message(error) }
        }
    }
    let details = SharedLoads<BookID, Book>()
    @ObservationIgnored private let defaults: UserDefaults?
    private(set) var recentPanes = [String]()
    func rememberPane(_ key: String) {
        guard active, !privacyActive, recentPanes.first != key else { return }
        recentPanes = [key] + Array(recentPanes.filter { $0 != key }.prefix(3))
        defaults?.set(recentPanes,forKey: "settings.recent." + profile.key)
    }
    var readGuideSeen: Bool {
        get { defaults?.bool(forKey: "nh.reader.seenGuide") ?? false }
        set { defaults?.set(newValue, forKey: "nh.reader.seenGuide") }
    }
    var options: AppOptions {
        didSet {
            guard active else { return }
            if oldValue.keepHistory != options.keepHistory {
                readingSync.pause()
                readingSync.schedule(self,delay: 1)
            }
            if let defaults { options.save(defaults); persist() }
            if oldValue.downloadWiFi != options.downloadWiFi { updateNetworkConstraint() }
            if oldValue.imageCacheMB != options.imageCacheMB {
                let limit = options.imageCacheMB
                Task { await images.setCacheLimit(megabytes: limit) }
            }
        }
    }
    var navigationCollapsed = false
    // Keep the tab host independent from a change to a single card or
    // progress value. Library remains the sole persisted source of truth.
    struct TabStatus: Equatable {
        let selected: Int
        let downloads: Int

        init(_ library: Library) {
            selected = library.lastTab
            downloads = library.transfers.count
        }
    }
    private(set) var tabStatus: TabStatus
    // One value is persisted. A consumer that only reads the collection
    // (such as a list of covers) need not rebuild for a cursor or visit.
    // All general writes invalidate BOTH sets of readers. Only the narrow
    // exploration mutations below are allowed to skip collection observers.
    @ObservationIgnored private var contents: Library
    @ObservationIgnored private let changes = ObservationRegistrar()

    var library: Library {
        get {
            changes.access(self,keyPath: \.library)
            return contents
        }
        _modify {
            changes.willSet(self,keyPath: \.library)
            changes.willSet(self,keyPath: \.collection)
            defer {
                let current = TabStatus(contents)
                if current != tabStatus { tabStatus = current }
                changes.didSet(self,keyPath: \.collection)
                changes.didSet(self,keyPath: \.library)
            }
            yield &contents
        }
    }

    /// Read-only. For exploration, feedback or history use library.
    var collection: Library {
        changes.access(self,keyPath: \.collection)
        return contents
    }

    func updateExploration<T>(_ update: (inout Exploration) -> T) -> T {
        changes.withMutation(of:self,keyPath: \.library) { update(&contents.explore) }
    }

    func recordVisits(_ visits: [ExploreVisit]) {
        changes.withMutation(of:self,keyPath: \.library) { contents.exploreVisits = visits }
    }
    var reader: ReaderRequest? {
        didSet {
            updateCachePrivacy()
            #if os(iOS) && canImport(NHShelfRust)
            if privacyActive { windows.pause() }
            else if oldValue?.privateReading != true && oldValue?.preview != true {
                windows.schedule(self, book: reader?.card.id ?? oldValue?.card.id)
            }
            #endif
        }
    }
    @ObservationIgnored private var afterClose: (@MainActor () -> Void)?
    func endAtSource() { afterClose = reader?.returnToList }
    func didCloseReader() {
        let action = afterClose
        afterClose = nil
        if active && reader == nil { action?() }
    }
    var readingBlocked = false {
        didSet {
            if readingBlocked { readingSync.pause(); stopFollowRefresh() }
            else if oldValue { readingSync.resume(self) }
        }
    }
    var replacing = false
    var exitPrivate = false { didSet { defaults?.set(exitPrivate, forKey: "device.exitPrivate") } }
    var hideTitles = false { didSet { defaults?.set(hideTitles, forKey: "device.hideTitles") } }
    var privacyActive: Bool { privateMode || reader?.privateReading == true || reader?.preview == true }
    private struct BrowsingState {
        let explore: Exploration
        let tab: Int
        let section: ShelfSection?
        let styles: [String: ShelfStyle]?
        let folder: String?
        let spots: [String: ShelfSpot]
        let favoriteOrder: [String]?
    }
    @ObservationIgnored private var ordinary: BrowsingState?
    var privateMode = false {
        didSet {
            guard privateMode != oldValue else { return }
            defaults?.set(privateMode, forKey: "device.private")
            exploration.cancel()
            exploration.needsAdaptation.removeAll()
            exploration.shortcut &+= 1
            actionHint = nil
            undoAction = nil
            request = nil
            if privateMode {
                beginPrivateSession()
            } else if let ordinary {
                library.explore = ordinary.explore
                library.shelfSection = ordinary.section
                library.shelfStyles = ordinary.styles
                selectedFolder = ordinary.folder
                shelfSpots = ordinary.spots
                favoriteVisitOrder = ordinary.favoriteOrder
                self.ordinary = nil
            }
            updateCachePrivacy()
            Task { await recommendations.clear(); await api.clearCache() }
            persist()
        }
    }

    private func beginPrivateSession() {
        ordinary = BrowsingState(explore: library.explore, tab: library.lastTab, section: library.shelfSection,
                                 styles: library.shelfStyles, folder: selectedFolder, spots: shelfSpots,
                                 favoriteOrder: favoriteVisitOrder)
        library.shelfStyles = Dictionary(uniqueKeysWithValues: ShelfSection.allCases.map {
            ($0.rawValue, library.style(for: $0, defaults: options).hidingReading(in: $0))
        })
        selectedFolder = nil
        shelfSpots = [:]
        favoriteVisitOrder = nil
        var session = Exploration()
        session.options = library.explore.options
        session.options.learnReading = false
        library.explore = session
        library.shelfSection = .favorites
    }

    private func updateCachePrivacy() {
        let restricted = privacyActive
        let changed = restricted != (images.privacy.ticket == nil)
        images.privacy.set(restricted)
        disk.privacy.set(restricted)
        #if os(iOS) && canImport(NHShelfRust)
        if restricted { windows.pause() }
        #endif
        if restricted { stopFollowRefresh() }
        if restricted || reader != nil { readingSync.pause() }
        else if active { readingSync.resume(self) }
        if changed && !restricted { Task { await images.memoryWarning() } }
    }

    /// Explicit bookmarks, files and favorites survive private reading. A
    /// temporary deck, its cursor, and viewed shelf positions do not.
    var persistentSnapshot: Library {
        var snapshot = library
        if let ordinary {
            snapshot.explore = ordinary.explore
            snapshot.lastTab = ordinary.tab
            snapshot.shelfSection = ordinary.section
            snapshot.shelfStyles = ordinary.styles
        }
        let savedSpots = ordinary?.spots ?? shelfSpots
        snapshot.shelfPositions = savedSpots.isEmpty ? nil : savedSpots
        return snapshot
    }
    var canRecord: Bool { active && !privateMode && options.keepHistory && reader?.privateReading != true && reader?.preview != true }
    var notice: Notice?
    private(set) var actionHint: ActionHint?
    var hintPresenter: UUID?
    @ObservationIgnored private var hintTask: Task<Void, Never>?
    @ObservationIgnored private var undoAction: ((ShelfStore) -> Void)?
    var removal: Card?
    var listRequest: ListRequest?
    var editFiles: ListRequest?
    var syncing = false
    var followJob: Task<Void,Never>?
    var loadingFollows: Bool { followJob != nil }
    var followError: String?
    @ObservationIgnored var failedFollowPages = [Int:Int]()
    @ObservationIgnored private var favoriteBootstrap: Task<Void, Never>?
    @ObservationIgnored private var firstPageWaiters: [UUID: AsyncStream<Void>.Continuation] = [:]
    // Capturing the current order is invisible. Only changing it needs
    // to notify the grid. The library itself observes membership changes.
    @ObservationIgnored private var frozenFavorites: [String]?
    var favoriteVisitOrder: [String]? {
        get {
            access(keyPath: \.favoriteVisitOrder)
            return frozenFavorites
        }
        set {
            guard newValue != frozenFavorites else { return }
            withMutation(keyPath: \.favoriteVisitOrder) { frozenFavorites = newValue }
        }
    }
    var importing = false
    var receivingDrop = false
    var importRevision = 0
    var exporting = false
    var removing = false
    var exportURL: URL?
    var active = true
    var favoriteTasks = [BookID: Task<Void, Never>]()
    var queueTask: Task<Void, Never>?
    @ObservationIgnored var resumeQueueTask: Task<Void, Never>?
    var running: BookID?
    var queueToken: UUID?
    @ObservationIgnored var networkWatcher: DownloadNetwork?
    var wifiReady: Bool?
    var inspecting: BookID?
    var inBackground = false
    private var favoriteRevision = 0
    private var pending = [BookID: Bool]()
    private var changed = [BookID: Int]()
    private var snapshotRevision = 0
    private var writeTask: Task<Void, Never>?

    init(profile: Profile, service: any Catalog, disk: DiskShelf, library: Library, defaults: UserDefaults? = nil) {
        self.defaults = defaults
        let options = defaults.map(AppOptions.load) ?? AppOptions()
        self.options = options
        self.profile = profile
        recentPanes = defaults?.stringArray(forKey: "settings.recent." + profile.key) ?? []
        self.api = service
        self.disk = disk
        #if os(iOS) && canImport(NHShelfRust)
        self.windows = WindowsSync(profile: profile)
        #endif
        self.readingSync = ReadingSync(paths: disk.paths)
        self.recommendations = RecommendationEngine(profile: profile, api: service, disk: disk)
        self.books = LocalBooks(paths: disk.paths)
        let mounted = MountedBooks(folders: library.folders)
        self.mounted = mounted
        self.images = ImagePipeline(paths: disk.paths, catalog: service, cacheMB: options.imageCacheMB, mounted: mounted)
        self.tabStatus = TabStatus(library)
        self.contents = library
        shelfSpots = library.shelfPositions ?? [:]
        if let startup = options.startup { self.library.lastTab = startup.rawValue }
        if HomeTab(rawValue: self.library.lastTab) == nil { self.library.lastTab = 0 }
        tabStatus = TabStatus(self.library)
        exitPrivate = defaults?.bool(forKey: "device.exitPrivate") == true
        hideTitles = defaults?.bool(forKey: "device.hideTitles") == true
        if defaults?.bool(forKey: "device.private") == true {
            privateMode = true
            if ordinary == nil { beginPrivateSession(); updateCachePrivacy() }
        }
    }

    func select(_ tab: HomeTab) {
        if tab.rawValue != library.lastTab { feedback(.navigate) }
        if tab != .shelf { favoriteVisitOrder = nil }
        navigationCollapsed = false
        library.lastTab = tab.rawValue
        persist()
    }

    func showShelf(_ section: ShelfSection, folder: String? = nil, manageMounts: Bool = false) {
        showMountManager = manageMounts
        shelfShortcut += 1
        selectedFolder = folder
        library.shelfSection = section
        select(.shelf)
    }

    func keepFavoriteOrder() {
        if frozenFavorites == nil { frozenFavorites = library.currentFavoriteOrder }
    }

    func later(_ card: Card, add: Bool) {
        guard active, (library[card.id]?.laterAt != nil) != add else { return }
        let previous = library[card.id]?.laterAt
        let edited = add ? Date() : nil
        library.update(card) { $0.laterAt = edited }
        guard library[card.id]?.laterAt == edited else { return }
        tastesChanged()
        hint(add ? "已加入待读" : "已移出待读", symbol: add ? "clock" : "checkmark") { store in
            guard store.library[card.id] != nil, store.library[card.id]?.laterAt == edited else { return }
            store.library[card.id]?.laterAt = previous
            store.tastesChanged()
            store.persist()
        }
        persist()
    }

    func hint(_ message: String, symbol: String, undo: ((ShelfStore) -> Void)? = nil) {
        guard active, options.actionHints else { return }
        let item = ActionHint(message: message, symbol: symbol, undoable: undo != nil)
        hintTask?.cancel()
        undoAction = undo
        actionHint = item
        hintTask = Task { [weak self] in
            do { try await Task.sleep(for: .seconds(item.undoable ? 4.5 : 1.4)) } catch { return }
            guard self?.actionHint?.id == item.id else { return }
            self?.actionHint = nil
            self?.undoAction = nil
        }
    }

    func undoHint(_ id: UUID) {
        guard active, actionHint?.id == id, let undo = undoAction else { return }
        hintTask?.cancel()
        undoAction = nil
        actionHint = nil
        undo(self)
    }

    func setRead(_ card: Card, finished: Bool) {
        guard active, !privacyActive else { return }
        if finished {
            guard card.pageCount > 0 else { return }
            library.record(card, page: card.pageCount)
        } else {
            library.update(card) { $0.resetReading(clearHistory: false) }
        }
        tastesChanged()
        persist()
    }

    func clearReadingActivity() {
        for key in Array(library.entries.keys) {
            guard var entry = library.entries[key] else { continue }
            entry.resetReading(clearHistory: true)
            let keep = entry.downloaded || entry.offline != nil || entry.card.id.onDeviceOnly || entry.favorite ||
                !entry.bookmarks.isEmpty || entry.laterAt != nil || entry.preset != nil ||
                entry.coverPage != nil || entry.groupFrom != nil || entry.terms != nil || library.versions.works[key] != nil ||
                library.lists.contains { $0.items.contains(entry.card.id) }
            library.entries[key] = keep ? entry : nil
        }
        tastesChanged()
        persist()
    }

    func persist() {
        guard active && !replacing else { return }
        readingSync.schedule(self)
        #if os(iOS) && canImport(NHShelfRust)
        if let target = windows.automatic, target.includeShelf == true, let point = target.point,
           let entry = library[.site(target.id)],
           entry.favorite != point.favorite || (entry.laterAt != nil) != point.later {
            windows.schedule(self, book: entry.card.id)
        }
        #endif
        writeTask?.cancel()
        writeTask = Task {
            do {
                try await Task.sleep(for: .milliseconds(100))
                try await flush()
            } catch is CancellationError {
            } catch { report(error) }
        }
    }

    func flush(localOnly: Bool = false, strictBackup: Bool = false) async throws {
        guard !replacing else { return }
        snapshotRevision += 1
        try await disk.save(persistentSnapshot, revision: snapshotRevision, options: options,
                            publish: !privacyActive && !localOnly, strictBackup: strictBackup)
    }

    func deactivate() async {
        #if os(iOS) && canImport(NHShelfRust)
        windows.pause()
        #endif
        stopFollowRefresh()
        readingSync.pause()
        hintTask?.cancel()
        exploration.cancel()
        favoriteBootstrap?.cancel()
        finishFirstPage()
        active = false
        writeTask?.cancel()
        for task in favoriteTasks.values { task.cancel() }
        favoriteTasks.removeAll()
        let queue = queueTask
        resumeQueueTask?.cancel()
        queue?.cancel()
        networkWatcher?.cancel()
        networkWatcher = nil
        await details.cancelAll()
        await images.stop()
        await queue?.value
        try? await flush()
        await disk.backup.flush()
    }

    func report(_ error: Error) {
        guard active, !(error is CancellationError) else { return }
        if case ShelfError.tooMany = error, api.requestStatus != nil { return }
        notice = Notice(title: ShelfError.message(error))
    }

    func artwork(for card: Card) -> Artwork {
        let entry = collection[card.id]
        if let entry, entry.downloaded {
            let saved = entry.coverPage?.number
            #if canImport(NHShelfRust)
            if entry.card.pageCount > 0, (saved ?? 1) <= entry.card.pageCount {
                return .stored(card.id, AppleCore.coverPage(count: entry.card.pageCount, saved: saved))
            }
            #endif
            return .stored(card.id, saved ?? 1)
        }
        if let saved = entry?.offline?.saved, let first = saved.min() {
            if let custom = entry?.coverPage?.number, saved.contains(custom) { return .stored(card.id,custom) }
            return .stored(card.id, first)
        }
        return entry?.coverPage?.thumbnail ?? (card.id.folder != nil ? entry?.card.cover ?? card.cover : card.cover)
    }

    func changeCover(_ card: Card, page: ComicPage?) {
        library.update(card) { $0.coverPage = page }
        hint(page.map { "已将第 \($0.number) 页设为封面" } ?? "已恢复默认封面", symbol: "book.closed")
        persist()
    }

    func book(_ id: BookID, allowDownload: Bool = true) async throws -> Book {
        guard active else { throw CancellationError() }
        if library[id]?.downloaded == true || library[id]?.offline != nil {
            var book: Book
            if let partial = library[id]?.offline { book = try await books.read(id,coverage: partial) }
            else { book = try await books.read(id) }
            try Task.checkCancellation()
            guard active else { throw CancellationError() }
            if let labels = library[id]?.fileLabels { book.card = labels.applying(to: book.card) }
            if let known = library[id]?.card, known.tags.count > book.card.tags.count {
                book.card.tags = known.tags
                book.card.tagIDs = known.tagIDs
            }
            return book
        }
        if let folder = id.folder {
            guard let item = library[id], item.sourceMissing != true else { throw ShelfError.folderChanged }
            do {
                var book: Book
                if allowDownload {
                    book = try await details.get(id, priority: .visible) { [mounted] in try await mounted.open(item.card) }
                } else {
                    book = try await mounted.open(item.card, allowDownload: false)
                }
                try Task.checkCancellation()
                guard active, library[id]?.card.cover == book.card.cover, library[id]?.sourceMissing != true else {
                    throw ShelfError.folderChanged
                }
                if let labels = library[id]?.fileLabels { book.card = labels.applying(to: book.card) }
                if item.card != book.card {
                    library[id]?.migrateReading()
                    if book.card.pageCount > item.card.pageCount { library[id]?.roundFinished = false }
                    library[id]?.card = book.card
                    library[id]?.clampProgress()
                    if item.card.sourceGalleryID != book.card.sourceGalleryID ||
                        item.card.volume != book.card.volume { library.indexVersions() }
                    persist()
                }
                return book
            } catch {
                if error as? ShelfError == .folderAccess { folderErrors[folder] = ShelfError.message(error) }
                throw error
            }
        }
        let revision = favoriteRevision
        let book = try await details.get(id, priority: .visible) { [api] in try await api.detail(id) }
        try Task.checkCancellation()
        guard active else { throw CancellationError() }
        if let value = book.favorited, !syncing, pending[id] == nil, (changed[id] ?? 0) <= revision,
           (library[id]?.favorite ?? false) != value {
            library.markFavorite(book.card, value, discovered: true)
            if value { frozenFavorites?.append(id.key) }
            else { frozenFavorites?.removeAll { $0 == id.key } }
            tastesChanged()
            persist()
        }
        return book
    }

    func read(_ card: Card, book: Book? = nil, at page: Int? = nil, privately: Bool = false,
              preview: Bool = false, queue: [Card]? = nil, returnToList: (@MainActor () -> Void)? = nil) {
        guard active, !readingBlocked, reader?.card.id != card.id else { return }
        if card.id.folder != nil, library[card.id] == nil || library.connectedMount(for: card.id) == nil {
            report(ShelfError.folderChanged)
            return
        }
        let target = page ?? (privateMode || library[card.id]?.finished == true ? 1 : library[card.id]?.page ?? 1)
        let stored = library[card.id]?.downloaded == true
        let partial = library[card.id]?.offline
        guard stored || partial != nil || !card.id.isImport else { report(ShelfError.missing); return }
        let usesLocalPages = book?.pages.first?.image == .stored(card.id, 1)
        let validMount = card.id.folder == nil ||
            (library[card.id]?.sourceMissing != true && library[card.id]?.card.cover == book?.card.cover)
        reader = ReaderRequest(card: card, initial: partial == nil && usesLocalPages == stored && validMount ? book : nil,
                               page: max(1, target), settings: library[card.id]?.preset ?? library.settings,
                               privateReading: privately || !options.keepHistory || privateMode,
                               preview: preview,
                               stripOffset: !privateMode && page == nil && library[card.id]?.finished != true ? library[card.id]?.stripOffset : nil,
                               queue: options.showNextBook ? (queue ?? library.localQueue(after: card)) : [],
                               returnToList: returnToList ?? reader?.returnToList)
    }

    func resumeAlternative(_ card: Card, after failure: ReaderRequest) {
        guard reader?.id == failure.id, library[card.id]?.sourceMissing != true,
              library.alternatives(for:failure.card).contains(where: { $0.id == card.id }) else { return }
        let aligned = library.versions.page(failure.page,from: failure.card,to: card)
        read(card,at: aligned,privately: failure.privateReading,preview: failure.preview,queue: failure.queue)
    }

    func logReading(_ card: Card, seconds: TimeInterval) {
        guard canRecord, seconds.isFinite, seconds >= 1 else { return }
        library.update(card) { $0.readingSeconds = ($0.readingSeconds ?? 0) + seconds }
        tastesChanged()
        persist()
    }

    func record(_ card: Card, page: Int, lastVisible: Int? = nil, completed: Bool? = nil,
                stripOffset: Double? = nil, thumbnail: Artwork? = nil) {
        guard canRecord, reader == nil || reader?.card.id == card.id else { return }
        library.record(card, page: page, lastVisible: lastVisible, completed: completed,
                       stripOffset: stripOffset, thumbnail: thumbnail)
        #if os(iOS) && canImport(NHShelfRust)
        windows.schedule(self, book: card.id)
        #endif
        if library.explore.options.learnReading && options.keepHistory && reader?.privateReading != true {
            var evidence = library[card.id]?.readingEvidence ?? ReadingEvidence()
            evidence.viewed(page, through: lastVisible ?? page, count: card.pageCount, now: Date())
            library[card.id]?.readingEvidence = evidence
        }
        persist()
    }

    func bookmark(_ card: Card, page: Int) {
        feedback(.bookmark)
        library.update(card) {
            if !$0.bookmarks.insert(page).inserted { $0.bookmarks.remove(page) }
        }
        let marked = library[card.id]?.bookmarks.contains(page) == true
        hint(marked ? "已为第 \(page) 页添加书签" : "已移除第 \(page) 页书签", symbol: marked ? "bookmark.fill" : "bookmark.slash")
        persist()
    }

    func isFavorite(_ id: BookID) -> Bool { pending[id] ?? collection[id]?.favorite ?? false }
    func favoritePending(_ id: BookID) -> Bool { pending[id] != nil }

    func heart(_ card: Card) {
        guard !favoritePending(card.id) else { return }
        if isFavorite(card.id) { removal = card }
        else { setFavorite(card, to: true) }
    }

    func setFavorite(_ card: Card, to desired: Bool) {
        let id = card.id
        guard active, !favoritePending(id) else { return }
        if id.remote != nil && !profile.signedIn { report(ShelfError.credentials); return }
        feedback(.heart)
        favoriteRevision += 1
        changed[id] = favoriteRevision
        pending[id] = desired
        exploration.invalidate()
        favoriteTasks[id] = Task {
            defer {
                favoriteRevision += 1
                changed[id] = favoriteRevision
                pending[id] = nil
                favoriteTasks[id] = nil
                if active && library[id]?.favorite == desired { tastesChanged() }
                else { exploration.invalidate() }
            }
            do {
                if id.remote != nil {
                    let confirmed = try await api.favorite(id, desired: desired)
                    guard confirmed == desired else { throw ShelfError.favoriteUnconfirmed }
                }
                try Task.checkCancellation()
                guard active else { return }
                library.markFavorite(card, desired)
                frozenFavorites?.removeAll { $0 == id.key }
                if desired { frozenFavorites?.insert(id.key, at: 0) }
                if desired {
                    hint("已收藏", symbol: "heart.fill")
                } else {
                    let edit = changed[id]
                    hint("已取消收藏", symbol: "heart") { store in
                        guard store.changed[id] == edit || !store.isFavorite(id), !store.favoritePending(id),
                              store.library[id]?.favorite == false else { return }
                        store.setFavorite(card, to: true)
                    }
                }
                persist()
            } catch {
                guard active && !Task.isCancelled else { return }
                if case ShelfError.tooMany = error, api.requestStatus != nil {
                    notice = Notice(title: "站点限流，收藏状态没有更改。倒计时结束后可重试。", retryFavorite: (card, desired))
                    return
                }
                notice = Notice(title: ShelfError.message(error), retryFavorite: (card, desired))
            }
        }
    }

    /// Start with the first verified page on an empty device. The remaining
    /// pages keep syncing at the normal rate without blocking exploration.
    func loadInitialFavorites() async {
        guard profile.signedIn, options.autoSyncFavorites, active, !Task.isCancelled,
              !library.entries.values.contains(where: { $0.favorite && $0.sourceMissing != true }) else { return }
        let (pages, waiter) = AsyncStream<Void>.makeStream()
        let ticket = UUID()
        firstPageWaiters[ticket] = waiter
        defer { firstPageWaiters.removeValue(forKey: ticket)?.finish() }
        if !syncing, favoriteBootstrap == nil {
            favoriteBootstrap = Task { [weak self] in
                guard let self else { return }
                await syncFavorites()
                finishFirstPage()
                favoriteBootstrap = nil
            }
        }
        for await _ in pages { break }
    }

    private func finishFirstPage() {
        for waiter in firstPageWaiters.values { waiter.finish() }
        firstPageWaiters.removeAll()
    }

    /// Only a verified complete snapshot may remove memberships. Incomplete
    /// syncs and concurrent heart edits preserve the last committed shelf.
    func syncFavorites(manual: Bool = false) async {
        if manual { favoriteVisitOrder = nil }
        guard active, profile.signedIn, !syncing, pending.isEmpty else { return }
        guard manual || options.autoSyncFavorites else { return }
        if let last = library.lastFavoriteSync, Date().timeIntervalSince(last) < (manual ? 12 : 600) { return }
        syncing = true
        defer {
            syncing = false
            finishFirstPage()
        }
        var revision = favoriteRevision
        var serviceOrder = [BookID]()
        var completed = false
        defer {
            // An interrupted sync proves the order of its prefix, never removals.
            if !completed, !serviceOrder.isEmpty, active, revision == favoriteRevision, pending.isEmpty {
                library.orderConfirmedFavorites(serviceOrder)
                persist()
            }
        }
        do {
            var page = 1
            var expected: Int?
            var count: Int?
            var seen = Set<BookID>()
            repeat {
                let result = try await api.list(.favorites, page: page)
                try Task.checkCancellation()
                guard active && revision == favoriteRevision && pending.isEmpty else { return }
                if page == 1 { expected = result.pageCount; count = result.total }
                guard expected == result.pageCount, count == result.total,
                      result.items.allSatisfy({ $0.id.remote != nil && seen.insert($0.id).inserted }) else {
                    throw ShelfError.invalidResponse
                }
                // Show each verified page without waiting for the last page of a large library.
                // Never infer a removal from a rate limit, duplicate page or interrupted refresh.
                guard count.map({ seen.count <= $0 }) ?? true else { throw ShelfError.invalidResponse }
                favoriteRevision += 1
                revision = favoriteRevision
                let newOnFirstPage = page == 1 && result.pageCount > 1 &&
                    result.items.contains { library[$0.id]?.favorite != true }
                for card in result.items {
                    changed[card.id] = revision
                    serviceOrder.append(card.id)
                    if library[card.id]?.favorite != true { frozenFavorites?.append(card.id.key) }
                    library.markFavorite(card, true, discovered: true)
                }
                if newOnFirstPage { library.orderConfirmedFavorites(serviceOrder) }
                if page == 1 { finishFirstPage() }
                persist()
                if page >= result.pageCount { break }
                page += 1
            } while true
            guard count == nil || count == seen.count else { throw ShelfError.invalidResponse }
            for item in library.entries.values where item.favorite && item.card.id.remote != nil && !seen.contains(item.card.id) {
                changed[item.card.id] = favoriteRevision + 1
            }
            library.reconcileFavorites(serviceOrder)
            completed = true
            tastesChanged()
            favoriteRevision += 1
            library.lastFavoriteSync = Date()
            persist()
        } catch {
            // An automatic sync must never block browsing the local shelf.
            if manual { report(error) }
        }
    }

    func clearCache() async {
        do {
            exploration.cancel()
            await recommendations.clear()
            await api.clearCache()
            try await images.clear()
            try await disk.clearLists()
            if !exporting { try await books.clearExports() }
        } catch { report(error) }
    }
}

extension ShelfStore {
    func rememberTag(_ tag: Tag) {
        guard active, options.keepSearches, !privateMode else { return }
        var values = library.recentTags ?? []
        guard values.first?.ruleKey != tag.ruleKey else { return }
        values.removeAll { $0.ruleKey == tag.ruleKey }
        values.insert(tag, at: 0)
        library.recentTags = Array(values.prefix(24))
        persist()
    }

    func togglePinnedTag(_ tag: Tag) {
        var tags = library.starredTags ?? []
        if tags.contains(where: { $0.ruleKey == tag.ruleKey }) {
            tags.removeAll { $0.ruleKey == tag.ruleKey }
        } else { tags.insert(tag, at: 0) }
        library.starredTags = tags.isEmpty ? nil : tags
        persist()
    }

    func toggleFollow(_ tags: [Tag]) {
        guard active, !tags.isEmpty else { return }
        stopFollowRefresh()
        let rule = FollowRule(tags: tags)
        var rules = library.follows ?? []
        if rules.contains(where: { $0.keys == rule.keys }) {
            rules.removeAll { $0.keys == rule.keys }
            hint("已取消关注", symbol: "bell.slash")
        } else {
            rules.insert(rule, at: 0)
            hint(privateMode ? "已关注，退出隐私后可在发现中查看" : "已关注，可在发现中查看", symbol: "bell")
        }
        library.follows = rules.isEmpty ? nil : rules
        library.mergeFollows([])
        library.following?.checked.removeAll()
        persist()
    }

    func toggleExclusion(_ tag: Tag) {
        var preferences = library.explore.options
        let key = BookTraits.normalized(tag.typedName)
        if preferences.excluded.contains(where: { BookTraits.normalized($0) == key }) {
            preferences.excluded.removeAll { BookTraits.normalized($0) == key }
            hint(privateMode ? "本次已解除排除，退出隐私后恢复" : "已解除排除", symbol: "checkmark")
        } else {
            preferences.excluded.append(tag.typedName)
            hint(privateMode ? "仅本次隐私浏览排除此标签" : "探索不再推荐此标签", symbol: "eye.slash")
        }
        applyExplorationOptions(preferences)
    }
}
