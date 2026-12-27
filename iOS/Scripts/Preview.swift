import SwiftUI
import ImageIO

// NSProgressIndicator is not a drawable view for ImageRenderer. This style
// is used only by the command-line illustrations, never by the iOS target.
private struct StudyProgress: ProgressViewStyle {
    func makeBody(configuration: Configuration) -> some View {
        GeometryReader { bounds in
            Capsule().fill(.secondary.opacity(0.24))
                .overlay(alignment: .leading) {
                    Capsule().fill(.tint).frame(width: bounds.size.width * (configuration.fractionCompleted ?? 0))
                }
        }.frame(height: 4)
    }
}

// Offline composition check on macOS. Only the frame and navigation chrome
// here are illustrative. Runtime tab bars and navigation are supplied by iOS.
struct StudyChrome: View {
    let name: String
    let icons: [String]

    var body: some View {
        HStack(spacing: 10) {
            if name == "发现" {
                HStack(spacing: 3) {
                    ShelfIcon("tag")
                    ShelfIcon("trophy.fill").foregroundStyle(.tint)
                }.background(.primary.opacity(0.065), in: Capsule())
            }
            Spacer()
            ForEach(icons, id: \.self) { icon in
                ShelfIcon(icon).background(.primary.opacity(0.065), in: Circle())
            }
        }
        .overlay { Text(name).font(.headline) }
        .padding(.horizontal, 18)
    }
}

struct StudyTabs: View {
    let selected: Int
    var body: some View {
        let names = ["发现","探索","书架","下载","我的"]
        let icons = ["safari","sparkles","books.vertical","arrow.down.circle","person.crop.circle"]
        HStack(spacing: 0) {
            ForEach(names.indices, id: \.self) { n in
                VStack(spacing: 3) {
                    Image(systemName: icons[n]).font(.system(size: 21, weight: .medium))
                    Text(names[n]).font(.system(size: 11, weight: .medium))
                }
                .frame(maxWidth: .infinity, minHeight: 52)
                .foregroundStyle(selected == n ? Color.shelfRed : .primary)
                .background(selected == n ? Color.primary.opacity(0.07) : .clear, in: Capsule())
            }
        }
        .padding(5)
        .background(Color.canvas.opacity(0.94), in: Capsule())
        .overlay { Capsule().strokeBorder(.primary.opacity(0.12), lineWidth: 0.7) }
        .shadow(color: .black.opacity(0.18), radius: 18, y: 4)
        .padding(.horizontal, 18).padding(.bottom, 18)
    }
}

struct StudyShelf: View {
    @Environment(\.colorScheme) private var scheme
    @Environment(ShelfStore.self) private var store
    var body: some View {
        let items = Array(DemoCatalog.all.dropFirst().prefix(9))
        VStack(alignment: .leading, spacing: 0) {
            StudyChrome(name: "发现", icons: ["magnifyingglass", "line.3.horizontal.decrease"])
                .padding(.bottom, 22)
            VStack(alignment: .leading, spacing: 12) {
                Text("继续阅读").font(.system(size: 22, weight: .bold))
                if let first = store.library.items(.active).first {
                    ContinueTile(entry: first)
                }
                HStack(alignment: .center) {
                    Text("最新上架").font(.system(size: 22, weight: .bold))
                    Image(systemName: "chevron.down").font(.headline).foregroundStyle(.secondary)
                    Spacer()
                    Image(systemName: "square.grid.3x3").font(.system(size: 18)).foregroundStyle(.secondary)
                }.padding(.top, 14)
                ForEach(0..<3, id: \.self) { row in
                    HStack(spacing: 14) {
                        ForEach((3 * row)..<(3 * row + 3), id: \.self) { n in
                            let card = items[n]
                            CoverTile(card: card).overlay(alignment: .topTrailing) {
                                FavoriteButton(card: card, overCover: true).buttonStyle(.plain)
                            }
                        }
                    }
                    .padding(.bottom, 7)
                }
            }.padding(.horizontal, 18)
        }
        .padding(.top, 50)
        .fixedSize(horizontal: false, vertical: true)
        .frame(width: 440, height: 956, alignment: .topLeading)
        .background(scheme == .light ? Color(white:0.985) : Color(white:0.055))
        .overlay(alignment: .bottom) { StudyTabs(selected: 0) }
        .clipped()
    }
}

