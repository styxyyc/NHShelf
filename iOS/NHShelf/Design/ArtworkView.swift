import SwiftUI

#if os(macOS)
/// Used only by the offline SwiftUI layout renderer. iOS always uses ImagePipeline.
@MainActor enum RenderSamples {
    static var images: [Int: CGImage] = [:]
    static func bitmap(_ artwork: Artwork) -> CGImage? {
        guard case .bundled(let number) = artwork else { return nil }
        if let value = images[number] { return value }
        guard let data = try? SampleArt.bundled.data(number),
              let value = try? PictureCodec.decode(data, pixels: 1536) else { return nil }
        images[number] = value
        return value
    }
}
#endif

struct ArtworkView: View {
    @Environment(ShelfStore.self) private var store
    let source: Artwork
    var pixels = 640
    var mode: ContentMode = .fill
    var reader = false
    var exploreRequest: ExploreCoverRequest?
    @State private var rendered: CGImage?
    @State private var shown: Artwork?
    @State private var failed = false
    @State private var cloud = false
    @State private var retry = 0

    private struct Token: Hashable {
        let source: Artwork
        let pixels: Int
        let retry: Int
    }

    private var bitmap: CGImage? {
        #if os(macOS)
        RenderSamples.bitmap(source)
        #else
        shown == source ? rendered : nil
        #endif
    }

    var body: some View {
        GeometryReader { proxy in
            ZStack {
                if let image = bitmap {
                    Image(decorative: image, scale: 1)
                        .resizable()
                        .interpolation(.high)
                        .aspectRatio(contentMode: mode)
                        .frame(width: proxy.size.width, height: proxy.size.height)
                } else if failed {
                    if reader {
                        Button { retry += 1 } label: { Label("重试", systemImage: "arrow.clockwise") }
                            .buttonStyle(.bordered)
                    } else {
                        Image(systemName: cloud ? "icloud.and.arrow.down" : "photo").foregroundStyle(.secondary)
                    }
                } else if reader {
                    ProgressView().controlSize(.small)
                } else {
                    Rectangle().fill(.secondary.opacity(0.09))
                }
            }
            .frame(width: proxy.size.width, height: proxy.size.height)
            .clipped()
        }
        .task(id: Token(source: source, pixels: pixels, retry: retry), priority: reader ? .userInitiated : .medium) {
            failed = false
            if !reader, pixels == 1024, case .remote(_, true) = source, shown != source {
                // Reuse the decoded grid/list poster until the detail variant is ready.
                for size in [1100, 640, 240] {
                    if let preview = await store.images.cachedCover(source, pixels: size), !Task.isCancelled {
                        rendered = preview
                        shown = source
                        break
                    }
                }
            }
            do {
                let image: CGImage
                if let exploreRequest {
                    image = try await exploreRequest.picture(source, pixels: pixels, in: store.images)
                } else {
                    image = try await store.images.picture(source, pixels: pixels, intent: reader ? .reader : .artwork)
                }
                try Task.checkCancellation()
                rendered = image
                shown = source
            } catch { if !Task.isCancelled { cloud = error as? ShelfError == .cloudOnly; failed = true } }
        }
        .onDisappear { rendered = nil; shown = nil }
    }
}

/// A missing remote thumbnail used to fetch an entire original for every
/// visible cell in the strip and grid. Keep a tappable page placeholder instead.
struct PageThumbnail: View {
    let page: ComicPage
    let pixels: Int
    var body: some View {
        if case .remote(_, false) = page.thumbnail {
            Rectangle().fill(.secondary.opacity(0.22))
                .overlay { Text("\(page.number)").font(.caption.monospacedDigit()).foregroundStyle(.secondary) }
        } else {
            ArtworkView(source: page.thumbnail, pixels: pixels)
        }
    }
}

/// Render the bundled artwork directly even if the regional emoji is missing
/// from the device font. Assets are small enough to work without network access.
struct LanguageFlag: View {
    let region: String
    var width: CGFloat = 21
    var body: some View {
        let shape = RoundedRectangle(cornerRadius: width * 0.11, style: .continuous)
        Image("Flag-" + region).renderingMode(.original).resizable().interpolation(.high)
            .frame(width: width, height: width * 2 / 3)
            .clipShape(shape)
            .overlay { shape.strokeBorder(.primary.opacity(0.15), lineWidth: 0.5) }
            .accessibilityHidden(true)
    }
}

