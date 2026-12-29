import SwiftUI
#if os(iOS)
import UIKit
#endif

extension ShelfStore {
    func resolveExploreTags(for id: BookID) async {
        guard active, !Task.isCancelled, library.explore.deck.current?.id == id else { return }
        let pending = library.explore.deck.pendingTagIDs
        guard !pending.isEmpty, let labels = try? await api.tags(pending), !labels.isEmpty,
              active, !Task.isCancelled, library.explore.deck.current?.id == id else { return }
        library.explore.deck.addTags(labels)
        persist()
    }
}

/// Reserve a fixed text area and control row for a given window. Varying
/// titles, tag availability and the current card must never size the deck.
private struct ExploreLayout {
    var sideBySide: Bool
    var showsTags: Bool
    var scrolling: Bool
    var coverWidth: CGFloat
    var infoHeight: CGFloat
    var spacing: CGFloat
    var compact: Bool

    init(size: CGSize, textScale: CGFloat, accessible: Bool) {
        let w = size.width, h = size.height
        let scale = max(1, textScale)
        sideBySide = w >= 550 && w > h && !accessible
        showsTags = w >= 650 && h > (sideBySide ? 480 : 840) && !accessible
        compact = h < 350
        spacing = compact ? 5 : h < 650 ? 10 : 16
        infoHeight = ceil((compact ? 77 : 131) * scale)
        // Allow for the action row, the 44pt feedback targets and the gaps.
        let floor = max(compact ? 115 : 134, 118 * scale)
        let tags = showsTags ? 56 * scale : 0
        let remaining = h - infoHeight - floor - tags - spacing * 2
        scrolling = accessible || (sideBySide ? remaining < -8 : remaining < 190)
        if sideBySide {
            coverWidth = max(84, min(430, (w - 408) * 0.86, (h - 32) * 0.72))
        } else {
            // Use the available room on a tall iPad even at larger type sizes.
            // A short window can scroll without reducing the cover to a sliver.
            let height = scrolling ? max(180, h * 0.54, remaining) : remaining
            coverWidth = min(496, w * 0.71, height * 0.72)
        }
    }
}

/// The contents of the menu depend on a handful of capabilities, not the
/// identity of every card. Resolve the target only when an action is chosen.
private struct ExploreMore: View {
    @Environment(ShelfStore.self) private var store
    @Environment(BookNavigation.self) private var navigation
    let hasCard: Bool
    let reviewing: Bool?
    let downloaded: Bool?
    let privateMode: Bool
    @Binding var why: Bool
    @Binding var history: Bool
    @Binding var preferences: Bool
    @Binding var blocking: Bool

    private var deck: Deck { store.library.explore.deck }

    var body: some View {
        Menu {
            if let reviewing {
                Button { store.swapRecommendations() } label: {
                    Label(reviewing ? "返回当前批" : "回看上一批", systemImage: "clock.arrow.circlepath")
                }.accessibilityIdentifier("explore-previous")
            }
            if hasCard {
                Button {
                    if let card = deck.current { store.chooseSource(.similar, seed: card) }
                } label: { Label("以这本书探索", systemImage: "sparkles") }
                Button { why = true } label: { Label("为什么推荐", systemImage: "lightbulb") }
                Button {
                    if let card = deck.current { navigation.show(card, sequence: ReadingSequence(deck.cards)) }
                } label: { Label("查看详情", systemImage: "info.circle") }
                .accessibilityIdentifier("explore-details")
                if !privateMode {
                    Button {
                        if let id = deck.current?.id { store.reactToRecommendation(.seen, for: id) }
                    } label: { Label("已看过", systemImage: "checkmark.circle") }
                    .accessibilityIdentifier("explore-seen")
                }
                if let downloaded {
                    Button {
                        if let card = deck.current, !card.id.onDeviceOnly,
                           store.collection[card.id]?.downloaded != true { store.enqueue(card) }
                    } label: { Label("下载", systemImage: "arrow.down.circle") }
                    .disabled(downloaded)
                }
            }
            Divider()
            if !privateMode {
                Button { history = true } label: { Label("探索历史", systemImage: "clock") }
                    .accessibilityIdentifier("explore-history")
            }
            Button { preferences = true } label: { Label("推荐设置", systemImage: "slider.horizontal.3") }
                .accessibilityIdentifier("explore-preferences")
            if hasCard && !privateMode {
                Button(role:.destructive) { blocking = true } label: { Label("屏蔽作品", systemImage:"eye.slash") }
            }
        } label: { Label("更多", systemImage:"ellipsis") }
        .tint(.primary).accessibilityIdentifier("explore-more")
    }
}

