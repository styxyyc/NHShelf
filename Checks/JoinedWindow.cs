using NativeShelf.Core;
using NativeShelf.Bookshelf;
using NativeShelf.UI;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Collections.Concurrent;
using System.IO.Compression;

namespace NativeChecks;

internal static partial class Program
{
    sealed class ReviewWire(ReviewSource review) : DelegatingHandler(review)
    {
        public TaskCompletionSource? NextSync, Download, PostFavorite;
        public bool RefuseGrant;
        public Func<string,HttpResponseMessage?>? OverrideFavorites;
        public ConcurrentQueue<string> Calls = [];
        public ConcurrentQueue<string> WithKey=[];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken token)
        {
            string path = req.RequestUri!.PathAndQuery;
            Calls.Enqueue(req.Method + " " + path);
            if(req.Headers.Authorization!=null)WithKey.Enqueue(path);
            if(path.Contains("/favorites?") && OverrideFavorites?.Invoke(path) is {} reply)return reply;
            if (NextSync != null && path.Contains("favorites?sort=favorited&page=2"))
                await NextSync.Task.WaitAsync(token);
            if (PostFavorite != null && req.Method == HttpMethod.Post && path.EndsWith("/favorite"))
                await PostFavorite.Task.WaitAsync(token);
            if (RefuseGrant && path.Contains("/download?format=cbz")) return new(System.Net.HttpStatusCode.ServiceUnavailable);
            if (Download != null && path.Contains("/download?format=cbz"))
                await Download.Task.WaitAsync(token);
            return await base.SendAsync(req, token);
        }
    }
    static Shell Offscreen(Session session, Route? route = null,Action<string>? copyText=null,string[]? files=null) => new(session, route,copyText,files)
    {
        WindowStartupLocation = WindowStartupLocation.Manual, Left = -12000, Top = -12000,
        ShowInTaskbar = false, ShowActivated = false, Width = 1336, Height = 852
    };
    static IEnumerable<Button> Buttons(FrameworkElement host, string start)
    {
        host.UpdateLayout();
        return Children<Button>(host).Where(b => b.IsVisible &&
            ((b.ToolTip as string)?.StartsWith(start) == true || (b.Content as string)?.StartsWith(start) == true
            || Children<TextBlock>(b).Any(t=>t.Text.StartsWith(start))));
    }
    static Button Command(FrameworkElement host, string start) =>
        Buttons(host, start).FirstOrDefault(b => b.IsEnabled) ??
        throw new Exception($"No active command {start}. Visible " + string.Join("|",
            Children<Button>(host).Where(b => b.IsVisible).Take(24).Select(b => b.ToolTip as string ??
                b.Content as string ?? Children<TextBlock>(b).FirstOrDefault()?.Text)));
    static async Task OpenRoute(Shell shell, Area area, int id=0)
    {
        shell.Go(new(area,Id:id)); await shell.Ready;
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        shell.UpdateLayout();
        if (shell.CurrentRoute.Area != area) throw new Exception("Failed to navigate to "+area);
    }
    static async Task SharedArtwork(string root, Pictures pictures, ReviewWire wire, ReviewSource mock)
    {
        using var http = new HttpClient(wire,false);
        var engine = new Engine(http, _=>{}, ()=>default, _=>{}) { Gap=0, SharedArtwork=pictures };
        Directory.CreateDirectory(Path.Combine(root,"thumbs"));
        const string existing="galleries/821034/thumb.png";
        var old=Pictures.LegacyThumb(root,existing);
        var art=ReviewArt.Draw(821034,0,true);
        File.WriteAllBytes(old,art);
        var stamp=File.GetLastWriteTimeUtc(old);
        int before=mock.Requests;
        var bitmap=await pictures.Get(existing,true,320,default);
        Check(bitmap.PixelWidth>0 && mock.Requests==before && !File.Exists(pictures.FileFor(existing)),
            "native tiles reuse 4.5 thumbs with no duplicate file or request");
        Check(File.GetLastWriteTimeUtc(old)==stamp&&File.ReadAllBytes(old).SequenceEqual(art),"legacy cache timestamp and bytes left unchanged");
        const string downloaded="galleries/821035/cover.png";
        await pictures.Get(downloaded,true,560,default);
        before=mock.Requests;
        var legacy=await engine.Picture(root,downloaded,360,default,true);
        Check(legacy!=null && mock.Requests==before && Engine.CachePath(root,downloaded)==pictures.FileFor(downloaded),
            "4.5 edition and preview worker can use the native disk cache offline");
        const string shared="galleries/821056/1t.png";
        await Task.WhenAll(pictures.Get(shared,true,220,default),engine.Picture(root,shared,360,default,false));
        Check(wire.Calls.Count(u=>u.EndsWith(shared))==1,"concurrent native and manager preview use one media request");
        const string corrupt="galleries/821064/2t.png";
        var stale=Pictures.LegacyThumb(root,corrupt);
        File.WriteAllBytes(stale,[1,2,3]);
        var repaired=await pictures.Get(corrupt,true,220,default);
        Check(repaired.PixelWidth>0 && File.Exists(pictures.FileFor(corrupt)) && File.ReadAllBytes(stale).Length==3,
            "invalid legacy thumbnail falls back without modifying the old file");
    }
    static async Task Integrated()
    {
        string root = Fresh();
        var review = new ReviewSource { Favorites = Enumerable.Range(820001, 52).ToHashSet() };
        var wire = new ReviewWire(review);
        var desk = new Shelf(root, wire, true);
        var db = desk.Books;
        var shell = Offscreen(new Session(desk, wire, true));
        TextBox Search() => Children<TextBox>(desk).Single(b => b.IsVisible && b.MaxLength == 512);
        async Task Load(Area section) => await OpenRoute(shell, section);
        try
        {
            await SharedArtwork(root,shell.Artwork,wire,review);
            shell.Show(); await shell.Ready;
            Check(shell.CurrentRoute.Area == Area.Latest && shell.displayed.Length>0, "integrated entry on native catalog");
            wire.NextSync = new(TaskCreationOptions.RunContinuationsAsynchronously);
            await Load(Area.Collection);
            Check(desk.ViewId==1 && desk.CurrentTiles != null && desk.Syncing, "native collection automatically reads the official endpoint");
            await Until(()=>db.CursorState?.Next==2 || !desk.Busy);
            Check(desk.Busy && desk.Syncing && db.CursorState?.Ids.Count==24 && db.Favorites.Count==0, "sync renders first page before committing a full snapshot");
            await Until(()=>desk.MatchCount==24);
            Check(desk.FavoriteCount==24 && desk.ShownIds[0]==820001, "live progress and native cards use the same order");
            await Load(Area.Latest);
            Check(desk.Syncing && desk.CurrentTiles == null, "navigation detaches cards while sync continues");
            await Load(Area.Collection);
            Click(Command(desk, "暂停更新"));
            await Until(()=>!desk.Busy);
            Check(desk.Paused && db.CursorState?.Next==2 && db.Favorites.Count==0 && desk.FavoriteCount==24,
                "pause stores only a complete cursor page, original favorites unchanged");
            Check(Library.Load(root).CursorState?.Ids.Count==24, "cursor durable across database reopen");
            int beforeOffline=wire.Calls.Count(c=>c.Contains("/favorites?"));
            await Load(Area.Settings); Click(Command(shell.Body, "离线模式")); await Load(Area.Collection);
            Click(Command(desk, "继续更新"));
            Check(desk.Settings.Offline && !desk.Busy && db.CursorState?.Next==2 && wire.Calls.Count(c=>c.Contains("/favorites?"))==beforeOffline,
                "offline resume preserves cursor without touching the wire");
            await Load(Area.Settings); Click(Command(shell.Body, "离线模式")); await Load(Area.Collection);
            wire.NextSync.TrySetResult();
            Click(Command(desk, "继续更新"));
            await Until(()=>!desk.Busy);
            Check(!desk.Paused && db.Favorites.SequenceEqual(review.Favorites) &&
                wire.Calls.Count(p=>p.Contains("favorites?sort=favorited&page=1"))==1,
                "resumed page two, all 52 favorites in server order");
            Check(desk.SelectedCount==0 && desk.PendingCount==0 && !File.Exists(Path.Combine(root,"favorites-key.dpapi")),
                "synchronization cannot select, enqueue, or persist demo credentials");
            await Until(()=>desk.ShownIds.Length==52 && desk.CurrentTiles!.Active>0);
            Check(desk.CurrentTiles!.Active<30, "native collection virtualized");
            await Task.Delay(650); await Snapshot(shell,"collection");
            Click(Command(desk,"列表视图"));
            await Until(()=>desk.CurrentTiles?.Columns==1);
            Check(desk.Settings.ListView && desk.ShownIds.Length==52, "list and grid preserve collection order");
            Click(Command(desk,"网格视图"));
            await Until(()=>desk.CurrentTiles?.Columns>1);
            Search().Text="820002"; Search().Text="820003";
            await Until(()=>desk.ShownIds.SequenceEqual(new[]{820003}));
            Check(desk.MatchCount==1, "debounced queries discard outdated results");
            Click(Command(desk,"全选本屏"));
            Check(db.Pick.SequenceEqual(new[]{820003}), "viewport selection restricted to matches");
            Search().Clear();
            await Until(()=>desk.MatchCount==52);
            db.ReaderState.Paged=true;
            desk.ShowPage(1);
            await Until(()=>desk.ShownIds.Length==12);
            Click(Command(desk,"全选本页"));
            Click(Command(desk,"下一页"));
            await Until(()=>desk.ShownIds.FirstOrDefault()==820013);
            Click(Command(desk,"全选本页"));
            Check(desk.SelectedCount==24 && db.Pick.Distinct().Count()==24, "cross-page selection, no duplicate picks");
            Click(Command(desk,"取消本页"));
            Check(db.Pick.Count==12 && db.Pick.All(id=>id<=820012), "page deselect leaves previous choices intact");
            Click(Command(desk,"上一页"));
            Click(Command(desk,"筛选"));
            Check(desk.InDrawer,"combination filter drawer is reachable from managed catalog");
            await Load(Area.Selected);
            Check(!desk.InDrawer && desk.ShownIds.Length==12, "close drawer and resume selected shelf");
            var action = Command(desk,"加入队列");
            Search().Text="820001";
            Check(!action.IsEnabled, "filtered enqueue blocked during pending search");
            await Until(()=>desk.MatchCount==1&&action.IsEnabled);
            Click(action); await shell.Ready;
            Check(shell.CurrentRoute.Area==Area.Queue && db.Queue.SequenceEqual(new[]{820001}) && db.Pick.Count==11 && !desk.Busy,
                "only filtered picks moved, start requires another action");
            await Load(Area.Selected);
            Search().Text="820002";
            await Until(()=>desk.ShownIds.SequenceEqual(new[]{820002}));
            Click(Command(desk,"加入队列")); await shell.Ready;
            await Until(()=>db.Queue.Count==2 && Buttons(desk,"置顶").Count()==2);
            Click(Command(desk,"置顶"));
            Check(db.Queue.SequenceEqual(new[]{820002,820001}), "priority applies to the clicked queue row");
            await Snapshot(shell,"queue");
            Click(Command(desk,"移出队列"));
            Check(db.Queue.SequenceEqual(new[]{820001}) && db.Pick.Count==10, "remove queue entry leaves remaining selection intact");
            wire.Download = new(TaskCreationOptions.RunContinuationsAsynchronously);
            Click(Command(desk,"开始下载"));
            await Until(()=>wire.Calls.Any(x=>x.Contains("/download?format=cbz"))||!desk.Busy);
            Check(desk.Busy && desk.InQueue(820001),"mock transfer started on native queue");
            Click(Command(desk,"暂停下载")); await Until(()=>!desk.Busy);
            Check(desk.PendingCount==1 && desk.FileCount==0 && db.History.Count==0, "no partial archive registered on pause");
            wire.Download.TrySetResult();
            Click(Command(desk,"开始下载"));
            await Load(Area.Latest);
            await Until(()=>!desk.Busy,60000);
            Check(desk.PendingCount==0 && desk.FileCount==1 && db.History.Count==1 && shell.CurrentRoute.Area==Area.Latest,
                "background queue completes without navigating away");
            using(var archive=ZipFile.OpenRead(db.History[0].Filename))
                Check(archive.Entries.Count==64 && db.History[0].Mode=="官网整包","simulated delivery creates complete CBZ and records transfer type");
            await Load(Area.DownloadLog);
            await Until(()=>desk.CurrentTiles?.Active==1);
            await Snapshot(shell,"download-log");
            int sent=review.Requests;
            Click(Command(desk,"本地阅读"));await shell.Ready;
            await Until(()=>shell.Reader is { Displayed:true });
            Check(shell.CurrentRoute.LocalCopy && shell.CurrentRoute.Id==820001 && review.Requests==sent,
                "opening a local CBZ from history makes no network requests");
            var reader=shell.Reader!;
            Check(reader.KeyPress(System.Windows.Input.Key.H) && !reader.ControlsShown,"reader controls can hide without maximizing the window");
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            reader.Turn(1);
            await Until(()=>reader.Displayed&&reader.Page==2);
            Check(Children<TextBlock>(shell.Body).Any(t=>t.IsVisible&&t.Text=="2  /  64"),"distraction-free reading keeps a page indicator");
            Check(reader.KeyPress(System.Windows.Input.Key.Escape)&&reader.ControlsShown,"Escape restores reading controls without losing the current page");
            await Load(Area.Latest);
            await Until(()=>shell.activeTiles?.HeaderHeight>0);
            Check(shell.activeTiles!.HeaderHeight>0,"recent unfinished work shown on homepage");
            int priorRequests=review.Requests;
            Click(Command(shell.Body,"继续阅读 · "));
            await shell.Ready;await Until(()=>shell.Reader is { Displayed: true });
            Check(shell.CurrentRoute.LocalCopy && shell.CurrentRoute.Id==820001 && priorRequests==review.Requests,
                "resume card prefers indexed local archive");
            desk.Visit(ReviewSource.Sample(820005), 9);
            desk.Visit(ReviewSource.Sample(820011), 23);
            await Load(Area.Latest);
            await Task.Delay(450); await Snapshot(shell,"continue");
            Check(shell.activeTiles!.HeaderHeight==104,
                "resume header preserves catalog cell measurements");
            Check(Children<Button>(shell.Body).Count(b=>b.IsVisible&&(b.ToolTip as string)?.StartsWith("继续阅读 · ")==true)==3,
                "up to three recently read books, excluding finished works");
            var viewer=Children<ScrollViewer>(shell.Body).Single(s=>s.Content is Tiles);
            viewer.ScrollToBottom();await Until(()=>shell.displayed.Length==48);
            viewer.ScrollToVerticalOffset(shell.activeTiles!.RowTop(32)+18);
            await Task.Delay(180);
            shell.ToggleBookmark();
            var capture = desk.Settings.Bookmarks.Single();
            Check(capture.Route.Page==2 && Math.Abs(capture.Offset-18-shell.activeTiles.RowTop(8)+shell.activeTiles.HeaderHeight)<1,
                "page two bookmark omits the page one reading strip");
            shell.ToggleBookmark();
            for (int i=0;i<2;i++) { viewer.ScrollToBottom(); await Task.Delay(280); }
            await Until(()=>shell.displayed[0].Id==820025);
            Check(shell.activeTiles.HeaderHeight==0,"rolling three-page catalog drops homepage at right boundary");
            viewer.ScrollToTop();await Until(()=>shell.displayed[0].Id==820001&&viewer.VerticalOffset>0);
            Check(shell.activeTiles.HeaderHeight>0,"reverse scroll restores first page with its reading strip");
            await Load(Area.Archive);
            Check(desk.ShownIds.SequenceEqual(new[]{820001}) && !desk.Eligible(820001), "archive index and duplicate-download guard agree");
            await Load(Area.History);
            Click(Command(shell.Body,"全部浏览记录"));await shell.Ready;
            Check(shell.CurrentRoute.Area==Area.VisitLog,"reading history exposes full browsing history through a native command");
            Check(desk.ShownIds.Contains(820001) && desk.Find(820001)?.Page>0, "reader progress is visible in shared history");
            db.ReaderState.Paged=false;
            review.Favorites.Remove(820001); review.Favorites.Remove(820002);
            review.Favorites.Add(820077);
            await Load(Area.Collection);
            if(!desk.Syncing)Click(Command(desk,"刷新官网收藏"));await Until(()=>!desk.Busy);
            Check(db.Favorites.SequenceEqual(review.Favorites) && db.Fresh.Contains(820077) && db.Retired.Contains(820001),
                "full reconciliation differentiates fresh and retired IDs");
            Check(File.Exists(db.History[0].Filename) && desk.FileCount==1 && desk.Find(820001)?.Page>0,
                "favorite removal preserves completed downloads and reading progress");
            await ExploreIntegration(shell,desk,wire,review);
            await Load(Area.Management);
            await Snapshot(shell,"management");
            Check(desk.ViewId==6,"management page remains accessible");
            ComboBox Themes()=>Children<ComboBox>(desk).Single(b=>b.IsVisible && b.Items.Contains("深色"));
            Themes().SelectedIndex=0;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Check(desk.IsDark && Elements.IsDark && shell.Layout.Background.ToString()=="#FF161922",
                "theme applies to both native surface and preferences");
            Check(shell.Icon == AppIcons.WindowFrame(true) && shell.BrandMark.Source == shell.Icon,
                "dark appearance updates the title bar and window icon together");
            await Load(Area.Collection);
            await Task.Delay(270); await Snapshot(shell,"collection-dark");
            await Load(Area.Latest);
            await Task.Delay(270); await Snapshot(shell,"catalog-dark");
            shell.Width=885; shell.Height=605;
            await Load(Area.Collection);
            await Task.Delay(200); await Snapshot(shell,"collection-compact");
            Check(shell.IsCompact && Command(shell,"页面书签").IsVisible,"narrow windows retain primary bookmark command");
            await Load(Area.Explore);
            await Task.Delay(200); await Snapshot(shell,"explore-compact");
            await Load(Area.Management);
            Themes().SelectedIndex=1;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Check(!desk.IsDark && !Elements.IsDark && shell.Layout.Background.ToString()=="#FFFFFFFF",
                "light and dark modes switch without restarting");
            Check(shell.Icon == AppIcons.WindowFrame(false) && shell.BrandMark.Source == shell.Icon,
                "switching back to light restores both default icons");
            shell.Width=1336;shell.Height=852;
            shell.Close();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            var saved=Library.Load(root);
            Check(saved.Favorites.SequenceEqual(db.Favorites) && saved.Pick.SequenceEqual(db.Pick) && saved.History.SequenceEqual(db.History),
                "close and reopen persist all managed lists");
            Check(saved.Explore.Seen.Count>0 && saved.Explore.Votes.Count>0 && saved.Visits.Any(v=>v.Id==820001),
                "discovery feedback and native reading progress survive restart");
        }
        catch
        {
            Console.WriteLine($"Last state {shell.CurrentRoute.Area}, status={desk.Status}, matches={desk.MatchCount}, queued={desk.PendingCount}");
            if(shell.IsVisible)await Snapshot(shell,"joined-error");
            throw;
        }
        finally
        {
            wire.Download?.TrySetResult(); wire.NextSync?.TrySetResult();
            if (shell.IsVisible) shell.Close();
            await Task.Delay(90); Directory.Delete(root,true);
        }
    }
    static async Task ExploreIntegration(Shell shell,Shelf desk,ReviewWire wire, ReviewSource review)
    {
        var db=desk.Books;
        var state=db.Explore;
        var picks=db.Pick.ToArray();
        async Task Ready()
        {
            await Until(()=>!desk.QueueLoading,30000);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            if(desk.Offered==0)throw new Exception("No candidate. "+string.Join("|",Children<TextBlock>(desk).Where(t=>t.IsVisible).Select(t=>t.Text).Take(25)));
        }
        await OpenRoute(shell,Area.Explore); await Ready();
        int first=desk.Offered;
        var today=state.Trails[Feed.Daily];
        Check(!today.Preliminary && today.List.All(o=>!state.Collected.Contains(o.Id)&&!picks.Contains(o.Id)),"daily excludes every saved or selected work");
        await Task.Delay(450);await Snapshot(shell,"explore");
        Click(Command(desk,"多推这类"));
        Check(desk.Offered==first && state.Votes[first].Value==1,"local preference does not move currently displayed recommendation");
        Click(Command(desk,"已喜欢"));
        Check(!state.Votes.ContainsKey(first) && desk.Offered==first,"undo does not move the active card");
        Click(Command(desk,"下一本"));
        int second=desk.Offered;
        Click(Command(desk,"不感兴趣"));
        int third=desk.Offered;
        Check(second!=first && third!=second && state.Hidden(second),"next and dislike have distinct semantics");
        Click(Command(desk,"上一本"));
        Check(desk.Offered==first,"previous skips dismissed candidates");
        Click(Command(desk,"在线阅读"));await shell.Ready;
        await Until(()=>shell.Reader is { Displayed:true });
        Check(shell.PreviewingQueue && shell.CurrentRoute.Id==first && shell.PageCount==2,
            "recommendation opens reusable native reading tab");
        Click(Command(shell,"返回队列"));await shell.Ready;await Ready();
        Check(desk.Offered==first && shell.CurrentRoute.Area==Area.Explore,"return from reader preserves original trail and position");
        Click(Command(desk,"按标签浏览"));await shell.Ready;
        Check(shell.PreviewingQueue && shell.PageCount==2 && shell.CurrentRoute.Area is Area.Tag or Area.Search,
            "tag browsing reuses queue preview without accumulating tabs");
        Click(Command(shell.Body,"返回队列"));await shell.Ready;await Ready();
        Check(desk.Offered==first && shell.CurrentRoute.Area==Area.Explore,"tag preview returns to original queue cursor");
        wire.PostFavorite=new(TaskCreationOptions.RunContinuationsAsynchronously);
        Click(Command(desk,"收藏到官网"));
        await Until(()=>wire.Calls.Any(x=>x.Contains("/"+first+"/favorite")&&x.StartsWith("POST ")));
        Click(Command(desk,"下一本"));
        int onReply=desk.Offered;
        wire.PostFavorite.TrySetResult();
        await Until(()=>!desk.EditingFavorites);await Ready();
        Check(first!=onReply && onReply==desk.Offered && review.Favorites.Contains(first) && db.Favorites.First()==first &&
            state.FavoriteLikes.ContainsKey(first) && !state.Votes.ContainsKey(onReply) && today.SavedHere.Contains(first),
            "late favorite response commits the original card and automatic vote only");
        Click(Command(desk,"上一本"));
        Check(desk.Offered==first && desk.CurrentIsFavorite,"saved card remains reviewable in this round");
        Click(Command(desk,"查看详情"));await shell.Ready;
        Answer(shell,"取消官网收藏","取消");Click(Find(shell.Body,"已收藏"));
        Check(review.Favorites.Contains(first) && state.FavoriteLikes.ContainsKey(first),"declined preview removal preserves automatic preference");
        Answer(shell,"取消官网收藏","确认移除");Click(Find(shell.Body,"已收藏"));
        await Until(()=>!desk.EditingFavorites && !review.Favorites.Contains(first));
        Check(!db.Favorites.Contains(first) && !state.Votes.ContainsKey(first) && !state.FavoriteLikes.ContainsKey(first) && desk.Find(first)?.Page>0,
            "confirmed preview removal clears the linked vote but keeps reading progress");
        Click(Command(shell.Body,"返回队列"));await shell.Ready;await Ready();
        Check(desk.Offered==first && !desk.CurrentIsFavorite,"preview removal returns to the same card");
        Click(Command(desk,"多推这类"));Click(Command(desk,"收藏到官网"));await Until(()=>!desk.EditingFavorites);
        Answer(shell,"取消官网收藏","确认移除");Click(Command(desk,"已收藏"));await Until(()=>!desk.EditingFavorites);
        Check(!review.Favorites.Contains(first) && state.Votes[first].Value==1 && !state.FavoriteLikes.ContainsKey(first),
            "manual vote survives a complete save and remove cycle through the discovery controls");
        Click(Command(desk,"已喜欢"));
        Click(Command(desk,"根据收藏"));await Ready();
        var personal=state.Trails[Feed.Favorites];
        Check(personal.List.All(o=>!today.List.Any(p=>p.Id==o.Id)),"switching modes avoids currently reserved daily recommendations");
        int saved=desk.Offered;
        desk.ExploreFrom(820003);await shell.Ready;await Ready();
        Check(state.Mode==Feed.Similar && state.Source==820003 && desk.Offered!=820003,
            "current reading derives candidates from selected seed, excluding itself");
        Click(Command(desk,"根据收藏"));await Ready();
        Check(desk.Offered==saved, "mode switches restore their own cursor");
        Click(Command(desk,"换一批"));await Ready();
        Check(desk.Offered!=saved && state.Previous[Feed.Favorites].List.Any(x=>x.Id==saved),"new round preserves previous queue for review");
        Click(Command(desk,"上一队列"));await Ready();
        Check(desk.Offered==saved && db.Pick.SequenceEqual(picks) && db.Queue.Count==0, "previous round is independent of the download queue");
    }
}
