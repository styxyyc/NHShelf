import SwiftUI
#if os(iOS)
import UIKit
#endif

extension EnvironmentValues {
    @Entry var readerDark = false
    @Entry fileprivate var readerWindowLeading: CGFloat = 0
}

/// A floating control can land on paper white or on a black panel.
/// Keep the system surface, with a dark tint for white text at both
/// extremes. Increased contrast and reduced transparency use a solid.
private struct ReaderPlate<S: Shape>: ViewModifier {
    @Environment(\.colorSchemeContrast) private var contrast
    @Environment(\.accessibilityReduceTransparency) private var opaque
    let shape: S

    func body(content: Content) -> some View {
        if opaque || contrast == .increased {
            content.background(Color(white:0.15),in:shape)
        } else {
            #if os(iOS)
            content.glassEffect(.regular.tint(.black.opacity(0.58)),in:shape)
            #else
            content.background(.black.opacity(0.66),in:shape)
            #endif
        }
    }
}

extension View {
    func readerGlass<S: Shape>(_ shape: S) -> some View {
        foregroundStyle(.white).modifier(ReaderPlate(shape:shape))
    }
}

private struct ReadingAction: ViewModifier {
    @Environment(ShelfStore.self) private var store
    @Environment(\.colorSchemeContrast) private var contrast

    func body(content: Content) -> some View {
        content
            .buttonStyle(.borderedProminent)
            .buttonBorderShape(.capsule)
            .foregroundStyle(.white)
            .tint(store.options.accent.readerFill(increased: contrast == .increased))
    }
}

#if os(iOS)
/// Custom overlay controls do not get the leading space reserved by a
/// navigation bar. Observe the containing scene, never a different window.
private struct WindowCorner: UIViewRepresentable {
    @Binding var inset: CGFloat

    final class Sensor: UIView {
        var update: ((CGFloat) -> Void)?
        private var reported: CGFloat?

        override func didMoveToWindow() {
            super.didMoveToWindow()
            setNeedsLayout()
        }

        override func layoutSubviews() {
            super.layoutSubviews()
            guard let window, let scene = window.windowScene else { return }
            let screen = scene.screen.bounds.size
            let size = window.bounds.size
            let floating = size.width < screen.width - 1 || size.height < screen.height - 1
            // On 27.0 a floating iPad window needs the same allowance as
            // the native back button. Use UIKit's bar insets when available.
            var leading: CGFloat = floating ? 76 : 0
            if #available(iOS 27.1, *) {
                let bar = UIView.LayoutRegion.bar(onEdge: UIRectEdge.top, extent: 58)
                let padding = window.directionalEdgeInsets(for: bar).leading
                if padding > 40, padding < size.width / 2 { leading = max(leading, padding) }
            }
            guard reported != leading else { return }
            reported = leading
            DispatchQueue.main.async { [weak self] in
                guard let self, self.window != nil, self.reported == leading else { return }
                self.update?(leading)
            }
        }
    }

    func makeUIView(context: Context) -> Sensor {
        let view = Sensor()
        view.isUserInteractionEnabled = false
        return view
    }
    func updateUIView(_ view: Sensor, context: Context) {
        view.update = { value in if value != inset { inset = value } }
    }
}
#endif

struct ReaderScreen: View {
    @Environment(ShelfStore.self) private var store
    @Environment(\.dismiss) private var dismiss
    let request: ReaderRequest
    @State private var loaded: Book?
    @State private var error: String?
    @State private var attempt = 0
    @State private var corner: CGFloat = 0

    var body: some View {
        ZStack {
            Color.black.ignoresSafeArea()
            if let book = loaded ?? request.initial {
                ReaderCanvas(book: book, start: request.page, settings: request.settings,
                             privately: request.privateReading, preview: request.preview,
                             queue: request.queue, stripOffset: request.stripOffset)
                    .id(request.id)
            } else {
                if let error {
                    ScrollView {
                        VStack(spacing: 14) {
                            Label(error,systemImage: "exclamationmark.circle").font(.headline)
                            Text("已保留原来的阅读位置").font(.subheadline).foregroundStyle(.secondary)
                            Button("重试") { attempt += 1 }
                                .modifier(ReadingAction())
                                .accessibilityIdentifier("reader-retry")
                            if let mount = request.card.id.folder {
                                Button("查看挂载和授权") {
                                    dismiss()
                                    store.showShelf(.device, folder: mount, manageMounts: true)
                                }.accessibilityIdentifier("reader-manage-mounts")
                            } else if request.card.id.isImport || store.library[request.card.id]?.offline != nil {
                                Button("前往下载检查与修复") {
                                    dismiss()
                                    store.select(.downloads)
                                }
                            }
                            ForEach(store.library.alternatives(for: request.card)) { alternative in
                                Button("打开其他版本 · " + alternative.title) {
                                    store.resumeAlternative(alternative,after: request)
                                }
                            }
                        }
                        .buttonStyle(.bordered)
                        .tint(.white)
                        .controlSize(.large)
                        .multilineTextAlignment(.center)
                        .frame(maxWidth: 510)
                        .padding(20)
                    }
                    .defaultScrollAnchor(.center,for: .alignment)
                    .padding(.top,72)
                } else { ProgressView() }
                VStack {
                    HStack {
                        Button { dismiss() } label: { ShelfIcon("xmark") }
                            .shelfIconButton().tint(.white).accessibilityLabel("关闭")
                        Spacer()
                    }
                    Spacer()
                }
                .padding(.leading, max(16, corner))
                .padding([.vertical, .trailing], 16)
            }
        }
        .environment(\.readerWindowLeading, corner)
        #if os(iOS)
        // Keep observing while the toolbar is hidden so it comes back
        // in the right place on the first frame, even after a resize.
        .background {
            if UIDevice.current.userInterfaceIdiom == .pad {
                WindowCorner(inset: $corner).allowsHitTesting(false)
            }
        }
        #endif
        .preferredColorScheme(.dark)
        .task(id: attempt) {
            guard request.initial == nil else { return }
            error = nil
            do {
                if attempt > 0, let folder = store.library.connectedMount(for: request.card.id) {
                    _ = await store.indexFolder(replacing: folder,automatic: true)
                }
                try Task.checkCancellation()
                let book = try await store.book(request.card.id)
                try Task.checkCancellation()
                loaded = book
            } catch { if !Task.isCancelled { self.error = ShelfError.message(error) } }
        }
    }
}

