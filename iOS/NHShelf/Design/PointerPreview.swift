import SwiftUI

extension EnvironmentValues {
    @Entry var bookTransition: Namespace.ID? = nil
}

private struct OpenSource: ViewModifier {
    @Environment(\.bookTransition) private var scope
    let key: String
    @ViewBuilder func body(content: Content) -> some View {
        #if os(iOS)
        if let scope { content.matchedTransitionSource(id: key,in: scope) }
        else { content }
        #else
        content
        #endif
    }
}

private struct PreviewAnchor: PreferenceKey {
    static var defaultValue: Anchor<CGRect>? { nil }
    static func reduce(value: inout Anchor<CGRect>?, nextValue: () -> Anchor<CGRect>?) {
        value = nextValue() ?? value
    }
}

private struct HoverCard: ViewModifier {
    @Environment(BookNavigation.self) private var navigation
    @Environment(ShelfStore.self) private var store
    @Environment(\.accessibilityVoiceOverEnabled) private var voiceOver
    @State private var inside = false
    let card: Card

    func body(content: Content) -> some View {
        content
            .onHover { value in inside = value && !voiceOver }
            .task(id: inside) {
                if inside {
                    do { try await Task.sleep(for: .milliseconds(360)) } catch { return }
                    guard inside, !Task.isCancelled, !navigation.selecting, store.reader == nil,
                          !store.readingBlocked else { return }
                    navigation.hovered = card
                } else if navigation.hovered?.id == card.id { navigation.hovered = nil }
            }
            .onDisappear {
                inside = false
                if navigation.hovered?.id == card.id { navigation.hovered = nil }
            }
            .anchorPreference(key: PreviewAnchor.self,value: .bounds) { inside ? $0 : nil }
    }
}

extension View {
    func openSource(_ key: String) -> some View { modifier(OpenSource(key:key)) }
    func hoverBook(_ card: Card) -> some View { modifier(HoverCard(card:card)) }
}

/// Hover uses only the same cover as the visible cell. No detail request,
/// new reading history or prefetch task is allowed from this layer.
struct PointerPreview: ViewModifier {
    let navigation: BookNavigation
    @Environment(ShelfStore.self) private var store
    @Environment(\.accessibilityReduceMotion) private var reduce
    func body(content: Content) -> some View {
        content.overlayPreferenceValue(PreviewAnchor.self) { bounds in
            if let bounds, let card = navigation.hovered, store.reader == nil, !store.readingBlocked {
                GeometryReader { geometry in
                    let rect = geometry[bounds]
                    let size = min(216,max(130,geometry.size.width*0.24))
                    let half = size/2 + 12
                    let right = rect.maxX + half + 12
                    let left = rect.minX - half - 12
                    let edge = geometry.size.width - half - 6
                    let x = max(half + 6,min(edge,right <= edge ? right : left))
                    let height = min(geometry.size.height/2, size*0.72 + 61)
                    VStack(alignment: .leading,spacing: 7) {
                        Poster(card: card,radius: 8,pixels: 640)
                        Text(card.title).font(.headline).lineLimit(2)
                        if !card.caption.isEmpty {
                            Text(card.caption).font(.caption).foregroundStyle(.secondary).lineLimit(2)
                        }
                    }
                    .frame(width:size).padding(12)
                    .background(.regularMaterial,in: RoundedRectangle(cornerRadius:16))
                    .shadow(color:.black.opacity(0.17),radius:12,y:4)
                    .position(x:x,y:min(geometry.size.height-height,max(height,rect.midY)))
                    .accessibilityIdentifier("hover-preview")
                }
                .allowsHitTesting(false).accessibilityHidden(true)
                .transition(.opacity)
            }
        }.animation(reduce ? nil : .easeOut(duration:0.13),value: navigation.hovered?.id)
    }
}

