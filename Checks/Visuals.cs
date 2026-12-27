using NativeShelf.Bookshelf;
using NativeShelf.Core;
using NativeShelf.UI;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace NativeChecks;

internal static partial class Program
{
    // Offline footage comes from the WPF visual tree. Do not capture a monitor
    // or move the system cursor, including when testing press and release.
    static async Task Visuals()
    {
        string root=Fresh();
        var mock=new ReviewSource{DelayMs=2};
        var desk=new Shelf(root,mock,true);
        desk.Settings.Preload=false;
        desk.Books.Tracking.Automatic=false;
        desk.Books.Theme=1;
        desk.Books.Motion=1;desk.Books.CompactHome=true;
        desk.Books.Queue.Add(820062);
        desk.Books.Pick.Add(820066);
        desk.Books.Save(root);
        var shell=Offscreen(new Session(desk,mock,true),new(Area.Latest));
        var output=Directory.CreateDirectory("verification/frames").FullName;
        var identities=new HashSet<string>();
        Button Named(string name)=>Children<Button>(shell.Body).First(x=>x.IsVisible && AutomationProperties.GetName(x)==name);
        void Tap(string name)=>Click(Named(name));
        async Task Rest(int n=70)
        {
            await shell.Ready;
            if(n>0)await Task.Delay(n);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            shell.UpdateLayout();
        }
        static void Enter(UIElement target,bool leave=false) =>
            target.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice,Environment.TickCount)
                {RoutedEvent=leave?Mouse.MouseLeaveEvent:Mouse.MouseEnterEvent});
        static int[] ImagePixels(Border pane)
        {
            var map=(BitmapSource)((ImageBrush)pane.Background).ImageSource;
            var buffer=new int[map.PixelHeight*map.PixelWidth];
            map.CopyPixels(buffer,map.PixelWidth*4,0);
            return buffer;
        }
        async Task Record(string name, FrameworkElement window,Action<int> step,int frames=27,int delay=30,int limit=1030)
        {
            var shots=new List<(long Ms,BitmapSource Bitmap)>();
            double scale=Math.Min(1,limit/window.ActualWidth);
            int w=(int)(window.ActualWidth*scale),h=(int)(window.ActualHeight*scale);
            var watch=Stopwatch.StartNew();
            for(int i=0;i<frames;i++)
            {
                step(i);
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                shell.UpdateLayout();
                long t=watch.ElapsedMilliseconds;
                var shot=new RenderTargetBitmap(w,h,96,96,PixelFormats.Pbgra32);
                var crop=new DrawingVisual();
                using(var draw=crop.RenderOpen())
                {
                    var p=window.TranslatePoint(new Point(),shell.Layout);
                    var projection=new VisualBrush(shell.Layout){ViewboxUnits=BrushMappingMode.Absolute,
                        Viewbox=new Rect(p,window.RenderSize), Stretch=Stretch.Fill};
                    draw.DrawRectangle(projection,null,new Rect(0,0,w,h));
                }
                shot.Render(crop);
                shot.Freeze();
                shots.Add((t,shot));
                await Task.Delay(delay);
            }
            int id=0;
            if(Design.Strength>0||name=="ink")
            {
                int[] Read(BitmapSource shot)
                {
                    var sample=new int[w*h];shot.CopyPixels(sample,w*4,0);return sample;
                }
                var before=Read(shots[0].Bitmap);
                var altered=shots.Skip(1).Any(s=>!Read(s.Bitmap).SequenceEqual(before));
                Check(before.Count(value=>(value & 0xffffff)!=0)>before.Length/2 && altered,
                    name+" capture contains the native surface and changes across frames");
            }
            foreach(var (_,frame) in shots)
            {
                var jpg=new JpegBitmapEncoder{QualityLevel=91};
                jpg.Frames.Add(BitmapFrame.Create(frame));
                using var dest=File.Create(Path.Combine(output,$"{name}-{id++:D2}.jpg"));
                jpg.Save(dest);
            }
            File.WriteAllText(Path.Combine(output,name+".json"),System.Text.Json.JsonSerializer.Serialize(shots.Select(s=>s.Ms)));
            Console.WriteLine($"CAPTURE {name} {w}x{h} {shots.Count} frames span={shots[^1].Ms} ms");
        }
        try
        {
            shell.Show();shell.Width=1340;shell.Height=860;
            await Rest(530);
            var ids=shell.displayed.Select(x=>x.Id).ToArray();
            for(int id=0;id<6;id++)
            {
                await OpenRoute(shell,Area.Settings);
                Tap("主题 · "+Design.Styles[id].Name);
                Tap(id is Design.Night or Design.Aurora?"明暗模式 · 深色":"明暗模式 · 浅色");
                await Rest(80);
                var previews=Children<Button>(shell.Body).Where(b=>AutomationProperties.GetName(b).StartsWith("主题 · ")).ToArray();
                Check(previews.Length==6 && previews.All(b=>Children<Image>(b).Any(v=>v.Source is BitmapSource {PixelWidth:>=480})),
                    $"style {id} uses six genuine offline captures in the settings cards");
                Tap("查看首页");await Rest(820);
                var tiles=shell.activeTiles!;
                var nav=shell.Sidebar.TranslatePoint(new Point(),shell.Layout);
                var first=tiles.Realized[0];
                string key=$"{Math.Round(nav.X)}:{Math.Round(nav.Y)}:{Math.Round(shell.Sidebar.ActualWidth)}:{tiles.Columns}:{tiles.HeaderHeight}:{Math.Round(first.ActualWidth)}";
                Check(identities.Add(key) && shell.displayed.Select(x=>x.Id).SequenceEqual(ids),
                    $"home {id} has distinct geometry {key} with identical IDs");
                var firstButton=Children<Button>(first).First(b=>b.Content is Grid);
                var origin=firstButton.TranslatePoint(new Point(),shell.Layout);
                if(id==Design.Classic)
                {
                    var heart=Find(shell.Body,"收藏到官网 · #820001");
                    await Record("classic",shell.Layout,i=>{ if(i==3)Click(heart); if(i==14){ Answer(shell,"取消官网收藏","确认移除"); Click(heart); } },23,40);
                    await Until(()=>!desk.EditingFavorite(820001));
                    Check(!desk.HasFavorite(820001),"classic double action returns to initial favorite state");
                }
                if(id==Design.Paper)
                {
                    await Record("comic",shell.Layout,i=>
                    {
                        if(i==2)Enter(firstButton);
                        if(i==8)Tap("横幅下一部");
                        if(i==14)Enter(firstButton,true);
                        if(i==17)Tap("横幅下一部");
                    });
                    Check(Children<TextBlock>(shell.Body).Any(t=>t.Text.StartsWith("PICK   03")),"comic strip responds to two forward commands");
                }
                if(id==Design.Night)
                {
                    var choices=Children<Button>(shell.Body).Where(b=>AutomationProperties.GetName(b).StartsWith("放映位 · ")).ToArray();
                    Check(choices.Length==5,"night has five direct selectors");
                    await Record("night",shell.Layout,i=>{if(i==2)Click(choices[3]);if(i==23)Click(choices[4]);},45);
                    Check(AutomationProperties.GetItemStatus(choices[4])=="当前作品","night direct selection reaches requested cover");
                }
                if(id==Design.Sea && !SystemParameters.HighContrast)
                {
                    var stand=Children<Grid>(shell.Body).Single(g=>g.IsVisible && AutomationProperties.GetName(g)=="首页横幅");
                    var surface=stand.Children.OfType<Border>().First(b=>LiquidGlass.On(b)!=null);
                    var lens=LiquidGlass.On(surface)!;
                    Check(lens.Ready && LiquidGlass.On(shell.Sidebar)!.Ready && LiquidGlass.On(shell.TitleBar)!.Ready &&
                        !shell.PagePlate.IsVisible && lens.MaxBend>25,"stand, dock and title use registered optics with a clear home background");
                    var original=ImagePixels(surface);
                    double originalWidth=shell.Width;
                    int priorPaints=lens.PaintCount;
                    foreach(int offset in new[]{12,43,16,47,31,58})
                    {
                        shell.Width=originalWidth+offset;
                        shell.UpdateLayout();
                    }
                    await Rest(260);
                    Check(lens.Ready && lens.PaintCount>priorPaints && !original.SequenceEqual(ImagePixels(surface)),
                          "coalesced size changes redraw the glass at its final crop");
                    shell.Width=originalWidth;await Rest(260);
                    Check(lens.Ready && original.SequenceEqual(ImagePixels(surface)),
                          "restoring the window restores the exact original glass crop");
                    if(Design.Strength>0)
                    {
                        var at=new Point(surface.ActualWidth*.63,surface.ActualHeight*.82);
                        int requests=mock.Requests;
                        lens.Track(at,true);await Rest(215);
                        var active=ImagePixels(surface);
                        int changed=active.Where((c,i)=>c!=original[i]).Count();
                        Check(changed>1000 && changed<active.Length*.35 && lens.Intensity>1 && requests==mock.Requests,
                            $"press changes {changed}/{active.Length} pixels inside a bounded patch without I/O");
                        lens.Off();await Rest(390);
                        Check(original.SequenceEqual(ImagePixels(surface)), "releasing the lens restores the exact original pixels");
                        int stable=lens.PaintCount;
                        await Rest(180);
                        Check(stable==lens.PaintCount,"stationary glass consumes no animation frames");
                        await Record("refraction",stand,i=>
                        {
                            if(i>=2 && i<24)lens.Track(new Point(34+11*i,surface.ActualHeight*.64),i>=8 && i<=17);
                            if(i==24)lens.Off();
                        },34,35);
                        await Rest(260);
                        Check(original.SequenceEqual(ImagePixels(surface)),"a moving lens leaves no stale pixels");
                    }
                    var control=Named("展台作品 4");
                    Click(control);await Rest(230);
                    Check(Children<TextBlock>(stand).Any(x=>x.Text=="#"+ids[3]),"fourth glass stop uses the fourth result");
                    await Record("sea",shell.Layout,i=>
                    {
                        if(i==2)Tap("横幅下一部");
                        if(i>=5&&i<21)lens.Track(new Point(28+12*i,surface.ActualHeight*.64),i>=9&&i<17);
                        if(i==21)lens.Off();
                    },30,37);
                    await Rest(250);
                    var oldScene=shell.Seascape.Background;
                    shell.Seascape.Background=Scenes.Backdrop(Design.Sea,true);
                    shell.Seascape.InvalidateArrange();await Rest(180);
                    Check(!original.SequenceEqual(ImagePixels(surface)),"a different embedded photograph invalidates the glass crop");
                    shell.Seascape.Background=oldScene;
                    shell.Seascape.InvalidateArrange();await Rest(135);
                    Check(original.SequenceEqual(ImagePixels(surface)),"changing the source rebuilds and restores a matching crop");
                }
                if(id==Design.Aurora)
                {
                    int c=tiles.Columns;
                    Check(tiles.Realized.Count>=2*c && tiles.Realized.All(p=>
                        p.Value.Width==tiles.Realized[0].Width && p.Value.Height==tiles.Realized[0].Height &&
                        Canvas.GetLeft(p.Value)==Canvas.GetLeft(tiles.Realized[p.Key%c])),
                        "aurora keeps every cover the same size and the columns aligned from row to row");
                    var list=Children<Button>(shell.Body).Where(b=>AutomationProperties.GetName(b).StartsWith("切换展位 · ")).ToArray();
                    Check(list.Length==5,"aurora includes five direct actions");
                    await Record("aurora",shell.Layout,i=>
                    {
                        if(i==2)Click(list[2]);
                        if(i==10)Click(list[3]);
                        if(i==19)Click(list[4]);
                    },30,37);
                    Check(AutomationProperties.GetItemStatus(list[4])=="当前作品","aurora selects the correct card from the set");
                }
                if(id==Design.Inkline)
                {
                    var info=Children<Grid>(shell.Body).Single(g=>g.IsVisible && AutomationProperties.GetName(g)=="作品检视栏");
                    bool Shows(int i)=>Children<TextBlock>(info).Any(t=>t.Text=="#"+ids[i]);
                    Enter(tiles.Realized[2]);
                    Check(Shows(2),"pointer inspects the corresponding book");
                    Tap("锁定当前作品"); Enter(tiles.Realized[3]);
                    Check(Shows(2),"locked inspector ignores hover");
                    Tap("解除检视锁定"); Enter(tiles.Realized[3]);
                    Check(Shows(3),"unlocked inspector resumes pointer tracking");
                    await Record("ink",shell.Layout,i=>
                    {
                        if(i==3)Enter(tiles.Realized[0]);
                        if(i==7)Enter(tiles.Realized[1]);
                        if(i==10)Tap("锁定当前作品");
                        if(i==14)Enter(tiles.Realized[4]);
                        if(i==18)Tap("解除检视锁定");
                        if(i==20)Enter(tiles.Realized[4]);
                    },25,65);
                    Check(Shows(4)&&Design.Strength==0,"inspector commits instantly without animation");
                }
                Check(firstButton.TranslatePoint(new Point(),shell.Layout)==origin && firstButton.IsVisible,
                    $"style {id} leaves the real book hit target fixed throughout interaction");
                if(id==Design.Sea)
                {
                    var more=Children<Button>(shell.Nav).First(b=>AutomationProperties.GetName(b)=="今日热门");
                    await Record("dock",shell.Sidebar,i=>
                    {
                        if(i==3)Click(more);
                        if(i==17)Click(Children<Button>(shell.Nav).First(b=>AutomationProperties.GetName(b)=="设置"));
                    },33,37);
                    await Rest(280);
                    var selected=Children<Button>(shell.Nav).First(b=>AutomationProperties.GetItemStatus(b)=="当前页面");
                    Check(shell.DockPill.IsVisible && Math.Abs(selected.TranslatePoint(new Point(2,0),shell.IndicatorPlane).X-
                        Canvas.GetLeft(shell.DockPill))<2 && !shell.DockPill.IsHitTestVisible,
                        "dock pill ends at selected command and never intercepts input");
                    await OpenRoute(shell,Area.Latest);await Rest(340);
                }
                var grid=shell.activeTiles!;
                int spot=id==Design.Aurora?2*grid.Columns-1:1;
                var tile=grid.Realized[spot];
                Click(Children<Button>(tile).First(b=>b.Content is Grid));
                await Rest(120);
                Check(shell.CurrentRoute.Area==Area.Detail && shell.CurrentRoute.Id==ids[spot],
                    $"theme {id} opens the exact book represented by the native tile");
                await OpenRoute(shell,Area.Reader,ids[spot]);
                await Until(()=>shell.Reader?.Displayed==true);
                var reader=shell.Reader!;
                reader.Jump(3);await Until(()=>reader.ConfirmedPage==3);
                reader.ToggleTools();await Rest(115);
                Check(!reader.ControlsShown && reader.ConfirmedPage==3 &&
                    !Children<Button>(reader.Root).Any(b=>b.IsVisible && (b.ToolTip as string)=="单页"),
                    $"theme {id} removes all reading mode buttons with H without changing the page");
                reader.ToggleTools();await Rest(120);
                Check(reader.ControlsShown && Find(reader.Root,"单页").IsVisible && reader.ConfirmedPage==3,
                    $"theme {id} restores the reader controls on the same page");
                desk.Settings.ResumeShelf=false;
            }
            Check(desk.Books.Queue.Contains(820062)&&desk.Books.Pick.Contains(820066),
                "exercising all layouts leaves queue and selections intact");
        }
        finally
        {
            if(shell.IsVisible)shell.Close();
            if(Directory.Exists(root))Directory.Delete(root,true);
        }
    }
}
