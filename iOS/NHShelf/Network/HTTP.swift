import Foundation

protocol HTTPClient: Sendable {
    func send(_ request: URLRequest, limit: Int) async throws -> Data
}

struct NativeHTTP: HTTPClient {
    func send(_ request: URLRequest, limit: Int) async throws -> Data {
        try await StreamRequest(limit: limit).perform(request)
    }
}

/// Each instance owns a single task. All response/data/completion callbacks run
/// on its serial delegate queue. The cancellation handler only touches TaskSlot.
private final class TaskSlot: @unchecked Sendable {
    private let lock = NSLock()
    private var task: URLSessionTask?
    private var canceled = false

    func register(_ value: URLSessionTask) {
        let mustCancel = lock.withLock {
            task = value
            return canceled
        }
        if mustCancel { value.cancel() } else { value.resume() }
    }

    func cancel() {
        let value = lock.withLock {
            canceled = true
            return task
        }
        value?.cancel()
    }
}

struct ResumeInfo: Sendable {
    let url: URL
    let offset: Int
    let validator: String?

    var marker: URL { url.appendingPathExtension("validator") }

    static func load(_ url: URL) throws -> ResumeInfo {
        let offset = (try? url.resourceValues(forKeys: [.fileSizeKey]).fileSize) ?? 0
        let marker = url.appendingPathExtension("validator")
        let token = try? String(contentsOf: marker, encoding: .utf8)
        guard offset > 0, offset < Limits.archiveBytes, let token, !token.isEmpty,
              token.utf8.count < 512, !token.contains("\r"), !token.contains("\n") else {
            return ResumeInfo(url: url, offset: 0, validator: nil)
        }
        return ResumeInfo(url: url, offset: offset, validator: token)
    }

    func request(for link: URL) throws -> URLRequest {
        var request = try ServicePolicy.publicFile(link)
        request.setValue("identity", forHTTPHeaderField: "Accept-Encoding")
        if offset > 0, let validator {
            request.setValue("bytes=\(offset)-", forHTTPHeaderField: "Range")
            request.setValue(validator, forHTTPHeaderField: "If-Range")
        }
        return request
    }

    func checkRange(_ response: HTTPURLResponse) throws -> Int {
        guard response.statusCode == 206, offset > 0, let validator,
              response.value(forHTTPHeaderField: "ETag") == validator ||
                response.value(forHTTPHeaderField: "Last-Modified") == validator,
              let range = response.value(forHTTPHeaderField: "Content-Range"),
              range.hasPrefix("bytes \(offset)-") else { throw ShelfError.corruptArchive }
        let parts = range.dropFirst(6).split(whereSeparator: { $0 == "-" || $0 == "/" })
        guard parts.count == 3, let end = Int(parts[1]), let total = Int(parts[2]),
              total > offset, total <= Limits.archiveBytes, end == total - 1 else {
            throw ShelfError.corruptArchive
        }
        #if canImport(NHShelfRust)
        if validator.hasPrefix("\""), validator.hasSuffix("\""),
           response.value(forHTTPHeaderField: "ETag") == validator,
           (response.value(forHTTPHeaderField: "Content-Encoding") ?? "identity").lowercased() == "identity" {
            let body: Int
            if let length = response.value(forHTTPHeaderField: "Content-Length") {
                guard let size = Int(length), size >= 0 else { throw ShelfError.corruptArchive }
                body = size
            } else { body = -1 }
            guard AppleCore.matchesRange(offset: offset, end: end, total: total, body: body)
            else { throw ShelfError.corruptArchive }
        }
        #endif
        return total
    }
}

/// Reuse TLS connections across requests. No cookies, credentials or URL cache
/// are attached to the session. Only ServicePolicy.api can construct an auth header.
private final class HTTPPool: Sendable {
    static let regular = HTTPPool(resourceTimeout: 55)
    static let transfers = HTTPPool(resourceTimeout: 3600)

    private let router: ResponseRouter
    private let session: URLSession

    init(resourceTimeout: TimeInterval) {
        let configuration = URLSessionConfiguration.ephemeral
        configuration.httpShouldSetCookies = false
        configuration.httpCookieStorage = nil
        configuration.urlCredentialStorage = nil
        configuration.urlCache = nil
        configuration.requestCachePolicy = .reloadIgnoringLocalCacheData
        configuration.timeoutIntervalForRequest = 25
        configuration.timeoutIntervalForResource = resourceTimeout
        configuration.httpMaximumConnectionsPerHost = 5
        let router = ResponseRouter()
        self.router = router
        session = URLSession(configuration: configuration, delegate: router, delegateQueue: nil)
    }

    func task(_ request: URLRequest, receiver: StreamRequest) -> URLSessionDataTask {
        let task = session.dataTask(with: request)
        router.attach(receiver, to: task)
        return task
    }
}

private final class ResponseRouter: NSObject, URLSessionDataDelegate, @unchecked Sendable {
    private let lock = NSLock()
    private var requests: [Int: StreamRequest] = [:]

    func attach(_ receiver: StreamRequest, to task: URLSessionTask) {
        lock.withLock { requests[task.taskIdentifier] = receiver }
    }

