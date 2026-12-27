#if os(iOS)
import SwiftUI
import UIKit

struct BubbleSelection: Identifiable {
    let id = UUID()
    var index: Int?
    var block: TextBlock?
}

/// The source of this sheet and the recognition rectangle are always the
/// unprocessed, upright page, even when the canvas is cropped or inverted.
struct BubbleEditor: View {
    @Environment(ShelfStore.self) private var store
    @Environment(\.dismiss) private var dismiss
    let translations: ReaderTranslations
    let page: ComicPage
    let options: ReaderTranslationOptions
    let index: Int?
    @State private var sourceBlock: TextBlock?
    @State private var block: TextBlock
    @State private var fontSize: Double
    @State private var bitmap: CGImage?
    @State private var issue: String?
    @State private var manual: Bool
    @State private var reviewed: Bool
    @State private var choices = [TextBlock]()
    @State private var work: Task<Void, Never>?
    @State private var retry = 0
    @State private var busy = false
    @State private var region: CGRect
    @State private var changes = UUID()
    @State private var selectionRevision = 0
    @State private var viewport: CGFloat = 760

    init(translations: ReaderTranslations, page: ComicPage, options: ReaderTranslationOptions,
         index: Int?, selectedBlock: TextBlock? = nil) {
        self.translations = translations
        self.page = page
        self.options = options
        self.index = index
        let caption = Self.caption(translations, page.number, index, options)
        let original = caption?.original ?? selectedBlock ?? TextBlock(text: "", box: .zero)
        _sourceBlock = State(initialValue: caption?.original ?? selectedBlock)
        _block = State(initialValue: original)
        _region = State(initialValue: original.box)
        _manual = State(initialValue: original.box.isEmpty)
        _reviewed = State(initialValue: caption?.reviewed == true)
        _fontSize = State(initialValue: caption?.fontSize ?? options.fontSize)
    }

    private static func caption(_ model: ReaderTranslations, _ number: Int, _ index: Int?,
                                _ options: ReaderTranslationOptions) -> PageCaption? {
        guard let index, case .ready(let lines) = model.result(number, options: options),
              lines.indices.contains(index) else { return nil }
        return lines[index]
    }

    var body: some View {
        NavigationStack {
            ScrollViewReader { proxy in
                editor
                    .onChange(of: selectionRevision) { _, _ in proxy.scrollTo("source-input",anchor: .center) }
                    .onGeometryChange(for: CGFloat.self) { $0.size.height } action: { viewport = $0 }
            }
            .navigationTitle(manual ? "框选文字" : "校正与翻译").compactTitle()
            .toolbar { ToolbarItem(placement: .cancellationAction) { Button("关闭") { dismiss() } } }
            .task(id: retry) {
                issue = nil
                do {
                    let source = try await store.images.picture(page.image, pixels: 3072, intent: .magnified)
                    if !Task.isCancelled { bitmap = source }
                } catch { if !Task.isCancelled { issue = "无法取得这页原图" } }
            }
            .onChange(of:block) { _,_ in reviewed = false }
            .onDisappear { work?.cancel() }
        }
        .presentationDetents(manual ? [.large] : [.medium, .large])
        .presentationDragIndicator(.visible)
    }

