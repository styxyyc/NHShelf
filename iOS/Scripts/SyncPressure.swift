import Foundation
@testable import NHShelf

/// Uses the same in-memory books and packets, alternating the order of
/// measurements. Assert identical records and measure main-actor gaps
/// separately, without imposing a hardware-specific time threshold.
@main
private struct SyncPressure {
    @MainActor private final class Heartbeat {
        var last = ContinuousClock.now
        var longest = Duration.zero
        var ticks = 0

        func observe() {
            let now = ContinuousClock.now
            longest = max(longest, now-last)
            last = now
        }

        func start() -> Task<Void,Never> {
            Task {
                while !Task.isCancelled {
                    do { try await Task.sleep(for:.milliseconds(5)) } catch { return }
                    observe()
                    ticks += 1
                }
            }
        }
    }

    @MainActor private static func run(_ replica: SyncReplica, shelf: Library, packets: [SyncDocument],
                                       round: Int, offMain: Bool) async throws {
        let pulse = Heartbeat()
        let sampler = pulse.start()
        defer { sampler.cancel() }
        let begin = ContinuousClock.now
        let snapshot: SyncDocument
        if offMain {
            let captured = try await replica.capturing(shelf,history:true)
            let update = try await captured.reconciled(with:packets,shelf:shelf,history:true,
                                                        recapture:false,review:false,resolution:nil)
            precondition(update.shelf == nil && update.outgoing == nil)
            snapshot = update.replica.document(history:true)
        } else {
            // Same operations, deliberately synchronous on the main actor.
            var state = replica
            precondition(!state.capture(shelf,history:true))
            for packet in packets { try state.merge(packet,history:true) }
            var target = shelf
            precondition(!state.apply(to:&target,history:true))
            snapshot = state.document(history:true)
            precondition(packets.contains { $0.writer == snapshot.writer && $0.records == snapshot.records })
        }
        let elapsed = ContinuousClock.now - begin
        pulse.observe()
        sampler.cancel()
        precondition(snapshot.records == replica.document(history:true).records)
        print("复测 \(round) · \(offMain ? "后台计算" : "主线程对照") · 总耗时 \(elapsed) · 主线程采样 \(pulse.ticks) 次 · 最久间隔 \(pulse.longest)")
    }

    @MainActor static func main() async throws {
        let stamp = Date(timeIntervalSince1970:1_800_000_000)
        var books = Library(), list = BookList(title:"合成书单")
        for i in 1...5020 {
            let card = Card(id:.site(i),title:"合成阅读样本 \(i)",cover:.remote(path:"covers/\(i)t.png",thumbnail:true),
                            pageCount:100, mediaID:String(i))
            books.markFavorite(card,true)
            books.record(card,page:(i%55)+1,now:stamp)
            books[card.id]?.bookmarks.insert(77)
            if i.isMultiple(of:3) { list.items.append(card.id) }
        }
        books.lists = [list]
        let author = try await SyncReplica(profile:.guest).capturing(books,history:true)
        let first = author.document(history:true)
        let target = try await SyncReplica(profile:.guest).reconciled(with:[first],shelf:Library(),history:true,
                                                                      recapture:true,review:false,resolution:nil)
        guard let shelf = target.shelf, let packet = target.outgoing,
              shelf.entries.count==5020, shelf.lists==books.lists else { fatalError("首次合并失败") }
        print("合成 5,020 本、5,020 个书签、1 个书单，含 \(list.items.count) 本，共 \(first.records.count) 个同步字段")
        for round in 1...6 {
            for parallel in [round.isMultiple(of:2), !round.isMultiple(of:2)] {
                try await run(target.replica,shelf:shelf,packets:[first,packet],round:round,offMain:parallel)
            }
        }
        print("PASS  交替复测 6 轮 · 相同输入、相同合并结果，无新增书签、书单、文件或网络请求")
    }
}

