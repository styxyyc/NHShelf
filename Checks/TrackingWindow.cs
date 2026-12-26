using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using NativeShelf.Core;
using NativeShelf.Bookshelf;
using NativeShelf.UI;

namespace NativeChecks;

internal static partial class Program
{
    sealed class FollowWire(ReviewSource mock):DelegatingHandler(mock)
    {
        public bool AddNew,Authenticated,AddEdition;
        public TaskCompletionSource? WaitSearch,WaitArtist;
        public int Searches,Posts,Artists,HeartReads;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r,CancellationToken ct)
        {
            string path=r.RequestUri!.PathAndQuery;
            if(r.Method==HttpMethod.Get&&path.EndsWith("/favorite"))Interlocked.Increment(ref HeartReads);
            if(r.Method==HttpMethod.Post)Interlocked.Increment(ref Posts);
            if(path.Contains("search?"))
            {
                Interlocked.Increment(ref Searches);
                if(r.Headers.Authorization!=null)Authenticated=true;
                if(WaitSearch is {} gate)await gate.Task.WaitAsync(ct);
                if(AddEdition)
                {
                    NativeShelf.Core.Card[] originals=[..new[]{820003,820027,820051,820075,820099}.Select(ReviewSource.Sample)];
                    var alternative=ReviewSource.Sample(820147) with {EnglishTitle="在轨道之外 第2卷 [English]",TagIds=[2,6,9,10,11,12]};
                    return ReviewSource.Json(new Listing([..originals,alternative]));
                }
            }
            if(path.Contains("/tagged?tag_id=6"))
            {
                Interlocked.Increment(ref Artists);
                if(WaitArtist is {} gate)await gate.Task.WaitAsync(ct);
                if(AddNew)
                    return ReviewSource.Json(new Listing([ReviewSource.Sample(820123) with {EnglishTitle="暮色与海岸"},ReviewSource.Sample(820003)]));
            }
            return await base.SendAsync(r,ct);
        }
    }
    static async Task TrackingWindow()
    {
        await AutomaticTracking();
        string root=Fresh();
        var mock=new ReviewSource{DelayMs=5,Favorites=[820003]};
        var wire=new FollowWire(mock);
        var desk=new Shelf(root,wire,true);
        var db=desk.Books;
        var shell=Offscreen(new Session(desk,wire,true),new(Area.Collection));
        var state=db.Tracking;
        async Task Settle()
        {
            await shell.Ready;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);shell.UpdateLayout();
        }
        bool Text(string value)=>Children<TextBlock>(shell).Any(t=>t.IsVisible&&t.Text.Contains(value));
        try
        {
            shell.Show();await Settle();
            await Until(()=>!desk.Busy&&desk.FavoriteCount==1);
            Check(db.Favorites.SequenceEqual([820003]),"tracking uses the normal synchronized favorites, no duplicate store");
            Click(Command(desk,"补全系列"));await Settle();
            Check(shell.CurrentRoute.Area==Area.Completion&&Text("目前没有待补提示"),"collection shortcut opens native empty state");
            wire.WaitSearch=new(TaskCreationOptions.RunContinuationsAsynchronously);
            Click(Command(shell,"检查收藏"));await Until(()=>wire.Searches>0||!shell.Checking);
            Check(shell.Checking&&wire.Searches==1,"manual completion scan uses a single grouped query");
            Click(Find(shell,"暂停检查"));await shell.TrackingJob;
            Check(state.PausedSeries>DateTimeOffset.UtcNow&&state.PausedAuthors==default&&state.ResumeSeries!=default&&state.Reports.Count==0,
                "pause cancels in-flight request without saving a false negative");
            wire.WaitSearch.TrySetResult();wire.WaitSearch=null;
            Click(Find(shell,"继续检查"));await shell.TrackingJob;await Settle();
            var result=shell.Overview.Single();
            Check(state.ResumeSeries==default&&state.Reports.Count==1&&result.Needed.Select(x=>x.Id).SequenceEqual([820027,820051,820099])&&result.Versions==1,
                "resume resolves two sequels and an extra with translation kept separate");
            Check(db.Pick.Count==0&&db.Queue.Count==0&&wire.Posts==0&&!wire.Authenticated,"background results never pick, enqueue or edit accounts");
            var calls=wire.Searches;
            shell.CheckUpdates();await shell.TrackingJob;await Settle();
            Check(wire.Searches==calls,"automatic pass skips a fresh report");
            await Task.Delay(180);await Snapshot(shell,"completion");
            Click(Find(shell,"待补 3 本"));await Settle();
            Check(shell.CurrentRoute==new Route(Area.Series,Id:820003)&&Text("其他版本 1")&&Text("待补 3 本加入已选"),
                "per-book cross-check page retains distinct versions");
            await Task.Delay(180);await Snapshot(shell,"series");
            db.Favorites.Add(820075);shell.FavoritesChanged(820075,new(true,null));await Settle();
            Check(Text("#820003")&&Text("#820075")&&Text("已收藏 2 本"),"both saved versions are visible without expanding a group");
            Click(Find(shell.Body,"已收藏"));await Settle();
            Check(Text("#820003")&&Text("#820075")&&!Text("#820027"),"saved filter lists all collected editions and hides non-collected continuations");
            await Task.Delay(170);await Snapshot(shell,"series-collected");
            db.Favorites.Remove(820075);shell.FavoritesChanged(820075,new(false,null));await Settle();
            Check(!Text("#820075")&&Text("#820003"),"an unsaved translation leaves the collected filter without losing the other edition");
            Click(Find(shell,"其他版本"));await Settle();
            Check(Text("#820075")&&!Text("#820027"),"version filter does not show the next volume");
            Click(Find(shell,"待补"));await Settle();
            Click(Find(shell,"忽略这本作品"));await Settle();
            Check(state.Hidden.SetEquals([820027])&&Text("待补 2 本加入已选"),"ignore one sequel and update selection totals");
            Click(Find(shell,"已忽略"));await Settle();
            Click(Find(shell,"恢复这本作品"));await Settle();
            Check(state.Hidden.Count==0,"restore ignored book");
            Click(Find(shell,"全部"));await Settle();
            wire.AddEdition=true;shell.Reload();await Settle();
            Click(Find(shell,"其他版本"));await Settle();
            Click(Buttons(shell.Body,"加入已选").Last());await Settle();
            Check(db.Pick.SequenceEqual([820147])&&Text("待补 2 本加入已选"),
                "choosing a translation immediately excludes that installment from bulk selection");
            Click(Find(shell.Body,"已选"));await Settle();
            wire.AddEdition=false;
            Click(Find(shell,"全部"));await Settle();
            Click(Find(shell,"待补 3 本加入已选"));await Settle();
            Check(db.Pick.SequenceEqual([820027,820051,820099])&&db.Queue.Count==0&&db.Favorites.Count==1,
                "only one edition of each absent episode added to selection, not queued");
            desk.EnqueueSingle(ReviewSource.Sample(820027),false);
            shell.Reload();await Settle();
            Check(db.Queue.SequenceEqual([820027])&&!Text("待补 3 本加入已选")&&Text("队列中"),"queue and selection share native series states");
            Click(Find(shell,"关注作者 tide press"));await Until(()=>state.Artists.GetValueOrDefault(6)?.Latest.Length>0);
            Check(state.Artists[6].Unread.Length==0&&wire.Posts==0,"first follow uses a local baseline");
            var follows=Find(shell.Nav,"关注作者");
            Check(follows.ToolTip as string=="关注作者"&&Find(shell.Nav,"系列补全").ToolTip as string=="系列补全",
                "follow and completion tips name their corresponding navigation destinations");
            Click(follows);await Settle();
            wire.AddNew=true;
            Click(Find(shell,"检查新作"));await shell.TrackingJob;await Settle();
            Check(state.Artists[6].Unread.SequenceEqual([820123])&&Text("1 本新作"),"next refresh identifies a newly published work");
            await Task.Delay(160);await Snapshot(shell,"following");
            Click(Find(shell,"1 本新作"));await Settle();
            Check(Text("暮色与海岸")&&Text("标为已读"),"unread mode lists actual works by author");
            Click(Find(shell,"标为已读"));await Settle();
            Check(state.Artists[6].Unread.Length==0&&db.Visits.Count==0,"mark read only affects follow badge, not reading history");
            wire.AddNew=false;
            await OpenRoute(shell,Area.Detail,820003);
            Check(Text("查找同系列")&&Text("已关注"),"detail shows follow toggle and series lookup");
            await Task.Delay(160);await Snapshot(shell,"detail51");
            Click(Find(shell,"取消关注 tide press"));await Settle();
            Check(state.Artists.Count==0,"unfollow in detail removes only local follow");
            int n=wire.Artists;
            wire.WaitArtist=new(TaskCreationOptions.RunContinuationsAsynchronously);
            Click(Find(shell,"关注作者 tide press"));await Until(()=>wire.Artists>n);
            Click(Find(shell,"取消关注 tide press"));wire.WaitArtist.TrySetResult();wire.WaitArtist=null;
            await Task.Delay(60);
            Check(state.Artists.Count==0,"a late directory response cannot undo unfollow");
            Click(Find(shell,"tide press"));await Settle();
            Check(shell.CurrentRoute.Area==Area.Tag&&Text("关注作者"),"artist name opens a followable tag page");
            Click(Find(shell,"关注作者 tide press"));await Until(()=>state.Artists.TryGetValue(6,out var w)&&w.Latest.Length!=0);
            shell.Width=850;shell.Height=560;await Settle();
            await OpenRoute(shell,Area.Completion);
            await Task.Delay(140);await Snapshot(shell,"completion-small");
            var plan=new SeriesCatalog(desk.CaptureSeries(),default).Plans.Single();
            shell.MuteSeries(plan,true);await Until(()=>shell.Overview.Length==0);
            calls=wire.Searches;
            shell.CheckUpdates(Area.Completion);await shell.TrackingJob;
            Check(state.Muted.Contains(820003)&&wire.Searches==calls,"muted family is excluded from manual and automatic checks");
            shell.MuteSeries(plan,false);await Until(()=>shell.Overview.Length==1);
            await OpenRoute(shell,Area.Detail,820003);
            await Task.Delay(120);await Snapshot(shell,"detail-small51");
            Click(Find(shell,"查找同系列"));await Settle();
            await Task.Delay(120);await Snapshot(shell,"series-small");
            Check(Text("待补 3 本")&&Text("已关注"),"compact detail and cross-check route remain available");
            Click(Find(shell,"待补"));await Settle();
            Click(Find(shell,"收藏到官网"));await Until(()=>!desk.EditingFavorites&&!shell.CheckingFavorite(820027)&&wire.Posts==1);await Settle();
            Check(db.Favorites.Contains(820027)&&Text("待补 2 本")&&db.Queue.Contains(820027),
                "explicit individual favorite updates the synchronized library and retains download queue");
            await OpenRoute(shell,Area.Management);
            Children<ComboBox>(desk).Single(b=>b.IsVisible&&b.Items.Contains("深色")).SelectedIndex=0;
            await Settle();
            await OpenRoute(shell,Area.Collection);
            await Task.Delay(100);await Snapshot(shell,"collection-small51");
            await Until(()=>!desk.Syncing);
            Check(Find(shell,"补全").IsVisible&&Find(shell,"刷新").IsVisible,"narrow collection retains refresh and completion controls");
            await OpenRoute(shell,Area.Completion);
            await Task.Delay(140);await Snapshot(shell,"completion-dark");
            Check(Elements.IsDark&&shell.IsCompact&&Text("待补 2 本"),"compact dark-theme completion after favorite update");
            lock(mock.Favorites)mock.Favorites.Add(820051);
            await OpenRoute(shell,Area.Series,820003);Click(Find(shell,"待补"));await Settle();
            Click(Find(shell,"收藏到官网"));await Until(()=>!desk.EditingFavorites&&!shell.CheckingFavorite(820051)&&db.Favorites.Contains(820051));await Settle();
            Check(wire.Posts==1&&wire.HeartReads==2&&Text("待补 1 本"),
                "already favorited on another device is reconciled by GET with no duplicate POST");
            await OpenRoute(shell,Area.Settings);
            Click(Command(shell,"悬停预览内页"));Click(Command(shell,"自动检查作者"));Click(Command(shell,"自动检查系列"));Click(Command(shell,"离线模式 ·"));
            Check(!state.Automatic&&!state.Hover&&desk.Settings.Offline,"tracking and hover preferences independent of offline behavior");
            int traffic=wire.Searches;
            await OpenRoute(shell,Area.Series,820003);
            Check(wire.Searches==traffic&&Text("离线模式 · 显示本机")&&Text("待补 1 本"),"offline series opens from cache with no new searches");
            shell.Close();
            var reopened=Library.Load(root);
            Check(reopened.Tracking.Artists.ContainsKey(6)&&reopened.Tracking.Reports.Count>0&&!reopened.Tracking.Hover&&
                !reopened.Tracking.Automatic&&reopened.Queue.Contains(820027)&&reopened.Favorites.Count==3,
                "settings, reports, follows, favorites and queue survive restart together");
        }
        finally
        {
            if(shell.IsVisible)shell.Close();
            if(Directory.Exists(root))Directory.Delete(root,true);
        }
    }
}
