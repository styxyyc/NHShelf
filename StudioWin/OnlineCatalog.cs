using Api=NativeShelf.Core;

namespace Shelf;

internal sealed class OnlineCatalog : Api.ICache
{
    readonly System.Collections.Concurrent.ConcurrentDictionary<string,Api.CacheItem> responses=new();
    readonly Dictionary<int,Api.Tag> tags=[];
    readonly Dictionary<int,WeakReference<Book>> byId=[];
    int mapped;
    // Views, history and downloads keep their own live cards. Keep identity without pinning every page.
    void TrimCatalog(){
        int discard=all.Count-512;
        if(discard>0)all.RemoveAll(b=>!b.Favorite && discard-- > 0);
        foreach(var id in byId.Where(pair=>!pair.Value.TryGetTarget(out _)).Select(pair=>pair.Key).ToArray())
            byId.Remove(id);
        if(tags.Count>8192)
            foreach(var id in tags.Keys.Take(tags.Count-8192).ToArray())tags.Remove(id);
    }
    readonly List<Book> all;
    readonly string[] kinds=["tag","character","parody","artist","group"];
    internal ThumbnailCache Thumbnails;
    internal readonly Api.Catalog ApiClient;
    string[] thumbs=Api.MediaAddress.Hosts(null,true),images=Api.MediaAddress.Hosts(null,false);
    internal OnlineCatalog(Api.Transport http,List<Book> books)
    {
        all=books;
        ApiClient=new(http,this);
    }
    public Api.CacheItem Load(string scope,string path)=>responses.GetValueOrDefault(scope+"/"+path);
    public void Save(string scope,string path,byte[] body)
    {
        if(responses.Count>=96)responses.TryRemove(responses.Keys.First(),out _);
        responses[scope+"/"+path]=new(DateTimeOffset.UtcNow,body);
    }
    public void Invalidate(string scope,string prefix)
    {
        foreach(var key in responses.Keys.Where(k=>k.StartsWith(scope+"/"+prefix,StringComparison.Ordinal)).ToArray())responses.TryRemove(key,out _);
    }
    public async Task Hosts(CancellationToken token)
    {
        try{
            var servers=await ApiClient.Cdn(token);
            thumbs=Api.MediaAddress.Hosts(servers.ThumbServers,true);
            images=Api.MediaAddress.Hosts(servers.ImageServers,false);
        }catch(Api.UserError){ /* Transport provides the standard hosts when discovery is unavailable. */ }
    }
    public async Task<byte[]> Media(string path,bool thumb,CancellationToken token)
    {
        if(!Api.MediaAddress.ValidPath(path))throw new InvalidDataException("图片地址无效");
        if(thumb && Thumbnails!=null)
            return await Thumbnails.Read(path,t=>FetchImage(path,true,t),token).ConfigureAwait(false);
        return await FetchImage(path,thumb,token).ConfigureAwait(false);
    }
    async Task<byte[]> FetchImage(string path,bool thumb,CancellationToken token)
    {
        var servers=thumb?thumbs:images;
        for(int i=0;;i++){
            var uri=new Uri(servers[i]+"/"+path.TrimStart('/'));
            try{return await ApiClient.Http.Media(uri,token,!thumb && i==0 && servers.Length>1).ConfigureAwait(false);}
            catch(Api.UserError e) when(i==0 && servers.Length>1 && e.Kind is Api.ErrorKind.Network or Api.ErrorKind.Missing){}
        }
    }
    public Book Restore(SavedBook saved)
    {
        foreach(var tag in saved.Labels)tags[tag.Id]=tag;
        return Map(saved.Card);
    }
    public Book Map(Api.Card c)
    {
        if(!byId.TryGetValue(c.Id,out var weak) || !weak.TryGetTarget(out var b)){
            if(++mapped%256==0)TrimCatalog();
            b=new Book{Id=c.Id,Tags=[],Language="und"};
            byId[c.Id]=new(b);
            all.Add(b);
        }
        if(b.Data==null){
            string previous=b.Edition;
            b.Title=c.Title;b.FileName=c.Thumbnail;b.Pages=c.NumPages;b.Likes=c.NumFavorites;
            if(b.LastPage!=0 && previous!=b.Edition){
                b.LastPage=b.Furthest=0;
                b.Update(nameof(Book.Progress));b.Update(nameof(Book.Reading));
            }
            b.TagIds=c.TagIds??[];
            Labels(b);
        }
        return b;
    }
    void Labels(Book b)
    {
        b.Labels=b.TagIds.Select(i=>tags.GetValueOrDefault(i)??b.Labels.FirstOrDefault(t=>t.Id==i)).OfType<Api.Tag>().ToArray();
        b.Tags=b.Labels.Where(t=>t.Type is "tag" or "character" or "parody").Select(t=>t.Name).Distinct().ToArray();
        b.Author=string.Join("、",b.Labels.Where(t=>t.Type=="artist").Select(t=>t.Name));
        if(b.Author.Length==0)b.Author=b.Labels.FirstOrDefault(t=>t.Type=="group")?.Name??"未知作者";
        var languages=Api.PublicationLanguage.Codes(Api.PublicationLanguage.Names(b.Labels)
            .Concat(b.TagIds.Select(Api.PublicationLanguage.Known)));
        b.Language=languages.Length>1?"multi":languages.FirstOrDefault() switch{
            "chinese"=>"zh","japanese"=>"ja","english"=>"en","korean"=>"ko",_=>"und"};
        foreach(var key in new[]{"Author","Caption","Flag","Mark","PagesText","Title"})b.Update(key);
    }
    public async Task Enrich(List<Book> books,CancellationToken ct)
    {
        var ids=books.SelectMany(b=>b.TagIds).Distinct().Where(i=>!tags.ContainsKey(i)).ToArray();
        if(ids.Length==0)return;
        try{
            foreach(var tag in await ApiClient.Tags(ids,ct))tags[tag.Id]=tag;
            foreach(var b in books)Labels(b);
        }catch(Api.UserError){}
        catch(OperationCanceledException) when(ct.IsCancellationRequested){}
    }
    internal List<Book> RelatedBooks(Book book,int count)=>
        (book.Data.Related??[]).Where(c=>!c.Blacklisted && c.Id!=book.Id)
            .DistinctBy(c=>c.Id).Take(count).Select(Map).ToList();

