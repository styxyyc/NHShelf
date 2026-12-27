import SwiftUI
#if os(iOS)
import UIKit
#endif

extension ApplicationIcon {
    @MainActor static var needsReplacement: Bool {
        #if os(iOS)
        guard let name = UIApplication.shared.alternateIconName else { return false }
        return !allCases.contains { $0.alternateName == name }
        #else
        false
        #endif
    }

    @MainActor static var current: Self {
        #if os(iOS)
        resolve(UIApplication.shared.alternateIconName)
        #else
        .original
        #endif
    }

    @MainActor func preview(_ side: CGFloat) -> some View {
        Image("Preview" + rawValue).resizable().interpolation(.high).scaledToFit()
            .frame(width: side, height: side)
            .clipShape(RoundedRectangle(cornerRadius: side * 0.225, style: .continuous))
            .accessibilityHidden(true)
    }
}

struct AppearancePreferences: View {
    @Environment(ShelfStore.self) private var store
    @Environment(\.dynamicTypeSize) private var type
    @State private var icon = ApplicationIcon.current

    var body: some View {
        @Bindable var store = store
        Form {
            Section {
                let choices = Picker("界面主题", selection: $store.options.appearance) {
                    ForEach(["跟随系统", "浅色", "深色"], id: \.self) { Text($0).tag($0) }
                }
                if type.isAccessibilitySize { choices.pickerStyle(.menu) }
                else { choices.pickerStyle(.segmented) }
                palette
                NavigationLink(value: PreferencePane.icons) {
                    HStack {
                        Text("应用图标")
                        Spacer()
                        icon.preview(28)
                        Text(icon.title).foregroundStyle(.secondary)
                    }.frame(minHeight: 34)
                }.accessibilityIdentifier("preferences-icons")
            } header: { Text("主题与图标") }
            Section {
                Picker("启动页", selection: $store.options.startup) {
                    Text("上次停留的栏目").tag(HomeTab?.none)
                    ForEach(HomeTab.allCases, id: \.self) { tab in
                        Label(tab.title, systemImage: tab.icon).tag(Optional(tab))
                    }
                }.tint(.secondary).accessibilityIdentifier("startup-tab")
                Toggle("显示下载角标", isOn: $store.options.showDownloadBadge)
                    .accessibilityIdentifier("badge-toggle")
            }
            Section {
                Toggle("滚动时折叠导航栏", isOn: $store.options.collapseNavigation)
                    .accessibilityIdentifier("collapse-navigation")
                if store.options.collapseNavigation {
                    let position = Picker("折叠后的位置", selection: $store.options.dock) {
                        ForEach(NavigationDock.allCases, id: \.self) { Text($0.rawValue).tag($0) }
                    }
                    if type.isAccessibilitySize { position.pickerStyle(.menu) }
                    else {
                        VStack(alignment: .leading, spacing: 10) {
                            Text("折叠后的位置")
                            position.pickerStyle(.segmented)
                        }.padding(.vertical, 5)
                    }
                }
            } header: {
                Text("导航栏")
            } footer: {
                if !store.options.collapseNavigation {
                    Text("浏览时保持导航栏展开。")
                } else if store.options.dock == .system {
                    Text("跟随系统收放底栏。选择左侧或右侧后，滚动浏览会收起导航栏，在该侧保留一个按钮。")
                } else {
                    Text("轻点角落的按钮展开，长按直接切换栏目。向上回看时也会自动展开。")
                }
            }
        }.onAppear { icon = ApplicationIcon.current }
    }

