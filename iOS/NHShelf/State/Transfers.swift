import Foundation

extension ShelfStore {
    func enqueue(_ card: Card, from page: Int? = nil) {
        guard active, !removing, inspecting != card.id, card.id.folder == nil, !card.id.isImport, library[card.id]?.downloaded != true,
              !library.transfers.contains(where: { $0.id == card.id }) else { return }
        if card.id.remote != nil && !profile.signedIn {
            report(ShelfError.credentials)
            return
        }
        feedback(.download)
        let first = page.map { min(max(1,$0),max(1,card.pageCount)) }
        let coverage = library[card.id]?.offline
        library.transfers.append(Transfer(card: card, fromPage: first ?? (coverage == nil ? nil : 1), savedPages: coverage?.saved.count))
        tastesChanged()
        hint("已加入下载队列", symbol: "arrow.down.circle")
        persist()
        startQueue()
    }

    func retryFailures() {
        for t in library.transfers where t.state == .failed { resume(t.id) }
    }

    func moveTransfer(_ id: BookID, offset: Int) {
        guard active, let index = library.transfers.firstIndex(where: { $0.id == id }) else { return }
        let target = min(library.transfers.count-1,max(0,index+offset))
        guard target != index else { return }
        let item = library.transfers.remove(at: index)
        library.transfers.insert(item, at: target)
        persist()
        if let running, library.transfers.first(where: { $0.state == .queued || $0.state == .active })?.id != running {
            preemptDownload()
        }
    }

    func prioritize(_ id: BookID) {
        guard let index = library.transfers.firstIndex(where: { $0.id == id }) else { return }
        moveTransfer(id, offset: -index)
        resume(id)
        if let running, running != id, !waitsForWiFi(id) { preemptDownload() }
    }

    func preemptDownload() {
        guard let running else { return }
        edit(running) { if $0.state == .active { $0.state = .queued } }
        queueTask?.cancel()
    }

    private func edit(_ id: BookID, _ update: (inout Transfer) -> Void) {
        guard let index = library.transfers.firstIndex(where: { $0.id == id }) else { return }
        update(&library.transfers[index])
    }

    func pause(_ id: BookID) {
        edit(id) { $0.state = .paused }
        if running == id { queueTask?.cancel() }
        persist()
    }

    func pauseAll() {
        for t in library.transfers where t.state == .active || t.state == .queued { pause(t.id) }
    }

    func resumeAll() {
        for t in library.transfers where t.state == .failed || t.state == .paused { resume(t.id) }
    }

    func resume(_ id: BookID) {
        edit(id) {
            guard $0.state == .paused || $0.state == .failed else { return }
            $0.state = .queued
            $0.message = nil
            $0.retryAfter = nil
        }
        persist()
        startQueue()
    }

    func cancel(_ id: BookID) {
        library.transfers.removeAll { $0.id == id }
        tastesChanged()
        if running == id { queueTask?.cancel() }
        else { disk.paths.clearPartial(id) }
        persist()
    }

    func background() async {
        readingSync.pause()
        inBackground = true
        resumeQueueTask?.cancel()
        if let running { pause(running) }
        do { try await flush() } catch { report(error) }
        await disk.backup.flush()
        await images.memoryWarning()
    }

    func foreground() {
        inBackground = false
        persist()
        startQueue()
    }

