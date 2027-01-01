using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System.Collections.ObjectModel;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;
using Api=NativeShelf.Core;
namespace Shelf;

public sealed partial class Main
{
    static async Task<byte[]> SampleArt(int id){
        const int w=240,h=340;
        var pixels=new byte[w*h*4];
        var palette=new (int R,int G,int B)[]{(47,91,122),(170,75,52),(42,113,98),(102,75,134),(196,141,62)};
        var color=palette[id%palette.Length];
        for(int y=0;y<h;y++)for(int x=0;x<w;x++){
            int k=4*(w*y+x);
            double t=.75+.45*y/h;
            bool sun=Math.Pow(x-60-id%5*26,2)+Math.Pow(y-115,2)<2400;
            if(y>210+38*Math.Sin(x*.026+id))t*=.57;
            if(y>260+26*Math.Cos(x*.031+id))t*=.45;
            if(y>300 && y<306 && x>24 && x<82+id%5*24)sun=true;
            pixels[k]=(byte)(sun?249:t*color.R);pixels[k+1]=(byte)(sun?226:t*color.G);
            pixels[k+2]=(byte)(sun?168:t*color.B);pixels[k+3]=255;
        }
        using var file=new MemoryStream();
        using var stream=file.AsRandomAccessStream();
        var enc=await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId,stream);
        enc.SetPixelData(BitmapPixelFormat.Rgba8,BitmapAlphaMode.Ignore,w,h,96,96,pixels);
        await enc.FlushAsync();
        return file.ToArray();
    }
    async Task MeasureFrames(string name,Action action,int duration){
        var watch=System.Diagnostics.Stopwatch.StartNew();
        var times=new List<double>();
        void Tick(object sender,object args)=>times.Add(watch.Elapsed.TotalMilliseconds);
        Microsoft.UI.Xaml.Media.CompositionTarget.Rendering+=Tick;
        double handler;
        try{action();handler=watch.Elapsed.TotalMilliseconds;await Task.Delay(duration);}
        finally{Microsoft.UI.Xaml.Media.CompositionTarget.Rendering-=Tick;}
        var gaps=times.Zip(times.Skip(1),(a,b)=>b-a).Order().ToArray();
        if(gaps.Length<2)throw new InvalidOperationException("insufficient rendering callbacks: "+name);
        File.AppendAllText(Path.Combine(output,"timing.txt"),$"{name} handler={handler:F2} first={times[0]:F2} intervals={gaps.Length} p50={gaps[gaps.Length/2]:F2} p95={gaps[(int)(gaps.Length*.95)]:F2} max={gaps.Last():F2} over33={gaps.Count(x=>x>33.33)} ms{Environment.NewLine}");
    }
    async Task Film(string name,Action start,int ms,Action<long> during=null){
        var hwnd=WinRT.Interop.WindowNative.GetWindowHandle(this);
        var frames=new List<(long Time,int Width,int Height,byte[] Data)>();
        var watch=System.Diagnostics.Stopwatch.StartNew();
        start();
        do{
            await Task.Delay(20);
            during?.Invoke(watch.ElapsedMilliseconds);
            int w=AppWindow.Size.Width,h=AppWindow.Size.Height;
            frames.Add((watch.ElapsedMilliseconds,w,h,Capture(hwnd,w,h)));
        }while(watch.ElapsedMilliseconds<ms && frames.Count<28);
        foreach(var frame in frames){
            using var file=File.Create(Path.Combine(output,$"{name}-{frame.Time:0000}.png"));
            using var stream=file.AsRandomAccessStream();
            var encoder=await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId,stream);
            encoder.SetPixelData(BitmapPixelFormat.Bgra8,BitmapAlphaMode.Ignore,(uint)frame.Width,(uint)frame.Height,96,96,frame.Data);
            await encoder.FlushAsync();
        }
    }
    async Task CheckFlow(Action<bool,string> check,Func<Func<bool>,Task> wait){
        OpenChart();
        await wait(()=>page=="排行榜" && Still.Source==null && results.Count>=24 && Tile(Books,results[2])!=null);
        check(results[2].ChartNumber==3 && SortLabel.Text=="日榜","daily ranks");
        ApplyOrder(2);
        await wait(()=>feed.Route.Sort=="popular-month" && Still.Source==null);
        check(feed.Route.Endpoint().Contains("popular-month"),"monthly route");
        var rows=(ObservableCollection<Book>)Books.ItemsSource;
        await Append();
        await wait(()=>results.Count==48);
        check(rows==Books.ItemsSource && results[24].ChartNumber==25,"rank continuation without remount");
        await Browse(new(Api.Area.Search,"sample"),"搜索结果","sample");
        await wait(()=>page=="搜索结果" && Still.Source==null);
        ApplyOrder(2);
        await wait(()=>feed.Route.Sort=="popular-week" && Still.Source==null);
        check(feed.Route.Query=="sample" && SortLabel.Text=="每周热度" && results[0].ChartNumber==0,"search ordering and rank removal");
        var a=new Book{Title="A",Author="B",Likes=10};
        var b=new Book{Title="B",Author="A",Likes=20};
        check(Ordered([a,b],0)[0]==a && Ordered([a,b],1)[0]==b && Ordered([b,a],2)[0]==a && Ordered([a,b],3)[0]==b,"four collection orders");
        StartSelect(null,null);
        sweepStart=results[0];sweepValue=true;
        Sweep(results[2]);Sweep(results[2]);
        check(selection.Count==3,"sweep revisit idempotent");
        Sweep(results[1]);
        check(selection.SetEquals(results.Take(2)),"sweep back restores previous state");
        Clear();swept=false;
        var book=results[2];
        await wait(()=>Picture(Tile(Books,book))?.Source!=null);
        var origin=Tile(Books,book);
        check(origin.Children.Count==1,"quick actions and edition picker deferred");
        var height=origin.ActualHeight;
        var art=Picture(origin);
        var box=(Grid)art.Parent;
        var size=art.ActualSize;
        int resting=box.Children.Count;
        book.LastPage=2;book.Update(nameof(Book.Reading));book.Update(nameof(Book.Progress));
        Mark(book,true);
        await wait(()=>box.Children.Count==resting+2);
        check(box.Children.OfType<ProgressBar>().Single().Value==book.Progress && art.ActualSize==size,"progress and selection appear without resizing");
        Mark(book,false);
        book.LastPage=0;book.Update(nameof(Book.Reading));book.Update(nameof(Book.Progress));
        await wait(()=>box.Children.Count==resting);
        check(art.ActualSize==size && origin.ActualHeight==height,"status controls released without resizing");
        EnterCardForDevice(origin,Microsoft.UI.Input.PointerDeviceType.Mouse);
        await wait(()=>origin.Children.Count==3 && ((Button)origin.Children[1]).ActualWidth>0);
        var heart=(Button)origin.Children[1];
        var download=(Button)origin.Children[2];
        check(heart.DataContext==book && download.DataContext==book && heart.IsTabStop && download.IsHitTestVisible &&
            origin.ActualHeight==height && ((FontIcon)heart.Content).Glyph==book.Glyph,"hover actions bound without changing layout");
        await Shot("wall-actions",160);
        StopHover(origin,true);origin.Tag=null;
        Reveal(origin,false);
        check(!heart.IsTabStop && !download.IsHitTestVisible,"hidden actions leave focus order");
        Reveal(origin,true);
        check(origin.Children.Count==3 && origin.Children[1]==heart,"reuse actions on re-entry");
        Reveal(origin,false);
        var neighbor=Tile(Books,results[3]);
        Reveal(neighbor,true);
        await wait(()=>heart.DataContext==results[3] && download.DataContext==results[3]);
        check(origin.Children.Count==1 && neighbor.Children[1]==heart && neighbor.Children[2]==download &&
            origin.ActualHeight==height,"shared actions follow the bound book without resizing");
        Reveal(neighbor,false);
        await Shot("grid",100);
        await Film("open",()=>Open(book,origin:origin),680);
        await wait(()=>current==book && flightSource==null);
        check(Poster.Opacity==1 && FlightLayer.Visibility==Visibility.Collapsed,"detail settles");
        await Film("back",Back,525);
        await wait(()=>current==null && flightSource==null);
        check(Detail.Visibility==Visibility.Collapsed && Picture(origin).Opacity==1 && SortLabel.Text=="每周热度","back restores cover and sort");
        await MeasureFrames("open",()=>Open(book,origin:origin),480);
        await wait(()=>current==book && flightSource==null);
        await MeasureFrames("back",Back,400);
        await wait(()=>current==null && flightSource==null);
        bool reversed=false;
        await Film("interrupt",()=>Open(book,origin:origin),560,t=>{
            if(t>=85 && !reversed){reversed=true;Back();}
        });
        await wait(()=>current==null && flightSource==null);
        check(Detail.Visibility==Visibility.Collapsed && Picture(origin).Opacity==1,"interrupted transition");
        var slow=results[3];
        Open(slow,origin:Tile(Books,slow));
        check(current==slow && slow.Data==null && !PrimaryRead.IsEnabled,"cold cover opens before delayed detail");
        var windowSize=AppWindow.Size;
        int phase=0;
        await Film("resize",()=>{},690,t=>{
            if(phase==0 && t>60){AppWindow.Resize(new(windowSize.Width-160,windowSize.Height-90));phase++;}
            else if(phase==1 && t>210){Back();phase++;}
            else if(phase==2 && t>310){AppWindow.Resize(windowSize);phase++;}
        });
        check(phase==3,"resize during cold load and reverse");
        await wait(()=>current==null && flightSource==null);
        check(Detail.Visibility==Visibility.Collapsed && !Failure.IsOpen,"cancel pending detail");
        SelectPage("设置");
        await wait(()=>page=="设置" && Still.Source==null);
        await Shot("preferences",160);
        var settingsSize=AppWindow.Size;
        AppWindow.ResizeClient(new((int)(1920*Scale),(int)(1080*Scale)));
        await Shot("settings-wide",350);
        check(SettingsJump.Visibility==Visibility.Visible && PreferencesPane.ActualWidth>=960 &&
            SettingsJump.Children.Count==settingSections.Count+1,"wide settings categories and editors");
        AppWindow.Resize(settingsSize);
        await Task.Delay(180);
        check(settingSections.Count>=6 && settingSections["外观"].IsExpanded && !settingSections["封面缓存"].IsExpanded,"settings hierarchy");
        check(FindSettings("流畅").Any() && FindSettings("换电脑").Any() && FindSettings("翻页").Any(),"setting search aliases");
        var old=System.Text.Json.JsonSerializer.Deserialize<Preferences>("""{"Cover":204,"Memory":96}""");
        check(old.Cover==204 && old.Memory==96 && old.ShowHot && old.AutoPage && old.Hover,"old preferences retain values and defaults");
        settingSections["封面缓存"].StartBringIntoView(new BringIntoViewOptions{VerticalAlignmentRatio=.25,AnimationDesired=false});
        await Task.Delay(150);
        await Film("section",()=>settingSections["封面缓存"].IsExpanded=true,390);
        Root.RequestedTheme=ElementTheme.Dark;
        await Shot("settings-dark",390);
        var originalSize=AppWindow.Size;
        AppWindow.ResizeClient(new((int)(420*Scale),(int)(740*Scale)));
        await Shot("settings-small-dark",380);
        Root.RequestedTheme=ElementTheme.Light;
        await Shot("settings-small-light",380);
        AppWindow.Resize(originalSize);
        await Task.Delay(250);
        ExploreService.Started.TrySetResult();
        await Browse(new(),"发现");
        await wait(()=>page=="发现" && Still.Source==null && results.Count>0);
        await Append();
        await wait(()=>results.Count==48);
        await MeasureFrames("scroll",()=>Scroll.ChangeView(null,Math.Min(650,Scroll.ScrollableHeight),null,false),480);
        await Task.Delay(150);
        double y=Scroll.VerticalOffset;
        var original=feed;
        SelectPage("历史");
        await wait(()=>page=="历史" && Still.Source==null);
        SelectPage("发现");
        await wait(()=>page=="发现" && Still.Source==null);
        check(y>0 && Math.Abs(Scroll.VerticalOffset-y)<2 && feed==original && results.Count==48,"sidebar restores discovery page two and offset");
        SelectPage("设置");
        await wait(()=>page=="设置" && Still.Source==null);
        check(settingSections["封面缓存"].IsExpanded,"settings remembers expanded group");
        UseProfile(null,null);
        check(trail.SavedPages==0 && trail.Count==0,"session clears navigation state");
    }
}
