import Foundation

struct TranslationTerm: Codable, Hashable, Sendable, Identifiable {
    var id = UUID()
    let original: String
    let translation: String
    let target: ReaderLanguage
}

/// Terms are literal and opt-in, scoped to one book and target language.
/// Reject missing, repeated or damaged markers and retry the untouched bubble.
struct ProtectedText: Sendable {
    let source: String
    private(set) var text: String
    private var markers = [(String,String)]()

    init(_ source: String, terms: [TranslationTerm], target: ReaderLanguage) {
        self.source = source
        text = source
        guard !source.contains("⟦"), !source.contains("⟧") else { return }
        let matching = terms.prefix(64).filter {
            $0.target == target && !$0.original.isEmpty && !$0.translation.isEmpty && source.contains($0.original)
        }.sorted { $0.original.count > $1.original.count }
        guard !matching.isEmpty else { return }
        var input = source[...]
        var output = ""
        while !input.isEmpty {
            if markers.count < 24, let term = matching.first(where: { input.hasPrefix($0.original) }) {
                let marker = "⟦NH\(markers.count)⟧"
                markers.append((marker,term.translation))
                output += marker
                input = input.dropFirst(term.original.count)
            } else {
                output.append(input.removeFirst())
            }
        }
        text = output
    }

    var active: Bool { !markers.isEmpty }
    var exact: String? { markers.count == 1 && text == markers.first?.0 ? markers.first?.1 : nil }

    func restore(_ raw: String) -> String? {
        guard active else { return raw }
        var value = raw
        for (token, term) in markers {
            guard value.components(separatedBy: token).count == 2 else { return nil }
            value = value.replacingOccurrences(of: token, with: term)
        }
        guard !value.contains("⟦"), !value.contains("⟧") else { return nil }
        return value
    }
}
