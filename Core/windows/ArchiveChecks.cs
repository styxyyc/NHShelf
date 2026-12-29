using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

partial class Probe
{
    [DllImport(Dll)]
    [return: MarshalAs(UnmanagedType.I1)]
    static extern bool nh_verify_page(nint book, nuint index);

    static int Verify(string path, nuint expected)
    {
        if (nh_open(path, out var book) != 0) return 1;
        try {
            var count = nh_count(book);
            if (expected != 0 && count != expected) return 2;
            for (nuint i = 0; i < count; i++) {
                if (nh_verify_page(book, i)) continue;
                Console.Error.WriteLine($"CRC/length failure: page {i + 1}");
                return 3;
            }
            Console.WriteLine($"{count} pages OK");
            return 0;
        } finally { nh_close(book); }
    }

    static int CheckLocal()
    {
        static uint ColorOf(Preview preview) {
            var pixels = new FormatConvertedBitmap(preview.Cover, PixelFormats.Bgra32, null, 0);
            uint[] rgb = new uint[1];
            pixels.CopyPixels(new Int32Rect(4, 4, 1, 1), rgb, 4, 0);
            return rgb[0];
        }
        var dir = Directory.CreateTempSubdirectory("nh-core-");
        var path = Path.Combine(dir.FullName, "Sample.cbz");
        try {
            File.Copy("samples/pages.cbz", path);
            void Add(string name, string text) {
                using var zip = ZipFile.Open(path, ZipArchiveMode.Update);
                using var writer = new StreamWriter(zip.CreateEntry(name).Open());
                writer.Write(text);
            }
            Add("漫画/ComicInfo.xml", "<ComicInfo><Title>ＡＢＣ &amp; 海</Title><Writer>Lee</Writer>" +
                "<LanguageISO>zh-Hans</LanguageISO><Tags>旅行</Tags></ComicInfo>");
            var hit = ReadPreview(path, "abc 旅行 LEE", "ZH", 2);
            if (hit is not { Title: "ＡＢＣ & 海", Author: "Lee", Language: "zh-Hans", Pages: 3 }
                || ColorOf(hit) != 0xff008000 || ReadPreview(path, "absent", "") != null
                || ReadPreview(path, "", "ja") != null) throw new InvalidDataException("metadata/search");
            Add("ComicInfo.xml", "<ComicInfo><Title>Duplicate</Title></ComicInfo>");
            var fallback = ReadPreview(path, "sample", "", 9);
            if (fallback.Title != "Sample" || ColorOf(fallback) != 0xffff0000)
                throw new InvalidDataException("fallback");
            Console.WriteLine("metadata, search, language, cover and duplicate fallback OK");
            if (Verify(path, 3) != 0 || Verify(path, 4) != 2) return 1;
            // Flip the central-directory CRC of 2.png, keeping the archive readable.
            var bytes = File.ReadAllBytes(path);
            int pos = bytes.AsSpan().LastIndexOf("漫画/2.png"u8) - 46;
            if (pos < 0 || BitConverter.ToUInt32(bytes, pos) != 0x02014b50) return 1;
            bytes[pos + 16] ^= 1;
            File.WriteAllBytes(path, bytes);
            if (Verify(path, 3) != 3) return 1;
            Console.WriteLine("expected page corruption detected");
            return 0;
        } finally {
            File.Delete(path);
            dir.Delete();
        }
    }
}
