using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Threading;
using NativeShelf.Bookshelf;
using NativeShelf.Core;
using NativeShelf.UI;

namespace NativeChecks;

internal static partial class Program
{
    static async Task DiscoveryChecks()
    {
        Check(RustCore.Available,"loaded discovery DLL");
        var root=Fresh();
        var wire=new ReviewWire(new ReviewSource());
        var desk=new Shelf(root,wire,true);
        var session=new Session(desk,wire,true);
        var window=Offscreen(session);
        window.Width=1000;window.Height=700;
        try {
            desk.Books.AutoCache=true;
            window.Show(); await window.Ready;
            await Until(()=>window.activeTiles?.OnScreen().Length>0);
            var tiles=window.activeTiles!;
            var viewer=Children<ScrollViewer>(window.Body).First(v=>v.Content==tiles);
            viewer.ScrollToVerticalOffset(tiles.HeaderHeight);
            await Task.Delay(80);
            var first=tiles.OnScreen();
            Console.WriteLine($"visible={first.Min()}..{first.Max()} realized={tiles.Realized.Keys.Max()} count={window.displayed.Length}");
            var plans=RustCore.Ahead(first.Min(),first.Max(),window.displayed.Length);
            var next=plans.indices.First(i=>!tiles.Realized.ContainsKey(i));
            var path=window.displayed[next].Thumbnail;
            await Until(()=>session.Pictures.Thumbnail(path)!=null);
            Check(!tiles.OnScreen().Contains(next),"thumbnail warmed outside viewport and overscan");
            int Requests()=>wire.Calls.Count(s=>s.Contains(path));
            int before=Requests();
            viewer.ScrollToVerticalOffset(tiles.RowTop(next));
            await Until(()=>tiles.OnScreen().Contains(next));
            Check(viewer.VerticalOffset<viewer.ScrollableHeight,"scroll before page edge");
            await Until(()=>window.displayed.Length>24);
            Check(before>0 && Requests()==before,"page two before edge and thumbnail reused");
            viewer.ScrollToVerticalOffset(viewer.ScrollableHeight*.75);
            viewer.ScrollToVerticalOffset(20);
            await Task.Delay(200);
            var id=window.displayed[0].Id;
            await OpenRoute(window,Area.Detail,id);
            window.Travel(false);await window.Ready;
            Check(window.displayed.Length>24 && window.displayed[0].Id==id,"detail returns to retained pages");
            var proposals=new[]{new Proposal(new Manga{Id=101,Title="A"},new Ranking(Today:1)),
                                new Proposal(new Manga{Id=102,Title="B"},new Ranking(Today:25))};
            var ranker=await DiscoveryRanker.Prepare(desk.Books,Feed.Daily,0,proposals,DateTimeOffset.Now,0,null!,CancellationToken.None);
            Check(ranker.Rank(proposals,2)[0].Id==101,"production daily ranker consumed Rust chart evidence");
        } finally {
            desk.EndSession(); window.Close();
            Directory.Delete(root,true);
        }
    }

