using System.Runtime.InteropServices;
using System.Text;
using Api = NativeShelf.Core;

namespace Shelf.Library;

// Each inner array is one existing manual edition group, preferred entry first.
// Equal volume numbers are alternatives for review, never an instruction to group.
internal sealed record SeriesVolume(int Number, LibraryEntry[][] Editions);
internal sealed record SeriesGroup(string Name, string Author, SeriesVolume[] Volumes, int[] Missing);
internal sealed record SeriesReport(SeriesGroup[] Series, LibraryEntry[][] Specials, int Unresolved,
    ImportIssue[] Issues);

internal static class SeriesReview
{
    const string Core = "nhshelf_core";
    [DllImport(Core)] static extern int nh_open([MarshalAs(UnmanagedType.LPUTF8Str)] string path, out nint handle);
    [DllImport(Core)] static extern nuint nh_count(nint handle);
    [DllImport(Core)] static extern nint nh_field(nint handle, uint field, out nuint length);
    [DllImport(Core)] static extern void nh_close(nint handle);

    record Metadata(string Title, string Series, string Number, string Writer);
    record Volume(string Name, string Author, int Number);

    static Metadata Read(LibraryEntry entry)
    {
        string path = Api.LocalBooks.Normalize(entry.Path, true);
        var info = new FileInfo(path);
        if (!info.Exists || info.Attributes.HasFlag(FileAttributes.ReparsePoint))
            throw new IOException("原件缺失或为链接");
        using var guard = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        info.Refresh();
        // Same file identity as StudioWin/Reader/Archive.cs.
        var key = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            Encoding.UTF8.GetBytes($"{info.FullName}|{info.Length}|{info.LastWriteTimeUtc.Ticks}")));
        if (key != entry.LocalKey) throw new IOException("文件已变化，请重新导入");
        if (nh_open(path, out var handle) != 0) throw new InvalidDataException("归档无法打开");
        try
        {
            if (nh_count(handle) != (nuint)entry.Pages) throw new InvalidDataException("归档页数已变化");
            string Field(uint id)
            {
                var bytes = nh_field(handle, id, out var size);
                return size == 0 ? "" : Marshal.PtrToStringUTF8(bytes, checked((int)size));
            }
            // Core/nhshelf.h NH_TITLE, NH_SERIES, NH_NUMBER, NH_WRITER.
            return new(Field(0), Field(1), Field(2), Field(3));
        }
        finally { nh_close(handle); }
    }

    const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking;
    static readonly Regex Extra = new(
        @"番外|外[传傳伝]|特[别別]篇|短篇集|[总總総]集|合集|合本|全\s*[0-9一二三四五六七八九十]*\s*[卷巻]|附録|附录|おまけ|後日談|后日谈|\b(?:extra|bonus|special|omake|side[ -]?story|omnibus|anthology|spin[ -]?off)\b", Options);
    static readonly Regex VolumeMark = new(
        @"(?:(?:第\s*)?(?<n>[0-9]{1,4}|[一二三四五六七八九十]{1,3})\s*[卷巻]|\bvol(?:ume)?[.]?\s*#?\s*(?<n>[0-9]{1,4}))", Options);
    static readonly Regex OtherUnit = new(
        @"第\s*[0-9一二三四五六七八九十]+\s*[话話章集部]|[0-9]\s*[话話章卷巻]|\b(?:chapter|ch|part|episode|issue|book|vol(?:ume)?)\b", Options);
    static readonly Regex RangeEnd = new(@"[0-9一二三四五六七八九十]\s*[-~〜–—至.]$|[0-9一二三四五六七八九十]$", Options);
    static string Clean(string text) => Regex.Replace((text ?? "").Normalize(NormalizationForm.FormKC), @"\s+", " ").Trim();

    static int Number(string raw)
    {
        if (int.TryParse(raw, out int n)) return n;
        const string digits = "〇一二三四五六七八九";
        if (raw.Length == 1 && raw != "十") return digits.IndexOf(raw);
        var parts = raw.Split('十');
        if (parts.Length != 2 || parts.Any(p=>p.Length > 1)) return 0;
        int tens = parts[0].Length == 0 ? 1 : digits.IndexOf(parts[0][0]);
        int ones = parts[1].Length == 0 ? 0 : digits.IndexOf(parts[1][0]);
        return tens * 10 + ones;
    }

    static Volume Identify(LibraryEntry book, Metadata meta, out bool special)
    {
        string author = Clean(book.Author), writer = Clean(meta.Writer);
        string title = Clean(book.Title), xml = Clean(meta.Title);
        string series = Clean(meta.Series), number = Clean(meta.Number);
        // A known publication language can corroborate a trailing edition marker.
        int bracket = title.LastIndexOf('[');
        if (bracket > 0 && title.EndsWith(']') && (book.Language is "zh" or "ja" or "en" or "ko") &&
            Api.PublicationLanguage.Canonical(title[(bracket+1)..^1]) == Api.PublicationLanguage.Canonical(book.Language))
            title = title[..bracket].TrimEnd();
        special = new[]{title,xml,series,number}.Any(s => Extra.IsMatch(s));
        if (special) return null;
        if (author.Length == 0) author = writer;
        if (author.ToLowerInvariant() is "" or "未知作者" or "未知" or "unknown" or "anonymous" or "佚名" or "本地漫画" ||
            writer.Length > 0 && author != writer) return null;

        int volume = 0;
        foreach (var text in new[]{title,xml,number})
        {
            var marks = VolumeMark.Matches(text);
            if (marks.Count == 0)
            {
                if (OtherUnit.IsMatch(text)) return null;
                continue;
            }
            var mark = marks[0];
            if (marks.Count != 1 || mark.Index + mark.Length != text.Length) return null;
            int n = Number(mark.Groups["n"].Value);
            if (n <= 0 || volume != 0 && volume != n) return null;
            volume = n;
            string prefix = text[..mark.Index].TrimEnd();
            if (prefix.Length == 0) continue;
            if (!mark.Value.StartsWith("第") && !mark.Value.StartsWith("vol",StringComparison.OrdinalIgnoreCase) &&
                RangeEnd.IsMatch(prefix)) return null;
            if (OtherUnit.IsMatch(prefix) || series.Length > 0 && series != prefix) return null;
            series = prefix;
        }
        if (volume == 0 || series.Length == 0 || !series.Any(char.IsLetter) ||
            OtherUnit.IsMatch(series) || VolumeMark.IsMatch(series)) return null;
        // ComicInfo Number can denote a chapter. Bare numbers only corroborate explicit volume evidence.
        if (number.Length > 0 && !VolumeMark.IsMatch(number) &&
            (!int.TryParse(number, out int declared) || declared != volume)) return null;
        return new(series,author,volume);
    }

    internal static Task<SeriesReport> ScanAsync(IReadOnlyList<LibraryEntry[]> editions,
        CancellationToken token = default) => Task.Run(() =>
    {
        if (!Api.RustCore.Available) throw new InvalidOperationException("请先加载已验证的 Rust 核心。");
        var matches = new List<(Volume Volume, LibraryEntry[] Group)>();
        var specials = new List<LibraryEntry[]>();
        var issues = new List<ImportIssue>();
        int unresolved = 0;
        foreach (var group in editions)
        {
            var evidence = new List<Volume>();
            int extras = 0;
            foreach (var entry in group)
            {
                token.ThrowIfCancellationRequested();
                try
                {
                    var item = Identify(entry, Read(entry), out var special);
                    if (special) extras++;
                    if (item != null) evidence.Add(item);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or Api.UserError)
                {
                    issues.Add(new(entry.Path, ex.Message));
                }
            }
            if (group.Length == 0) continue;
            if (extras == group.Length) specials.Add(group);
            else if (evidence.Count == group.Length && evidence.All(x=>x == evidence[0]))
                matches.Add((evidence[0],group));
            else unresolved++;
        }

        var result = new List<SeriesGroup>();
        foreach (var series in matches.GroupBy(x => (x.Volume.Name,x.Volume.Author)))
        {
            token.ThrowIfCancellationRequested();
            var volumes = series.GroupBy(x => x.Volume.Number).OrderBy(g => g.Key)
                .Select(g => new SeriesVolume(g.Key,g.Select(x=>x.Group).ToArray())).ToArray();
            if (volumes.Length < 2) { unresolved += series.Count(); continue; }
            var missing = new List<int>();
            for (int i=1;i<volumes.Length;i++)
                for (int n=volumes[i-1].Number+1;n<volumes[i].Number;n++) missing.Add(n);
            result.Add(new(series.Key.Name,series.Key.Author,volumes,missing.ToArray()));
        }
        token.ThrowIfCancellationRequested();
        return new SeriesReport(result.ToArray(),specials.ToArray(),unresolved,issues.ToArray());
    }, token);
}