enum ReaderPanel: Hashable, Identifiable {
    case pages, settings, versions, guide
    #if os(iOS)
    case share(URL), text(Int), translation(Int), caption(Int, Int)
    #endif
    var id: Self { self }
}

struct ReaderCanvas: View {
    @Environment(ShelfStore.self) private var store
    @Environment(\.dismiss) private var dismiss
    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    @Environment(\.accessibilityVoiceOverEnabled) private var voiceOver
    @Environment(\.dynamicTypeSize) private var typeSize
    @Environment(\.colorSchemeContrast) private var contrast
    @Environment(\.scenePhase) private var scene
    @Environment(\.displayScale) private var scale
    let book: Book
    let privately: Bool
    let queue: [Card]
    let initialOffset: Double?
    @State private var visit: ReadingVisit
    @State private var displayedPages = PresentedPages()
    @State private var endRecorded = false
    @State private var savedVisit: ReadingVisit?
    @State private var scroll = ScrollMarker()
    @State private var ending = false
    @State private var openingNext: Task<Void,Never>?
    @State private var sessionSeconds: TimeInterval = 0
    private var current: Int { visit.page }
    private var next: Card? { queue.first }
    private var readable: Bool { displayedPages.contains(current) }
    private var recording: Bool { !privately && visit.canCommit && readable && store.canRecord }
    @State private var lastSavedFraction: Double?
    @State private var settings: ReaderSettings
    @State private var controls: Bool
    @State private var panel: ReaderPanel?
    @State private var versionChoice: VersionChoice?
    @State private var showingJump = false
    @State private var keysPaused = false
    @State private var plan: PagePlan
    @State private var tools = PageTools()
    @State private var translations: ReaderTranslations
    @State private var letteringOverride: Bool?
    @State private var started: Date?
    @State private var pullOffset: CGFloat = 0
    #if !os(iOS)
    @FocusState private var keyboardFocus: Bool
    #endif
    @State private var wasIdleDisabled = false
    @Environment(\.readerDark) private var readerDark
    @Environment(\.readerWindowLeading) private var corner
    @State private var helpVisible = false
    @State private var takingBreak = false
    @State private var returnOffset: Double?
    #if os(iOS)
    @State private var route = PanelRoute()
    #endif

    init(book: Book, start: Int, settings: ReaderSettings, privately: Bool = false, preview: Bool = false,
         queue: [Card] = [], stripOffset: Double? = nil) {
        self.book = book
        self.translations = ReaderTranslations(book: book)
        self.privately = privately
        self.queue = queue
        self.initialOffset = stripOffset
        self.visit = ReadingVisit(page: start, total: book.pages.count, preview: preview)
        self.settings = settings
        self.controls = preview || !settings.hideOnOpen
        self.plan = PagePlan(pages: book.pages, paired: false, order: settings.navigationOrder)
    }

    private var showControls: Bool { controls || voiceOver }
    private var marked: Bool { store.library[book.id]?.bookmarks.contains(current) == true }

