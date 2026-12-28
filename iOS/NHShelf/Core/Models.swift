import Foundation

/// IDs from the service, bundled illustrations and local files can never collide.
enum BookID: Hashable, Codable, Sendable {
    case site(Int)
    case sample(Int)
    case local(UUID)
    case mounted(folder: String, item: String)

    var key: String {
        switch self {
        case .site(let number): "site-\(number)"
        case .sample(let number): "sample-\(number)"
        case .local(let uuid): "local-\(uuid.uuidString)"
        case .mounted(let folder, let item): "mounted-\(folder)-\(item)"
        }
    }

    var isImport: Bool {
        if case .local = self { return true }
        return false
    }

    var folder: String? {
        if case .mounted(let folder, _) = self { return folder }
        return nil
    }

    var remote: Int? {
        if case .site(let number) = self { return number }
        return nil
    }
}

enum Artwork: Codable, Hashable, Sendable {
    case bundled(Int)
    case remote(path: String, thumbnail: Bool)
    case stored(BookID, Int)
    case mounted(MountedSource, Int)
    var isStoredPage: Bool { if case .stored = self { true } else { false } }
}

struct Tag: Identifiable, Hashable, Codable, Sendable {
    let id: Int
    let type: String
    let name: String
    var count: Int?

    var siteQuery: String? {
        let field = switch type {
        case "series": "parody"
        case "publisher": "group"
        default: type
        }
        guard TagGroup(rawValue: field) != nil else { return nil }
        let language = ExploreLanguage.identifier(for: languageMark?.name).flatMap { Self.languageNames[$0] }
        let term = (language ?? name).lowercased().split(whereSeparator: \.isWhitespace).joined(separator: " ")
        guard !term.isEmpty, term.count <= 160, !term.contains("\""), !term.contains("\\"),
              !term.contains("://") else { return nil }
        return "\(field):\"\(term)\""
    }

    /// List endpoints return IDs only. A translation marker isn't a language.
    static let languageNames = [
        6346: "japanese", 168289: "japanese", 29963: "chinese", 12227: "english",
        165194: "textless", 165826: "textless narrative", 17249: "translated",
        145695: "ukrainian", 160067: "hebrew", 141693: "arabic", 171739: "sanskrit",
        163209: "khmer", 158626: "romanian", 156976: "greek", 145530: "turkish", 142066: "czech"
    ]
}

enum TagGroup: String, CaseIterable, Sendable {
    case tag, artist, group, category, parody, character, language
    static let detailOrder: [Self] = [.artist, .group, .category, .parody, .character, .language, .tag]
    var title: String {
        switch self {
        case .tag: "标签"
        case .artist: "作者"
        case .group: "组别"
        case .category: "类型"
        case .parody: "原作"
        case .character: "角色"
        case .language: "语言"
        }
    }
}

struct TagSection: Identifiable, Equatable, Sendable {
    let id: String
    var tags: [Tag]
    var title: String {
        if id == "series" { return "系列" }
        if id == "publisher" { return "出版" }
        return TagGroup(rawValue: id)?.title ?? "其他"
    }
}

struct TagPage: Codable, Sendable {
    let result: [Tag]
    let numPages: Int
    var perPage: Int?
}

struct Card: Identifiable, Hashable, Codable, Sendable {
    var id: BookID
    var title: String
    var original: String?
    var cover: Artwork
    var pageCount: Int
    var favorites: Int = 0
    var tagIDs: [Int] = []
    var tags: [Tag] = []
    var uploadDate: Date?
    var scanlator: String?
    var mediaID: String?
    // A local copy retains its own identity and reading history.
    var archiveIndexed: Bool?
    var sourceGalleryID: Int?
    var contentKey: String?
    var archiveKey: String?
    var fileIdentity: String?
    var definition: String?
    var volume: String?
    var galleryNumber: Int? {
        if let number = id.remote { return number }
        guard id.onDeviceOnly else { return nil }
        return sourceGalleryID ?? Lookup.filenameID(title)
    }
    var hasFavoriteCount: Bool?
    var chineseScript: ChineseScript?

