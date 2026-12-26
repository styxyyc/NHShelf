using NativeShelf.Bookshelf;
using NativeShelf.Core;
using NativeShelf.UI;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Windows.Controls;
using System.Windows.Threading;

namespace NativeChecks;

internal static partial class Program
{
    static async Task NetworkScenarios()
    {
        var requests=0;
        using var http=new Transport(new Wire((r,_)=>{
            Interlocked.Increment(ref requests);
            return Task.FromResult(Reply(HttpStatusCode.OK,"{}"));
        }));
        var ct=CancellationToken.None;
        var api=new NativeShelf.Core.Catalog(http,new Memory());api.UseKey("preview-only");
        async Task Refuse(Feature feature,Func<Task> action)
        {
            int before=requests;
            http.Rates.Network.Disabled=feature;
            await Expect(action,ErrorKind.Offline,feature+" disabled at the transport");
            Check(requests==before,feature+" emits no request");
        }
        await Refuse(Feature.Account,()=>api.TestKey("preview-only",ct));
        await Refuse(Feature.Favorite,()=>api.Favorite(777001,null,ct));
        await Refuse(Feature.Favorite,()=>api.Favorite(777001,true,ct));
        await Refuse(Feature.Favorite,()=>api.Favorite(777001,false,ct));
        await Refuse(Feature.Search,()=>api.List(new(Area.Search,"sky"),false,ct));
        await Refuse(Feature.LiveFavorites,()=>api.List(new(Area.Favorites),false,ct));
        await Refuse(Feature.Browse,()=>api.List(new(Area.Latest),false,ct));
        await Refuse(Feature.Detail,()=>api.Details(777001,false,ct));
        await Refuse(Feature.Hot,()=>api.List(new(Area.Hot),false,ct));
        await Refuse(Feature.Categories,()=>api.List(new(Area.Tag,Id:123),false,ct));
        await Refuse(Feature.Categories,()=>api.TagDirectory("artist",1,"name",false,ct));
        await Refuse(Feature.Metadata,()=>api.Tags([123],ct));
        await Refuse(Feature.Random,()=>api.Random(ct));
        await Refuse(Feature.Related,()=>api.List(new(Area.Related,Id:777001),false,ct));
        await Refuse(Feature.Warmup,()=>api.PreviewPaths(777001,true,ct));
        await Refuse(Feature.Comments,()=>api.Comments(777001,1,ct));
        await Refuse(Feature.Package,()=>api.Download(777001,ct));
        await Refuse(Feature.Download,()=>api.Download(777001,ct));
        await Refuse(Feature.Pictures,()=>http.Media(new("https://t1.nhentai.net/galleries/777001/thumb.png"),ct));
        await Refuse(Feature.Series,()=>new TrackingClient(http).Source(777001,ct));
        await Refuse(Feature.Hover,()=>api.PreviewPaths(777001,false,ct));
        await Refuse(Feature.Pictures,()=>api.PreviewPaths(777001,true,ct));
        using(NetworkScope.Enter(Feature.Reader))
            await Refuse(Feature.Reader,()=>api.Details(777001,false,ct));
        using(NetworkScope.Enter(Feature.Authors))
            await Refuse(Feature.Authors,()=>new TrackingClient(http).CheckArtist(ArtistWatch.Create(new(6,"artist","山海"),DateTimeOffset.UtcNow),ct));
        foreach(var flag in new[]{Feature.Metadata,Feature.Explore,Feature.Cache,Feature.Sync,Feature.Pages})
        {
            using var use=NetworkScope.Enter(flag);
            await Refuse(flag,()=>http.Api("galleries/777001",null,ct));
        }
        http.Rates.Network.Disabled=Feature.Search;
        using(NetworkScope.Enter(Feature.Series))
            await http.Api("search?query=sky",null,ct);
        Check(requests==1 && NetworkScope.Purpose(Feature.None)==Feature.None,"a series query does not depend on the manual search switch or leak its purpose");
        await DetailOptions();
        await ParallelTracking();
        await DownloadPolicy();
        await StableLivePage();
    }