    var body: some View {
        GeometryReader { geometry in
            let paired = settings.usesPairs(width: geometry.size.width, height: geometry.size.height)
            let compact = geometry.size.height < 500
            let pixels = ReaderSizing.pixelBudget(width: geometry.size.width, height: geometry.size.height, scale: scale)
            ZStack {
                ReaderBackdrop(tone: settings.background, card: book.card)
                    .ignoresSafeArea()
                surface(pixels: pixels)
                    .ignoresSafeArea()
                    .offset(y: reduceMotion ? 0 : pullOffset)
                    .accessibilityElement(children: .contain)
                    .accessibilityLabel("阅读页面")
                    .accessibilityAdjustableAction { direction in
                        turn(direction == .increment)
                    }
                    .accessibilityAction(.escape) { dismiss() }
                Color.black.opacity(settings.dimming).ignoresSafeArea().allowsHitTesting(false)
                if ending {
                    endPage
                } else if pullOffset > 10 {
                    Label(pullOffset > 90 ? "松开退出" : "下拉退出阅读", systemImage: "chevron.down")
                        .font(.subheadline).padding(10).background(.ultraThinMaterial, in: Capsule())
                        .frame(maxHeight: .infinity, alignment: .top).allowsHitTesting(false)
                } else if showControls {
                    bars(compact: compact, width: geometry.size.width)
                        .transition(.opacity)
                } else if settings.showCounter {
                    Text(plan.label(at: current))
                        .font(.caption.monospacedDigit()).padding(.horizontal, 9).padding(.vertical, 4)
                        .background(.black.opacity(0.55), in: Capsule()).foregroundStyle(.white)
                        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .bottomTrailing)
                        .padding(10).allowsHitTesting(false)
                }
                if tools.working {
                    ProgressView("正在准备原图…")
                        .font(.subheadline.weight(.medium)).padding(.horizontal, 18).padding(.vertical, 12)
                        .readerGlass(RoundedRectangle(cornerRadius: 16)).allowsHitTesting(false)
                }
            }
            .onChange(of: paired, initial: true) { _, value in refreshPlan(paired: value) }
            .onChange(of: settings.navigationOrder) { _, _ in refreshPlan(paired: paired) }
            .onChange(of: store.library[book.id]?.groupFrom) { _, _ in refreshPlan(paired: paired) }
            .onChange(of: [current] + plan.spread(at: current), initial: true) { _, pages in
                letteringOverride = nil
                // Rotation, keyboard presentation and re-pairing never write progress.
            }
        }
        #if os(iOS)
        // The page number field owns the keyboard. Keep the page underneath
        // at its actual aspect ratio so typing never changes the spread.
        .ignoresSafeArea(.keyboard)
        .background {
            ReaderCommands(active: !store.readingBlocked && !voiceOver && !keysPaused && scene == .active && !ending && !takingBreak) { key in
                switch key {
                case UIKeyCommand.inputLeftArrow: turn(settings.navigationOrder == .backward)
                case UIKeyCommand.inputRightArrow: turn(settings.navigationOrder == .forward)
                case " ": turn(true)
                case "b": store.bookmark(book.card, page: current)
                case UIKeyCommand.inputEscape, "w": dismiss()
                default: break
                }
            }.allowsHitTesting(false)
        }
        .onChange(of: panel) { _, next in if next != nil { keysPaused = true } }
        #else
        .focusable()
        .focusEffectDisabled()
        .focused($keyboardFocus)
        .onAppear { keyboardFocus = true }
        .onChange(of: panel) { _, next in keyboardFocus = next == nil }
        .onKeyPress(.leftArrow) { turn(settings.navigationOrder == .backward); return .handled }
        .onKeyPress(.rightArrow) { turn(settings.navigationOrder == .forward); return .handled }
        .onKeyPress(.space) { turn(true); return .handled }
        .onKeyPress(.escape) { dismiss(); return .handled }
        .onKeyPress("b") { store.bookmark(book.card, page: current); return .handled }
        #endif
        .onChange(of: readable, initial: true) { _, ready in
            if ready && !privately && !visit.preview && !store.readGuideSeen && showControls {
                store.readGuideSeen = true
                helpVisible = true
            }
        }
        .task(id: helpVisible) {
            guard helpVisible else { return }
            do { try await Task.sleep(for: .seconds(voiceOver ? 18 : 7)) } catch { return }
            helpVisible = false
        }
        .modifier(ReadingBreaks(minutes: settings.breakMinutes, active: foregroundReading, showing: $takingBreak,
                                leave: { dismiss() }))
        .onChange(of: settings) { _, value in
            guard !visit.preview && !privately else { updateIdle(); return }
            let preset = value == store.library.settings ? nil : value
            store.library.update(book.card) { $0.preset = preset }
            store.persist()
            updateIdle()
        }
        .onChange(of: store.library[book.id]?.terms ?? [], initial: true) { _, terms in translations.configure(terms) }
        .onChange(of: settings.translation) { before, options in
            letteringOverride = nil
            if !options.enabled { translations.reset() }
            else if options.skipRetries != before.skipRetries || options.source != before.source || options.target != before.target {
                translations.clearSupplements()
            }
        }
        .onChange(of: store.readingBlocked) { _, blocked in
            updateIdle()
            if blocked { translations.reset(); openingNext?.cancel() }
        }
        .onChange(of: scene) { _, phase in
            updateIdle()
            if phase != .active { checkpoint(flush: true) }
            trackReading(active: !store.readingBlocked && phase == .active)
            if phase == .active { translations.refreshAvailability() }
        }
        .onAppear {
            #if os(iOS)
            wasIdleDisabled = UIApplication.shared.isIdleTimerDisabled
            #endif
            updateIdle()
            trackReading(active: scene == .active)
        }
        .onChange(of: readingActive, initial: true) { _, active in trackReading(active: active) }
        .task(id: CheckpointKey(visit: visit, ready: readable && (!visit.completed || displayedPages.contains(visit.total)))) {
            guard recording else { return }
            // Transient swipes are cheap. A deliberate turn, or a page that
            // has remained readable long enough, becomes a resume candidate.
            do { try await Task.sleep(for: .milliseconds(visit.moved ? 280 : 850)) } catch { return }
            if !Task.isCancelled && scene == .active { checkpoint() }
        }
        .onDisappear {
            trackReading(active: false)
            checkpoint(flush: true)
            scroll.update?.cancel()
            openingNext?.cancel()
            translations.reset()
            tools.stop()
            #if os(iOS)
            UIApplication.shared.isIdleTimerDisabled = wasIdleDisabled
            #endif
        }
        #if os(iOS)
        .statusBarHidden(!showControls)
        .persistentSystemOverlays(showControls ? .automatic : .hidden)
        #endif
        .sheet(item: $panel, onDismiss: {
            tools.cleanup()
            keysPaused = false
            if let choice = versionChoice {
                versionChoice = nil
                checkpoint(flush: true)
                store.read(choice.card, at: choice.page, privately: privately, preview: visit.preview, queue: queue)
            }
        }) { panel in
            switch panel {
            case .guide: ReadingGuide()
            case .versions:
                VersionPicker(source: book.card, related: book.related, page: current,
                              readOnly: privately || visit.preview) { versionChoice = $0 }
            case .pages:
                PageGrid(book: book, current: current) { seek($0) }
            case .settings:
                ReaderPreferences(settings: $settings, currentBook: book.card, transient: privately || visit.preview)
            #if os(iOS)
            case .share(let url): PageShare(url: url)
            case .text(let n): PageText(page: book.pages[n - 1], images: store.images)
            case .translation(let n):
                TranslationPanel(options: $settings.translation, translations: translations, book: book,
                                 spread: plan.spread(at: n), initial: n, canSave: !privately && !visit.preview)
            case .caption(let n, let index):
                BubbleEditor(translations: translations, page: book.pages[n - 1], options: settings.translation, index: index)
            #endif
            }
        }
    }

    private func trackReading(active: Bool) {
        if active && readingActive {
            if started == nil { started = Date() }
        } else if let started {
            self.started = nil
            let seconds = max(0, Date().timeIntervalSince(started))
            sessionSeconds += seconds
            if !privately { store.logReading(book.card, seconds: seconds) }
        }
    }

    private func actions(_ number: Int) -> [PageAction] {
        guard book.pages.indices.contains(number - 1) else { return [] }
        return tools.actions(page: book.pages[number - 1], card: book.card, store: store) { value in
            if !privately && !visit.preview {
                store.library.update(book.card) { $0.groupFrom = value }
                store.persist()
            }
            settings.mode = .spread
            if let value { seek(value) }
        } present: { panel = $0 }
    }

    #if os(iOS)
    private var exitGestures: ReaderExit {
        ReaderExit(pull: store.options.pullToExit, twoFingers: store.options.twoFingerExit) { amount in
            if amount > 0 { pullOffset = amount }
            else { withAnimation(reduceMotion ? nil : .snappy(duration: 0.22)) { pullOffset = 0 } }
        } close: { dismiss() }
    }

    private func imageActions(_ number: Int) -> [PageAction] {
        guard settings.holdForMenu else { return [] }
        store.feedback(.hold)
        return actions(number)
    }
    #endif

    private func updateIdle() {
        #if os(iOS)
        UIApplication.shared.isIdleTimerDisabled = wasIdleDisabled || (!store.readingBlocked && scene == .active && settings.keepAwake)
        #endif
    }

    private var visibleTranslation: ReaderTranslationOptions {
        var options = settings.translation
        if let letteringOverride { options.lettering = letteringOverride }
        return options
    }

    // The companion page may contain the only speech in a two-page spread.
    private var translationPage: Int {
        let pages = [current] + plan.spread(at: current).filter { $0 != current }
        for n in pages {
            if case .needsLanguages = translations.result(n, options: settings.translation) { return n }
        }
        for n in pages {
            if case .ready = translations.result(n, options: settings.translation) { return n }
        }
        return pages.first { translations.result($0, options: settings.translation) == nil } ?? current
    }

    @ViewBuilder private func surface(pixels: Int) -> some View {
        #if os(iOS)
        let session = !store.readingBlocked && scene == .active ? translations.session(visibleTranslation, hint: ReaderLanguage.hint(from: book.card)) { n, index in
            if panel == nil && book.pages.indices.contains(n - 1) { panel = .caption(n, index) }
        } : nil
        if settings.mode == .continuous {
            StripSurface(book: book, images: store.images, pixels: pixels, current: pageTurns, tap: tapped,
                         actions: imageActions, preloadDistance: settings.preloadDistance, exit: exitGestures, translation: session,
                         initialFraction: offsetForCurrent, offsetChanged: didScroll, displayed: displayed, pastEnd: showEnd,
                         display: settings.display, dark: readerDark, route: route, order: settings.order)
        } else {
            PagedSurface(book: book, plan: plan, images: store.images, pixels: pixels,
                         fitWidth: settings.fitWidth, current: pageTurns, tap: tapped,
                         actions: imageActions, animateTurns: settings.animateTurns && !reduceMotion,
                         preloadDistance: settings.preloadDistance, exit: exitGestures, translation: session,
                         displayed: displayed, pastEnd: showEnd, display: settings.display, dark: readerDark, route: route)
        }
        #else
        HStack(spacing: 0) {
            ForEach(plan.spread(at: current), id: \.self) { page in
                ArtworkView(source: book.pages[page - 1].image, pixels: pixels, mode: .fit, reader: true)
            }
        }
        #endif
    }

    // Keep a single pair of native controls through rotation, leaving
    // room for both labels at large accessibility sizes.
    private func provisionalControls(stacked: Bool) -> some View {
        let layout = stacked ? AnyLayout(VStackLayout(spacing: 8)) : AnyLayout(HStackLayout(spacing: 10))
        return layout {
            if let back = visit.returnPage {
                Button {
                    restoreAnchor(back)
                    visit.goBack()
                    store.feedback(.jump)
                } label: {
                    provisionalLabel("返回第 \(back) 页", icon: "arrow.uturn.backward", stacked: stacked)
                        .font(.footnote.bold())
                }
                .buttonStyle(.plain).readerGlass(Capsule()).accessibilityIdentifier("reader-return")
            }
            Button(action: confirmPosition) {
                provisionalLabel(visit.preview ? "从此页开始阅读" : "从此页继续", icon: "book.fill", stacked: stacked)
                    .font(.subheadline.bold())
            }
            .buttonStyle(.plain).foregroundStyle(.white)
            .background(store.options.accent.readerFill(increased: contrast == .increased), in: Capsule())
            .disabled(!readable)
            .accessibilityIdentifier("reader-confirm")
        }.padding(.horizontal, 12)
    }

    private func provisionalLabel(_ title: String, icon: String, stacked: Bool) -> some View {
        ViewThatFits(in: .horizontal) {
            Label(title,systemImage:icon).fixedSize(horizontal:true,vertical:false)
            Text(title).lineLimit(1).minimumScaleFactor(0.72)
        }
        .padding(.vertical, typeSize.isAccessibilitySize ? 6 : 0)
        .padding(.horizontal, typeSize.isAccessibilitySize ? 20 : 14)
        .frame(maxWidth: stacked ? 426 : nil, minHeight: 44)
        .contentShape(Rectangle())
        .accessibilityLabel(title)
    }

    private var gestureHint: some View {
        HStack(spacing: typeSize.isAccessibilitySize ? 14 : 6) {
            Button {
                helpVisible = false
                panel = .guide
            } label: {
                ViewThatFits(in: .horizontal) {
                    Label("轻点中央收放工具栏", systemImage: "hand.tap").fixedSize()
                    Text("轻点中央\n收放工具栏").multilineTextAlignment(.center)
                        .lineLimit(2).minimumScaleFactor(0.75).padding(.vertical, 4)
                }
                .frame(minHeight: 44).contentShape(Rectangle())
            }
            .accessibilityLabel("轻点中央收放工具栏").accessibilityIdentifier("reader-guide")
            Button { helpVisible = false } label: {
                Text("跳过").fixedSize().frame(minWidth: 44, minHeight: 44).contentShape(Rectangle())
            }.accessibilityIdentifier("reader-skip-guide")
        }
        .font(.footnote.weight(.semibold)).buttonStyle(.plain)
        .padding(.horizontal, 12).readerGlass(RoundedRectangle(cornerRadius: 18))
        .padding(.top, 4)
    }

    private func bars(compact: Bool, width: CGFloat) -> some View {
        let narrow = !compact && width < 680
        let titleSpace = width - max(14, corner) - 14
        let wrap = titleSpace < 350 && (typeSize >= .xxxLarge || visit.preview || privately)
        return VStack(spacing: 0) {
            ReaderHeader(card: book.card, marked: marked, close: { dismiss() },
                         mark: { store.bookmark(book.card, page: current) },
                         menu: actions(current), number: current, privately: privately, preview: visit.preview,
                         versions: store.library.alternatives(for: book.card).isEmpty ? nil : { panel = .versions },
                         similar: {
                             dismiss()
                             store.exploreSimilar(to: book.card, related: book.related)
                         }, wrapTitle: wrap)
            .padding(.horizontal, 14).padding(.top, 6)
            .background {
                // Extend only the fade below the toolbar. The letterforms
                // and symbols stay over the darker part even on a white page.
                LinearGradient(stops: [
                    .init(color:.black.opacity(contrast == .increased ? 0.85 : 0.68),location:0),
                    .init(color:.black.opacity(contrast == .increased ? 0.76 : 0.54),location:0.68),
                    .init(color:.clear,location:1)
                ],startPoint:.top,endPoint:.bottom)
                .padding(.bottom,-26)
                .ignoresSafeArea(edges: .top).allowsHitTesting(false)
            }
            Spacer(minLength: 4)
                .frame(maxWidth: .infinity)
                .overlay(alignment: .top) {
                    if helpVisible && panel == nil && !showingJump { gestureHint }
                }
            VStack(spacing: 4) {
                #if os(iOS)
                if settings.translation.enabled {
                    let n = translationPage
                    TranslationBar(result: translations.result(n, options: settings.translation),
                                   originalCount: translations.originalCount(n, options:visibleTranslation),
                                   lettering: Binding(get: { visibleTranslation.lettering },
                                                      set: { letteringOverride = $0 })) { panel = .translation(n) }
                }
                #endif
                if visit.preview || visit.returnPage != nil {
                    provisionalControls(stacked: narrow && typeSize.isAccessibilitySize)
                }
                if settings.previews && !compact {
                    PageRail(book: book, current: current, spread: plan.spread(at: current), order: settings.navigationOrder,
                             choose: seek, actions: actions)
                }
                if book.pages.count > 1 && !compact && settings.showProgressBar {
                    PageScrubber(current: current, total: book.pages.count, order: settings.navigationOrder, choose: seek)
                        .frame(maxWidth: 510).padding(.horizontal, 22)
                }
                ReaderControls(card: book.card, label: plan.label(at: current), settings: $settings,
                               pages: { panel = .pages }, jump: { keysPaused = true; showingJump = true },
                               configure: { panel = .settings },
                               compactProgress: compact && settings.showProgressBar ?
                                   Double(plan.spread(at: current).max() ?? current) / Double(max(1, book.pages.count)) : nil,
                               swipe: turn)
                .frame(maxWidth: compact ? 372 : 510).padding(.horizontal, 14)
                .popover(isPresented: $showingJump, attachmentAnchor: .point(.top), arrowEdge: .bottom) {
                    JumpSheet(current: current, total: book.pages.count, choose: seek)
                        .frame(idealWidth: 360, idealHeight: 216)
                        .presentationCompactAdaptation(.sheet)
                        .onDisappear { keysPaused = false }
                }
            }
            .padding(.bottom, compact ? 4 : 10)
            .frame(maxWidth: .infinity)
            .background {
                LinearGradient(colors: [.clear, .black.opacity(0.50)], startPoint: .top, endPoint: .bottom)
                    .ignoresSafeArea(edges: .bottom)
                    .allowsHitTesting(false)
            }
        }
    }

    private func refreshPlan(paired: Bool) {
        plan = PagePlan(pages: book.pages, paired: paired, order: settings.navigationOrder,
                        groupFrom: store.library[book.id]?.groupFrom)
    }

    // Classify by the control that moved the page. A spread turn can move two
    // pages, and tapping a neighboring thumbnail is still an intentional seek.
    private var pageTurns: Binding<Int> {
        Binding(get: { current }, set: { jump($0, event: .page) })
    }

    private func jump(_ page: Int, event: FeedbackEvent = .jump) {
        let destination = min(book.pages.count, max(1, page))
        guard current != destination else { return }
        helpVisible = false
        #if os(iOS)
        route.clear()
        #endif
        if event == .page {
            returnOffset = nil
            visit.turn(to: destination, through: plan.spread(at: destination).max() ?? destination)
        } else {
            checkpoint()
            if visit.canCommit { returnOffset = offsetForCurrent }
            if destination == visit.returnPage { restoreAnchor(destination) }
            visit.seek(to: destination)
            controls = true
        }
        store.feedback(event)
    }

    private func seek(_ page: Int) { jump(page) }

    private func restoreAnchor(_ page: Int) {
        scroll.update?.cancel()
        scroll.page = page
        scroll.offset = returnOffset
        returnOffset = nil
    }

    private func turn(_ forward: Bool) {
        #if os(iOS)
        if route.advance(forward) { store.feedback(.page); return }
        #endif
        if let page = plan.turn(from: current, forward: forward) { jump(page, event: .page) }
        else if forward { showEnd() }
        else { controls = true }
    }

    private struct CheckpointKey: Hashable {
        let visit: ReadingVisit
        let ready: Bool
    }

    @MainActor private final class ScrollMarker {
        var page = 0
        var offset: Double?
        var update: Task<Void, Never>?
    }

    private var foregroundReading: Bool {
        !store.readingBlocked && readable && visit.canCommit && scene == .active && !ending && !takingBreak && panel == nil && !showingJump
    }
    private var readingActive: Bool { recording && foregroundReading }

    private var offsetForCurrent: Double? {
        if scroll.page == current { return scroll.offset }
        if !visit.moved && visit.returnPage == nil { return initialOffset }
        return nil
    }

    private func didScroll(_ page: Int, _ offset: Double) {
        scroll.page = page
        scroll.offset = offset
        scroll.update?.cancel()
        scroll.update = Task {
            do { try await Task.sleep(for: .milliseconds(550)) } catch { return }
            if current == page, scene == .active { checkpoint() }
        }
    }

    private func displayed(_ event: PagePresentation) {
        displayedPages.apply(event)
    }

    private func checkpoint(flush: Bool = false) {
        guard recording, book.pages.indices.contains(current - 1) else { return }
        let fraction = settings.mode == .continuous ? offsetForCurrent : nil
        if !visit.completed { endRecorded = false }
        if visit.completed && displayedPages.contains(visit.total) { endRecorded = true }
        let completed = visit.completed && endRecorded
        if savedVisit != visit || fraction != lastSavedFraction || (completed && store.library[book.id]?.finished != true) {
            savedVisit = visit
            lastSavedFraction = fraction
            let last = displayedPages.contains(visit.lastVisible) ? visit.lastVisible : current
            store.record(book.card, page: current, lastVisible: last, completed: completed,
                         stripOffset: fraction, thumbnail: book.pages[current - 1].thumbnail)
        }
        if flush {
            Task { do { try await store.flush() } catch { store.report(error) } }
        }
    }

    private func confirmPosition() {
        guard readable else { return }
        visit.confirm()
        if store.reader?.card.id == book.id { store.reader?.preview = false }
        checkpoint(flush: true)
        trackReading(active: true)
        if !privately { store.hint("已从第 \(current) 页开始阅读", symbol: "book") }
    }

    private func showEnd() {
        controls = true
        guard !visit.preview, visit.returnPage == nil, plan.spread(at: current).contains(visit.total),
              displayedPages.contains(visit.total), !ending else { return }
        checkpoint(flush: true)
        trackReading(active: false)
        ending = true
    }

    private func returnToList() {
        openingNext?.cancel()
        store.endAtSource()
        dismiss()
    }

    private func readNext(_ next: Card) {
        guard openingNext == nil && !visit.preview else { return }
        openingNext = Task {
            defer { openingNext = nil }
            do {
                let nextBook = try await store.book(next.id)
                guard store.active, !Task.isCancelled, ending, !nextBook.pages.isEmpty else { return }
                let index = store.privateMode || store.library[next.id]?.finished == true ? 1 : max(1,store.library[next.id]?.page ?? 1)
                guard nextBook.pages.indices.contains(index-1) else { returnToList(); return }
                _ = try await store.images.picture(nextBook.pages[index-1].image, pixels: 1600, intent: .reader)
                guard store.active, !Task.isCancelled, ending else { return }
                store.read(nextBook.card, book: nextBook, privately: privately, queue: Array(queue.dropFirst()))
            } catch {
                guard store.active, !Task.isCancelled else { return }
                returnToList()
                store.hint("下一本暂时不可用", symbol: "exclamationmark.circle")
            }
        }
    }

    private var endPage: some View {
        ZStack {
            Color.black.opacity(0.84).ignoresSafeArea()
            ScrollView {
                VStack(spacing: 18) {
                    Image(systemName: "book.closed").font(.largeTitle)
                    Text("已到最后一页").font(.title2.bold())
                    Text(book.card.title).font(.subheadline).foregroundStyle(.secondary).lineLimit(2)
                    if !privately && sessionSeconds >= 1 {
                        Text("本次阅读 " + Duration.seconds(sessionSeconds).formatted(.units(allowed: [.hours,.minutes,.seconds],
                                                                                              width: .wide, maximumUnitCount: 2)))
                            .font(.footnote).foregroundStyle(.secondary)
                    }
                    if let next, store.options.showNextBook {
                        Button { readNext(next) } label: {
                            if openingNext != nil { ProgressView() }
                            Label("下一本 · \(next.title)", systemImage: "forward.end.fill").lineLimit(2)
                                .frame(minHeight: 36).padding(.horizontal, 10)
                        }.modifier(ReadingAction()).disabled(openingNext != nil).accessibilityIdentifier("reader-next")
                        Button("返回原列表", action: returnToList).buttonStyle(.bordered).accessibilityIdentifier("reader-list")
                    } else {
                        Button("返回原列表", action: returnToList).modifier(ReadingAction()).accessibilityIdentifier("reader-list")
                    }
                    Button("回看末页") { openingNext?.cancel(); ending = false }
                        .buttonStyle(.bordered).accessibilityIdentifier("reader-review")
                    if !privately {
                        Button("以这本书探索") { dismiss(); store.exploreSimilar(to: book.card, related: book.related) }
                            .buttonStyle(.bordered)
                    }
                }
                .controlSize(.large).tint(.white)
                .multilineTextAlignment(.center).padding(28).frame(maxWidth: .infinity)
            }.scrollBounceBehavior(.basedOnSize).frame(maxHeight: 510)
        }.foregroundStyle(.white)
    }

    private func tapped(_ fraction: Double, _ zoomed: Bool) {
        #if os(iOS)
        let order = route.active ? settings.order : settings.navigationOrder
        let scrolling = zoomed && !route.active
        #else
        let order = settings.navigationOrder
        let scrolling = zoomed
        #endif
        switch GesturePolicy.action(fraction: fraction, order: order, zoomed: scrolling, zones: settings.tapZones) {
        case .controls:
            withAnimation(reduceMotion ? nil : .easeInOut(duration: 0.18)) { controls.toggle() }
        case .previous: turn(false)
        case .next: turn(true)
        }
    }
}

