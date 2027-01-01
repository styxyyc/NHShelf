using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Text.Json;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Windowing;
using Windows.System;
using Windows.Foundation;
using Microsoft.UI.Input;

namespace Shelf.Reading;

internal record Position(int Page = 1, int Furthest = 1, int Mode = 0, bool RTL = false, bool Wide = false, int Ahead = 2,
    bool FollowAccount = false, double Zoom = 1);

internal sealed partial class ReaderView : Grid, IDisposable
{
    readonly IPageSource source;
    readonly AppWindow window;
    readonly string file;
    readonly Canvas sheet = new();
    readonly ScrollViewer view = new() { HorizontalScrollMode = ScrollMode.Enabled, VerticalScrollMode = ScrollMode.Enabled, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, ZoomMode = ZoomMode.Disabled };
    readonly Grid top = new(), bottom = new();
    readonly TextBlock status = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, FontSize = 18 };
    readonly TextBox number = new() { Width = 70, TextAlignment = TextAlignment.Center };
    readonly Slider progress = new() { Minimum = 1, StepFrequency = 1 };
    readonly Button mode = new(), fit = new(), full = new() { Content = "全屏  F11" };
    readonly ScrollViewer settings = new() { Padding = new(20), Width = 280, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new(0, 66, 15, 0), CornerRadius = new(12) };
    readonly ToggleSwitch rtl = new() { Header = "从右向左" };
    readonly Slider ahead = new() { Minimum = 0, Maximum = 3, StepFrequency = 1 };
    readonly Dictionary<int, Task<SoftwareBitmapSource>> cache = new();
    readonly Dictionary<int, Image> visible = new();
    readonly double[] ratios, tops;
    readonly System.Threading.SemaphoreSlim decoding = new(2);
    readonly Position accountDefaults;
    readonly Button restore = new() { Content = "恢复使用账户默认设置" };
    readonly TextBlock scope = new() { TextWrapping = TextWrapping.Wrap };
    Position state;
    int target, revision;
    bool disposed, updating, dragging;
    double zoom = 1, ox, oy;
    Point? origin;
    public event Action<Position> ProgressChanged;
    public event Action ReturnRequested;
    internal event Action Closed;
    public int Current => state.Page;
    int Step => state.Mode == 1 ? 2 : 1;
    bool Strip => state.Mode == 2;
    bool Full => window.Presenter.Kind == AppWindowPresenterKind.FullScreen;
    static SolidColorBrush Brush(uint rgb, byte a = 255) => new(Windows.UI.Color.FromArgb(a, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
    static Button Btn(string label, Action action)
    {
        var b = new Button { Content = label }; b.Click += (_, _) => action(); return b;
    }
    static StackPanel Row(params UIElement[] controls)
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        foreach (var c in controls) p.Children.Add(c); return p;
    }
    static void Bar(Grid panel, FrameworkElement left, FrameworkElement right, FrameworkElement middle)
    {
        panel.ColumnDefinitions.Add(new() { Width = GridLength.Auto }); panel.ColumnDefinitions.Add(new()); panel.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        SetColumn(middle, 1); SetColumn(right, 2);
        middle.Margin = new(16, 0, 16, 0); panel.Children.Add(left); panel.Children.Add(middle); panel.Children.Add(right);
        panel.Padding = new(14, 10, 14, 10); panel.Background = Brush(0x191b21, 242);
    }
    public ReaderView(AppWindow window, IPageSource source, string progressFile, Position defaults = null, int? start = null)
    {
        save.Tick += (_, _) => Save(); this.window = window; this.source = source; file = progressFile;
        accountDefaults = (defaults ?? new Position()) with { FollowAccount=true, Zoom=1 };
        Position saved=null;
        try{
            if(File.Exists(file)){
                saved=JsonSerializer.Deserialize<Position>(File.ReadAllText(file));
                if(saved==null || saved.Mode is <0 or >2 || saved.Ahead is <0 or >3 || saved.Zoom is <.4 or >5 ||
                   saved.Page<1 || saved.Page>source.Count || saved.Furthest>source.Count || saved.Furthest<0)
                    throw new JsonException();
            }
        }catch(JsonException){
            saved=null;
            damaged=true;
            SaveError="进度文件损坏，已使用默认设置，原文件将在保存时备份";
        }catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){
            unreadable=true;
            SaveError="无法读取进度，本次不覆盖原进度文件";
        }
        state = saved is { FollowAccount:false } ? saved : accountDefaults with { Page=saved?.Page??1, Furthest=saved?.Furthest??1 };
        zoom = state.Zoom;
        target = Math.Clamp(start ?? state.Page,1,source.Count);
        ratios = Enumerable.Repeat(1.4, source.Count + 1).ToArray(); tops = new double[source.Count + 2];
        RequestedTheme = ElementTheme.Dark; Background = Brush(0x101115); IsTabStop = true;
        view.Content = sheet; sheet.Background = Brush(0x101115); Children.Add(view); Children.Add(status);
        top.VerticalAlignment = VerticalAlignment.Top; bottom.VerticalAlignment = VerticalAlignment.Bottom;
        Bar(top, Btn("‹  返回", Exit), Row(OverviewButton(), mode, Btn("阅读设置", ToggleSettings), full), new TextBlock { Text = source.Title, FontSize = 16, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center });
        Bar(bottom, Row(Btn("上一页", () => Turn(-1)), Btn("下一页", () => Turn(1))), Row(number, new TextBlock { Text = "/ " + source.Count, VerticalAlignment = VerticalAlignment.Center }, Btn("−", () => Zoom(.8)), Btn("适应", () => Zoom(0)), Btn("＋", () => Zoom(1.25))), progress);
        Children.Add(top); Children.Add(bottom); Children.Add(settings);
        settings.Background = Brush(0x25262d); settings.Visibility = Visibility.Collapsed;
        var panel=new StackPanel { Spacing=12 };
        settings.Content=panel;
        panel.Children.Add(new TextBlock { Text="阅读设置",FontSize=20 });
        panel.Children.Add(scope);
        panel.Children.Add(restore);
        panel.Children.Add(rtl);
        panel.Children.Add(fit);
        panel.Children.Add(ahead);
        panel.Children.Add(new TextBlock { Text="H  工具栏    G  跳页    T  总览\nR  方向    M  模式    0  恢复适应\nCtrl + 滚轮  缩放",TextWrapping=TextWrapping.Wrap });
        ReflectSettings();
        restore.Click+=(_,_)=>ApplyOptions(accountDefaults,true);
        rtl.Toggled+=(_,_)=>{if(rtl.IsOn!=state.RTL)ApplyOptions(state with{RTL=rtl.IsOn});};
        ahead.ValueChanged+=(_,_)=>{if((int)ahead.Value!=state.Ahead)ApplyOptions(state with{Ahead=(int)ahead.Value});};
        fit.Click+=(_,_)=>ApplyOptions(state with{Wide=!state.Wide,Zoom=1});
        mode.Click += (_, _) => Mode((state.Mode + 1) % 3);
        full.Click += (_, _) => Fullscreen();
        progress.Maximum = source.Count;
        progress.Value = target;
        progress.ValueChanged += (_, e) => { if (!updating && !disposed && e.NewValue==progress.Value && Math.Round(e.NewValue)!=target) Jump((int)Math.Round(e.NewValue)); };
        number.KeyDown += (_, e) => { if (e.Key == VirtualKey.Enter) { if (int.TryParse(number.Text, out int n)) Jump(n); Focus(FocusState.Programmatic); e.Handled = true; } };
        Loaded += (_, _) => { Focus(FocusState.Programmatic); DispatcherQueue.TryEnqueue(() => _ = Show(target)); };
        view.SizeChanged += (_, _) => { if (view.ActualHeight > 0) _ = Show(target, tops[2] > 0 || visible.Count > 0); };
        view.ViewChanged += (_, _) =>
        {
            if(overview!=null || !Strip || updating || disposed || tops[2]==0)return;
            int p=PageAt(view.VerticalOffset);
            if(p!=target || (p==Current && stripLast<p+8 && PageAt(view.VerticalOffset+view.ActualHeight)>stripLast))
                _=Render(p,true,true);
        };
        sheet.AddHandler(PointerWheelChangedEvent, new PointerEventHandler(Wheel), true);
        sheet.PointerPressed += Start;
        sheet.PointerMoved += Move;
        sheet.PointerReleased += End;
        sheet.PointerCaptureLost += (_, _) => origin = null;
        PreviewKeyDown += (_,e)=>{
            if(PreviewCommand(e.Key,e.KeyStatus.IsMenuKeyDown))e.Handled=true;
        };
        KeyDown += Key;
    }
    void ReflectSettings(){
        rtl.IsOn=state.RTL;
        rtl.Header=Strip?"左右键和点按从右向左翻页":"从右向左翻页";
        ahead.Value=state.Ahead;
        ahead.Header=state.Ahead==0?"提前加载已关闭":$"提前加载相邻 {state.Ahead} 页";
        restore.Visibility=state.FollowAccount?Visibility.Collapsed:Visibility.Visible;
        var basis=state.Wide?"适合宽度":"适合窗口";
        scope.Text=(state.FollowAccount?"跟随账户默认设置 · 修改仅用于本书":"已为本书单独设置")
            +"\n"+new[]{"单页","双页","连续滚动"}[state.Mode]+" · "+basis+" × "+zoom.ToString("P0");
        fit.Content=state.Wide?"切换到适合窗口":"切换到适合宽度";
    }
    void ApplyOptions(Position options,bool inherit=false){
        StopMotion();
        state=options with{Page=state.Page,Furthest=state.Furthest,FollowAccount=inherit};
        zoom=state.Zoom;
        ReflectSettings();
        _=Show(target);
    }
    public void Mode(int m)=>ApplyOptions(state with{Mode=m,Zoom=1});
    public void Jump(int p) { StopMotion(); _ = Show(Math.Clamp(p,1,source.Count)); }
    public void Turn(int sign) {
        int next=Math.Clamp(target+sign*Step,1,source.Count);
        if(next!=target)Jump(next);
    }
    public void Zoom(double factor)=>ZoomAt(factor,new(view.ActualWidth/2,view.ActualHeight/2));
    public void Tools(bool show)
    {
        top.Visibility = bottom.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (!show) settings.Visibility = Visibility.Collapsed;
    }
    public void ToggleSettings() => settings.Visibility = settings.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
    public void Fullscreen()
    {
        window.SetPresenter(Full ? AppWindowPresenterKind.Default : AppWindowPresenterKind.FullScreen);
        full.Content = Full ? "退出全屏" : "全屏  F11";
    }
    void Exit() { if (Full) Fullscreen(); ReturnRequested?.Invoke(); }
    void Start(object s, PointerRoutedEventArgs e)
    {
        var p = e.GetCurrentPoint(view);
        if (p.Properties.IsXButton1Pressed) { Exit(); e.Handled = true; return; }
        if (!p.Properties.IsLeftButtonPressed) return;
        StopMotion(); Focus(FocusState.Pointer); origin = p.Position; ox = view.HorizontalOffset; oy = view.VerticalOffset; dragging = false;
        sheet.CapturePointer(e.Pointer); e.Handled = true;
    }
    void Move(object s, PointerRoutedEventArgs e)
    {
        if (origin is not Point a) return;
        var b = e.GetCurrentPoint(view).Position;
        if (Math.Abs(b.X - a.X) + Math.Abs(b.Y - a.Y) > 5) dragging = true;
        if (dragging) Pan(ox + a.X - b.X, oy + a.Y - b.Y);
    }
    internal void Pan(double x, double y) => view.ChangeView(x, y, null, true);
    void End(object s, PointerRoutedEventArgs e)
    {
        if (origin is not Point a) return;
        origin = null; sheet.ReleasePointerCapture(e.Pointer);
        if (dragging) return;
        ClickAt(a.X / view.ActualWidth);
    }
    internal void ClickAt(double x)
    {
        if (x > .32 && x < .68) Tools(top.Visibility != Visibility.Visible);
        else Turn((x < .5 ? -1 : 1) * (state.RTL ? -1 : 1));
    }
    void Wheel(object s, PointerRoutedEventArgs e)
    {
        var point=e.GetCurrentPoint(view);
        if(point.Properties.IsHorizontalMouseWheel)return;
        e.Handled=true;
        ScrollWheel(point.Properties.MouseWheelDelta,InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control)
            .HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down),point.Position);
    }
    internal bool PreviewCommand(VirtualKey key,bool alt)
    {
        if(key==VirtualKey.GoBack || (alt && key==VirtualKey.Left)){
            if(overview!=null)CloseOverview();
            else if(settings.Visibility==Visibility.Visible)ToggleSettings();
            else Exit();
            return true;
        }
        return overview!=null && OverviewKey(key);
    }
    void Key(object s, KeyRoutedEventArgs e)
    {
        if (number.FocusState != FocusState.Unfocused && e.Key != VirtualKey.Escape) return;
        e.Handled = Command(e.Key);
    }
    internal bool Command(VirtualKey key)
    {
        if(overview!=null)return OverviewKey(key);
        switch (key)
        {
            case VirtualKey.T: OpenOverview(); break;
            case VirtualKey.Left: Turn(state.RTL ? 1 : -1); break;
            case VirtualKey.Right: Turn(state.RTL ? -1 : 1); break;
            case VirtualKey.PageDown: case VirtualKey.Space: Turn(1); break;
            case VirtualKey.PageUp: Turn(-1); break;
            case VirtualKey.Up: case VirtualKey.Down: ScrollBy(key==VirtualKey.Up?-112:112); break;
            case VirtualKey.Home: Jump(1); break;
            case VirtualKey.End: Jump(source.Count); break;
            case VirtualKey.Add: case (VirtualKey)187: Zoom(1.25); break;
            case VirtualKey.Subtract: case (VirtualKey)189: Zoom(.8); break;
            case VirtualKey.Number0: case VirtualKey.NumberPad0: Zoom(0); break;
            case VirtualKey.M: Mode((state.Mode + 1) % 3); break;
            case VirtualKey.R: rtl.IsOn = !rtl.IsOn; break;
            case VirtualKey.H: Tools(top.Visibility != Visibility.Visible); break;
            case VirtualKey.G: Tools(true); number.Focus(FocusState.Keyboard); number.SelectAll(); break;
            case VirtualKey.F11: Fullscreen(); break;
            case VirtualKey.Escape: if (settings.Visibility == Visibility.Visible) ToggleSettings(); else if (Full) Fullscreen(); else if (top.Visibility != Visibility.Visible) Tools(true); else Exit(); break;
            default: return false;
        }
        return true;
    }
    // Budget decoded BGRA pages, never discard the visible spread to meet the warm-cache target.
    const long PixelLimit=96L<<20;
    readonly Dictionary<int,long> pixelBytes=new();
    long ResidentPixels=>pixelBytes.Values.Sum();
    int requiredFirst,requiredLast;
    void LimitWarmPages(){
        foreach(var p in pixelBytes.Keys.Where(i=>i<requiredFirst || i>requiredLast)
            .OrderByDescending(i=>Math.Abs(i-target)).ToArray()){
            if(ResidentPixels<=PixelLimit)break;
            Evict(p);
        }
    }
    readonly Dictionary<int,CancellationTokenSource> pending=new();
    int direction=1,stripLast;
    bool geometryDirty=true;
    double layoutWidth,layoutHeight,layoutZoom;
    bool layoutWide;

    void Evict(int page){
        // Keep the last displayed image alive while its replacement is loading.
        if(visible.ContainsKey(page))return;
        if(cache.Remove(page,out var task) && task.IsCompletedSuccessfully)task.Result.Dispose();
        pixelBytes.Remove(page);
        if(pending.Remove(page,out var stop))stop.Cancel();
    }
    void Trim(int first,int last){
        foreach(int n in cache.Keys.Where(n=>n<first || n>last).ToArray())Evict(n);
    }
    Task<SoftwareBitmapSource> Fetch(int p){
        if(cache.TryGetValue(p,out var task) && !task.IsFaulted && !task.IsCanceled)return task;
        var stop=pending[p]=new();
        return cache[p]=LoadPage(p,stop);
    }
    async Task<SoftwareBitmapSource> LoadPage(int p,CancellationTokenSource stop){
        var ct=stop.Token;
        try{
            await decoding.WaitAsync(ct);
            try{
                var data=await source.ReadAsync(p,ct);
                var pixels=await Task.Run(()=>Pixels.Decode(data),ct);
                if(ct.IsCancellationRequested){
                    pixels.Dispose();
                    ct.ThrowIfCancellationRequested();
                }
                // WinUI may copy a prefetched bitmap only when the Image is first shown.
                // Closing it after SetBitmapAsync invalidates that pending native copy.
                // Let the source release its WinRT reference when the image is retired.
                var image=new SoftwareBitmapSource();
                try{
                    await image.SetBitmapAsync(pixels);
                    ct.ThrowIfCancellationRequested();
                }catch{image.Dispose();throw;}
#if SHELF_CHECKS
                OnBitmapAttached?.Invoke(p,pixels);
#endif
                var ratio=(double)pixels.PixelHeight/pixels.PixelWidth;
                if(ratios[p]!=ratio){ratios[p]=ratio;geometryDirty=true;}
                pixelBytes[p]=(long)pixels.PixelHeight*pixels.PixelWidth*4;
                LimitWarmPages();
                return image;
            }finally{decoding.Release();}
        }finally{
            if(pending.GetValueOrDefault(p)==stop)pending.Remove(p);
            stop.Dispose();
        }
    }
    async Task Warm(int p){
        if(p<1 || p>source.Count)return;
        if(!cache.ContainsKey(p) && pixelBytes.TryGetValue(target,out long cost) &&
            ResidentPixels+(pending.Count+1)*cost>PixelLimit && pixelBytes.Count+pending.Count>requiredLast-requiredFirst+1)return;
        try{await Fetch(p);}
        catch(Exception){ /* A visible request retries a failed speculative page. */ }
    }
    int PageAt(double offset){
        int i=Array.BinarySearch(tops,1,source.Count,offset+.5);
        return Math.Clamp(i<0?~i-1:i,1,source.Count);
    }
    double ScaledWidth(double width,double height,double ratio,int count)=>Math.Max(1,zoom*(state.Wide?width:
        Math.Min((width-4*(count-1))/count,height/ratio)));
    double PageWidth(int i,int count=1)=>ScaledWidth(view.ActualWidth,view.ActualHeight,ratios[i],count);
    void LayoutStrip(){
        if(!geometryDirty && layoutWidth==view.ActualWidth && layoutHeight==view.ActualHeight &&
            layoutZoom==zoom && layoutWide==state.Wide)return;
        layoutWidth=view.ActualWidth;layoutHeight=view.ActualHeight;layoutZoom=zoom;layoutWide=state.Wide;
        geometryDirty=false;
        double y=0;
        for(int i=1;i<=source.Count;i++){
            tops[i]=y;
            y+=ScaledWidth(layoutWidth,layoutHeight,ratios[i],1)*ratios[i]+4;
        }
        tops[source.Count+1]=y;
        sheet.Height=Math.Max(y,tops[source.Count]+layoutHeight);
    }
    internal UIElement PageSurface=>view;
    internal Image DisplayedPage=>visible.GetValueOrDefault(Current);
    internal event Action PagePresented;
    internal IEnumerable<UIElement> Toolbars=>[top,bottom];
    internal Rect OpeningBounds(double width,double height,double ratio){
        int count=Math.Min(Step,source.Count-target+1);
        double w=ScaledWidth(width,height,ratio,count),h=w*ratio;
        double x=(width-w)/2+(count==1?0:(state.RTL?1:-1)*(w+4)/2);
        return new(x,Strip?0:Math.Max(0,(height-h)/2),w,h);
    }
    public Task Show(int p,bool keep=false)=>Render(p,keep,false);
    async Task Render(int p,bool keep,bool scrolling,Pin? pin=null){
        if(disposed || view.ActualWidth<1 || view.ActualHeight<1)return;
        if(p!=target)direction=Math.Sign(p-target);
        target=p;
        int token=++revision;
        int trailing=Math.Min(Step,state.Ahead);
        int before=direction<0?state.Ahead:trailing;
        int after=direction>0?state.Ahead:trailing;
        int first=p,last=Math.Min(source.Count,p+Step-1);
        requiredFirst=p;requiredLast=last;
        Trim(p-before,Strip?p+8+after:last+after);
        try{
            var required=new List<Task>();
            if(Strip){
                await Fetch(p);
                if(token!=revision)return;
                updating=true;
                double offset=keep && tops[2]>0?view.VerticalOffset-tops[p]:0;
                LayoutStrip();
                double y=Math.Max(0,tops[p]+offset);
                last=Math.Min(p+8,PageAt(y+view.ActualHeight));
                last=Math.Max(p,last);
                stripLast=requiredLast=last;
                for(int i=p+1;i<=last;i++){
                    var next=Fetch(i);
                    if(!next.IsCompletedSuccessfully)required.Add(next);
                }
                if(before>0 && p>1 && cache.GetValueOrDefault(p-1)?.IsCompletedSuccessfully==true)first--;
                int bottom=last;
                if(after>0 && last<source.Count && cache.GetValueOrDefault(last+1)?.IsCompletedSuccessfully==true)bottom++;
                var ids=Enumerable.Range(first,bottom-first+1).Where(i=>cache[i].IsCompletedSuccessfully).ToArray();
                sheet.Width=Math.Max(view.ActualWidth,ids.Max(i=>PageWidth(i)));
                Place(ids);
                if(!scrolling || Math.Abs(y-view.VerticalOffset)>.5){
                    view.UpdateLayout();
                    double correction=y-view.VerticalOffset;
                    PositionView(keep?view.HorizontalOffset:(sheet.Width-view.ActualWidth)/2,y,pin);
                    if(moving){goal+=correction;position+=correction;}
                }
            }else{
                await Task.WhenAll(Enumerable.Range(p,last-p+1).Select(Fetch));
                if(token!=revision)return;
                updating=true;
                geometryDirty=true;
                var ids=Enumerable.Range(p,last-p+1).ToArray();
                sheet.Width=Math.Max(view.ActualWidth,ids.Sum(i=>PageWidth(i,ids.Length))+4*(ids.Length-1));
                sheet.Height=Math.Max(view.ActualHeight,ids.Max(i=>PageWidth(i,ids.Length)*ratios[i]));
                Place(ids);
                view.UpdateLayout();
                PositionView(keep?view.HorizontalOffset:(sheet.Width-view.ActualWidth)/2,keep?view.VerticalOffset:0,pin);
            }
            bool changed=Current!=p;
            state=state with{Page=p,Furthest=Archive.nh_progress(Current,state.Furthest,Current,p,source.Count)};
            number.Text=p.ToString();progress.Value=p;status.Text="";
            mode.Content=new[]{"单页","双页","连续"}[state.Mode]+"  ·  M";
            updating=false;
            PagePresented?.Invoke();
            if((!scrolling || changed) && state!=notified){
                notified=state;
                ProgressChanged?.Invoke(state);
                save.Stop();save.Start();
            }
            Trim(p-before,last+after);
            LimitWarmPages();
            // If only one neighbor fits, spend that slot in the direction of travel.
            int neighbor=direction>0?last+1:p-1;
            if(state.Ahead>0 && neighbor>=1 && neighbor<=source.Count && !cache.ContainsKey(neighbor) &&
                pixelBytes.TryGetValue(p,out long cost) && ResidentPixels+cost>PixelLimit){
                if(direction>0)Trim(p,last+after);
                else Trim(p-before,last);
            }
            var warm=new List<Task>();
            for(int distance=1;distance<=state.Ahead;distance++)
                warm.Add(Warm(direction>0?last+distance:p-distance));
            for(int distance=1;distance<=trailing;distance++)
                warm.Add(Warm(direction>0?p-distance:last+distance));
            if(required.Count>0){
                try{await Task.WhenAll(required);}
                catch(Exception){if(token==revision)status.Text="部分内页加载失败";return;}
                if(token==revision)await Render(p,true,true);
            }
            await Task.WhenAll(warm);
        }catch(Exception e){
            if(token!=revision)return;
            PagePresented?.Invoke();
            updating=false;status.Text="无法显示第 "+p+" 页 · "+e.Message;
        }
    }
    void Place(int[] ids){
        foreach(int i in visible.Keys.Except(ids).ToArray()){
            var old=visible[i];
            old.Source=null;
            sheet.Children.Remove(old);
            visible.Remove(i);
        }
        double x=Strip?0:(sheet.Width-ids.Sum(i=>PageWidth(i,ids.Length))-4*(ids.Length-1))/2;
        foreach(int i in state.RTL && !Strip?ids.Reverse():ids){
            if(!visible.TryGetValue(i,out var image)){
                image=new Image{Source=cache[i].Result,Stretch=Stretch.Fill};
                sheet.Children.Add(image);visible[i]=image;
            }
            image.Width=PageWidth(i,Strip?1:ids.Length);
            image.Height=image.Width*ratios[i];
            Canvas.SetLeft(image,Strip?(sheet.Width-image.Width)/2:x);
            Canvas.SetTop(image,Strip?tops[i]:(sheet.Height-image.Height)/2);
            x+=image.Width+4;
        }
    }
    readonly DispatcherTimer save = new() { Interval = TimeSpan.FromMilliseconds(500) };
    Position notified,persisted;
    bool damaged,unreadable;
    internal string SaveError {get;private set;}
    void Save()
    {
        save.Stop();
        if(unreadable || persisted==state)return;
        try{
            File.WriteAllText(file+".tmp",JsonSerializer.Serialize(state));
            if(damaged){
                File.Replace(file+".tmp",file,file+"."+Guid.NewGuid().ToString("N")+".invalid");
                damaged=false;
            }else File.Move(file+".tmp",file,true);
            persisted=state;
            SaveError=null;
        }catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){
            SaveError=status.Text="无法保存阅读进度，请检查目录权限和可用空间";
        }
    }
    internal string Stats => $"furthest={state.Furthest} cache={cache.Count} pixelsMiB={ResidentPixels>>20} offset={view.HorizontalOffset:F0},{view.VerticalOffset:F0} reads={(source as Archive)?.Reads} error={status.Text}";
    public void Dispose()
    {
        if (disposed) return;
        disposed=true;revision++;
        Closed?.Invoke();
        try{StopMotion();CloseOverview();Save();}
        finally{
            try{
                foreach(var image in visible.Values)image.Source=null;
                visible.Clear();
                sheet.Children.Clear();
                Trim(1,0);
            }finally{source.Dispose();}
        }
    }
}
