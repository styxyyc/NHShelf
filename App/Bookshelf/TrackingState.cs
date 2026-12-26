using CoreCard = NativeShelf.Core.Card;

namespace NativeShelf.Bookshelf;

// Kept separate from both the account and reading history. Going back to 5.0
// or 4.5 must not erase these settings when either version rewrites its rows.
internal sealed class TrackingState
{
    public SeriesChoices Choices {get;set;}=new();
    public bool Hover { get; set; } = true;
    public bool Automatic { get; set; } = true;
    public Dictionary<int,ArtistWatch> Artists { get; set; } = [];
    public Dictionary<int,SeriesReport> Reports { get; set; } = [];
    public HashSet<int> Hidden { get; set; } = [];
    public HashSet<int> Muted { get; set; } = [];
    public DateTimeOffset PauseUntil { get; set; } // 5.1 global pause, migrated on read
    public DateTimeOffset PausedAuthors { get; set; }
    public DateTimeOffset PausedSeries { get; set; }
    public DateTimeOffset ResumeSeries { get; set; }
    public DateTimeOffset ResumeArtists { get; set; }
    public void Normalize()
    {
        Choices??=new();Choices.Normalize();
        if (PauseUntil!=default) { PausedAuthors=PausedSeries=PauseUntil; PauseUntil=default; }
        Artists ??= []; Reports ??= []; Hidden ??= []; Muted ??= [];
        foreach(var key in Artists.Keys.ToArray())
            if (key <= 0 || Artists[key] is not {Artist.Id: >0, Artist.Type: "artist", Latest:not null, Unread:not null} value
                || key!=value.Artist.Id || string.IsNullOrWhiteSpace(value.Artist.Name))
                Artists.Remove(key);
            else
            {
                var cards=value.Latest.Where(c=>c is {Id:>0,Blacklisted:false}).DistinctBy(c=>c.Id).Take(120).ToArray();
                var ids=cards.Select(c=>c.Id).ToHashSet();
                if(cards.Length!=value.Latest.Length||value.Unread.Any(i=>!ids.Contains(i)))
                    Artists[key]=value with {Latest=cards,Unread=value.Unread.Where(ids.Contains).Distinct().ToArray()};
            }
        foreach(var key in Reports.Keys.ToArray())
            if (key <= 0 || Reports[key] is not {Source.Info.Id: >0, Matches:not null} report
                || key!=report.Source.Info.Id||!Valid(report.Source)) Reports.Remove(key);
            else if(report.Matches.Length>120||report.Matches.Any(b=>!Valid(b)))
                Reports[key]=report with{Matches=report.Matches.Where(Valid).Take(120).ToArray(),Partial=true};
        static bool Valid(SeriesBook? b)=>b is {Info.Id:>0,Info.Blacklisted:false,Labels:not null}&&
            b.Labels.All(t=>t is {Name:not null,Type:not null});
    }
}

internal sealed record ArtistWatch(Tag Artist, DateTimeOffset Added, DateTimeOffset Checked, CoreCard[] Latest, int[] Unread)
{
    internal static ArtistWatch Create(Tag artist,DateTimeOffset now)
    {
        if (artist.Type!="artist" || artist.Id<1 || string.IsNullOrWhiteSpace(artist.Name))
            throw new UserError("没有有效的作者标签。");
        return new(artist,now,default,[],[]);
    }
    internal ArtistWatch Observe(IEnumerable<CoreCard> input, DateTimeOffset now)
    {
        var cards=input.Where(c=>c is {Id:>0, Blacklisted:false} &&
            (c.TagIds is not {Length:>0} || c.TagIds.Contains(Artist.Id))).DistinctBy(c=>c.Id).Take(96).ToArray();
        var prior=Latest.Select(c=>c.Id).ToHashSet();
        // Only the prefix before a known title can count as a new upload.
        // Do not label the newly exposed tail after an older title disappears.
        var unread=Checked==default ? [] : cards.TakeWhile(c=>!prior.Contains(c.Id)).Select(c=>c.Id).ToArray();
        var keep=cards.Concat(Latest.Where(c=>Unread.Contains(c.Id))).DistinctBy(c=>c.Id).Take(120).ToArray();
        var ids=keep.Select(c=>c.Id).ToHashSet();
        return this with {Checked=now,Latest=keep,Unread=unread.Concat(Unread).Where(ids.Contains).Distinct().ToArray()};
    }
}