#if os(iOS)
/// A non-text responder keeps hardware shortcuts available without starting
/// a software keyboard session when UIKit opens the page menu.
struct ReaderCommands: UIViewRepresentable {
    let active: Bool
    let handle: (String) -> Void

    final class Receiver: UIView {
        private let emptyInput = UIView(frame: .zero)
        override var inputView: UIView? { emptyInput }

        var handler: ((String) -> Void)? { didSet { updateFocus() } }
        override var canBecomeFirstResponder: Bool { handler != nil }
        override var keyCommands: [UIKeyCommand]? {
            guard handler != nil else { return nil }
            let commands = [UIKeyCommand.inputLeftArrow, UIKeyCommand.inputRightArrow, " ", "b",
                            UIKeyCommand.inputEscape].map {
                let command = UIKeyCommand(input: $0, modifierFlags: [], action: #selector(receive(_:)))
                // UIKit can retain directional focus after the page field closes.
                // While a field or panel is open the reader offers no commands.
                command.wantsPriorityOverSystemBehavior = $0 == UIKeyCommand.inputLeftArrow
                    || $0 == UIKeyCommand.inputRightArrow
                return command
            }
            let close = UIKeyCommand(input: "w", modifierFlags: .command, action: #selector(receive(_:)))
            close.discoverabilityTitle = "退出阅读"
            return commands + [close]
        }
        @objc private func receive(_ command: UIKeyCommand) {
            if let input = command.input { handler?(input) }
        }

        override func didMoveToWindow() {
            super.didMoveToWindow()
            updateFocus()
        }
        private func updateFocus() {
            if window != nil, canBecomeFirstResponder {
                if !isFirstResponder { becomeFirstResponder() }
            } else if isFirstResponder { resignFirstResponder() }
        }
    }
    func makeUIView(context: Context) -> Receiver { Receiver(frame: .zero) }
    func updateUIView(_ view: Receiver, context: Context) { view.handler = active ? handle : nil }
    static func dismantleUIView(_ view: Receiver, coordinator: ()) { view.handler = nil }
}
#endif

struct ReaderBackdrop: View {
    @Environment(ShelfStore.self) private var store
    let tone: CanvasTone
    let card: Card
    var body: some View {
        ZStack {
            tone == .paper ? Color.white : Color.black
            if tone == .adaptive {
                ArtworkView(source: store.artwork(for: card), pixels: 180)
                    .blur(radius: 90).opacity(0.50)
            }
        }
        .allowsHitTesting(false)
    }
}

struct ReaderHeader: View {
    @Environment(\.dynamicTypeSize) private var typeSize
    let card: Card
    let marked: Bool
    let close: () -> Void
    let mark: () -> Void
    var menu: [PageAction] = []
    var number = 1
    var privately = false
    var preview = false
    var versions: (() -> Void)?
    var similar: (() -> Void)?