    var tagSections: [TagSection] {
        var seen = Set<Int>()
        let validLocal = id.isImport || id.folder != nil
        let order = TagGroup.detailOrder.map(\.rawValue) + ["series", "publisher", "other"]
        let byGroup = Dictionary(grouping: (tags.filter { $0.type != "language" } + languageTags).filter {
            (validLocal ? $0.id < 0 : $0.id > 0) &&
                !$0.name.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty && seen.insert($0.id).inserted
        }) { tag in
            let type = tag.type.lowercased()
            return order.contains(type) ? type : "other"
        }
        return order.compactMap { group in
            byGroup[group].map { TagSection(id: group, tags: $0) }
        }
    }

    var mountedSource: MountedSource? {
        if case .mounted(let source, _) = cover { return source }
        return nil
    }

    var author: String? {
        tags.first { $0.type == "artist" }?.name ?? tags.first { $0.type == "group" }?.name
    }
    var languageTags: [Tag] {
        var all = tags.filter { $0.type == "language" && !$0.name.isEmpty }
        if id.remote != nil {
            for number in tagIDs where !all.contains(where: { $0.id == number }) {
                if let name = Tag.languageNames[number] { all.append(Tag(id: number, type: "language", name: name)) }
            }
        }
        var seen = Set<LanguageMark>()
        return all.filter { tag in
            guard let mark = tag.languageMark else { return false }
            return seen.insert(mark).inserted
        }
    }
    var languages: [String] {
        var seen = Set<String>()
        return languageTags.map(\.localized).filter { $0 != "译本" && seen.insert($0).inserted }
    }
    var pageLabel: String { pageCount > 0 ? "\(pageCount) 页" : "" }
    var caption: String {
        let credit = author ?? languageMarks.first.flatMap { $0.region == nil ? $0.label : nil }
        return [credit, pageLabel].compactMap { $0 }.filter { !$0.isEmpty }.joined(separator: " · ")
    }
    var tagsComplete: Bool {
        Set(tagIDs).isSubset(of: Set(tags.map(\.id)))
    }
}

struct ComicPage: Identifiable, Codable, Hashable, Sendable {
    let number: Int
    let width: Int
    let height: Int
    let image: Artwork
    let thumbnail: Artwork
    var offlineMissing: Bool?
    var id: Int { number }
    var landscape: Bool { width > height }
    var aspect: Double { Double(max(width, 1)) / Double(max(height, 1)) }
}

struct Book: Identifiable, Hashable, Codable, Sendable {
    var card: Card
    var pages: [ComicPage]
    var related: [Card] = []
    var favorited: Bool?
    var id: BookID { card.id }

    func checked(for id: BookID) throws -> Book {
        guard self.id == id, (1...Limits.pageCount).contains(pages.count),
              card.pageCount == pages.count, pages.enumerated().allSatisfy({ offset, page in
                  page.number == offset + 1 && page.width > 0 && page.height > 0
              }) else { throw ShelfError.invalidBook }
        return self
    }
}

enum Chart: String, Hashable, Codable, Sendable, CaseIterable {
    case today = "popular-today", week = "popular-week", month = "popular-month", all = "popular"

    var title: String {
        switch self {
        case .today: "日榜"
        case .week: "周榜"
        case .month: "月榜"
        case .all: "总榜"
        }
    }
}

enum Feed: Hashable, Codable, Sendable {
    case latest, popular, search(String), tagged(Tag), related(Int), favorites
    case chart(Chart, language: Int?), topic(Int, byPopularity: Bool)

    var chart: Chart? {
        if case .chart(let value, _) = self { return value }
        return nil
    }
}

struct ShelfPage: Codable, Sendable {
    var items: [Card]
    var pageCount: Int
    var total: Int?
    // Position belongs to a particular chart response, never to the book itself.
    var ranks: [BookID: Int]?
}

struct Account: Codable, Equatable, Sendable {
    let id: Int
    let username: String
}