    private var editor: some View {
        Form {
            if manual {
                Section {
                    if let bitmap {
                        regionPicker(bitmap)
                            .frame(height: max(195, min(viewport - 255, 465, CGFloat(bitmap.height) / CGFloat(bitmap.width) * 302)))
                        Button("识别框选文字") { recognize(bitmap) }
                            .disabled(busy || region.isEmpty)
                            .accessibilityIdentifier("bubble-recognize")
                    } else if issue == nil {
                        ProgressView("正在准备原图")
                    } else {
                        Button("重新加载原图") { retry += 1 }
                    }
                    ForEach(choices.indices, id: \.self) { i in
                        Button(choices[i].text) { select(choices[i]) }
                    }
                } footer: { Text("在原图上拖动，框住一段文字。识别有遗漏时也可以手动输入。") }
            }
            Section {
                TextField("请输入原文", text: $block.text, axis: .vertical)
                    .lineLimit(2...10).autocorrectionDisabled().accessibilityIdentifier("bubble-source").id("source-input")
                if !manual {
                    Button("重新框选") { manual = true; choices = [] }
                }
                if let caption = Self.caption(translations, page.number, index, options) {
                    VStack(alignment: .leading, spacing: 6) {
                        Text("当前译文").font(.caption).foregroundStyle(.secondary)
                        Text(caption.translation).textSelection(.enabled).accessibilityIdentifier("bubble-translation")
                    }
                }
            } header: { Text("第 \(page.number) 页 · 识别原文") }
            Section {
                Stepper("字号 · \(Int(fontSize)) 磅", value: $fontSize, in: 11...26)
                if block.canConfirmLettering {
                    Toggle("已核对原文，尝试嵌字",isOn:$reviewed)
                        .accessibilityIdentifier("bubble-confirm-source")
                }
                if let index, block == sourceBlock {
                    Button(block.canConfirmLettering ? "应用嵌字设置" : "仅更新字号") {
                        translations.resize(page.number,index:index,fontSize:fontSize,options:options,
                                            reviewed:reviewed,original:sourceBlock)
                        dismiss()
                    }
                }
                Button { translate() } label: {
                    HStack {
                        Text(index == nil ? "翻译这一段" : "仅重译这一段")
                        if busy { Spacer(); ProgressView() }
                    }
                }.disabled(busy || block.box.isEmpty || block.text.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty
                           || block.text.count > 800)
                .accessibilityIdentifier("bubble-translate")
                if let issue { Text(issue).foregroundStyle(.secondary).accessibilityIdentifier("bubble-issue") }
            } footer: { Text("仅在本次阅读中保留。放不下或画面复杂的区域只显示对照。") }
        }
    }

    private func regionPicker(_ image: CGImage) -> some View {
        GeometryReader { geometry in
            let fitted = ReaderLettering.imageRect(size: CGSize(width: image.width, height: image.height),
                                                 in: CGRect(origin: .zero, size: geometry.size))
            OriginalSelection(image: image, area: region) { selected in
                work?.cancel()
                changes = UUID()
                busy = false
                issue = nil
                choices = []
                region = selected
                block = TextBlock(text: "", box: selected, role: .uncertain)
            }
            .frame(width: fitted.width, height: fitted.height)
            .accessibilityElement()
            .accessibilityLabel("原图选区")
            .accessibilityHint("拖动选择一段文字，或轻点选择整页，再从识别结果选取")
            .accessibilityAction {
                region = CGRect(x: 0,y: 0,width: 1,height: 1)
                recognize(image)
            }
            .accessibilityIdentifier("bubble-region")
            .position(x: fitted.midX, y: fitted.midY)
        }
    }

    private func select(_ selected: TextBlock) {
        block = selected
        selectionRevision &+= 1
        region = selected.box
        issue = nil
        choices = []
    }

    private func recognize(_ image: CGImage) {
        work?.cancel()
        let token = UUID()
        changes = token
        busy = true
        issue = nil
        work = Task {
            do {
                let lines = try await PageOCR.recognizeRegion(image, region: region, source: options.source)
                guard !Task.isCancelled, changes == token else { return }
                if lines.count == 1, let only = lines.first { select(only) }
                else {
                    choices = lines
                    issue = lines.isEmpty ? "这里未识别到文字" : "请选择要翻译的段落"
                }
            } catch {
                guard !Task.isCancelled, changes == token else { return }
                issue = "未能识别，请缩小范围再试"
            }
            busy = false
        }
    }

    private func translate() {
        work?.cancel()
        busy = true
        issue = nil
        work = Task {
            let message = await translations.revise(page.number, index: index, block: block,
                                                     fontSize:fontSize,options:options,replacing:sourceBlock,reviewed:reviewed)
            guard !Task.isCancelled else { return }
            busy = false
            if let message { issue = message } else { dismiss() }
        }
    }
}

/// SwiftUI Form rows can absorb a drag before it reaches a SwiftUI
/// DragGesture. Give the image its own coordinate space and let the form
/// scroll from anywhere else in the sheet.
private struct OriginalSelection: UIViewRepresentable {
    let image: CGImage
    let area: CGRect
    let changed: (CGRect) -> Void

