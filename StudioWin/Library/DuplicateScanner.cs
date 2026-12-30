using System.Security.Cryptography;
using Api = NativeShelf.Core;

namespace Shelf.Library;

internal sealed record DuplicateGroup(long Length, string Sha256, IReadOnlyList<LibraryEntry> Entries);
internal sealed record DuplicateIssue(string Path, string Message);
internal sealed record DuplicateProgress(int Completed, int Candidates);
internal sealed record DuplicateReport(IReadOnlyList<DuplicateGroup> Groups,
    IReadOnlyList<DuplicateIssue> Issues, int UniquePaths, int HashedFiles);

// The caller supplies a snapshot of one profile. Never walk directories or change a library record.
internal static class DuplicateScanner
{
    sealed record Candidate(LibraryEntry Book, string Path, long Length, DateTime Written);

    internal static Task<DuplicateReport> ScanAsync(IReadOnlyList<LibraryEntry> snapshot,
        CancellationToken token, IProgress<DuplicateProgress> progress = null) =>
        Task.Run(() => ScanCore(snapshot, token, progress), token);

    static bool Current(Candidate item)
    {
        var file = new FileInfo(item.Path);
        return file.Exists && !file.Attributes.HasFlag(FileAttributes.ReparsePoint)
            && file.Length == item.Length && file.LastWriteTimeUtc == item.Written;
    }

    static async Task<DuplicateReport> ScanCore(IReadOnlyList<LibraryEntry> snapshot,
        CancellationToken token, IProgress<DuplicateProgress> progress)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var byLength = new Dictionary<long,List<Candidate>>();
        var issues = new List<DuplicateIssue>();
        foreach (var book in snapshot)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                string path = Api.LocalBooks.Normalize(book.Path, true);
                if (!seen.Add(path)) continue;
                var file = new FileInfo(path);
                if (!file.Exists || file.Attributes.HasFlag(FileAttributes.ReparsePoint) || file.Length == 0)
                {
                    issues.Add(new(path, "文件缺失、不可访问、为空或为链接"));
                    continue;
                }
                if (!byLength.TryGetValue(file.Length, out var files)) byLength[file.Length] = files = [];
                files.Add(new(book, path, file.Length, file.LastWriteTimeUtc));
            }
            catch (Exception e) when (e is Api.UserError or IOException or UnauthorizedAccessException)
            {
                issues.Add(new(book.Path, e.Message));
            }
        }

        int total = byLength.Values.Where(g => g.Count > 1).Sum(g => g.Count);
        int completed = 0, hashed = 0;
        progress?.Report(new(0, total));
        var matches = new Dictionary<(long Length,string Sha256),List<Candidate>>();
        foreach (var files in byLength.Values)
        {
            if (files.Count < 2) continue;
            foreach (var item in files)
            {
                token.ThrowIfCancellationRequested();
                try
                {
                    if (!Current(item)) throw new IOException("文件已变化，请重新检查");
                    using var stream = new FileStream(item.Path, FileMode.Open, FileAccess.Read, FileShare.Read,
                        65536, FileOptions.Asynchronous | FileOptions.SequentialScan);
                    if (stream.Length != item.Length || !Current(item))
                        throw new IOException("文件已变化，请重新检查");
                    var digest = await SHA256.HashDataAsync(stream, token).ConfigureAwait(false);
                    hashed++;
                    var key = (item.Length, Convert.ToHexString(digest));
                    if (!matches.TryGetValue(key, out var equal)) matches[key] = equal = [];
                    equal.Add(item);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    issues.Add(new(item.Path, e.Message));
                }
                completed++;
                progress?.Report(new(completed, total));
            }
        }

        // A file may have been replaced after its read handle was released.
        var groups = new List<DuplicateGroup>();
        foreach (var (key, candidates) in matches)
        {
            if (candidates.Count < 2) continue;
            var entries = new List<LibraryEntry>();
            foreach (var item in candidates)
            {
                token.ThrowIfCancellationRequested();
                try
                {
                    if (Current(item)) entries.Add(item.Book);
                    else issues.Add(new(item.Path, "检查期间文件已变化"));
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    issues.Add(new(item.Path, e.Message));
                }
            }
            if (entries.Count > 1) groups.Add(new(key.Length, key.Sha256, entries));
        }
        token.ThrowIfCancellationRequested();
        return new(groups, issues, seen.Count, hashed);
    }
}
