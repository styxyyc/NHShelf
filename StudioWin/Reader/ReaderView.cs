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

internal record Position(int Page = 1, int Furthest = 1, int Mode = 0, bool RTL = false, bool Wide = false, int Ahead = 2);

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
    readonly StackPanel settings = new() { Spacing = 12, Padding = new(20), Width = 280, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new(0, 66, 15, 0), CornerRadius = new(12) };
    readonly ToggleSwitch rtl = new() { Header = "从右向左" };
    readonly Slider ahead = new() { Minimum = 0, Maximum = 3, StepFrequency = 1, Header = "相邻预读页数" };
    readonly Dictionary<int, Task<SoftwareBitmapSource>> cache = new();
    readonly Dictionary<int, Image> visible = new();
    readonly double[] ratios, tops;
    readonly System.Threading.SemaphoreSlim decoding = new(2);
    Position state;
    int target, revision;
    bool disposed, updating, dragging;
    double zoom = 1, ox, oy;
    Point? origin;
    public event Action<Position> ProgressChanged;
    public event Action ReturnRequested;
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
    public ReaderView(AppWindow window, IPageSource source, string progressFile, Position defaults = null)
    {
        save.Tick += (_, _) => Save(); this.window = window; this.source = source; file = progressFile;
        state = File.Exists(file) ? JsonSerializer.Deserialize<Position>(File.ReadAllText(file)) : defaults ?? new();
        target = state.Page;
        ratios = Enumerable.Repeat(1.4, source.Count + 1).ToArray(); tops = new double[source.Count + 2];
        RequestedTheme = ElementTheme.Dark; Background = Brush(0x101115); IsTabStop = true;
        view.Content = sheet; sheet.Background = Brush(0x101115); Children.Add(view); Children.Add(status);
        top.VerticalAlignment = VerticalAlignment.Top; bottom.VerticalAlignment = VerticalAlignment.Bottom;
        Bar(top, Btn("‹  返回", Exit), Row(OverviewButton(), mode, Btn("阅读设置", ToggleSettings), full), new TextBlock { Text = source.Title, FontSize = 16, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center });
        Bar(bottom, Row(Btn("上一页", () => Turn(-1)), Btn("下一页", () => Turn(1))), Row(number, new TextBlock { Text = "/ " + source.Count, VerticalAlignment = VerticalAlignment.Center }, Btn("−", () => Zoom(.8)), Btn("适应", () => Zoom(0)), Btn("＋", () => Zoom(1.25))), progress);
        Children.Add(top); Children.Add(bottom); Children.Add(settings);
        settings.Background = Brush(0x25262d); settings.Visibility = Visibility.Collapsed;
        settings.Children.Add(new TextBlock { Text = "阅读设置", FontSize = 20 });
        settings.Children.Add(rtl); settings.Children.Add(fit); settings.Children.Add(ahead);
        settings.Children.Add(new TextBlock { Text = "H  工具栏    G  跳页    T  总览\nR  方向    M  模式    Ctrl + 滚轮  缩放", TextWrapping = TextWrapping.Wrap });
        rtl.IsOn = state.RTL; ahead.Value = state.Ahead;
        rtl.Toggled += (_, _) => { state = state with { RTL = rtl.IsOn }; _ = Show(target); };
        ahead.ValueChanged += (_, e) => { state = state with { Ahead = (int)e.NewValue }; _ = Show(target); };
        fit.Click += (_, _) => { state = state with { Wide = !state.Wide }; zoom = 1; _ = Show(target); };
        mode.Click += (_, _) => Mode((state.Mode + 1) % 3);
        full.Click += (_, _) => Fullscreen();
        progress.Maximum = source.Count;
        progress.ValueChanged += (_, e) => { if (!updating) Jump((int)Math.Round(e.NewValue)); };
        number.KeyDown += (_, e) => { if (e.Key == VirtualKey.Enter) { if (int.TryParse(number.Text, out int n)) Jump(n); Focus(FocusState.Programmatic); e.Handled = true; } };
        Loaded += (_, _) => { Focus(FocusState.Programmatic); DispatcherQueue.TryEnqueue(() => _ = Show(target)); };
        view.SizeChanged += (_, _) => { if (view.ActualHeight > 0) _ = Show(target, tops[2] > 0 || visible.Count > 0); };
        view.ViewChanged += (_, _) =>
        {
            if (overview!=null || !Strip || updating || disposed || tops[2] == 0 || target != Current) return;
            int p = Current;
            while (p < source.Count && tops[p + 1] <= view.VerticalOffset + 2) p++;
            while (p > 1 && tops[p] > view.VerticalOffset + 2) p--;
            if (p != Current) _ = Show(p, true);
        };
        sheet.AddHandler(PointerWheelChangedEvent, new PointerEventHandler(Wheel), true);
        sheet.PointerPressed += Start;
        sheet.PointerMoved += Move;
        sheet.PointerReleased += End;
        sheet.PointerCaptureLost += (_, _) => origin = null;
        PreviewKeyDown += (_,e)=>{
            if(overview!=null && OverviewKey(e.Key))e.Handled=true;
        };
        KeyDown += Key;
    }
    public void Mode(int m) { state = state with { Mode = m }; zoom = 1; _ = Show(target); }
    public void Jump(int p) => _ = Show(Math.Clamp(p, 1, source.Count));
    public void Turn(int sign) => Jump(target + sign * Step);
    public void Zoom(double factor) { zoom = factor == 0 ? 1 : Math.Clamp(zoom * factor, .4, 5); _ = Show(target, true); }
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
        Focus(FocusState.Pointer); origin = p.Position; ox = view.HorizontalOffset; oy = view.VerticalOffset; dragging = false;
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
        if (e.OriginalSource is Slider) return; e.Handled = true; var delta = e.GetCurrentPoint(view).Properties.MouseWheelDelta;
        ScrollWheel(delta, InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down));
    }
    internal void ScrollWheel(int delta, bool control = false)
    {
        if (control) Zoom(delta > 0 ? 1.2 : 1 / 1.2);
        else if (Strip || (delta < 0 ? view.VerticalOffset + 1 < view.ScrollableHeight : view.VerticalOffset > 1)) view.ChangeView(null, view.VerticalOffset - delta * 1.2, null, true);
        else Turn(delta < 0 ? 1 : -1);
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
            case VirtualKey.Up: case VirtualKey.Down: view.ChangeView(null, view.VerticalOffset + (key == VirtualKey.Up ? -112 : 112), null, true); break;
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
    readonly System.Runtime.CompilerServices.ConditionalWeakTable<SoftwareBitmapSource, Windows.Graphics.Imaging.SoftwareBitmap> bitmaps = new();
    Task<SoftwareBitmapSource> Fetch(int p)
    {
        if (!cache.TryGetValue(p, out var task)) cache[p] = task = LoadPage(p);
        return task;
    }
    async Task<SoftwareBitmapSource> LoadPage(int p)
    {
        await decoding.WaitAsync();
        try
        {
            if (disposed || Math.Abs(target - p) > (Strip ? 11 : 5)) throw new OperationCanceledException();
            var data = await source.ReadAsync(p);
            var pixels = await Task.Run(() => Pixels.Decode(data));
            ratios[p] = (double)pixels.PixelHeight / pixels.PixelWidth;
            if (disposed) { pixels.Dispose(); throw new OperationCanceledException(); }
            var image = new SoftwareBitmapSource(); await image.SetBitmapAsync(pixels);
            bitmaps.Add(image, pixels); return image;
        }
        finally { decoding.Release(); }
    }
    async Task Warm(int p, int token)
    {
        if (token != revision || p < 1 || p > source.Count) return;
        try { await Fetch(p); } catch { if (token == revision) cache.Remove(p); }
    }
    public async Task Show(int p, bool keep = false)
    {
        if (disposed || view.ActualWidth < 1) return;
        target = p; int token = ++revision;
        foreach (int n in cache.Keys.Where(n => Math.Abs(n - p) > (Strip ? 11 : 5) && !visible.ContainsKey(n)).ToArray()) cache.Remove(n);
        int last = Math.Min(source.Count, p + Step - 1);
        double vw = view.ActualWidth, vh = view.ActualHeight;
        double Width(int n) => Math.Max(1, zoom * (state.Wide ? vw : Math.Min(vw, vh / ratios[n])));
        double offset = keep ? Math.Max(0, view.VerticalOffset - (Strip ? tops[p] : 0)) : 0;
        try
        {
            if (Strip)
            {
                double filled = 0;
                for (int i = p; i <= source.Count && i <= p + 8 && filled < vh + Width(p) * ratios[p] + 4; i++)
                {
                    try { await Fetch(i); } catch when (i > p) { break; }
                    if (token != revision) return;
                    last = i; filled += Width(i) * ratios[i] + 4;
                }
            }
            else await Task.WhenAll(Enumerable.Range(p, last - p + 1).Select(Fetch));
            if (token != revision) return;
            int first = Strip ? Math.Max(1, p - 1) : p;
            if (first < p) { try { await Fetch(first); } catch { first = p; } }
            if (token != revision) return;
            var ids = Enumerable.Range(first, last - first + 1).ToArray();
            double width = vw, height = vh;
            double Single(int i) => Math.Max(1, zoom * (state.Wide ? (vw - 4 * (ids.Length - 1)) / ids.Length : Math.Min((vw - 4 * (ids.Length - 1)) / ids.Length, vh / ratios[i])));
            if (Strip)
            {
                double y = 0;
                for (int i = 1; i <= source.Count; i++) { tops[i] = y; y += Width(i) * ratios[i] + 4; }
                height = Math.Max(vh, y + Math.Max(0, vh - Width(source.Count) * ratios[source.Count] - 4)); width = Math.Max(vw, ids.Max(Width));
            }
            else
            {
                width = Math.Max(vw, ids.Sum(Single) + 4 * (ids.Length - 1));
                height = Math.Max(vh, ids.Max(i => Single(i) * ratios[i]));
            }
            updating = true;
            sheet.Width = width; sheet.Height = height;
            foreach (var i in visible.Keys.Except(ids).ToArray()) { sheet.Children.Remove(visible[i]); visible.Remove(i); }
            double x = (width - ids.Sum(Single) - 4 * (ids.Length - 1)) / 2;
            foreach (int i in state.RTL && !Strip ? ids.Reverse() : ids)
            {
                if (!visible.TryGetValue(i, out var image))
                {
                    image = new Image { Source = cache[i].Result, Stretch = Stretch.Fill }; sheet.Children.Add(image); visible[i] = image;
                }
                image.Width = Strip ? Width(i) : Single(i); image.Height = image.Width * ratios[i];
                Canvas.SetLeft(image, Strip ? (width - image.Width) / 2 : x); Canvas.SetTop(image, Strip ? tops[i] : (height - image.Height) / 2);
                x += image.Width + 4;
            }
            view.UpdateLayout();
            view.ChangeView(keep ? view.HorizontalOffset : (width - vw) / 2, (Strip ? tops[p] : 0) + offset, null, true);
            state = state with { Page = p, Furthest = Archive.nh_progress(Current, state.Furthest, Current, p, source.Count) };
            number.Text = p.ToString(); progress.Value = p; status.Text = "";
            mode.Content = new[] { "单页", "双页", "连续" }[state.Mode] + "  ·  M";
            fit.Content = state.Wide ? "切换适合窗口" : "切换适合宽度";
            updating = false;
            ProgressChanged?.Invoke(state);
            save.Stop(); save.Start();
            foreach (int i in cache.Keys.Where(i => i < first - state.Ahead || i > last + state.Ahead).ToArray()) cache.Remove(i);
            for (int d = 1; d <= state.Ahead && token == revision; d++) await Task.WhenAll(Warm(last + d, token), Warm(first - d, token));
        }
        catch (Exception e)
        {
            if (token != revision) return;
            updating = false; status.Text = "无法显示第 " + p + " 页 · " + e.Message;
            foreach (int i in cache.Keys.Where(i => cache[i].IsFaulted || cache[i].IsCanceled).ToArray()) cache.Remove(i);
        }
    }
    readonly DispatcherTimer save = new() { Interval = TimeSpan.FromMilliseconds(500) };
    void Save()
    {
        save.Stop();
        try { File.WriteAllText(file + ".tmp", JsonSerializer.Serialize(state)); File.Move(file + ".tmp", file, true); }
        catch (IOException) { status.Text = "无法保存阅读进度"; }
    }
    internal string Stats => $"furthest={state.Furthest} cache={cache.Count} offset={view.HorizontalOffset:F0},{view.VerticalOffset:F0} reads={(source as Archive)?.Reads} error={status.Text}";
    public void Dispose()
    {
        if (disposed) return;
        disposed = true; CloseOverview(); revision++; Save(); cache.Clear(); visible.Clear(); sheet.Children.Clear(); source.Dispose();
    }
}
