using NativeShelf.Bookshelf;
using NativeShelf.Core;
using NativeShelf.UI;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;

namespace NativeChecks;

internal static partial class Program
{
    static async Task TrafficChecks()
    {
        var pool=new RequestPool();
        using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var ct=deadline.Token;
        using var a=await pool.Enter(Urgency.Background,ct);
        using var b=await pool.Enter(Urgency.Batch,ct);
        var low=pool.Enter(Urgency.Background,ct);
        using var browse=await pool.Enter(Urgency.Interactive,ct);
        using var heart=await pool.Enter(Urgency.Immediate,ct);
        Check(!low.IsCompleted,"background saturation leaves dedicated access for online browsing and immediate actions");
        using var aborted=new CancellationTokenSource();
        var stop=pool.Enter(Urgency.Immediate,aborted.Token);
        var next=pool.Enter(Urgency.Interactive,ct);
        var first=pool.Enter(Urgency.Immediate,ct);
        aborted.Cancel();
        try { await stop; throw new Exception("queued cancellation ignored"); }catch(OperationCanceledException){}
        heart.Dispose();using var granted=await first;
        Check(!next.IsCompleted && !low.IsCompleted && stop.IsCanceled,"immediate request wins after a cancelled waiter without leaking capacity");
        granted.Dispose(); browse.Dispose(); using var second=await next;
        Check(!low.IsCompleted,"interactive search goes ahead of speculative media");
        a.Dispose(); b.Dispose(); using var last=await low;
        Check(low.IsCompletedSuccessfully,"background queue continues after demand falls");
        var policy=new NetworkPolicy();
        using var x=await policy.Enter(Feature.Sync,false,ct);
        using var y=await policy.Enter(Feature.Download,false,ct);
        var wait=policy.Enter(Feature.Cache,false,ct);
        policy.Disabled=Feature.Cache;
        x.Dispose();
        await Expect(()=>wait,ErrorKind.Offline,"switching a feature off while waiting suppresses its request");
        using var permit=await policy.Enter(Feature.Favorite,false,ct);
        Check(permit!=null,"disabling cache leaves an unrelated heart command eligible");

        int writes=0;
        using var http=new Transport(new Wire((request,_)=>{
            if(request.Method==HttpMethod.Post)writes++;
            return Task.FromResult(Reply(HttpStatusCode.OK,request.RequestUri!.AbsolutePath.Contains("/2/")?
                """{"favorited":false,"num_favorites":null}""":"""{"is_favorited":true,"num_favorites":"unknown"}"""));
        }));
        var api=new NativeShelf.Core.Catalog(http,new Memory());api.UseKey("preview-only");
        Check((await api.Favorite(1,true,ct)) is { Favorited:true,NumFavorites:null }&&writes==1,"nonnumeric optional count ignored without repeating POST");
        await Expect(()=>api.Favorite(2,true,ct),ErrorKind.Other,"a contradictory favorite flag remains a failure");
        http.Rates.HoldUntil(DateTimeOffset.UtcNow.AddMinutes(1));
        await Expect(()=>api.Favorite(3,true,ct),ErrorKind.Limited,"immediate priority respects the shared server cooldown");
        Check(writes==2,"no mutation replay on invalid response or cooldown");
    }
    static async Task OverlapChecks()
    {
        string root=Fresh();
        var mock=new ReviewSource{DelayMs=4,Favorites=Enumerable.Range(820001,48).ToHashSet()};
        var wire=new ReviewWire(mock){ Download=new(TaskCreationOptions.RunContinuationsAsynchronously),
            NextSync=new(TaskCreationOptions.RunContinuationsAsynchronously), PostFavorite=new(TaskCreationOptions.RunContinuationsAsynchronously) };
        var desk=new Shelf(root,wire,true);
        var db=desk.Books;
        db.Covers=false;db.Naming.Smart=false;db.Naming.Sort=false;db.Queue=[820070,820071];
        var session=new Session(desk,wire,true);
        var shell=Offscreen(session,new(Area.Queue));
        try
        {
            shell.Show();await shell.Ready;
            Click(Command(desk,"开始下载"));
            await Until(()=>wire.Calls.Any(p=>p.Contains("/download?")));
            await OpenRoute(shell,Area.Collection);
            Check(desk.Syncing,"opening collection starts live refresh while downloading");
            await Until(()=>wire.Calls.Any(p=>p.Contains("favorites?sort=favorited&page=2")));
            Check(desk.Downloading&&desk.Syncing&&db.CursorState?.Next==2,"sync starts and reads a page while a download is held open");
            Click(Command(desk,"暂停更新"));
            await Until(()=>!desk.Syncing);
            Check(desk.Downloading&&desk.Paused&&db.Queue.Count==2,"pause sync keeps the download live and preserves the cursor");
            Click(Command(desk,"继续更新"));
            await Until(()=>wire.Calls.Count(p=>p.Contains("favorites?sort=favorited&page=2"))==2);
            await OpenRoute(shell,Area.Detail,820081);
            var heart=Command(shell.Body,"官网收藏");
            Click(heart);
            await Until(()=>wire.Calls.Any(p=>p.StartsWith("POST")&&p.EndsWith("/820081/favorite")));
            Check(!heart.IsEnabled&&desk.EditingFavorite(820081),"heart disables only the item awaiting confirmation");
            await Expect(()=>desk.ChangeFavorite(820081,true,fromReader:true),ErrorKind.Other,"same book cannot submit twice through another view");
            var parallel=desk.ChangeFavorite(820082,true,fromReader:true);
            await Until(()=>wire.Calls.Any(p=>p.EndsWith("/820082/favorite")));
            Check(desk.EditingFavorite(820082)&&desk.EditingFavorite(820081),"independent edits use separate book IDs");
            await OpenRoute(shell,Area.Queue);
            Click(Command(desk,"暂停下载"));
            await Until(()=>!desk.Downloading);
            Check(desk.Syncing&&desk.EditingFavorites,"pause download does not cancel synchronization or an edit");
            wire.PostFavorite.SetResult();
            await parallel;
            await Until(()=>!desk.EditingFavorites&&wire.Calls.Count(p=>p.Contains("favorites?sort=favorited&page=1"))>=2);
            Check(desk.HasFavorite(820081)&&desk.HasFavorite(820082)&&!db.Errors.Any()&&
                wire.Calls.Count(p=>p.StartsWith("POST")&&p.EndsWith("/favorite"))==2,"two late confirmations saved once, stale pagination restarted");
            await Until(()=>db.CursorState?.Next==2);
            await desk.ChangeFavorite(820002,false,fromReader:true);
            Check(!desk.HasFavorite(820002)&&desk.Syncing,"confirmed removal cannot be resurrected by the in-flight list");
            wire.NextSync.SetResult();await Until(()=>!desk.Busy);
            Check(!desk.Paused&&db.Favorites.Count==49&&db.Favorites.ToHashSet().SetEquals(mock.SnapshotFavorites())&&
                Library.Load(root).Favorites.SequenceEqual(db.Favorites),"restarted multi-page sync persists exactly the final confirmed set");
            Check(shell.CurrentRoute.Area==Area.Queue&&db.Queue.SequenceEqual([820070,820071])&&wire.Calls.Count(p=>p.Contains("/download?"))==1,
                "completion stays on the chosen page and never repeats the download grant");
            Click(Command(desk,"开始下载"));
            await Until(()=>desk.Downloading&&wire.Calls.Count(p=>p.Contains("/download?"))==2);
            await OpenRoute(shell,Area.Management);
            var name=Buttons(desk,"使用此模板").Single();
            var pattern=Children<TextBox>(desk).Single(x=>x.IsVisible && x.Text==db.FilenamePattern);
            pattern.Text="{id} - queued edit";
            Check(!name.IsEnabled&&desk.FolderInUse&&desk.AccountInUse&&Command(desk,"保存设置").IsEnabled,
                "download protects naming, account and folder, leaving unrelated settings usable");
            desk.PauseQueue();
            await Until(()=>!desk.Downloading);
            Check(name.IsEnabled&&!desk.FolderInUse&&!desk.AccountInUse&&name==Command(desk,"使用此模板")&&
                  pattern.IsVisible&&pattern.Text=="{id} - queued edit","ending a job restores commands without replacing the settings draft");
        }
        finally
        {
            wire.Download.TrySetResult();wire.NextSync.TrySetResult();wire.PostFavorite.TrySetResult();
            shell.Close();await Task.Delay(100);Directory.Delete(root,true);
        }
    }

