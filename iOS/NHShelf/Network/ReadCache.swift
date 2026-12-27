import Foundation
import Observation

/// One cache per catalog and value type. Store only successfully decoded GETs.
/// Writes, grants, credentials and favorite lists never enter this cache.
actor ReadCache<Key: Hashable & Sendable, Value: Sendable> {
    private struct Item {
        let value: Value
        let date: Date
        let cost: Int
    }
    private var values: [Key: Item] = [:]
    private let shared = SharedLoads<Key, Value>()
    private let limit: Int
    private let costLimit: Int
    private var total = 0
    private var epoch = 0

    init(limit: Int, costLimit: Int) {
        self.limit = limit
        self.costLimit = costLimit
    }

    func value(_ key: Key, lifetime: TimeInterval, refresh: Bool = false,
               priority: Throttle.MediaPriority? = nil,
               cost: @escaping @Sendable (Value) -> Int,
               sanitize: @escaping @Sendable (Value) -> Value = { $0 },
               load: @escaping @Sendable () async throws -> Value) async throws -> Value {
        try Task.checkCancellation()
        // Pull-to-refresh can refresh an older page, but multiple quick pulls collapse.
        let freshFor = refresh ? min(12, lifetime) : lifetime
        if let item = values[key], Date().timeIntervalSince(item.date) < freshFor { return item.value }
        let generation = epoch
        do {
            return try await shared.get(key, priority: priority) {
                let result = try await load()
                try Task.checkCancellation()
                await self.save(sanitize(result), for: key, cost: cost(result), generation: generation)
                return result
            }
        } catch {
            try Task.checkCancellation()
            // A cached title can still be read during a service cooldown. Never
            // use this fallback to mask an authorization error or a removed work.
            if case ShelfError.tooMany = error, let old = values[key],
               Date().timeIntervalSince(old.date) < 3600 { return old.value }
            throw error
        }
    }

    private func save(_ value: Value, for key: Key, cost: Int, generation: Int) {
        guard generation == epoch, cost <= costLimit else { return }
        total -= values.removeValue(forKey: key)?.cost ?? 0
        values[key] = Item(value: value, date: Date(), cost: cost)
        total += cost
        while values.count > limit || total > costLimit {
            guard let first = values.min(by: { $0.value.date < $1.value.date }) else { break }
            total -= first.value.cost
            values[first.key] = nil
        }
    }

    func clear() {
        epoch += 1
        values.removeAll()
        total = 0
    }
}

/// This is shared with the UI so it can show one accurate timer instead of
/// multiple stale alerts. It holds no paths, queries, account IDs or tokens.
@MainActor @Observable
final class RequestStatus {
    struct Wait: Equatable, Sendable {
        let deadline: Date
        let server: Bool
    }
    private let restored: Date?
    private var latest: Date?
    var serverUntil: Date? { latest ?? restored }
    private(set) var queued: [UUID: Date] = [:]
    nonisolated init(serverUntil: Date? = nil) { restored = serverUntil }

    func pause(until date: Date) { latest = max(serverUntil ?? .distantPast, date) }
    func waiting(_ id: UUID, until: Date?) {
        queued[id] = until.flatMap { $0.timeIntervalSinceNow >= 1 ? $0 : nil }
    }

    func nextWait(at now: Date) -> Wait? {
        if let serverUntil, serverUntil > now { return Wait(deadline: serverUntil, server: true) }
        guard let next = queued.values.filter({ $0 > now }).min() else { return nil }
        return Wait(deadline: next, server: false)
    }
}
