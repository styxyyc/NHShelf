// Appended only to an isolated simulator copy. The foreground UI test
// activates the system accessibility hierarchy. A detached hosting view
// can return an empty tree even when its button is visible on screen.
#if targetEnvironment(simulator)
private struct CheckCoverAccess: View {
    @Environment(ShelfStore.self) private var store
    @State private var navigation = BookNavigation()
    @State private var serial = 0
    @State private var summary = "start"
    private let card = Card(id: .site(4018), title: "试读本", cover: .bundled(1), pageCount: 24)

    var body: some View {
        VStack(spacing: 30) {
            Button("试读本") {}.accessibilityIdentifier("nh-command-check").bookActions(card)
            Button("隐私") { store.privateMode.toggle() }.accessibilityIdentifier("nh-toggle")
            Button("核验") { inspectWindow() }.accessibilityIdentifier("nh-inspect")
            Text("结果").accessibilityIdentifier("nh-probe").accessibilityValue(summary)
        }
        .onAppear { store.library.record(card,page:6) }
        .environment(navigation)
    }

    private func inspectWindow() {
        var seen = Set<ObjectIdentifier>()
        var result = [[String]]()
        func inspect(_ source: NSObject, depth: Int = 0) {
            guard depth <= 22, seen.count < 240, seen.insert(ObjectIdentifier(source)).inserted else { return }
            if source.accessibilityLabel == "试读本" {
                result.append((source.accessibilityCustomActions ?? []).map(\.name))
            }
            var children = source.accessibilityElements as? [NSObject] ?? []
            if let view = source as? UIView { children.append(contentsOf: view.subviews) }
            let count = source.accessibilityElementCount()
            if (1...80).contains(count) {
                children += (0..<count).compactMap { source.accessibilityElement(at: $0) as? NSObject }
            }
            for child in children { inspect(child, depth: depth + 1) }
        }
        let windows = UIApplication.shared.connectedScenes.compactMap { $0 as? UIWindowScene }.flatMap { $0.windows }
        for window in windows where window.isKeyWindow {
            inspect(window)
        }
        let choices = result.count == 1 ? result[0] : []
        serial += 1
        summary = "\(serial) hidden=\(store.privateMode) nodes=\(seen.count) matches=\(result.count) " + choices.joined(separator:"|")
    }
}
#endif
