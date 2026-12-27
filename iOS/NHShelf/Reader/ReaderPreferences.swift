import SwiftUI

struct JumpSheet: View {
    @Environment(\.dismiss) private var dismiss
    @State private var text: String
    @State private var selection: TextSelection?
    @FocusState private var typing: Bool
    @ScaledMetric(relativeTo: .largeTitle) private var digitWidth: CGFloat = 24
    private var fieldWidth: CGFloat {
        // Keep the usual width for short books, with room for the caret
        // and all digits at the selected reading size.
        max(144, ceil(digitWidth * CGFloat(String(total).count)) + 12)
    }
    private var page: Int? {
        guard let number = Int(text), number > 0, number <= total else { return nil }
        return number
    }
    let total: Int
    let choose: (Int) -> Void

    init(current: Int, total: Int, choose: @escaping (Int) -> Void) {
        self.total = total
        self.choose = choose
        self.text = String(current)
    }

    var body: some View {
        NavigationStack {
            VStack(spacing: 22) {
                HStack(spacing: 6) {
                    TextField("页码", text: $text, selection: $selection)
                        .numberEntry().normalTextEntry().multilineTextAlignment(.center)
                        .font(.largeTitle.bold()).frame(maxWidth: fieldWidth).layoutPriority(1)
                        .focused($typing)
                        .onChange(of: typing) { _, active in
                            if active { selection = TextSelection(range: text.startIndex..<text.endIndex) }
                        }
                        .submitLabel(.go).onSubmit(confirm)
                    // Use the largest complete Dynamic Type label that fits
                    // after reserving the input width. Never elide a digit.
                    let label = Text(verbatim: "/ \(total)")
                    ViewThatFits(in: .horizontal) {
                        label.font(.title2).fixedSize()
                        label.font(.body).fixedSize()
                        label.font(.footnote).fixedSize()
                    }
                    .foregroundStyle(.shelfCaption)
                    .accessibilityIdentifier("jump-total")
                    .accessibilityLabel("共 \(String(total)) 页")
                }
                if total > 1 {
                    Slider(value: Binding(get: { Double(min(total, max(1, Int(text) ?? 1))) },
                                          set: { typing = false; text = String(Int($0)) }), in: 1...Double(total), step: 1)
                    .accessibilityLabel("选择页码")
                }
            }.padding(24)
            .navigationTitle("跳页").compactTitle()
            .toolbar {
                ToolbarItem(placement: .cancellationAction) { Button("取消") { dismiss() }.tint(.primary) }
                ToolbarItem(placement: .confirmationAction) {
                    Button("前往", action: confirm).tint(.primary)
                        .disabled(page == nil).accessibilityIdentifier("jump-confirm")
                }
            }
        }.presentationDetents([.height(238), .medium])
            .presentationBackground(Color.canvas)
    }

    private func confirm() {
        guard let page else { return }
        typing = false
        choose(page)
        dismiss()
    }
}

struct ReaderProfileChoices: View {
    @Environment(ShelfStore.self) private var store
    @Binding var settings: ReaderSettings
    var body: some View {
        ForEach(store.library.readerProfiles) { profile in
            Button { settings = profile.settings } label: {
                if settings == profile.settings { Label(profile.name, systemImage: "checkmark") }
                else { Text(profile.name) }
            }
        }
    }
}

struct ReaderPreferences: View {
    @Environment(\.dismiss) private var dismiss
    @Environment(ShelfStore.self) private var store
    @Binding var settings: ReaderSettings
    var currentBook: Card?
    var transient = false
    @State private var saving = false
    @State private var name = ""
    @State private var deleting: ReaderProfile?

    private var newProfile: ReaderProfile? {
        ReaderProfile(name, settings: settings, existing: store.library.readerProfiles)
    }