enum Profile: Hashable, Sendable {
    case demo, guest, account(Int)

    var libraryName: String {
        switch self {
        #if DEBUG || os(macOS)
        case .demo: "演示书库"
        #else
        case .demo: "不可用"
        #endif
        case .guest: "访客书库"
        case .account(let id): "账号 \(id)"
        }
    }

    init?(key: String) {
        switch key {
        #if DEBUG || os(macOS)
        case "demo": self = .demo
        #endif
        case "guest": self = .guest
        default:
            guard key.hasPrefix("account-"), let id = Int(key.dropFirst("account-".count)),
                  id > 0, Profile.account(id).key == key else { return nil }
            self = .account(id)
        }
    }

    var key: String {
        switch self {
        case .demo: "demo"
        case .guest: "guest"
        case .account(let id): "account-\(id)"
        }
    }
    var signedIn: Bool {
        if case .account = self { return true }
        return false
    }
}

enum Lookup: Equatable {
    case keywords(String)
    case book(Int, page: Int?)

    private static let fileMarker = try? NSRegularExpression(
        pattern: #"(?:^|[\s\[(【_-])(?:nh(?:entai)?|id|#)[\s:#_-]*([0-9]{1,9})(?=$|[\s\])】_-])|[\[【(]([0-9]{5,9})[\]】)]|^([0-9]{5,9})(?=[\s_-])"#,
        options: .caseInsensitive)

    static func filenameID(_ title: String) -> Int? {
        let text = title.folding(options: .widthInsensitive, locale: nil)
        if (5...9).contains(text.count), let id = Int(text), id > 0 { return id }
        guard let match = fileMarker?.firstMatch(in: text, range: NSRange(text.startIndex..., in: text)) else { return nil }
        for i in 1..<match.numberOfRanges {
            if let range = Range(match.range(at: i), in: text), let id = Int(text[range]), id > 0 { return id }
        }
        return nil
    }

