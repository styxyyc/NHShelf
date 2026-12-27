using System.IO;
using System.Diagnostics;
using System.Windows.Input;
using System.Windows.Documents;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using NativeShelf.Core;
using NativeShelf.UI;
using NativeShelf.Bookshelf;

namespace NativeChecks;

internal static partial class Program
{
    static async Task ThemeChecks()
    {
        var root = Fresh();
        var mock = new ReviewSource { DelayMs=2 };
        var desk = new Shelf(root,mock,true);
        var db = desk.Books;
        var pref = desk.Settings;
        db.Tracking.Automatic = false;
        pref.Preload = false;
        db.Theme = 1;
        db.Pick.Add(820065);
        db.Queue.Add(820061);
        db.Favorites.Add(820003);
        db.Save(root);
        var shell = Offscreen(new Session(desk,mock,true),new(Area.Latest));
        var smallNames = new[]{"经典","漫刊","夜航","海雾","极光","墨线"};
        async Task Done(int delay = 0)
        {
            await shell.Ready;
            if (delay > 0) await Task.Delay(delay);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            shell.UpdateLayout();
        }
        async Task Capture(string file)
        {
            await Done(file.EndsWith("light")||file.EndsWith("dark")?760:285);
            await Snapshot(shell,"theme-"+file);
            if(file.Length>2 && file[0] is >='0' and <='5' && file[1..] is "-light" or "-dark")
            {
                var target=shell.Layout;
                var bitmap=new RenderTargetBitmap((int)target.ActualWidth,(int)target.ActualHeight,96,96,PixelFormats.Pbgra32);
                bitmap.Render(target);
                double scale=540d/bitmap.PixelWidth;
                var encoder=new JpegBitmapEncoder{QualityLevel=92};
                encoder.Frames.Add(BitmapFrame.Create(new TransformedBitmap(bitmap,new ScaleTransform(scale,scale))));
                Directory.CreateDirectory("verification/samples");
                using var output=File.Create("verification/samples/sample-"+file+".jpg");
                encoder.Save(output);
            }
        }
        Button Named(string name)
        {
            shell.UpdateLayout();
            return Children<Button>(shell.Body).SingleOrDefault(x=>x.IsVisible && AutomationProperties.GetName(x)==name)
                ?? throw new Exception("Missing visible control: "+name);
        }
        void Tap(string name) => Click(Named(name));
        void Size(int width,int height) { shell.Width=width; shell.Height=height; shell.UpdateLayout(); }
        async Task ThemeInteractions()
        {
            Console.WriteLine($"MOTION WindowsAnimations={SystemParameters.ClientAreaAnimation}, highContrast={SystemParameters.HighContrast}, renderTier={RenderCapability.Tier>>16}");
            string[] ReadOtherState()
            {
                using var catalog=new NativeShelf.Bookshelf.Catalog(root);
                return catalog.Exec("SELECT value FROM settings WHERE id<>550 ORDER BY id")
                    .Concat(catalog.Exec("SELECT value FROM books ORDER BY id")).ToArray();
            }
            var otherState=ReadOtherState();
            var timings=new List<double>();
            int requests=mock.Requests;
            for (int n=0;n<24;n++)
            {
                var choice=Named("主题 · "+smallNames[(n+1)%6]);
                var clock=Stopwatch.StartNew();
                Click(choice); shell.UpdateLayout();
                timings.Add(clock.Elapsed.TotalMilliseconds);
            }
            timings.Sort();
            Console.WriteLine($"THEME_TIME warm fixture n={timings.Count} synchronous selection and layout median={timings[timings.Count/2]:F1}ms p95={timings[(int)(timings.Count*.95)]:F1}ms");
            Check(requests==mock.Requests && Design.StyleId==0 && db.Queue.Contains(820061) &&
                db.Pick.Contains(820065),"24 rapid theme changes make no requests or queue edits");

            Check(otherState.SequenceEqual(ReadOtherState()),
                "24 selections leave every byte of books and unrelated settings untouched");
            using (var block=new NativeShelf.Bookshelf.Catalog(root))
            {
                block.Exec("CREATE TRIGGER unavailable BEFORE INSERT ON settings WHEN NEW.id=550 BEGIN SELECT RAISE(ABORT,'test failed write'); END");
                Check(!desk.ChooseAppearance(appearance:3,theme:1) && db.Appearance==0 && Design.StyleId==0 && db.Theme==0 &&
                    Library.Load(root) is { Appearance:0, Theme:0 } && otherState.SequenceEqual(ReadOtherState()),
                    "storage failure rolls back both brightness and appearance without corrupting the library");
                block.Exec("DROP TRIGGER unavailable");
            }
            Tap("主题 · 极光");
            await OpenRoute(shell,Area.Latest);await Done(320);
            var grid=shell.activeTiles!;
            var viewer=Children<ScrollViewer>(shell.Body).Single(v=>v.Content==grid);
            int anchor = grid.Columns;
            viewer.ScrollToVerticalOffset(grid.RowTop(anchor)+25);
            await Done(70);
            double delta = viewer.VerticalOffset-grid.RowTop(anchor);
            Check(Math.Abs(delta-25)<2,"a real grid row is used as the scroll anchor");
            await OpenRoute(shell,Area.Settings);
            Tap("主题 · 墨线");
            shell.Travel(false);await Done(100);
            grid=shell.activeTiles!;
            viewer=Children<ScrollViewer>(shell.Body).Single(v=>v.Content==grid);
            double target=Math.Min(viewer.ScrollableHeight,grid.RowTop(anchor)+delta);
            var mark=grid.Bookmark(viewer.VerticalOffset);
            Check(grid.HeaderHeight==0 && Math.Abs(viewer.VerticalOffset-target)<2 && grid.OnScreen().Contains(anchor) &&
                mark.Index==anchor && Math.Abs(mark.Inset-delta)<2,
                "a shorter page clamps at the bottom and keeps the original book and requested pixel position");
            await OpenRoute(shell,Area.Settings);
            Tap("主题 · 夜航");
            shell.Travel(false);await Done(100);
            grid=shell.activeTiles!;
            viewer=Children<ScrollViewer>(shell.Body).Single(v=>v.Content==grid);
            Check(grid.HeaderHeight>0 && Math.Abs(viewer.VerticalOffset-grid.RowTop(anchor)-delta)<2,
                "adding a banner keeps the row and pixel position");
            viewer.ScrollToTop();await Done(75);
            var button=Named("横幅 · 查看详情");
            var original=button.TranslatePoint(new Point(),shell.Body);
            for(int k=0;k<10;k++)Tap("横幅下一部");
            await Done(25);
            Check(original==button.TranslatePoint(new Point(),shell.Body) && shell.CurrentRoute.Area==Area.Latest,
                "ten carousel turns keep the controls in place");
            await OpenRoute(shell,Area.Settings);
            Tap("主题 · 极光");
            await OpenRoute(shell,Area.Latest);await Done(310);
            var firstTile=shell.activeTiles!.Realized[0];
            var tileButton=Children<Button>(firstTile).First(b=>b.Content is Grid);
            var keyboard=new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(tileButton)!,Environment.TickCount,Key.Apps)
                {RoutedEvent=Keyboard.PreviewKeyDownEvent};
            tileButton.RaiseEvent(keyboard);
            await Done(280);
            var menu=Find(firstTile,"更多操作 · #820001").ContextMenu;
            Check(keyboard.Handled && menu is { IsOpen:true } && menu.Items.OfType<MenuItem>().Count()>6,
                "a keyboard context-menu key opens the real gallery commands");
            menu!.UpdateLayout();
            var commands=menu.Items.OfType<MenuItem>().ToArray();
            foreach(var action in commands)
            {
                var point=action.TranslatePoint(new Point(action.ActualWidth/2,action.ActualHeight/2),menu);
                if(point.Y<0||point.Y>menu.ActualHeight)continue;
                var under=menu.InputHitTest(point) as DependencyObject;
                Check(under!=null && (under==action || action.IsAncestorOf(under)) && action.ActualHeight>=24,
                    "menu command receives its center click · "+action.Header);
            }
            if(!SystemParameters.HighContrast)
                Check(commands.First().Foreground is SolidColorBrush brush && brush.Color==Design.Color(Design.Palette.Ink),
                    "native menu content uses the active foreground");
            var rendered=new RenderTargetBitmap((int)Math.Ceiling(menu.ActualWidth),(int)Math.Ceiling(menu.ActualHeight),96,96,PixelFormats.Pbgra32);
            rendered.Render(menu);
            var encoder=new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(rendered));
            using(var output=File.Create("verification/screens/theme-context.png")) encoder.Save(output);
            menu.IsOpen=false;
            await Done();
            var heart=Find(shell.Body,"收藏到官网 · #820001");
            var corner = heart.TranslatePoint(new Point(),shell.Body);
            mock.DelayMs=135;
            Click(heart);
            Check(desk.EditingFavorite(820001) && !heart.IsEnabled,"an in-flight favorite blocks duplicate clicks");
            await Until(()=>!desk.EditingFavorite(820001) && desk.HasFavorite(820001));
            Check(heart.IsEnabled && mock.SnapshotFavorites().Contains(820001) &&
                  heart.TranslatePoint(new Point(),shell.Body)==corner,"confirmed favorite keeps a stable hit target");
            var layer=AdornerLayer.GetAdornerLayer(heart);
            if(Design.Strength==3)
            {
                Check(layer?.GetAdorners(heart)?.Any(a=>!a.IsHitTestVisible)==true,
                    "enhanced confirmation draws an input-transparent pulse");
                await Snapshot(shell,"theme-pulse");
            }
            await Done(475);
            Check(layer?.GetAdorners(heart)?.Length is null or 0,"confirmation releases its adorner");
            mock.DelayMs=2;
            await OpenRoute(shell,Area.Settings);Tap("主题 · 墨线");
            var indicator=Named("主题 · 墨线");
            Check(Design.Strength==0 && !Children<Border>(indicator).Any(x=>x.RenderTransform.HasAnimatedProperties),
                "ink theme adds no feedback animation even on the active setting");
            await OpenRoute(shell,Area.Latest);
            Check(!shell.Main.HasAnimatedProperties,"motion off disables the page transition");
            var tile=shell.activeTiles!.Realized[1];
            var hit=Children<Button>(tile).First(b=>b.Content is Grid);
            hit.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice,Environment.TickCount){RoutedEvent=Mouse.MouseEnterEvent});
            Check(!Children<Border>(hit).Any(b=>b.HasAnimatedProperties||b.Background?.RelativeTransform?.HasAnimatedProperties==true),
                "motion off disables the interactive cover layers");
            hit.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice,Environment.TickCount){RoutedEvent=Mouse.MouseLeaveEvent});
            var second=Find(shell.Body,"收藏到官网 · #820002");
            Click(second);
            await Until(()=>!desk.EditingFavorite(820002) && desk.HasFavorite(820002));
            Check(AdornerLayer.GetAdornerLayer(second)?.GetAdorners(second)?.Length is null or 0 &&
                second.Content is FrameworkElement icon && !icon.RenderTransform.HasAnimatedProperties,
                "motion off uses the same favorite action with no overlay or scaling");
            await OpenRoute(shell,Area.Settings);Tap("主题 · 海雾");
            Tap("明暗模式 · 跟随系统");
            Check(db.Theme==2 && Design.StyleId==Design.Sea && desk.IsDark==AppIcons.SystemDark(),
                "system mode respects the chosen theme and the Windows app color setting");
            await OpenRoute(shell,Area.Latest);await Done(120);
            Check(shell.Seascape.IsVisible && shell.Seascape.IsHitTestVisible==false,
                "the seascape is decoration only");
            var visibleScene=shell.activeTiles!;
            var hero=Children<Grid>(shell.Body).Single(x=>x.IsVisible && AutomationProperties.GetName(x)=="首页横幅");
            var caption=Children<TextBlock>(hero).First(x=>x.Text.Contains("群山来信"));
            desk.ChooseAppearance(theme:1);
            var surface=shell.Sidebar.Background;
            var startColor=((SolidColorBrush)caption.Foreground).Color;
            desk.ChooseAppearance(theme:0);await Done();
            Check(shell.activeTiles==visibleScene && shell.Seascape.IsVisible &&
                startColor!=((SolidColorBrush)caption.Foreground).Color && !ReferenceEquals(surface,shell.Sidebar.Background) &&
                ((SolidColorBrush)caption.Foreground).Color==Design.Color(Design.Palette.Ink),
                "a live brightness change updates the visible pane, text and rail in place");
            var field=Children<TextBox>(shell.Body).Single(t=>AutomationProperties.GetName(t)=="筛选已加载作品");
            field.Text="not-in-demo-catalog";await Done();
            Check(shell.Seascape.IsVisible&&shell.displayed.Length==0 && !hero.IsVisible,"empty filter keeps the glass shell and removes the feature, not the empty state");
            field.Clear();await Done();
            Check(shell.Seascape.IsVisible&&shell.displayed.Length==24,"clearing a filter restores the scene and list");
            await OpenRoute(shell,Area.Management);
            Click(Command(desk,"界面主题与动效"));await Done();
            Check(shell.CurrentRoute.Area==Area.Settings && Named("主题 · 海雾").IsVisible,"storage appearance shortcut opens the real theme selector");
        }

        try
        {
            Check(db.Appearance==0 && db.Motion==0 && !db.CompactHome, "old libraries keep original appearance and controls");
            var invalid = JsonSerializer.Deserialize<Library>("""{"Appearance":999,"Motion":-9,"Theme":0}""")!;
            Check(invalid.Appearance==0 && invalid.Motion==0 && invalid.Theme==0,"unknown appearance id falls back without altering dark mode");
            db.Motion=1; db.CompactHome=true; db.Save(root); // Simulate a legacy 5.5 profile.
            shell.Show(); Size(1340,860); await Done(700);
            Check(shell.displayed.Length==24, "native theme test is using an isolated offline library");
            var ids=shell.displayed.Select(x=>x.Id).ToArray();
            for(int id=0; id<smallNames.Length; id++)
            {
                string name = smallNames[id];
                bool scene = id is >=1 and <=4;
                await OpenRoute(shell,Area.Settings);
                var form=shell.Body.Content;
                var field=Children<TextBox>(shell.Body).Single(x=>AutomationProperties.GetName(x)=="查找设置");
                var before=mock.Requests;
                Tap("主题 · "+name);
                Tap("明暗模式 · 浅色");
                int expected=SystemParameters.ClientAreaAnimation && !SystemParameters.HighContrast ? new[]{1,1,2,2,3,0}[id]:0;
                Check(Design.Strength==expected && !Children<Button>(shell.Body).Any(b=>
                    AutomationProperties.GetName(b).StartsWith("界面动效")||AutomationProperties.GetName(b).StartsWith("首页布局")),
                    name+" bundles its motion and layout, ignoring old overrides");
                await Done(35);
                Check(ReferenceEquals(shell.Body.Content,form) && field.IsVisible && mock.Requests==before,
                    name+" changes in place without navigation or transport");
                Check(Design.StyleId==id && db.Appearance==id && !Elements.IsDark && db.Theme==1 &&
                    db.Motion==1 && db.CompactHome && (string)AutomationProperties.GetItemStatus(Named("主题 · "+name))=="当前主题",
                    name+" preserves legacy data without exposing competing controls");
                await Capture($"settings-{id}");
                Tap("查看首页"); await Done();
                Check(shell.CurrentRoute.Area==Area.Latest && shell.activeTiles!=null, name+" opens its own home straight from settings");
                var tiles=shell.activeTiles!;
                await Done(125);
                Console.WriteLine($"Grid {tiles.Columns} columns, {tiles.Active} live, {tiles.OnScreen().Length} on screen, count {shell.displayed.Length}, same {ids.SequenceEqual(shell.displayed.Select(x=>x.Id))}");
                Check(shell.displayed.Select(x=>x.Id).SequenceEqual(ids) && tiles.Active >0 && tiles.Active<=tiles.OnScreen().Length+tiles.Columns,
                    name+" grid has identical results and at most one extra row at the top");
                bool stand = id==Design.Sea;
                var rail=shell.Sidebar;
                Check(Grid.GetColumn(rail)==new[]{0,1,0,1,2,0}[id] &&
                    Grid.GetRow(rail)==new[]{1,0,1,2,1,1}[id] && shell.Nav.Orientation==
                        (id is 1 or 3?Orientation.Horizontal:Orientation.Vertical),
                    name+" has its actual navigation in the designed position");
                Check((id==Design.Inkline)==Children<Grid>(shell.Body).Any(b=>b.IsVisible&&
                    AutomationProperties.GetName(b)=="作品检视栏") &&
                    tiles.Realized.Values.All(card=>Math.Abs(card.Width-tiles.Realized[0].Width)<.1),
                    name+" matches the inspector and uses equal card widths");
                Check((tiles.HeaderHeight>0)==(scene&&!stand) &&
                    Children<Grid>(shell.Body).Count(g=>g.IsVisible && AutomationProperties.GetName(g)=="首页横幅")== (scene?1:0),
                    name+" renders one in-flow banner or one separate glass stand as designed");
                await Capture($"{id}-light");
                Size(850,560);await Capture($"{id}-light-small");
                if(id is Design.Sea or Design.Night or Design.Aurora)
                {
                    var current=shell.activeTiles!;
                    var view=Children<ScrollViewer>(shell.Body).Single(v=>v.Content==current);
                    Check(current.RowTop(0)+current.Realized[0].ActualHeight<=view.ViewportHeight+1,
                        name+" keeps the compact banner and entire first card row in view");
                }
                Size(1920,1080);await Done(80);
                Check(tiles.Columns>=(id==Design.Paper?4:id==Design.Sea?7:8) && shell.displayed.Length==24,
                    name+" wide window preserves all books at the designed density");
                if (scene) await Capture($"{id}-wide");
                Size(1340,860);await Done(60);
                if(scene)
                {
                    Tap("横幅下一部"); await Done();
                    Tap("横幅 · 查看详情"); await Done();
                    Check(shell.CurrentRoute is { Area:Area.Detail } && shell.CurrentRoute.Id==ids[1], name+" switches the actual banner selection");
                    shell.Travel(false); await Done();
                    Check(!Children<Button>(shell.Body).Any(b=>AutomationProperties.GetName(b).EndsWith("首页横幅"))
                        && !pref.ListView,name+" has no independent banner switch");
                    var filter=Children<TextBox>(shell.Body).Single(t=>AutomationProperties.GetName(t)=="筛选已加载作品");
                    filter.Text="#"+ids[4]; await Done();
                    Check(shell.activeTiles!.HeaderHeight==0 && shell.displayed.Single().Id==ids[4],name+" no extra banner when filtering");
                    filter.Clear();await Done();
                }
                Click(Find(shell.Body,"列表视图")); await Done();
                Check(pref.ListView && shell.displayed.Length==24 && shell.activeTiles!.Columns==1,name+" list view");
                await OpenRoute(shell,Area.Settings);
                Tap("明暗模式 · 深色");await Done();
                Check(Elements.IsDark && db.Theme==0 && pref.ListView && db.Appearance==id && !pref.Preload,
                    name+" changing luminosity preserves the layout and reader options");
                await Capture($"settings-{id}-dark");
                await OpenRoute(shell,Area.Latest);
                if(id==3)await Capture("list");
                Click(Find(shell.Body,"网格视图"));await Done();
                await Capture($"{id}-dark");
                Size(850,560);await Done(50);
                Check(shell.IsCompact && shell.activeTiles!.Columns>=(id==Design.Paper?2:3) && shell.Sidebar.IsVisible, name+" small layout keeps navigation and grid");
                await Capture($"{id}-small");
                await OpenRoute(shell,Area.Settings);
                if(id==2)await Capture("settings-small");
                Check(Children<Button>(shell.Body).Count(b=>b.IsVisible && AutomationProperties.GetName(b).StartsWith("主题 · "))==6,
                    name+" all selectors exist at minimum window size");
                Size(1340,860);await Done();
                var persisted=Library.Load(root);
                Check(persisted.Appearance==id && persisted.Theme==0 && persisted.Pick.Contains(820065) &&
                    persisted.Queue.Contains(820061) && persisted.Favorites.Contains(820003),
                    name+" settings round trip with selections, queue and favorites intact");
            }
            await ThemeInteractions();
            await OpenRoute(shell,Area.Settings);
            Tap("主题 · 海雾");
            Tap("明暗模式 · 浅色");
            var query=Children<TextBox>(shell.Body).Single(t=>AutomationProperties.GetName(t)=="查找设置");
            query.Text="液态玻璃";await Done();
            Click(Find(shell.Body,"定位到 海雾主题"));await Done();
            Check(query.Text=="" && db.Appearance==Design.Sea,"settings search returns to the matching control");
            await OpenRoute(shell,Area.Detail,820001);await Capture("detail");
            await OpenRoute(shell,Area.Reader,820001);
            var reader=shell.Reader!;
            await Until(()=>reader.Displayed);
            reader.Jump(4); await Until(()=>reader.Displayed && reader.ConfirmedPage==4);
            await Capture("reader");
            await OpenRoute(shell,Area.Latest);await Capture("resume");
            Check(Buttons(shell.Body,"继续阅读 · ").Any(),"continue reading remains directly accessible");
            await OpenRoute(shell,Area.Settings);Tap("主题 · 经典");Tap("查看首页");await Done();
            Check(shell.activeTiles!.HeaderHeight==104 && pref.ResumeShelf,"classic theme preserves continue reading");
            Click(Command(shell.Body,"继续阅读 · "));await Done();
            await Until(()=>shell.Reader?.ConfirmedPage==4);
            Check(shell.CurrentRoute.Id==820001 && shell.Reader?.Page==4,"reader progress survives a real switch to another theme");

            await OpenRoute(shell,Area.Latest);
            var grid=shell.activeTiles!;
            var viewer=Children<ScrollViewer>(shell.Body).Single(v=>v.Content==grid);
            viewer.ScrollToVerticalOffset(grid.RowTop(grid.Columns)+17);
            await Done(80);
            shell.ToggleBookmark();
            var mark=pref.Bookmarks.Single(m=>m.Route.Area==Area.Latest);
            Check(mark.HomeHeader==104,"bookmarks retain the home strip height independently of the book grid");
            shell.Close();
            var recent=Library.Load(root).ReaderState.Options;
            var saved=recent.OpenTabs.Single(m=>m.Route.Area==Area.Latest);
            Check(saved.HomeHeader==mark.HomeHeader && Math.Abs(mark.Offset-saved.Offset)<1,
                "closing saves the same header-aware anchor for restored tabs");
            var nextMock=new ReviewSource{DelayMs=1};
            string folder=Path.Combine(root,"restore");
            var fixture=Library.Load(folder);
            fixture.Appearance=Design.Night;
            fixture.Theme=0;
            fixture.RestoreTabs=true;
            fixture.ReaderState.Options.OpenTabs=[saved];
            fixture.Save(folder);
            var loaded=new Shelf(folder,nextMock,true);
            var restored=Offscreen(new Session(loaded,nextMock,true));
            try
            {
                restored.Width=1340;restored.Height=860;restored.Show();
                await restored.Ready;
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                restored.UpdateLayout();
                var other=restored.activeTiles!;
                var actual=Children<ScrollViewer>(restored.Body).Single(v=>v.Content==other);
                int restoredIndex=Array.FindIndex(restored.displayed,c=>c.Id==saved.AnchorBook);
                Check(other.HeaderHeight>104 && restoredIndex>=0 && Math.Abs(actual.VerticalOffset-other.RowTop(restoredIndex)-17)<2,
                    "restored tabs preserve the actual anchor book and pixel offset across layouts");
            }
            finally { if(restored.IsVisible)restored.Close(); }
        }
        finally
        {
            if(shell.IsVisible)shell.Close();
            if(Directory.Exists(root))Directory.Delete(root,true);
        }
    }
}