    func urlSession(_ session: URLSession, task: URLSessionTask,
                    willPerformHTTPRedirection response: HTTPURLResponse, newRequest request: URLRequest,
                    completionHandler: @escaping @Sendable (URLRequest?) -> Void) {
        // Even same-origin redirects must not move a credential or replay a write.
        completionHandler(nil)
    }

    func urlSession(_ session: URLSession, dataTask: URLSessionDataTask, didReceive response: URLResponse,
                    completionHandler: @escaping @Sendable (URLSession.ResponseDisposition) -> Void) {
        guard let receiver = lock.withLock({ requests[dataTask.taskIdentifier] }) else {
            completionHandler(.cancel)
            return
        }
        receiver.receive(response, method: dataTask.originalRequest?.httpMethod ?? "GET", completionHandler: completionHandler)
    }

    func urlSession(_ session: URLSession, dataTask: URLSessionDataTask, didReceive data: Data) {
        let receiver = lock.withLock { requests[dataTask.taskIdentifier] }
        receiver?.append(data, to: dataTask)
    }

    func urlSession(_ session: URLSession, task: URLSessionTask, didCompleteWithError error: Error?) {
        let receiver = lock.withLock { requests.removeValue(forKey: task.taskIdentifier) }
        receiver?.finish(error)
    }
}

final class StreamRequest: @unchecked Sendable {
    private let slot = TaskSlot()
    private let limit: Int
    private let file: ResumeInfo?
    private let progress: @Sendable (Double) -> Void
    private var continuation: CheckedContinuation<Data, Error>?
    private var buffer = Data()
    private var failure: Error?
    private var handle: FileHandle?
    private var received = 0
    private var expected: Int?
    private var reported: Double = -1

    init(limit: Int, file: ResumeInfo? = nil, progress: @escaping @Sendable (Double) -> Void = { _ in }) {
        self.limit = limit
        self.file = file
        self.progress = progress
    }

    func perform(_ request: URLRequest) async throws -> Data {
        try ServicePolicy.validate(request)
        try Task.checkCancellation()
        let request = DownloadPolicy.prepare(request)
        let pool = file == nil ? HTTPPool.regular : HTTPPool.transfers
        return try await withTaskCancellationHandler {
            try await withCheckedThrowingContinuation { continuation in
                self.continuation = continuation
                slot.register(pool.task(request, receiver: self))
            }
        } onCancel: {
            self.slot.cancel()
        }
    }

    fileprivate func receive(_ response: URLResponse, method: String,
                             completionHandler: @escaping @Sendable (URLSession.ResponseDisposition) -> Void) {
        do {
            guard let http = response as? HTTPURLResponse else { throw ShelfError.invalidResponse }
            if http.statusCode == 416, let file { try? FileManager.default.removeItem(at: file.marker) }
            try ServicePolicy.check(http, method: method,
                                    resumed: (file?.offset ?? 0) > 0)
            guard http.expectedContentLength <= Int64(limit) else { throw ShelfError.oversized }
            if let file { try beginFile(file, http) }
            completionHandler(.allow)
        } catch {
            failure = error
            completionHandler(.cancel)
        }
    }

    private func beginFile(_ file: ResumeInfo, _ http: HTTPURLResponse) throws {
        if http.statusCode == 206 {
            do { expected = try file.checkRange(http) }
            catch {
                try? FileManager.default.removeItem(at: file.marker)
                throw error
            }
            received = file.offset
            handle = try FileHandle(forWritingTo: file.url)
            guard try handle?.seekToEnd() == UInt64(received) else { throw ShelfError.corruptArchive }
        } else {
            if http.expectedContentLength > 0 { expected = Int(http.expectedContentLength) }
            try? FileManager.default.removeItem(at: file.marker)
            try Data().write(to: file.url, options: .atomic)
            handle = try FileHandle(forWritingTo: file.url)
            let etag = http.value(forHTTPHeaderField: "ETag").flatMap { $0.hasPrefix("W/") ? nil : $0 }
            if let tag = etag ?? http.value(forHTTPHeaderField: "Last-Modified") {
                try tag.write(to: file.marker, atomically: true, encoding: .utf8)
            }
        }
    }

    fileprivate func append(_ data: Data, to dataTask: URLSessionDataTask) {
        guard failure == nil else { return }
        do {
            guard data.count <= limit - received else { throw ShelfError.oversized }
            received += data.count
            if let handle {
                try handle.write(contentsOf: data)
                if let expected, expected > 0 {
                    let fraction = min(0.95, Double(received) / Double(expected) * 0.95)
                    if fraction - reported >= 0.01 {
                        reported = fraction
                        progress(fraction)
                    }
                }
            } else {
                buffer.append(data)
            }
        } catch {
            failure = error
            dataTask.cancel()
        }
    }

    fileprivate func finish(_ error: Error?) {
        let continuation = continuation
        self.continuation = nil
        do {
            try handle?.close()
            if let failure { throw failure }
            if let error {
                if let url = error as? URLError, url.code == .cancelled { throw CancellationError() }
                throw error
            }
            if let expected, expected != received { throw ShelfError.corruptArchive }
            continuation?.resume(returning: buffer)
        } catch {
            continuation?.resume(throwing: error)
        }
    }
}
