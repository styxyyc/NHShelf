using System.IO.Compression;
using Sharp = SixLabors.ImageSharp.Image;

namespace NativeShelf.Core;

internal static partial class Packages
{
    public static string LocalPath(int id, int page) => $"local-cbz/{id}/{page}";
    public static bool IsPackage(string path) => path?.StartsWith("local-cbz/", StringComparison.Ordinal) == true;
    static readonly HashSet<string> extensions = new(StringComparer.OrdinalIgnoreCase) { ".jpg", ".jpeg", ".png", ".webp", ".gif", ".avif" };
    static readonly uint[] crcTable = Enumerable.Range(0, 256).Select(i =>
    {
        uint n = (uint)i;
        for (int bit = 0; bit < 8; bit++) n = (n & 1) == 1 ? 0xedb88320u ^ (n >> 1) : n >> 1;
        return n;
    }).ToArray();
    static ZipArchiveEntry[] Entries(ZipArchive zip, int count)
    {
        if (zip.Entries.Count > 21000) throw new UserError("压缩包条目过多。", ErrorKind.Format);
        var entries = zip.Entries.Where(e => extensions.Contains(Path.GetExtension(e.Name)) && !e.FullName.StartsWith("__MACOSX/"))
            .OrderBy(e => Regex.Replace(e.FullName, @"\d+", m => m.Value.PadLeft(15, '0')), StringComparer.OrdinalIgnoreCase).ToArray();
        if (entries.Length is 0 or > 20000 || count > 0 && entries.Length != count)
            throw new UserError("CBZ 页数与官网信息不一致。", ErrorKind.Format);
        if (entries.Any(e => e.Length is < 16 or > 50331648 || e.FullName.Length > 512 || e.IsEncrypted || e.FullName.Contains("..") || e.FullName.Contains('\\') || e.FullName.StartsWith('/') || e.FullName.Contains(':')) ||
           entries.Sum(e => e.Length) > 4L * 1024 * 1024 * 1024 || entries.DistinctBy(e => e.FullName, StringComparer.OrdinalIgnoreCase).Count() != entries.Length)
            throw new UserError("CBZ 内的文件信息异常。", ErrorKind.Format);
        return entries;
    }
    internal static bool Accepts(ZipArchive zip, int pages) => Entries(zip, pages).Length > 0;
    static byte[] Bytes(ZipArchiveEntry entry, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        using var file = entry.Open();
        byte[] buffer = new byte[(int)entry.Length];
        int used = 0;
        uint crc = uint.MaxValue;
        while (used < buffer.Length)
        {
            ct.ThrowIfCancellationRequested();
            int n = file.Read(buffer, used, Math.Min(buffer.Length - used, 65536));
            if (n == 0) break;
            if (!RustCore.Available)
                for (int j = used; j < used + n; j++) crc = crcTable[(crc ^ buffer[j]) & 255] ^ (crc >> 8);
            used += n;
        }
        var actual = RustCore.Available ? RustCore.nh_crc32(0, buffer, (nuint)used) : ~crc;
        if (used != buffer.Length || file.ReadByte() != -1 || actual != entry.Crc32) throw new UserError("CBZ 页文件不完整，校验失败。", ErrorKind.Format);
        return buffer;
    }
    static (int Width, int Height) Size(byte[] data)
    {
        if (data.AsSpan(4, 7).SequenceEqual("ftypavi"u8))
        {
            var image = Pictures.Decode(data, 2800); return (image.PixelWidth, image.PixelHeight);
        }
        var info = Sharp.Identify(data);
        if ((long)info.Width * info.Height > 75_000_000) throw new UserError("CBZ 图片尺寸超出限制。", ErrorKind.Format);
        return (info.Width, info.Height);
    }
    public static Book Inspect(Card card, string file, CancellationToken ct)
    {
        try
        {
            using var zip = ZipFile.OpenRead(file);
            var images = Entries(zip, card.NumPages);
            var pages = new PageImage[images.Length];
            for (int i = 0; i < images.Length; i++)
            {
                ct.ThrowIfCancellationRequested();
                var (w, h) = Size(Bytes(images[i], ct));
                string page = LocalPath(card.Id, i + 1);
                pages[i] = new(i + 1, page, w, h, page);
            }
            return new(card.Id, new(card.Title, card.JapaneseTitle, card.Title), new(pages[0].Path), new(pages[0].Path), [],
                pages.Length, card.NumFavorites, pages);
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or UserError or OutOfMemoryException))
        { throw new UserError("CBZ 文件不存在、已损坏或图片格式不受支持。", ErrorKind.Format); }
    }
    public static async Task<string> Fetch(Catalog api, Card card, string folder, Action<string> report, CancellationToken ct)
    {
        Directory.CreateDirectory(folder);
        string clean = new(card.Title.Where(ch => !Path.GetInvalidFileNameChars().Contains(ch)).Take(74).ToArray());
        clean = clean.Trim().TrimEnd('.');
        if (clean.Length > 0 && char.IsHighSurrogate(clean[^1])) clean = clean[..^1];
        string stem = card.Id + " - " + (clean.Length > 0 ? clean : "Gallery");
        string target = Path.Combine(folder, stem + ".cbz");
        for (int i = 2; File.Exists(target); i++) target = Path.Combine(folder, stem + " (" + i + ").cbz");
        var part = Path.Combine(folder, ".native-" + Guid.NewGuid().ToString("N") + ".part");
        try
        {
            report("正在申请官网 CBZ");
            var url = await api.Download(card.Id, ct).ConfigureAwait(false);
            long last = 0;
            await using (var file = new FileStream(part, FileMode.CreateNew, FileAccess.Write, FileShare.None, 131072, true))
                await api.Http.StreamFile(url, file, (bytes, length) =>
                {
                    if (Environment.TickCount64 - last < 160) return;
                    last = Environment.TickCount64;
                    report($"{bytes / 1048576d:F1} MB" + (length > 0 ? $"  ·  {bytes * 100d / length:F0}%" : ""));
                }, ct).ConfigureAwait(false);
            report("正在校验图片和页数");
            await Task.Run(() => Inspect(card, part, ct), ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            File.Move(part, target, false);
            return target;
        }
        finally
        {
            try { File.Delete(part); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }
}