struct ExploreScreen: View {
    @Environment(ShelfStore.self) private var store
    @Environment(BookNavigation.self) private var navigation
    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    @Environment(\.dynamicTypeSize) private var type
    @ScaledMetric(relativeTo: .body) private var bodySize: CGFloat = 17
    @Environment(\.scenePhase) private var phase
    @State private var sourcePicker = false
    @State private var preferences = false
    @State private var why = false
    @State private var history = false
    @State private var less: Card?
    private var source: ExploreMode { store.library.explore.mode }
    private var busy: Bool { store.exploration.loading }
    @State private var blocking = false
    @State private var motion = ExploreMotion()
    @State private var visible = false
    private var deck: Deck { store.library.explore.deck }
    private var visibleCard: BookID? {
        guard visible, phase == .active, navigation.path.isEmpty, !sourcePicker, !preferences, !history, less == nil,
              store.library.lastTab == HomeTab.explore.rawValue, store.reader == nil else { return nil }
        return deck.current?.id
    }
    private var prepareAhead: Bool {
        visibleCard != nil && store.options.preloadExplore && store.canWarmBrowse && !store.library.explore.reviewing
    }

    private var fartherCovers: [Artwork] {
        guard prepareAhead else { return [] }
        let plan = store.exploration.prefetch.plan(deck.index...deck.index, total: deck.cards.count, explore: true)
        let next = plan.indices.map { deck.cards[$0] }
        let pending = store.exploration.ready?.choices.prefix(4 - next.count).map(\.card) ?? []
        return store.upcomingThumbnails((next + pending).dropFirst(2))
    }

    private var canGoBack: Bool {
        deck.index > 0 || (store.library.explore.previous != nil && !store.library.explore.reviewing)
    }