    func startQueue() {
        guard active, !inBackground, queueTask == nil else { return }
        if options.downloadWiFi && library.transfers.contains(where: { $0.state == .queued && $0.id.remote != nil }) {
            if networkWatcher == nil { networkWatcher = DownloadNetwork(store: self) }
        } else if let watcher = networkWatcher {
            watcher.cancel()
            networkWatcher = nil
            wifiReady = nil
        }
        guard let next = library.transfers.first(where: { $0.state == .queued && !waitsForWiFi($0.id) }) else { return }
        // A single 429 must not turn every remaining download into a failed one.
        // Only still-unsent queue items restart automatically. Failed writes require user action.
        resumeQueueTask?.cancel()
        if let until = api.requestStatus?.serverUntil, until > Date(), next.id.remote != nil {
            resumeQueueTask = Task { [weak self] in
                do { try await Task.sleep(for: .seconds(max(0, until.timeIntervalSinceNow))) } catch { return }
                self?.startQueue()
            }
            return
        }
        let id = next.id
        let token = UUID()
        queueToken = token
        running = id
        edit(id) { $0.state = .active }
        let onlyWiFi = options.downloadWiFi
        queueTask = Task(priority: .utility) { [self] in
            defer {
                if !library.transfers.contains(where: { $0.id == id }) { disk.paths.clearPartial(id) }
                running = nil
                queueTask = nil
                queueToken = nil
                persist()
                startQueue()
            }
            let progress: @Sendable (Double) -> Void = { [weak self] value in
                Task { @MainActor in
                    guard let self, self.queueToken == token else { return }
                    self.edit(id) {
                        if $0.state == .active {
                            $0.fraction = value
                            if id.remote == nil { $0.savedPages = Int(value * Double($0.card.pageCount)) }
                        }
                    }
                }
            }
            do {
                try await flush()
                try Task.checkCancellation()
                let outcome = try await DownloadPolicy.$onlyWiFi.withValue(onlyWiFi) {
                    try await Throttle.$demand.withValue(.maintenance) {
                        try await transfer(next, token: token, progress: progress)
                    }
                }
                // Once a page or a complete book has been committed atomically,
                // keep it even if the app was backgrounded during the rename.
                commit(outcome.0, coverage: outcome.1)
                if queueToken == token { library.transfers.removeAll { $0.id == id } }
            } catch {
                if let start = next.fromPage {
                    let known = library[id]?.offline
                    let total = max(next.card.pageCount, library.transfers.first { $0.id == id }?.card.pageCount ?? 0)
                    let coverage = await books.coverage(id, total: total)
                    if !coverage.saved.isEmpty {
                        let valid = if !Task.isCancelled { try? await books.inspect(id, total: total) } else { known }
                        let current = valid ?? coverage
                        commit(next.card,coverage: current, finished: false)
                        edit(id) { $0.savedPages = current.saved.count; $0.fromPage = start }
                    }
                }
                let canceled = Task.isCancelled || error is CancellationError
                edit(id) {
                    guard $0.state == .active else { return }
                    $0.state = canceled ? .paused : .failed
                    if case ShelfError.tooMany(let seconds) = error, !canceled {
                        $0.message = "站点限流，稍后可继续"
                        $0.retryAfter = Date().addingTimeInterval(Double(seconds))
                    } else {
                        $0.message = canceled ? nil : ShelfError.message(error)
                    }
                }
            }
        }
    }

    private func transfer(_ next: Transfer, token: UUID, progress: @escaping @Sendable (Double) -> Void)
        async throws -> (Card, OfflineCoverage?) {
        let id = next.id
        if let start = next.fromPage {
            if library[id]?.offline != nil, let restored = try await books.restoreIndexIfNeeded(id) {
                var card = library[id]?.card ?? restored
                card.contentKey = restored.contentKey
                card.pageCount = restored.pageCount
                return (card,nil)
            }
            let source = try await api.detail(id)
            try Task.checkCancellation()
            guard source.id == id, active, queueToken == token else { throw CancellationError() }
            let existing = library[id]?.offline
            guard existing == nil || existing?.total == source.pages.count else { throw ShelfError.differentEdition }
            edit(id) { $0.card.pageCount = source.pages.count }
            return try await books.saveRange(source, from: start, images: images) { [weak self] completed, total in
                Task { @MainActor in
                    guard let self, self.queueToken == token else { return }
                    self.edit(id) { task in
                        guard task.state == .active else { return }
                        task.savedPages = completed
                        task.fraction = Double(completed)/Double(max(total,1))
                    }
                }
            }
        }
        try await books.prepareSpace(next.card.pageCount,archive: id.remote != nil)
        if id.remote != nil {
            let part = disk.paths.partial(id)
            try await api.archive(id, to: part, progress: progress)
            try Task.checkCancellation()
            let known = library[id]?.card
            let metadata = (known?.tags.count ?? 0) > next.card.tags.count ? (known ?? next.card) : next.card
            do { return (try await books.installArchive(part, card: metadata).card, nil) }
            catch {
                if !(error is CancellationError) && error as? ShelfError != .insufficientSpace { disk.paths.clearPartial(id) }
                throw error
            }
        }
        let source = try await api.detail(id)
        return (try await books.installSample(source, progress: progress).card, nil)
    }