    static async Task DetailOptions()
    {
        var wire=new ReviewWire(new ReviewSource{DelayMs=1});
        using var transport=new Transport(wire);
        var api=new NativeShelf.Core.Catalog(transport,new Memory());
        api.UseKey("preview-only");
        foreach(var (disabled,suffix) in new[]{
            (Feature.Related|Feature.Favorite,""),
            (Feature.Related,"?include=favorite"),
            (Feature.Favorite,"?include=related"),
            (Feature.None,"?include=related,favorite")})
        {
            transport.Rates.Network.Disabled=disabled|Feature.Browse;
            var book=await api.Details(820008,true,default);
            Check(book.Value.Id==820008&&wire.Calls.Last().EndsWith("galleries/820008"+suffix),
                "detail with latest disabled requests only the allowed includes "+disabled);
        }
        var first=await api.Details(820014,true,default);
        var before=wire.Calls.Count;
        transport.Rates.Network.Disabled=Feature.Detail|Feature.Favorite|Feature.Related;
        var old=await api.Details(820014,false,default);
        Check(old.Value.Id==first.Value.Id&&old.Notice!=null&&wire.Calls.Count==before,
            "disabling optional details retains previously cached books without a wire read");
        using(NetworkScope.Enter(Feature.Reader))await api.Details(820019,true,default);
        Check(wire.Calls.Count==before+1&&wire.Calls.Last().EndsWith("/820019"),
            "online reader can fetch a bare page manifest independently of the details panel");
    }

    static async Task ParallelTracking()
    {
        string root=Fresh();
        var mock=new ReviewSource{DelayMs=5,Favorites=[820003]};
        var wire=new FollowWire(mock){WaitSearch=new(TaskCreationOptions.RunContinuationsAsynchronously),WaitArtist=new(TaskCreationOptions.RunContinuationsAsynchronously)};
        var desk=new Shelf(root,wire,true);
        var state=desk.Books.Tracking;
        var shell=Offscreen(new Session(desk,wire,true),new(Area.Collection));
        try
        {
            shell.Show();await shell.Ready;desk.Synchronize();
            await Until(()=>!desk.Syncing&&desk.FavoriteCount==1);
            state.Artists[6]=ArtistWatch.Create(mock.Detail(820003).Tags.Single(t=>t.Id==6),DateTimeOffset.UtcNow);
            shell.CheckUpdates(Area.Following);
            shell.CheckUpdates(Area.Completion);
            await Until(()=>wire.Artists==1&&wire.Searches==1);
            var pending=shell.TrackingJob;
            Check(!pending.IsCompleted&&!wire.Authenticated,"author and series requests overlap anonymously");
            await desk.ChangeFavorite(820027,true,fromReader:true);
            Check(desk.HasFavorite(820027)&&wire.Posts==1&&shell.Checking&&!pending.IsCompleted,
                "a foreground favorite finishes while two catalogue requests are held");
            shell.PauseTracking(Area.Following);
            await Until(()=>state.PausedAuthors>DateTimeOffset.UtcNow);
            Check(state.PausedSeries==default&&!pending.IsCompleted,"author pause leaves series request in progress");
            wire.WaitSearch.SetResult();
            await pending.WaitAsync(TimeSpan.FromSeconds(8));
            Check(state.Artists[6].Checked==default && state.Reports.ContainsKey(820003) &&
                !shell.Checking && desk.HasFavorite(820027),"series report commits without an author checkpoint or favorite rollback");
            wire.WaitArtist.SetResult();shell.CheckUpdates(Area.Following);
            await shell.TrackingJob;
            Check(state.Artists[6].Checked!=default && wire.Artists==2 && wire.Searches==1,"author resume leaves an already checked series untouched");
        }
        finally
        {
            wire.WaitArtist.TrySetResult();wire.WaitSearch.TrySetResult();shell.Close();
            await Task.Delay(100);Directory.Delete(root,true);
        }
    }

