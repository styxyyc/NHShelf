import Foundation
import Synchronization

/// Call just before sending, after acquiring a network slot.
typealias LoadStart = @Sendable () async throws -> Void

/// A shared operation may already be waiting in the pacer or a transfer
/// queue when the reader arrives. Retain the upstream demand as well
/// (for example a decoded variant waiting for the original bytes).
final class SharedPriority: Sendable {
    @TaskLocal static var current: SharedPriority?
    private struct Claim: Sendable {
        let owner: SharedPriority?
        let level: Int?
    }
    private let claims = Mutex<[UUID: Claim]>([:])

    func register(_ id: UUID, priority: Throttle.MediaPriority?) {
        let claim = Claim(owner: Self.current, level: (Throttle.demand ?? priority)?.rawValue)
        claims.withLock { $0[id] = claim }
    }

    func remove(_ id: UUID) {
        claims.withLock { $0[id] = nil }
    }

    // Resolve outside the lock. In production the longest chain is two
    // layers (variant → bytes, or open book → catalog cache).
    func level(depth: Int = 0) -> Int? {
        guard depth < 4 else { return nil }
        let snapshot = claims.withLock { $0 }
        return snapshot.values.compactMap { $0.owner?.level(depth: depth + 1) ?? $0.level }.max()
    }
}

/// Concurrent callers share the same operation. One scrolled-off cover doesn't
/// cancel a reader waiting on the same data. Queued work is always cancellable.
actor SharedLoads<Key: Hashable & Sendable, Value: Sendable> {
    private struct Request {
        let task: Task<Void, Never>
        let demand: SharedPriority
        var listeners: [UUID: CheckedContinuation<Value, Error>]
        let generation: UUID
        var retirement: Task<Void, Never>?
        var grace: Duration?
    }
    private var requests: [Key: Request] = [:]

    func get(_ key: Key, priority: Throttle.MediaPriority? = nil,
             operation: @escaping @Sendable () async throws -> Value) async throws -> Value {
        try await get(key, priority: priority, keepAfterStart: nil) { _ in try await operation() }
    }

    func get(_ key: Key, priority: Throttle.MediaPriority? = nil, keepAfterStart grace: Duration?,
             operation: @escaping @Sendable (LoadStart) async throws -> Value) async throws -> Value {
        let listener = UUID()
        try Task.checkCancellation()
        return try await withTaskCancellationHandler {
            try await withCheckedThrowingContinuation { continuation in
                if requests[key] != nil {
                    requests[key]?.retirement?.cancel()
                    requests[key]?.retirement = nil
                    requests[key]?.demand.register(listener, priority: priority)
                    requests[key]?.listeners[listener] = continuation
                } else {
                    let token = UUID()
                    let demand = SharedPriority()
                    demand.register(listener, priority: priority)
                    let task = Task {
                        do {
                            let value = try await SharedPriority.$current.withValue(demand) {
                                try await operation {
                                    try await self.admit(key, token, grace)
                                }
                            }
                            self.finish(key, token, .success(value))
                        } catch { self.finish(key, token, .failure(error)) }
                    }
                    requests[key] = Request(task: task, demand: demand, listeners: [listener: continuation], generation: token)
                }
            }
        } onCancel: {
            Task { await self.cancel(key, listener) }
        }
    }

    /// Never start a new transfer or a retry for a page that nobody wants.
    /// Once bytes are on the way, a quick reversal can join the same transfer.
    private func admit(_ key: Key, _ token: UUID, _ grace: Duration?) throws {
        guard !Task.isCancelled, requests[key]?.generation == token,
              requests[key]?.listeners.isEmpty == false else { throw CancellationError() }
        requests[key]?.grace = grace
    }

    private func finish(_ key: Key, _ token: UUID, _ result: Result<Value, Error>) {
        guard requests[key]?.generation == token, let request = requests.removeValue(forKey: key) else { return }
        request.retirement?.cancel()
        for handler in request.listeners.values { handler.resume(with: result) }
    }

    private func cancel(_ key: Key, _ listener: UUID) {
        guard let pending = requests[key]?.listeners.removeValue(forKey: listener) else { return }
        requests[key]?.demand.remove(listener)
        pending.resume(throwing: CancellationError())
        guard let request = requests[key], request.listeners.isEmpty else { return }
        guard let grace = request.grace else { requests.removeValue(forKey: key)?.task.cancel(); return }
        let generation = request.generation
        requests[key]?.retirement = Task {
            do { try await Task.sleep(for: grace) } catch { return }
            guard !Task.isCancelled, requests[key]?.generation == generation,
                  requests[key]?.listeners.isEmpty == true else { return }
            requests.removeValue(forKey: key)?.task.cancel()
        }
    }

    func cancelAll() {
        let pending = requests
        requests.removeAll()
        for request in pending.values {
            request.retirement?.cancel()
            request.task.cancel()
            for handler in request.listeners.values { handler.resume(throwing: CancellationError()) }
        }
    }
}

actor WorkLimit {
    private var slots: Int
    private struct Waiter {
        let id: UUID
        let priority: Int
        let demand = SharedPriority.current
        let created = ContinuousClock.now
        func score(at instant: ContinuousClock.Instant) -> Int {
            (demand?.level() ?? priority) + Int(created.duration(to: instant).components.seconds / 2)
        }
        let continuation: CheckedContinuation<Void, Error>
    }
    private var waiting = [Waiter]()

    init(_ count: Int) { slots = count }

    private func cancel(_ id: UUID) {
        guard let index = waiting.firstIndex(where: { $0.id == id }) else { return }
        waiting.remove(at: index).continuation.resume(throwing: CancellationError())
    }

    func run<T: Sendable>(priority: Throttle.MediaPriority? = nil, _ operation: @Sendable () async throws -> T) async throws -> T {
        try Task.checkCancellation()
        if slots > 0 { slots -= 1 }
        else {
            let id = UUID()
            try await withTaskCancellationHandler {
                try await withCheckedThrowingContinuation { next in
                    let level = priority?.rawValue ?? Throttle.demand?.rawValue ?? (Task.currentPriority >= .userInitiated ? 4 : 2)
                    waiting.append(Waiter(id: id, priority: level, continuation: next))
                }
            } onCancel: {
                Task { await self.cancel(id) }
            }
        }
        defer {
            let instant = ContinuousClock.now
            if let index = waiting.indices.max(by: { waiting[$0].score(at: instant) < waiting[$1].score(at: instant) }) {
                waiting.remove(at: index).continuation.resume()
            } else { slots += 1 }
        }
        try Task.checkCancellation()
        return try await operation()
    }
}