    var body: some View {
        Group {
            if let card = deck.current {
                GeometryReader { geo in
                    let layout = ExploreLayout(size: geo.size, textScale: bodySize / 17, accessible: type.isAccessibilitySize)
                    let coverWidth = layout.coverWidth
                    let upcoming = store.exploration.ready?.choices.prefix(2).map(\.card) ?? []
                    let slots = store.library.explore.coverSlots(upcoming: upcoming)
                    stage(card, layout: layout, slots: slots)
                    .frame(maxWidth: .infinity, maxHeight: .infinity)
                    .clipped()
                    .contentShape(Rectangle())
                    #if os(iOS)
                    .gesture(ExplorePan(width: coverWidth, changed: { offset in
                        guard !busy, !reduceMotion else { return }
                        let direction = offset > 0 ? -1 : 1
                        if slots.contains(where: { $0.position == direction }) {
                            motion.offset = max(-coverWidth - 18, min(coverWidth + 18, offset))
                        } else {
                            motion.offset = offset / (3 + abs(offset) / 40)
                        }
                    }, ended: { delta, speed in
                        move(delta, velocity: speed, width: coverWidth)
                    }))
                    #endif
                    .task(id: layout.showsTags ? card.id : nil) {
                        guard layout.showsTags, card.id.remote != nil, !card.tagsComplete else { return }
                        do { try await Task.sleep(for: .milliseconds(600)) } catch { return }
                        await store.resolveExploreTags(for: card.id)
                    }
                }
                .task(id: visibleCard) {
                    guard visibleCard == card.id else { return }
                    store.showRecommendation(card.id)
                }
                .task(id: prepareAhead ? card.id : nil, priority: .utility) {
                    guard prepareAhead else { return }
                    store.prepareNextIfNeeded(after: card.id)
                }
                .task(id: fartherCovers, priority: .utility) {
                    let sources = fartherCovers
                    guard !sources.isEmpty else { return }
                    do { try await Task.sleep(for: .milliseconds(220)) } catch { return }
                    await store.images.prefetch(sources, pixels: 1100)
                }
                .transition(.opacity)
            } else if busy {
                ProgressView("正在准备推荐…")
            } else {
                empty
            }
        }
        .navigationTitle("探索").compactTitle()
        .toolbar {
            ToolbarItem(placement: .navigation) {
                Button(source == .similar ? "换书" : "选书") { sourcePicker = true }
                    .accessibilityLabel("选择作品找相似")
                    .tint(.primary).accessibilityIdentifier("explore-pick")
            }
            ToolbarItem(placement: .principal) {
                Menu {
                    ForEach(ExploreMode.allCases) { item in
                        Button {
                            if item == .similar && store.library.explore.lastSeed == nil { sourcePicker = true }
                            else if source != item { store.chooseSource(item) }
                        } label: {
                            Label(item.title, systemImage: source == item ? "checkmark" : item.icon)
                        }
                        .accessibilityIdentifier("explore-mode-" + item.rawValue)
                    }
                    Divider()
                    Button { sourcePicker = true } label: { Label("选择作品找相似…", systemImage: "magnifyingglass") }
                } label: {
                    HStack(spacing: 5) {
                        Text(source.title).font(.headline)
                        Image(systemName: "chevron.down").font(.caption)
                    }.foregroundStyle(.primary)
                }
                .tint(.primary).accessibilityIdentifier("explore-source")
            }
            ToolbarItem {
                if busy { ProgressView().controlSize(.small) }
                else {
                    Button { store.requestBatch() } label: {
                        Label(store.library.explore.reviewing ? "返回当前批" : "换一批",
                              systemImage: store.library.explore.reviewing ? "arrow.uturn.forward" : "shuffle")
                    }
                    .tint(.primary).accessibilityIdentifier("explore-refresh")
                }
            }
            ToolbarItem {
                ExploreMore(hasCard: deck.current != nil,
                            reviewing: store.library.explore.previous == nil ? nil : store.library.explore.reviewing,
                            downloaded: deck.current.flatMap { $0.id.onDeviceOnly ? nil : store.collection[$0.id]?.downloaded == true },
                            privateMode: store.privateMode, why: $why, history: $history, preferences: $preferences,
                            blocking: $blocking)
            }
        }
        .confirmationDialog("屏蔽这部作品？", isPresented: $blocking, titleVisibility: .visible) {
            Button("屏蔽", role: .destructive) { react(.block) }
            Button("取消", role: .cancel) {}
        }
        .alert("为什么推荐", isPresented: $why) {
            Button("好", role: .cancel) {}
        } message: { Text(explanation) }
        .sheet(isPresented: $sourcePicker) { SeedPicker() }
        .sheet(isPresented: $history) {
            ExploreHistory { visit in
                history = false
                if !store.restoreVisit(visit) { navigation.show(visit.card) }
            }
        }
        .sheet(item: $less) { card in
            ExploreLess(card: card, previous: store.library.explore.feedback[card.id.key] == .skip
                        ? store.library.explore.votes[card.id.key] : nil)
        }
        .sheet(isPresented: $preferences, onDismiss: { store.resumeExplore() }) {
            NavigationStack {
                RecommendationPreferences()
                    .navigationTitle("推荐设置").compactTitle()
                    .toolbar { ToolbarItem(placement: .confirmationAction) { Button("完成") { preferences = false } } }
            }.presentationDragIndicator(.visible)
        }
        .onAppear { visible = true; store.resumeExplore() }
        .onDisappear { visible = false; motion.offset = 0; store.stopSpeculativeBatch() }
        .onChange(of: prepareAhead) { _, allowed in
            if !allowed { store.stopSpeculativeBatch() }
        }
        .onChange(of: phase) { _, value in
            if value == .active && visible { store.resumeExplore() }
        }
        .onReceive(NotificationCenter.default.publisher(for: .NSCalendarDayChanged)) { _ in
            if phase == .active && visible { store.resumeExplore() }
        }
        .onChange(of: source) { motion.offset = 0 }
    }