    public async Task<Book> Detail(int id,CancellationToken ct)
    {
        var data=(await ApiClient.Details(id,ApiClient.Authorized,ct)).Value;
        ct.ThrowIfCancellationRequested();
        foreach(var tag in data.Tags)tags[tag.Id]=tag;
        var b=Map(data.Summary);
        string edition=b.Edition;
        b.Data=data;
        if(b.Edition!=edition)b.LastPage=b.Furthest=0;
        b.TagIds=data.Tags.Select(t=>t.Id).ToArray();
        Labels(b);
        return b;
    }
    public async Task<List<Book>> Rank(IEnumerable<Book> pool,Book seed,IEnumerable<Book> recent=null,IEnumerable<SavedBook> feedback=null,int? mode=null,CancellationToken token=default)
    {
        var votes=(feedback??[]).OrderByDescending(x=>x.At).ToList();
        var hidden=votes.Where(x=>x.Value<0).Select(x=>x.Card.Id).ToHashSet();
        var candidates=pool.Where(b=>b!=seed && b.LocalPath==null && !hidden.Contains(b.Id)).DistinctBy(b=>b.Id).ToList();
        if(candidates.Count==0)return [];
        string[][] Terms(Book b)=>b.Labels.Length==0?[b.Tags,[],[],[b.Author],[]]:
            kinds.Select(k=>b.Labels.Where(t=>t.Type==k).Select(t=>t.Name).ToArray()).ToArray();
        var related=seed?.Data?.Related?.Select(c=>c.Id).ToHashSet();
        var favorites=all.Where(b=>b.Favorite && !hidden.Contains(b.Id)).ToList();
        var visits=(recent??[]).Where(b=>b.LocalPath==null && b.Pages>0 && b.LastPage>=b.Pages*.25 && !hidden.Contains(b.Id)).Take(40);
        var now=DateTimeOffset.UtcNow;
        var input=new{
            op="rank",mode=mode??(seed!=null?2:favorites.Count>0?1:0),seed=seed==null?null:Terms(seed),
            limit=candidates.Count,origin=seed?.Id.ToString()??"",day=DateTimeOffset.UtcNow.ToUnixTimeSeconds()/86400,
            favorites=favorites.Select(b=>new{id=b.Id.ToString(),terms=Terms(b)}).ToArray(),
            reading=visits.Select(b=>new{terms=Terms(b),pages=b.Pages,coverage=(double)b.LastPage/b.Pages,days=(now-b.Visited).TotalDays}).ToArray(),
            votes=votes.Take(80).Select(x=>new{
                terms=kinds.Select(k=>x.Labels.Where(t=>t.Type==k).Select(t=>t.Name).ToArray()).ToArray(),weight=x.Value,days=(now-x.At).TotalDays}).ToArray(),
            rows=candidates.Select(b=>new{id=b.Id.ToString(),pages=b.Pages,likes=b.Likes,terms=Terms(b),
                related=related?.Contains(b.Id)==true,ranks=new[]{b.Rank,0,0}}).ToArray()};
        var picks=await Task.Run(()=>Api.RustCore.Discovery<JsonElement[]>(input),token);
        token.ThrowIfCancellationRequested();
        return picks.Select(p=>candidates[p.GetProperty("index").GetInt32()]).ToList();
    }
}
