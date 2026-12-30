using System;
using System.Buffers.Binary;
namespace Shelf.Reading;
// Format policy from 5.8 App/Core/PageDecoder.cs
internal static partial class Pixels
{
    internal enum Route : uint { Original, RgbPng, WebP, Windows }

    internal static Route Select(ReadOnlySpan<byte> data, int srcWidth, int srcHeight, int w, int h)
    {
        if (data.Length is < 33 or > 64 * 1024 * 1024 || w is < 1 or > 3600 || h is < 1 or > 6400
            || (long)w * h < 1_000_000) return Route.Original;
        // WIC's scaled JPEG output differs visibly around high-contrast
        // edges. All resizing stays on the existing ImageSharp path.
        if (w != srcWidth || h != srcHeight) return Route.Original;
        if (data[0] == 0xff && data[1] == 0xd8)
            return PlainJpeg(data, srcWidth, srcHeight) ? Route.Windows : Route.Original;
        if (data.StartsWith("RIFF"u8) && BinaryPrimitives.ReadUInt32LittleEndian(data[4..]) == data.Length - 8
            && data[8..12].SequenceEqual("WEBP"u8)
            && (data[12..16].SequenceEqual("VP8 "u8) || data[12..16].SequenceEqual("VP8L"u8)))
            return Route.WebP;

        ReadOnlySpan<byte> pngHeader = [137, 80, 78, 71, 13, 10, 26, 10, 0, 0, 0, 13, 73, 72, 68, 82];
        if (!data.StartsWith(pngHeader)
           || BinaryPrimitives.ReadUInt32BigEndian(data[16..]) != w
           || BinaryPrimitives.ReadUInt32BigEndian(data[20..]) != h
           || data[26] != 0 || data[27] != 0 || data[28] != 0) return Route.Original;
        Route route = (data[24], data[25]) switch
        {
            (8, 2) => Route.RgbPng,
            (1 or 2 or 4 or 8, 0 or 3) => Route.Windows,
            _ => Route.Original
        };
        if (route == Route.Original) return route;
        // Only plain, non-interlaced PNG. In particular tRNS on RGB or
        // indexed input would be lost if treated as an opaque image.
        for (int pos = 33; pos <= data.Length - 12;)
        {
            uint count = BinaryPrimitives.ReadUInt32BigEndian(data[pos..]);
            if (count > data.Length - pos - 12) break;
            var chunk = data.Slice(pos + 4, 4);
            if (chunk.SequenceEqual("IDAT"u8)) return route;
            if (!chunk.SequenceEqual("PLTE"u8) && !chunk.SequenceEqual("pHYs"u8)) break;
            pos += 12 + (int)count;
        }
        return Route.Original;
    }

    static bool PlainJpeg(ReadOnlySpan<byte> data, int w, int h)
    {
        bool frame = false;
        for (int pos = 2; pos < data.Length - 3;)
        {
            if (data[pos++] != 0xff) return false;
            byte marker = data[pos++];
            int size = BinaryPrimitives.ReadUInt16BigEndian(data[pos..]);
            if (size < 2 || size > data.Length - pos) return false;
            switch (marker)
            {
                case 0xc0:
                case 0xc2:
                    if (frame || size < 8 || data[pos + 2] != 8 || data[pos + 7] is not (1 or 3)
                        || BinaryPrimitives.ReadUInt16BigEndian(data[(pos + 3)..]) != h
                        || BinaryPrimitives.ReadUInt16BigEndian(data[(pos + 5)..]) != w) return false;
                    frame = true;
                    break;
                case 0xda: return frame;
                case 0xe0: case 0xdb: case 0xc4: case 0xdd: case 0xfe: break;
                default: return false;
            }
            pos += size;
        }
        return false;
    }

}
