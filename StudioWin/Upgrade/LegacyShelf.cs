using Api = NativeShelf.Core;

namespace Shelf.Upgrade;

// 5.8 Storage: App/Bookshelf/{Store,Data,ReadingState,TrackingStore}.cs.
// Deliberately avoid Library.Load: the desktop loader can rewrite old settings.
internal sealed class LegacyShelf
{
    internal record Visit(int Id, int Page, int Total, DateTimeOffset At, int Furthest = 0);
    internal record FileRef(int Id, string Path, long Length = 0, long Written = 0);
    record Completed(int Id, string Filename, long Bytes);
    record Label(string Type, string Name);
    record Settings(Visit[] Visits, int[] Favorites, Completed[] History, Dictionary<int,Label> Labels,
        bool NeedFullFavorites, bool? PendingNewAccount);
    record Opened(string File, long Length, long Written, string Signature);
    record Reader(Dictionary<int,Opened> Opened, Dictionary<int,string> Links);
    record Watch(Api.Tag Artist);
    record Tracking(Dictionary<int,Watch> Artists);
    record Manga(int Id, string Title, string JP, string Pretty, string Cover, int Pages, int Likes,
        int[] TagIds, Dictionary<string,string[]> Tags);

    internal readonly Dictionary<int,SavedBook> Books = [];
    internal readonly Dictionary<int,Visit> Visits = [];
    internal readonly HashSet<int> Favorites = [];
    internal readonly Dictionary<int,Api.Tag> Artists = [];
    internal readonly Dictionary<string,FileRef> Files = new(StringComparer.OrdinalIgnoreCase);
    internal readonly List<string> Warnings = [];

    internal static LegacyShelf Read(string path, CancellationToken token)
    {
        if (!Path.IsPathFullyQualified(path) || !char.IsAsciiLetter(path[0]) ||
            !Path.GetFileName(path).Equals("shelf4.sqlite",StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("请选择本机 5.8 正式库 shelf4.sqlite。");
        using var locked = new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
        if (File.Exists(path+"-wal") || File.Exists(path+"-journal"))
            throw new IOException("请先正常退出旧版并等待数据库保存。");
        using var db = new Api.Sqlite(path,readOnly:true);
        db.Run("BEGIN");
        var result = new LegacyShelf();
        result.Load(db,token);
        db.Run("COMMIT");
        return result;
    }

    void Load(Api.Sqlite db, CancellationToken token)
    {
        T Row<T>(int id) where T:class => db.Get("SELECT value FROM settings WHERE id=?",
            r => JsonSerializer.Deserialize<T>(r.Text()),id).SingleOrDefault();
        var settings = Row<Settings>(1) ?? throw new InvalidDataException("缺少 5.8 书架设置。");
        foreach (var v in settings.Visits ?? [])
            if (v.Id > 0) Visits.TryAdd(v.Id,v);
        if (settings.NeedFullFavorites && settings.PendingNewAccount != false)
            Warnings.Add("旧版账号切换尚未确认，已跳过收藏。");
        else Favorites.UnionWith((settings.Favorites ?? []).Where(Api.LocalBooks.ValidSiteId));

        var reader = Row<Reader>(3);
        void FileCandidate(int id,string path,long size=0,long written=0)
        {
            if (!Api.LocalBooks.ValidSiteId(id) && !Api.LocalBooks.Independent(id)) return;
            try
            {
                string full = Api.LocalBooks.Normalize(path,true);
                Files.TryAdd(full,new(id,full,size,written));
            }
            catch (Api.UserError) { Warnings.Add($"跳过无效本地路径 #{id}"); }
        }
        foreach (var (id,file) in reader?.Opened ?? Row<Dictionary<int,Opened>>(524) ?? [])
        {
            if (file?.Signature?.Length != 64 || file.Length <= 0 || file.Written <= 0)
            { Warnings.Add($"跳过不完整的文件记录 #{id}"); continue; }
            FileCandidate(id,file.File,file.Length,file.Written);
        }
        foreach (var (id,path) in reader?.Links ?? []) FileCandidate(id,path);
        foreach (var item in settings.History ?? []) FileCandidate(item.Id,item.Filename,item.Bytes);

        void Artist(Watch watch)
        {
            if (watch?.Artist is { Id:>0, Type:"artist" } tag && !string.IsNullOrWhiteSpace(tag.Name))
                Artists[tag.Id] = tag;
        }
        var tracking = Row<Tracking>(4);
        if (tracking?.Artists != null) foreach (var watch in tracking.Artists.Values) Artist(watch);
        if (db.Get("SELECT name FROM sqlite_master WHERE type='table' AND name='tracking_entries'",r=>r.Text()).Count>0)
            foreach (var watch in db.Get("SELECT value FROM tracking_entries WHERE kind=1",
                r => JsonSerializer.Deserialize<Watch>(r.Text()))) Artist(watch);

        var wanted = Visits.Keys.Concat(Favorites).Concat(Files.Values.Select(f=>f.Id)).ToHashSet();
        foreach (var m in db.Get("SELECT id,value FROM books", r => {
            token.ThrowIfCancellationRequested();
            int id = (int)r.Number();
            if (!wanted.Contains(id)) return null;
            var book = JsonSerializer.Deserialize<Manga>(r.Text(1));
            return book?.Id == id ? book : null;
        }))
        {
            if (m == null || m.Pages is < 0 or > 20000) continue;
            var title = new[]{m.Title,m.JP,m.Pretty}.FirstOrDefault(t=>!string.IsNullOrWhiteSpace(t)) ?? $"作品 #{m.Id}";
            string cover = Api.MediaAddress.ValidPath(m.Cover) ? m.Cover : "";
            var ids = m.TagIds ?? [];
            var labels = ids.Select(i=> {
                var label = settings.Labels?.GetValueOrDefault(i);
                if (label != null) return new Api.Tag(i,label.Type,label.Name);
                var language = Api.PublicationLanguage.Known(i);
                return language == null ? null : new Api.Tag(i,"language",language);
            }).OfType<Api.Tag>().ToArray();
            var card = new Api.Card(m.Id,title,m.JP,cover,m.Pages,m.Likes,ids);
            var at = Visits.GetValueOrDefault(m.Id)?.At ?? DateTimeOffset.UnixEpoch;
            Books[m.Id] = new(card,labels,at,Edition:$"web-{m.Id}-{Backup.Envelope.SiteEdition(cover,m.Pages) ?? $"pages-{m.Pages}"}");
        }
        foreach (int id in Favorites.Concat(Visits.Keys).Distinct().Except(Books.Keys))
            Warnings.Add($"缺少作品资料 #{id}，跳过对应记录。");
    }
}