    static func parse(_ query: String) throws -> Lookup {
        let raw = query.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !raw.isEmpty, raw.count <= 512 else { throw ShelfError.invalidQuery }
        let value = raw.folding(options: .widthInsensitive, locale: nil)
            .replacingOccurrences(of: #"[\u200B-\u200D\uFEFF]"#, with: "", options: .regularExpression)
        let pattern = #"^(?:(?:(?:https?://)?(?:www\.)?nhentai\.net/|/?)g/|(?:(?:作品\s*)?(?:id|编号)|nh(?:entai)?|#)\s*[:#-]?\s*)?([0-9]{1,9})(?:/([0-9]{1,6}))?/?(?:[?#].*)?$"#
        let expression = try NSRegularExpression(pattern: pattern, options: .caseInsensitive)
        if let match = expression.firstMatch(in: value, range: NSRange(value.startIndex..., in: value)),
           let range = Range(match.range(at: 1), in: value), let id = Int(value[range]), id > 0 {
            let page = Range(match.range(at: 2), in: value).flatMap { Int(value[$0]) }
            guard (page ?? 1) > 0 else { throw ShelfError.invalidQuery }
            return .book(id, page: page)
        }
        if value.range(of: #"^[\[【(][0-9]{1,9}[\]】)]$"#, options: .regularExpression) != nil,
           let id = Int(value.dropFirst().dropLast()), id > 0 { return .book(id, page: nil) }
        guard !value.contains("://"), !value.hasPrefix("#"), !value.hasPrefix("/g/"),
              !value.allSatisfy(\.isNumber) else { throw ShelfError.invalidQuery }
        return .keywords(raw)
    }
}

enum Limits {
    static let pageCount = 20_000
    static let imageBytes = 48 * 1024 * 1024
    static let archiveBytes = 2 * 1024 * 1024 * 1024
    static let apiBytes = 12 * 1024 * 1024
}

enum ShelfError: Error, LocalizedError, Equatable {
    case badBackup, backupConflict, backupInsideApp, needRecoveryCode, incompleteBackup, changedBackup
    case invalidBook, invalidImage, invalidQuery, invalidResponse, invalidURL
    case restricted, expired, credentials, keychain, missing, offline, timeout
    case oversized, corruptArchive, unsupportedArchive, emptyImport, damagedLibrary
    case insufficientSpace, differentEdition, badOfflinePage, syncMismatch, syncUnavailable
    case folderAccess, folderChanged, duplicateFolder, cloudOnly
    case favoriteUnconfirmed, unavailable, tooMany(Int), server(Int), disk, canceled, photoAccess

    var errorDescription: String? {
        switch self {
        case .syncMismatch: "同步码、书库或文件不匹配，未合并或覆盖任何数据"
        case .syncUnavailable: "同步目录暂时不可用，请检查网络或重新选择目录"
        case .backupInsideApp: "请选择 NHshelf 应用目录以外的文件夹，以免删除应用时丢失备份"
        case .backupConflict: "此目录已有不同的备份或文件，请先恢复或选择其他文件夹"
        case .needRecoveryCode: "未找到本机解锁记录，请输入原恢复码再选择文件夹"
        case .badBackup: "恢复码不匹配或备份已损坏"
        case .incompleteBackup: "备份存在缺件、校验失败或尚未下载的文件。请先验证备份。"
        case .changedBackup: "预览后书库已经变化，请重新预览"
        case .invalidBook: "作品页码或内容不完整"
        case .invalidImage: "图片无法打开"
        case .invalidQuery: "请检查作品编号、链接或关键词"
        case .invalidResponse: "站点返回的内容无法识别"
        case .invalidURL: "已阻止异常地址"
        case .restricted: "站点未授权此操作"
        case .expired: "登录或下载链接已失效"
        case .credentials: "请在「我的」中连接账号"
        case .keychain: "无法访问钥匙串，请解锁设备后重试"
        case .missing: "未找到这部作品"
        case .offline: "网络不可用"
        case .timeout: "连接超时"
        case .oversized: "文件、页数或图片尺寸超出限制"
        case .insufficientSpace: "设备可用空间不足，腾出空间后重试"
        case .differentEdition: "来源页数或版本已变更，已保留本机副本"
        case .badOfflinePage: "离线页面缺失或校验失败，请在「下载」中检查并修复"
        case .corruptArchive: "压缩包不完整或校验失败"
        case .unsupportedArchive: "请选择未加密的 ZIP 或 CBZ"
        case .emptyImport: "未找到支持的图片"
        case .damagedLibrary: "书架记录损坏，已保留原文件"
        case .cloudOnly: "云端文件尚未下载，请检查网络或在「文件」中确认下载状态后重试"
        case .folderAccess: "文件夹无法访问，请在「挂载文件夹」中重新授权"
        case .folderChanged: "文件已变动，请刷新挂载文件夹"
        case .duplicateFolder: "该文件夹已经挂载，可在文件夹列表中刷新"
        case .favoriteUnconfirmed: "站点未确认收藏状态"
        case .unavailable: "暂时无法完成操作"
        case .tooMany(let seconds): "站点暂时限流，\(seconds) 秒后可重试"
        case .server(let code): "站点暂时不可用（\(code)）"
        case .disk: "文件读写失败，请检查空间或重新选择文件"
        case .photoAccess: "未获准保存照片。可在系统设置中允许添加照片，或用「分享原图」存到文件。"
        case .canceled: "操作已取消"
        }
    }

    static func message(_ error: Error) -> String {
        if case ShelfError.tooMany = error { return "站点暂时限流，请稍后重试" }
        if let error = error as? ShelfError { return error.localizedDescription }
        if let error = error as? URLError { return error.code == .timedOut ? "连接超时" : "网络不可用" }
        if (error as? CocoaError)?.code == .fileWriteOutOfSpace { return ShelfError.insufficientSpace.localizedDescription }
        if error is CocoaError { return ShelfError.disk.localizedDescription }
        if error is DecodingError { return ShelfError.invalidResponse.localizedDescription }
        return ShelfError.unavailable.localizedDescription
    }
}