    final class Surface: UIView {
        var changed: ((CGRect) -> Void)?
        private let border = CALayer()
        private let pan = UIPanGestureRecognizer()
        var area = CGRect.zero { didSet { setNeedsLayout() } }
        override init(frame: CGRect) {
            super.init(frame: frame)
            layer.contentsGravity = .resizeAspect
            layer.addSublayer(border)
            border.borderColor = UIColor.systemRed.cgColor
            border.borderWidth = 2
            border.backgroundColor = UIColor.systemRed.withAlphaComponent(0.12).cgColor
            pan.addTarget(self,action: #selector(updateSelection))
            pan.maximumNumberOfTouches = 1
            addGestureRecognizer(pan)
        }
        required init?(coder: NSCoder) { nil }

        override func didMoveToWindow() {
            super.didMoveToWindow()
            var parent = superview
            while let view = parent {
                if let scroll = view as? UIScrollView { scroll.panGestureRecognizer.require(toFail: pan) }
                parent = view.superview
            }
        }
        override func layoutSubviews() {
            super.layoutSubviews()
            CATransaction.begin()
            CATransaction.setDisableActions(true)
            border.isHidden = area.isEmpty
            if !area.isEmpty { border.frame = TextBlock(text: "", box: area).frame(in: bounds) }
            CATransaction.commit()
        }
        @objc private func updateSelection() {
            let end = pan.location(in: self)
            let delta = pan.translation(in: self)
            let rect = CGRect(x: end.x-delta.x, y: end.y-delta.y, width: delta.x, height: delta.y)
                .standardized.intersection(bounds)
            guard bounds.width > 0, bounds.height > 0, rect.width >= 4, rect.height >= 4 else { return }
            area = CGRect(x: rect.minX/bounds.width, y: rect.minY/bounds.height,
                          width: rect.width/bounds.width, height: rect.height/bounds.height)
            if pan.state == .ended { changed?(area) }
        }
    }
    func makeUIView(context: Context) -> Surface { Surface(frame: .zero) }
    func updateUIView(_ surface: Surface, context: Context) {
        surface.layer.contents = image
        surface.changed = changed
        if surface.area != area { surface.area = area }
    }
}

struct BookGlossary: View {
    @Environment(ShelfStore.self) private var store
    let card: Card
    let target: ReaderLanguage
    @State private var original = ""
    @State private var translation = ""

    private var terms: [TranslationTerm] { store.library[card.id]?.terms ?? [] }
    private var word: String { original.trimmingCharacters(in: .whitespacesAndNewlines) }
    private var meaning: String { translation.trimmingCharacters(in: .whitespacesAndNewlines) }
    var body: some View {
        Form {
            Section {
                TextField("原文中的人名或称呼", text: $original).autocorrectionDisabled()
                    .accessibilityIdentifier("glossary-source")
                TextField("固定译法", text: $translation).accessibilityIdentifier("glossary-target")
                Button("保存术语") {
                    var values = terms.filter { $0.target != target || $0.original != word }
                    values.insert(TranslationTerm(original: word, translation: meaning, target: target), at: 0)
                    save(values)
                    original = ""
                    translation = ""
                }
                .disabled(word.isEmpty || meaning.isEmpty || word.count > 50 || meaning.count > 80 ||
                          (terms.count >= 64 && !terms.contains { $0.target == target && $0.original == word }))
            } header: { Text("译为\(target.title) · \(terms.count) / 64") }
              footer: { Text("只用于本书。相同原文会更新已有译法。系统无法保留对应关系时将按普通文本翻译。") }
            ForEach(terms.filter { $0.target == target }) { term in
                Button { original = term.original; translation = term.translation } label: {
                    LabeledContent(term.original, value: term.translation)
                }.buttonStyle(.plain)
                .swipeActions { Button("删除", role: .destructive) { save(terms.filter { $0.id != term.id }) } }
                .accessibilityAction(named: "删除") { save(terms.filter { $0.id != term.id }) }
            }
        }.navigationTitle("本书术语").compactTitle()
    }

    private func save(_ values: [TranslationTerm]) {
        guard store.active && !store.privateMode else { return }
        store.library.update(card) { $0.terms = values.isEmpty ? nil : values }
        store.persist()
    }
}
#endif
