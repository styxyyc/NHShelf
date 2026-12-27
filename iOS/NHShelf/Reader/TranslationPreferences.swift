import SwiftUI
import Translation

struct TranslationPreferences: View {
    @Binding var options: ReaderTranslationOptions

    var body: some View {
        Section {
            Toggle(isOn: $options.enabled) { Label("自动翻译", systemImage: "translate") }
                .accessibilityIdentifier("translate-auto")
            if options.enabled {
                Picker("原文", selection: $options.source) {
                    Text("自动识别").tag(ReaderLanguage?.none)
                    ForEach(ReaderLanguage.allCases, id: \.self) { language in
                        Text(language.title).tag(Optional(language))
                    }
                }.accessibilityIdentifier("translate-source")
                Picker("译为", selection: $options.target) {
                    ForEach(ReaderLanguage.allCases, id: \.self) { language in
                        Text(language.title).tag(language)
                    }
                }.accessibilityIdentifier("translate-target")
                Toggle("原位嵌字", isOn: $options.lettering).accessibilityIdentifier("translate-lettering")
                DisclosureGroup("识别与排版") {
                    Toggle("优先高质量翻译", isOn: Binding(get: { options.preferQuality == true },
                                                        set: { options.preferQuality = $0 }))
                    Text("设备和语言支持时启用。资源不可用时自动使用常规翻译。")
                        .font(.footnote).foregroundStyle(.secondary)
                    Toggle("局部重识别疑难文字", isOn: Binding(get: { options.skipRetries == false },
                                                         set: { options.skipRetries = !$0 }))
                    Stepper("嵌字字号 · \(Int(options.fontSize)) 磅", value: $options.fontSize, in: 11...26)
                    Text("字放不下时保留原图，可在对照中看完整译文。").font(.footnote).foregroundStyle(.secondary)
                }.accessibilityIdentifier("translate-advanced")
            }
        } footer: {
            if options.enabled {
                Text("在设备上识别并翻译可见书页。关闭嵌字仍可查看译文对照。保存、分享时保留原图。")
            }
        }
    }
}

#if os(iOS)
struct TranslationPanel: View {
    @Environment(\.dismiss) private var dismiss
    @Environment(\.scenePhase) private var scene
    @Environment(ShelfStore.self) private var store
    @Binding var options: ReaderTranslationOptions
    let translations: ReaderTranslations
    let book: Book
    let spread: [Int]
    let initial: Int
    let canSave: Bool
    @State private var edit: BubbleSelection?
    @State private var selectedPage: Int?
    private var number: Int { selectedPage ?? initial }
    @State private var download: TranslationSession.Configuration?
    @State private var issue: String?
    @State private var preparing = false

