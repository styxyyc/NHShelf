// The isolated tab control is appended only to the temporary simulator
// source in accessibility_study.py --system-tabs. It has no book views,
// navigation bar buttons, explicit fonts, colours or accessibility overrides.
#if targetEnvironment(simulator)
private struct NativeTabSample: View {
    private let arguments = ProcessInfo.processInfo.arguments
    @State private var query = ""
    private var page: some View {
        Text("系统组件对照").accessibilityIdentifier("native-sample")
    }
    var body: some View {
        if arguments.contains("-SamplePlain") {
            page
        } else if arguments.contains("-SampleSearch") {
            NavigationStack {
                page.searchable(text: $query, placement: .navigationBarDrawer(displayMode: .always),
                                prompt: "搜索")
            }
        } else {
            TabView {
                Tab("发现", systemImage: "safari") { page }
                Tab("探索", systemImage: "sparkles") { page }
                Tab("书架", systemImage: "books.vertical") { page }
                if arguments.contains("-SampleFive") {
                    Tab("下载", systemImage: "arrow.down.circle") { page }
                    Tab("我的", systemImage: "person.crop.circle") { page }
                }
            }
            .tabViewStyle(.sidebarAdaptable)
        }
    }
}
#endif
