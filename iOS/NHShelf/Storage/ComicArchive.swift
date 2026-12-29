import Foundation
import zlib

/// A constrained ZIP32 reader and store-only writer for CBZ. Only the central
/// directory and the page being read are needed, even for a large mounted ZIP.
/// Entry names are never used as filesystem paths.
struct ComicArchive: Sendable {
    struct Entry: Sendable {
        let name: String
        let method: UInt16
        let checksum: UInt32
        let uncompressed: Int
        fileprivate let compressed: Int
        fileprivate let local: Int
        fileprivate let flags: UInt16
        fileprivate let rawName: Data
        fileprivate let boundary: Int
    }

    private let url: URL
    let entries: [Entry]
    // ZIP directory checksums are suggestions only. A page-by-page digest
    // is needed for a confirmed copy and reliable pagination.
    var listingKey: String {
        entries.map { "\($0.uncompressed)/\($0.checksum)" }.joined(separator: "|").cacheID
    }
    let metadata: ComicMetadata?
    static let extensions: Set<String> = ["jpg", "jpeg", "png", "gif", "webp", "avif", "heic", "heif", "tif", "tiff"]

    init(url: URL) throws {
        let file = try FileHandle(forReadingFrom: url)
        defer { try? file.close() }
        try self.init(url: url, file: file)
    }

    init(url: URL, file: FileHandle) throws {
        self.url = url
        let length = try file.seekToEnd()
        guard length <= UInt64(Limits.archiveBytes) else { throw ShelfError.oversized }
        let size = Int(length)
        guard size >= 22 else { throw ShelfError.corruptArchive }
        let tail = max(0, size - 65557)
        let endData = try file.bytes(at: tail, count: size - tail)
        var footer: Int?
        for offset in stride(from: endData.count - 22, through: 0, by: -1) {
            if endData.u32(offset) == 0x06054b50 && offset + 22 + Int(endData.u16(offset + 20)) == endData.count {
                footer = offset
                break
            }
        }
        guard let end = footer else { throw ShelfError.corruptArchive }
        let count = Int(endData.u16(end + 10))
        guard endData.u16(end + 4) == 0, endData.u16(end + 6) == 0,
              Int(endData.u16(end + 8)) == count, count < 65535 else { throw ShelfError.unsupportedArchive }
        let central = Int(endData.u32(end + 16))
        let directorySize = Int(endData.u32(end + 12))
        guard central + directorySize == tail + end else { throw ShelfError.corruptArchive }
        guard directorySize <= 32 * 1024 * 1024 else { throw ShelfError.oversized }
        let data = try file.bytes(at: central, count: directorySize)
        var cursor = 0
        var output: [Entry] = []
        var info: Entry?
        var expanded = 0
        for _ in 0..<count {
            try Task.checkCancellation()
            guard cursor + 46 <= directorySize, data.u32(cursor) == 0x02014b50 else { throw ShelfError.corruptArchive }
            let length = Int(data.u16(cursor + 28))
            let nameStart = cursor + 46
            let next = nameStart + length + Int(data.u16(cursor + 30)) + Int(data.u16(cursor + 32))
            guard length > 0, length <= 4096, next <= directorySize else { throw ShelfError.corruptArchive }
            let rawName = data.subdata(in: nameStart..<nameStart + length)
            let name = String(data: rawName, encoding: .utf8) ?? String(decoding: rawName, as: UTF8.self)
            let parts = name.split(separator: "/", omittingEmptySubsequences: false)
            guard !name.hasPrefix("/"), !name.contains("\\"), !name.contains("\0"), !name.contains(":"),
                  !parts.contains(".."), data.u32(cursor + 38) >> 28 != 0xA else {
                throw ShelfError.unsupportedArchive
            }
            defer { cursor = next }
            if parts.contains(where: { $0.hasPrefix(".") || $0 == "__MACOSX" }) { continue }
            let isInfo = parts.last?.lowercased() == "comicinfo.xml"
            guard isInfo || Self.extensions.contains((name as NSString).pathExtension.lowercased()) else { continue }
            let flags = data.u16(cursor + 8)
            let method = data.u16(cursor + 10)
            let checksum = data.u32(cursor + 16)
            let compressed = Int(data.u32(cursor + 20))
            let size = Int(data.u32(cursor + 24))
            let local = Int(data.u32(cursor + 42))
            if isInfo {
                guard (info == nil || parts.count == 1), (flags & 0x41) == 0, method == 0 || method == 8,
                      (1...ComicMetadata.limit).contains(size), (1...ComicMetadata.limit).contains(compressed),
                      local + 30 + length + compressed <= central else { continue }
                info = Entry(name: name, method: method, checksum: checksum, uncompressed: size, compressed: compressed,
                             local: local, flags: flags, rawName: rawName, boundary: central)
                continue
            }
            guard (flags & 0x41) == 0, method == 0 || method == 8 else { throw ShelfError.unsupportedArchive }
            expanded += size
            guard size > 0, size <= Limits.imageBytes, compressed <= Limits.imageBytes + 65536,
                  expanded <= Limits.archiveBytes, output.count < Limits.pageCount else { throw ShelfError.oversized }
            guard compressed > 0, local + 30 + length + compressed <= central else { throw ShelfError.corruptArchive }
            output.append(Entry(name: name, method: method, checksum: checksum, uncompressed: size, compressed: compressed,
                                local: local, flags: flags, rawName: rawName, boundary: central))
        }
        guard cursor == directorySize else { throw ShelfError.corruptArchive }
        guard !output.isEmpty else { throw ShelfError.emptyImport }
        self.entries = output.sorted { $0.name.localizedStandardCompare($1.name) == .orderedAscending }
        self.metadata = info.flatMap { try? Self.contents($0, from: file) }.flatMap(ComicMetadata.init)
    }

