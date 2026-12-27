import SwiftUI

private struct ShelfFrames: PreferenceKey {
    static let defaultValue: [String: CGRect] = [:]
    static func reduce(value: inout [String: CGRect], nextValue: () -> [String: CGRect]) {
        value.merge(nextValue(), uniquingKeysWith: { _, latest in latest })
    }
}

extension View {
    @ViewBuilder func shelfTarget(_ key: String, tracking: Bool = true) -> some View {
        if tracking {
            background {
                GeometryReader { metrics in
                    Color.clear.preference(key: ShelfFrames.self, value: [key: metrics.frame(in: .named("shelf-viewport"))])
                }
            }.id(key)
        } else { self }
    }
}

/// Only cells currently materialized by SwiftUI supply frames. Track these
/// outside Observation, and commit one compact bookmark after a user scroll.
@MainActor final class ShelfViewport {
    var frames: [String: CGRect] = [:]
    var offset = CGFloat.zero
    var dragging = false
    var temporary: ShelfSpot?
    var query = ""
    var userScroll = 0
}

struct RememberShelf: ViewModifier {
    @Environment(ShelfStore.self) private var store
    @Environment(BookNavigation.self) private var navigation
    @Environment(\.accessibilityReduceMotion) private var reduce
    let page: ShelfSection
    let keys: [String]
    let active: Bool
    let temporary: String
    let layout: CoverLayout
    let viewport: ShelfViewport
    let privateSession: Bool
    @State private var position = ScrollPosition(idType: String.self)
    @State private var width: Int = 0
    @Environment(\.dynamicTypeSize) private var typeSize

    private struct Target: Equatable {
        let active: Bool
        let keys: [String]
        let query: String
        let layout: CoverLayout
        let width: Int
        let typeSize: DynamicTypeSize
    }

    func body(content: Content) -> some View {
        let target = Target(active: active, keys: keys, query: temporary, layout: layout, width: width, typeSize: typeSize)
        ScrollViewReader { proxy in
            content
                .coordinateSpace(name: "shelf-viewport")
                .scrollPosition($position)
                .onChange(of: navigation.returnTop) { _,_ in
                    guard active else { return }
                    viewport.userScroll += 1
                    viewport.temporary = nil
                    if temporary.isEmpty { store.recordShelfSpot(nil,for:page) }
                    withAnimation(reduce ? nil : .easeOut(duration: 0.22)) { position.scrollTo(edge: .top) }
                }
                .onPreferenceChange(ShelfFrames.self) { [viewport] frames in
                    MainActor.assumeIsolated { viewport.frames = frames }
                }
                .onScrollGeometryChange(for: CGPoint.self) { g in
                    CGPoint(x: g.containerSize.width, y: g.contentOffset.y + g.contentInsets.top)
                } action: { _, metrics in
                    width = Int(metrics.x)
                    viewport.offset = metrics.y
                    guard page == .favorites, active, viewport.dragging, temporary.isEmpty,
                          store.collection.style(for: page, defaults: store.options).sort == .recent else { return }
                    if metrics.y > 1 { store.keepFavoriteOrder() }
                    else if store.favoriteVisitOrder != nil { store.favoriteVisitOrder = nil }
                }
                .onScrollPhaseChange { _, phase in
                    guard active else { return }
                    if phase == .interacting || phase == .tracking {
                        viewport.userScroll += 1
                        viewport.dragging = true
                    } else if phase == .idle, viewport.dragging {
                        viewport.dragging = false
                        commit()
                    }
                }
                .onChange(of: active) { _, current in
                    if !current && viewport.dragging { commit(); viewport.dragging = false }
                }
                .onDisappear { if active && viewport.dragging { commit(); viewport.dragging = false } }
                .task(id: target) {
                    guard active, width > 0, !viewport.dragging else { return }
                    let version = viewport.userScroll
                    let changedQuery = temporary != viewport.query
                    if changedQuery { viewport.temporary = nil; viewport.query = temporary }
                    let spot = temporary.isEmpty ? store.shelfSpots[page.rawValue] : viewport.temporary
                    guard let spot, let key = spot.resolve(in: keys) else {
                        if changedQuery { position.scrollTo(edge: .top) }
                        return
                    }
                    if page == .favorites, temporary.isEmpty,
                       store.collection.style(for: page, defaults: store.options).sort == .recent {
                        store.keepFavoriteOrder()
                    }
                    // A lazy grid may refine estimated row heights after the first
                    // layout pass. Stop as soon as it settles or the user touches it.
                    for pass in 0..<6 {
                        try? await Task.sleep(for: .milliseconds(pass == 0 ? 40 : 90))
                        guard !Task.isCancelled, version == viewport.userScroll else { return }
                        if let frame = viewport.frames[key], frame.height > 0 {
                            let delta = frame.minY - frame.height * spot.offset
                            if abs(delta) < 1 { return }
                            position.scrollTo(y: max(0, viewport.offset + delta))
                        } else {
                            proxy.scrollTo(key, anchor: .top)
                        }
                    }
                }
        }
    }

    private func commit() {
        guard privateSession == store.privateMode, !keys.isEmpty else { return }
        let top = viewport.frames.filter { $0.value.maxY > 1 && $0.value.height > 0 }.min {
            if abs($0.value.minY - $1.value.minY) < 0.5 { return $0.value.minX < $1.value.minX }
            return $0.value.minY < $1.value.minY
        }
        let spot: ShelfSpot?
        if viewport.offset <= 1 { spot = nil }
        else if let top, let i = keys.firstIndex(of: top.key) {
            spot = ShelfSpot(keys: keys, index: i, offset: top.value.minY / top.value.height)
        } else { return }
        if temporary.isEmpty { store.recordShelfSpot(spot, for: page) }
        else { viewport.temporary = spot }
    }
}