    // Only the floating window's first row has to clear system buttons.
    // A large title or a preview label can use the full width below it.
    @Environment(\.readerWindowLeading) private var corner
    var wrapTitle = false

    @ViewBuilder private var context: some View {
        if privately { Image(systemName: "eye.slash").accessibilityLabel("无痕阅读") }
        if preview && typeSize.isAccessibilitySize {
            ViewThatFits(in:.horizontal) {
                Text("预览 · \(card.title)").fixedSize(horizontal:true,vertical:false)
                Text("临时预览").lineLimit(1).minimumScaleFactor(0.75)
            }
            .font(.caption.bold()).accessibilityLabel("临时预览，《\(card.title)》")
        } else {
            if preview { Text("临时预览").font(.caption.bold()).fixedSize() }
            Text(card.title).font(.headline).lineLimit(1).minimumScaleFactor(0.75)
                .foregroundStyle(.white).shadow(color: .black, radius: 3)
        }
    }

    var body: some View {
        VStack(spacing: 4) {
            GlassGroup {
                HStack(spacing: 10) {
                    Button(action: close) { ShelfIcon("xmark") }
                        .shelfIconButton().accessibilityLabel("关闭阅读器").accessibilityIdentifier("reader-close")
                    Spacer(minLength: 0)
                    if !wrapTitle { context }
                    Spacer(minLength: 0)
                    Button(action: mark) { ShelfIcon(marked ? "bookmark.fill" : "bookmark") }
                        .shelfIconButton().accessibilityLabel(marked ? "移除书签" : "添加书签")
                        .accessibilityIdentifier("reader-bookmark")
                    if !menu.isEmpty {
                        Menu {
                            Section("第 \(number) 页") { PageActionButtons(actions: menu) }
                            if let versions {
                                Button(action: versions) { Label("切换版本", systemImage: "books.vertical") }
                                    .accessibilityIdentifier("reader-versions")
                            }
                            if let similar, !privately, !preview {
                                Divider()
                                Button(action: similar) { Label("以这本书探索", systemImage: "sparkles") }
                                    .accessibilityIdentifier("reader-similar")
                            }
                        } label: { ShelfIcon("ellipsis") }
                        .shelfIconButton().accessibilityLabel("本页操作").accessibilityIdentifier("reader-actions")
                    }
                }
            }
            .padding(.leading, max(0, corner - 14))
            if wrapTitle {
                HStack(spacing: 8) { context }
                    .accessibilityElement(children: .combine)
                    .accessibilityIdentifier("reader-context")
            }
        }
        .foregroundStyle(.white)
    }
}

struct ReaderControls: View {
    @Environment(ShelfStore.self) private var store
    let card: Card
    let label: String
    @Binding var settings: ReaderSettings
    let pages: () -> Void
    let jump: () -> Void
    let configure: () -> Void
    var compactProgress: Double? = nil
    var swipe: (Bool) -> Void = { _ in }

