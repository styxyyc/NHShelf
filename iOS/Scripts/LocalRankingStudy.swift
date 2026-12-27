import Foundation

/// A deterministic set of staged import and folder identifiers. No filenames,
/// books, preference records or API calls from an actual library are involved.
@main struct LocalRankingStudy {
    static func card(_ n: Int) -> Card {
        let number = String(format:"%012x",n)
        let id: BookID = n.isMultiple(of:2)
            ? .local(UUID(uuidString:"00000000-0000-4000-8000-" + number)!)
            : .mounted(folder:"sample",item:number)
        let language = ["chinese","japanese","english"][n % 3]
        let tags = [
            Tag(id: -10_000 - n%17,type:"artist",name:"作者\(n%17)"),
            Tag(id: -20_000 - n%5,type:"tag",name:"主题\(n%5)"),
            Tag(id: -30_000 - n%3,type:"language",name:language)
        ]
        return Card(id:id,title:"海岸 \(n) 号",cover:.bundled(n%12),pageCount:20+n%9,
                    tagIDs:tags.map(\.id),tags:tags)
    }

    static func main() {
        var library = Library()
        let now = Date(timeIntervalSince1970:1_796_000_000)
        var pool = [Suggestion]()
        var ids = [BookID:Int]()
        for n in 1...960 {
            let book = card(n)
            var entry = Entry(card:book)
            if book.id.isImport { entry.downloaded = true }
            if n <= 60 && n%3 != 2 {
                entry.favorite = true
                entry.savedAt = now.addingTimeInterval(Double(-n))
            }
            if n == 91 { entry.sourceMissing = true }
            if n == 99 { entry.laterAt = now }
            library[book.id] = entry
            ids[book.id] = n
            pool.append(Suggestion(card:book))
        }
        pool += pool.suffix(40)
        library.explore.select(.favorites)
        for choice in [ExploreLanguage.automatic,.any,.japanese,.chinese,.english] {
            library.explore.options.language = choice
            var input = library.recommendationInput(now:now,buildingNew:true,profile:.guest)
            input.day = 740_000
            let valid = input.eligible(pool)
            let background = RecommendationBackground(pool:pool,known:input.known)
            let chosen = RecommendationRanker(input:input,background:background).rank(valid,limit:12).map(\.card)
            precondition(input.localOnly && input.favorites.count == 40)
            let candidates = Set(valid.map(\.card.id))
            precondition(candidates.count == valid.count && !candidates.contains(card(91).id) && !candidates.contains(card(99).id))
            precondition(chosen.count == 12 && Set(chosen.map(\.id)).count == 12)
            precondition(chosen.allSatisfy { $0.id.onDeviceOnly && library[$0.id]?.favorite != true })
            if let required = choice.target { precondition(chosen.allSatisfy { $0.languages.contains(required) }) }
            let languages = ["中文","日文","英文"].map { language in chosen.filter { $0.languages.contains(language) }.count }
            let authors = Set(chosen.compactMap(\.author)).count
            let imported = chosen.filter { $0.id.isImport }.count
            print("\(choice.rawValue) 资格 \(valid.count) 导入 \(imported) 挂载 \(12-imported) 作者 \(authors) 中/日/英 \(languages) 排序 \(chosen.map { ids[$0.id]! })")
        }
    }
}

