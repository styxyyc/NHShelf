using NativeShelf.Bookshelf;

namespace NativeShelf.Mobile;

// Only public IDs and constrained values cross the LAN. Neither a filesystem
// path nor a media URL is accepted as an operation argument.
internal sealed record ShelfPoint(int Page,int Furthest,bool Favorite,bool Later);
internal sealed record ShelfEdit(int Id,string Edition,int Total,ShelfPoint? Base,ShelfPoint? Value)
{
    public bool Valid()=>LocalBooks.ValidSiteId(Id) && Edition is {Length:<=96} &&
        Total is >0 and <=20000 && (Value!=null || Base!=null) &&
        (Value==null || ValidPoint(Value)) && (Base==null || ValidPoint(Base));
    bool ValidPoint(ShelfPoint p)=>p.Page>=0 && p.Page<=p.Furthest && p.Furthest<=Total;
}
internal sealed record MobileRequest
{
    public string Op {get;init;}="";
    public string View {get;init;}="";
    public string Query {get;init;}="";
    public string Order {get;init;}="";
    public string Name {get;init;}="";
    public string Text {get;init;}="";
    public string Source {get;init;}="";
    public int Id {get;init;}
    public int Ref {get;init;}
    public int Index {get;init;}
    public int Level {get;init;}
    public int Page {get;init;}=1;
    public int? BasePage {get;init;}
    public bool On {get;init;}
    public bool Refresh {get;init;}
    public bool Confirm {get;init;}
    public int Version {get;init;}
    public string Profile {get;init;}="";
    public ShelfEdit[] Items {get;init;}=[];
    public int[] Ids {get;init;}=[];
    public SelectionRule Filter {get;init;}=new();
    public NameEdit? Edit {get;init;}
    public ExploreOptions? Taste {get;init;}
    public NameOptions? Naming {get;init;}

    internal void Validate()
    {
        if(Op=="shelfSync" && (Version!=1 || Profile is not {Length:>0 and <=48} ||
            Items is not {Length:<=64} || Items.Any(e=>e==null || !e.Valid()) ||
            Items.Select(e=>e.Id).Distinct().Count()!=Items.Length)) throw new UserError("交换记录无效。");
        if(Op is not {Length:>0 and <=40}||View is not {Length:<=40}||Order is not {Length:<=40}
            ||Query is not {Length:<=512}||Name is not {Length:<=256}||Text is not {Length:<=16000}
            ||BasePage is <0 or >20000||Source is not {Length:<=32}||Page is <1 or >1_000_000||Id<0||Ref<0||Index is <0 or >1_000_000||Level is <0 or >1_000_000
            ||Ids is not {Length:<=1000}||Ids.Any(i=>!LocalBooks.ValidSiteId(i)&&!LocalBooks.Independent(i)))
            throw new UserError("输入内容或数量超出范围。");
        if(Filter is not {Artist.Length:<=256,Include.Length:<=512,Exclude.Length:<=512,Group.Length:<=128,Query.Length:<=512,
            State:>=0 and <=4,Sort:>=0 and <=6,Language:>=0 and <=4,Reading:>=0 and <=3,Min:>=0 and <=20000,Max:>=0 and <=20000}
            ||Filter.Max>0&&Filter.Min>Filter.Max)throw new UserError("请检查筛选条件和页数范围。");
        if(Edit!=null && Edit is not {Author.Length:<=320,Series.Length:<=320,Part.Length:<=60,Work.Length:<=320})
            throw new UserError("文件命名无效。");
        if(Taste!=null && (Taste is not {Size:6 or 12 or 20,Variety:>=0 and <=50,Language:>=0 and <=4,Exclude.Length:<=300}
            ||Taste.Exclude.Any(t=>t is not {Length:<=256})))throw new UserError("推荐偏好超出范围。");
        if(Naming!=null&&Naming is not {Aliases.Length:<=16000,Pattern.Length:<=150})
            throw new UserError("请检查命名模板和别名。");
    }
    internal void Confirmed()
    {
        if(!Confirm)throw new UserError("请确认后再执行此操作。");
    }
    internal int SiteId()=>LocalBooks.ValidSiteId(Id)?Id:throw new UserError("请使用有效的官网作品编号。");
}
internal sealed record NameEdit(string Author,string Series,string Part,string Work);
internal sealed record NameOptions(bool Smart,bool Sort,bool ChineseFirst,string Aliases,string Pattern);
internal sealed record ExploreOptions(int Size,int Language,int Variety,bool FilterEditions,bool UseReading,string[] Exclude);
internal sealed record MobileCard(int Id,string Title,string? Original,int Pages,int Likes,string Language,
    bool Local,bool Independent,bool Later,bool Favorite,bool Queued,bool Picked,int Page,string Artist,bool Cover,bool Fresh);

// A bounded per-session cache of site-supplied metadata. Nothing sent by the
// browser is trusted to identify a file, URL, tag name or a replacement title.
internal sealed partial class MobileCatalog
{
    internal string? SyncProfile, SyncScope;
    internal string? TrustedId {get;set;}
    internal DateTimeOffset? TrustedUntil {get;set;}
    internal bool Permanent {get;set;}
    readonly Dictionary<int,Card> cards=[];
    readonly Dictionary<(int,bool),Book> books=[],readers=[];
    readonly Dictionary<int,Tag> artists=[];
    static void Remember<TKey,T>(Dictionary<TKey,T> map,TKey key,T value,int limit)where TKey:notnull
    {
        if(!map.ContainsKey(key)&&map.Count>=limit)
            foreach(var old in map.Keys.Take(Math.Max(1,limit/4)).ToArray())map.Remove(old);
        map[key]=value;
    }
    internal void Keep(Card card)
    {
        lock(cards)if(card.Id>0&&!card.Blacklisted)Remember(cards,card.Id,card,3072);
    }
    internal void Keep(Book book,bool local,bool reading)
    {
        // Retain recent readers even when other tabs load many previews.
        lock(books){
        var key=(book.Id,local);
        if(reading||readers.ContainsKey(key))
        {
            books.Remove(key);
            Remember(readers,key,book,4);
        }
        else Remember(books,key,book,12);
        }
        if(!local)Keep(book.Summary);
        foreach(var tag in book.Tags)Keep(tag);
    }
    internal void Keep(Tag tag)
    {
        lock(artists)if(tag.Type=="artist"&&tag.Id>0)Remember(artists,tag.Id,tag,1024);
    }
    internal Card? Card(int id){lock(cards)return cards.GetValueOrDefault(id);}
    internal Tag? Artist(int id){lock(artists)return artists.GetValueOrDefault(id);}
    internal Book? Book(int id,bool local){lock(books)return readers.GetValueOrDefault((id,local))??books.GetValueOrDefault((id,local));}
    internal Task<OnlineLabels[]> Labels(Core.Catalog api,MobileRequest request,Func<int,Tag[]> local,CancellationToken ct)
    {
        if(request.Ids.Length is 0 or >60)throw new UserError("每批请选择 1 至 60 本已加载的作品。");
        var input=request.Ids.Select(id=>Card(id)??throw new UserError("请刷新列表后重新筛选。")).ToArray();
        return OnlineLabels.Resolve(api,input,local,ct);
    }
}
