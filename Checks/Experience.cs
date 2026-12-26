using NativeShelf.Bookshelf;
using NativeShelf.Core;
using NativeShelf.UI;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;

namespace NativeChecks;

internal static partial class Program
{
    static async Task Experience()
    {
        string root=Fresh();
        var mock=new ReviewSource{DelayMs=2,Favorites=[820003]};
        var wire=new FollowWire(mock);
        var desk=new Shelf(root,wire,true);
        var state=desk.Books;
        state.Tracking.Automatic=false;
        desk.ObserveSeries(SeriesBook.From(mock.Detail(820003)));
        state.Favorites.Add(820003);
        var shell=Offscreen(new Session(desk,wire,true),new(Area.Latest));
        async Task Done()
        {
            await shell.Ready;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            shell.UpdateLayout();
        }
        bool Text(string value)=>Children<TextBlock>(shell.Body).Any(t=>t.IsVisible&&t.Text.Contains(value));
        static void Invoke(Button button,string caption)
        {
            var menu=button.ContextMenu??throw new Exception("no menu");
            var item=menu.Items.OfType<MenuItem>().Single(n=>n.Header.ToString()!.StartsWith(caption));
            item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            menu.IsOpen=false;
        }
        try
        {
            shell.Show();await Done();
            shell.Width=850;shell.Height=560;await Done();
            Check(Children<TextBlock>(shell.Nav).Count(t=>t.IsVisible&&t.Text.Length>=2)>=13,"compact sidebar always shows destination labels");
            Click(Find(shell.Nav,"补全"));await Done();
            Check(shell.CurrentRoute.Area==Area.Completion&&Text("待核对")&&Text("全部系列"),"completion direct entry with all filters visible");
            Click(Find(shell.Nav,"关注"));await Done();
            Check(shell.CurrentRoute.Area==Area.Following&&Text("未读新作"),"authors always open as their own destination");
            Click(Find(shell.Nav,"上新"));await Done();
            shell.SearchBox.Text="在轨道之外";await Done();
            Click(Find(shell,"全站搜索  Enter"));await Done();
            Check(shell.CurrentRoute is {Area:Area.Search,Query:"在轨道之外"},"search button works without the Enter key");
            var local=Children<TextBox>(shell.Body).Single(t=>AutomationProperties.GetName(t)=="筛选已加载作品");
            local.Text="#820003";await Done();
            Check(shell.displayed.Length==1&&shell.SearchBox.Text=="在轨道之外","in-page filter keeps global search independent");
            Click(Find(shell.Body,"清空筛选"));await Done();
            Check(shell.displayed.Length==5,"clear restores only the local result set");
            await OpenRoute(shell,Area.Latest);
            wire.AddEdition=true;
            var more=Find(shell.Body,"更多操作 · #820003");
            Click(more);Invoke(more,"查找同系列");await Done();
            Check(shell.CurrentRoute is {Area:Area.Series,Id:820003}&&Text("共 2 版")&&!Text("#820075"),
                "visible card menu opens a grouped series without a right click");
            int before=wire.Searches;
            Click(Buttons(shell.Body,"展开这一集的其余版本").Last());await Done();
            Check(Text("#820147")&&Text("设为首选"),"expand the missing installment and show its releases");
            shell.Width=1336;shell.Height=852;await Done();
            await Task.Delay(100);await Snapshot(shell,"series-versions");
            var version=Find(shell.Body,"设为首选");
            var seriesTiles=Children<Tiles>(shell.Body).Single();
            Check(version.TranslatePoint(new Point(version.ActualWidth,0),seriesTiles).X<=seriesTiles.ActualWidth&&
                Buttons(shell.Body,"忽略这本作品").All(b=>b.TranslatePoint(new Point(b.ActualWidth,0),seriesTiles).X<=seriesTiles.ActualWidth),
                "indented editions retain all actions within the right edge");
            Click(Find(shell.Body,"设为首选"));await Done();
            Check(state.Tracking.Choices.Preferred.SetEquals([820147])&&Text("取消首选")&&wire.Searches==before,
                "preferred variant is saved without another search");
            Click(Find(shell.Body,"待补"));await Done();
            var fix=Buttons(shell.Body,"纠错").First();Click(fix);Invoke(fix,"与当前作品");await Done();
            Check(state.Tracking.Choices.Corrections.Count==1&&Text("撤销修正")&&wire.Posts==0&&wire.Searches==before,
                "manual edition correction applies without an account write or refetch");
            Click(Find(shell.Body,"撤销修正"));await Done();
            Check(state.Tracking.Choices.Corrections.Count==0&&Text("待补 3 本加入已选"),"undo restores the calculated grouping");
            await OpenRoute(shell,Area.Completion);
            Click(Find(shell.Body,"有其他版本"));await Done();
            Click(Find(shell.Body,"查看版本"));await Done();
            Check(Text("#820075")&&Text("#820027")&&!Text("#820003")&&wire.Searches==before,
                "open only the alternatives directly from the completion filter");
            Click(Find(shell.Body,"返回"));await Done();
            Check(shell.CurrentRoute.Area==Area.Completion&&Text("查看版本"),"back restores the completion filter");
            Click(Find(shell.Body,"待补系列"));await Done();
            Click(Find(shell.Body,"待补 3 本"));await Done();
            Check(wire.Searches==before&&Text("待补 3 本加入已选"),"reopening a fresh complete report is network-free");
            Click(Find(shell.Body,"重新检索"));await Done();
            Check(wire.Searches>before,"explicit refresh bypasses the six-hour report reuse");
            Click(Find(shell.Body,"待补 3 本加入已选"));await Done();
            Check(state.Pick.SequenceEqual([820147,820051,820099])&&state.Queue.Count==0&&wire.Posts==0,
                "bulk selection uses the chosen release, one per installment, no enqueue or favorite");
            await OpenRoute(shell,Area.Selected);await Until(()=>desk.CurrentTiles?.Active>0);
            int[] picks=[..state.Pick];Click(Command(desk,"清空已选"));await Done();
            Check(state.Pick.Count==0&&shell.UndoMessage.IsVisible,"clear selection offers undo");
            Click(shell.UndoMessage);await Until(()=>state.Pick.Count==picks.Length);
            Check(picks.SequenceEqual(state.Pick),"undo restores the original selection order");
            state.Pick.Clear();state.Queue=[820003,820027,820051];
            state.Errors[820003]="示例暂停";state.Save(root);
            await OpenRoute(shell,Area.Queue);await Until(()=>desk.CurrentTiles?.Active>0);
            int[] previous=[..state.Queue];
            var target=desk.CurrentTiles!.Realized.Values.OfType<Border>().Single(b=>b.Tag is 820003);
            Click(Command(target,"移出队列"));await Done();
            Check(state.Queue.SequenceEqual(previous.Where(i=>i!=820003))&&shell.UndoMessage.IsVisible,"remove from queue is named and undoable");
            await Snapshot(shell,"queue-undo");
            Click(shell.UndoMessage);await Done();
            Check(state.Queue.SequenceEqual(previous)&&state.Errors[820003]=="示例暂停",
                "undo restores queue position and previous error without starting downloads");
            await OpenRoute(shell,Area.Settings);shell.Width=850;shell.Height=560;await Done();
            var query=Children<TextBox>(shell.Body).Single(b=>AutomationProperties.GetName(b)=="查找设置");
            query.Text="悬停";await Done();
            Check(Text("悬停预览内页")&&Text("定位到原设置"),"settings search finds the preview control");
            await Snapshot(shell,"settings-search");
            Click(Find(shell.Body,"定位到 悬停预览内页"));await Done();
            Check(query.Text==""&&Command(shell.Body,"悬停预览内页").IsVisible&&state.Tracking.Hover,"jump does not toggle the located setting");
            query.Text="系列查找";await Done();
            Click(Find(shell.Body,"定位到 系列查找与补全"));await Done();
            Check(Command(shell.Body,"系列查找与补全 · ").IsVisible&&!desk.Disabled(Feature.Series),
                "search reveals collapsed network groups without changing permissions");
            await OpenRoute(shell,Area.Series,820003);
            Check(wire.Posts==0&&state.Favorites.SequenceEqual([820003]),"all test changes remain local to the temporary store");
            desk.Settings.Offline=true;
            foreach(var b in new[]{Chapter(95001,"Dawn Ferry Vol 1"),Chapter(95003,"Dawn Ferry Vol 3"),
                Chapter(95101,"Quiet Harbour Vol 1"),Chapter(95102,"Quiet Harbour Vol 2 [Sample]"),
                Chapter(95201,"Ink Calendar Vol 1"),Chapter(95213,"Ink Calendar Vol 1-3")})
                desk.ObserveSeries(b);
            state.Favorites.AddRange([95001,95003,95101,95201]);
            before=wire.Searches;
            await OpenRoute(shell,Area.Completion);
            Click(Find(shell.Body,"待核对"));await Done();
            Check(Text("查看缺号")&&Text("去核对")&&Text("待核对序号 2"),"review list distinguishes a gap from a tentative match");
            await Snapshot(shell,"completion-review");
            Click(Find(shell.Body,"去核对"));await Done();
            Check(Text("#95102")&&!Text("#95101")&&Text("试阅")&&!Text("本加入已选"),"review opens on a sample and does not suggest bulk selection");
            Click(Find(shell.Body,"返回"));await Done();
            Click(Find(shell.Body,"查看缺号"));await Done();
            Check(Text("待核对序号 2")&&Text("#95001")&&Text("#95003")&&!Text("本加入已选"),"gap opens its context, never an invented book");
            Click(Find(shell.Body,"返回"));await Done();
            Click(Find(shell.Body,"有其他版本"));await Done();
            Click(Find(shell.Body,"查看合集"));await Done();
            Check(Text("#95213")&&!Text("#95201")&&wire.Searches==before&&wire.Posts==0,"collection-only row opens the bundle filter offline");
        }
        finally
        {
            if(shell.IsVisible)shell.Close();
            if(Directory.Exists(root))Directory.Delete(root,true);
        }
    }
}
