import Darwin
import Foundation
import Translation
@testable import NHShelf

private struct Region: Codable, Sendable {
    let key: String
    let text: String
}

private struct Page: Codable, Sendable {
    let path: String
    let id: String
    let regions: [Region]
}

private struct Result: Codable {
    let path: String
    let id: String
    let response: String
    let captions: [String: String]
    let milliseconds: Double
}

private struct Report: Codable {
    let preference: String
    let availability: String
    let trial: Int
    let pages: [Result]
    let direct: [String:String]
    let directMS: Double
    let glossary: [String:String]
    let appPeakBytes: Int
}

private enum Invalid: Error {
    case input, missingAssets, response(String), integrity
}

@available(macOS 26.4, *)
@main struct AppleStudy {
    static func main() async {
        do { try await perform() }
        catch {
            print("error: Apple study",error)
            exit(1)
        }
    }
    private static func perform() async throws {
        let args=CommandLine.arguments
        guard args.count == 5, let trial = Int(args[2]), ["lowLatency","highFidelity"].contains(args[3]) else {
            throw Invalid.input
        }
        let pages = try JSONDecoder().decode([Page].self, from: Data(contentsOf: URL(fileURLWithPath:args[1])))
        let report = try await measure(pages, trial: trial, preference: args[3])
        let encoder = JSONEncoder()
        encoder.outputFormatting = [.sortedKeys, .prettyPrinted, .withoutEscapingSlashes]
        try encoder.encode(report).write(to: URL(fileURLWithPath: args[4]), options:.withoutOverwriting)
        print("PASS  \(report.preference) round \(trial) groups \(report.pages.count) distinct \(report.direct.count) peak \(report.appPeakBytes)")
    }

    @concurrent private static func measure(_ pages: [Page], trial: Int, preference: String) async throws -> Report {
        let pair = LanguagePair(source: "ja", target: "zh-Hans")
        let high = preference == "highFidelity"
        let strategy: TranslationSession.Strategy = high ? .highFidelity : .lowLatency
        let status = await LanguageAvailability(preferredStrategy: strategy).status(from:pair.from,to:pair.to)
        guard case .installed = status else {
            print("System translation assets unavailable for \(preference): \(status)")
            throw Invalid.missingAssets
        }
        var results: [Result] = []
        var unique = [String]()
        for page in pages {
            let regions = page.regions.filter { !$0.text.isEmpty }
            for region in regions where !unique.contains(region.text) { unique.append(region.text) }
            let blocks = regions.enumerated().map { index, region in
                TextBlock(text:region.text,box:CGRect(x:0.12,y:0.03+Double(index)*0.24,width:0.75,height:0.19))
            }
            let start = ProcessInfo.processInfo.systemUptime
            let reply = try await PageTranslator.translate(blocks,pair:pair,quality:high)
            let elapsed = (ProcessInfo.processInfo.systemUptime-start)*1000
            var captions = [String:String]()
            switch reply {
            case .ready(let items):
                for item in items {
                    guard let index = blocks.firstIndex(of:item.original),
                          captions[regions[index].key] == nil, !item.translation.isEmpty else { throw Invalid.integrity }
                    captions[regions[index].key] = item.translation
                }
            case .noText where regions.isEmpty: break
            case .failed: break // E.g. an unchanged line. Keep the omission in the report.
            default: throw Invalid.response("\(page.path) \(page.id) \(reply.label)")
            }
            results.append(Result(path:page.path,id:page.id,response:reply.label,captions:captions,milliseconds:elapsed))
        }
        var usage = rusage()
        getrusage(RUSAGE_SELF, &usage)
        // Compare each distinct input once on the selected system strategy, without
        // reader-side fallback. The service may itself choose a different model.
        let session = TranslationSession(installedSource:pair.from,target:pair.to,preferredStrategy:strategy)
        var direct = [String:String]()
        let start = ProcessInfo.processInfo.systemUptime
        for base in stride(from:0,to:unique.count,by:20) {
            let range = base..<min(unique.count,base+20)
            let batch = range.map { TranslationSession.Request(sourceText:unique[$0],clientIdentifier:String($0)) }
            for item in try await session.translations(from:batch) {
                guard let key = item.clientIdentifier, let n = Int(key), range.contains(n),
                      unique[n] == item.sourceText, direct[item.sourceText] == nil else { throw Invalid.integrity }
                direct[item.sourceText] = item.targetText
            }
        }
        let total = (ProcessInfo.processInfo.systemUptime-start)*1000
        guard direct.count == unique.count else {
            throw Invalid.response("system batch omitted \(unique.filter { direct[$0] == nil })")
        }

        // Keep this opt-in custom term separate from the unassisted comparison.
        let term = TranslationTerm(original:"先生",translation:"老师",target:.simplified)
        let phrases = ["先生","先生、行かないで！","行かないで！"]
        let example = phrases.enumerated().map { index,text in
            TextBlock(text:text,box:CGRect(x:0.1,y:Double(index)*0.22,width:0.7,height:0.19))
        }
        let tailored = try await PageTranslator.translate(example,pair:pair,quality:high,terms:[term])
        var glossary = [String:String]()
        if case .ready(let captions) = tailored {
            for c in captions {
                guard example.contains(c.original) else { throw Invalid.integrity }
                glossary[c.original.text] = c.translation
            }
        }
        guard glossary[term.original] == term.translation else { throw Invalid.integrity }
        return Report(preference:preference, availability:"installed",trial:trial,pages:results,
                      direct:direct,directMS:total,glossary:glossary,appPeakBytes:Int(usage.ru_maxrss))
    }
}
