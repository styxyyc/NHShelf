import SwiftUI
import UniformTypeIdentifiers

#if os(iOS)
import UIKit
#endif

enum MountPicker: String, Identifiable {
    case add, directory, archive, importArchive
    var id: Self { self }
    // iOS can register several CBZ identifiers when other readers are installed.
    static let archives = [UTType.zip, UTType(importedAs: "org.nhshelf.cbz", conformingTo: .zip)]
        + UTType.types(tag: "cbz", tagClass: .filenameExtension, conformingTo: nil)
            .filter { $0.identifier != "org.nhshelf.cbz" && !$0.conforms(to: .directory) && !UTType.folder.conforms(to: $0) }

    var contentTypes: [UTType] {
        switch self {
        case .add: [.folder] + Self.archives
        case .directory: [.folder]
        case .archive, .importArchive: Self.archives
        }
    }

    // Copy mode must never be used for an entire directory.
    var asCopy: Bool { self == .importArchive }
}

// Diagnostic only. A profile can be missing or use a different encoding.
// This never authorizes file access and never validates the code signature.
struct MountIdentity {
    let identifier: String
    let pattern: String?
    var matches: Bool? {
        guard let pattern, !identifier.isEmpty else { return nil }
        return pattern.hasSuffix("*") ? identifier.hasPrefix(pattern.dropLast()) : identifier == pattern
    }

    init(identifier: String, profile: Data?) {
        self.identifier = identifier
        guard let profile, let start = profile.range(of: Data("<plist".utf8)),
              let end = profile.range(of: Data("</plist>".utf8), in: start.upperBound..<profile.endIndex),
              let plist = try? PropertyListSerialization.propertyList(from: profile[start.lowerBound..<end.upperBound],
                                                                      format: nil) as? [String: Any],
              let entitlements = plist["Entitlements"] as? [String: Any],
              let appID = entitlements["application-identifier"] as? String,
              let dot = appID.firstIndex(of: "."), dot != appID.startIndex else { pattern = nil; return }
        let suffix = String(appID[appID.index(after: dot)...])
        let prefix = suffix.hasSuffix("*") ? suffix.dropLast() : suffix[...]
        guard !suffix.isEmpty, suffix.count <= 256,
              prefix.allSatisfy({ $0.isASCII && ($0.isLetter || $0.isNumber || $0 == "." || $0 == "-") })
        else { pattern = nil; return }
        pattern = suffix
    }

    static let installed = MountIdentity(identifier: Bundle.main.bundleIdentifier ?? "",
        profile: Bundle.main.url(forResource: "embedded", withExtension: "mobileprovision").flatMap {
            try? Data(contentsOf: $0, options: .mappedIfSafe)
        })
}

#if os(iOS)
private struct MountDocumentPicker: UIViewControllerRepresentable {
    let kind: MountPicker
    let complete: (Result<URL, Error>?) -> Void

    func makeCoordinator() -> Delegate { Delegate(complete) }

    func makeUIViewController(context: Context) -> UIDocumentPickerViewController {
        let picker = UIDocumentPickerViewController(forOpeningContentTypes: kind.contentTypes, asCopy: kind.asCopy)
        picker.allowsMultipleSelection = false
        picker.delegate = context.coordinator
        return picker
    }

    func updateUIViewController(_ picker: UIDocumentPickerViewController, context: Context) {}

    @MainActor final class Delegate: NSObject, UIDocumentPickerDelegate {
        let complete: (Result<URL, Error>?) -> Void
        init(_ complete: @escaping (Result<URL, Error>?) -> Void) { self.complete = complete }
        func documentPicker(_ controller: UIDocumentPickerViewController, didPickDocumentsAt urls: [URL]) {
            guard let url = urls.first, url.isFileURL else { complete(.failure(ShelfError.folderAccess)); return }
            complete(.success(url))
        }
        func documentPickerWasCancelled(_ controller: UIDocumentPickerViewController) { complete(nil) }
    }
}
#endif