    var body: some View {
        NavigationStack {
            Form {
                Section {
                    Picker("布局", selection: $settings.mode) {
                        ForEach(LayoutMode.allCases, id: \.self) { mode in
                            Label(mode.rawValue, systemImage: mode.symbol).tag(mode)
                        }
                    }
                    .pickerStyle(.menu)
                    .accessibilityIdentifier("reader-layout")
                    if settings.mode != .continuous {
                        Picker("方向", selection: $settings.order) {
                            ForEach(ReadingOrder.allCases, id: \.self) { Text($0.rawValue).tag($0) }
                        }
                        Toggle("适应宽度", isOn: $settings.fitWidth)
                    }
                    Picker("背景", selection: $settings.background) {
                        ForEach(CanvasTone.allCases, id: \.self) { Text($0.rawValue).tag($0) }
                    }
                    NavigationLink {
                        PageDisplayPreferences(settings: $settings)
                    } label: { Label("画面与阅读辅助", systemImage: "rectangle.inset.filled") }
                    .accessibilityIdentifier("reader-aids")
                }
                Section {
                    PreloadPicker(distance: $settings.preloadDistance)
                } footer: {
                    Text("从当前画面的两端提前加载相邻页。在线阅读会使用流量。回翻时优先复用最近读过的页面。")
                }
                TranslationPreferences(options: $settings.translation)
                Section("显示") {
                    HStack {
                        Image(systemName: "sun.max")
                        Slider(value: $settings.dimming, in: 0...0.7, step: 0.05)
                            .accessibilityLabel("画面调暗")
                        Text("调暗 \(Int((settings.dimming * 100).rounded()))%")
                            .font(.subheadline.monospacedDigit()).foregroundStyle(.secondary)
                    }
                    Toggle("底部缩略图", isOn: $settings.previews)
                    Toggle("显示进度条", isOn: $settings.showProgressBar)
                    Toggle("隐藏工具栏时显示页码", isOn: $settings.showCounter)
                    Toggle("打开时隐藏工具栏", isOn: $settings.hideOnOpen)
                    Toggle("保持屏幕常亮", isOn: $settings.keepAwake)
                }
                Section {
                    Picker("轻点区域", selection: $settings.tapZones) {
                        ForEach(TapZones.allCases, id: \.self) { Text($0.rawValue).tag($0) }
                    }
                    if settings.mode != .continuous {
                        Toggle("轻点翻页动画", isOn: $settings.animateTurns)
                    }
                    Toggle("长按图片显示菜单", isOn: $settings.holdForMenu)
                } header: {
                    Text("手势")
                } footer: {
                    Text("轻点中央收放工具栏，双击或捏合缩放。长按某一页，或点右上角的「…」，可保存、分享和提取文字。")
                }
                if let currentBook, !transient {
                    Section {
                        Button("设为默认") {
                            store.library.settings = settings
                            store.persist()
                            dismiss()
                        }
                        Button("使用默认设置") {
                            store.library.update(currentBook) { $0.preset = nil }
                            settings = store.library.settings
                            store.persist()
                        }
                    }
                }
            }
            .navigationTitle("阅读设置").compactTitle()
            .toolbar {
                ToolbarItem(placement: .cancellationAction) {
                    Menu {
                        ReaderProfileChoices(settings: $settings).environment(store)
                        if !transient {
                            Button { name = ""; saving = true } label: { Label("保存当前方案", systemImage: "plus") }
                        }
                        if !store.library.readerProfiles.isEmpty && !transient {
                            Menu("删除方案") {
                                ForEach(store.library.readerProfiles) { profile in
                                    Button(profile.name, role: .destructive) { deleting = profile }
                                }
                            }
                        }
                    } label: { Label("阅读方案", systemImage: "list.bullet.rectangle") }
                    .disabled(transient && store.library.readerProfiles.isEmpty)
                }
                ToolbarItem(placement: .confirmationAction) { Button("完成") { dismiss() } }
            }
        }
        .alert("保存阅读方案", isPresented: $saving) {
            TextField("方案名称", text: $name)
            Button("保存") {
                guard let newProfile else { return }
                store.library.readerProfiles.append(newProfile)
                store.persist()
            }.disabled(newProfile == nil)
            Button("取消", role: .cancel) {}
        }
        .confirmationDialog(deleting?.name ?? "", isPresented: Binding(
            get: { deleting != nil }, set: { if !$0 { deleting = nil } }),
            titleVisibility: .visible, presenting: deleting) { profile in
                Button("删除方案", role: .destructive) {
                    store.library.readerProfiles.removeAll { $0.id == profile.id }
                    store.persist()
                }
                Button("取消", role: .cancel) {}
        }
        .presentationDetents([.medium, .large])
        .presentationDragIndicator(.visible)
        #if os(iOS)
        .presentationBackground(Color(uiColor: .systemGroupedBackground))
        #endif
    }
}
