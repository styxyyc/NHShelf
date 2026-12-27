import Foundation

extension ShelfStore {
    func changeVersion(_ card: Card, other: Card, link: Bool) {
        guard active, card.id != other.id, !privateMode else { return }
        let before = library.versions
        if link {
            for candidate in [card, other] where library[candidate.id] == nil {
                library.update(candidate) { _ in }
            }
            guard library[card.id] != nil, library[other.id] != nil else { return }
            library.versions.join(card.id, other.id)
        } else {
            guard before.related(card.id, other.id) else { return }
            library.versions.split(other.id)
        }
        let expected = library.versions
        guard expected != before else { return }
        persist()
        tastesChanged()
        hint(link ? "已关联版本" : "已拆分，保留各自文件与进度", symbol: link ? "link" : "link.badge.plus") { store in
            guard store.library.versions == expected else { return }
            store.library.versions = before
            store.persist()
            store.tastesChanged()
        }
    }

    func alignPage(_ page: Int, from source: Card, with destination: Int, in target: Card) {
        guard active, !privateMode else { return }
        library.versions.align(page, from: source, with: destination, in: target)
        persist()
    }
}
