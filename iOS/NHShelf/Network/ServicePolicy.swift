import Foundation

struct AccessKey: Sendable, CustomStringConvertible, CustomDebugStringConvertible {
    fileprivate let raw: String
    var description: String { "<private>" }
    var debugDescription: String { description }
    var data: Data { Data(raw.utf8) }

    init(_ input: String) throws {
        let stripped = input.trimmingCharacters(in: .whitespacesAndNewlines.union(CharacterSet(charactersIn: "\u{FEFF}\u{200B}")))
            .replacingOccurrences(of: #"^(?:Authorization:\s*)?Key\s+"#, with: "",
                                  options: [.regularExpression, .caseInsensitive])
        guard (1...512).contains(stripped.utf8.count), stripped.utf8.allSatisfy({ (33...126).contains($0) })
        else { throw ShelfError.credentials }
        raw = stripped
    }
}

enum ServicePolicy {
    static let domain = "nhentai.net"
    static let agent = "NHShelf/1.5 (native iOS reader)"
    static let apiRoot = "/api/v2/"

    static func urlAllowed(_ url: URL) -> Bool {
        guard let host = url.host?.lowercased() else { return false }
        return url.scheme == "https" && (url.port == nil || url.port == 443) && url.user == nil &&
            url.password == nil && url.fragment == nil && (host == domain || host.hasSuffix("." + domain))
    }