    private var explanation: String {
        guard let id = deck.current?.id, let notes = deck.reasons?[id.key], !notes.isEmpty else {
            return source.title
        }
        return notes.joined(separator: "\n")
    }

    private var empty: some View {
        ContentUnavailableView {
            Label(store.exploration.message ?? "暂时没有推荐", systemImage: source.icon)
        } description: {
            if source == .favorites && store.library.items(.favorites).isEmpty {
                Text("先收藏几部感兴趣的作品，再来探索。")
            } else if let seed = store.library.explore.seed {
                Text("根据《\(seed.title)》寻找相似作品")
            }
        } actions: {
            if source == .similar {
                Button("选择作品") { sourcePicker = true }.buttonStyle(.borderedProminent).tint(ShelfTint.prominent)
            }
            if source == .favorites && store.library.items(.favorites).isEmpty {
                Button(store.profile.signedIn ? "同步收藏" : "去发现") {
                    if store.profile.signedIn {
                        Task { await store.syncFavorites(manual: true); store.requestBatch() }
                    } else { store.select(.discover) }
                }.buttonStyle(.borderedProminent).tint(ShelfTint.prominent)
            } else {
                Button("再试一次") { store.requestBatch() }.buttonStyle(.bordered)
            }
        }
    }

    @ViewBuilder
    private func stage(_ card: Card, layout: ExploreLayout, slots: [ExploreSlot]) -> some View {
        let poster = cover(card, width: layout.coverWidth, wide: layout.sideBySide, slots: slots)
            .frame(width: layout.coverWidth, height: layout.coverWidth / 0.72)
        let column = VStack(spacing: 0) {
            if layout.scrolling {
                // A constrained window or very large type can still reach all
                // the content. The primary controls never move with this scroll.
                GeometryReader { room in
                    ScrollView {
                        VStack(spacing: 0) {
                            if !layout.sideBySide { poster.padding(.bottom, layout.spacing) }
                            metadata(card, layout: layout)
                            Spacer(minLength: layout.spacing)
                            reactions(card)
                                .padding(.bottom, layout.compact ? 3 : 8)
                        }
                        .padding(.top, layout.spacing)
                        .frame(maxWidth: .infinity, minHeight: room.size.height, alignment: .top)
                    }
                    .scrollBounceBehavior(.basedOnSize, axes: .vertical)
                }
            } else {
                VStack(spacing: layout.spacing) {
                    if !layout.sideBySide { poster }
                    metadata(card, layout: layout)
                }
                .frame(maxHeight: .infinity)
                reactions(card)
                    .padding(.bottom, layout.compact ? 3 : 8)
            }
            controls(card)
                .padding(.bottom, layout.compact ? 5 : 14)
                .fixedSize(horizontal: false, vertical: true)
        }
        if layout.sideBySide {
            HStack(spacing: 28) {
                poster
                column.frame(maxWidth: 410, maxHeight: 376)
            }
            .padding(.horizontal, 18)
        } else {
            column.frame(maxWidth: 610, maxHeight: 1070)
                .padding(.horizontal, 19)
        }
    }

