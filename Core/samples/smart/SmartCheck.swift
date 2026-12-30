// Add to a test build alongside AppleCore.swift. No app or UI dependencies beyond AppleCore.
#if canImport(NHShelfRust) && NHSHELF_DISCOVERY
import Foundation

enum SmartCheck {
    struct Item: Codable {
        let id, title, author, language: String
        let pages, current, furthest: Int32
        let finished, multi: Bool
    }
    struct Rule: Codable {
        let state, query, language: String?
        let minPages: Int32?
        let multiOnly: Bool?
    }
    struct Request: Codable {
        let op: String
        let items: [Item]
        let rule: Rule
    }
    struct Fixture: Decodable {
        let name: String
        let items: [Item]?
        let rule: Rule?
        let expected: [String]?
    }
    enum Failure: Error { case mismatch(String) }

    static func verify(request: Data, cases: Data) throws {
        let decoder = JSONDecoder()
        let sample = try decoder.decode(Request.self, from: request)
        let tests = try decoder.decode([Fixture].self, from: cases)
        for test in tests {
            let input = Request(op: sample.op, items: test.items ?? sample.items, rule: test.rule ?? sample.rule)
            let ids = AppleCore.discovery(input, as: [String].self)
            guard ids == test.expected else { throw Failure.mismatch(test.name) }
        }
    }
}
#endif