extension View {
    func mountPicker(_ kind: Binding<MountPicker?>, onSelection: @escaping (MountPicker, Result<URL, Error>) -> Void) -> some View {
        #if os(iOS)
        sheet(item: kind) { selection in
            MountDocumentPicker(kind: selection) { result in
                kind.wrappedValue = nil
                if let result { onSelection(selection, result) }
            }
        }
        #else
        let selection = kind.wrappedValue ?? .add
        return fileImporter(isPresented: Binding(get: { kind.wrappedValue != nil }, set: { if !$0 { kind.wrappedValue = nil } }),
                            allowedContentTypes: selection.contentTypes) { onSelection(selection, $0) }
        #endif
    }
}

struct LocalActions: View {
    @Environment(ShelfStore.self) private var store
    @Environment(BookNavigation.self) private var navigation

    var body: some View {
        ViewThatFits(in: .horizontal) {
            HStack(spacing: 24) { actions }
            VStack(alignment: .leading, spacing: 2) { actions }
        }
        .buttonStyle(.plain)
        .font(.subheadline.weight(.medium))
        .foregroundStyle(.primary)
    }

    @ViewBuilder private var actions: some View {
        ImportMenu(inline: true)
        Button { navigation.path.append(Route.folders) } label: {
            Label(store.library.folders.isEmpty ? "挂载文件夹" : "管理挂载", systemImage: "folder")
                .frame(minHeight: 44).fixedSize(horizontal: true, vertical: false)
        }
        .accessibilityIdentifier("local-folders")
    }
}

private struct MountHelp: View {
    @Environment(\.dismiss) private var dismiss
    private let identity = MountIdentity.installed

    var body: some View {
        NavigationStack {
            List {
                Section("安装检查") {
                    LabeledContent("当前包标识", value: identity.identifier)
                    LabeledContent("描述文件允许", value: identity.pattern ?? "无法读取")
                    if identity.matches == false {
                        Label("包标识不匹配，可能导致系统无法交回目录或文件。请用支持当前包标识的描述文件重新签名。", systemImage: "exclamationmark.triangle")
                            .foregroundStyle(.orange)
                    } else {
                        Text(identity.matches == true
                            ? "包标识在允许范围内。此项不验证实际签名或系统授权。"
                            : "无法判断是否匹配。若点「打开」无响应，请核对签名工具中的包标识和描述文件。")
                            .foregroundStyle(.secondary)
                    }
                }
                Section("挂载与导入") {
                    Text("挂载只读取原文件，也会扫描子目录。每个图片目录和每个 CBZ、ZIP 各算一本。iCloud 作品打开时才下载。")
                    Text("若系统不返回所选文件，可用兼容导入。只保存选中的一本，不同步原文件的变动。")
                    Text("使用本机 NHshelf 目录后，在「文件」的本机位置打开 NHshelf → 漫画，放入作品后回到书架下拉刷新。")
                    Text("位置更改或授权失效时，请在更多菜单中选择「重新授权」，选回原目录或压缩包。")
                }
            }
            .font(.subheadline)
            .navigationTitle("挂载说明").compactTitle()
            .toolbar { ToolbarItem(placement: .confirmationAction) { Button("完成") { dismiss() } } }
        }
        .frame(idealWidth: 400, idealHeight: 550)
    }
}

struct FolderManager: View {
    @Environment(ShelfStore.self) private var store
    @Environment(BookNavigation.self) private var navigation
    @State private var picking: MountPicker?
    @State private var replacing: FolderMount?
    @State private var changedLocation: URL?
    @State private var removal: FolderMount?
    @State private var help = false