struct StudyReader: View {
    let book = DemoCatalog.book(0)
    var landscape = false
    var pad = false
    var body: some View {
        ZStack {
            Color.black
            HStack(spacing: 0) {
                ArtworkView(source: .bundled(12), pixels: 1536, mode: .fit)
                if landscape { ArtworkView(source: .bundled(13), pixels: 1536, mode: .fit) }
            }.aspectRatio(landscape ? 4.0 / 3 : 2.0 / 3, contentMode: .fit)
            VStack {
                ReaderHeader(card: book.card, marked: true, close: {}, mark: {},
                             menu: [PageAction(.bookmark, "移除书签", "bookmark.fill", perform: {})], number: 2)
                    .padding(.horizontal, 18)
                    .padding(.top, pad ? 30 : (landscape ? 10 : 54))
                    .background(LinearGradient(colors: [.black.opacity(0.36), .clear], startPoint: .top, endPoint: .bottom))
                Spacer()
                if !landscape || pad {
                    HStack(spacing: 6) {
                        ForEach(book.pages) { p in
                            ThumbTile(page: p, selected: p.number == 2 || (pad && p.number == 3), bookmarked: p.number == 2)
                        }
                    }.frame(height: 62)
                }
                if !landscape || pad {
                    // ImageRenderer cannot render AppKit-backed sliders. The
                    // interactive reader always uses the native SwiftUI Slider.
                    GeometryReader { bounds in
                        let width = bounds.size.width / 3
                        ZStack(alignment: .leading) {
                            Capsule().fill(.white.opacity(0.28)).frame(height: 4)
                            Capsule().fill(.white).frame(width: width, height: 4)
                            Circle().fill(.white).frame(width: 16, height: 16).offset(x: width - 8)
                        }
                    }.frame(maxWidth: 450, maxHeight: 16).padding(.horizontal, 28)
                }
                ReaderControls(card: book.card, label: landscape ? "2–3 / 4" : "2 / 4",
                               settings: .constant(ReaderSettings()), pages: {}, jump: {}, configure: {})
                    .frame(maxWidth: 480).padding(.horizontal, 16).padding(.bottom, landscape ? 12 : 32)
            }
        }.clipped()
    }
}

private struct StudyPreviewHeader: View {
    var body: some View {
        HStack {
            Text("预览").font(.title2.bold())
            Image(systemName: "chevron.right").font(.footnote.bold()).foregroundStyle(.secondary)
            Spacer()
            Label("展开全部", systemImage: "chevron.down").font(.subheadline).foregroundStyle(.tint)
        }
        .padding(.horizontal, 18)
    }
}

struct StudyDetail: View {
    let book = DemoCatalog.book(0)
    var body: some View {
        VStack(alignment: .leading, spacing: 16) {
            HStack {
                ShelfIcon("chevron.left").background(.primary.opacity(0.065), in: Circle())
                Spacer()
                ShelfIcon("ellipsis").background(.primary.opacity(0.065), in: Circle())
            }.padding(.horizontal, 18).padding(.top, 45)
            DetailHero(card: book.card, book: book)
            TagRows(card: book.card, detail: true).padding(.horizontal, 18)
            StudyPreviewHeader()
            HStack(spacing: 10) {
                ForEach(book.pages) { page in
                    ArtworkView(source: page.thumbnail, pixels: 384).frame(width: 92, height: 132)
                        .clipShape(RoundedRectangle(cornerRadius: 7, style: .continuous))
                }
            }.padding(.horizontal, 18)
            Text("相关作品").font(.system(size: 22, weight: .bold)).padding(.horizontal, 18)
            HStack(spacing: 14) {
                ForEach(book.related.prefix(3)) { card in CoverTile(card: card) }
            }.padding(.horizontal, 18)
        }
        .fixedSize(horizontal: false, vertical: true)
        .frame(width: 440, height: 956, alignment: .topLeading)
        .background(Color(white:0.985))
        .overlay(alignment: .bottom) { StudyTabs(selected: 0) }.clipped()
    }
}

struct StudyTablet: View {
    @Environment(ShelfStore.self) private var store
    let details: Bool