    private var palette: some View {
        let columns = Array(repeating: GridItem(.flexible(), spacing: 4), count: type.isAccessibilitySize ? 3 : 5)
        return LazyVGrid(columns: columns, spacing: 14) {
            ForEach(ThemeColor.allCases, id: \.self) { color in
                let selected = color == store.options.accent
                Button { store.options.accent = color } label: {
                    VStack(spacing: 7) {
                        Circle().fill(color.color).frame(width: 30, height: 30)
                            .overlay {
                                if selected {
                                    Image(systemName: "checkmark").font(.caption.bold()).foregroundStyle(.white)
                                }
                            }
                        Text(color.rawValue).font(.caption).foregroundStyle(selected ? Color.primary : .secondary)
                    }
                    .frame(maxWidth: .infinity, minHeight: 54).contentShape(Rectangle())
                }
                .buttonStyle(.plain).accessibilityLabel(color.rawValue)
                .accessibilityAddTraits(selected ? .isSelected : [])
                .accessibilityIdentifier("accent-" + color.rawValue)
            }
        }.padding(.vertical, 7)
    }
}

struct IconPreferences: View {
    @Environment(\.scenePhase) private var phase
    @Environment(\.dynamicTypeSize) private var type
    @State private var applied = ApplicationIcon.current
    @State private var draft = ApplicationIcon.current
    @State private var retired = ApplicationIcon.needsReplacement
    @State private var applying = false
    @State private var error: String?

    private var supported: Bool {
        #if os(iOS)
        UIApplication.shared.supportsAlternateIcons
        #else
        false
        #endif
    }

    private var background: Color {
        #if os(iOS)
        Color(uiColor: .systemGroupedBackground)
        #else
        .canvas
        #endif
    }

    var body: some View {
        ScrollView {
            VStack(spacing: 20) {
                VStack(spacing: 9) {
                    draft.preview(128)
                        .shadow(color: .black.opacity(0.12), radius: 10, y: 6)
                        .padding(.bottom, 6)
                    Text(draft.title).font(.title3.bold()).accessibilityIdentifier("icon-preview")
                    Label(retired ? "旧配色已下架，请应用新图标" : applied == draft ? "正在使用" : "当前使用 · " + applied.title,
                          systemImage: applied == draft && !retired ? "checkmark.circle.fill" : "iphone")
                        .font(.subheadline).foregroundStyle(.secondary)
                        .accessibilityElement(children: .combine)
                        .accessibilityIdentifier("icon-status")
                        .accessibilityValue(applied.rawValue)
                }.padding(.top, 12)
                styles
                VStack(spacing: 10) {
                    if let error { Text(error).foregroundStyle(.red).font(.subheadline) }
                    Button(action: apply) {
                        HStack {
                            if applying { ProgressView().controlSize(.small) }
                            Text("应用图标").font(.headline)
                        }.frame(maxWidth: .infinity, minHeight: 36)
                    }
                    .primaryShelfButton()
                    .disabled(!supported || (applied == draft && !retired) || applying)
                    .accessibilityIdentifier("icon-apply")
                    Button("恢复默认图标") { draft = .original; error = nil }
                        .frame(minHeight: 44).disabled(draft == .original || applying)
                        .accessibilityIdentifier("icon-default")
                    Text(supported ? "点击“应用图标”后更换。主屏幕外观由系统控制。" : "当前设备不支持更换应用图标。")
                        .font(.footnote).foregroundStyle(.secondary)
                }
            }
            .multilineTextAlignment(.center)
            .frame(maxWidth: 560).padding(.horizontal, 18).padding(.vertical, 12)
            .frame(maxWidth: .infinity)
        }
        .background(background)
        .onAppear { applied = .current; draft = applied; retired = ApplicationIcon.needsReplacement }
        .onChange(of: phase) { _, phase in
            if phase == .active && !applying {
                let fresh = ApplicationIcon.current
                retired = ApplicationIcon.needsReplacement
                if applied != fresh { applied = fresh; draft = fresh }
            }
        }
    }

