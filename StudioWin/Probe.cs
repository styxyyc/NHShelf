using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;


namespace Shelf;
public sealed partial class Main
{
    internal static readonly bool ProbeMode=Array.Exists(Environment.GetCommandLineArgs(),a=>a is "--download-check" or "--merge-check" or "--images-check" or "--profile-check" or "--controls-check" or "--online-check" or "--visual" or "--probe" or "--press-probe" or "--motion" or "--record");
    readonly string output=Path.Combine(AppContext.BaseDirectory,"test");
    static double Elapsed=>(DateTime.Now-Process.GetCurrentProcess().StartTime).TotalMilliseconds;
    void Log(string stage)=>File.AppendAllText(Path.Combine(output,"log.txt"),
        $"{stage} {Elapsed:F0}ms {Root.ActualWidth}x{Root.ActualHeight} @{Root.XamlRoot.RasterizationScale} y={Scroll.VerticalOffset:F1} visible={VisibleRange()} realized={realized.Count} images={Book.Requests} opened={Book.Opened} hits={Book.Hits} rust={Core.Calls} WS={Environment.WorkingSet}\n");
    [DllImport("user32")] static extern nint GetDC(nint hwnd);
    [DllImport("user32")] static extern int ReleaseDC(nint hwnd,nint dc);
    [DllImport("user32")] static extern bool PrintWindow(nint hwnd,nint dc,int flag);
    [DllImport("gdi32")] static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32")] static extern nint CreateCompatibleBitmap(nint dc,int w,int h);
    [DllImport("gdi32")] static extern nint SelectObject(nint dc,nint obj);
    [DllImport("gdi32")] static extern bool DeleteObject(nint obj);
    [DllImport("gdi32")] static extern bool DeleteDC(nint dc);
    [DllImport("gdi32")] static extern int GetDIBits(nint dc,nint bmp,int start,int count,[Out] byte[] pixels,int[] info,int mode);
    async Task Shot(string name, int delay=600)
    {
        await Task.Delay(name=="00-first"?0:delay);
        var hwnd=WinRT.Interop.WindowNative.GetWindowHandle(this);
        int w=AppWindow.Size.Width,h=AppWindow.Size.Height;
        var pixels=Capture(hwnd,w,h);
        using var file=File.Create(Path.Combine(output,name+".png"));
        using var stream=file.AsRandomAccessStream();
        var encoder=await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId,stream);
        encoder.SetPixelData(BitmapPixelFormat.Bgra8,BitmapAlphaMode.Ignore,(uint)w,(uint)h,96,96,pixels);
        await encoder.FlushAsync();
    }
    static byte[] Capture(nint hwnd,int w,int h)
    {
        var dc=GetDC(hwnd);
        var buffer=CreateCompatibleDC(dc);
        var bitmap=CreateCompatibleBitmap(dc,w,h);
        var previous=SelectObject(buffer,bitmap);
        PrintWindow(hwnd,buffer,2);
        SelectObject(buffer,previous);
        var pixels=new byte[w*h*4];
        GetDIBits(buffer,bitmap,0,h,pixels,[40,w,-h,0x200001,0,0,0,0,0,0],0);
        DeleteObject(bitmap);
        DeleteDC(buffer);
        ReleaseDC(hwnd,dc);
        return pixels;
    }
    async Task PressProbe()
    {
        Directory.CreateDirectory(output);
        await Task.Delay(700);
        var tile=(Grid)Hot.TryGetElement(0);
        var cover=(Button)tile.Children[0];
        var heart=(Button)tile.Children[1];
        var book=(Book)heart.DataContext;
        bool saved=book.Favorite;
        void State(Control c,string name)
        {
            if(!VisualStateManager.GoToState(c,name,true))throw new InvalidOperationException(name);
        }
        void Invoke(Button b)=>((IInvokeProvider)new ButtonAutomationPeer(b).GetPattern(PatternInterface.Invoke)).Invoke();
        await Shot("press-1-rest",0);
        State(cover,"Pressed");
        await Shot("press-2-cover",160);
        State(cover,"Normal");
        await Shot("press-3-cancel",160);
        State(heart,"Pressed");
        await Shot("press-4-heart",160);
        State(heart,"PointerOver");
        Invoke(heart);
        await Shot("press-5-favorite",200);
        bool favoriteOK=book.Favorite!=saved && current==null;
        Invoke(cover);
        await Task.Delay(450);
        await Shot("press-6-detail",0);
        State(Follow,"Pressed");
        await Shot("press-7-button",160);
        State(Follow,"Normal");
        Invoke(Follow);
        await Shot("press-8-release",200);
        File.WriteAllText(Path.Combine(output,"press.txt"),
            $"animations={preferences.AnimationsEnabled} favorite={favoriteOK} detail={current==book} follow={book.Labels.Any(t=>authors.ContainsKey(t.Id))}");
    }

    async Task DesignReview(double scale)
    {
        Directory.CreateDirectory(output);
        Root.RequestedTheme=ElementTheme.Light;
        await Shot("01-home");
        if(!mounted.Any(x=>x.DataContext==results[0] && x.Source!=null))throw new InvalidOperationException("Missing first cover");
        var tile=(Grid)Books.TryGetElement(1);
        var card=(Button)tile.Children[0];
        VisualStateManager.GoToState(card,"PointerOver",true);
        Reveal(tile,true);
        await Shot("02-hover",240);
        Love(tile.Children[1],null);
        VisualStateManager.GoToState(card,"Normal",true);
        Reveal(tile,false);
        await Shot("03-saved",260);
        if(!results[1].Favorite)throw new InvalidOperationException("Favorite not updated");
        Open(results[1]);
        await Shot("04-detail");
        Back();
        Move("搜索结果","星野");
        await Shot("05-search");
        Select(results[1],false,true);
        Select(results[4],true,false);
        await Shot("06-selection",320);
        if(selection.Count!=4)throw new InvalidOperationException("Unexpected range");
        Back();
        Root.RequestedTheme=ElementTheme.Dark;
        await Shot("07-dark");
        Open(results[0]);
        await Shot("08-dark-detail");
        Back();
        Root.RequestedTheme=ElementTheme.Light;
        Nav.IsPaneOpen=false;
        await Shot("09-compact");
        Scroll.ChangeView(null,2800,null,true);
        await Task.Delay(450);
        var offset=Scroll.VerticalOffset;
        var range=VisibleRange();
        Open(results[range.first+columns]);
        await Task.Delay(400);
        int before=Book.Requests;
        Back();
        await Task.Delay(400);
        File.WriteAllText(Path.Combine(output,"visual.txt"),
            $"DPI {96*Root.XamlRoot.RasterizationScale}, viewport {Root.ActualWidth} x {Root.ActualHeight}, favorite OK, range selection OK, return {offset} -> {Scroll.VerticalOffset}, visible {range} -> {VisibleRange()}, extra images {Book.Requests-before}, Rust calls {Core.Calls}");
        Scroll.ChangeView(null,0,null,true);
        await Task.Delay(300);
        AppWindow.Resize(new((int)(724*scale),(int)(776*scale)));
        await Shot("10-narrow");
        Open(results[105]);
        await Shot("11-narrow-detail");
        await OpenArchive(ReaderFixture());
        await Shot("12-reader",760);
    }

    async void Loaded(object sender,RoutedEventArgs e)
    {
        if(MergeProbe){await CheckMerge();return;}
        if(DownloadProbe){downloads=ConnectDownloads();await CheckDownloadControls();return;}
        double dpi=Root.XamlRoot.RasterizationScale;
        var actual=AppWindow.Size;
        AppWindow.Resize(new(actual.Width+(int)Math.Round((1280-Root.ActualWidth)*dpi),actual.Height+(int)Math.Round((800-Root.ActualHeight)*dpi)));
        if(Environment.GetCommandLineArgs().Contains("--controls-check")){
            Directory.CreateDirectory(output);
            await Task.Delay(700);
            StartSelect(null,null);
            await Shot("selection-empty",200);
            SelectLoaded(null,null);
            await Shot("selection-all",220);
            Clear();
            await OpenArchive(ReaderFixture());
            await Shot("local-reader",950);
            CloseReader();
            Application.Current.Exit();
            return;
        }
        if(CheckImages){await CheckThumbnails();return;}
        if(CheckProfile){await VerifyProfiles();return;}
        if(CheckOnline){await CheckBusiness();return;}
        if(!Demo){
            await StartSession();
            return;
        }
        if(Environment.GetCommandLineArgs().Contains("--record")){
            await Record();
            Application.Current.Exit();
            return;
        }
        if(Environment.GetCommandLineArgs().Contains("--motion")){
            try{await MotionProbe(dpi);}
            catch(Exception ex){File.AppendAllText(Path.Combine(output,"motion.txt"),ex.ToString());}
            Application.Current.Exit();
            return;
        }
        if(Environment.GetCommandLineArgs().Contains("--visual")){
            await DesignReview(dpi);
            Application.Current.Exit();
            return;
        }
        if(Environment.GetCommandLineArgs().Contains("--press-probe")){
            await PressProbe();
            Close();
            return;
        }
        if(!Environment.GetCommandLineArgs().Contains("--probe"))return;
        Directory.CreateDirectory(output);
        File.WriteAllText(Path.Combine(output,"log.txt"),"");
        Log("Loaded");
        await Task.Delay(30);
        for(int i=0;i<120 && Book.Opened<Book.Requests;i++)await Task.Delay(10);
        Log("initialDecoded");
        await Shot("00-first");
        Log("firstCapture");
        var first=(Button)((Grid)Hot.TryGetElement(0)).Children[0];
        ((IInvokeProvider)new ButtonAutomationPeer(first).GetPattern(PatternInterface.Invoke)).Invoke();
        for(int i=0;i<50 && current==null;i++)await Task.Delay(5);
        Log(current==null?"invokeFailed":"invokeOK");
        Back();
        Root.RequestedTheme=ElementTheme.Light;
        await Shot("01-home");
        await Task.Delay(400);
        Log("idle");
        for(int i=1;i<=36;i++){Scroll.ChangeView(null,i*400,null,true);await Task.Delay(55);}
        await Task.Delay(300);
        Log("forward");
        for(int i=35;i>=26;i--){Scroll.ChangeView(null,i*400,null,true);await Task.Delay(40);}
        await Task.Delay(300);
        Log("reverse");
        Open(results[VisibleRange().first+columns]);
        await Task.Delay(350);
        Log("detail");
        Back();
        await Task.Delay(350);
        Log("return");
        Scroll.ChangeView(null,0,null,true);
        await Task.Delay(850);
        Log("top");
        Open(results[0]);
        await Shot("02-detail");
        Back();
        Move("搜索结果","星野");
        await Shot("03-search");
        Select(results[1],false,true);
        Select(results[4],true,false);
        await Shot("04-batch");
        Download(null,null);
        Back();
        await Task.Delay(1500);
        Root.RequestedTheme=ElementTheme.Dark;
        await Shot("05-dark");
        Root.RequestedTheme=ElementTheme.Light;
        Nav.IsPaneOpen=false;
        await Shot("06-compact");
        Language.SelectedIndex=2;
        Move("搜索结果","星野");
        await Task.Delay(350);
        var match=results.First();
        Open(match);
        bool saved=match.Favorite;
        Love(new Button{DataContext=match},null);
        Enqueue([match,match]);
        Back();
        Refresh();
        await Task.Delay(300);
        Log(results.All(b=>b.Language=="ja" && Matches(b,"星野")) && saved!=match.Favorite && queue.Count(b=>b==match)==1 && query=="星野"?"filterFavoriteQueueOK":"failed");
        AppWindow.Resize(new((int)(850*dpi),(int)(720*dpi)));
        await Task.Delay(650);
        Log("resized");
        Log("done");
        Close();
    }
}
