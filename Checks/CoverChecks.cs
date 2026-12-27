using NativeShelf.Core;
using NativeShelf.Bookshelf;
using NativeShelf.UI;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace NativeChecks;

internal static partial class Program
{
    static async Task CoverChecks()
    {
        string folder=Fresh();
        var source=new ReviewSource{DelayMs=1};
        source.Favorites.UnionWith(Enumerable.Range(820025,42));
        var desk=new Shelf(folder,source,true);
        var db=desk.Books;
        db.Theme=1;db.Tracking.Automatic=false;
        desk.Settings.Preload=false;
        db.ReaderState.Paged=false;
        foreach(int id in Enumerable.Range(820001,68))
        {
            var sample=ReviewSource.Sample(id);
            db.Items[id]=Example(id,sample.EnglishTitle,"Tide Press");db.Items[id].Cover=sample.Thumbnail;
        }
        db.Pick=[820056,820057,820058];db.Queue=[820059];db.Favorites=[.. source.Favorites];
        db.Save(folder);
        var shell=Offscreen(new Session(desk,source,true),new(Area.Latest));
        Shell.CoverTools Bar()=>shell.CurrentCoverTools??throw new Exception("No size strip on "+shell.CurrentRoute.Area);
        Button ButtonIn(DependencyObject host,string label)=>Children<Button>(host).First(b=>b.IsVisible && AutomationProperties.GetName(b)==label);
        void Hit(string command)=>Click(ButtonIn(Bar().Root,command));
        ScrollViewer Viewer(Tiles tiles)=>Children<ScrollViewer>(shell.Layout).Single(v=>v.Content==tiles);
        async Task Settle(int time=0)
        {
            await shell.Ready;
            if(time!=0)await Task.Delay(time);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            shell.UpdateLayout();
        }
        async Task Size(int w,int h){shell.Width=w;shell.Height=h;await Settle(35);}
        int targets=0;
        void Audit(FrameworkElement group,string label)
        {
            foreach(var c in Children<Control>(group).Where(c=>c.IsVisible && c.IsEnabled && c.IsHitTestVisible &&
                c is Button or Slider && c.Opacity>0))
            {
                Point center=c.TranslatePoint(new Point(c.ActualWidth/2,c.ActualHeight/2),shell.Layout);
                var hit=shell.Layout.InputHitTest(center) as DependencyObject;
                var origin=c.TranslatePoint(new Point(),shell.Layout);
                if(origin.X< -1 || origin.X+c.ActualWidth>shell.Layout.ActualWidth+1 || c.ActualWidth<8 || hit==null ||
                   (hit!=c && !c.IsAncestorOf(hit)))throw new Exception($"Control obscured: {label} {c.GetType().Name} {AutomationProperties.GetName(c)} ({c.ActualWidth}x{c.ActualHeight}) at {center}, {hit}");
                targets++;
            }
        }
        var reflowTimes=new List<double>();
        var widths=new List<string>{"Style,View,Window,Level,Columns,CardWidth,CardHeight"};
        try
        {
            var sceneFolder=Directory.CreateDirectory(Path.Combine(folder,"Scenes")).FullName;
            var photoFile=Path.Combine(sceneFolder,"day.jpg");
            Check(Scenes.LocalPhoto(folder,"day",800)==null,"no custom photograph falls back to the embedded scene");
            File.WriteAllBytes(photoFile,[255,216,..new byte[600]]);
            Check(Scenes.LocalPhoto(folder,"day",800)==null,"an invalid local photograph is ignored");
            using(var stream=typeof(Scenes).Assembly.GetManifestResourceStream("NHShelf.Scenes.day.jpg")!)
            using(var file=File.Create(photoFile))stream.CopyTo(file);
            Check(Scenes.LocalPhoto(folder,"day",800) is { PixelWidth:800,IsFrozen:true } &&
                Scenes.LocalPhoto(folder,"../day",800)==null,"only named local JPEGs can replace a photograph");
            File.Delete(photoFile);
            shell.Show();await Size(1340,860);await Settle(640);
            var tiles=shell.activeTiles!;var viewer=Viewer(tiles);
            var one=tiles.Realized[0];var image=Children<Image>(one).First();
            var cached=image.Source;
            int requests=source.Requests;
            var original=shell.displayed;
            var slider=Children<Slider>(Bar().Root).Single();
            Check(slider.IsVisible && slider.ActualWidth>=60 && cached!=null,"default desktop presents an inline slider above loaded covers");
            Bar().BeginDrag();Bar().MoveTo(slider.ActualWidth);await Settle(50);
            Check(Bar().Level==4 && Library.Load(folder).CardWidth==180 && db.CardWidth==180 && tiles.Columns<6,
                "drag previews large covers before writing anything to disk");
            Check(ReferenceEquals(tiles.Realized[0],one) && ReferenceEquals(Children<Image>(one).First().Source,cached)
                && source.Requests==requests && ReferenceEquals(original,shell.displayed),
                "larger covers preserve decoded images, controls, backing array and catalog traffic");
            Bar().EndDrag();
            Check(Library.Load(folder).CardWidth==265,"release stores the selected width");
            Hit("还原标准封面");await Settle();
            using(var block=new NativeShelf.Bookshelf.Catalog(folder))
            {
                block.Exec("CREATE TRIGGER unavailable BEFORE UPDATE ON settings WHEN NEW.id=1 BEGIN SELECT RAISE(ABORT,'write blocked'); END");
                Hit("放大封面");await Settle();
                Check(db.CardWidth==180 && Bar().Level==2 && Library.Load(folder).CardWidth==180 && tiles.Columns==6,
                    "read-only settings restore both layout and slider");
                block.Exec("DROP TRIGGER unavailable");
            }
            double initial=tiles.RowTop(6)+19;
            viewer.ScrollToVerticalOffset(initial);await Settle();
            Hit("放大封面");await Settle();Hit("放大封面");await Settle();Hit("缩小封面");await Settle();
            Check(Math.Abs(viewer.VerticalOffset-tiles.RowTop(6)-19)<1.5,"multi-step resize keeps the initial row anchor");
            Hit("列表视图");await Settle();
            Check(ReferenceEquals(shell.activeTiles,tiles) && Viewer(tiles)==viewer && ReferenceEquals(shell.displayed,original)
                && tiles.Columns==1 && Math.Abs(viewer.VerticalOffset-tiles.RowTop(6)-19)<1.5,
                "list view changes in place at the previous book without navigation");
            Hit("网格视图");Hit("还原标准封面");await Settle();
            Check(Math.Abs(viewer.VerticalOffset-initial)<1.5 && db.Queue.SequenceEqual(new[]{820059})
                && db.Pick.SequenceEqual(new[]{820056,820057,820058}),"returning to the original scale restores the offset, picks and queue");
            viewer.ScrollToTop();await Settle();
            var ui=Bar();
            ui.Wheel(40);ui.Wheel(40);
            Check(ui.Level==2,"partial precision wheel input is accumulated");
            ui.Wheel(40);await Settle();
            Check(ui.Level==3 && ui.Shortcut(Key.NumPad0,ModifierKeys.Control) && ui.Level==2 &&
                !ui.Shortcut(Key.OemPlus,ModifierKeys.Alt),"Ctrl wheel and numeric reset leave unrelated combinations alone");
            Hit("缩小封面");await Settle();
            await OpenRoute(shell,Area.Settings);
            Check(Bar().Level==1 && Children<Slider>(Bar().Root).Single().Value==1,"settings reflects a live change made in the catalog");
            Bar().SetLevel(4);
            await OpenRoute(shell,Area.Latest); await Settle();
            Check(Bar().Level==4 && shell.activeTiles!.Columns<6,"settings immediately applies to the actual home page");
            Hit("还原标准封面");
            for(int style=0;style<6;style++)
            {
                await OpenRoute(shell,Area.Settings);
                Click(ButtonIn(shell.Body,"主题 · "+Design.Styles[style].Name));
                Click(ButtonIn(shell.Body,style is 2 or 4?"明暗模式 · 深色":"明暗模式 · 浅色"));
                await OpenRoute(shell,Area.Latest);await Settle(280);
                var grid=shell.activeTiles!;
                if(Design.Strength>=2 && SystemParameters.WheelScrollLines is >0 and <=8)
                {
                    var scroll=Viewer(grid);
                    bool Spin(int delta)
                    {
                        var args=new MouseWheelEventArgs(Mouse.PrimaryDevice,Environment.TickCount,delta)
                            {RoutedEvent=Mouse.PreviewMouseWheelEvent};
                        scroll.RaiseEvent(args);
                        return args.Handled;
                    }
                    int traffic=source.Requests;
                    double tick=SystemParameters.WheelScrollLines*16;
                    Check(!Spin(-25) && Spin(-120) && Spin(-120),style+" wheel retains native precision input and merges two full steps");
                    await Settle(270);
                    Check(Math.Abs(scroll.VerticalOffset-2*tick)<=1,style+" reaches both wheel targets exactly, actual "+scroll.VerticalOffset);
                    Spin(-120);Spin(120);await Settle(260);
                    Check(Math.Abs(scroll.VerticalOffset-tick)<=1,style+" reversing starts at the visible position");
                    Spin(-120);Hit("放大封面");await Settle();
                    double stopped=scroll.VerticalOffset;await Settle(230);
                    Check(Math.Abs(scroll.VerticalOffset-stopped)<1 && source.Requests==traffic && shell.displayed.Length==24,
                        style+" resizing stops motion without pagination or navigation");
                    Hit("还原标准封面");scroll.ScrollToTop();await Settle();
                }
                var beforeResize=shell.displayed;
                foreach(var (w,h) in new[]{(850,560),(1080,655),(1340,860),(1920,1080)})
                {
                    await Size(w,h);var data=shell.displayed;var v=Viewer(grid);
                    if(!ReferenceEquals(beforeResize,data))throw new Exception("Resizing rebuilt the catalog "+style+" "+w);
                    v.ScrollToTop();await Settle();
                    foreach(bool list in new[]{false,true})
                    {
                        if(list!=Bar().List)Hit(list?"列表视图":"网格视图");
                        await Settle(90);
                        var geometry=new HashSet<string>();
                        double before=0;
                        for(int level=0;level<5;level++)
                        {
                            string label=$"{style} {(list?"list":"grid")} {w} level {level}";
                            var clock=Stopwatch.StartNew();
                            Bar().SetLevel(level);await Settle();
                            reflowTimes.Add(clock.Elapsed.TotalMilliseconds);
                            if(!grid.Realized.ContainsKey(0))throw new Exception(label+" moved off first book, y="+v.VerticalOffset);
                            var card=grid.Realized[0];
                            widths.Add($"{style},{(list?"list":"grid")},{w},{level},{grid.Columns},{card.ActualWidth},{card.ActualHeight}");
                            geometry.Add($"{grid.Columns}/{card.ActualWidth}/{card.ActualHeight}");
                            if(card.ActualHeight<=before)throw new Exception("Non-increasing height "+label+" "+before+" -> "+card.ActualHeight);
                            before=card.ActualHeight;
                            foreach(var (index,cell) in grid.Realized)
                            {
                                if(cell.ActualWidth!=card.ActualWidth || cell.ActualHeight!=card.ActualHeight ||
                                    Canvas.GetLeft(cell)!=Canvas.GetLeft(grid.Realized[index%grid.Columns]))
                                    throw new Exception("Unequal or misaligned cover "+label+" index "+index);
                            }
                            Audit(Bar().Root,label);
                            if(card.TranslatePoint(new Point(),v).Y+card.ActualHeight<v.ViewportHeight-1)
                                Audit(card,label);
                            if(w==1340 ||
                                w==850 && !list && (style==Design.Aurora || level is 0 or 4))
                            {
                                await Settle(230);
                                await Snapshot(shell,$"cover-{style}-{w}-{(list?"list":"grid")}-{level}");
                            }
                            if(!ReferenceEquals(grid,shell.activeTiles)||!ReferenceEquals(data,shell.displayed)||
                               db.CardWidth!=CoverSizes.Widths[level]||v.VerticalOffset!=0)throw new Exception($"Changed content at {label}, grid={ReferenceEquals(grid,shell.activeTiles)}, data={ReferenceEquals(data,shell.displayed)}, saved={db.CardWidth}, offset={v.VerticalOffset}");
                        }
                        Check(geometry.Count==5,$"{style} at {w}, list={list}, five distinct cover layouts and all 24 books retained");
                    }
                    Hit("网格视图");Hit("还原标准封面");await Settle();
                }
                await Size(1340,860);
            }
            await OpenRoute(shell,Area.Settings);
            Click(ButtonIn(shell.Body,"主题 · 经典"));Click(ButtonIn(shell.Body,"明暗模式 · 浅色"));
            await OpenRoute(shell,Area.Collection);
            await Until(()=>desk.CurrentTiles?.Active>0 && desk.ShownIds.Length>=24);
            await Settle(200);var shelf=desk.CurrentTiles!;var ids=desk.ShownIds;var scroller=Viewer(shelf);
            var y=shelf.RowTop(shelf.Columns)+11;
            scroller.ScrollToVerticalOffset(y);await Settle();
            int held=shelf.FirstVisible;
            Hit("放大封面");await Settle();Hit("列表视图");await Settle();
            Check(desk.CurrentTiles==shelf && desk.ShownIds.SequenceEqual(ids) && Math.Abs(scroller.VerticalOffset-shelf.RowTop(held)-11)<2,
                "collection preserves the same row and uses the same viewer during size and mode changes");
            Hit("网格视图");Hit("还原标准封面");await Settle();
            Check(Math.Abs(scroller.VerticalOffset-y)<2,"collection returns to the original sub-row offset");
            foreach(var area in new[]{Area.Selected,Area.Archive,Area.VisitLog,Area.Saved,Area.History,Area.Downloads,Area.Hot,Area.Search,Area.Related})
            {
                if(area==Area.Search)shell.Go(new(Area.Search,"language:english"));
                else await OpenRoute(shell,area,area==Area.Related?820001:0);
                await Settle(65);
                int expected=Bar().Level==2?3:2;Bar().SetLevel(expected);await Settle();
                Check(db.CardWidth==CoverSizes.Widths[expected] && Bar().Level==expected,area+" supports persistent sizing even when empty");
            }
            await OpenRoute(shell,Area.Detail,820001);await Settle();
            Click(Command(shell.Body,"相似作品"));await Settle(200);
            Check(shell.CurrentCoverTools is not null && Bar().Root.IsVisible,"related works in details share cover preferences");
            Bar().SetLevel(4);await Settle();
            await OpenRoute(shell,Area.Reader,820001);await Until(()=>shell.Reader?.Displayed==true);
            Check(shell.CurrentCoverTools==null,"reader does not install a cover shortcut handler");
            await OpenRoute(shell,Area.Queue);await Settle(100);
            Check(shell.CurrentCoverTools==null && db.Queue.SequenceEqual(new[]{820059}) && db.Pick.SequenceEqual(new[]{820056,820057,820058}),
                "queue does not resize or lose previously selected titles");
            Check(Library.Load(folder).CardWidth==265,"last choice survives page changes and reload");
            reflowTimes.Sort();
            Console.WriteLine($"SIZE_PERF n={reflowTimes.Count} median={reflowTimes[reflowTimes.Count/2]:F1}ms p95={reflowTimes[(int)(reflowTimes.Count*.95)]:F1}ms");
            Console.WriteLine($"HIT_TARGETS {targets}");
        }
        finally
        {
            File.WriteAllLines("verification/cover-sizes.csv",widths);
            if(shell.IsVisible)shell.Close();
            if(Directory.Exists(folder))Directory.Delete(folder,true);
        }
    }
}
