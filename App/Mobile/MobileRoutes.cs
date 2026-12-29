using NativeShelf.Mobile;
using NativeShelf.Bookshelf;
using SiteCatalog=NativeShelf.Core.Catalog;

namespace NativeShelf.UI;

public partial class Shell
{
    MobileCard MobileItem(MobileCatalog cache,Card card,bool? favorite=null,IEnumerable<Tag>? labels=null)
    {
        int id=card.Id;
        var entry=Store.Find(id);
        bool local=entry?.File!=null;
        if(!LocalBooks.Independent(id)&&(MediaAddress.ValidPath(card.Thumbnail)||cache.Card(id)==null))cache.Keep(card);
        string artist=labels==null?"":string.Join(" · ",labels.Where(t=>t.Type=="artist").Select(t=>t.Name));
        if(artist=="")artist=Desk.Books.Items.GetValueOrDefault(id)?.Tag("artist")??"";
        return new(id,card.Title,card.JapaneseTitle,card.NumPages,card.NumFavorites,
            LanguageFor(card,labels),local,LocalBooks.Independent(id),entry?.Saved>0,
            favorite??Desk.HasFavorite(id),Desk.InQueue(id),Desk.IsSelected(id),entry?.Page??0,artist,
            local||MediaAddress.ValidPath(card.Thumbnail)||MediaAddress.ValidPath(entry?.Card.Thumbnail),Desk.Books.Fresh.Contains(id));
    }
    Card MobileKnown(MobileCatalog catalog,int id)
    {
        if((LocalBooks.ValidSiteId(id)||LocalBooks.Independent(id)) && (catalog.Card(id)??Store.Find(id)?.Card) is {} card)return card;
        throw new UserError("请刷新页面后重新选择作品。",ErrorKind.Missing);
    }
    object MobileCounts()=>new
    {
        favorites=Desk.FavoriteCount,selected=Desk.SelectedCount,queue=Desk.PendingCount,local=Desk.FileCount,
        later=Desk.Books.ReaderState.Later.Count,history=Desk.Books.Visits.Count(v=>v.Page>0),
        following=Track.Artists.Count,unread=Track.Artists.Values.Sum(a=>a.Unread.Length),
        bookmarks=Pref.Bookmarks.Count,missing=missingTotal,visits=Desk.Books.Visits.Count
    };
    object MobileState(MobileCatalog catalog)
    {
        var db=Desk.Books;
        var resume=Pref.ResumeShelf?db.Visits.Where(v=>v.Page>0 && (v.Total<=0||v.Page<v.Total) && db.Items.ContainsKey(v.Id))
            .Take(6).Select(v=>MobileItem(catalog,Desk.CardFor(v.Id))).ToArray():[];
        return new
        {
            version="5.8.0",demo=IsPreview,connected=Api.Authorized,remembered=catalog.TrustedId!=null,catalog.TrustedUntil,catalog.Permanent,
            Pref.Offline,counts=MobileCounts(),resume,showResume=Pref.ResumeShelf,
            recent=Store.Recent().ToArray(),Pref.AutoLoad,Pref.Preload,Pref.PreloadPages,Pref.RightToLeft,Pref.FitWidth,Pref.ListView,
            mode=(int)Pref.Mode,Desk.Syncing,Desk.Paused,Desk.QueueBusy,Desk.PageOnly,Desk.CannotDownload,
            network=(int)Pref.DisabledNetwork,Desk.DownloadHint,groups=db.Groups.Keys.Order().ToArray()
        };
    }
    object MobileTag(MobileCatalog cache,Tag tag)
    {
        cache.Keep(tag);
        return new{tag.Id,tag.Name,tag.Type,tag.Category,tag.Count,following=tag.Type=="artist"&&Track.Artists.ContainsKey(tag.Id)};
    }
    async Task<object> MobileList(MobileCatalog cache,MobileRequest r,CancellationToken ct)
    {
        if(r.View=="official")
        {
            var result=await Desk.MobileOfficial(r,ct);
            return new {items=result.Result.Select(c=>MobileItem(cache,c,true)).ToArray(),pages=result.NumPages,
                result.Total,page=r.Page,notice="官网收藏",live=true};
        }
        var route=r.View switch
        {
            "latest"=>new Route(Area.Latest,Page:r.Page),
            "hot"=>new(Area.Hot),
            "search" when r.Query.Trim().Length!=0=>new(Area.Search,r.Query.Trim(),Page:r.Page,Sort:r.Order),
            "tag" when r.Id>0=>new(Area.Tag,Id:r.Id,Page:r.Page,Sort:r.Order),
            "related"=>new(Area.Related,Id:r.SiteId()),
            _=>null
        };
        if(route==null)
        {
            var found=await Desk.MobileFilter(r,ct);
            ct.ThrowIfCancellationRequested();
            const int size=36;
            int page=Math.Min(r.Page,Math.Max(1,(found.Length+size-1)/size));
            var slice=found.Skip((page-1)*size).Take(size).Where(Desk.Books.Items.ContainsKey).ToArray();
            return new
            {
                items=slice.Select(n=>MobileItem(cache,Desk.CardFor(n))).ToArray(),pages=(found.Length+size-1)/size,
                total=found.Length,page,notice=r.View=="favorites"?MobileHost.SafeMessage(Desk.CollectionStatus):"",
                Desk.Syncing,Desk.Paused,groups=Desk.Books.Groups.Keys.Order().ToArray(),rules=Desk.Books.Rules.ToDictionary(),
                canRead=Desk.CanReadFavorites,check=Desk.MobileCheckStatus()
            };
        }
        var data=await Api.List(route,r.Refresh,ct);
        ct.ThrowIfCancellationRequested();
        if(r.View=="search"&&r.Page==1&&r.On)Store.Remember(route.Query);
        var artist=r.View=="tag"?cache.Artist(r.Id)??AuthorFor(route):null;
        return new {items=data.Value.Result.Select(c=>MobileItem(cache,c)).ToArray(),pages=data.Value.NumPages,
            data.Value.Total,page=r.Page,data.Notice,artist=artist==null?null:MobileTag(cache,artist)};
    }
    async Task<object> MobileBook(MobileCatalog cache,MobileRequest r,CancellationToken ct)
    {
        int id=r.Id;
        var entry=Store.Find(id);
        bool local=LocalBooks.Independent(id)||r.Source=="local"||
            (entry?.File!=null&&(r.Source!="online"||Pref.Offline));
        Book book;string? notice;
        if(local)
        {
            if(entry?.File==null||!LocalBooks.IndexedFile(entry.File))throw new UserError("请在电脑重新打开本地文件。",ErrorKind.Missing);
            book=await Task.Run(()=>Artwork.Archives.Describe(entry.Card,entry.File,ct),ct);
            ct.ThrowIfCancellationRequested();
            book=book with {Tags=Desk.LocalTags(id)};
            notice="本机 "+Path.GetExtension(entry.File)[1..].ToUpperInvariant()+"  "+Desk.FileStatus(id);
        }
        else
        {
            using var use=NetworkScope.Enter(r.Op=="read"?Feature.Reader:Feature.Detail);
            var result=await Api.Details(r.SiteId(),r.Refresh,ct);
            ct.ThrowIfCancellationRequested();
            book=result.Value;notice=result.Notice;
        }
        cache.Keep(book,local,r.Op=="read");
        if(r.Op!="preview")Desk.ObserveBook(book,local,r.Op=="detail");
        var item=MobileItem(cache,book.Summary,book.IsFavorited,book.Tags);
        var marks=Pref.Bookmarks.Where(b=>b.Route.Area==Area.Reader&&b.Route.Id==id).Select(b=>b.Route.Page).Distinct().Order().ToArray();
        return new
        {
            item,notice,local,book.UploadDate,pretty=book.Title.Pretty,
            match=Desk.MatchedBook(id),tags=book.Tags.Select(t=>MobileTag(cache,t)).ToArray(),
            related=(book.Related??[]).Where(c=>c is {Blacklisted:false}&&LocalBooks.ValidSiteId(c.Id)).Take(24).Select(c=>MobileItem(cache,c)).ToArray(),
            marks,groups=Desk.Books.Groups.Where(g=>g.Value.Contains(id)).Select(g=>g.Key).ToArray(),
            wide=book.Pages.Where(p=>p.Width>p.Height&&p.Height>0).Select(p=>p.Number).ToArray(),
            ratios=r.Op=="read"?book.Pages.Select(p=>p.Width>0&&p.Height>0?
                Math.Round((double)p.Height/p.Width,4):0).ToArray():null,
            bookmarked=Pref.Bookmarks.Any(b=>b.Route.Area==Area.Detail&&b.Route.Id==id)
        };
    }
    object MobileBookmark(MobileCatalog catalog,MobileRequest r)
    {
        var route=r.View switch
        {
            "read"=>new Route(Area.Reader,Id:r.Id,Page:r.Page,LocalCopy:r.Source=="local"),
            "detail"=>new(Area.Detail,Id:r.Id,LocalCopy:r.Source=="local"),
            "search" when r.Query.Trim()!=""=>new(Area.Search,r.Query,Page:r.Page,Sort:r.Order),
            "tag" when r.Id>0=>new(Area.Tag,Id:r.Id,Page:r.Page,Sort:r.Order,Caption:r.Name),
            "latest"=>new(Area.Latest,Page:r.Page),
            _=>throw new UserError("当前页面不能收藏为书签。")
        };
        var mark=Pref.Bookmarks.FirstOrDefault(b=>b.Route.Area==route.Area&&b.Route.Id==route.Id&&
            b.Route.Query==route.Query&&b.Route.Page==route.Page&&(route.Area is Area.Reader or Area.Detail||b.Route.Sort==route.Sort));
        if(r.On&&mark==null)
        {
            if(Pref.Bookmarks.Count>=200)throw new UserError("书签已满，请先移除部分书签。");
            var title=route.Title;
            if(route.Area is Area.Reader or Area.Detail)
            {
                var card=MobileKnown(catalog,r.Id);
                if(route.Area==Area.Reader && r.Page>card.NumPages)throw new UserError("页码超出范围。");
                title=card.Title;
            }
            if(route.Area==Area.Search)title=r.Query;
            Pref.Bookmarks.Insert(0,new(route,title));
        }
        else if(!r.On&&mark!=null)Pref.Bookmarks.Remove(mark);
        Store.SaveSettings();return new {ok=true};
    }
    internal async Task<object> MobileAction(MobileCatalog catalog,MobileRequest r,CancellationToken ct)
    {
        Dispatcher.VerifyAccess();
        ct.ThrowIfCancellationRequested();
        if(disposed||closing.IsCancellationRequested)throw new OperationCanceledException();
        switch(r.Op)
        {
            case "state":return MobileState(catalog);
            case "deviceBook":return await MobileDeviceBook(catalog,r,ct);
            case "list":return await MobileList(catalog,r,ct);
            case "labels":return new {items=await catalog.Labels(Api,r,Desk.LocalTags,ct)};
            case "detail":case "read":case "preview":return await MobileBook(catalog,r,ct);
            case "parse":
                var route=Route.FromInput(r.Query);
                return new {view=route.Area==Area.Reader?"read":route.Area.ToString().ToLowerInvariant(),route.Id,route.Page,route.Query};
            case "random":
                Api.Http.Rates.Network.Require(Feature.Detail);
                return new {id=await Api.Random(ct)};
            case "tags":
                var tags=await Api.TagDirectory(r.View,r.Page,r.Order,r.Refresh,ct);
                ct.ThrowIfCancellationRequested();
                return new {items=tags.Value.Result.Select(t=>MobileTag(catalog,t)).ToArray(),pages=tags.Value.NumPages,tags.Value.Total,tags.Notice};
            case "comments":
                var comments=await Api.Comments(r.SiteId(),r.Page,ct);
                return new {items=comments.Value.Result.Take(100).Select(c=>new {name=c.Poster?.Username??"访客",c.PostDate,c.Body}).ToArray(),
                    pages=comments.Value.NumPages,comments.Value.Total,comments.Notice};
            case "shelfSync":
                var scope = Api.Scope;
                if (catalog.SyncProfile==null) {
                    var owner = !Api.Authorized || IsPreview ? "guest" : $"account-{(await Api.TestKey(Api.Key!,ct)).Id}";
                    catalog.SyncProfile=owner;
                    catalog.SyncScope=scope;
                }
                ct.ThrowIfCancellationRequested();
                if (catalog.SyncScope!=Api.Scope || catalog.SyncProfile!=r.Profile)
                    throw new UserError("两端书库账号不一致，请切换账号后重新配对。");
                return Desk.SyncShelf(r.Items);
            case "progress":
                if(catalog.Book(r.Id,r.Source=="local") is not {} book||r.Page>book.NumPages)
                    throw new UserError("阅读页已过期，请重新打开作品。");
                var previous=Desk.Books.Visits.FirstOrDefault(v=>v.Id==r.Id);
                int current=previous?.Page??0;
                int far=RustCore.Progress(current,previous?.Total==book.NumPages?previous.Furthest:0,
                    r.BasePage??current,r.Page,book.NumPages);
                if(far==0)return new {ok=false,conflict=true,page=current};
                Store.Visit(book.Summary,r.Page);ShelfChanged();return new {ok=true,page=r.Page,furthest=far};
            case "later":
                Store.Mark(MobileKnown(catalog,r.Id),r.On);ShelfChanged();return new {ok=true};
            case "favorite":
                if(!r.On)r.Confirmed();
                if(CheckingFavorite(r.Id))throw new UserError("电脑正在检查这本的收藏状态。");
                var known=MobileKnown(catalog,r.SiteId());
                var result=await Desk.ChangeFavorite(r.Id,r.On,fromReader:true,verifyExisting:r.On&&r.View=="series",
                    fromMobileExplore:r.View=="explore",card:known);
                if(result==null)throw new UserError("官网没有确认本次收藏。");
                return new {favorite=result.Favorited,likes=result.NumFavorites,liked=Desk.Liked(r.Id),counts=MobileCounts()};
            case "bookmarks":
                return new {items=Pref.Bookmarks.Select((m,i)=>new {index=i,m.Name,m.Filter,m.Route.Query,m.Route.Id,m.Route.Page,
                    m.Route.Caption,m.Route.Sort,m.Route.LocalCopy,view=m.Route.Area.ToString().ToLowerInvariant()}).ToArray()};
            case "bookmark":return MobileBookmark(catalog,r);
            case "removeBookmark":
                if(Pref.Bookmarks.ElementAtOrDefault(r.Index) is not {} prior||prior.Route.Id!=r.Id||
                    prior.Route.Page!=r.Page||prior.Name!=(r.Text==""?r.Name:r.Text))throw new UserError("书签已更新，请刷新。");
                Pref.Bookmarks.RemoveAt(r.Index);Store.SaveSettings();return new {ok=true};
            case "settings":case "setting":return await MobileSettings(r,ct);
            case "following":case "follow":case "readArtist":case "check":case "completion":case "series":case "seriesEdit":
                return await MobileTracking(catalog,r,ct);
            case "explore":case "feedback":case "taste":case "exploreHistory":case "exclusions":
                return Desk.MobileExplore(r,c=>MobileItem(catalog,c));
            case "queue":case "transfer":case "diagnostics":case "downloadLog":case "naming":case "rename":
                return Desk.MobileQueue(r,c=>MobileItem(catalog,c));
            default:
                return await Desk.MobileLibrary(r,n=>MobileKnown(catalog,n),ct);
        }
    }
}
