using Api = NativeShelf.Core;
using Shelf.Reading;

namespace Shelf.Upgrade;

internal sealed record UpgradePreview(UpgradeService Service, string Source, LegacyShelf Data,
    int History, int Favorites, int Artists, string[] FileCandidates, string[] Warnings)
{
    internal int Owner => Service.Owner;
    internal string Summary => $"目标 {(Owner == 0 ? "访客" : $"账号 #{Owner}")} · 在线历史 {History} · 收藏 {Favorites} · 关注 {Artists} · 待核对文件 {FileCandidates.Length}";
}
internal sealed record UpgradeResult(int History, int Favorites, int Artists, int Files, string[] Warnings);

internal sealed class UpgradeService
{
    readonly string database, index, progress;
    readonly CancellationToken session;
    internal int Owner { get; }

    internal UpgradeService(string dataRoot, int owner, CancellationToken session)
    {
        if (owner < 0) throw new ArgumentOutOfRangeException(nameof(owner));
        Owner = owner;
        this.session = session;
        var profile = Path.Combine(dataRoot,owner==0?"guest":$"account-{owner}");
        database = Path.Combine(dataRoot,"winui-v1.sqlite");
        index = Path.Combine(profile,"Library","books.sqlite3");
        progress = Path.Combine(profile,"progress");
    }

    HashSet<(string Kind,string Key)> Existing(Api.Sqlite db) =>
        db.Get("SELECT kind,edition FROM shelf WHERE owner=? AND kind IN ('history','artist','favorite')",
            r => (r.Text(),r.Text(1)),Owner).ToHashSet();

    internal UpgradePreview Preview(string source)
    {
        session.ThrowIfCancellationRequested();
        var data = LegacyShelf.Read(source,session);
        using var db = new Api.Sqlite(database,readOnly:true);
        var existing = Existing(db);
        var warnings = new List<string> {
            "5.8 书架未按账号分库，请核对来源和目标身份。只补充缺少的记录，不同步到网站。"
        };
        if (Owner == 0) warnings.Add("访客模式不导入账号收藏。");
        warnings.AddRange(data.Warnings);
        int favorites = Owner == 0 ? 0 : data.Favorites.Count(id =>
            data.Books.ContainsKey(id) && !existing.Contains(("favorite",id.ToString())));
        int artists = data.Artists.Keys.Count(id => !existing.Contains(("artist",id.ToString())));
        int history = data.Visits.Keys.Count(id => Api.LocalBooks.ValidSiteId(id) &&
            data.Books.TryGetValue(id,out var book) && !existing.Contains(("history",book.Edition)) &&
            !File.Exists(Path.Combine(progress,book.Edition+".json")));
        return new(this,source,data,history,favorites,artists,data.Files.Keys.ToArray(),warnings.ToArray());
    }

    record Copy(LegacyShelf.FileRef File, string Key, string Title, int Pages);
    async Task<Copy> Inspect(LegacyShelf.FileRef item)
    {
        var info = new FileInfo(item.Path);
        if (!info.Exists || info.Attributes.HasFlag(FileAttributes.ReparsePoint) ||
            item.Length > 0 && info.Length != item.Length ||
            item.Written > 0 && info.LastWriteTimeUtc.Ticks != item.Written)
            throw new InvalidDataException("原件缺失、已变化或为链接");
        using var archive = new Archive(item.Path);
        await archive.ReadAsync(1).ConfigureAwait(false);
        return new(item,archive.Key,archive.Title,archive.Count);
    }