    static async Task NetworkSettings(Shell shell,Shelf desk,ReviewWire wire)
    {
        await OpenRoute(shell,Area.Settings);
        Click(Command(shell.Body,"展开联网控制"));
        var row=Command(shell.Body,"收藏与取消收藏 ·");
        row.BringIntoView();await Task.Delay(80);
        await Snapshot(shell,"network-controls");
        int before=wire.Calls.Count;
        Click(row);
        await Expect(()=>desk.ChangeFavorite(820092,true,fromReader:true),ErrorKind.Other,"favorite switch blocks edits");
        Check(wire.Calls.Count==before&&!desk.Settings.Offline,"feature guard does not send a request or set global offline mode");
        Click(row);
        Click(Command(shell.Body,"收藏同步 ·"));
        Click(Command(shell.Body,"文件下载 ·"));
        Click(Command(shell.Body,"自动检查作者 ·"));
        Check(desk.Disabled(Feature.Sync)&&desk.Disabled(Feature.Download)&&!desk.Disabled(Feature.Favorite)&&
              desk.Disabled(Feature.AutoAuthors)&&!desk.Disabled(Feature.AutoSeries),"author and series automation, download, sync and favorite switches remain independent");
        desk.Synchronize();
        Check(!desk.Busy && before==wire.Calls.Count,"sync disabled without reading the account");
        await desk.ChangeFavorite(820092,true,fromReader:true);
        Check(desk.HasFavorite(820092)&&wire.Calls.Count==before+1,"turning off synchronization and downloads still allows favorites");
        var saved=Library.Load(desk.Root);
        Check(saved.ReaderState.Options.DisabledNetwork==desk.Settings.DisabledNetwork&&saved.Favorites.Contains(820092),
             "feature choices and confirmed favorites persist together");
    }
}