    var body: some View {
        List {
            if !store.library.folders.isEmpty {
                Section {
                    ForEach(store.library.folders) { folder in folderRow(folder) }
                } header: {
                    Text("已挂载 · \(store.library.folders.count)").textCase(nil)
                } footer: {
                    Text("下拉刷新全部挂载").font(.footnote).foregroundStyle(.secondary)
                }
            }
        }
        .listStyle(.plain)
        .overlay {
            if store.library.folders.isEmpty {
                ContentUnavailableView {
                    Label("尚未挂载", systemImage: "folder.badge.plus")
                } description: {
                    Text("进入文件夹点「打开」，或选 CBZ、ZIP。若无响应，用兼容导入复制单本。")
                        .foregroundStyle(.shelfCaption)
                } actions: {
                    if store.importing { ProgressView("正在导入") }
                    else if store.indexing { ProgressView("正在扫描") }
                    else { VStack(spacing: 2) { addActions } }
                }
            }
        }
        .navigationTitle("挂载文件夹").compactTitle()
        .toolbar {
            ToolbarItem {
                Button { help = true } label: { Label("挂载说明", systemImage: "info.circle") }
                    .accessibilityIdentifier("mount-help")
                    .tint(.primary)
                    .sheet(isPresented: $help) {
                        MountHelp().presentationDetents([.large])
                    }
            }
            ToolbarItem(placement: .primaryAction) {
                if store.indexing || store.importing { ProgressView().controlSize(.small) }
                else if !store.library.folders.isEmpty {
                    Menu { addActions } label: { Label("添加挂载", systemImage: "plus") }
                        .tint(.primary).accessibilityIdentifier("add-mount")
                }
            }
        }
        .refreshable { await store.refreshFolders(manual: true) }
        .mountPicker($picking) { kind, result in
            switch result {
            case .success(let url):
                if kind.asCopy {
                    Task { await store.importArchiveCopy(url) }
                    return
                }
                let folder = replacing
                if let folder, url.standardizedFileURL.path.cacheID != folder.fingerprint {
                    changedLocation = url
                    return
                }
                mount(url, replacing: folder)
            case .failure(let error):
                if (error as NSError).code != NSUserCancelledError { store.report(error) }
            }
        }
        .alert("挂载位置已更改", isPresented: Binding(
            get: { changedLocation != nil }, set: { if !$0 { changedLocation = nil } }),
            presenting: changedLocation) { url in
                Button("使用新位置") {
                    guard let replacing else { return }
                    Task { await store.indexFolder(url, replacing: replacing) }
                }
                Button("取消", role: .cancel) {}
        } message: { url in
            Text("请确认「\(url.lastPathComponent)」是原来的「\(replacing?.name ?? "")」。同一路径下的作品将沿用已有进度和书签。")
        }
        .confirmationDialog("卸载「\(removal?.name ?? "")」？", isPresented: Binding(
            get: { removal != nil }, set: { if !$0 { removal = nil } }),
            titleVisibility: .visible, presenting: removal) { folder in
                Button("卸载文件夹", role: .destructive) { Task { await store.unmount(folder) } }
                Button("取消", role: .cancel) {}
        } message: { _ in
            Text("将移除书架入口和访问授权。原文件保持不变，重新挂载同一位置时可恢复本机进度和书签。")
        }
    }

    @ViewBuilder private func addAction(_ title: LocalizedStringKey, menu: LocalizedStringKey? = nil,
                                       action: @escaping () -> Void) -> some View {
        if store.library.folders.isEmpty {
            Button(action: action) {
                Text(title)
                    .multilineTextAlignment(.center)
                    .fixedSize(horizontal: false, vertical: true)
                    .frame(minWidth: 44, minHeight: 44)
                    .contentShape(Rectangle())
            }
        } else {
            // The system menu supplies its own item sizing.
            Button(menu ?? title, action: action)
        }
    }

    @ViewBuilder private var addActions: some View {
        addAction("选择文件夹或漫画") { replacing = nil; picking = .add }.accessibilityIdentifier("choose-folder")
        addAction("原位挂载单本") { replacing = nil; picking = .archive }.accessibilityIdentifier("choose-archive")
        #if os(iOS)
        addAction("兼容导入单本", menu: "兼容导入单本（保存副本）") { replacing = nil; picking = .importArchive }
            .accessibilityIdentifier("import-archive-copy")
        addAction("使用本机目录", menu: "使用本机 NHshelf 目录") {
            do {
                let url = store.disk.paths.localComics
                try FileManager.default.createDirectory(at: url, withIntermediateDirectories: true)
                let fingerprint = url.standardizedFileURL.resolvingSymlinksInPath().path.cacheID
                if let existing = store.library.folders.first(where: { $0.fingerprint == fingerprint }) {
                    navigation.path.append(Route.folder(existing.id))
                } else { mount(url) }
            } catch { store.report(error) }
        }.accessibilityIdentifier("use-local-folder")
        #endif
    }