    private func metadata(_ card: Card, layout: ExploreLayout) -> some View {
        VStack(alignment: layout.sideBySide ? .leading : .center, spacing: layout.spacing) {
            info(card, wide: layout.sideBySide, compact: layout.compact)
                .frame(height: layout.scrolling ? nil : layout.infoHeight)
            if layout.showsTags {
                TagRows(card: card, inline: true)
                    .frame(maxWidth: 548)
                    .frame(height: max(44, bodySize * 2.4))
            }
        }
        .frame(maxWidth: .infinity, alignment: layout.sideBySide ? .leading : .center)
        .transaction { $0.animation = nil }
    }

    private func cover(_ card: Card, width: CGFloat, wide: Bool, slots: [ExploreSlot]) -> some View {
        Button { navigation.show(card,sequence: ReadingSequence(deck.cards),source: "explore-" + card.id.key) } label: {
            ExploreCards(slots: slots, width: width, wide: wide, motion: motion,
                         preload: store.options.preloadExplore && (card.id.onDeviceOnly || store.canWarmBrowse), reduceMotion: reduceMotion)
                .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .accessibilityLabel(card.title)
        .accessibilityIdentifier("explore-cover")
        .openSource("explore-" + card.id.key)
        .accessibilityAction(named: "下一本") { move(1) }
        .accessibilityAction(named: "上一本") { move(-1) }
        .bookActions(card, source: ReadingSequence(deck.cards))
    }

    private func info(_ card: Card, wide: Bool, compact: Bool) -> some View {
        VStack(alignment: wide ? .leading : .center, spacing: compact ? 4 : 6) {
            HStack(spacing: 12) {
                Text("\(deck.index + 1) / \(deck.cards.count)")
                    .font(.caption.monospacedDigit()).fixedSize()
                    .accessibilityIdentifier("explore-position")
                if let message = store.exploration.message {
                    Button { store.requestBatch() } label: {
                        Label(message, systemImage: "arrow.clockwise").font(.footnote).lineLimit(1)
                    }.buttonStyle(.plain).accessibilityIdentifier("explore-retry")
                } else if let seed = store.library.explore.seed {
                    Button { sourcePicker = true } label: {
                        HStack(spacing: 5) {
                            Image(systemName: "book.closed")
                            Text("根据《\(seed.title)》").lineLimit(1)
                            Image(systemName: "chevron.down").font(.caption2)
                        }.font(.subheadline.weight(.medium))
                    }
                    .buttonStyle(.plain)
                    .accessibilityLabel("更换起点，\(seed.title)").accessibilityIdentifier("explore-seed")
                }
            }
            .foregroundStyle(.shelfCaption)
            Button { navigation.show(card,sequence: ReadingSequence(deck.cards),source: "explore-" + card.id.key) } label: {
                HStack(spacing: 6) {
                    Text(card.title).font(wide && !compact ? .title.bold() : .title2.bold())
                        .lineLimit(type.isAccessibilitySize ? nil : (compact ? 1 : 2))
                        .multilineTextAlignment(wide ? .leading : .center)
                    Image(systemName: "chevron.right").font(.footnote.bold()).foregroundStyle(.tertiary)
                }
            }.buttonStyle(.plain)
            if !compact, !type.isAccessibilitySize, let reason = deck.reasons?[card.id.key]?.first, !reason.isEmpty {
                Button { why = true } label: {
                    Text(reason).font(.caption).lineLimit(1).foregroundStyle(.shelfCaption)
                        .frame(minHeight: 20).contentShape(Rectangle())
                }.buttonStyle(.plain).accessibilityHint("为什么推荐").accessibilityIdentifier("explore-reason")
            }
            if !card.caption.isEmpty {
                Text(card.caption).font(.subheadline).foregroundStyle(.shelfCaption)
                    .lineLimit(type.isAccessibilitySize ? nil : 1)
            }
        }
    }

    private func reactions(_ card: Card) -> some View {
        let later = store.library[card.id]?.laterAt != nil
        return ViewThatFits(in: .horizontal) {
            HStack(spacing: 6) { reactionButtons(card, later: later) }
            VStack(alignment: .leading) { reactionButtons(card, later: later) }
        }
        // Use the full stage width before stacking large controls. On a
        // tablet the short labels can share one line even at AX5.
        .frame(maxWidth: type.isAccessibilitySize ? 610 : 390)
        .font(.subheadline.weight(.medium)).buttonStyle(.plain).foregroundStyle(.shelfCaption)
        .transaction { $0.animation = nil }
    }

    @ViewBuilder private func reactionButtons(_ card: Card, later: Bool) -> some View {
        let skipped = store.library.explore.feedback[card.id.key] == .skip
        Button { less = card } label: {
            Label(skipped ? "已少看" : "少看", systemImage: skipped ? "hand.thumbsdown.fill" : "hand.thumbsdown").fixedSize()
                .frame(maxWidth: .infinity, minHeight: 44).contentShape(Rectangle())
                .foregroundStyle(skipped ? ShelfTint.link : .muted)
        }
        .disabled(busy || store.privateMode).accessibilityIdentifier("explore-skip")
        .accessibilityHint("选择减少推荐《\(card.title)》或相关内容")
        Button { store.later(card, add: !later) } label: {
            Label(later ? "已加入" : "待读", systemImage: later ? "clock.fill" : "clock").fixedSize()
                .frame(maxWidth: .infinity, minHeight: 44).contentShape(Rectangle())
                .foregroundStyle(later ? ShelfTint.link : .muted)
        }.accessibilityIdentifier("explore-later")
        let liked = store.library.explore.feedback[card.id.key] == .like
        Button { store.reactToRecommendation(.like, for: card.id) } label: {
            Label("多看", systemImage: liked ? "hand.thumbsup.fill" : "hand.thumbsup")
                .fixedSize().frame(maxWidth: .infinity, minHeight: 44).contentShape(Rectangle())
                .foregroundStyle(liked ? ShelfTint.link : .muted)
        }
        .disabled(busy || store.privateMode)
        .accessibilityLabel(liked ? "撤销多看" : "多看这类").accessibilityIdentifier("explore-like")
    }

    private func controls(_ card: Card) -> some View {
        HStack(spacing: 9) {
            Button { move(-1) } label: { ShelfIcon("chevron.left") }
                .disabled(!canGoBack).accessibilityLabel("上一本")
            Button { store.read(card, queue: Array(deck.cards.dropFirst(deck.index + 1))) } label: {
                Group {
                    if type.isAccessibilitySize { Text("阅读") }
                    else { Label("阅读", systemImage: "book.fill") }
                }
                    .font(.headline).lineLimit(1).minimumScaleFactor(0.8)
                    .frame(maxWidth: .infinity, minHeight: 24)
            }
            .buttonStyle(.borderedProminent).buttonBorderShape(.capsule)
            .tint(ShelfTint.prominent).controlSize(.large)
            .accessibilityIdentifier("explore-read")
            FavoriteButton(card: card)
            Button { move(1) } label: { ShelfIcon("chevron.right") }
                .accessibilityLabel("下一本")
        }
        .buttonStyle(.bordered).buttonBorderShape(.circle).tint(.primary)
        .controlSize(.small)
        .frame(maxWidth: 468)
        .transaction { $0.animation = nil; $0.disablesAnimations = true }
    }

    private func move(_ delta: Int, velocity: CGFloat = 0, width: CGFloat = 300) {
        let distance = max(30, width + 18 - abs(motion.offset))
        let speed = min(12, abs(velocity) / distance)
        let settle = Animation.interpolatingSpring(mass: 1, stiffness: 490, damping: 43,
                                                    initialVelocity: delta == 0 ? 0 : speed)
        // Only the two moving posters receive the release animation. Applying
        // it to the store also animated navigation, menus and unrelated tabs.
        motion.animation = reduceMotion ? nil : settle
        motion.turn &+= 1
        motion.offset = 0
        if !busy && delta != 0 {
            let outgoing = visibleCard
            store.moveRecommendation(delta)
            // A committed, visible turn can record the newly selected card
            // in the same update. Do not record warm-up or a pending batch.
            if let id = visibleCard, id != outgoing { store.showRecommendation(id) }
        }
    }

    private func react(_ reaction: Reaction) {
        withAnimation(reduceMotion ? nil : .easeOut(duration: 0.18)) { store.reactToRecommendation(reaction) }
    }
}

@MainActor @Observable
private final class ExploreMotion {
    var offset: CGFloat = 0 {
        didSet {
            let direction = offset < 0 ? 1 : (offset > 0 ? -1 : 0)
            if revealing != direction { revealing = direction }
        }
    }
    // Only entering a new side changes the set of mounted views. The
    // individual posters still follow every offset while a finger is down.
    private(set) var revealing = 0
    var turn = 0
    @ObservationIgnored var animation: Animation?
}

/// Keep this request attached to the identity of the book. Changes to the
/// slot or a reversal adjust the queued cover's priority in place.
private struct ExplorePoster: View {
    let card: Card
    let centered: Bool
    let pixels: Int
    @State private var request = ExploreCoverRequest(visible: false)

