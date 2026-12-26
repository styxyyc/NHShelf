using System.IO.Compression;
using NativeShelf.Core;
using CoreCard = NativeShelf.Core.Card;

namespace NativeShelf.Bookshelf;

// Only a user-requested preview reads the standalone store. No account,
// response, search or key table is imported. Linked CBZ files stay in place.
internal sealed record NativeImport(List<Entry> Records, List<MemoryPage> Marks, int Skipped)
{
    internal static string StandardFile => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "NHShelf.Native", "Main", "native-v1.sqlite");

    internal static bool LocalArchive(string? file) =>
        !string.IsNullOrWhiteSpace(file) && Path.IsPathFullyQualified(file)
        && !file.StartsWith(@"\\",StringComparison.Ordinal) && !file.StartsWith("//",StringComparison.Ordinal)
        && file.EndsWith(".cbz",StringComparison.OrdinalIgnoreCase) && File.Exists(file);

    static bool Readable(Entry entry)
    {
        if (!LocalArchive(entry.File)) return false;
        try
        {
            using var zip = ZipFile.OpenRead(entry.File!);
            return Packages.Accepts(zip,entry.Card.NumPages);
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UserError or UnauthorizedAccessException)
        { return false; }
    }
    internal static NativeImport Preview(string file, CancellationToken ct)
    {
        using var sql = new Sqlite(file,readOnly:true);
        sql.Run("BEGIN");
        if (sql.Get("PRAGMA user_version",r=>r.Number()).Single()!=1) throw new UserError("无法识别这份独立版书库。");
        int skipped=0;
        var raw = sql.Get("SELECT data FROM config WHERE name='preferences'",row=>row.Bytes()).SingleOrDefault();
        var prefs=raw==null?new Preferences():Codec.Read<Preferences>(raw);
        var rows=sql.Get("SELECT id,card,page,visited,saved,file,downloaded FROM records WHERE saved>0 OR visited>0 OR downloaded>0",
            r=>
            {
                ct.ThrowIfCancellationRequested();
                var card=Codec.Read<CoreCard>(r.Bytes(1));
                if (card.Id<=0||card.Id!=r.Number(0)||card.NumPages is <0 or >20000) throw new InvalidDataException();
                return new Entry(card,(int)Math.Clamp(r.Number(2),0,Math.Max(1,card.NumPages)),
                    r.Number(3),r.Number(4),r.Text(5),r.Number(6));
            });
        sql.Run("ROLLBACK");
        var records = new List<Entry>();
        foreach(var item in rows)
        {
            ct.ThrowIfCancellationRequested();
            var value=item;
            if(item.Downloaded>0 && !Readable(item))
            {
                skipped++;
                value=item with { File=null, Downloaded=0 };
            }
            if(value.Saved>0||value.Visited>0||value.Downloaded>0) records.Add(value);
        }
        var marks = (prefs.Bookmarks??[]).Where(m=>m?.Route is { Page:>0, Area:>=Area.Latest and <=Area.Index }
            && m.Route.Query!=null && m.Filter!=null && m.Name!=null).Take(200).ToList();
        return new(records,marks,skipped);
    }
    internal string Merge(Library db,IReadOnlyDictionary<int,string> files)
    {
        int later=0, progress=0, links=0, bookmarks=0;
        var extra=db.ReaderState;
        var visits=db.Visits.DistinctBy(v=>v.Id).ToDictionary(v=>v.Id);
        var queue=db.Queue.Concat(db.Pick).ToHashSet();
        foreach(var item in Records)
        {
            var card=item.Card;int id=card.Id;
            var m=db.Item(id);
            if(m.Title=="")m.Title=card.Title;
            if(m.JP=="")m.JP=card.JapaneseTitle??"";
            if(m.Cover==""&&MediaAddress.ValidPath(card.Thumbnail))m.Cover=card.Thumbnail.TrimStart('/');
            if(m.TagIds.Length==0 && card.TagIds!=null)m.TagIds=card.TagIds;
            if(m.Pages==0)m.Pages=card.NumPages;
            if(m.Likes==0&&!m.HasVoteCount)m.Likes=card.NumFavorites;
            if(item.Saved>0&&extra.Later.TryAdd(id,item.Saved))later++;
            if(item.Visited is >0 and <253402214400000L && item.Page>0)
            {
                var at=DateTimeOffset.FromUnixTimeMilliseconds(item.Visited).LocalDateTime;
                if(!visits.TryGetValue(id,out var previous)||previous.Page==0||at>previous.At)
                {
                    visits[id]=new(id,m.Pages>0?Math.Min(m.Pages,item.Page):item.Page,m.Pages,at);
                    progress++;
                }
            }
            if(item.Downloaded>0 && LocalArchive(item.File) && !queue.Contains(id) && !files.ContainsKey(id)
                && !LocalArchive(extra.Links.GetValueOrDefault(id)))
            {
                extra.Links[id]=item.File!;
                links++;
            }
        }
        db.Visits=visits.Values.OrderByDescending(v=>v.At).ToList();
        var known=extra.Options.Bookmarks.Select(m=>(m.Route,m.Filter)).ToHashSet();
        foreach(var mark in Marks)
        {
            if(extra.Options.Bookmarks.Count>=200)break;
            if(!known.Add((mark.Route,mark.Filter)))continue;
            extra.Options.Bookmarks.Add(mark);bookmarks++;
        }
        extra.NativeImported=true;
        return $"已导入 {later} 本稍后阅读、{progress} 条进度、{bookmarks} 个书签，关联 {links} 份 CBZ。";
    }
}

internal partial class Shelf
{
    internal string ImportNative(NativeImport incoming)
    {
        if(Busy||EditingFavorites||shutting)throw new UserError("请先等待当前任务结束。");
        StopExplore();cacheStop?.Cancel();visitTimer.Stop();
        db.Snapshot(home,"before-native-import");
        var next=Library.Load(home);
        var summary=incoming.Merge(next,files);
        next.Save(home);
        db=next;dirtyBooks.Clear();Scan();Nav();
        return summary;
    }
}