    private var styles: some View {
        let items = IconStyle.allCases
        let count = type.isAccessibilitySize ? 2 : type >= .xLarge ? 3 : items.count
        return VStack(alignment: .leading, spacing: 14) {
            Text("样式").font(.headline).padding(.leading, 4)
            LazyVGrid(columns: Array(repeating: GridItem(.flexible(), spacing: 6), count: count), spacing: 16) {
                ForEach(items, id: \.self) { item in
                    let active = draft.style == item
                    let artwork = ApplicationIcon(style: item)
                    Button {
                        draft.style = item
                        error = nil
                    } label: {
                        VStack(spacing: 10) {
                            Image("Preview" + artwork.rawValue).resizable().interpolation(.high).scaledToFit()
                                .frame(maxWidth: 68)
                                .clipShape(RoundedRectangle(cornerRadius: 12, style: .continuous))
                                .overlay {
                                    if active {
                                        RoundedRectangle(cornerRadius: 15, style: .continuous)
                                            .stroke(.tint, lineWidth: 2.5).padding(-4)
                                    }
                                }
                                .overlay(alignment: .bottomTrailing) {
                                    if active {
                                        Image(systemName: "checkmark.circle.fill").font(.system(size: 17, weight: .bold))
                                            .symbolRenderingMode(.palette).foregroundStyle(.white, .tint)
                                            .background(.background, in: Circle()).padding(-5)
                                    }
                                }
                                .padding(.horizontal, 5)
                            Text(item.rawValue).font(.caption).fontWeight(active ? .semibold : .regular)
                                .foregroundStyle(active ? Color.primary : .secondary)
                                .fixedSize(horizontal: false, vertical: true)
                        }
                        .frame(maxWidth: .infinity, minHeight: 48).contentShape(Rectangle())
                    }
                    .buttonStyle(.plain).disabled(applying)
                    .accessibilityLabel(item.rawValue).accessibilityValue(artwork.rawValue)
                    .accessibilityAddTraits(active ? .isSelected : [])
                    .accessibilityIdentifier("icon-style-" + item.key)
                }
            }
        }
        .padding(.horizontal, 12).padding(.vertical, 16)
        .background(.background, in: RoundedRectangle(cornerRadius: 22, style: .continuous))
    }

    private func apply() {
        #if os(iOS)
        guard supported, !applying, applied != draft || retired else { return }
        let requested = draft
        applying = true
        error = nil
        Task {
            defer { applied = .current; retired = ApplicationIcon.needsReplacement; applying = false }
            do { try await UIApplication.shared.setAlternateIconName(requested.alternateName) }
            catch { self.error = "未能更换图标，请稍后再试。" }
        }
        #endif
    }
}

struct BrowsingPreferences: View {
    @Environment(ShelfStore.self) private var store
    var body: some View {
        @Bindable var store = store
        Form {
            Section {
                CoverLayoutPicker()
                Picker("书架排序", selection: $store.options.shelfSort) {
                    ForEach(ShelfSort.allCases, id: \.self) { Text($0.rawValue).tag($0) }
                }
                Toggle("发现中显示继续阅读", isOn: $store.options.continueReading)
                    .accessibilityIdentifier("browse-continue")
                if store.options.continueReading {
                    Toggle("用上次阅读页作缩略图", isOn: Binding(get: { store.options.useLastPage == true },
                                                     set: { store.options.useLastPage = $0 }))
                }
            }
            Section {
                Toggle("标题最多两行", isOn: $store.options.twoLineTitles)
                Toggle("显示作者、格式或页数", isOn: $store.options.showMetadata)
                Toggle("封面显示语言", isOn: $store.options.showLanguage).accessibilityIdentifier("browse-language")
                Toggle("显示收藏按钮", isOn: $store.options.showHeart).accessibilityIdentifier("browse-heart")
                Toggle("显示进度和状态", isOn: $store.options.showProgress)
                Toggle("淡化已读作品", isOn: Binding(get: { store.options.dimFinished == true },
                                                set: { store.options.dimFinished = $0 }))
            } header: { Text("作品信息") }
            Section {
                Toggle("轻点封面直接阅读", isOn: $store.options.coverOpensReader)
                    .accessibilityIdentifier("browse-open")
                Toggle("详情页默认展开全部标签", isOn: $store.options.expandDetailTags)
                    .accessibilityIdentifier("browse-detail-tags")
            } footer: {
                Text("长按封面始终可以查看详情。默认只显示作者和语言，其他标签可在详情页展开。")
            }
        }
    }
}