    func contents(at index: Int) throws -> Data {
        guard entries.indices.contains(index) else { throw ShelfError.corruptArchive }
        let file = try FileHandle(forReadingFrom: url)
        defer { try? file.close() }
        return try Self.contents(entries[index], from: file)
    }

    /// The short header probe is only for layout. Full page reads always validate CRC.
    static func contents(_ item: Entry, from file: FileHandle, headerOnly: Bool = false) throws -> Data {
        let header = try file.bytes(at: item.local, count: 30 + item.rawName.count)
        guard header.u32(0) == 0x04034b50, header.u16(6) == item.flags, header.u16(8) == item.method,
              Int(header.u16(26)) == item.rawName.count, header.dropFirst(30).elementsEqual(item.rawName) else {
            throw ShelfError.corruptArchive
        }
        let start = item.local + header.count + Int(header.u16(28))
        guard start + item.compressed <= item.boundary else { throw ShelfError.corruptArchive }
        let bytes = try file.bytes(at: start, count: headerOnly ? min(item.compressed, 16384) : item.compressed)
        let output: Data
        if item.method == 0 {
            guard item.compressed == item.uncompressed else { throw ShelfError.corruptArchive }
            output = bytes
        } else {
            #if canImport(NHShelfRust)
            // ABI 1 checks StreamEnd, both byte counts and CRC. Layout needs a prefix only.
            if !headerOnly, AppleCore.abiVersion == 1 {
                return try AppleCore.inflate(bytes, size: item.uncompressed, crc: item.checksum)
            }
            #endif
            var result = Data(count: headerOnly ? min(item.uncompressed, 16384) : item.uncompressed)
            let used = result.withUnsafeMutableBytes { (destination: UnsafeMutableRawBufferPointer) -> Int in
                bytes.withUnsafeBytes { (source: UnsafeRawBufferPointer) -> Int in
                    var stream = z_stream()
                    guard inflateInit2_(&stream, -MAX_WBITS, ZLIB_VERSION, Int32(MemoryLayout<z_stream>.size)) == Z_OK
                    else { return 0 }
                    defer { inflateEnd(&stream) }
                    stream.next_in = UnsafeMutablePointer(mutating: source.bindMemory(to: UInt8.self).baseAddress)
                    stream.avail_in = UInt32(source.count)
                    stream.next_out = destination.bindMemory(to: UInt8.self).baseAddress
                    stream.avail_out = UInt32(destination.count)
                    let status = inflate(&stream, headerOnly ? Z_NO_FLUSH : Z_FINISH)
                    if headerOnly && (status == Z_OK || status == Z_STREAM_END) { return Int(stream.total_out) }
                    guard status == Z_STREAM_END && stream.total_out == item.uncompressed &&
                            stream.total_in == item.compressed else { return 0 }
                    return Int(stream.total_out)
                }
            }
            guard used > 0 else { throw ShelfError.corruptArchive }
            result.count = used
            output = result
        }
        if !headerOnly, output.checksum != item.checksum { throw ShelfError.corruptArchive }
        return output
    }
    /// JPEG, WebP and PNG are already compressed. Store the original bytes without recompression.
    static func write(to url: URL, count: Int, page: (Int) throws -> (Data, String)) throws {
        guard (1...Limits.pageCount).contains(count) else { throw ShelfError.invalidBook }
        try Data().write(to: url, options: .withoutOverwriting)
        var finished = false
        defer { if !finished { try? FileManager.default.removeItem(at: url) } }
        let handle = try FileHandle(forWritingTo: url)
        defer { try? handle.close() }
        var directory = Data()
        var offset = 0
        for n in 1...count {
            try Task.checkCancellation()
            let (data, ext) = try page(n)
            guard Self.extensions.contains(ext), !data.isEmpty, data.count <= Limits.imageBytes else {
                throw ShelfError.invalidImage
            }
            let name = Data(String(format: "%05d.%@", n, ext).utf8)
            var fields = Data()
            fields.word(20)
            fields.word(0)
            fields.word(0)
            fields.word(0)
            fields.word(33) // 1980-01-01
            fields.long(data.checksum)
            fields.long(UInt32(data.count))
            fields.long(UInt32(data.count))
            fields.word(UInt16(name.count))
            fields.word(0)
            var local = Data()
            local.long(0x04034b50)
            local.append(fields)
            local.append(name)
            directory.long(0x02014b50)
            directory.word(20)
            directory.append(fields)
            directory.word(0)
            directory.word(0)
            directory.word(0)
            directory.long(0)
            directory.long(UInt32(offset))
            directory.append(name)
            offset += local.count + data.count
            guard offset + directory.count + 22 <= Limits.archiveBytes else { throw ShelfError.oversized }
            try handle.write(contentsOf: local)
            try handle.write(contentsOf: data)
        }
        var end = Data()
        end.long(0x06054b50)
        end.long(0)
        end.word(UInt16(count))
        end.word(UInt16(count))
        end.long(UInt32(directory.count))
        end.long(UInt32(offset))
        end.word(0)
        try handle.write(contentsOf: directory)
        try handle.write(contentsOf: end)
        try handle.synchronize()
        finished = true
    }
}

private extension FileHandle {
    func bytes(at offset: Int, count: Int) throws -> Data {
        if count == 0 { return Data() }
        try seek(toOffset: UInt64(offset))
        guard let bytes = try read(upToCount: count), bytes.count == count else { throw ShelfError.corruptArchive }
        return bytes
    }
}

private extension Data {
    func u16(_ i: Int) -> UInt16 { UInt16(self[i]) | (UInt16(self[i + 1]) << 8) }
    func u32(_ i: Int) -> UInt32 { UInt32(u16(i)) | (UInt32(u16(i + 2)) << 16) }
    mutating func word(_ value: UInt16) {
        append(UInt8(truncatingIfNeeded: value))
        append(UInt8(truncatingIfNeeded: value >> 8))
    }
    mutating func long(_ value: UInt32) {
        word(UInt16(truncatingIfNeeded: value))
        word(UInt16(truncatingIfNeeded: value >> 16))
    }
    var checksum: UInt32 {
        #if canImport(NHShelfRust)
        AppleCore.crc32(self)
        #else
        withUnsafeBytes { bytes in
            UInt32(truncatingIfNeeded: crc32(0, bytes.bindMemory(to: UInt8.self).baseAddress, UInt32(bytes.count)))
        }
        #endif
    }
}