    static async Task BrowseTests()
    {
        var root=Fresh();
        var demo=new ReviewSource();
        var wire=new ReviewWire(demo);
        var desk=new Shelf(root,wire,true);
        var copied=new List<string>();
        var window=Offscreen(new Session(desk,wire,true),copyText:copied.Add);
        static async Task Layout()=>await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        TextBlock Word(string value)=>Children<TextBlock>(window.Body)
            .First(t=>t.IsVisible && t.Text==value && PageSelection.Selectable(t));
        try
        {
            window.Show();await window.Ready;await Layout();
            await Until(()=>Children<Image>(window.Body).Count(i=>i.Source!=null)>=12);
            var selection=window.Selection;
            var sample=window.displayed.First();
            var title=Word(sample.Title);
            Point At(TextBlock block,int index)
            {
                var p=block.ContentStart.GetNextInsertionPosition(LogicalDirection.Forward)!;
                var r=p.GetPositionAtOffset(index)!.GetCharacterRect(LogicalDirection.Forward);
                return new Point(r.X+0.2,r.Top+r.Height/2);
            }
            var down=At(title,1);var up=At(title,4);
            Check(PageSelection.Target(window.InputHitTest(title.TranslatePoint(down,window)))==title,
                "pointer hits the actual selectable title through the WPF card button");
            selection.Begin(title,down);
            Check(!selection.Extend(down)&&!selection.Finish(),"stationary pointer still clicks a card");
            selection.Begin(title,down);
            Check(selection.Extend(up)&&selection.Finish(),"a text drag consumes navigation");
            await Layout();
            Console.WriteLine($"range={selection.Selected} expected={title.Text[1..4]}");
            Check(selection.Selected==title.Text[1..4],"grid supports exact partial Chinese selection");
            Check(selection.KeyDown(Key.C,ModifierKeys.Control,title)&&copied.Last()==title.Text[1..4],
                "Ctrl+C copies only the selected range to an isolated sink");
            Check(!selection.KeyDown(Key.C,ModifierKeys.Control,new TextBox()),"editing input keeps normal copy shortcuts");
            Check(selection.KeyDown(Key.A,ModifierKeys.Control,title)&&selection.Selected==sample.Title,"Ctrl+A includes the full title");
            Check(selection.KeyDown(Key.Escape,ModifierKeys.None,title)&&!selection.Active,"Escape clears only the selection");
            selection.Begin(title,up);selection.Extend(down);selection.Finish();
            Check(selection.Selected==title.Text[1..4],"right-to-left drag selects the same characters");
            await Task.Delay(230);await Snapshot(window,"browse-grid");
            var badges=Children<Border>(window.Body).Select(AutomationProperties.GetName).Where(n=>n.StartsWith("作品语言 ")).ToArray();
            Check(badges.Any(n=>n=="作品语言 中文")&&badges.Any(n=>n=="作品语言 英文")&&badges.Any(n=>n=="作品语言 日文"),"grid labels all three sample languages");
            Check(!wire.Calls.Any(p=>p.Contains("/tags/")||p.Contains("/api/v2/galleries/")),"no detail or tag request per tile");
            var heart=Find(window.Body,"收藏到官网 · #"+sample.Id);
            var center=heart.TranslatePoint(new Point(16,16),window);
            Check(heart.IsAncestorOf(window.InputHitTest(center) as DependencyObject),"desktop grid cover heart is a separate pointer target");
            wire.PostFavorite=new(TaskCreationOptions.RunContinuationsAsynchronously);
            Click(heart);
            Check(!heart.IsEnabled&&desk.EditingFavorite(sample.Id)&&desk.DisplayFavorite(sample.Id)&&!desk.HasFavorite(sample.Id),
                "delayed server confirmation paints pending favorite without changing confirmed data");
            await Until(()=>wire.Calls.Any(s=>s.StartsWith("POST")&&s.EndsWith("/favorite")));
            wire.PostFavorite.SetResult();
            await Until(()=>!desk.EditingFavorites);
            Check(desk.HasFavorite(sample.Id)&&demo.Favorites.Contains(sample.Id)&&window.CurrentRoute.Area==Area.Latest,
                "cover favorite writes once without navigating");
            Answer(window,"取消官网收藏","取消");Click(Find(window.Body,"取消官网收藏 · #"+sample.Id));
            Check(desk.HasFavorite(sample.Id)&&!desk.EditingFavorites,"cancelling cover removal keeps the saved book");
            Answer(window,"取消官网收藏","确认移除");Click(Find(window.Body,"取消官网收藏 · #"+sample.Id));
            await Until(()=>!desk.EditingFavorites);
            Check(!desk.HasFavorite(sample.Id)&&!demo.Favorites.Contains(sample.Id)&&window.displayed.Any(c=>c.Id==sample.Id),
                "cover removal restores outline and current list");
            Click(Find(window.Body,"详细筛选"));await Layout();
            var panel=(FrameworkElement)window.OnlinePopup!.Child;
            TextBox Field(string name)=>Children<TextBox>(panel).First(el=>AutomationProperties.GetName(el)==name);
            Field("最少页数").Text="60";Field("最多页数").Text="40";
            Click(Find(panel,"应用筛选"));
            Check(window.OnlinePopup?.IsOpen==true&&Children<TextBlock>(panel).Any(t=>t.Text.Contains("最大值不能小于最小值")),
                "desktop online filter rejects inverted bounds");
            Field("最多页数").Text="80";Field("作者").Text="Studio Echo";Field("包含标签").Text="landscape，travel";
            Field("排除标签").Text="architecture";
            Click(Find(panel,"应用筛选"));
            await Until(()=>window.OnlinePopup==null);await Layout();
            Check(window.displayed.Length is >0 and <10&&window.displayed.Any(c=>c.Id==sample.Id)&&
                window.displayed.All(c=>c.NumPages is >=60 and <=80&&c.TagIds!.Contains(4)),
                "desktop page bounds, creator, required and excluded tags");
            Check(wire.Calls.Count(s=>s.Contains("/tags/ids?"))<=1,"desktop labels requested in one batch");
            Click(Command(window.Body,"已筛选"));await Layout();
            Click(Find(window.OnlinePopup!.Child,"重置"));await Layout();
            Check(window.displayed.Length>=24,"reset restores loaded page");
            Click(Find(window.Body,"列表视图"));await window.Ready;await Layout();
            Check(!selection.Active,"unmounted items release selections");
            Check(Word(sample.JapaneseTitle!)!=null && Children<Border>(window.Body).Any(b=>AutomationProperties.GetName(b).StartsWith("作品语言 ")),
                "list displays language and selectable original title");
            await Until(()=>Children<Image>(window.Body).Count(i=>i.Source!=null)>=2);
            await Snapshot(window,"browse-list");
            Check(Find(window.Body,"收藏到官网 · #"+sample.Id).IsEnabled,"list cover exposes the same heart");
            await OpenRoute(window,Area.Detail,sample.Id);
            var heading=Word(sample.Title);
            selection.SelectAll(heading);await Layout();
            Check(ApplicationCommands.Copy.CanExecute(null,heading),"WPF copy command is enabled on a selected title");
            ApplicationCommands.Copy.Execute(null,heading);
            Check(copied.Last()==sample.Title,"WPF copy command returns complete title");
            Check(Children<Border>(window.Body).Any(b=>AutomationProperties.GetName(b).StartsWith("作品语言 ")),"detail shows localized language");
            await Until(()=>Children<Image>(window.Body).Count(i=>i.Source!=null)>=3);
            await Snapshot(window,"browse-detail");
            var tag=Word(demo.Detail(sample.Id).Tags.First(t=>t.Type=="artist").Name);
            selection.SelectAll(tag);
            Check(selection.Selected==tag.Text,"artist link is selectable without visiting the artist");
            Click(Find(window.Body,"评论"));await window.Ready;
            const string comment="这是独立演示环境中的一条示例评论。";
            await Until(()=>Children<TextBlock>(window.Body).Any(t=>t.Text==comment));
            selection.SelectAll(Word(comment));await Layout();
            Check(selection.Selected==comment,"comment body can be copied");
            string lines="一段可折行的示例文字。第二句可以跨行拖选，末尾仍然保留。";
            var wrapped=Word(comment);
            wrapped.Width=100;wrapped.TextWrapping=TextWrapping.Wrap;wrapped.Text=lines;await Layout();
            selection.Begin(wrapped,At(wrapped,2));selection.Extend(At(wrapped,18));selection.Finish();
            Check(selection.Selected==lines[2..18]&&selection.KeyDown(Key.Insert,ModifierKeys.Control,wrapped)&&copied.Last()==lines[2..18],
                "selection spans soft wraps and Ctrl+Insert preserves exact text");
            wrapped.Text=comment;
            Check(!selection.Active,"recycled or updated text invalidates an outstanding selection");
            static Card Data(params int[] ids)=>new(770011,"English display name","日文显示标题",TagIds:ids);
            Check(window.LanguageFor(Data(17249,29963,12227,29963))=="中文 / 英文","multiple languages without duplicates or translation marker");
            Check(window.LanguageFor(Data(17249))=="译本 · 语种未知"&&window.LanguageFor(Data())=="语言未知","no language inferred from title or translated marker");
            Check(window.LanguageFor(Data(6346))=="日文"&&window.LanguageFor(Data(168289))=="日文"&&window.LanguageFor(Data(165194))=="无文字","language aliases and textless edition");
            desk.Books.Labels[88622]=new("language","Korean");
            Check(window.LanguageFor(Data(88622))=="韩文","new language resolved through cached label");
            desk.Books.Labels[6346]=new("tag","test");
            Check(window.LanguageFor(Data(6346))=="语言未知","known non-language label wins over bundled catalog ID");
            desk.Books.Item(770011).Tags["language"]=["translated","english"];
            Check(window.LanguageFor(Data())=="英文","local detail supplies missing list metadata");
        }
        finally
        {
            window.Close();await Task.Delay(100);
            if(Directory.Exists(root))Directory.Delete(root,true);
        }
    }
}
