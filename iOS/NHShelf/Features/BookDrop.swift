#if os(iOS)
import SwiftUI
import UniformTypeIdentifiers

/// Only file representations supplied by the drop session are eligible. A URL,
/// directory or web link must never be followed for a drag operation.
@MainActor enum BookDrop {
    static var types: [UTType] { MountPicker.archives + [.image] }

    private static func kind(_ provider: NSItemProvider) -> UTType? {
        let offered = provider.registeredTypeIdentifiers.compactMap { UTType($0) }
        guard !offered.contains(where: { $0.conforms(to: .directory) }) else { return nil }
        if let type = offered.first(where: { $0.conforms(to:.zip) || MountPicker.archives.contains($0) }) {
            return type
        }
        return offered.first { type in
            type.conforms(to:.image) && (type == .image ||
                ComicArchive.extensions.contains(type.preferredFilenameExtension?.lowercased() ?? ""))
        }
    }

    static func accepts(_ providers: [NSItemProvider]) -> Bool {
        (1...Limits.pageCount).contains(providers.count) && providers.contains { kind($0) != nil }
    }

    private static func copy(_ provider: NSItemProvider, as type: UTType, to directory: URL) async throws -> URL {
        let name = provider.suggestedName
        let image = type.conforms(to:.image)
        let suffix = type.preferredFilenameExtension
        return try await withCheckedThrowingContinuation { continuation in
            // NSItemProvider revokes the URL as soon as this callback returns.
            // Copy here, before dispatching to any actor or starting another task.
            provider.loadFileRepresentation(forTypeIdentifier:type.identifier) { source,error in
                continuation.resume(with: Result {
                    guard let source, source.isFileURL, error == nil else { throw ShelfError.unavailable }
                    let values = try source.resourceValues(forKeys: [.isRegularFileKey,.isSymbolicLinkKey,.fileSizeKey])
                    guard values.isRegularFile == true, values.isSymbolicLink != true,
                          let size = values.fileSize, size > 0 else { throw ShelfError.emptyImport }
                    guard size <= (image ? Limits.imageBytes : Limits.archiveBytes) else { throw ShelfError.oversized }
                    let leaf = ((name ?? source.lastPathComponent) as NSString).lastPathComponent
                    let base = (leaf as NSString).deletingPathExtension
                        .components(separatedBy:.controlCharacters).joined()
                        .trimmingCharacters(in:.whitespacesAndNewlines.union(CharacterSet(charactersIn:".:/")))
                    let ext = [(leaf as NSString).pathExtension,source.pathExtension,suffix ?? ""]
                        .map { $0.lowercased() }
                        .first { image ? ComicArchive.extensions.contains($0) : ["cbz","zip"].contains($0) }
                    guard let ext else { throw ShelfError.unsupportedArchive }
                    let file = String((base.isEmpty ? "本机作品" : base).prefix(50)) + "." + ext
                    // Each item has its own parent so duplicate names cannot overwrite one another.
                    let parent = directory.appendingPathComponent(UUID().uuidString,isDirectory:true)
                    let target = parent.appendingPathComponent(file)
                    try FileManager.default.createDirectory(at:parent,withIntermediateDirectories:false)
                    try OfflineCapacity.require(at:parent,bytes:Int64(size))
                    try FileManager.default.copyItem(at:source,to:target)
                    return target
                })
            }
        }
    }

    static func perform(_ providers: [NSItemProvider],store: ShelfStore,allowed: @MainActor () -> Bool) async {
        func ready() -> Bool {
            allowed() && store.active && !store.privacyActive && !store.readingBlocked && store.reader == nil
        }
        guard ready(), !store.importing, !store.receivingDrop, accepts(providers) else { return }
        store.receivingDrop = true
        defer { store.receivingDrop = false }
        let fm = FileManager.default
        let directory = fm.temporaryDirectory.appendingPathComponent(UUID().uuidString,isDirectory:true)
        do { try fm.createDirectory(at:directory,withIntermediateDirectories:false) }
        catch { store.report(ShelfError.disk); return }
        defer { try? fm.removeItem(at:directory) }

        var files = [URL]()
        var problem: String?
        for provider in providers {
            guard ready(), !Task.isCancelled else { return }
            guard let type = kind(provider) else { problem = "部分文件格式不支持"; continue }
            do { files.append(try await copy(provider,as:type,to:directory)) }
            catch { problem = ShelfError.message(error) }
        }
        guard ready(), !Task.isCancelled, !store.importing else { return }
        let revision = store.importRevision
        await store.importSelection(files)
        guard ready() else { return }
        let count = store.importRevision - revision
        if count > 0 {
            store.showShelf(.device)
            store.hint("已导入 \(count) 本",symbol:"checkmark")
        }
        if let problem, store.notice == nil { store.notice = Notice(title:problem) }
    }
}

struct ReceiveBooks: ViewModifier {
    @Environment(Accounts.self) private var accounts
    @Environment(ShelfStore.self) private var store
    @State private var targeted = false

    func body(content: Content) -> some View {
        content
            .onDrop(of:BookDrop.types,isTargeted:$targeted) { providers in
                guard accounts.access.allowsContent, !store.privacyActive, !store.receivingDrop,
                      store.reader == nil, !store.importing, BookDrop.accepts(providers) else { return false }
                Task {
                    await BookDrop.perform(providers,store:store) {
                        accounts.store === store && accounts.access.allowsContent
                    }
                }
                return true
            }
            .overlay {
                if targeted && !store.privacyActive && !store.receivingDrop {
                    RoundedRectangle(cornerRadius:20).stroke(.tint,lineWidth:3)
                        .padding(6).allowsHitTesting(false).accessibilityHidden(true)
                }
            }
            .overlay(alignment:.top) {
                if store.receivingDrop {
                    ProgressView("正在导入").padding()
                        .background(.regularMaterial,in:RoundedRectangle(cornerRadius:14))
                        .allowsHitTesting(false)
                }
            }
    }
}
#endif