    static func api(_ path: String, query: [String: String] = [:], method: String = "GET",
                    key: AccessKey? = nil) throws -> URLRequest {
        guard !path.isEmpty, path.range(of: #"^[a-z0-9]+(?:/[a-z0-9]+)*$"#, options: .regularExpression) != nil
        else { throw ShelfError.invalidURL }
        var parts = URLComponents()
        parts.scheme = "https"
        parts.host = domain
        parts.path = apiRoot + path
        if !query.isEmpty {
            parts.queryItems = query.keys.sorted().map { URLQueryItem(name: $0, value: query[$0]) }
            parts.percentEncodedQuery = parts.percentEncodedQuery?.replacingOccurrences(of: "+", with: "%2B")
        }
        guard let url = parts.url, urlAllowed(url), url.host == domain, url.path.hasPrefix(apiRoot) else {
            throw ShelfError.invalidURL
        }
        var request = URLRequest(url: url)
        request.httpMethod = method
        request.setValue(agent, forHTTPHeaderField: "User-Agent")
        request.setValue("application/json", forHTTPHeaderField: "Accept")
        if let key { request.setValue("Key " + key.raw, forHTTPHeaderField: "Authorization") }
        return request
    }

    static func mediaPath(_ path: String) throws -> String {
        guard path.utf8.count <= 512, !path.contains(".."),
              path.range(of: #"^/?galleries/[A-Za-z0-9_-]+/[A-Za-z0-9_.-]+\.(?:webp|png|jpe?g|gif|avif)\z"#,
                         options: [.regularExpression, .caseInsensitive]) != nil else { throw ShelfError.invalidURL }
        return path.hasPrefix("/") ? String(path.dropFirst()) : path
    }

    static func cdn(_ candidates: [String], thumbnail: Bool) -> [URL] {
        let prefix = thumbnail ? "t" : "i"
        var seen = Set<URL>()
        let allowed = candidates.compactMap { text -> URL? in
            guard let url = URL(string: text), urlAllowed(url), url.path == "" || url.path == "/",
                  url.query == nil, let host = url.host,
                  host.range(of: "^" + prefix + #"[0-9]*\.nhentai\.net\z"#, options: .regularExpression) != nil,
                  seen.insert(url).inserted else { return nil }
            return url
        }
        if !allowed.isEmpty { return allowed }
        return [URL(string: "https://\(prefix)1.\(domain)")!]
    }

    static func publicFile(_ url: URL) throws -> URLRequest {
        guard urlAllowed(url) else { throw ShelfError.invalidURL }
        var request = URLRequest(url: url)
        request.setValue(agent, forHTTPHeaderField: "User-Agent")
        return request
    }

    /// The site can return a relative URL or an absolute CDN URL. Always build
    /// an independent public request so an API key never reaches the image host.
    static func avatarRequest(_ value: String) throws -> URLRequest {
        guard (1...2048).contains(value.utf8.count), !value.contains("\\"),
              let origin = URL(string: "https://\(domain)/"),
              let url = URL(string: value, relativeTo: origin)?.absoluteURL,
              urlAllowed(url), !url.path.isEmpty, !url.path.lowercased().hasPrefix("/api/"),
              !url.path.contains("..") else { throw ShelfError.invalidURL }
        var request = try publicFile(url)
        request.setValue("image/*", forHTTPHeaderField: "Accept")
        return request
    }

    static func validate(_ request: URLRequest) throws {
        guard let url = request.url, urlAllowed(url) else { throw ShelfError.invalidURL }
        if request.value(forHTTPHeaderField: "Authorization") != nil {
            guard url.host == domain, url.path.hasPrefix(apiRoot), !url.path.contains("..") else {
                throw ShelfError.invalidURL
            }
        }
    }

    static func retryDelay(_ text: String?, now: Date = Date()) -> Int {
        guard let text else { return 60 }
        if let seconds = Int(text) { return min(86_400, max(1, seconds)) }
        let parser = DateFormatter()
        parser.locale = Locale(identifier: "en_US_POSIX")
        parser.timeZone = TimeZone(secondsFromGMT: 0)
        parser.dateFormat = "EEE',' dd MMM yyyy HH':'mm':'ss z"
        guard let date = parser.date(from: text) else { return 60 }
        return min(86_400, max(1, Int(ceil(date.timeIntervalSince(now)))))
    }

    static func check(_ response: HTTPURLResponse, method: String, resumed: Bool = false) throws {
        switch response.statusCode {
        case 200: break
        case 201, 204: guard method != "GET" else { throw ShelfError.invalidResponse }
        case 206: guard resumed else { throw ShelfError.invalidResponse }
        case 401: throw ShelfError.expired
        case 403: throw ShelfError.restricted
        case 404: throw ShelfError.missing
        case 429: throw ShelfError.tooMany(retryDelay(response.value(forHTTPHeaderField: "Retry-After")))
        case 300...399: throw ShelfError.invalidURL
        default: throw ShelfError.server(response.statusCode)
        }
        if ["text/html", "application/xhtml+xml"].contains(response.mimeType ?? "") {
            throw ShelfError.invalidResponse
        }
    }
}

/// Service-wide backoff, with independent sliding windows for API routes.
actor Throttle {
    enum MediaPriority: Int, Sendable { case maintenance, speculative, thumbnail, nearby, visible }
    @TaskLocal static var demand: MediaPriority?
    nonisolated let transfers = WorkLimit(5)
    private struct Ticket: Sendable {
        let id = UUID()
        let priority: MediaPriority
        let shared = SharedPriority.current
        let created = ContinuousClock.now
        let media: Bool
        let favorites: Bool
        var blocked = Date.distantPast
        func rank(at now: ContinuousClock.Instant) -> Int {
            // A waiting item gains one priority tier every two seconds.
            (shared?.level() ?? priority.rawValue) + Int(created.duration(to: now).components.seconds / 2)
        }
    }
    private var pending = [Ticket]()

    nonisolated static func priority(for path: String, page: Int = 1) -> MediaPriority {
        if let demand { return demand }
        if path == "tags/ids" || path == "favorites" || path.hasSuffix("/download") { return .maintenance }
        if page > 1 || path.hasSuffix("/related") { return .speculative }
        if path == "search" || path == "galleries/tagged" || path.hasPrefix("tags/") { return .nearby }
        return .visible
    }
    nonisolated let status: RequestStatus
    private let remember: @Sendable (Date) -> Void
    private var until = Date.distantPast
    private var calls = [String: [Date]]()
    private var nextMedia = Date.distantPast
    private var nextAPI = Date.distantPast
    private var nextFavorites = Date.distantPast

    init(resumeUntil: Date? = nil, remember: @escaping @Sendable (Date) -> Void = { _ in }) {
        // Keep the service's Retry-After across relaunches without storing the
        // request, account, response or local queue. A stale timer has no effect.
        if let date = resumeUntil, date.timeIntervalSinceNow > 0 {
            until = min(date, Date().addingTimeInterval(86_400))
        }
        self.remember = remember
        status = RequestStatus(serverUntil: until == .distantPast ? nil : until)
    }

    func take(path: String, signedIn: Bool, now: Date = Date()) throws {
        if until > now { throw ShelfError.tooMany(max(1, Int(ceil(until.timeIntervalSince(now))))) }
        if path == "media" { return }
        let byKind = path.hasPrefix("tags/") && path != "tags/ids"
        let route = byKind ? "tags/*" : path.replacingOccurrences(of: #"/[0-9]+(?=/|$)"#, with: "/*", options: .regularExpression)
        let count: Int
        switch route {
        case "galleries/popular": count = 8
        case "search": count = signedIn ? 20 : 10
        case "galleries/*": count = signedIn ? 45 : 20
        case "galleries/*/related": count = signedIn ? 30 : 12
        case "galleries/*/favorite", "tags/ids": count = 15
        case "galleries/*/download": count = 7
        case "favorites": count = 25
        case "user": count = 45
        default: count = signedIn ? 30 : 15
        }
        let window: TimeInterval = route == "galleries/*/download" ? 301 : 60
        var recent = (calls[route] ?? []).filter { now.timeIntervalSince($0) < window }
        if recent.count >= count, let first = recent.first {
            throw ShelfError.tooMany(max(1, Int(ceil(window - now.timeIntervalSince(first)))))
        }
        recent.append(now)
        calls[route] = recent
    }

    /// Queue locally *before* sending. Only a request with an actual slot
    /// consumes budget. Cancellation, including offscreen items, abandons the wait.
    func acquire(path: String, signedIn: Bool, priority: MediaPriority? = nil) async throws {
        let media = path == "media"
        let ticket = Ticket(priority: priority ?? Self.priority(for: path), media: media, favorites: path == "favorites")
        pending.append(ticket)
        defer { pending.removeAll { $0.id == ticket.id } }
        while true {
            try Task.checkCancellation()
            let now = Date()
            if until > now { throw ShelfError.tooMany(max(1, Int(ceil(until.timeIntervalSince(now))))) }
            let start = media ? nextMedia : path == "favorites" ? max(nextAPI, nextFavorites) : nextAPI
            if start > now {
                try await Task.sleep(for: .seconds(start.timeIntervalSince(now)))
                continue
            }
            let instant = ContinuousClock.now
            let candidate = pending.filter {
                $0.media == media && $0.blocked <= now && (!$0.favorites || nextFavorites <= now)
            }.max { $0.rank(at: instant) < $1.rank(at: instant) }
            if candidate?.id != ticket.id {
                try await Task.sleep(for: .milliseconds(12))
                continue
            }
            do {
                try take(path: path, signedIn: signedIn, now: now)
                if media { nextMedia = now.addingTimeInterval(0.12) }
                else {
                    nextAPI = now.addingTimeInterval(0.24)
                    if path == "favorites" { nextFavorites = now.addingTimeInterval(1.2) }
                }
                return
            } catch ShelfError.tooMany(let wait) where until <= now {
                let deadline = now.addingTimeInterval(Double(wait))
                if let index = pending.firstIndex(where: { $0.id == ticket.id }) { pending[index].blocked = deadline }
                let ticket = UUID()
                await status.waiting(ticket, until: deadline)
                do { try await Task.sleep(for: .seconds(wait)) }
                catch {
                    await status.waiting(ticket, until: nil)
                    throw error
                }
                await status.waiting(ticket, until: nil)
            }
        }
    }

    func hold(_ seconds: Int, now: Date = Date()) async {
        until = max(until, now.addingTimeInterval(TimeInterval(seconds)))
        remember(until)
        await status.pause(until: until)
    }
}
