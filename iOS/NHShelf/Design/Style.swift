import SwiftUI

extension Color {
    static let shelfRed = Color(red: 0.93, green: 0.17, blue: 0.31)
    static var canvas: Color {
        #if os(iOS)
        Color(uiColor: .systemBackground)
        #else
        Color(nsColor: .textBackgroundColor)
        #endif
    }
}

extension EnvironmentValues {
    @Entry var shelfTheme: ThemeColor = .coral
}

/// The same accent may be drawn as text on a dark sheet, or as a
/// background behind a white title. Resolve it in the receiving view.
enum ShelfTint: ShapeStyle {
    case link, prominent, muted

    func resolve(in environment: EnvironmentValues) -> Color {
        let strong = environment.colorSchemeContrast == .increased
        let theme = environment.shelfTheme
        switch self {
        case .link: return theme.link(in: environment.colorScheme, increased: strong)
        case .prominent: return theme.readerFill(increased: strong)
        case .muted: return .primary.opacity(strong ? 0.86 : 0.68)
        }
    }
}

extension ShapeStyle where Self == ShelfTint {
    /// Keep the system label hue while increasing the weight of small
    /// subtitles on white, grouped and artwork-tinted backgrounds.
    static var shelfCaption: Self { .muted }
}

extension SearchFieldPlacement {
    static var shelfSearch: Self {
        #if os(iOS)
        .navigationBarDrawer(displayMode: .always)
        #else
        .automatic
        #endif
    }
}

extension View {
    @ViewBuilder func shelfGlass<S: Shape>(_ shape: S) -> some View {
        #if os(iOS)
        self.glassEffect(.regular, in: shape)
        #else
        self.background(.regularMaterial, in: shape)
        #endif
    }

    @ViewBuilder func primaryShelfButton() -> some View {
        #if os(iOS)
        self.buttonStyle(.glassProminent).buttonBorderShape(.capsule)
            .tint(ShelfTint.prominent)
        #else
        self.buttonStyle(.plain).foregroundStyle(.white).padding(.vertical, 7).background(Color.shelfRed, in: Capsule())
        #endif
    }

    @ViewBuilder func shelfIconButton() -> some View {
        #if os(iOS)
        self.buttonStyle(.glass).buttonBorderShape(.circle)
        #else
        self.buttonStyle(.plain).background(.primary.opacity(0.10), in: Circle())
        #endif
    }

    @ViewBuilder func compactTitle() -> some View {
        #if os(iOS)
        self.navigationBarTitleDisplayMode(.inline)
        #else
        self
        #endif
    }

    @ViewBuilder func numberEntry() -> some View {
        #if os(iOS)
        // The floating number pad on iPad captures the first tap outside
        // its popover, even on a visible confirmation button.
        self.keyboardType(UIDevice.current.userInterfaceIdiom == .pad ? .numbersAndPunctuation : .numberPad)
        #else
        self
        #endif
    }

    @ViewBuilder func normalTextEntry() -> some View {
        #if os(iOS)
        self.textInputAutocapitalization(.never).autocorrectionDisabled()
        #else
        self
        #endif
    }

    @ViewBuilder func minimizeTabs(whileScrolling: Bool) -> some View {
        #if os(iOS)
        self.tabBarMinimizeBehavior(whileScrolling ? .onScrollDown : .never)
        #else
        self
        #endif
    }
}

extension ToolbarContent {
    @ToolbarContentBuilder @MainActor func keepVisible() -> some ToolbarContent {
        #if os(iOS)
        self.visibilityPriority(.high)
        #else
        self
        #endif
    }
}

struct GlassGroup<Content: View>: View {
    @ViewBuilder var content: () -> Content
    var body: some View {
        #if os(iOS)
        GlassEffectContainer(spacing: 8) { content() }
        #else
        content()
        #endif
    }
}

struct ShelfIcon: View {
    let symbol: String
    var size: CGFloat = 18
    init(_ symbol: String, size: CGFloat = 18) {
        self.symbol = symbol
        self.size = size
    }
    var body: some View {
        Image(systemName: symbol)
            .font(.system(size: size, weight: .medium))
            .frame(minWidth: 44, minHeight: 44)
            .contentShape(Rectangle())
    }
}

struct Problem: View {
    let title: String
    let retry: () -> Void

    var body: some View {
        ContentUnavailableView {
            Label(title, systemImage: "exclamationmark.circle")
        } actions: {
            Button("重试", action: retry).buttonStyle(.bordered)
        }
    }
}

enum Route: Hashable {
    case book(Card)
    case sequenced(Card, ReadingSequence)
    case linked(Card,ReadingSequence?,String)
    case tag(Tag), query(String)
    case search, directory, rankings, folders, folder(String), lists, fileReview
}

struct BookSelection: Identifiable {
    let card: Card
    let sequence: ReadingSequence?
    let detail: BookNavigation
    var id: BookID { card.id }
}

enum ShelfShortcut {
    case push(Route), preference(PreferencePane)
}

struct TabRequest: Identifiable {
    let id = UUID()
    let tab: HomeTab
    let target: ShelfShortcut
}

@MainActor @Observable
final class BookNavigation {
    var path = NavigationPath()
    var selecting = false
    var sideBySide = false
    var selected: BookSelection?
    var hovered: Card?
    var returnTop = 0
    @ObservationIgnored private var lastPush: (BookID, ContinuousClock.Instant)?
    func show(_ card: Card, sequence: ReadingSequence? = nil, source: String? = nil) {
        let now = ContinuousClock.now
        guard lastPush?.0 != card.id || path.isEmpty || now - (lastPush?.1 ?? now) > .milliseconds(500) else { return }
        lastPush = (card.id, now)
        hovered = nil
        if sideBySide && !selecting {
            selected = BookSelection(card: card,sequence: sequence,detail: BookNavigation())
            return
        }
        if let source { path.append(Route.linked(card,sequence,source)) }
        else if let sequence { path.append(Route.sequenced(card,sequence)) }
        else { path.append(Route.book(card)) }
    }
}

extension View {
    /// Use the same button actions in the VoiceOver rotor and long-press menu.
    func accessibleMenu<Items:View>(@ViewBuilder items:@escaping () -> Items) -> some View {
        contextMenu(menuItems:items).accessibilityActions(items)
    }
}