    // Called only after confirmation. The UI supplies the paths explicitly approved in the preview.
    internal async Task<UpgradeResult> ImportAsync(UpgradePreview plan, int confirmedOwner,
        IEnumerable<string> approvedPaths)
    {
        session.ThrowIfCancellationRequested();
        if (!ReferenceEquals(this,plan.Service) || Owner != confirmedOwner)
            throw new InvalidOperationException("请在目标身份下重新预览。");
        var data = plan.Data;
        var warnings = new List<string>(data.Warnings);
        var copies = new List<Copy>();
        foreach (string path in approvedPaths.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            session.ThrowIfCancellationRequested();
            if (!data.Files.TryGetValue(path,out var file)) throw new InvalidOperationException("文件不在预览中。");
            try { copies.Add(await Inspect(file).ConfigureAwait(false)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
            { warnings.Add($"{path} · {e.Message}"); }
        }
        session.ThrowIfCancellationRequested();
        using var db = new Api.Sqlite(database);
        db.Run("PRAGMA busy_timeout=3000");
        if (copies.Count > 0)
        {
            if (!File.Exists(index)) throw new InvalidOperationException("请先初始化本身份的本地书库。");
            db.Run("ATTACH DATABASE ? AS library",index);
        }
        int history=0, favorites=0, artists=0, files=0;
        var created = new List<string>();
        try
        {
            db.Transaction(() => {
                var existing = Existing(db);
                long row = db.Get("SELECT COALESCE(MIN(rowid),0) FROM shelf",r=>r.Number()).Single();
                void Insert(string kind,string key,object value)
                {
                    session.ThrowIfCancellationRequested();
                    // UserStore reads newest first. Imported entries precede no existing activity.
                    db.Run("INSERT INTO shelf(rowid,owner,kind,edition,data) VALUES(?,?,?,?,?)",
                        --row,Owner,kind,key,Api.Codec.Write(value));
                }
                if (Owner > 0)
                    foreach (int id in data.Favorites)
                        if (data.Books.TryGetValue(id,out var book) && existing.Add(("favorite",id.ToString())))
                        { Insert("favorite",id.ToString(),book); favorites++; }
                foreach (var tag in data.Artists.Values)
                    if (existing.Add(("artist",tag.Id.ToString())))
                    { Insert("artist",tag.Id.ToString(),tag); artists++; }

                var local = new Dictionary<int,List<SavedBook>>();
                foreach (var copy in copies)
                {
                    session.ThrowIfCancellationRequested();
                    int id = copy.File.Id;
                    string path = copy.File.Path;
                    string identity = path.ToUpperInvariant();
                    string old = db.Get("SELECT local_key FROM library.books WHERE identity_path=?",
                        r=>r.Text(),identity).SingleOrDefault();
                    if (old != null && old != copy.Key)
                    { warnings.Add($"保留已有书库版本 · {path}"); continue; }
                    var saved = data.Books.GetValueOrDefault(id);
                    string title = saved?.Card.Title ?? copy.Title;
                    if (old == null)
                    {
                        string author = string.Join("、",saved?.Labels.Where(t=>t.Type=="artist").Select(t=>t.Name) ?? []);
                        db.Run("""
                            INSERT INTO library.books(identity_path,path,local_key,title,author,pages,site_id)
                            VALUES(?,?,?,?,?,?,?)
                            """,identity,path,copy.Key,title,author,copy.Pages,Api.LocalBooks.ValidSiteId(id)?id:0);
                        if (saved?.Card.NumPages == copy.Pages)
                        {
                            var language = Library.LocalLibrary.LanguageCode(saved.Labels);
                            if (language != "und")
                                db.Run("INSERT OR IGNORE INTO library.book_languages VALUES(?,?)",copy.Key,language);
                        }
                        files++;
                    }
                    if (!local.TryGetValue(id,out var list)) local[id]=list=[];
                    list.Add(new(new(-id,title,NumPages:copy.Pages),[],DateTimeOffset.UnixEpoch,
                        LocalPath:path,Edition:copy.Key));
                }

                void Visit(SavedBook book, LegacyShelf.Visit visit)
                {
                    string key = book.Edition;
                    string file = Path.Combine(progress,key+".json");
                    if (!existing.Add(("history",key))) return;
                    if (File.Exists(file)) { warnings.Add($"保留已有阅读进度 #{visit.Id}"); return; }
                    bool valid = visit.Total == book.Card.NumPages && visit.Page > 0 && visit.Page <= visit.Total;
                    int page = valid ? visit.Page : 0;
                    int high = valid ? Math.Clamp(visit.Furthest,page,visit.Total) : 0;
                    if (visit.Page > 0 && !valid) warnings.Add($"页数不匹配，仅导入浏览记录 #{visit.Id}");
                    Insert("history",key,book with { Page=page,Furthest=high,At=visit.At });
                    if (page > 0)
                    {
                        Directory.CreateDirectory(progress);
                        using var output = new FileStream(file,FileMode.CreateNew,FileAccess.Write,FileShare.None);
                        created.Add(file);
                        JsonSerializer.Serialize(output,new { Page=page,Furthest=high });
                    }
                    history++;
                }
                foreach (var v in data.Visits.Values.OrderByDescending(v=>v.At))
                {
                    if (Api.LocalBooks.ValidSiteId(v.Id) && data.Books.TryGetValue(v.Id,out var web)) Visit(web,v);
                    if (local.TryGetValue(v.Id,out var list))
                        foreach (var book in list) Visit(book,v);
                }
                session.ThrowIfCancellationRequested();
            });
        }
        catch
        {
            foreach (string file in created) File.Delete(file);
            throw;
        }
        return new(history,favorites,artists,files,warnings.ToArray());
    }
}