    static async Task DownloadPolicy()
    {
        string root=Fresh();
        var mock=new ReviewSource{DelayMs=1};
        var wire=new ReviewWire(mock){RefuseGrant=true};
        var desk=new Shelf(root,wire,true);
        var db=desk.Books;db.Covers=false;
        const int id=820025;
        db.Queue=[id];db.Items[id]=Example(id,"山海日记 第1卷","远山");
        var shell=Offscreen(new Session(desk,wire,true),new(Area.Settings));
        async Task Options()
        {
            if(shell.CurrentRoute.Area!=Area.Settings)await OpenRoute(shell,Area.Settings);
            Click(Command(shell.Body,"跳到联网控制"));
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        }
        void Switch(Feature f)=>Click(Command(shell.Body,NetworkScope.Label(f)+" · "));
        async Task Start()
        {
            await OpenRoute(shell,Area.Queue);Click(Command(desk,"开始下载"));
            await Until(()=>!desk.QueueBusy,30000);
        }
        try
        {
            shell.Show();await shell.Ready;await Options();
            await Snapshot(shell,"network-wide");
            Switch(Feature.Metadata);Switch(Feature.Pages);
            await Start();
            Check(wire.Calls.Count==1&&wire.Calls.Single().EndsWith("/download?format=cbz")&&db.Queue.Contains(id)&&db.Errors.ContainsKey(id),
                "disabled page fallback sends only one failed grant, no manifest or image");
            await Options();Switch(Feature.Package);wire.Calls.Clear();
            await Start();
            Check(wire.Calls.IsEmpty && db.Queue.Contains(id) && db.Grants.Count==1,
                "no download protocol enabled preserves queue and grant count");
            await Options();Switch(Feature.Pages);wire.Calls.Clear();
            await Start();
            var file=db.History.FirstOrDefault(h=>h.Id==id);
            Check(wire.Calls.All(x=>!x.StartsWith("POST")&&!x.Contains("download?"))&&wire.Calls.Count(x=>x.EndsWith(".png"))==mock.Detail(id).NumPages &&
                file?.Mode=="逐页续传" && File.Exists(file.Filename) && !db.Queue.Contains(id),
                "page-only mode builds a verified local archive without requesting a package");
            await Options();Switch(Feature.Download);Switch(Feature.Pictures);Switch(Feature.Reader);wire.Calls.Clear();
            shell.Go(new(Area.Reader,Id:id,LocalCopy:true));await shell.Ready;
            await Until(()=>Children<System.Windows.Controls.Image>(shell.Body).Any(i=>i.Source!=null));
            Check(wire.Calls.IsEmpty,"local archive stays readable with download, preview images and online reading disabled");
        }
        finally{shell.Close();await Task.Delay(160);Directory.Delete(root,true);}
    }

    static async Task StableLivePage()
    {
        string root=Fresh();
        var wire=new ReviewWire(new ReviewSource{Favorites=Enumerable.Range(820001,48).ToHashSet(),DelayMs=2});
        var desk=new Shelf(root,wire,true);
        var shell=Offscreen(new Session(desk,wire,true),new(Area.Favorites,Sort:"favorited"));
        try
        {
            shell.Show();await shell.Ready;
            await Until(()=>!desk.Syncing&&desk.CurrentTiles?.Active>0);
            var grid=Children<ScrollViewer>(desk).Single(v=>v.Content==desk.CurrentTiles);
            grid.ScrollToVerticalOffset(550);
            await Until(()=>grid.VerticalOffset>520);
            var search=Children<TextBox>(desk).Single(t=>t.IsVisible&&t.MaxLength==512);
            search.Text="820";
            await Until(()=>grid.IsHitTestVisible&&grid.VerticalOffset==0);
            var visible=desk.CurrentTiles;
            int reads=wire.Calls.Count(x=>x.Contains("/favorites?"));
            var response=wire.PostFavorite=new(TaskCreationOptions.RunContinuationsAsynchronously);
            var write=desk.ChangeFavorite(820099,true,fromReader:true);
            try
            {
                await Until(()=>wire.Calls.Any(x=>x.StartsWith("POST ")&&x.EndsWith("/820099/favorite")));
                // A new scroll request after the edit, before the debounced
                // query completes, must win over the older filter reset.
                search.Text="8200";
                grid.ScrollToVerticalOffset(550);
                await Until(()=>grid.IsHitTestVisible);
                Check(grid.VerticalOffset==550,"filter completion respects a newer viewport request");
            }
            finally{response.TrySetResult();}
            await write;
            await Until(()=>desk.ShownIds.Contains(820099)&&grid.IsHitTestVisible);
            Check(grid.VerticalOffset==550,"late favorite result preserves the settled viewport");
            Check(search.Text=="8200","late favorite result keeps the filter draft");
            Check(desk.CurrentTiles==visible,"late favorite result keeps the live list instance");
            Check(wire.Calls.Count(x=>x.Contains("/favorites?"))==reads,"late favorite result does not fetch new pages");
            await OpenRoute(shell,Area.Detail,820099);
            await OpenRoute(shell,Area.Favorites);
            await Until(()=>!desk.Syncing);
            Check(wire.Calls.Count(x=>x.Contains("/favorites?"))>reads,"reopening the live list obtains new data");
        }
        finally{shell.Close();await Task.Delay(120);Directory.Delete(root,true);}
    }
}
