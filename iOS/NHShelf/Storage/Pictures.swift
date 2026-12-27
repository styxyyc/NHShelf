import Foundation
import ImageIO
import UniformTypeIdentifiers

struct ImageInfo: Sendable {
    let width: Int
    let height: Int
    let ext: String
}

enum PictureCodec {
    static func info(_ data: Data, verify: Bool = false) throws -> ImageInfo {
        guard data.count <= Limits.imageBytes,
              let input = CGImageSourceCreateWithData(data as CFData, nil),
              let format = CGImageSourceGetType(input),
              let ext = UTType(format as String)?.preferredFilenameExtension?.lowercased(),
              ComicArchive.extensions.contains(ext),
              let attrs = CGImageSourceCopyPropertiesAtIndex(input, 0, nil) as? [CFString: Any],
              let w = attrs[kCGImagePropertyPixelWidth] as? Int,
              let h = attrs[kCGImagePropertyPixelHeight] as? Int,
              w > 0, h > 0, w <= 100_000, h <= 100_000, w * h <= 90_000_000,
              CGImageSourceGetStatus(input) == .statusComplete else { throw ShelfError.invalidImage }
        if verify { _ = try thumbnail(input, pixels: 192) }
        let rotated = (5...8).contains(attrs[kCGImagePropertyOrientation] as? Int ?? 1)
        return ImageInfo(width: rotated ? h : w, height: rotated ? w : h, ext: ext)
    }

    static func decode(_ data: Data, pixels: Int) throws -> CGImage {
        _ = try info(data)
        guard let input = CGImageSourceCreateWithData(data as CFData, nil) else { throw ShelfError.invalidImage }
        return try thumbnail(input, pixels: pixels)
    }

    private static func thumbnail(_ input: CGImageSource, pixels: Int) throws -> CGImage {
        let options = [kCGImageSourceCreateThumbnailFromImageAlways: true,
                       kCGImageSourceCreateThumbnailWithTransform: true,
                       kCGImageSourceShouldCacheImmediately: true,
                       kCGImageSourceThumbnailMaxPixelSize: min(4096, max(48, pixels))] as [CFString: Any]
        guard let bitmap = CGImageSourceCreateThumbnailAtIndex(input, 0, options as CFDictionary) else {
            throw ShelfError.invalidImage
        }
        return bitmap
    }

    static func png(_ image: CGImage) throws -> Data {
        let data = NSMutableData()
        guard let output = CGImageDestinationCreateWithData(data, UTType.png.identifier as CFString, 1, nil)
        else { throw ShelfError.invalidImage }
        CGImageDestinationAddImage(output, image, nil)
        guard CGImageDestinationFinalize(output) else { throw ShelfError.invalidImage }
        return data as Data
    }
}

struct SampleArt: Sendable {
    let directory: URL

    static var bundled: SampleArt {
        #if os(macOS)
        return SampleArt(directory: URL(fileURLWithPath: FileManager.default.currentDirectoryPath)
            .appendingPathComponent("NHShelf/Resources"))
        #else
        return SampleArt(directory: Bundle.main.resourceURL ?? Bundle.main.bundleURL)
        #endif
    }

    func data(_ index: Int) throws -> Data {
        guard (0..<15).contains(index) else { throw ShelfError.invalidImage }
        if index >= 12 {
            return try Data(contentsOf: directory.appendingPathComponent("Tide-\(index - 11).png"), options: .mappedIfSafe)
        }
        return try PictureCodec.png(Self.tile(index, atlas: atlas()))
    }

    func atlas() throws -> CGImage {
        let url = directory.appendingPathComponent("Shelf.png")
        let options = [kCGImageSourceShouldCacheImmediately: true] as CFDictionary
        guard let source = CGImageSourceCreateWithURL(url as CFURL, nil),
              let image = CGImageSourceCreateImageAtIndex(source, 0, options) else { throw ShelfError.invalidImage }
        return image
    }

    static func tile(_ index: Int, atlas: CGImage) throws -> CGImage {
        guard (0..<12).contains(index) else { throw ShelfError.invalidImage }
        let w = CGFloat(atlas.width) / 4, h = CGFloat(atlas.height) / 3
        let tile = CGRect(x: CGFloat(index % 4) * w, y: CGFloat(index / 4) * h, width: w, height: h)
        guard let cover = atlas.cropping(to: tile.insetBy(dx: 3, dy: 3)) else { throw ShelfError.invalidImage }
        return cover
    }
}
