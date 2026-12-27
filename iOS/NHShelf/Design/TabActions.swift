import SwiftUI

struct TabActions: View {
    let tab: HomeTab
    let store: ShelfStore
    var body: some View {
        switch tab {
        case .discover:
            action("搜索作品","magnifyingglass",.push(.search))
            action("标签目录","tag",.push(.directory))
            action("排行榜","trophy",.push(.rankings))
        case .shelf:
            Button("我的收藏",systemImage: "heart") { store.showShelf(.favorites) }
            Button("本机作品",systemImage: "internaldrive") { store.showShelf(.device) }
            action("我的书单","text.badge.plus",.push(.lists))
        case .explore:
            if let card = store.library.explore.deck.current {
                Button("阅读当前作品",systemImage: "book") {
                    store.read(card,queue: ReadingSequence(store.library.explore.deck.cards).after(card))
                }
            }
            Button("换一批",systemImage: "arrow.triangle.2.circlepath") {
                store.select(.explore)
                store.requestBatch()
            }
        case .downloads:
            Button("已保存作品",systemImage: "internaldrive") { store.showShelf(.device) }
            if store.collection.transfers.contains(where: { $0.state == .paused }) {
                Button("继续全部",systemImage: "play") { store.resumeAll() }
            }
            if store.collection.transfers.contains(where: { $0.state == .active || $0.state == .queued }) {
                Button("暂停全部",systemImage: "pause") { store.pauseAll() }
            }
        case .profile:
            action("书库与账号","person.crop.circle",.preference(.account))
            action("阅读与手势","book",.preference(.reading))
            action("隐私与记录","hand.raised",.preference(.privacy))
        }
    }

    private func action(_ name: String,_ icon: String,_ target: ShelfShortcut) -> some View {
        Button(name,systemImage: icon) { store.shortcut(tab,target) }
    }
}

/// The platform handles pop-to-root and the status bar. Limit additional
/// scroll-to-top actions to the visible tab's root.
struct ReturnToTop: ViewModifier {
    @Environment(BookNavigation.self) private var navigation
    @Environment(\.accessibilityReduceMotion) private var reduce
    @State private var point = ScrollPosition()
    func body(content: Content) -> some View {
        content.scrollPosition($point)
            .onChange(of: navigation.returnTop) { _,_ in
                withAnimation(reduce ? nil : .easeOut(duration: 0.22)) { point.scrollTo(edge: .top) }
            }
    }
}


#if os(iOS)
/// TabContent.contextMenu applies to sidebar rows. For the system tab strip
/// recognize only the explicit accessibility identifiers of our five tabs.
/// Never replace the system controller, its selection delegate or its layout.
struct TabPressSurface: UIViewRepresentable {
    let present: (HomeTab,CGPoint) -> Void

    func makeUIView(context: Context) -> Observer { Observer() }
    func updateUIView(_ view: Observer, context: Context) { view.present = present }
    static func dismantleUIView(_ view: Observer, coordinator: ()) { view.detach() }

    final class Observer: UIView, UIGestureRecognizerDelegate {
        var present: ((HomeTab,CGPoint) -> Void)?
        private var tab: HomeTab?
        private lazy var press: UILongPressGestureRecognizer = {
            let value = UILongPressGestureRecognizer(target:self,action:#selector(began))
            value.minimumPressDuration = 0.55
            value.allowableMovement = 11
            value.delegate = self
            return value
        }()

        func detach() {
            press.view?.removeGestureRecognizer(press)
            tab = nil
        }

        override func didMoveToWindow() {
            super.didMoveToWindow()
            detach()
            isUserInteractionEnabled = false
            window?.addGestureRecognizer(press)
        }

        func gestureRecognizer(_ gestureRecognizer: UIGestureRecognizer, shouldReceive touch: UITouch) -> Bool {
            guard let window else { return false }
            let y = touch.location(in:window).y
            guard y <= window.safeAreaInsets.top + 84 ||
                  y >= window.bounds.height - window.safeAreaInsets.bottom - 84,
                  let screen = window.windowScene?.screen else { return false }
            let location = touch.location(in:window)
            func match(_ view: UIAccessibilityIdentification?) -> HomeTab? {
                guard let name = view?.accessibilityIdentifier else { return nil }
                return HomeTab.allCases.first { name == "main-tab-" + $0.icon }
            }
            tab = nil
            var next = touch.view
            while tab == nil, let element = next, element !== window {
                tab = match(element)
                next = element.superview
            }
            if tab == nil, touch.view is UITabBar {
                let point = window.convert(location,to:screen.coordinateSpace)
                tab = match(window.accessibilityHitTest(point,event:nil) as? UIAccessibilityIdentification)
            }
            return tab != nil
        }

        // iPad's own tab press recognizer can begin before the long press.
        // This delegate receives touches only on explicitly identified tabs.
        func gestureRecognizer(_ gestureRecognizer: UIGestureRecognizer,
                               shouldRecognizeSimultaneouslyWith otherGestureRecognizer: UIGestureRecognizer) -> Bool {
            tab != nil
        }

        @objc private func began() {
            guard press.state == .began, let tab, window != nil else { return }
            present?(tab,press.location(in:self))
        }
    }
}

struct TabPressMenu: ViewModifier {
    @Environment(ShelfStore.self) private var store
    @Environment(Accounts.self) private var accounts
    @State private var tab: HomeTab?
    @State private var position = CGPoint.zero

    func body(content: Content) -> some View {
        content
            .background {
                TabPressSurface { value,point in
                    guard accounts.access.allowsContent, store.active, store.reader == nil,
                          !store.navigationCollapsed, tab == nil else { return }
                    position = point
                    tab = value
                    store.feedback(.hold)
                }
            }
            .overlay(alignment:.topLeading) {
                Color.clear.frame(width:1,height:1)
                    .confirmationDialog(tab?.title ?? "",isPresented:Binding(
                        get:{ tab != nil },set:{ if !$0 { tab = nil } }),presenting:tab) { item in
                        TabActions(tab:item,store:store)
                        Button("取消",role:.cancel) {}
                    }
                    .position(position).allowsHitTesting(false)
            }
            .onChange(of:accounts.access.locked) { _,locked in if locked { tab = nil } }
    }
}
#endif
