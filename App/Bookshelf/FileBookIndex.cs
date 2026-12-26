using System.Globalization;

namespace NativeShelf.Bookshelf;

internal sealed record BookFile(string File,string Signature,long Length,long Written,int Match,string Source)
{
    internal bool Current()
    {
        if(!LocalBooks.IndexedFile(File))return false;
        try { var stamp=Packages.ArchiveStamp.Check(File);return stamp.Length==Length&&stamp.Written==Written; }
        catch(Exception e)when(e is IOException or UnauthorizedAccessException or UserError){return false;}
    }
}

internal partial class Shelf
{
    internal string FileStatus(int id)=>db.ReaderState.Opened.GetValueOrDefault(id)?.Source??"";
    internal int MatchedBook(int id)
    {
        int match=db.ReaderState.Opened.GetValueOrDefault(id)?.Match??0;
        return LocalBooks.ValidSiteId(match)?match:0;
    }
    internal Tag[] LocalTags(int id)
    {
        if(!db.Items.TryGetValue(id,out var m))return [];
        var tags=new List<Tag>();
        foreach(int key in m.TagIds)
            if(db.Labels.TryGetValue(key,out var label))tags.Add(new(key,label.Type,label.Name));
        foreach(var (type,names) in m.Tags)
            foreach(string name in names)
                if(!tags.Any(t=>t.Type==type&&t.Name==name))tags.Add(new(0,type,name));
        return [..tags];
    }
    static bool Fits(OpenedArchive archive,Manga book,bool requireCredit)
    {
        if(archive.Conflicting||book.Pages!=archive.Pages||book.Pages<1)return false;
        var authors=book.Tags.GetValueOrDefault("artist",[]);
        if(requireCredit&&(authors.Length==0||archive.Artist.Length==0))return false;
        if(authors.Length>0&&archive.Artist.Length>0&&!authors.Any(a=>Packages.BookKey(a)==Packages.BookKey(archive.Artist)))return false;
        var languages=PublicationLanguage.Codes(book.Tags.GetValueOrDefault("language",[]));
        if(archive.Language!=""&&languages.Length>0&&!languages.Contains(archive.Language))return false;
        var keys=new[]{book.Title,book.JP,book.Pretty}.Where(s=>!string.IsNullOrWhiteSpace(s)).Select(Packages.BookKey).Where(s=>s.Length>0).ToHashSet();
        if(keys.Count==0)return false;
        return archive.Names.Select(Packages.BookKey).Any(keys.Contains);
    }
    int FileId(string signature)
    {
        int start=LocalBooks.First+(int)(uint.Parse(signature[..8],NumberStyles.HexNumber,CultureInfo.InvariantCulture)%LocalBooks.Range);
        var reserved=db.ReaderState.Opened.Keys.Union(files.Keys).Union(db.Items.Keys).Union(db.Favorites).Union(db.Queue)
            .Union(db.Pick).Union(db.Visits.Select(v=>v.Id)).Union(db.ReaderState.Later.Keys).ToHashSet();
        int id=start;
        while(reserved.Contains(id))id=LocalBooks.First+(id-LocalBooks.First+1)%LocalBooks.Range;
        return id;
    }
    static bool SamePath(string? a,string b)=>string.Equals(a,b,StringComparison.OrdinalIgnoreCase);
    internal int IncludeBook(OpenedArchive archive)
    {
        Dispatcher.VerifyAccess();
        if(shutting||Packages.ArchiveStamp.Check(archive.File)!=archive.Stamp)
            throw new UserError("文件在校验后发生变化，请重新打开。");
        var attached=db.ReaderState.Opened;
        int previous=attached.FirstOrDefault(pair=>pair.Value.Signature==archive.Signature).Key;
        if(previous>0&&archive.Hint>0&&attached[previous].Match>0&&attached[previous].Match!=archive.Hint)previous=0;
        int indexed=files.FirstOrDefault(p=>SamePath(p.Value,archive.File)).Key;
        int linked=0;
        string note=archive.Warning;
        bool trusted=indexed>0&&!LocalBooks.Independent(indexed)&&!attached.ContainsKey(indexed)&&
            db.History.Any(h=>h.Id==indexed&&SamePath(h.Filename,archive.File))&&!archive.Conflicting&&
            (archive.Hint==0||archive.Hint==indexed)&&(!db.Items.TryGetValue(indexed,out var existing)||existing.Pages==0||existing.Pages==archive.Pages);
        if(previous>0)linked=attached[previous].Match;
        else if(trusted)linked=indexed;
        if(linked==0&&!archive.Conflicting)
        {
            if(archive.Hint>0 && db.Items.TryGetValue(archive.Hint,out var known))
            {
                if(Fits(archive,known,false))linked=known.Id;
                else if(known.Pages>0)note="与本机资料不符，按独立作品收录";
            }
            else if(archive.Hint==0&&archive.Artist!="")
            {
                var candidates=db.Items.Values.Where(m=>LocalBooks.ValidSiteId(m.Id)&&m.Pages==archive.Pages&&Fits(archive,m,true)).Take(2).ToArray();
                if(candidates.Length==1)linked=candidates[0].Id;
                else if(candidates.Length>1)note="匹配到多个版本，按独立作品收录";
            }
        }
        // Never take a download's slot, replace a different copy, or change
        // the identity of an existing reader tab while a metadata lookup runs.
        bool takeId=linked>0 && (trusted||linked==archive.Hint) && !db.Queue.Contains(linked)&&
            (!files.TryGetValue(linked,out var activeFile)||SamePath(activeFile,archive.File))&&
            (!attached.TryGetValue(linked,out var active)||active.Signature==archive.Signature);
        int id=previous>0?previous:takeId?linked:FileId(archive.Signature);
        bool own=LocalBooks.Independent(id);
        var original=db.Items.GetValueOrDefault(id);
        var book=original?.Capture()??new Manga{Id=id};
        if(linked>0&&db.Items.TryGetValue(linked,out var match)&&id!=linked)
        {
            book=match.Capture();book.Id=id;book.Cover="";book.Thumbs=[];book.Features=null!;
        }
        book.Pages=archive.Pages;
        if(book.Title.Length==0&&book.JP.Length==0)book.Title=archive.Title;
        var tags=new Dictionary<string,string[]>(book.Tags);
        if(archive.Artist!=""&&!tags.ContainsKey("artist"))tags["artist"]=[archive.Artist];
        if(archive.Language!=""&&!tags.ContainsKey("language"))tags["language"]=[archive.Language];
        book.Tags=tags;
        if(linked>0)note=(own?"本机独立副本 · 资料匹配 #":"已核对作品 #")+linked;
        else if(note.Length==0)note=archive.Hint>0?"本机资料 · 待核对 #"+archive.Hint:"本机资料";
        var priorFiles=new Dictionary<int,string>(files);
        var priorAttached=new Dictionary<int,BookFile>(attached);
        var priorLinks=new Dictionary<int,string>(db.ReaderState.Links);
        var priorPick=db.Pick.ToList();
        try
        {
            // A new file may have replaced an earlier one in the very same
            // location. Never transfer that earlier book's history by path.
            foreach(var pair in priorFiles.Where(p=>p.Key!=id&&SamePath(p.Value,archive.File)))files.Remove(pair.Key);
            foreach(var pair in priorAttached.Where(p=>p.Key!=id&&SamePath(p.Value.File,archive.File)))
                attached[pair.Key]=pair.Value with {Written=0,Length=-1};
            foreach(var pair in priorLinks.Where(p=>p.Key!=id&&SamePath(p.Value,archive.File)))db.ReaderState.Links.Remove(pair.Key);
            db.Items[id]=book;
            files[id]=archive.File;
            attached[id]=new(archive.File,archive.Signature,archive.Stamp.Length,archive.Stamp.Written,linked,note);
            if(!own&&archive.File.EndsWith(".cbz",StringComparison.OrdinalIgnoreCase))db.ReaderState.Links[id]=archive.File;
            db.Pick.Remove(id);
            dirtyBooks.Add(id);
            SaveChanges();
        }
        catch
        {
            if(original==null)db.Items.Remove(id);else db.Items[id]=original;
            db.ReaderState.Opened=priorAttached;db.ReaderState.Links=priorLinks;db.Pick=priorPick;
            files.Clear();foreach(var pair in priorFiles)files[pair.Key]=pair.Value;
            throw;
        }
        IndexArchives();Nav();host?.ShelfChanged();
        if(!away&&view==5)nativeList?.Request(false);
        return id;
    }

