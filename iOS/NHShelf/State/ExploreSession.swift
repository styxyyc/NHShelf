import Foundation
import Observation

@MainActor @Observable
final class ExploreSession {
    let prefetch = BrowsePlan()
    var loading = false
    var message: String?
    var shortcut = 0
    @ObservationIgnored var generation = UUID()
    @ObservationIgnored var revision = 0
    @ObservationIgnored var work: Task<Void, Never>?
    @ObservationIgnored var rerank: Task<Void, Never>?
    var ready: RecommendationBatch?
    @ObservationIgnored var population: RecommendationPool?
    @ObservationIgnored var paused = [ExploreMode: RecommendationPool]()
    @ObservationIgnored var related = [Card]()
    @ObservationIgnored var needsAdaptation = Set<ExploreMode>()

    func invalidate() {
        revision &+= 1
        ready = nil
        rerank?.cancel()
        rerank = nil
    }

    func cancel(keepingPool: Bool = false) {
        invalidate()
        generation = UUID()
        work?.cancel()
        work = nil
        message = nil
        loading = false
        if !keepingPool {
            population = nil
            paused.removeAll()
            related = []
        }
    }
}

extension ShelfStore {
    func exploreSimilar(to card: Card, related: [Card] = []) {
        guard active else { return }
        exploration.shortcut &+= 1
        select(.explore)
        chooseSource(.similar, seed: card, related: related)
    }

    func chooseSource(_ mode: ExploreMode, seed: Card? = nil, related: [Card] = []) {
        guard active else { return }
        exploration.cancel(keepingPool: true)
        if let current = exploration.population { exploration.paused[current.mode] = current }
        library.explore.select(mode, seed: seed)
        let saved = exploration.paused.removeValue(forKey: mode)
        exploration.population = saved?.seed == library.explore.seed?.id ? saved : nil
        exploration.related = mode == .similar ? related : []
        persist()
        resumeExplore()
    }

    func resumeExplore() {
        guard active, !exploration.loading, library.lastTab == HomeTab.explore.rawValue else { return }
        let day = Exploration.localDay(.now)
        library.explore.prune(day: day)
        if library.explore.deck.current == nil ||
            (library.explore.mode == .daily && library.explore.deck.issuedDay != day && !library.explore.reviewing) {
            requestBatch()
        } else if exploration.needsAdaptation.contains(library.explore.mode) {
            adjustTail()
        }
    }

    /// A page turn can promote an existing preparation to a foreground
    /// request. It must never race another call for the same last card.
    func requestBatch(preload: Bool = false) {
        guard active, !exploration.loading, !inBackground else { return }
        let session = exploration
        if library.explore.reviewing {
            if !preload { swapRecommendations() }
            return
        }
        if let ready = session.ready, ready.pool.day == Exploration.localDay(.now),
           Date().timeIntervalSince(ready.pool.fetched) < 4 * 3600,
           !ready.choices.contains(where: { library[$0.card.id]?.favorite == true }),
           ready.pool.mode == library.explore.mode, ready.pool.seed == library.explore.seed?.id {
            if !preload { publishBatch(ready) }
            return
        }
        if !preload { session.loading = true; session.message = nil }
        if session.work != nil { return }
        let token = UUID()
        session.generation = token
        session.work = Task(priority: preload ? .utility : .userInitiated) { [weak self] in
            guard let self else { return }
            defer {
                if session.generation == token {
                    session.work = nil
                    session.loading = false
                }
            }
            if library.explore.mode == .favorites { await loadInitialFavorites() }
            if let basis = library.explore.seed, basis.tags.isEmpty,
               (basis.id.folder != nil && basis.pageCount == 0) || (basis.id.remote != nil && basis.tagIDs.isEmpty),
               let book = try? await book(basis.id, allowDownload: false) {
                guard active, !Task.isCancelled, session.generation == token, library.explore.seed?.id == basis.id else { return }
                library.explore.select(.similar, seed: book.card)
                if session.related.isEmpty { session.related = book.related }
                persist()
            }
            while active && !Task.isCancelled && session.generation == token {
                let revision = session.revision
                do {
                    let result = try await recommendations.prepare(library, pending: Set(favoriteTasks.keys),
                        related: session.related, previous: session.population)
                    guard active, !Task.isCancelled, session.generation == token else { return }
                    if session.revision != revision || result.pool.day != Exploration.localDay(.now) { continue }
                    // A later page of a partial favorite sync may have arrived
                    // while scoring, before the complete profile is committed.
                    if result.choices.contains(where: { library[$0.card.id]?.favorite == true }) { continue }
                    if session.loading { publishBatch(result) }
                    else { session.ready = result }
                } catch {
                    guard !Task.isCancelled, active, session.generation == token else { return }
                    if session.revision != revision { continue }
                    if session.loading {
                        session.message = (error as? ExploreIssue)?.errorDescription ?? ShelfError.message(error)
                    }
                }
                return
            }
        }
    }