    var body: some View {
        Poster(card: card, radius: 16, pixels: pixels, exploreRequest: request)
            .onChange(of: centered, initial: true) { _, current in request.setVisible(current) }
    }
}

/// Only this small subtree observes changes during a drag. The title, tag
/// layout, menus and store queries stay outside the per-frame render pass.
private struct ExploreCards: View {
    @Environment(ShelfStore.self) private var store
    let slots: [ExploreSlot]
    let width: CGFloat
    let wide: Bool
    let motion: ExploreMotion
    let preload: Bool
    let reduceMotion: Bool
    @State private var retained: [ExploreSlot] = []
    private static let pixels = 1100

    var body: some View {
        let active = preload ? slots : ExploreSlot.visible(in: slots, revealing: motion.revealing)
        let ids = Set(active.map(\.id))
        let grace = preload ? retained.filter { !ids.contains($0.id) }
            : (reduceMotion ? [] : ExploreSlot.departing(in: slots, mounted: retained, active: active))
        let cards = active + grace
        ZStack {
            ForEach(cards) { slot in
                let position = !preload || ids.contains(slot.id) ? slot.position : (slot.position < 0 ? -3 : 3)
                ExplorePoster(card: slot.card, centered: position == 0, pixels: Self.pixels)
                    .modifier(CardTurn(position: position, width: width, motion: motion, reduceMotion: reduceMotion))
                    .transition(.identity)
            }
        }
        .allowsHitTesting(false)
        .accessibilityHidden(true)
        .clipShape(DeckBounds(horizontal: wide ? 17 : width))
        .onChange(of: active, initial: true) { old, new in
            let keep = preload ? ExploreSlot.trailing(old: old, retained: retained, active: new) : grace
            release(old + retained, keeping: new + keep)
            retained = new + keep
        }
        .task(id: active.map(\.id)) {
            do { try await Task.sleep(for: .milliseconds(preload ? 950 : 420)) } catch { return }
            release(retained, keeping: active)
            retained = active
        }
        .onDisappear {
            release(active + retained, keeping: [])
            retained = []
        }
        #if os(iOS)
        .onReceive(NotificationCenter.default.publisher(for: UIApplication.didReceiveMemoryWarningNotification)) { _ in
            retained = active
        }
        #endif
    }