    internal bool MayCheckFile(int id,OpenedArchive archive)=>!shutting&&archive.Hint>0&&!archive.Conflicting&&
        !Settings.Offline&&!Disabled(Feature.Metadata)&&!Disabled(Feature.Detail)&&rates.Remaining<=TimeSpan.Zero&&
        db.ReaderState.Opened.TryGetValue(id,out var file)&&file.Match==0&&file.Signature==archive.Signature&&
        (!db.Items.TryGetValue(archive.Hint,out var known)||known.Pages<1||known.Title==""&&known.JP=="");

    internal bool ApplyBookInfo(int id,OpenedArchive archive,Book response)
    {
        Dispatcher.VerifyAccess();
        if(response.Id!=archive.Hint||!LocalBooks.Independent(id)||!MayCheckFile(id,archive)||
            !db.ReaderState.Opened.TryGetValue(id,out var record)||!SamePath(record.File,archive.File)||!record.Current())return false;
        var prior=db.Items[id];
        var book=prior.Capture();
        book.Title=response.Title.English??"";book.JP=response.Title.Japanese??"";book.Pretty=response.Title.Pretty??"";
        book.Pages=response.NumPages;
        book.Tags=response.Tags.GroupBy(t=>t.Type).ToDictionary(g=>g.Key,g=>g.Select(t=>t.Name).ToArray());
        bool ok=Fits(archive,book,false);
        if(ok)
        {
            foreach(var pair in prior.Tags)book.Tags.TryAdd(pair.Key,pair.Value);
            book.Date=response.UploadDate;book.Likes=response.NumFavorites;db.Items[id]=book;dirtyBooks.Add(id);
        }
        db.ReaderState.Opened[id]=record with{Match=ok?response.Id:0,
            Source=ok?"已核对公开资料 #"+response.Id:"编号与作品资料不符，保留本机信息"};
        try { SaveChanges(); }
        catch { db.Items[id]=prior;db.ReaderState.Opened[id]=record;throw; }
        IndexArchives();if(!away&&view==5)nativeList?.Request(false);
        return ok;
    }
}