    private func publishBatch(_ result: RecommendationBatch) {
        exploration.ready = nil
        exploration.rerank?.cancel()
        exploration.message = result.message
        if result.choices.isEmpty {
            updateExploration { state in state.recordAttempt(result.nextRound) }
        } else {
            updateExploration { state in
                state.publish(result.choices, day: result.pool.day, round: result.nextRound)
                state.deck.origins = result.pool.origins(for: state.deck.cards)
            }
            exploration.population = result.pool
            exploration.needsAdaptation.remove(library.explore.mode)
        }
        persist()
    }

    func showRecommendation(_ id: BookID) {
        guard active, library.lastTab == HomeTab.explore.rawValue, !inBackground,
              reader == nil, library.explore.deck.current?.id == id else { return }
        let day = Exploration.localDay(.now)
        if library.explore.mode == .daily, library.explore.deck.issuedDay != day,
           !library.explore.reviewing && exploration.loading { return }
        guard !privateMode, library.pauseExploreHistory != true else { return }
        // A mutating getter would invalidate every observer of Library even
        // when the outgoing card is already recorded in the current session.
        if library.explore.hasDisplayed(id,day:day),
           library.exploreVisits?.first?.card.id == id { return }
        let changed = updateExploration { state in state.displayed(id, day: day) }
        let deck = library.explore.deck
        if let card = deck.current, library.exploreVisits?.first?.card.id != id || changed {
            var records = library.exploreVisits ?? []
            let mode = library.explore.mode
            records.removeAll { $0.card.id == id && $0.mode == mode && Calendar.current.isDateInToday($0.time) }
            records.insert(ExploreVisit(id: UUID(), card: card, mode: mode, seed: library.explore.seed?.id,
                                        batch: deck.batch, index: deck.index, time: Date()), at: 0)
            recordVisits(Array(records.prefix(300)))
            persist()
        } else if changed { persist() }
    }

    @discardableResult func restoreVisit(_ visit: ExploreVisit) -> Bool {
        guard active, !privateMode, library[visit.card.id]?.sourceMissing != true,
              library.explore.restorePosition(visit) else { return false }
        exploration.cancel()
        persist()
        return true
    }

    func stopSpeculativeBatch() {
        guard !exploration.loading, let work = exploration.work else { return }
        exploration.generation = UUID()
        work.cancel()
        exploration.work = nil
    }

    func prepareNextIfNeeded(after id: BookID) {
        let deck = library.explore.deck
        guard active, options.preloadExplore, !inBackground, library.lastTab == HomeTab.explore.rawValue,
              reader == nil, deck.current?.id == id,
              exploration.prefetch.plan(deck.index...deck.index, total: deck.cards.count, explore: true).more,
              !library.explore.reviewing, exploration.message == nil else { return }
        requestBatch(preload: true)
    }

    func swapRecommendations() {
        guard active, library.explore.previous != nil else { return }
        exploration.cancel(keepingPool: true)
        updateExploration { state in state.swapDecks() }
        if !library.explore.reviewing && exploration.needsAdaptation.contains(library.explore.mode) { adjustTail() }
        persist()
    }

    // Partial sync pages are authoritative for additions. Keep the whole
    // viewed prefix, including cards ahead of the cursor after going back.
    private func removeUnseenFavorites() {
        let deck = library.explore.deck
        for card in deck.cards.dropFirst(deck.lastShown + 1) where library[card.id]?.favorite == true {
            library.explore.deck.remove(card.id)
        }
    }