// Only the compact public book fields needed to explain a match are retained.
// No page manifest, account flags, credentials or full-size images go here.
internal sealed record SeriesBook(CoreCard Info, Tag[] Labels, string Pretty="")
{
    internal int Id => Info.Id;
    internal static bool Useful(string kind)=>kind is "artist" or "group" or "circle" or "language" or "parody";
    internal static SeriesBook From(Book book) => new(book.Summary, book.Tags.Where(t=>Useful(t.Type)).ToArray(),book.Title.Pretty??"");
    internal static SeriesBook From(CoreCard card, IReadOnlyDictionary<int,LabelData> labels)
    {
        List<Tag> tags=[];
        foreach(int id in card.TagIds??[])
            if(labels.TryGetValue(id,out var known))
            {
                if(Useful(known.Type))tags.Add(new(id,known.Type,known.Name));
            }
            else if(PublicationLanguage.Known(id) is {} name)tags.Add(new(id,"language",name));
        return new(card,[..tags]);
    }
    internal static SeriesBook From(Manga book, IReadOnlyDictionary<int,LabelData> labels)
    {
        var item=From(new CoreCard(book.Id,book.Title,book.JP,book.Cover,book.Pages,book.Likes,book.TagIds),labels);
        var tags=item.Labels.ToList();
        foreach(var (kind,values) in book.Tags)
        {
            if(!Useful(kind))continue;
            foreach(string name in values)
                if(!string.IsNullOrWhiteSpace(name)&&!tags.Any(x=>x.Type==kind&&x.Name.Equals(name,StringComparison.OrdinalIgnoreCase)))
                    tags.Add(new(0,kind,name));
        }
        return item with {Labels=[..tags], Pretty=book.Pretty};
    }
    // Reconcile a sparse listing, detail and an older report only by exact ID.
    // Missing names can recover an alias. Known credits never get replaced
    // by conflicting data from a search result.
    internal SeriesBook Enrich(SeriesBook other)
    {
        if(Id!=other.Id || other.Info.Blacklisted)return this;
        static string Pick(string? current,string? fallback)=>string.IsNullOrWhiteSpace(current)?fallback??"":current;
        var extra=other.Info;
        var tags=Labels.ToList();
        foreach(var group in other.Labels.Where(t=>Useful(t.Type)).GroupBy(t=>t.Type))
        {
            if(!Labels.Any(t=>t.Type==group.Key))tags.AddRange(group);
            else foreach(var tag in group.Where(t=>t.Id>0))
            {
                int i=tags.FindIndex(x=>x.Id==0&&x.Type==tag.Type&&string.Equals(x.Name,tag.Name,StringComparison.OrdinalIgnoreCase));
                if(i>=0)tags[i]=tag;
            }
        }
        return this with {Info=Info with {
            EnglishTitle=Pick(Info.EnglishTitle,extra.EnglishTitle),
            JapaneseTitle=Pick(Info.JapaneseTitle,extra.JapaneseTitle),
            Thumbnail=Pick(Info.Thumbnail,extra.Thumbnail),
            NumPages=Info.NumPages>0?Info.NumPages:extra.NumPages,
            TagIds=Info.TagIds is {Length:>0}?Info.TagIds:extra.TagIds
        }, Labels=[..tags], Pretty=Pick(Pretty,other.Pretty)};
    }
    internal string Language => PublicationLanguage.Names(Labels).Select(PublicationLanguage.Canonical).FirstOrDefault(s=>s!="") ?? "";
}
internal sealed record SeriesReport(SeriesBook Source,SeriesBook[] Matches, DateTimeOffset Checked,bool Partial=false,bool Detailed=false);

partial class Library
{
    public TrackingState Tracking { get; set; } = new();
    internal bool WithoutTracking { get; private set; }
}
internal partial class Shelf
{
    internal void SaveTracking()
    {
        if(!shutting)db.SaveTracking(home);
    }
    internal TrackingSnapshot CaptureSeries()=>TrackingSnapshot.Capture(db,LocalBookIds(),FavoriteOrder().Union(observedFavorites));
    internal int[] LocalBookIds() => files.Keys.ToArray();
    internal void ObserveSeries(SeriesBook book)
    {
        Observe(book.Info);
        foreach(var t in book.Labels.Where(t=>t.Id>0))db.Labels[t.Id]=new(t.Type,t.Name);
    }
    internal int SelectSeries(IEnumerable<SeriesBook> input)
    {
        var picked=db.Pick.ToHashSet();
        int count=0;
        foreach(var book in input)
        {
            if(book.Id<1||!Eligible(book.Id)||!picked.Add(book.Id))continue;
            ObserveSeries(book);
            db.Pick.Add(book.Id);count++;
        }
        if(count>0){ SaveChanges();Nav(); }
        return count;
    }
}
