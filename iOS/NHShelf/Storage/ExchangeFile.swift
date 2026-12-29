#if canImport(NHShelfRust)
import Foundation
import CryptoKit
import NHShelfRust

struct ExchangeIssue: LocalizedError {
    let message: String
    init(_ message: String) { self.message = message }
    var errorDescription: String? { message }
}

enum ExchangeFile {
    private static let limit = 32 * 1024 * 1024
    private static let manifestLimit = 12 * 1024 * 1024

    static func newCode() -> String {
        SymmetricKey(size: .bits256).withUnsafeBytes { Data($0).base64EncodedString() }
    }

    private static func key(_ code: String) throws -> Data {
        var text = code.trimmingCharacters(in: .whitespacesAndNewlines)
            .replacingOccurrences(of: "-", with: "+").replacingOccurrences(of: "_", with: "/")
        if text.count == 43 { text += "=" }
        guard let bytes = Data(base64Encoded: text), bytes.count == 32 else {
            throw ExchangeIssue("请填写此交换文件的 32 字节 Base64 恢复码。")
        }
        return bytes
    }

    static func seal(_ data: Data, code: String) throws -> Data {
        guard data.count <= limit - 65 else { throw ShelfError.oversized }
        let bytes = try key(code)
        let box = try AES.GCM.seal(data, using: SymmetricKey(data: bytes))
        guard let combined = box.combined else { throw ShelfError.badBackup }
        return BackupEnvelope.header(bytes) + combined
    }

    private static func decrypt(_ data: Data, code: String, android: Bool) throws -> Data {
        let bytes = try key(code)
        guard android || data.starts(with: BackupEnvelope.header(bytes)),
              let box = try? AES.GCM.SealedBox(combined: data.dropFirst(android ? 1 : 37)),
              let clear = try? AES.GCM.open(box, using: SymmetricKey(data: bytes)) else {
            throw ExchangeIssue("恢复码不正确或文件已损坏。")
        }
        return clear
    }

    // Android archives may contain private books. Read only the first manifest.
    private static func manifest(_ url: URL) throws -> Data {
        var raw: OpaquePointer?
        var count = 0
        guard nh_raw_open(url.path, &raw, &count) == 0, let raw else { throw ShelfError.badBackup }
        defer { nh_close(raw) }
        var info = NHEntry()
        guard count > 0, nh_raw_info(raw, 0, &info),
              String(decoding: UnsafeBufferPointer(start: info.name, count: info.name_len), as: UTF8.self) == "shelf.dat",
              info.size > 1, info.size <= manifestLimit else { throw ShelfError.badBackup }
        var data = Data(count: Int(info.size))
        guard data.withUnsafeMutableBytes({
            nh_raw_read(raw, 0, info.crc, $0.bindMemory(to: UInt8.self).baseAddress, $0.count)
        }) else { throw ShelfError.badBackup }
        return data
    }

    static func read(_ url: URL, code: String) throws -> Data {
        let access = url.startAccessingSecurityScopedResource()
        defer { if access { url.stopAccessingSecurityScopedResource() } }
        return try FolderAccess.coordinated(url) { file in
            let handle = try FileHandle(forReadingFrom: file)
            defer { try? handle.close() }
            let prefix = try handle.read(upToCount: 5) ?? Data()
            if prefix.starts(with: [80,75]) {
                return try decode(manifest(file), code: code, android: true)
            }
            let records = url.pathExtension.lowercased() == "nhrecords"
            let cap = records ? manifestLimit : limit
            try handle.seek(toOffset: 0)
            guard let data = try handle.read(upToCount: cap + 1), data.count <= cap else { throw ShelfError.oversized }
            if records {
                let digest = SHA256.hash(data: data).map { String(format: "%02x", $0) }.joined()
                guard url.lastPathComponent.lowercased() == "nhshelf-\(digest).nhrecords", data.first == 0 else {
                    throw ExchangeIssue("增量文件名或内容校验失败。请使用原始文件。")
                }
            }
            return try decode(data, code: code, android: records)
        }
    }