    func moveRecommendation(_ step: Int) {
        guard active, step != 0, !exploration.loading else { return }
        if step > 0 { removeUnseenFavorites() }
        let deck = library.explore.deck
        if let current = deck.current { showRecommendation(current.id) }
        if step > 0 && deck.index + 1 == deck.cards.count {
            requestBatch()
        } else if step < 0 && deck.index == 0 {
            if !library.explore.reviewing { swapRecommendations() }
        } else {
            exploration.message = nil
            updateExploration { state in state.deck.move(step) }
            persist()
        }
    }

    func reactToRecommendation(_ value: Reaction, for expected: BookID? = nil, lessTagIDs: Set<Int>? = nil,
                               language: String? = nil) {
        guard active, !privateMode, !exploration.loading, let card = library.explore.deck.current,
              expected == nil || expected == card.id else { return }
        showRecommendation(card.id)
        if value != .like { removeUnseenFavorites() }
        let wasLast = library.explore.deck.index == library.explore.deck.cards.count - 1
        let key = card.id.key
        let priorVote = library.explore.votes[key]
        let prior = library.explore.feedback[key]
        let change = library.explore.react(value, lessTagIDs: lessTagIDs, language: language)
        let updated = library.explore.votes[key]
        let undo: (ShelfStore) -> Void = { store in
            guard !store.privateMode, store.library.explore.feedback[key] == change,
                  store.library.explore.votes[key] == updated else { return }
            store.library.explore.restoreVote(key, reaction: prior, vote: priorVote)
            store.tastesChanged()
            store.persist()
        }
        switch value {
        case .like:
            hint(change == nil ? "已撤销偏好" : "将推荐更多相似作品",
                 symbol: change == nil ? "arrow.uturn.backward" : "hand.thumbsup", undo: undo)
        case .skip, .seen:
            let suffix = (hideTitles || privacyActive) ? "" : "《\(card.title.prefix(18))》"
            hint((value == .seen ? "已看过" : "已少看") + suffix,
                 symbol: value == .seen ? "checkmark" : "hand.thumbsdown.fill", undo: undo)
            if !wasLast { library.explore.deck.move(1) }
        case .block:
            hint("已屏蔽作品", symbol: "eye.slash", undo: undo)
        }
        tastesChanged()
        persist()
        if value != .like && wasLast { requestBatch() }
    }

    func tastesChanged() {
        exploration.invalidate()
        exploration.needsAdaptation.formUnion(ExploreMode.allCases)
        if library.lastTab == HomeTab.explore.rawValue && !exploration.loading { adjustTail() }
    }

    private func adjustTail() {
        let session = exploration
        let deck = library.explore.deck
        guard !library.explore.reviewing, deck.lastShown + 1 < deck.cards.count else { return }
        let revision = session.revision
        session.rerank?.cancel()
        session.rerank = Task { [weak self] in
            guard let self else { return }
            while active && !Task.isCancelled && session.revision == revision {
                let before = library.explore.deck
                guard let ranked = try? await recommendations.adapt(library, pending: Set(favoriteTasks.keys),
                            pool: session.population) else { return }
                guard !Task.isCancelled, active, session.revision == revision else { return }
                let latest = library.explore.deck
                guard before.batch == latest.batch else { return }
                // If the user turned another page while ranking, extend the
                // immutable prefix instead of replacing that newly seen card.
                if before.lastShown != latest.lastShown { continue }
                library.explore.deck.updateTail(ranked)
                if let pool = session.population, pool.fetched == latest.origins?.fetched {
                    library.explore.deck.origins = pool.origins(for: library.explore.deck.cards)
                }
                session.needsAdaptation.remove(library.explore.mode)
                persist()
                return
            }
        }
    }

    func applyExplorationOptions(_ preferences: ExplorePreferences) {
        guard library.explore.options != preferences else { return }
        let wasLearning = library.explore.options.learnReading
        library.explore.options = preferences
        if wasLearning && !preferences.learnReading {
            for key in Array(library.entries.keys) where library.entries[key]?.readingEvidence != nil {
                library.entries[key]?.readingEvidence = nil
            }
        }
        exploration.cancel()
        tastesChanged()
        persist()
    }

    func resetExploreFeedback(key: String? = nil) {
        if let key { library.explore.undo(key) }
        else { library.explore.resetFeedback() }
        tastesChanged()
        persist()
    }
}
