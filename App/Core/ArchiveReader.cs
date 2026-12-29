using System.IO.Compression;

namespace NativeShelf.Core;

internal static partial class Packages
{
    internal readonly record struct ArchiveStamp(string File, long Length, long Written)
    {
        public static ArchiveStamp Check(string file)
        {
            var info = new FileInfo(file);
            if (!info.Exists) throw new UserError("本机下载文件缺失。", ErrorKind.Missing);
            return new(file, info.Length, info.LastWriteTimeUtc.Ticks);
        }
    }
    internal readonly record struct PageSource(ArchiveStamp File, int Expected, int Page)
    {
        public string CacheKey => $"local-cbz/{File.File}/{File.Length}/{File.Written}/{Expected}/{Page}";
    }
    internal static PageSource Locate(ILibrary store, string path)
    {
        var parts = path.Split('/');
        if (parts.Length != 3 || parts[0] != "local-cbz" || !int.TryParse(parts[1], out int id) || id < 1 ||
            !int.TryParse(parts[2], out int page) || page < 1 || store.Find(id) is not { File: { } file } entry)
            throw new UserError("本机下载文件缺失。", ErrorKind.Missing);
        return new(ArchiveStamp.Check(file), entry.Card.NumPages, page);
    }

    // A member list never holds an open file, a bitmap or decompressed page data. One reader
    // belongs to exactly one session. Replacing a file invalidates metadata and decoded pages.
    internal sealed class ArchiveReader
    {
        readonly record struct Member(string Name, long Length, uint Crc);
        readonly Dictionary<ArchiveStamp, (Member[] Pages, long Used)> indices = [];
        long tick;
        Member[] Index(ArchiveStamp file, int expected, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            lock (indices)
            {
                if (indices.TryGetValue(file, out var index))
                {
                    if (expected > 0 && expected != index.Pages.Length)
                        throw new UserError("CBZ 页数与官网信息不一致。", ErrorKind.Format);
                    indices[file] = (index.Pages, ++tick);
                    return index.Pages;
                }
            }
            using var zip = ZipFile.OpenRead(file.File);
            var items = Entries(zip, expected).Select(e => new Member(e.FullName, e.Length, e.Crc32)).ToArray();
            token.ThrowIfCancellationRequested();
            lock (indices)
            {
                indices[file] = (items, ++tick);
                while (indices.Count > 12 || indices.Values.Sum(v => v.Pages.Length) > 32000)
                    indices.Remove(indices.MinBy(p => p.Value.Used).Key);
            }
            return items;
        }
        public Book Describe(Card card, string file, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                var members = Index(ArchiveStamp.Check(file), card.NumPages, token);
                var pages = new PageImage[members.Length];
                for (int i = 0; i < members.Length; i++)
                {
                    string page = LocalPath(card.Id, i + 1);
                    pages[i] = new(i + 1, page, 0, 0, page);
                }
                return new(card.Id, new(card.Title, card.JapaneseTitle, card.Title), new(pages[0].Path), new(pages[0].Path), [],
                    pages.Length, card.NumFavorites, pages);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
            { throw new UserError("CBZ 不存在、无法访问或目录已损坏。", ErrorKind.Format); }
        }
        public byte[] Read(PageSource location, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (ArchiveStamp.Check(location.File.File) != location.File)
                throw new UserError("文件已更改，请重新打开作品。", ErrorKind.Format);
            var members = Index(location.File, location.Expected, token);
            if (location.Page < 1 || location.Page > members.Length)
                throw new UserError("页码超出范围。", ErrorKind.Format);
            var item = members[location.Page-1];
            if (RustCore.Available && !item.Name.Contains('\0'))
            {
                var bytes = new byte[(int)item.Length];
                int result = RustCore.nh_read_member(location.File.File, item.Name, item.Crc, bytes,
                    (nuint)bytes.Length, () => token.IsCancellationRequested ? 1 : 0);
                token.ThrowIfCancellationRequested();
                if (result == 0 && ArchiveStamp.Check(location.File.File) == location.File) return bytes;
                // Non-UTF ZIP filenames can have different legacy decodings.
                if (result != 1) throw new UserError("CBZ 页文件不完整或已更改。", ErrorKind.Format);
            }
            using var zip = ZipFile.OpenRead(location.File.File);
            var entry = zip.GetEntry(item.Name);
            if (entry == null || entry.Length != item.Length || entry.Crc32 != item.Crc)
                throw new UserError("文件内容发生变化，请重新打开作品。", ErrorKind.Format);
            return Bytes(entry, token);
        }
    }

    // Official packages and the explicit integrity check still verify *every* page.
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
