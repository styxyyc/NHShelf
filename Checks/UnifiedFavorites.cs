using NativeShelf.Core;
using NativeShelf.Bookshelf;
using NativeShelf.UI;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Windows.Controls;
using System.Windows.Threading;

namespace NativeChecks;
internal static partial class Program
{
    static async Task UnifiedFavorites()
    {
        string root=Fresh();
        var site=new ReviewSource{Favorites=Enumerable.Range(820001,72).ToHashSet(),DelayMs=5};
        var wire=new ReviewWire(site);
        var desk=new Shelf(root,wire,true);
        var db=desk.Books;
        db.AutoCache=false;
        var shell=Offscreen(new Session(desk,wire,true),new(Area.Collection));
        int Requests()=>wire.Calls.Count(x=>x.Contains("/favorites?"));
        TextBox Search()=>Children<TextBox>(desk).Single(b=>b.IsVisible&&b.MaxLength==512);
        async Task Settle()
        {
            await Until(()=>!desk.Syncing&&!desk.QueryingFavorites);
            await Task.Delay(210);await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        }
        async Task Refresh()
        {
            Click(Command(desk,"刷新官网收藏"));await Settle();
        }
        try
        {
            shell.Show();await shell.Ready;await Settle();
            Check(db.Favorites.SequenceEqual(site.Favorites)&&desk.ShownIds.SequenceEqual(db.Favorites)&&Requests()==3,
                "first collection visit reads all three pages automatically in site order");
            Check(desk.CaptureSeries().Favorites.SequenceEqual(db.Favorites)&&desk.HasFavorite(820072),"completion and detail can see the last page immediately");
            Check(db.Item(820003).Tags.ContainsKey("language"),"resolved display languages accompany listing-only favorites");
            Check(!Buttons(desk,"全部同步").Any()&&Buttons(desk,"刷新官网收藏").Any()&&Buttons(desk,"筛选").Any()&&Buttons(desk,"全选本屏").Any(),
                "one collection surface has refresh, advanced filters and selection");
            await OpenRoute(shell,Area.History);
            await OpenRoute(shell,Area.Favorites);await Settle();
            Check(Requests()==3&&desk.ViewId==1&&desk.MatchCount==72,"legacy live route uses the same manager without redundant calls");
            await Refresh();
            Check(Requests()==4&&db.Favorites.Count==72,"unchanged collection needs just one fresh head request");
            site.Favorites=[820091,820092,..site.Favorites];
            await Refresh();
            Check(Requests()==5&&db.Favorites.SequenceEqual(site.Favorites)&&db.Fresh.SetEquals([820091,820092]),
                "a verified new prefix keeps the previously verified suffix without refetching it");
            db.Groups["本机分组"]=[820071];db.Pick=[820071];db.Queue=[820071];
            desk.Visit(ReviewSource.Sample(820071),3);
            site.Favorites.Remove(820071);
            await Refresh();
            Check(Requests()==9&&db.Retired.Contains(820071)&&!desk.HasFavorite(820071)&&db.Favorites.SequenceEqual(site.Favorites),
                "a changed total beyond page one triggers a validated full pass");
            Check(db.Groups["本机分组"].Contains(820071)&&desk.IsSelected(820071)&&desk.InQueue(820071)&&desk.Find(820071)?.Page==3,
                "remote removal preserves the local group, checked books, queue and progress");
            var known=db.Favorites.ToArray();
            Search().Text="820009";await Until(()=>desk.ShownIds.SequenceEqual([820009]));
            Check(Requests()==9,"typing in the collection is instant local filtering");
            Search().Text="language:chinese";
            Click(Command(desk,"在官网收藏中搜索"));await Settle();
            Check(Requests()==10&&desk.ShowingOfficialResults&&desk.ShownIds.Length>0&&desk.ShownIds.All(id=>db.Item(id).Tags["language"].Contains("chinese")),
                "explicit Enter/search uses the account endpoint and preserves official syntax");
            Check(db.Favorites.SequenceEqual(known)&&desk.FavoriteCount==known.Length,"a limited query cannot replace the full membership");
            await Snapshot(shell,"unified-collection");
            Search().Clear();await Settle();
            Check(!desk.ShowingOfficialResults&&desk.ShownIds.SequenceEqual(known),"clearing a server query restores browse order without another full pass");
            int baseline=Requests();
            wire.OverrideFavorites=_=>new(HttpStatusCode.Unauthorized);
            await Refresh();
            Check(Requests()==baseline+1&&db.Favorites.SequenceEqual(known)&&!desk.Paused&&!desk.Syncing,
                "401 shows prior rows without clearing membership or leaving a phantom cursor");
            await OpenRoute(shell,Area.History);await OpenRoute(shell,Area.Collection);await Settle();
            Check(Requests()==baseline+1&&desk.ShownIds.SequenceEqual(known),"quick re-entry after an account error does not repeat failed requests");
            HttpResponseMessage Page(string body)=>new(HttpStatusCode.OK){Content=new StringContent(body)};
            foreach(string malformed in new[]{
                """{"result":[],"num_pages":1}""",
                """{"result":[{"id":820001},{"id":820001}],"num_pages":1,"total":2}""",
                """{"result":[{"id":820002}],"num_pages":1,"total":73}""",
                """{"result":[{"id":0}],"num_pages":1,"total":1}""",
                """{"result":[{"id":820001,"tag_ids":"bad"}],"num_pages":1,"total":1}"""
            })
            {
                wire.OverrideFavorites=_=>Page(malformed);
                await Refresh();
                Check(!desk.Paused&&db.Favorites.SequenceEqual(known)&&desk.ShownIds.SequenceEqual(known),
                    "malformed or unconfirmed empty page cannot displace good rows");
            }
            wire.OverrideFavorites=null;
            site.Favorites.Remove(820055);
            wire.OverrideFavorites=path=>path.Contains("page=2")?new(HttpStatusCode.Unauthorized):null;
            await Refresh();
            Check(desk.Paused&&db.CursorState is {Live:true,Next:2}&&db.Favorites.SequenceEqual(known)&&desk.HasFavorite(820055),
                "page two failure preserves old memberships and a resumable cursor");
            wire.OverrideFavorites=null;baseline=Requests();
            Click(Command(desk,"继续更新"));await Settle();
            Check(!desk.Paused&&db.Favorites.SequenceEqual(site.Favorites)&&Requests()==baseline+2,
                "resume reads remaining pages only, then commits the verified order");
            db.ReaderState.Paged=true;
            shell.Go(new(Area.Favorites,Page:2,Sort:"favorited"));await shell.Ready;await Settle();
            Check(desk.ShownIds.SequenceEqual(site.Favorites.Skip(24).Take(12)),
                "legacy site page two jumps to book 25 in the twelve-book local paging view");
            db.ReaderState.Paged=false;
            shell.Go(new(Area.Favorites,Sort:"popular"));await shell.Ready;await Settle();
            Check(desk.ShownIds.SequenceEqual(site.Favorites.OrderByDescending(i=>ReviewSource.Sample(i).NumFavorites).Take(24))&&
                db.Favorites.SequenceEqual(site.Favorites),"site popularity ordering stays a view over the unmodified collection");
            shell.Go(new(Area.Favorites,"pages:>=1",Sort:"favorited"));await shell.Ready;await Settle();
            wire.NextSync=new(TaskCreationOptions.RunContinuationsAsynchronously);
            Click(Command(desk,"加载更多"));await Until(()=>desk.QueryingFavorites);
            await OpenRoute(shell,Area.History);await OpenRoute(shell,Area.Collection);
            wire.NextSync.TrySetResult();wire.NextSync=null;
            await Settle();
            Check(desk.ShowingOfficialResults&&!desk.QueryingFavorites&&desk.ShownIds.Length==24&&desk.FavoritePagesPending,
                "leaving during a pending search page cannot strand the next visit in a loading state");
            Click(Command(desk,"加载更多"));await Settle();
            Check(desk.ShownIds.Length==48&&desk.ShownIds.Distinct().Count()==48,"re-entered search can load exactly one more page");
            Search().Clear();await Settle();
            desk.Settings.Offline=true;desk.SaveSettings();baseline=Requests();
            await OpenRoute(shell,Area.History);await OpenRoute(shell,Area.Collection);await Settle();
            Check(Requests()==baseline&&desk.MatchCount==72&&desk.CollectionStatus.Contains("离线"),"offline has all stored rows and no new account reads");
            desk.Settings.Offline=false;desk.Settings.DisabledNetwork|=Feature.Sync;desk.SaveSettings();
            var saved=db.Favorites.ToArray();
            site.Favorites=[820099,..site.Favorites];
            await OpenRoute(shell,Area.History);await OpenRoute(shell,Area.Collection);await Settle();
            Check(desk.FavoritePagesPending&&desk.ShownIds.Length==24&&desk.ShownIds[0]==820099&&desk.CaptureSeries().Favorites.Contains(820099),
                "read-only live mode indexes positive evidence, never forces a background scan");
            Click(Command(desk,"加载更多"));await Settle();
            Check(desk.ShownIds.Length==48&&db.Favorites.SequenceEqual(saved),"loading more appends a page without replacing the saved baseline");
            Check(Library.Load(root).Favorites.SequenceEqual(saved),"account projection does not leak into persisted membership");
            Check(!wire.Calls.Any(x=>x.StartsWith("POST ")||x.StartsWith("DELETE ")),"no automatic account writes");
        }
        finally
        {
            wire.NextSync?.TrySetResult();
            if(shell.IsVisible)desk.ExitProgram();
            await Task.Delay(100);Directory.Delete(root,true);
        }
        await ColdCompletion();
    }
    static async Task ColdCompletion()
    {
        string root=Fresh();
        var site=new ReviewSource{DelayMs=12};var wire=new ReviewWire(site);
        var desk=new Shelf(root,wire,true);
        var shell=Offscreen(new Session(desk,wire,true),new(Area.Completion));
        try
        {
            shell.Show();await shell.Ready;await Until(()=>!desk.Syncing&&desk.FavoriteCount==site.Favorites.Count);
            Check(desk.CaptureSeries().Favorites.SequenceEqual(site.Favorites)&&wire.Calls.Count(c=>c.Contains("/favorites?"))==1,
                "opening series completion first builds a missing favorite index without a manual sync");
            await OpenRoute(shell,Area.Collection);
            Check(!desk.Syncing&&wire.Calls.Count(c=>c.Contains("/favorites?"))==1,
                "opening the collection immediately afterwards reuses that same index");
        }
        finally{desk.ExitProgram();await Task.Delay(90);Directory.Delete(root,true);}
    }
}
