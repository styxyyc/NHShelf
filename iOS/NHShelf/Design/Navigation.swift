import SwiftUI

extension ThemeColor {
    /// Opaque reading buttons carry a white label even over a bright page.
    /// Use the selected hue also for prominent controls in dark appearance.
    func readerFill(increased: Bool) -> Color {
        color.mix(with: .black, by: increased ? 0.29 : 0.13)
    }

    func link(in scheme: ColorScheme, increased: Bool) -> Color {
        if scheme == .dark {
            return color.mix(with: .white, by: increased ? 0.69 : 0.42)
        }
        return readerFill(increased: increased)
    }

    var color: Color {
        switch self {
        case .coral: .shelfRed
        case .ocean: Color(red: 0.09, green: 0.42, blue: 0.92)
        case .fern: Color(red: 0.01, green: 0.55, blue: 0.46)
        case .iris: Color(red: 0.48, green: 0.32, blue: 0.9)
        case .amber: Color(red: 0.86, green: 0.38, blue: 0.05)
        }
    }
}

private struct ScrollNavigation: ViewModifier {
    let enabled: Bool
    @Environment(ShelfStore.self) private var store
    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    @Environment(\.accessibilityVoiceOverEnabled) private var voiceOver
    @State private var interacting = false
    @State private var anchor: CGFloat?

    func body(content: Content) -> some View {
        content
            .onScrollPhaseChange { _, phase in
                // Once the finger lifts, inertia and the spring at either end
                // must not be interpreted as a gesture in the other direction.
                interacting = phase == .interacting
                if !interacting { anchor = nil }
            }
            .onScrollGeometryChange(for: CGFloat.self) { geometry in
                let length = geometry.contentSize.height + geometry.contentInsets.top +
                    geometry.contentInsets.bottom - geometry.containerSize.height
                return max(0, min(length, geometry.contentOffset.y + geometry.contentInsets.top))
            } action: { old, offset in
                guard enabled, store.options.collapseNavigation, store.options.dock != .system,
                      !voiceOver, interacting, store.reader == nil else { return }
                // Hysteresis keeps minor direction changes and bounce from toggling the bar.
                let collapsed = store.navigationCollapsed
                let origin = anchor ?? old
                anchor = collapsed ? max(offset, origin) : min(offset, origin)
                let hide = offset > 50 && offset - origin > 34
                let show = offset <= 2 || origin - offset > 24
                if (!collapsed && hide) || (collapsed && show) {
                    anchor = offset
                    withAnimation(reduceMotion ? nil : .snappy(duration: 0.26)) {
                        store.navigationCollapsed = !collapsed
                    }
                }
            }
            .onDisappear { anchor = nil; store.navigationCollapsed = false }
    }
}

extension View {
    func followsNavigationPreference(enabled: Bool = true) -> some View { modifier(ScrollNavigation(enabled: enabled)) }

    @ViewBuilder func tabVisibility(collapsed: Bool) -> some View {
        #if os(iOS)
        self.toolbarVisibility(collapsed ? .hidden : .automatic, for: .tabBar)
        #else
        self
        #endif
    }
}

struct CollapsedNavigation: View {
    @Environment(ShelfStore.self) private var store
    @Environment(\.accessibilityReduceMotion) private var reduceMotion

    var body: some View {
        let tab = HomeTab(rawValue: store.tabStatus.selected) ?? .discover
        Button {
            withAnimation(reduceMotion ? nil : .snappy(duration: 0.24)) { store.navigationCollapsed = false }
        } label: {
            Image(systemName: tab.icon).font(.title3.weight(.semibold))
                .symbolVariant(.fill).frame(width: 46, height: 46)
        }
        .shelfIconButton()
        .accessibilityLabel("展开导航栏")
        .accessibilityValue(tab.title)
        .accessibilityIdentifier("expand-navigation")
        .accessibleMenu {
            TabActions(tab: tab,store:store)
            Divider()
            ForEach(HomeTab.allCases, id: \.self) { tab in
                Button { store.select(tab) } label: { Label(tab.title, systemImage: tab.icon) }
            }
        }
        .padding(.horizontal, 16).padding(.bottom, 6)
        .transition(reduceMotion ? .opacity : .scale.combined(with: .opacity))
    }
}