    var body: some View {
        HStack(spacing: 0) {
            VStack(alignment: .leading, spacing: 7) {
                HStack(spacing: 10) {
                    Image(systemName: "books.vertical.fill").foregroundStyle(.white)
                        .frame(width: 32, height: 32)
                        .background(Color.shelfRed, in: RoundedRectangle(cornerRadius: 8))
                    Text("NHshelf").font(.system(size: 22, weight: .bold))
                }.padding(.bottom, 18).padding(.leading, 8)
                ForEach(0..<5, id: \.self) { n in
                    let names = ["发现", "探索", "书架", "下载", "我的"]
                    let symbols = ["safari", "sparkles", "books.vertical", "arrow.down.circle", "person.crop.circle"]
                    HStack(spacing: 15) {
                        Image(systemName: symbols[n]).foregroundStyle(Color.shelfRed).frame(width: 24)
                        Text(names[n])
                        Spacer()
                    }.font(.system(size: 17, weight: n == 0 ? .semibold : .medium))
                    .padding(.horizontal, 12).frame(height: 46)
                    .background(n == 0 ? Color.primary.opacity(0.07) : .clear, in: Capsule())
                }
                Spacer()
            }
            .padding(.horizontal, 16).padding(.top, 28)
            .frame(width: 228).background(Color(white: 0.95), in: RoundedRectangle(cornerRadius: 26))
            .padding(10)
            VStack(alignment: .leading, spacing: 20) {
                StudyChrome(name: details ? "" : "发现", icons: details ? ["ellipsis"] : ["magnifyingglass", "line.3.horizontal.decrease"])
                    .padding(.top, 34)
                    .overlay(alignment: .bottomLeading) {
                        if details { ShelfIcon("chevron.left").background(.primary.opacity(0.06), in: Circle()).padding(.leading, 18) }
                    }
                if details {
                    let book = DemoCatalog.book(0)
                    DetailHero(card: book.card, book: book)
                    TagRows(card: book.card, detail: true).padding(.horizontal, 18)
                    StudyPreviewHeader()
                    HStack(spacing: 12) {
                        ForEach(book.pages) { page in
                            ArtworkView(source: page.thumbnail, pixels: 384).frame(width: 92, height: 132)
                                .clipShape(RoundedRectangle(cornerRadius: 7, style: .continuous))
                        }
                    }.padding(.horizontal, 18)
                    Text("相关作品").font(.system(size: 22, weight: .bold)).padding(.horizontal, 18)
                } else {
                    Text("继续阅读").font(.system(size: 22, weight: .bold)).padding(.horizontal, 18)
                    HStack(spacing: 14) {
                        ForEach(store.library.items(.active), id: \.card.id) { entry in
                            ContinueTile(entry: entry)
                        }
                    }.padding(.horizontal, 18)
                    Text("最新上架  ⌄").font(.system(size: 22, weight: .bold)).padding(.horizontal, 18)
                }
                ForEach(0..<2, id: \.self) { row in
                    HStack(alignment: .top, spacing: 14) {
                        ForEach(0..<6, id: \.self) { col in
                            let card = DemoCatalog.card((row * 6 + col + 1) % 12)
                            CoverTile(card: card).overlay(alignment: .topTrailing) {
                                FavoriteButton(card: card, overCover: true).buttonStyle(.plain)
                            }
                        }
                    }.padding(.horizontal, 18)
                }
            }
            .fixedSize(horizontal: false, vertical: true)
            .frame(width: 924, height: 820, alignment: .top)
            .padding(.trailing, 8)
        }.frame(width:1180, height:820,alignment: .topLeading).background(Color(white: 0.97)).environment(\.shelfWide, true)
    }
}


@main struct PreviewOutput {
    @MainActor static func main() throws {
        let fm = FileManager.default
        let root = fm.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? fm.removeItem(at:root) }
        let paths = Paths(profile:.demo,sandbox:root)
        try paths.prepare()
        let store = ShelfStore(profile:.demo,service:DemoCatalog(),disk:DiskShelf(paths:paths),
                               library:DemoCatalog.initialLibrary)

        func save(_ view: some View, name: String, width: CGFloat = 440, height: CGFloat = 956,
                  scheme: ColorScheme = .light) throws {
            let renderer = ImageRenderer(content: view.frame(width: width, height: height)
                .progressViewStyle(StudyProgress())
                .foregroundStyle(scheme == .light ? Color(white:0.075) : Color(white:0.96)).environment(store).environment(BookNavigation()).environment(\.colorScheme, scheme)
                .environment(\.locale, Locale(identifier: "zh_Hans_CN")).tint(.shelfRed))
            renderer.scale = name.hasPrefix("iPad") ? 1 : 2
            guard let image = renderer.cgImage else { throw ShelfError.invalidImage }
            let directory = CommandLine.arguments.dropFirst().first ?? "Docs/Previews"
            let url = URL(fileURLWithPath: directory).appendingPathComponent("\(name).png")
            let png = try PictureCodec.png(image)
            // Every study includes full-color art. A blank ImageRenderer surface
            // compresses to a few kilobytes, even at 2x.
            guard png.count > 100_000 else { throw ShelfError.invalidImage }
            try png.write(to: url, options: .atomic)
            print("PASS  \(name) · \(image.width)×\(image.height)")
        }
        try save(StudyTablet(details: false), name: "iPad-Discover", width: 1180, height: 820)
        try save(StudyTablet(details: true), name: "iPad-Detail", width: 1180, height: 820)
        try save(StudyReader(landscape: true, pad: true), name: "iPad-Reader", width: 1180, height: 820, scheme: .dark)
        try save(StudyReader(), name: "iPad-Narrow", width: 410, height: 820, scheme: .dark)
        try save(StudyReader(), name: "Reader", scheme: .dark)
        try save(StudyReader(landscape: true), name: "Reader-Landscape", width: 956, height: 440, scheme: .dark)
        try save(StudyDetail(), name: "Detail")
        try save(StudyShelf(), name: "Discover")
        try save(StudyShelf(), name: "Discover-Dark", scheme: .dark)
    }
}
