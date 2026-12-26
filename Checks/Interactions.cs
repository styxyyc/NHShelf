using NativeShelf.Bookshelf;
using NativeShelf.Core;
using NativeShelf.UI;
using System.IO;
using System.Net;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace NativeChecks;

internal static partial class Program
{
    static async Task Interactions()
    {
        using var http = new Transport(new Wire((_,_)=>Task.FromResult(Reply(HttpStatusCode.OK, """{"favorited":true,"num_favorites":null}"""))));
        var api = new NativeShelf.Core.Catalog(http,new Memory());
        api.UseKey("preview-only");
        Check(await api.Favorite(820001,true,default) is { Favorited:true,NumFavorites:null },
            "nullable favorite count never turns a confirmed edit into an InvalidOperationException");
        await TrafficChecks();
        await OverlapChecks();
        string root=Fresh();
        var mock=new ReviewSource{ DelayMs=3 };
        var wire=new ReviewWire(mock){ Download=new(TaskCreationOptions.RunContinuationsAsynchronously) };
        var desk=new Shelf(root,wire,true);
        var db=desk.Books;
        db.Covers=false;
        db.Naming.ManualOrder=true;
        foreach(int id in Enumerable.Range(820001,70))
        {
            db.Items[id]=Example(id,"海边来信 第"+(id-820000)+"话","山林");
            db.Queue.Add(id);
        }
        var shell=Offscreen(new Session(desk,wire,true),new(Area.Queue));
        shell.Width=850;shell.Height=560;
        try
        {
            shell.Show(); await shell.Ready;
            await Until(()=>desk.CurrentTiles?.Active>0);
            ScrollViewer List()=>Children<ScrollViewer>(desk).Single(v=>v.Content==desk.CurrentTiles && v.IsVisible);
            List().ScrollToVerticalOffset(2167);
            await Until(()=>List().VerticalOffset>2100);
            var viewer=List();
            await Snapshot(shell,"queue-middle");
            Click(Command(desk,"置顶"));
            await Until(()=>desk.CurrentTiles?.Active>0);
            Check(viewer==List() && viewer.VerticalOffset==2167, "move to front keeps the scrolled page and viewport");
            var tiles=desk.CurrentTiles!;
            var row=(Border)tiles.Realized[21];
            Check(!Children<Button>(row).Any(b=>Shelf.CanDragFrom(b.Content as DependencyObject??b,row)) &&
                  Shelf.CanDragFrom(Children<TextBlock>(row).First(),row,true),"handle accepts drag, title, correction, priority and remove buttons cannot start one");
            var gesture=desk.QueueGesture!;
            Point At(int index,double fraction)=>new(29,tiles.RowTop(index)-viewer.VerticalOffset+fraction*tiles.RowHeight);
            DependencyObject Handle(int index)=>Children<TextBlock>(tiles.Realized[index]).First();
            var held=db.Queue.ToArray();
            var status=Children<TextBlock>(row).First(t=>t.Text.Contains("等待下载"));
            var cover=((Grid)row.Child).Children.Cast<FrameworkElement>().Single(x=>Grid.GetColumn(x)==1);
            Check(!gesture.Begin(status,At(21,.65)) && !gesture.Begin(row,At(21,.4)) &&
                  gesture.Begin(cover,At(21,.4)) && gesture.Cancel(),"only the number and cover start a reorder, never the status or empty row area");
            Check(!gesture.Begin(Command(row,"查看下载详情"),At(21,.4)) && !gesture.Held,
                "title press and button release cannot capture the queue");
            Check(gesture.Begin(Handle(21),At(21,.4))&&!gesture.Move(At(21,.42))&&!gesture.Drop(At(21,.42))&&held.SequenceEqual(db.Queue),
                "two-pixel jitter is still a click, with no reorder");
            Check(gesture.Begin(Handle(21),At(21,.4))&&gesture.Move(At(20,.4))&&gesture.Cancel()&&!gesture.Drop(At(20,.4))&&held.SequenceEqual(db.Queue),
                "cancelled drag never dispatches the drop");
            Check(gesture.Begin(Handle(21),At(21,.4)) && gesture.Move(At(20,.35)) && !gesture.Drop(new(-2,40))&&held.SequenceEqual(db.Queue),
                "release outside the scrolling body discards the marker");
            Check(gesture.Begin(Handle(21),At(21,.4)) && gesture.Move(At(20,.2)) && gesture.Drop(At(20,.2)) &&
                db.Queue[20]==held[21] && db.Queue[21]==held[20],"scrolled pointer coordinates insert above target midpoint");
            await Until(()=>tiles.Realized.ContainsKey(20)&&tiles.Realized.ContainsKey(21));
            Check(gesture.Begin(Handle(20),At(20,.4)) && gesture.Move(At(21,.8)) && gesture.Drop(At(21,.8)) &&
                db.Queue.SequenceEqual(held) && viewer.VerticalOffset==2167,"drag after midpoint returns to the identical queue");
            await Until(()=>tiles.Realized.ContainsKey(21));
            int src=db.Queue[21],target=db.Queue[23];
            Check(desk.MoveWaiting(src,target,true)&&db.Queue[23]==src && viewer==List(), "downward drag inserts after hovered row without replacing viewport");
            Check(desk.MoveWaiting(src,db.Queue[21],false)&&db.Queue[21]==src && !desk.MoveWaiting(src,src,true) &&
                 !desk.MoveWaiting(999999,src,true),"upward drop, self drop and stale source guarded");
            await Until(()=>desk.CurrentTiles!.Realized.ContainsKey(21));
            Check(viewer.VerticalOffset==2167&&Library.Load(root).Queue.SequenceEqual(db.Queue),"manual order and exact sub-row offset survive repeated drops");
            List().ScrollToVerticalOffset(2167);
            await Until(()=>List().VerticalOffset>2100);
            Click(Command(desk,"开始下载"));
            await Until(()=>wire.Calls.Any(p=>p.Contains("/download?format=cbz")));
            Check(viewer==List() && viewer.VerticalOffset==2167 && desk.Downloading, "starting batch inside a long queue does not jump");
            Check(!desk.MoveWaiting(db.Queue[0],db.Queue[2],true)&&!desk.MoveWaiting(db.Queue[3],db.Queue[0],false),
                "drag cannot move or displace the active transfer");
            Click(Command((Border)tiles.Realized[21],"下一本"));
            await Until(()=>tiles.Realized.ContainsKey(21));
            Check(db.Queue[1]==src&&viewer==List()&&viewer.VerticalOffset==2167,"next-book command targets the clicked ID and holds position");
            await Snapshot(shell,"queue-working");
            Click(Command(desk,"查看下载详情"));
            Check(Buttons(desk,"收藏到官网").Any(b=>b.IsEnabled),"drawer favorite stays enabled during a transfer");
            Click(Command(desk,"收藏到官网"));
            await Until(()=>!desk.EditingFavorites);
            Check(desk.InDrawer&&db.Favorites.Count==1&&desk.Downloading&&viewer.VerticalOffset==2167&&viewer==List(),
                "drawer edit commits without closing details, cancelling the download or resetting the list");
            await Snapshot(shell,"queue-drawer");
            Click(Command(desk,"关闭   Esc"));
            await OpenRoute(shell,Area.Detail,820090);
            Click(Command(shell.Body,"官网收藏"));
            await Until(()=>desk.HasFavorite(820090)&&!desk.EditingFavorites);
            Check(desk.Downloading && wire.Calls.Count(p=>p.StartsWith("POST")&&p.EndsWith("820090/favorite"))==1,
                "online detail edit during held download sends a single POST");
            await Snapshot(shell,"detail-working");
            await OpenRoute(shell,Area.Queue);
            await Until(()=>List().VerticalOffset==2167);
            viewer=List();
            tiles=desk.CurrentTiles!;gesture=desk.QueueGesture!;
            var heldRow=tiles.Realized[21];
            Check(gesture.Begin(Handle(21),At(21,.25)) && gesture.Move(At(20,.25)),"start a drag while a transfer is pending");
            desk.PauseQueue();await Until(()=>!desk.Busy);
            Check(gesture.Held&&ReferenceEquals(heldRow,tiles.Realized[21])&&viewer.VerticalOffset==2167,
                "network completion leaves captured row and viewer attached");
            gesture.Cancel();
            await Until(()=>tiles.Realized.ContainsKey(21)&&!ReferenceEquals(heldRow,tiles.Realized[21]));
            Check(viewer==List()&&viewer.VerticalOffset==2167,"return from detail and pause retain queue position");
            int firstVisible=db.Queue[desk.CurrentTiles!.FirstVisible];
            db.Queue.RemoveAt(0);desk.ShowPage(4);await Until(()=>viewer.VerticalOffset==2055);
            Check(viewer==List() && firstVisible==db.Queue[desk.CurrentTiles!.FirstVisible],"completion above viewport preserves the top visible book and fractional position");
            int remove=db.Queue[20];
            Click(Command((Border)desk.CurrentTiles.Realized[20],"移出队列"));
            await Until(()=>desk.CurrentTiles!.Realized.ContainsKey(20));
            Check(!db.Queue.Contains(remove)&&viewer==List()&&viewer.VerticalOffset==2055,"removing a visible row never resets scroll");
            firstVisible=db.Queue[desk.CurrentTiles!.FirstVisible];
            db.Queue.RemoveAt(0);desk.ShowPage(4);
            db.Queue.RemoveAt(0);desk.ShowPage(4);
            await Until(()=>viewer.VerticalOffset==1831);
            Check(firstVisible==db.Queue[desk.CurrentTiles.FirstVisible],"consecutive completions in one UI pass retain the same book");
            await NetworkSettings(shell,desk,wire);
        }
        finally
        {
            wire.Download.TrySetResult();shell.Close();await Task.Delay(120);Directory.Delete(root,true);
        }
    }
}