/// The accessory participates in the system's tab bar layout (including its
/// minimized state). Reader chrome gets a separate bottom safe area of its own.
struct RequestFooter: ViewModifier {
    let status: RequestStatus?
    var reader = false
    @State private var lastExpiry = Date.distantPast

    func body(content: Content) -> some View {
        let wait = status?.nextWait(at: max(lastExpiry, .now))
        Group {
            #if os(iOS)
            if !reader {
                content.tabViewBottomAccessory(isEnabled: wait != nil) {
                    if let wait { RequestCountdown(wait: wait) }
                }
            } else {
                content.safeAreaInset(edge: .bottom, spacing: 0) {
                    if let wait {
                        RequestCountdown(wait: wait)
                            .padding(.horizontal, 12).padding(.vertical, 5)
                            .background(.regularMaterial, in: Capsule())
                            .padding(.bottom, 4).allowsHitTesting(false)
                    }
                }
            }
            #else
            content.safeAreaInset(edge: .bottom) {
                if let wait { RequestCountdown(wait: wait) }
            }
            #endif
        }
        .task(id: wait) {
            guard let wait else { return }
            do { try await Task.sleep(for: .seconds(max(0, wait.deadline.timeIntervalSinceNow))) }
            catch { return }
            lastExpiry = wait.deadline
        }
    }
}

private struct RequestCountdown: View {
    let wait: RequestStatus.Wait

    var body: some View {
        TimelineView(.periodic(from: .now, by: 1)) { tick in
            let seconds = max(1, Int(ceil(wait.deadline.timeIntervalSince(tick.date))))
            let icon = wait.server ? "clock" : "hourglass"
            ViewThatFits(in: .horizontal) {
                Label(wait.server ? "站点限流 · \(seconds) 秒后可重试" : "请求排队中 · 约 \(seconds) 秒后继续", systemImage: icon)
                Label(wait.server ? "限流 · \(seconds) 秒" : "排队 · \(seconds) 秒", systemImage: icon)
                Label("\(seconds) 秒", systemImage: icon)
            }
            .lineLimit(1).font(.footnote.weight(.medium)).monospacedDigit()
            .foregroundStyle(.primary)
            .accessibilityElement(children: .combine)
            .accessibilityIdentifier("request-countdown")
        }
    }
}

struct HintOverlay: View {
    @Environment(ShelfStore.self) private var store
    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    var body: some View {
        ZStack {
            if let hint = store.actionHint, store.options.actionHints {
                HStack(spacing: 12) {
                    Label(hint.message, systemImage: hint.symbol)
                        .font(.subheadline.weight(.medium)).multilineTextAlignment(.center).allowsHitTesting(false)
                            .accessibilityIdentifier("action-result")
                    if hint.undoable {
                        Button("撤销") { store.undoHint(hint.id) }
                            .font(.subheadline.bold()).frame(minWidth: 44, minHeight: 44)
                            .accessibilityIdentifier("action-undo")
                    }
                }
                    .padding(.horizontal, 16).padding(.vertical, hint.undoable ? 0 : 9)
                    .background(.regularMaterial, in: Capsule())
                    .shadow(color: .black.opacity(0.09), radius: 6, y: 2)
                    .accessibilityElement(children: .contain)
                    .onAppear { AccessibilityNotification.Announcement(hint.message).post() }
                    .allowsHitTesting(hint.undoable)
                    .transition(.opacity)
            }
        }
        .padding(.horizontal, 20).padding(.top, 58)
        .animation(reduceMotion ? nil : .easeOut(duration: 0.16), value: store.actionHint)
    }
}
