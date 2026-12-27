import SwiftUI
#if os(iOS)
import Photos
import UIKit
import UniformTypeIdentifiers
import Vision
#endif

/// The tile supplies its own page number. In a spread or strip the page
/// underneath the finger isn't necessarily the current reading position.
struct PageAction: Identifiable {
    enum ID: String { case bookmark, cover, share, copy, save, recognize, translation, pair, resetPair, jump, offline }
    let id: ID
    let title: String
    let symbol: String
    let perform: @MainActor () -> Void

    init(_ id: ID, _ title: String, _ symbol: String, perform: @escaping @MainActor () -> Void) {
        self.id = id
        self.title = title
        self.symbol = symbol
        self.perform = perform
    }
}

struct PageActionButtons: View {
    let actions: [PageAction]
    var body: some View {
        ForEach(actions) { action in
            Button(action: action.perform) { Label(action.title, systemImage: action.symbol) }
                .accessibilityIdentifier("page-action-" + action.id.rawValue)
        }
    }
}

#if os(iOS)
extension PageAction {
    @MainActor static func menu(page: Int, actions: [Self]) -> UIMenu {
        let children = actions.map { command in
            let action = UIAction(title: command.title, image: UIImage(systemName: command.symbol)) { _ in
                command.perform()
            }
            action.accessibilityIdentifier = "page-action-" + command.id.rawValue
            return action
        }
        return UIMenu(title: "第 \(page) 页", children: children)
    }
}

private enum PageFile {
    static func prepare(_ data: Data, number: Int) throws -> URL {
        try Task.checkCancellation()
        let ext = try PictureCodec.info(data).ext
        let directory = FileManager.default.temporaryDirectory
            .appendingPathComponent("NHShelf-Page-\(UUID().uuidString)", isDirectory: true)
        try FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true)
        let file = directory.appendingPathComponent("第 \(number) 页.\(ext)")
        do {
            try data.write(to: file, options: [.atomic, .completeFileProtection])
            try Task.checkCancellation()
            return file
        } catch {
            try? FileManager.default.removeItem(at: directory)
            throw error
        }
    }

    static func addToPhotos(_ data: Data) async throws {
        let authorization = await PHPhotoLibrary.requestAuthorization(for: .addOnly)
        guard authorization == .authorized || authorization == .limited else { throw ShelfError.photoAccess }
        try Task.checkCancellation()
        try await PHPhotoLibrary.shared().performChanges {
            PHAssetCreationRequest.forAsset().addResource(with: .photo, data: data, options: nil)
        }
    }
}

struct PageShare: UIViewControllerRepresentable {
    let url: URL
    func makeUIViewController(context: Context) -> UIActivityViewController {
        UIActivityViewController(activityItems: [url], applicationActivities: nil)
    }
    func updateUIViewController(_ uiViewController: UIActivityViewController, context: Context) {}
}

/// OCR is opt-in and runs locally only for the chosen page, away from
/// the scroll surface. Selecting text cannot accidentally move the reader.
struct PageText: View {
    @Environment(\.dismiss) private var dismiss
    let page: ComicPage
    let images: ImagePipeline
    @State private var output: String?
    @State private var error: String?
    @State private var attempt = 0

    var body: some View {
        NavigationStack {
            Group {
                if let output, !output.isEmpty {
                    ScrollView {
                        Text(output).textSelection(.enabled).lineSpacing(6)
                            .frame(maxWidth: .infinity, alignment: .leading).padding(20)
                    }
                } else if let error {
                    Problem(title: error) { attempt += 1 }
                } else if output == nil {
                    ProgressView("正在识别文字…")
                } else {
                    ContentUnavailableView("没有识别到文字", systemImage: "text.viewfinder")
                }
            }
            .navigationTitle("第 \(page.number) 页 · 提取文字").compactTitle()
            .toolbar {
                ToolbarItem(placement: .cancellationAction) {
                    Button("关闭") { dismiss() }.accessibilityIdentifier("close-text")
                }
                ToolbarItem {
                    if let output, !output.isEmpty {
                        Button("全部复制") { UIPasteboard.general.string = output; dismiss() }
                    }
                }
            }
            .task(id: attempt) {
                error = nil
                do {
                    let image = try await images.picture(page.image, pixels: 2560, intent: .reader)
                    var request = RecognizeTextRequest()
                    request.recognitionLevel = .accurate
                    request.automaticallyDetectsLanguage = true
                    let result = try await request.perform(on: image)
                    try Task.checkCancellation()
                    output = result.compactMap { $0.topCandidates(1).first?.string }.joined(separator: "\n")
                } catch { if !Task.isCancelled { self.error = ShelfError.message(error) } }
            }
        }
        .presentationDetents([.medium, .large])
        .presentationDragIndicator(.visible)
        .presentationBackground(Color.canvas)
    }
}
#endif