private struct CoverLanguages: View {
    let marks: [LanguageMark]
    let small: Bool
    @ScaledMetric(relativeTo: .body) private var caption: CGFloat = 11
    var body: some View {
        HStack(spacing: small ? 2 : 3) {
            ForEach(Array(marks.prefix(2).enumerated()), id: \.offset) { _, mark in
                if let region = mark.region {
                    LanguageFlag(region: region, width: small ? 15 : 21)
                        .shadow(color: .black.opacity(0.48), radius: 2, y: 1)
                } else {
                    // 52pt and 62pt posters still need both characters at AX5.
                    // Reserve a dark backing even on a pale or busy illustration.
                    Text(mark.label)
                        .font(.system(size: caption, weight: .semibold))
                        .lineLimit(1).minimumScaleFactor(0.5)
                        .padding(.horizontal, small ? 3 : 6).padding(.vertical, small ? 2 : 3)
                        .background(Color(white: 0.11), in: RoundedRectangle(cornerRadius: small ? 4 : 6))
                }
            }
            if marks.count > 2 {
                Image(systemName: "plus").font(.system(size: small ? 8 : 10, weight: .bold))
                    .shadow(color: .black, radius: 2)
            }
        }
        .foregroundStyle(.white).padding(small ? 4 : 7)
        .allowsHitTesting(false)
    }
}

struct Poster: View {
    @Environment(ShelfStore.self) private var store
    var card: Card
    var radius: CGFloat = 10
    var pixels = 640
    var exploreRequest: ExploreCoverRequest?
    var dimmed = false

    var body: some View {
        ArtworkView(source: store.artwork(for: card), pixels: pixels, exploreRequest: exploreRequest)
            .opacity(dimmed ? 0.56 : 1)
            .aspectRatio(0.72, contentMode: .fit)
            .clipShape(RoundedRectangle(cornerRadius: radius, style: .continuous))
            .overlay {
                RoundedRectangle(cornerRadius: radius, style: .continuous)
                    .strokeBorder(.primary.opacity(0.06), lineWidth: 0.5)
            }
            .overlay(alignment: .topLeading) {
                if store.options.showLanguage {
                    let marks = card.languageMarks
                    if !marks.isEmpty { CoverLanguages(marks: marks, small: radius <= 7) }
                }
            }
            .accessibilityHidden(true)
    }
}

struct FavoriteButton: View {
    @Environment(ShelfStore.self) private var store
    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    var card: Card
    var overCover = false
    var body: some View {
        let selected = store.isFavorite(card.id)
        Button { store.heart(card) } label: {
            ShelfIcon(selected ? "heart.fill" : "heart", size: overCover ? 16 : 18)
                .foregroundStyle(selected ? Color.shelfRed : (overCover ? .white : .primary))
                .shadow(color: overCover ? .black.opacity(0.45) : .clear, radius: 3, y: 1)
                .symbolEffect(.bounce, value: reduceMotion ? false : selected)
        }
        .accessibilityLabel(selected ? "取消收藏" : "收藏")
        .accessibilityValue(store.favoritePending(card.id) ? "正在确认" : "")
        .accessibilityIdentifier("heart-\(card.id.key)")
        .disabled(store.favoritePending(card.id))
    }
}

struct DownloadButton: View {
    @Environment(ShelfStore.self) private var store
    let card: Card
    var body: some View {
        let saved = store.collection[card.id]?.downloaded == true
        let partial = store.collection[card.id]?.offline != nil
        let transfer = store.collection.transfers.first { $0.id == card.id }
        let mounted = card.id.folder != nil
        Button {
            if card.id.isImport { store.select(.downloads) }
            else { store.enqueue(card) }
        } label: {
            ShelfIcon(mounted ? "folder.fill" : saved || transfer == nil ? "arrow.down.to.line" : "clock")
                .overlay(alignment: .topTrailing) {
                    if saved && !mounted {
                        Image(systemName: "checkmark.circle.fill")
                            .font(.system(size: 13, weight: .semibold))
                            .symbolRenderingMode(.palette)
                            .foregroundStyle(.white, store.options.accent.color)
                            .padding(3)
                            .accessibilityHidden(true)
                    }
                }
        }
        .accessibilityLabel(mounted ? "已挂载" : saved ? "已下载" : transfer != nil ? "已加入下载" : partial ? (card.id.isImport ? "检查导入副本" : "补全整本") : "下载")
        .accessibilityIdentifier("download-\(card.id.key)")
        .disabled(mounted || saved || transfer != nil)
    }
}