    private func release(_ old: [ExploreSlot], keeping current: [ExploreSlot]) {
        guard !old.isEmpty else { return }
        let expired = Set(old.map { store.artwork(for: $0.card) })
            .subtracting(current.map { store.artwork(for: $0.card) })
        if !expired.isEmpty {
            Task { await store.images.releaseCovers(expired, pixels: Self.pixels) }
        }
    }
}

private struct DeckBounds: Shape {
    let horizontal: CGFloat
    func path(in rect: CGRect) -> Path {
        Path(rect.insetBy(dx:-horizontal,dy:-38))
    }
}

/// A native offset and opacity can interpolate on the compositor. No custom
/// Animatable body has to reconstruct the entire poster shadow on every frame.
private struct CardTurn: ViewModifier {
    let position: Int
    let width: CGFloat
    let motion: ExploreMotion
    let reduceMotion: Bool

    func body(content: Content) -> some View {
        let near = abs(position) <= 1
        let unit = width + 18
        let distance = CGFloat(position) * unit + (near && !reduceMotion ? motion.offset : 0)
        let opacity = near ? min(1,max(0,(1 - abs(distance) / unit) * 2.8)) : 0
        content
            .background {
                RoundedRectangle(cornerRadius:16,style:.continuous)
                    .fill(.black.opacity(0.17)).blur(radius:15).offset(y:9)
            }
            .offset(x:reduceMotion ? 0 : distance)
            .opacity(reduceMotion ? (position == 0 ? 1 : 0) : opacity)
            .animation(reduceMotion ? nil : motion.animation, value:motion.turn)
    }
}

#if os(iOS)
private struct ExplorePan: UIGestureRecognizerRepresentable {
    let width: CGFloat
    let changed: (CGFloat) -> Void
    let ended: (Int, CGFloat) -> Void