@MainActor @Observable
final class PageTools {
    private(set) var working = false
    @ObservationIgnored private var fileWork: Task<Void, Never>?
    @ObservationIgnored private var tempFile: URL?

    func cleanup() {
        if let tempFile {
            try? FileManager.default.removeItem(at: tempFile.deletingLastPathComponent())
            self.tempFile = nil
        }
    }

    func stop() {
        fileWork?.cancel()
        cleanup()
    }

    func actions(page: ComicPage, card: Card, store: ShelfStore, group: @escaping (Int?) -> Void,
                 present: @escaping (ReaderPanel) -> Void) -> [PageAction] {
        let n = page.number
        let entry = store.library[card.id]
        let marked = entry?.bookmarks.contains(n) == true
        let custom = entry?.coverPage?.number == n
        var result = [
            PageAction(.bookmark, marked ? "移除书签" : "添加书签", marked ? "bookmark.slash" : "bookmark") {
                store.bookmark(card, page: n)
            },
            PageAction(.cover, custom ? "恢复默认封面" : "设为封面", custom ? "arrow.uturn.backward" : "book.closed") {
                store.changeCover(card, page: custom ? nil : page)
            }
        ]
        #if os(iOS)
        result += [
            PageAction(.share, "分享原图", "square.and.arrow.up") {
                self.export(.share, page: page, store: store, present: present)
            },
            PageAction(.save, "保存到相册", "square.and.arrow.down") {
                self.export(.save, page: page, store: store, present: present)
            },
            PageAction(.copy, "复制图片", "doc.on.doc") {
                self.export(.copy, page: page, store: store, present: present)
            },
            PageAction(.recognize, "提取文字", "text.viewfinder") { present(.text(n)) },
            PageAction(.translation, "翻译与嵌字", "translate") { present(.translation(n)) }
        ]
        #endif
        if !card.id.isImport && card.id.folder == nil && entry?.downloaded != true &&
            !store.library.transfers.contains(where: { $0.id == card.id }) {
            result.append(PageAction(.offline, "从当前页离线保存到结尾", "arrow.down.to.line") {
                store.enqueue(card, from: n)
            })
        }
        result.append(PageAction(.pair, "从此页配对", "book") { group(n) })
        if entry?.groupFrom != nil {
            result.append(PageAction(.resetPair, "恢复自动配对", "arrow.counterclockwise") { group(nil) })
        }
        return result
    }

    #if os(iOS)
    private func export(_ action: PageAction.ID, page: ComicPage, store: ShelfStore,
                        present: @escaping (ReaderPanel) -> Void) {
        guard !working else { return }
        working = true
        fileWork = Task {
            defer { working = false }
            do {
                let data = try await store.images.original(page.image)
                try Task.checkCancellation()
                guard store.active else { return }
                switch action {
                case .share:
                    let url = try await Task.detached { try PageFile.prepare(data, number: page.number) }.value
                    tempFile = url
                    guard !Task.isCancelled, store.active else { cleanup(); return }
                    present(.share(url))
                case .copy:
                    let info = try PictureCodec.info(data)
                    let type = UTType(filenameExtension: info.ext) ?? .image
                    UIPasteboard.general.setData(data, forPasteboardType: type.identifier)
                    store.hint("已复制第 \(page.number) 页", symbol: "doc.on.doc")
                case .save:
                    try await PageFile.addToPhotos(data)
                    store.hint("已保存到相册", symbol: "checkmark")
                default: break
                }
            } catch { if !Task.isCancelled { store.report(error) } }
        }
    }
    #endif
}