    private func mount(_ url: URL, replacing folder: FolderMount? = nil) {
        Task {
            if await store.indexFolder(url, replacing: folder), folder == nil, let id = store.selectedFolder {
                navigation.path.append(Route.folder(id))
            }
        }
    }

    private func folderRow(_ folder: FolderMount) -> some View {
        HStack(spacing: 8) {
            Button { navigation.path.append(Route.folder(folder.id)) } label: {
                HStack(spacing: 14) {
                    if let id = store.library.folderCovers?[folder.id], let entry = store.library[id], entry.sourceMissing != true {
                        Poster(card: entry.card, radius: 5, pixels: 150).frame(width: 40)
                    } else {
                        Image(systemName: folder.singleArchive == true ? "doc.zipper" : "folder").font(.title2).foregroundStyle(.secondary)
                    }
                    VStack(alignment: .leading, spacing: 4) {
                        Text(folder.name).font(.body.weight(.medium)).lineLimit(2)
                        if store.folderErrors[folder.id] != nil {
                            Text("无法访问，请重新授权").font(.caption).foregroundStyle(.orange)
                        } else {
                            Text("\(folder.count) 本 · \(folder.scanned.formatted(.relative(presentation: .numeric)))更新")
                                .font(.caption).foregroundStyle(.secondary)
                        }
                        if folder.skipped > 0 {
                            Text("跳过 \(folder.skipped) 个超出限制的项目").font(.caption).foregroundStyle(.secondary)
                        }
                    }
                }
                .frame(maxWidth: .infinity, alignment: .leading).contentShape(Rectangle())
            }
            .buttonStyle(.plain).accessibilityIdentifier("mounted-" + folder.name)
            Menu { controls(folder) } label: {
                ShelfIcon("ellipsis", size: 17).foregroundStyle(.secondary)
            }
            .buttonStyle(.borderless).tint(.secondary).disabled(store.indexing)
            .accessibilityLabel("\(folder.name) 的更多操作").accessibilityIdentifier("folder-more-" + folder.name)
        }
        .padding(.vertical, 6)
        .swipeActions(edge: .trailing, allowsFullSwipe: false) {
            Button { replacing = folder; picking = folder.singleArchive == true ? .archive : .directory } label: { Label("重新授权", systemImage: "key") }
                .tint(.indigo).disabled(store.indexing)
            Button(role: .destructive) { removal = folder } label: { Label("卸载", systemImage: "eject") }
                .disabled(store.indexing)
        }
        .swipeActions(edge: .leading) {
            Button { Task { await store.indexFolder(replacing: folder, automatic: true) } } label: {
                Label("刷新", systemImage: "arrow.clockwise")
            }.tint(.blue).disabled(store.indexing)
        }
    }

    @ViewBuilder private func controls(_ folder: FolderMount) -> some View {
        Button { Task { await store.indexFolder(replacing: folder, automatic: true) } } label: {
            Label("刷新", systemImage: "arrow.clockwise")
        }.accessibilityIdentifier("rescan-" + folder.name)
        Button { replacing = folder; picking = folder.singleArchive == true ? .archive : .directory } label: { Label("重新授权", systemImage: "key") }
        Button(role: .destructive) { removal = folder } label: { Label("卸载", systemImage: "eject") }
            .accessibilityIdentifier("unmount-" + folder.name)
    }
}

struct MountedShelf: View {
    @Environment(ShelfStore.self) private var store
    let folderID: String
    @State private var search = ""
    @State private var directory: [String]?
    @State private var choosing = false
    private var folder: FolderMount? { store.library.folders.first { $0.id == folderID } }
    private var directories: [[String]: Int] {
        store.library.entries.values.reduce(into: [:]) { result, entry in
            guard entry.sourceMissing != true, let source = entry.card.mountedSource,
                  source.folder == folderID else { return }
            result[source.parent, default: 0] += 1
        }
    }

