#if os(iOS) && canImport(NHShelfRust)
import Foundation

private final class LocalOnly: NSObject, URLSessionTaskDelegate {
    func urlSession(_ session: URLSession, task: URLSessionTask, willPerformHTTPRedirection response: HTTPURLResponse,
                    newRequest request: URLRequest, completionHandler: @escaping @Sendable (URLRequest?) -> Void) {
        completionHandler(nil)
    }
}

struct WindowsPeer: Codable, Sendable {
    let address: URL
    private var token: String?
    private static let session: URLSession = {
        let config = URLSessionConfiguration.ephemeral
        config.httpCookieStorage = nil
        config.httpShouldSetCookies = false
        config.urlCache = nil
        config.urlCredentialStorage = nil
        config.timeoutIntervalForRequest = 12
        return URLSession(configuration: config, delegate: LocalOnly(), delegateQueue: nil)
    }()

    init(_ text: String) throws {
        let input = text.trimmingCharacters(in: .whitespacesAndNewlines)
        guard let url = URL(string: input.hasPrefix("http://") ? input : "http://" + input),
              let host = url.host, let port = url.port, (1024...65535).contains(port),
              url.user == nil, url.password == nil, url.query == nil, url.fragment == nil,
              url.path.isEmpty || url.path == "/" else { throw ExchangeIssue("请填写电脑显示的局域网 IP 和端口。") }
        let parts = host.split(separator: ".").compactMap { UInt8($0) }
        guard parts.count == 4, parts.map(String.init).joined(separator: ".") == host,
              parts[0] == 10 || (parts[0] == 192 && parts[1] == 168) ||
              (parts[0] == 172 && (16...31).contains(parts[1])) || host == "127.0.0.1" else {
            throw ExchangeIssue("只支持本地 IPv4 地址。")
        }
        address = URL(string: "http://\(host):\(port)")!
    }

    private func post(_ endpoint: String, _ body: Data) async throws -> (Data, HTTPURLResponse) {
        var request = URLRequest(url: address.appendingPathComponent("api/" + endpoint))
        request.httpMethod = "POST"
        request.httpBody = body
        request.setValue("application/json", forHTTPHeaderField: "Content-Type")
        request.setValue("mobile", forHTTPHeaderField: "X-NHShelf")
        request.setValue(address.absoluteString, forHTTPHeaderField: "Origin")
        if let token { request.setValue("nhs_\(address.port!)=\(token)", forHTTPHeaderField: "Cookie") }
        let (data, response) = try await Self.session.data(for: request)
        guard let http = response as? HTTPURLResponse else { throw ShelfError.invalidResponse }
        switch http.statusCode {
        case 200: return (data, http)
        case 401: throw ExchangeIssue(endpoint == "pair" ? "配对码错误或已过期。" : "授权已失效，请移除后重新配对。")
        case 422 where endpoint == "pair": throw ExchangeIssue("电脑未开启信任设备，请关闭「记住设备」重试。")
        case 429: throw ExchangeIssue("请求过多，请稍后重试。")
        default: throw ExchangeIssue("电脑未接受请求，请检查作品和连接。")
        }
    }

    func pair(code: String, remember: Bool) async throws -> Self {
        let body = try JSONSerialization.data(withJSONObject: ["code": code, "remember": remember])
        let (_, response) = try await post("pair", body)
        guard let header = response.value(forHTTPHeaderField: "Set-Cookie"),
              let cookie = HTTPCookie.cookies(withResponseHeaderFields: ["Set-Cookie": header], for: address)
                .first(where: { $0.name == "nhs_\(address.port!)" }),
              cookie.value.count == 64, cookie.value.allSatisfy(\.isHexDigit) else { throw ShelfError.invalidResponse }
        var peer = self
        peer.token = cookie.value
        return peer
    }

    func logout() async throws { _ = try await post("logout", Data("{}".utf8)) }

    struct Position: Decodable, Sendable {
        let id, pages, page: Int
        let title: String
    }

    func read(id: Int, total: Int) async throws -> Position {
        struct Response: Decodable { let item: Position; let local: Bool }
        let body = try JSONSerialization.data(withJSONObject: ["op":"read", "source":"online", "id":id])
        let (data, _) = try await post("action", body)
        let result = try JSONDecoder().decode(Response.self, from: data)
        guard !result.local, result.item.id == id, result.item.pages == total, (0...total).contains(result.item.page)
        else { throw ExchangeIssue("电脑使用本地副本或作品版本不符，未同步。") }
        return result.item
    }

    func submit(_ base: Position, page: Int) async throws -> (Position, Bool) {
        struct Response: Decodable { let ok: Bool; let conflict: Bool?; let page: Int }
        guard (1...base.pages).contains(page) else { throw ShelfError.invalidBook }
        let body = try JSONSerialization.data(withJSONObject: ["op":"progress", "id":base.id, "page":page,
                                                               "basePage":base.page, "source":"online"])
        let (data, _) = try await post("action", body)
        let response = try JSONDecoder().decode(Response.self, from: data)
        if response.conflict == true { return (try await read(id: base.id, total: base.pages), true) }
        guard response.ok, response.page == page else { throw ShelfError.invalidResponse }
        return (Position(id: base.id, pages: base.pages, page: page, title: base.title), false)
    }
}
#endif