    private func commit(_ card: Card, coverage: OfflineCoverage?, finished: Bool = true) {
        let complete = finished && (coverage?.complete ?? true)
        library.update(card) { entry in
            if complete || entry.card.tags.count <= card.tags.count { entry.card = card }
            if let coverage { entry.card.pageCount = coverage.total }
            entry.downloaded = complete
            entry.offline = complete ? nil : coverage
        }
        if complete { library.indexVersions() }
        tastesChanged()
        persist()
    }

    func inspectCopy(_ id: BookID, repair: Bool = false) async throws -> OfflineCoverage {
        guard active, let entry = library[id], !removing, inspecting == nil,
              !library.transfers.contains(where: { $0.id == id }) else { throw ShelfError.unavailable }
        inspecting = id
        defer { inspecting = nil }
        let result: OfflineCoverage
        if id.isImport && repair { result = try await books.recoverImport(entry.unedited) }
        else { result = try await books.inspect(id,total: entry.card.pageCount) }
        guard active && !Task.isCancelled else { throw CancellationError() }
        let manifest = result.complete && (try? disk.paths.localBook(id)) != nil
        commit(entry.card,coverage: result,finished: manifest)
        await images.memoryWarning()
        try await flush()
        return result
    }

    func importArchiveCopy(_ url: URL, open: Bool = false) async {
        guard active, !importing else { return }
        importing = true
        defer { importing = false }
        do {
            let book = try await books.importFile(url, archiveOnly: true)
            guard active else { return }
            registerImport(book)
            showShelf(.device)
            try await flush()
            if open && active { read(book.card, book: book) }
        } catch { report(error) }
    }

    private func registerImport(_ book: Book) {
        guard active, !replacing else { return }
        selectedFolder = nil
        importRevision += 1
        library.update(book.card) { $0.card = book.card; $0.downloaded = true; $0.importedAt = .now }
        library.indexVersions()
        persist()
    }

    func importSelection(_ urls: [URL]) async {
        guard active, !importing else { return }
        importing = true
        defer { importing = false }
        let images = urls.filter { ComicArchive.extensions.contains($0.pathExtension.lowercased()) }
        let others = urls.filter { !ComicArchive.extensions.contains($0.pathExtension.lowercased()) }
        var errors: [String] = []
        if !images.isEmpty {
            do { registerImport(try await books.importImages(images)) }
            catch { errors.append(ShelfError.message(error)) }
        }
        for url in others where active {
            do { registerImport(try await books.importFile(url)) }
            catch { errors.append(ShelfError.message(error)) }
        }
        if active, let message = errors.first { notice = Notice(title: message) }
    }

    func removeCopy(_ id: BookID) async {
        guard active, !exporting, !removing, inspecting != id,
              library[id]?.downloaded == true || library[id]?.offline != nil,
              !library.transfers.contains(where: { $0.id == id }) else { return }
        removing = true
        defer { removing = false }
        do {
            try await books.removeCopy(id)
            library.forgetCopy(id)
            tastesChanged()
            await images.memoryWarning()
            try await flush()
            if id.isImport, !replacing { try? FileManager.default.removeItem(at: disk.paths.removalReceipt(id)) }
        } catch { report(error) }
    }

    func prepareExport(_ id: BookID) async {
        guard active && !exporting && !removing else { return }
        exporting = true
        defer { exporting = false }
        exportURL = nil
        do {
            try await books.clearExports()
            exportURL = try await books.export(id)
        }
        catch { report(error) }
    }
}