    var body: some View {
        let groups = directories
        let matches = store.library.shelf(.device, folder: folderID, query: search, sort: .title, directory: directory)
        ScrollView {
            LazyVStack(alignment: .leading, spacing: 16) {
                if groups.count > 1 {
                    Button { choosing = true } label: {
                        HStack {
                            Text(directory.map(directoryName) ?? "全部目录").lineLimit(1).truncationMode(.head)
                            Image(systemName: "chevron.down").font(.caption)
                            Spacer()
                            Text("\(matches.count) 本").monospacedDigit().foregroundStyle(.secondary)
                        }
                        .font(.subheadline.weight(.medium)).frame(minHeight: 44).contentShape(Rectangle())
                    }
                    .buttonStyle(.plain).padding(.horizontal, 18).accessibilityIdentifier("folder-directories")
                }
                if let problem = store.folderErrors[folderID] {
                    Label(problem, systemImage: "exclamationmark.triangle").foregroundStyle(.orange)
                        .font(.footnote).padding(.horizontal, 18)
                }
                if matches.isEmpty {
                    if search.isEmpty {
                        ContentUnavailableView("暂无作品", systemImage: "folder",
                            description: Text(folder?.fingerprint == store.disk.paths.localComics.standardizedFileURL.resolvingSymlinksInPath().path.cacheID
                                ? "在「文件」的本机位置打开 NHshelf → 漫画，放入图片、CBZ 或 ZIP 后回到此处下拉刷新。"
                                : "在此目录加入图片、CBZ 或 ZIP 后下拉刷新。"))
                    } else { ContentUnavailableView.search(text: search) }
                } else {
                    BookGrid(cards: matches.map(\.card))
                }
            }.padding(.vertical, 12)
        }
        .navigationTitle(folder?.name ?? "文件夹").compactTitle()
        .toolbar { ToolbarItem { LayoutButton().tint(.primary) } }
        .searchable(text: $search, placement: .shelfSearch, prompt: "标题、标签或目录")
        .onChange(of: groups) { _, groups in
            if let directory, groups[directory] == nil || groups.count <= 1 { self.directory = nil }
        }
        .sheet(isPresented: $choosing) {
            DirectorySelection(groups: groups, directory: $directory)
                .presentationDetents([.medium, .large])
        }
        .refreshable { if let folder { await store.indexFolder(replacing: folder, automatic: true) } }
        .followsNavigationPreference()
    }
}

private func directoryName(_ parts: [String]) -> String {
    parts.isEmpty ? "根目录" : parts.joined(separator: " / ")
}

private struct DirectorySelection: View {
    @Environment(\.dismiss) private var dismiss
    let groups: [[String]: Int]
    @Binding var directory: [String]?
    @State private var query = ""

    var body: some View {
        let paths = groups.keys.filter {
            query.isEmpty || directoryName($0).localizedStandardContains(query)
        }.sorted { $0.joined(separator: "/").localizedStandardCompare($1.joined(separator: "/")) == .orderedAscending }
        NavigationStack {
            List {
                if query.isEmpty { row(nil, count: groups.values.reduce(0, +)) }
                ForEach(paths, id: \.self) { path in row(path, count: groups[path] ?? 0) }
            }
            .listStyle(.plain)
            .overlay { if paths.isEmpty && !query.isEmpty { ContentUnavailableView.search(text: query) } }
            .navigationTitle("选择目录").compactTitle()
            .searchable(text: $query, prompt: "搜索目录")
            .toolbar { ToolbarItem(placement: .cancellationAction) { Button("取消") { dismiss() } } }
        }
    }

    private func row(_ path: [String]?, count: Int) -> some View {
        Button {
            directory = path
            dismiss()
        } label: {
            HStack(spacing: 12) {
                Image(systemName: "folder").foregroundStyle(.secondary)
                Text(path.map(directoryName) ?? "全部目录")
                Spacer()
                Text(count.formatted()).monospacedDigit().foregroundStyle(.secondary)
                if directory == path { Image(systemName: "checkmark").foregroundStyle(.tint) }
            }.frame(minHeight: 32).contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .accessibilityAddTraits(directory == path ? [.isSelected] : [])
        .accessibilityIdentifier("directory-" + (path?.joined(separator: "/") ?? "all"))
    }
}
