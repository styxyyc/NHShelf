using Api = NativeShelf.Core;
using Shelf.Reading;

namespace Shelf.Library;

internal sealed record LibraryEntry(string Path, string LocalKey, string Title, string Author, int Pages, int SiteId);
internal sealed record ImportIssue(string Path, string Message);
internal sealed record ImportResult(IReadOnlyList<LibraryEntry> Entries, IReadOnlyList<ImportIssue> Issues);

// Construct once per verified profile. All writes affect the index only.
internal sealed class LocalLibrary : IDisposable
{
    readonly Api.Sqlite db;

    internal LocalLibrary(string profileRoot)
    {
        var folder = Directory.CreateDirectory(Path.Combine(profileRoot, "Library"));
        db = new Api.Sqlite(Path.Combine(folder.FullName, "books.sqlite3"));
        try
        {
            db.Run("""
                CREATE TABLE IF NOT EXISTS books(
                    identity_path TEXT PRIMARY KEY, path TEXT NOT NULL, local_key TEXT NOT NULL,
                    title TEXT NOT NULL, author TEXT NOT NULL, pages INTEGER NOT NULL, site_id INTEGER NOT NULL)
                """);
        }
        catch { db.Dispose(); throw; }
    }

    internal List<LibraryEntry> Search(string query = "")
    {
        var books = db.Get("SELECT path,local_key,title,author,pages,site_id FROM books ORDER BY rowid DESC",
            r => new LibraryEntry(r.Text(), r.Text(1), r.Text(2), r.Text(3), (int)r.Number(4), (int)r.Number(5)));
        string term = query.Trim();
        if (term.Length > 0)
            books.RemoveAll(b => !b.Title.Contains(term, StringComparison.OrdinalIgnoreCase)
                && !b.Author.Contains(term, StringComparison.OrdinalIgnoreCase)
                && !Path.GetFileName(b.Path).Contains(term, StringComparison.OrdinalIgnoreCase)
                && (b.SiteId == 0 || b.SiteId.ToString() != term.TrimStart('#')));
        return books;
    }

    internal void Remove(string path) =>
        db.Run("DELETE FROM books WHERE identity_path=?", Api.LocalBooks.Normalize(path, true).ToUpperInvariant());

    internal Task<LibraryEntry> AddDownloadAsync(string path, Api.Book metadata, CancellationToken token = default) =>
        Task.Run(() => IndexAsync(path, metadata, token), token);

    internal Task<ImportResult> ImportAsync(IEnumerable<string> selected, CancellationToken token = default)
    {
        var paths = selected.ToArray();
        return Task.Run(async () =>
        {
            var imported = new Dictionary<string, LibraryEntry>(StringComparer.OrdinalIgnoreCase);
            var issues = new List<ImportIssue>();
            async Task Add(string file)
            {
                token.ThrowIfCancellationRequested();
                try
                {
                    var entry = await IndexAsync(file, null, token);
                    imported[entry.Path] = entry;
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or Api.UserError)
                {
                    issues.Add(new(file, e.Message));
                }
            }
            foreach (var path in paths)
            {
                token.ThrowIfCancellationRequested();
                if (!Path.IsPathFullyQualified(path) || !char.IsAsciiLetter(path[0]))
                {
                    issues.Add(new(path, "请选择本机绝对路径。"));
                    continue;
                }
                if (!Directory.Exists(path)) { await Add(path); continue; }
                try
                {
                    // The picker authorizes this directory only. Never follow child links.
                    var options = new EnumerationOptions {
                        AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = false
                    };
                    foreach (var file in Directory.EnumerateFiles(path, "*", options))
                    {
                        token.ThrowIfCancellationRequested();
                        if (Api.LocalBooks.Supported(file)) await Add(file);
                    }
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    issues.Add(new(path, e.Message));
                }
            }
            return new ImportResult(imported.Values.ToArray(), issues);
        }, token);
    }

    async Task<LibraryEntry> IndexAsync(string input, Api.Book metadata, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        string path = Api.LocalBooks.Normalize(input, true);
        string key = path.ToUpperInvariant();
        var previous = db.Get("SELECT path FROM books WHERE identity_path=?", r => r.Text(), key).FirstOrDefault();
        // Reader progress keys include the exact spelling of the path.
        if (previous != null && File.Exists(previous)) path = previous;
        using var archive = new Archive(path);
        if (metadata != null && metadata.NumPages != archive.Count)
            throw new InvalidDataException("下载信息与归档页数不符。");
        await archive.ReadAsync(1).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        string title = metadata?.Summary.EnglishTitle;
        if (string.IsNullOrWhiteSpace(title)) title = archive.Title;
        string author = metadata == null ? "" : string.Join("、", metadata.Tags
            .Where(t => t.Type == "artist").Select(t => t.Name).Distinct());
        LibraryEntry result = null;
        db.Transaction(() =>
        {
            token.ThrowIfCancellationRequested();
            var old = db.Get("SELECT local_key,title,author,site_id FROM books WHERE identity_path=?",
                r => new { Key = r.Text(), Title = r.Text(1), Author = r.Text(2), Id = (int)r.Number(3) }, key).FirstOrDefault();
            bool preserve = metadata == null && old?.Key == archive.Key;
            result = new(path, archive.Key, preserve ? old.Title : title, preserve ? old.Author : author,
                archive.Count, preserve ? old.Id : metadata?.Id ?? 0);
            if (old?.Key == result.LocalKey && old.Title == result.Title && old.Author == result.Author && old.Id == result.SiteId)
                return;
            db.Run("INSERT OR REPLACE INTO books VALUES(?,?,?,?,?,?,?)", key, path, archive.Key,
                result.Title, result.Author, result.Pages, result.SiteId);
        });
        return result;
    }

    public void Dispose() => db.Dispose();
}