    var body: some View {
        HStack(spacing: 0) {
            Button(action: pages) { ShelfIcon("square.grid.2x2") }
                .accessibilityLabel("全部页面").accessibilityIdentifier("reader-pages")
            FavoriteButton(card: card)
            Spacer(minLength: 0)
            Button(action: jump) {
                VStack(spacing: 4) {
                    Text(label).font(.subheadline.weight(.semibold)).monospacedDigit()
                        .lineLimit(1).minimumScaleFactor(0.7)
                    if let compactProgress {
                        ProgressView(value: compactProgress).progressViewStyle(.linear).tint(.white)
                            .environment(\.layoutDirection, settings.navigationOrder == .forward ? .leftToRight : .rightToLeft)
                            .frame(maxWidth: 100).accessibilityHidden(true)
                    }
                }
                .padding(.horizontal, 4).frame(minWidth: 44, minHeight: 44).contentShape(Rectangle())
            }.accessibilityLabel("跳页").accessibilityValue(label).accessibilityIdentifier("reader-page")
            Spacer(minLength: 0)
            DownloadButton(card: card)
            Button(action: configure) { ShelfIcon("slider.horizontal.3") }
                .accessibilityLabel("阅读设置").accessibilityIdentifier("reader-settings")
                .contextMenu {
                    Picker("布局", selection: $settings.mode) {
                        ForEach(LayoutMode.allCases, id: \.self) { mode in
                            Label(mode.rawValue, systemImage: mode.symbol).tag(mode)
                        }
                    }.pickerStyle(.inline)
                    if settings.mode != .continuous {
                        Toggle("从右向左", isOn: Binding(get: { settings.order == .backward },
                                                     set: { settings.order = $0 ? .backward : .forward }))
                    }
                    if !store.library.readerProfiles.isEmpty {
                        Menu("阅读方案") { ReaderProfileChoices(settings: $settings).environment(store) }
                    }
                }
        }
        .buttonStyle(.plain)
        .padding(.horizontal, 6).padding(.vertical, 3)
        .shelfGlass(Capsule())
        .contentShape(Capsule())
        .simultaneousGesture(DragGesture(minimumDistance: 15).onEnded { drag in
            guard store.options.toolbarSwipe,
                  let forward = GesturePolicy.toolbarForward(dx: drag.translation.width, dy: drag.translation.height,
                                                            order: settings.navigationOrder) else { return }
            swipe(forward)
        })
    }
}