    func makeCoordinator(converter: CoordinateSpaceConverter) -> Coordinator { Coordinator() }

    func makeUIGestureRecognizer(context: Context) -> UIPanGestureRecognizer {
        let pan = UIPanGestureRecognizer()
        pan.maximumNumberOfTouches = 1
        pan.cancelsTouchesInView = true
        pan.delegate = context.coordinator
        return pan
    }

    func handleUIGestureRecognizerAction(_ pan: UIPanGestureRecognizer, context: Context) {
        // A drag ending inside a large NavigationLink must not open it.
        // Only a pan that started horizontally is allowed to move the deck.
        guard context.coordinator.horizontal else { return }
        guard let window = pan.view?.window else { ended(0, 0); return }
        let delta = pan.translation(in: window)
        switch pan.state {
        case .began, .changed: changed(delta.x)
        case .ended:
            let velocity = pan.velocity(in: window).x
            let step = GesturePolicy.exploreDelta(start: pan.location(in: window).x - delta.x,
                width: window.bounds.width, dx: delta.x, dy: delta.y, touches: 1, velocity: velocity, cardWidth: width)
            ended(step, velocity)
        case .failed, .cancelled: ended(0, 0)
        default: break
        }
    }

    @MainActor final class Coordinator: NSObject, UIGestureRecognizerDelegate {
        private(set) var horizontal = false
        private var canScrollVertically = false

        func gestureRecognizer(_ gestureRecognizer: UIGestureRecognizer, shouldReceive touch: UITouch) -> Bool {
            // Horizontal tag strips own their drags. A vertical accessibility
            // scroll and the page pan must not move together.
            canScrollVertically = false
            var view = touch.view
            while let current = view, current !== gestureRecognizer.view {
                if let scroll = current as? UIScrollView, scroll.isScrollEnabled {
                    if scroll.contentSize.width > scroll.bounds.width + 1 { return false }
                    let insets = scroll.adjustedContentInset
                    if scroll.contentSize.height + insets.top + insets.bottom > scroll.bounds.height + 1 {
                        canScrollVertically = true
                    }
                }
                view = current.superview
            }
            return true
        }

        func gestureRecognizerShouldBegin(_ gesture: UIGestureRecognizer) -> Bool {
            guard let pan = gesture as? UIPanGestureRecognizer, let window = pan.view?.window else { return false }
            let start = pan.location(in: window).x - pan.translation(in: window).x
            let velocity = pan.velocity(in: window)
            guard start > 28, start < window.bounds.width - 28 else { return false }
            horizontal = abs(velocity.x) > 1.5 * abs(velocity.y)
            // On a fixed-size card recognize a vertical drag to cancel the
            // underlying button. Leave scrollable text to its UIScrollView.
            return horizontal || !canScrollVertically
        }
    }
}
#endif
