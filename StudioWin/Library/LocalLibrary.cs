using Api = NativeShelf.Core;
using Shelf.Reading;

namespace Shelf.Library;

internal sealed record LibraryEntry(string Path, string LocalKey, string Title, string Author, int Pages, int SiteId, string Language="und",int Likes=-1);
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
            db.Run("""
                CREATE TABLE IF NOT EXISTS edition_members(
                    local_key TEXT PRIMARY KEY, group_id TEXT NOT NULL, preferred INTEGER NOT NULL)
                """);
            db.Run("CREATE TABLE IF NOT EXISTS book_languages(local_key TEXT PRIMARY KEY, language TEXT NOT NULL)");
            db.Run("CREATE TABLE IF NOT EXISTS site_details(local_key TEXT PRIMARY KEY, likes INTEGER NOT NULL, data BLOB NOT NULL)");
            db.Run("CREATE INDEX IF NOT EXISTS edition_group ON edition_members(group_id)");
        }
        catch { db.Dispose(); throw; }
    }

    internal static string LanguageCode(Api.Tag[] tags)
    {
        var languages=Api.PublicationLanguage.Codes(Api.PublicationLanguage.Names(tags)
            .Concat(tags.Select(t=>Api.PublicationLanguage.Known(t.Id))));
        return languages.Length>1?"multi":languages.FirstOrDefault() switch{
            "chinese"=>"zh","japanese"=>"ja","english"=>"en","korean"=>"ko",_=>"und"};
    }

    // 6.0 stored language evidence in completed jobs, not the local archive index.
    internal void RestoreDownloadLanguages(IEnumerable<(string Path,Api.Book Metadata)> completed)
    {
        var missing=db.Get("""
            SELECT path,books.local_key,site_id,pages FROM books LEFT JOIN book_languages USING(local_key)
            WHERE site_id>0 AND language IS NULL
            """,r=>(Path:r.Text(),Key:r.Text(1),Id:(int)r.Number(2),Pages:(int)r.Number(3)));
        if(missing.Count==0)return;
        var jobs=completed.ToLookup(j=>j.Path,StringComparer.OrdinalIgnoreCase);
        db.Transaction(()=>{
            foreach(var entry in missing){
                var matches=jobs[entry.Path];
                if(matches.Count()!=1)continue;
                var book=matches.Single().Metadata;
                if(book?.Tags==null || book.Id!=entry.Id || book.NumPages!=entry.Pages)continue;
                db.Run("INSERT OR IGNORE INTO book_languages VALUES(?,?)",entry.Key,LanguageCode(book.Tags));
            }
        });
    }

    internal List<LibraryEntry> Search(string query = "")
    {
        var books = db.Get("SELECT path,books.local_key,title,author,pages,site_id,COALESCE(language,'und'),COALESCE(likes,-1) FROM books LEFT JOIN book_languages USING(local_key) LEFT JOIN site_details USING(local_key) ORDER BY books.rowid DESC",
            r => new LibraryEntry(r.Text(), r.Text(1), r.Text(2), r.Text(3), (int)r.Number(4), (int)r.Number(5),r.Text(6),(int)r.Number(7)));
        string term=query.Trim();
        if(term.Length>0)books.RemoveAll(b=>!Matches(b,term));
        return books;
    }

    internal static bool Matches(LibraryEntry b,string term) =>
        b.Title.Contains(term,StringComparison.OrdinalIgnoreCase) ||
        b.Author.Contains(term,StringComparison.OrdinalIgnoreCase) ||
        Path.GetFileName(b.Path).Contains(term,StringComparison.OrdinalIgnoreCase) ||
        (b.SiteId!=0 && b.SiteId.ToString()==term.TrimStart('#'));

    // The archive key includes path, length and modification time, just like reader progress.
    // Search() remains ungrouped for imports and duplicate review.
    internal List<LibraryEntry[]> Editions(string query = "")
    {
        var membership = db.Get("SELECT local_key,group_id,preferred FROM edition_members",
            r => (Key:r.Text(), Group:r.Text(1), Preferred:r.Number(2)!=0)).ToDictionary(m=>m.Key);
        var term=query.Trim();
        return Search().GroupBy(b=>membership.TryGetValue(b.LocalKey,out var m)?m.Group:b.LocalKey)
            .Where(group=>term.Length==0 || group.Any(b=>Matches(b,term)))
            .Select(group=>group.OrderByDescending(b=>membership.GetValueOrDefault(b.LocalKey).Preferred).ToArray())
            .ToList();
    }

    internal void GroupEditions(IEnumerable<LibraryEntry> entries,string preferred)
    {
        var keys=entries.Select(b=>b.LocalKey).ToHashSet();
        if(keys.Count<2 || !keys.Contains(preferred))throw new ArgumentException("请选择至少两个版本和默认版本。");
        db.Transaction(()=>{
            var known=db.Get("SELECT local_key FROM books",r=>r.Text()).ToHashSet();
            if(!keys.IsSubsetOf(known))throw new InvalidOperationException("书库已变化，请重新选择。");
            var members=db.Get("SELECT local_key,group_id FROM edition_members",r=>(Key:r.Text(),Group:r.Text(1)));
            if(members.GroupBy(m=>m.Group).Any(g=>g.Any(m=>keys.Contains(m.Key)) && g.Any(m=>!keys.Contains(m.Key))))
                throw new InvalidOperationException("请先解除原版本组，再选择其中部分版本。");
            string id=Guid.NewGuid().ToString("N");
            foreach(var key in keys)
                db.Run("INSERT OR REPLACE INTO edition_members VALUES(?,?,?)",key,id,key==preferred?1:0);
        });
    }

    internal void Ungroup(string key) =>
        db.Run("DELETE FROM edition_members WHERE group_id=(SELECT group_id FROM edition_members WHERE local_key=?)",key);

    internal void Separate(string key)=>db.Transaction(()=>Detach(key));

    void Detach(string key)
    {
        string id=db.Get("SELECT group_id FROM edition_members WHERE local_key=?",r=>r.Text(),key).SingleOrDefault();
        if(id==null)return;
        db.Run("DELETE FROM edition_members WHERE local_key=?",key);
        var remaining=db.Get("SELECT local_key FROM edition_members WHERE group_id=? ORDER BY preferred DESC,rowid",r=>r.Text(),id);
        if(remaining.Count<2)db.Run("DELETE FROM edition_members WHERE group_id=?",id);
        else db.Run("UPDATE edition_members SET preferred=1 WHERE local_key=?",remaining[0]);
    }

    internal void Remove(string path)
    {
        var normalized=Api.LocalBooks.Normalize(path,true).ToUpperInvariant();
        db.Transaction(()=>{
            var key=db.Get("SELECT local_key FROM books WHERE identity_path=?",r=>r.Text(),normalized).SingleOrDefault();
            if(key!=null){Detach(key);db.Run("DELETE FROM site_details WHERE local_key=?",key);db.Run("DELETE FROM book_languages WHERE local_key=?",key);}
            db.Run("DELETE FROM books WHERE identity_path=?",normalized);
        });
    }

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
        if(metadata==null)metadata=Embedded(path,archive.Count);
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
            if(metadata!=null){
                SaveDetails(archive.Key,metadata);
                var code=LanguageCode(metadata.Tags);
                db.Run("INSERT OR REPLACE INTO book_languages VALUES(?,?)",archive.Key,code);
                result=result with{Language=code};
            }
            if (preserve)
            {
                var language = db.Get("SELECT language FROM book_languages WHERE local_key=?",
                    r=>r.Text(),archive.Key).SingleOrDefault();
                result=result with { Language=language ?? "und" };
            }
            if (old?.Key == result.LocalKey && old.Title == result.Title && old.Author == result.Author && old.Id == result.SiteId)
                return;
            if(old!=null && old.Key!=archive.Key){Detach(old.Key);db.Run("DELETE FROM site_details WHERE local_key=?",old.Key);db.Run("DELETE FROM book_languages WHERE local_key=?",old.Key);}
            db.Run("INSERT OR REPLACE INTO books VALUES(?,?,?,?,?,?,?)", key, path, archive.Key,
                result.Title, result.Author, result.Pages, result.SiteId);
        });
        return result;
    }

    internal static int[] Candidates(string path){
        string stem=Path.GetFileNameWithoutExtension(path);
        string folder=Path.GetFileName(Path.GetDirectoryName(path));
        const string pattern=@"(?i)(?:(?<![a-z0-9])NH[-_ #]?|#|^\s*(?=\d+\s+-\s)|^\s*(?=\d+\s*$))([1-9]\d{0,8})(?!\d)";
        return new[]{stem,folder??""}.SelectMany(part=>System.Text.RegularExpressions.Regex.Matches(part,pattern))
            .Select(m=>int.Parse(m.Groups[1].Value)).Distinct().ToArray();
    }
    internal static Api.Book Embedded(string path,int count)=>Embedded(path,count,out _);
    internal static Api.Book Embedded(string path,int count,out bool present){
        present=false;
        try{
            using var zip=System.IO.Compression.ZipFile.OpenRead(path);
            var entry=zip.GetEntry("metadata.json");
            present=entry!=null;
            if(entry==null || entry.Length>8_000_000)return null;
            using var stream=entry.Open();
            var data=System.Text.Json.JsonSerializer.Deserialize<Api.Book>(stream);
            if(data==null || data.NumPages!=count || Candidates(path).Any(id=>id!=data.Id))return null;
            return data.Validate(data.Id) with{IsFavorited=null,Related=null};
        }catch(Exception ex) when(ex is IOException or InvalidDataException or System.Text.Json.JsonException or Api.UserError){return null;}
    }
    void SaveDetails(string key,Api.Book data)=>db.Run("INSERT OR REPLACE INTO site_details VALUES(?,?,?)",
        key,data.NumFavorites,System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(data with{IsFavorited=null,Related=null}));
    internal bool MatchesDownload(string key,int id,int pages)=>
        db.Get("SELECT 1 FROM books WHERE local_key=? AND site_id=? AND pages=? LIMIT 1",r=>true,key,id,pages).Count!=0;
    internal Api.Book Cached(string key)=>db.Get("SELECT data FROM site_details WHERE local_key=?",
        r=>System.Text.Json.JsonSerializer.Deserialize<Api.Book>(r.Bytes()),key).SingleOrDefault();
    // One serial scan per profile. Never replace an association confirmed while a request was in flight.
    internal async Task<(int Matched,int Skipped)> MatchMissingAsync(Api.Catalog catalog,CancellationToken token){
        int matched=0,skipped=0;
        foreach(var entry in Search()){
            token.ThrowIfCancellationRequested();
            if(entry.Likes>=0)continue;
            var (info,present)=ReadUnmatched(entry);
            if(info==null && !present){
                var ids=Candidates(entry.Path);
                int id=entry.SiteId>0?entry.SiteId:ids.Length==1?ids[0]:0;
                if(id<=0 || ids.Any(n=>n!=id)){skipped++;continue;}
                try{info=(await catalog.Details(id,false,token).ConfigureAwait(false)).Value;}
                catch(Api.UserError ex) when(ex.Kind==Api.ErrorKind.Missing){skipped++;continue;}
                if(info.Id!=id){skipped++;continue;}
            }
            token.ThrowIfCancellationRequested();
            if(info==null || info.NumPages!=entry.Pages || entry.SiteId>0 && info.Id!=entry.SiteId){skipped++;continue;}
            if(TryAssociateMissing(entry,info))matched++;
        }
        return (matched,skipped);
    }
    static (Api.Book Info,bool Present) ReadUnmatched(LibraryEntry entry){
        try{
            if(Archive.FileKey(entry.Path)!=entry.LocalKey)return (null,true);
            var info=Embedded(entry.Path,entry.Pages,out var present);
            return (info,present);
        }catch(Exception e) when(e is IOException or UnauthorizedAccessException){return (null,true);}
    }
    bool TryAssociateMissing(LibraryEntry entry,Api.Book data){
        bool linked=false;
        db.Transaction(()=>{
            if(db.Get("SELECT 1 FROM books WHERE local_key=? AND path=? AND NOT EXISTS(SELECT 1 FROM site_details WHERE local_key=?)",
                r=>true,entry.LocalKey,entry.Path,entry.LocalKey).Count==0)return;
            UpdateDetails(entry,data);
            linked=true;
        });
        return linked;
    }
    internal void Associate(LibraryEntry entry,Api.Book data)=>db.Transaction(()=>UpdateDetails(entry,data));
    void UpdateDetails(LibraryEntry entry,Api.Book data){
        if(entry.Pages!=data.NumPages || entry.SiteId>0 && entry.SiteId!=data.Id)throw new InvalidDataException("编号或页数不一致");
        var artist=string.Join("、",data.Tags.Where(t=>t.Type=="artist").Select(t=>t.Name));
        db.Run("UPDATE books SET site_id=?,title=?,author=? WHERE local_key=?",data.Id,data.Summary.EnglishTitle,artist,entry.LocalKey);
        db.Run("INSERT OR REPLACE INTO book_languages VALUES(?,?)",entry.LocalKey,LanguageCode(data.Tags));
        SaveDetails(entry.LocalKey,data);
    }
    public void Dispose() => db.Dispose();
}