    var body: some View {
        NavigationStack {
            Form {
                TranslationPreferences(options: $options).disabled(preparing)
                if options.enabled {
                    Section {
                        if spread.count > 1 {
                            Picker("对照页", selection: Binding(get: { number }, set: { selectedPage = $0 })) {
                                ForEach(spread, id: \.self) { n in Text("第 \(n) 页").tag(n) }
                            }.pickerStyle(.segmented).disabled(preparing)
                        }
                        if let result = translations.result(number, options: options) {
                            switch result {
                            case .ready(let lines):
                                let placements = translations.placements(number,options:options)
                                let missing = translations.recognized(number,options:options).count - lines.count
                                if missing > 0 {
                                    Text("有 \(missing) 段译文与原文相同或不可用。可在下方核对原文或重新框选。")
                                        .font(.footnote).foregroundStyle(.shelfCaption)
                                }
                                ForEach(0..<lines.count, id: \.self) { i in
                                    Button { edit = BubbleSelection(index: i) } label: {
                                        VStack(alignment: .leading, spacing: 6) {
                                            let source = lines[i].original
                                            let placement = placements.indices.contains(i) ? placements[i] : lines[i].initialPlacement
                                            Group {
                                                if let reason = placement.explanation {
                                                    Text("\(i+1) · 仅对照 · \(reason)")
                                                } else {
                                                    Text("\(i+1) · \(lines[i].reviewed ? "已核对" : source.role.rawValue) · 识别原文")
                                                }
                                            }.font(.caption).foregroundStyle(.secondary)
                                            Text(lines[i].original.text).font(.subheadline).foregroundStyle(.secondary)
                                            Label(lines[i].translation, systemImage: "translate")
                                        }.multilineTextAlignment(.leading).padding(.vertical, 4)
                                    }.buttonStyle(.plain).accessibilityIdentifier("translate-bubble-\(i)")
                                }
                            case .needsLanguages(let pair):
                                Text(pair.title)
                                Button {
                                    issue = nil
                                    preparing = true
                                    if download?.source == pair.from, download?.target == pair.to {
                                        download?.invalidate()
                                    } else {
                                        // The normal path also needs to work if the requested
                                        // high-fidelity strategy is unavailable.
                                        download = .init(source: pair.from, target: pair.to, preferredStrategy: .lowLatency)
                                    }
                                } label: {
                                    HStack {
                                        Label("准备翻译语言", systemImage: "arrow.down.circle")
                                        if preparing { Spacer(); ProgressView() }
                                    }
                                }.disabled(preparing).accessibilityIdentifier("translate-prepare")
                                if let issue { Text(issue).font(.footnote).foregroundStyle(.secondary) }
                            case .failed:
                                Text("未取得可用译文，已保留原图。").foregroundStyle(.secondary)
                                Button { translations.retryFailure(number,options:options) } label: {
                                    Label("重试本页", systemImage: "arrow.clockwise")
                                }
                            default:
                                Text(result.label).foregroundStyle(.secondary)
                            }
                        } else if scene == .active, let session = translations.session(options, hint: ReaderLanguage.hint(from: book.card)) {
                            let job = ReaderTranslations.Job(key: session.key(number), revision: session.revision)
                            ProgressView("正在识别与翻译…")
                                .task(id: job) {
                                    // Give the visible tile priority so it can reuse its bitmap.
                                    do { try await Task.sleep(for: .milliseconds(400)) } catch { return }
                                    guard book.pages.indices.contains(job.key.number - 1), store.active else { return }
                                    let page = book.pages[job.key.number - 1]
                                    let images = store.images
                                    _ = await translations.request(job, hint: session.hint, detail: {
                                        try await images.picture(page.image, pixels: 3072, intent: .magnified)
                                    }) {
                                        try await images.picture(page.image, pixels: 2560, intent: .reader)
                                    }
                                }
                        }
                    } header: {
                        if spread.count == 1 { Text("第 \(number) 页") }
                    }
                    if book.pages.indices.contains(number - 1) {
                        let raw = translations.recognized(number, options: options)
                        Section {
                            if let active = translations.supplementaryMode(number,options:options) {
                                Button {
                                    translations.toggleSupplement(number,options:options)
                                } label: {
                                    Label(active ? "返回首次识别" : "补识本页漏字",
                                          systemImage: active ? "arrow.uturn.backward" : "text.viewfinder")
                                }.disabled(preparing).accessibilityIdentifier("translate-supplement")
                            }
                            Button { edit = BubbleSelection() } label: {
                                Label("手动框选文字", systemImage: "viewfinder")
                            }.accessibilityIdentifier("translate-select")
                            if !raw.isEmpty {
                                DisclosureGroup("核对识别原文 · \(raw.count) 段") {
                                    ForEach(raw.indices, id: \.self) { i in
                                        let index = translatedIndex(of: raw[i])
                                        Button {
                                            edit = BubbleSelection(index: index, block: raw[i])
                                        } label: {
                                            VStack(alignment:.leading,spacing:4) {
                                                if index == nil {
                                                    Text("暂无可用译文 · 点按校正").font(.caption).foregroundStyle(.shelfCaption)
                                                }
                                                Text(raw[i].text).multilineTextAlignment(.leading)
                                            }
                                        }.buttonStyle(.plain)
                                    }
                                }
                            }
                            if canSave {
                                NavigationLink {
                                    BookGlossary(card: book.card, target: options.target)
                                } label: { Label("本书术语", systemImage: "character.book.closed") }
                                .accessibilityIdentifier("translate-terms")
                            }
                        } footer: {
                            Text("点译文校正或调整字号，按住嵌字看原图。识别原文和校正只在本次阅读中保留。")
                        }
                    }
                }
            }
            .navigationTitle("翻译与嵌字").compactTitle()
            .toolbar { ToolbarItem(placement: .confirmationAction) { Button("完成") { dismiss() } } }
            .translationTask(download, action: prepare)
            .sheet(item: $edit) { selection in
                if book.pages.indices.contains(number-1) {
                    BubbleEditor(translations: translations, page: book.pages[number-1], options: options,
                                 index: selection.index, selectedBlock: selection.block)
                }
            }
        }
        .presentationDetents(options.enabled ? [.large] : [.medium, .large])
        .presentationDragIndicator(.visible)
        .presentationBackground(Color.canvas)
    }

    private func translatedIndex(of source: TextBlock) -> Int? {
        guard case .ready(let translated) = translations.result(number, options: options) else { return nil }
        return translated.firstIndex { $0.original == source }
    }

    // Keep the non-Sendable system session on its own executor. Only the
    // final UI state crosses to the main actor, never the session itself.
    private nonisolated func prepare(_ session: TranslationSession) async {
        do {
            try await session.prepareTranslation()
            try Task.checkCancellation()
            await preparationFinished(success: true)
        } catch {
            if !Task.isCancelled { await preparationFinished(success: false) }
        }
    }

    private func preparationFinished(success: Bool) {
        preparing = false
        if success { translations.refreshAvailability() }
        else { issue = "语言尚未准备好，稍后可重试。" }
    }
}

struct TranslationBar: View {
    let result: TranslationResult?
    let originalCount: Int
    @Binding var lettering: Bool
    let open: () -> Void

    var body: some View {
        HStack(spacing: 4) {
            Button(action: open) {
                HStack(spacing: 7) {
                    if result == nil { ProgressView().controlSize(.small) }
                    else { Image(systemName: "translate") }
                    if originalCount > 0 && lettering {
                        ViewThatFits(in:.horizontal) {
                            Text("译文对照 · \(originalCount) 处保留原图").fixedSize()
                            Text("\(originalCount) 处仅对照").fixedSize()
                            Text("对照").lineLimit(1)
                        }
                        .accessibilityLabel("译文对照，\(originalCount) 处保留原图")
                    } else {
                        Text(result?.label ?? "正在翻译").lineLimit(1)
                    }
                }.padding(.horizontal, 12).frame(minHeight: 44).contentShape(Rectangle())
            }
            .accessibilityIdentifier("reader-translation")
            if case .ready = result {
                Divider().frame(height: 16)
                Button { lettering.toggle() } label: {
                    Text(lettering ? "看原图" : "显示嵌字")
                        .padding(.horizontal, 12).frame(minHeight: 44).contentShape(Rectangle())
                }
                .accessibilityIdentifier("reader-original")
            }
        }
        .font(.footnote.weight(.semibold)).buttonStyle(.plain)
        .readerGlass(Capsule()).padding(.horizontal, 14)
    }
}
#endif
