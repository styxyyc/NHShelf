using System.IO.Compression;
using NativeShelf.Core;
namespace NativeShelf.Bookshelf;
// Verification subset of App/Core/Packages and ArchiveReader without WPF.
internal static class ArchiveCheck
{
    static readonly HashSet<string> extensions = new(StringComparer.OrdinalIgnoreCase) { ".jpg", ".jpeg", ".png", ".webp", ".gif", ".avif" };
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
        if (!RustCore.Available) throw new InvalidDataException("无法加载 Rust 核心，已停止归档校验");
        while (used < buffer.Length)
        {
            ct.ThrowIfCancellationRequested();
            int n = file.Read(buffer, used, Math.Min(buffer.Length - used, 65536));
            if (n == 0) break;
            used += n;
        }
        var actual = RustCore.nh_crc32(0, buffer, (nuint)used);
        if (used != buffer.Length || file.ReadByte() != -1 || actual != entry.Crc32) throw new UserError("CBZ 页文件不完整，校验失败。", ErrorKind.Format);
        return buffer;
    }
    internal static int Verify(string file, int expected, CancellationToken token, Func<byte[], bool> valid)
    {
        token.ThrowIfCancellationRequested();
        using var zip = ZipFile.OpenRead(file);
        var entries = Entries(zip, expected);
        foreach (var member in entries)
            if (!valid(Bytes(member, token))) throw new UserError("图片校验失败。", ErrorKind.Format);
        return entries.Length;
    }
}
