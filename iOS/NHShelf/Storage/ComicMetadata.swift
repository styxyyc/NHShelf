import Foundation

/// Optional ComicInfo.xml inside an archive. No external references are
/// resolved. Only a recognized gallery link can supply an ID. Never follow XML URLs.
struct ComicMetadata: Sendable {
    static let limit = 256 * 1024
    private let fields: [String: String]

    init?(_ data: Data) {
        guard !data.isEmpty, data.count <= Self.limit, !data.contains(0),
              let xml = String(data: data, encoding: .utf8),
              !xml.contains("<!DOCTYPE"), !xml.contains("<!ENTITY") else { return nil }
        #if canImport(NHShelfRust)
        if let shared = AppleCore.comicInfo(data, xml: xml) {
            fields = shared
            return
        }
        #endif
        let delegate = FieldReader()
        let parser = XMLParser(data: data)
        parser.shouldResolveExternalEntities = false
        parser.externalEntityResolvingPolicy = .never
        parser.delegate = delegate
        guard parser.parse(), !delegate.fields.isEmpty else { return nil }
        fields = delegate.fields
    }

    func apply(to card: inout Card) {
        guard card.id.isImport || card.id.folder != nil else { return }
        card.volume = fields["Number"] ?? fields["Volume"]
        if let title = fields["Title"] { card.original = title }
        if let web = fields["Web"], web.lowercased().contains("nhentai.net/g/"),
           case .book(let number, _) = try? Lookup.parse(web) { card.sourceGalleryID = number }
        let mapping = [
            ("Writer", "artist"), ("Penciller", "artist"), ("Group", "group"),
            ("Publisher", "publisher"), ("Series", "series"), ("Genre", "category"),
            ("Characters", "character"), ("LanguageISO", "language"), ("Tags", "tag")
        ]
        var seen = Set<Int>()
        var labels = [Tag]()
        for (field, kind) in mapping {
            guard let raw = fields[field] else { continue }
            let values = ["Title", "Series", "Publisher"].contains(field) ?
                [raw] : raw.components(separatedBy: CharacterSet(charactersIn: ",;，；"))
            for item in values.prefix(64) where labels.count < 160 {
                var value = String(item.trimmingCharacters(in: .whitespacesAndNewlines).prefix(160))
                var type = kind
                if field == "Tags", let colon = value.firstIndex(where: { $0 == ":" || $0 == "：" }) {
                    let prefix = value[..<colon].trimmingCharacters(in: .whitespaces).lowercased()
                    if TagGroup(rawValue: prefix) != nil {
                        type = prefix
                        value = value[value.index(after: colon)...].trimmingCharacters(in: .whitespaces)
                    }
                }
                guard !value.isEmpty else { continue }
                let key = type + "/" + value.precomposedStringWithCanonicalMapping.lowercased()
                // Stable across launches. Site tag IDs are positive.
                guard let id = Int(key.cacheID.prefix(13), radix: 16), seen.insert(-id - 1).inserted else { continue }
                labels.append(Tag(id: -id - 1, type: type, name: value))
            }
        }
        card.tags = labels
        card.tagIDs = labels.map(\.id)
    }

    private final class FieldReader: NSObject, XMLParserDelegate {
        var fields = [String: String]()
        private var depth = 0
        private var content = ""
        private let allowed: Set<String> = ["Web", "Title", "Number", "Volume", "Series", "Writer", "Penciller", "Group",
                                            "Publisher", "Genre", "Characters", "LanguageISO", "Tags"]

        func parser(_ parser: XMLParser, didStartElement name: String, namespaceURI: String?,
                    qualifiedName: String?, attributes: [String: String] = [:]) {
            depth += 1
            if depth > 12 || (depth == 1 && name != "ComicInfo") { parser.abortParsing() }
            if depth == 2 { content = "" }
        }
        func parser(_ parser: XMLParser, foundCharacters string: String) {
            if depth == 2, content.utf8.count < 4096 { content += String(string.prefix(4096)) }
        }
        func parser(_ parser: XMLParser, foundCDATA data: Data) {
            self.parser(parser, foundCharacters: String(decoding: data.prefix(4096), as: UTF8.self))
        }
        func parser(_ parser: XMLParser, didEndElement name: String, namespaceURI: String?, qualifiedName: String?) {
            defer { depth -= 1 }
            guard depth == 2, allowed.contains(name) else { return }
            let text = content.trimmingCharacters(in: .whitespacesAndNewlines)
            if !text.isEmpty { fields[name] = String(text.prefix(name == "Title" ? 512 : 4096)) }
        }
    }
}