    static func decode(_ input: Data, code: String, android: Bool = false) throws -> Data {
        let clear: Data
        if android {
            switch input.first {
            case 0: clear = Data(input.dropFirst())
            case 1: clear = try decrypt(input, code: code, android: true)
            default: throw ExchangeIssue("不支持此 Android 清单版本。")
            }
        } else if input.starts(with: BackupEnvelope.magic) {
            clear = try decrypt(input, code: code, android: false)
        } else {
            guard !input.starts(with: "NHSF".utf8) else { throw ExchangeIssue("不支持此加密文件版本。") }
            clear = input
        }
        guard let object = try JSONSerialization.jsonObject(with: clear) as? [String: Any] else { throw ShelfError.badBackup }
        if android || object["library"] != nil {
            if android && object["version"] as? Int != 1 { throw ExchangeIssue("不支持此 Android 备份版本。") }
            if let text = object["exchange"] as? String { return Data(text.utf8) }
            guard let doc = object["exchange"] as? [String: Any] else {
                throw ExchangeIssue("未找到公共书架记录。Apple 原生备份请使用原来的恢复入口。")
            }
            return try JSONSerialization.data(withJSONObject: doc)
        }
        return clear
    }
}

struct ExchangePlan: Sendable {
    let original: Library
    let library: Library
    let prior: Data?
    let baseline: Data
    let profile: String
    let summary: String
}

extension DiskShelf {
    private var exchangeURL: URL { paths.root.appendingPathComponent("PublicShelf-v1.json") }

    func exchangeBaseline() throws -> Data? {
        guard FileManager.default.fileExists(atPath: exchangeURL.path) else { return nil }
        return try Data(contentsOf: exchangeURL)
    }

    private func exchangeService() throws -> PublicShelf {
        let url = paths.root.appendingPathComponent("ExchangeDevice")
        let id: String
        if FileManager.default.fileExists(atPath: url.path) {
            id = try String(contentsOf: url, encoding: .utf8)
        } else {
            id = UUID().uuidString
            try Data(id.utf8).write(to: url, options: .atomic)
        }
        return PublicShelf(owner: paths.profile, alias: paths.profile.key, device: id)
    }

    func prepareExchange(_ library: Library, input: URL? = nil, code: String = "", delta: Bool = false)
        throws -> (ExchangePlan, Data) {
        let service = try exchangeService()
        let prior = try exchangeBaseline()
        let copy = PortableShelf(profile: service.alias, library: library, options: AppOptions(), credential: nil)
        if let input {
            let incoming = try ExchangeFile.read(input, code: code)
            let summary = try service.inspect(incoming, library: library)
            let result = try service.receive(incoming, into: copy, previous: prior)
            var added = 0, removed = 0, later = 0, progress = 0
            for (key, old) in library.entries {
                guard let new = result.library.entries[key] else { continue }
                if old.favorite != new.favorite { if new.favorite { added += 1 } else { removed += 1 } }
                if old.laterAt != new.laterAt { later += 1 }
                if old.page != new.page || old.finished != new.finished { progress += 1 }
            }
            let details = "收藏新增 \(added) · 取消 \(removed)\n待读变化 \(later) · 进度变化 \(progress)\n" + summary
            return (ExchangePlan(original: library, library: result.library, prior: prior, baseline: result.baseline,
                                 profile: service.alias, summary: details), Data())
        }
        let full = try service.export(copy, previous: prior)
        let output = delta ? try service.export(copy, previous: prior, delta: true) : full
        guard output.count <= 32 * 1024 * 1024 else { throw ShelfError.oversized }
        let bytes = code.isEmpty ? output : try ExchangeFile.seal(output, code: code)
        return (ExchangePlan(original: library, library: library, prior: prior, baseline: full, profile: service.alias,
                             summary: delta ? "增量已导出" : "公共书架已导出"), bytes)
    }

    func commitExchange(_ plan: ExchangePlan) throws {
        guard plan.profile == paths.profile.key, try exchangeBaseline() == plan.prior else { throw ShelfError.syncMismatch }
        try plan.baseline.write(to: exchangeURL, options: .atomic)
    }
}
#endif
