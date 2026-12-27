using System.Windows.Controls.Primitives;
using System.Windows.Shell;
using System.Windows.Threading;
using static NativeShelf.UI.Elements;

namespace NativeShelf.UI;

public partial class Shell
{
    internal ReaderView? Reader;
    WindowChrome? originalChrome;
    void SetReaderChrome(bool reading, bool toolbar)
    {
        Branding.Visible(!reading);
        ReaderHeader.Visible(reading && toolbar);
        ReaderCaption.Visible(reading && !toolbar);
        TitleBar.Visible(!focus || toolbar);
        if (reading)
        {
            TitleBar.Background = Design.ReaderBar;
            TitleBar.BorderBrush = Paint("#323640");
            ReaderCaption.Foreground = Paint("#C5C9D6");
        }
        else
        {
            TitleBar.SetResourceReference(Border.BackgroundProperty, "ChromeBar");
            TitleBar.SetResourceReference(Border.BorderBrushProperty, "BorderColor");
        }
        var buttons = SystemButtons.Children.OfType<Button>().ToArray();
        string[] names = ["minus", "single", "close"];
        for (int i = 0; i < buttons.Length; i++)
            buttons[i].Content = Icon(names[i], reading ? "#E6E9F2" : Ink, i == 2 ? 16 : 14);
        double height = !reading ? Design.BarHeight : toolbar ? 54 : focus ? 0 : 42;
        TitleRow.Height = new(height);
        if (WindowChrome.GetWindowChrome(this) is { } chrome) chrome.CaptionHeight = height;
    }
    void ShowReader(Place at, Book book, CancellationToken ct)
    {
        Reader = new ReaderView(this, at, book, ct);
        Body.Content = Reader.Root;
        Reader.FocusMode(focus);
    }
    bool ReaderKeys(Key key)
    {
        if (key == Key.F11) { ToggleFocus(); return true; }
        return Reader?.KeyPress(key) == true;
    }
    void ToggleFocus()
    {
        if (!focus && Reader == null) return;
        focus = !focus;
        if (focus)
        {
            oldState = WindowState;
            originalChrome = WindowChrome.GetWindowChrome(this);
            WindowState = WindowState.Normal;
            TitleBar.Visible(false); TitleRow.Height = new(0); Frame.BorderThickness = new(0);
            WindowChrome.SetWindowChrome(this, null);
            WindowState = WindowState.Maximized;
            Frame.Margin = new(0);
            Note("专注模式 · 按 Esc 或 F11 退出");
        }
        else
        {
            Message.Visible(false); toastTimer.Stop();
            WindowState = WindowState.Normal;
            WindowChrome.SetWindowChrome(this, originalChrome);
            Frame.BorderThickness = new(1); TitleRow.Height = new(42); TitleBar.Visible(true);
            WindowState = oldState;
        }
        Reader?.FocusMode(focus);
    }

    internal sealed partial class ReaderView
    {
        const string Dark = "#15171D", Bar = "#20232C", Dim = "#C5C9D6";
        readonly Shell shell;
        readonly Place place;
        readonly Book book;
        readonly CancellationToken ct;
        readonly Preferences pref;
        readonly Pictures pictures;
        readonly DockPanel head = new() { Background = Paint(Bar), Height = 54, LastChildFill = true };
        readonly Grid foot = Columns(0, -1, 0);
        Border? sideTools;
        readonly TextBlock counter = Label("",12,White,true);
        TextBlock caption=null!;
        internal void UpdateCaption(string title) {caption.Text=title;caption.ToolTip=title;}
        readonly Border pageBadge;
        internal bool ControlsShown => head.Visibility==Visibility.Visible;
        readonly ScrollViewer viewer = new()
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
            VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
            CanContentScroll = false,
            PanningMode = PanningMode.Both,
            Focusable = false,
            Background = Paint(Dark)
        };
        readonly Canvas pages = new() { Background = Paint(Dark) };
        readonly Slider slider = new()
        {
            Minimum = 1,
            SmallChange = 1,
            LargeChange = 1,
            TickFrequency = 1,
            IsSnapToTickEnabled = true,
            VerticalAlignment = VerticalAlignment.Center,
            IsMoveToPointEnabled = true,
            MinWidth = 64,
            Foreground = Paint(Primary)
        };
        readonly TextBox jump = new()
        {
            Width = 51,
            Height = 29,
            MaxLength = 5,
            FontSize = 13,
            TextAlignment = TextAlignment.Center,
            Foreground = Brushes.White,
            Background = Paint("#353B49"),
            BorderBrush = Paint("#454D5C"),
            Padding = new(4, 2, 4, 2),
            ToolTip = "输入页码后按回车"
        };
        readonly Button prev, next, rtl, fit, zoomLabel;
        readonly Button[] modes = new Button[3];
        readonly Dictionary<int, Sheet> shown = [];
        readonly DispatcherTimer progressTimer = new() { Interval = TimeSpan.FromMilliseconds(160) };
        readonly Dictionary<int,CancellationTokenSource> warming=[];
        int lastVisited = -1;
        bool updating, staging;
        Point? drag;
        Point initial;
        int revision;
        double[] tops = [], widths = [], heights = [];
        public DockPanel Root { get; } = new() { Background = Paint(Dark) };
        public int Page { get; private set; }
        public int VisiblePages => shown.Count;
        public bool Displayed => shown.TryGetValue(Page, out var view) && view.Image.Source != null;
        public double Offset => viewer.VerticalOffset;
        public double DocumentHeight => pages.Height;
        int Total => book.Pages.Length;
        bool Spread => pref.Mode == ReadingMode.Spread;
        bool Strip => pref.Mode == ReadingMode.Strip;
        int Step => Spread ? 2 : 1;
        int Direction => pref.RightToLeft ? -1 : 1;
        public ReaderView(Shell shell, Place place, Book book, CancellationToken ct)
        {
            this.shell = shell; this.place = place; this.book = book; this.ct = ct;
            pref = shell.Pref; pictures = shell.session.Pictures;
            Page = Math.Clamp(place.Route.Page, 1, Total);
            var card = book.Summary;
            shell.ReaderHeader.Content = head; Root.Docked(foot, Dock.Bottom);
            var left = head.Docked(Row().Gap(13), Dock.Left);
            WindowChrome.SetIsHitTestVisibleInChrome(left, true);
            if (shell.PreviewingQueue) left.Put(ReaderButton("返回队列", shell.ReturnToQueue, "back"));
            else left.Put(Tool("back", "返回  Esc", () => shell.Travel(false), White, 20));
            left.Put(ReaderButton("详情", () => shell.Go(new(Area.Detail, Id: book.Id, LocalCopy: place.Route.LocalCopy)), "grid").Gap(6, 0, 14));
            var right = head.Docked(Row().Gap(right: 14), Dock.Right);
            WindowChrome.SetIsHitTestVisibleInChrome(right, true);
            bool independent=LocalBooks.Independent(card.Id);
            if(!independent)right.Put(shell.SelectionControl(card, true).Gap(right: 6));
            right.Put(Tool("bookmark", "收藏当前页为书签  Ctrl+D", shell.ToggleBookmark, Dim));
            var mark = right.Put(Tool("save", "稍后阅读", null, Dim));
            mark.Content = Icon(shell.Store.Find(card.Id)?.Saved > 0 ? "check" : "save", Dim, 18);
            mark.Click += (_, _) => mark.Content = Icon(shell.Mark(card) ? "check" : "save", Dim, 18);
            if(!independent)right.Put(Tool("compass", "从本书探索相似作品", () => shell.Desk.ExploreFrom(book.Id), Dim));
            if(!independent)heart = right.Put(Tool("heart", "官网收藏", () => Favorite(), book.IsFavorited == true ? "#FF7690" : Dim));
            if(place.Route.LocalCopy)right.Put(Tool("folder","打开文件位置",()=>shell.RequestPackage(card),Dim));
            else right.Put(Tool("download", "下载 CBZ", () => shell.RequestPackage(card), Dim));
            if(!independent)right.Put(Tool("copy", "复制当前页链接", () => shell.Copy($"https://nhentai.net/g/{card.Id}/{place.Route.Page}/"), Dim));
            right.Put(Tool("full", "专注模式  F11", shell.ToggleFocus, White).Gap(8));
            caption = head.Put(SelectableLabel(card.Title, 14, White, true).Gap(right: 16));caption.ToolTip=card.Title;
            if (Design.StyleId != Design.Classic) head.Background = Brushes.Transparent;
            foot.Background = Design.ReaderBar; foot.Height = 58;
            var modeBar = foot.Put(Row().Gap(14, 0, 12));
            modeBar.Put(Tool("grid", "内页总览  T", ToggleOverview, White, 17).Gap(right: 12));
            var modeNames = new[] { "单页", "双页", "连续滚动" };
            string[] symbols = ["single", "spread", "strip"];
            for (int i = 0; i < 3; i++)
            {
                var mode = (ReadingMode)i;
                modes[i] = modeBar.Put(Tool(symbols[i], modeNames[i], () => SetMode(mode), Dim, 18).Gap(right: 3));
            }
            rtl = modeBar.Put(ReaderButton("右起", () => { pref.RightToLeft = !pref.RightToLeft; Reconfigure(); }, ""));
            rtl.ToolTip = "从右向左阅读，左右方向键随之切换";
            var progress = foot.Put(Columns(0, -1, 0, 0, 0).Gap(7, 0, 14), 1);
            prev = progress.Put(Tool("left", "向左翻页", () => Turn(-Direction), White));
            slider.Maximum = Total;
            progress.Put(slider.Gap(8, 0, 8), 1);
            next = progress.Put(Tool("right", "向右翻页", () => Turn(Direction), White), 2);
            progress.Put(jump.Gap(7), 3);
            progress.Put(Label("/  " + Total, 13, Dim).Gap(9), 4);
            var zoom = foot.Put(Row().Gap(0, 0, 14), 2);
            fit = zoom.Put(ReaderButton("", () => { pref.FitWidth = !pref.FitWidth; place.Zoom = 1; Reconfigure(); }, ""));
            fit.ToolTip = "适合窗口 / 适合宽度";
            zoom.Put(Tool("minus", "缩小  −", () => Zoom(-1), Dim, 16));
            zoomLabel = zoom.Put(ReaderButton("", () => Zoom(0), "")); zoomLabel.Width = 63; zoomLabel.ToolTip = "恢复默认缩放  0";
            zoom.Put(Tool("plus", "放大  +", () => Zoom(1), Dim, 16));
            ArrangeTools(modeBar,progress,zoom);
            viewport = Root.Put(new Grid());
            viewport.Put(viewer); viewer.Content = pages;
            pageBadge=viewport.Put(Box(counter,"#CE20232C",8).Gap(0,0,18,14));
            pageBadge.Padding=new(11,5,11,5);
            pageBadge.IsHitTestVisible=false;
            pageBadge.VerticalAlignment=VerticalAlignment.Bottom;
            pageBadge.HorizontalAlignment=HorizontalAlignment.Right;
            var floating = viewport.Put(Tool("exit", "退出专注模式", shell.ToggleFocus, White).Gap(0, 14, 18));
            floating.HorizontalAlignment = HorizontalAlignment.Right; floating.VerticalAlignment = VerticalAlignment.Top;
            floating.Background = Paint("#BF20232C"); floating.Opacity = 0;
            floating.MouseEnter += (_, _) => floating.Opacity = 1; floating.MouseLeave += (_, _) => floating.Opacity = 0;
            floating.Visible(shell.focus);
            exit = floating;

            jump.KeyDown += (_, e) =>
            {
                if (e.Key != Key.Enter) return;
                if (int.TryParse(jump.Text, out var p) && p >= 1 && p <= Total) Jump(p);
                else { jump.Text = Page.ToString(); shell.Note("页码范围为 1 到 " + Total); }
                Keyboard.ClearFocus(); e.Handled = true;
            };
            jump.LostKeyboardFocus += (_, _) => jump.Text = Page.ToString();
            slider.ValueChanged += (_, _) =>
            {
                if (updating) return;
                if (slider.IsMouseCaptureWithin) jump.Text = ((int)slider.Value).ToString();
                else Jump((int)slider.Value);
            };
            slider.PreviewMouseLeftButtonUp += (_, _) => Jump((int)slider.Value);
            viewer.SizeChanged += (_, _) => Rebuild(true);
            viewer.ScrollChanged += (_, args) =>
            {
                if (Strip && !staging && args.VerticalChange != 0) ShowRange();
            };
            viewer.PreviewMouseWheel += Wheel;
            viewer.PreviewMouseLeftButtonDown += PanStart;
            viewer.PreviewMouseMove += Pan;
            viewer.PreviewMouseLeftButtonUp += PanEnd;
            viewer.LostMouseCapture += (_, _) => { drag = null; viewer.Cursor = null; };
            grace.Tick+=(_,_)=>DropPending();
            progressTimer.Tick += (_, _) => { progressTimer.Stop(); Commit(); };
            ct.Register(() =>
            {
                progressTimer.Stop();
                DropPending();warming.Clear();
                if (lastImage != null && ConfirmedPage != lastVisited) Record();
            });
            Reconfigure(false);
        }
        readonly Button exit;
        readonly Button? heart;
        internal void UpdateHeart(bool? state) {if(heart!=null)heart.Content = Icon("heart", state == true ? "#FF7690" : Dim);}
        public void FocusMode(bool active)
        {
            if (OverviewVisible) ToggleOverview();
            ShowControls(!active);
            exit.Visible(active);
        }
        // Only rearrange the command surface. All keyboard bindings, slider
        // commits, zoom and reading direction still use the same controls.
        void ArrangeTools(StackPanel modeBar,Grid progress,StackPanel zoom)
        {
            switch(Design.StyleId)
            {
                case Design.Paper:
                    Grid.SetColumn(modeBar,2);
                    Grid.SetColumn(zoom,0);
                    zoom.Margin=new(14,0,4,0);
                    foot.Height=53;
                    var rule=foot.Put(new Border{Height=3,VerticalAlignment=VerticalAlignment.Top,
                        Background=Design.Wash("#FF4167","#FFDB4C",0),IsHitTestVisible=false});
                    Grid.SetColumnSpan(rule,3);
                    slider.Foreground=Design.Solid("#FFE176");
                    break;
                case Design.Night:
                    foot.Height=81;
                    foot.RowDefinitions.Add(new(){Height=new(37)});
                    foot.RowDefinitions.Add(new(){Height=new(44)});
                    Grid.SetRow(modeBar,1);Grid.SetRow(zoom,1);
                    Grid.SetColumn(progress,0);Grid.SetColumnSpan(progress,3);
                    progress.Margin=new(15,2,21,0);
                    var name=foot.Put(Label(book.Summary.Title,13,Dim).Gap(14,0,14,0),1,1);
                    name.TextAlignment=TextAlignment.Center;name.TextTrimming=TextTrimming.CharacterEllipsis;
                    slider.Foreground=Design.Solid("#FFBF7C");
                    break;
                case Design.Sea:
                    foot.Background=Brushes.Transparent;
                    foot.Height=49;foot.Margin=new(14,5,14,9);
                    foot.MaxWidth=1240;
                    var plate=new Border{CornerRadius=new(25),IsHitTestVisible=false,
                        BorderThickness=new(1.2),BorderBrush=Design.Wash("#A4EBFFFF","#3758A6BF",70),
                        Background=Design.Wash("#DE144258","#D51B3243",22)};
                    Grid.SetColumnSpan(plate,3);foot.Children.Insert(0,plate);
                    foreach(var group in new[]{modeBar,zoom})
                    {
                        var glass=new Border{CornerRadius=new(19),Height=37,
                            Background=Design.Solid("#1411F5FA"),Margin=new(9,0,9,0),IsHitTestVisible=false};
                        Grid.SetColumn(glass,Grid.GetColumn(group));
                        foot.Children.Insert(1,glass);
                    }
                    slider.Foreground=Design.Solid("#71E9E6");
                    break;
                case Design.Aurora:
                    foot.Children.Remove(modeBar);
                    modeBar.Orientation=Orientation.Vertical;
                    modeBar.Margin=new(4,9,4,9);
                    foreach(var b in modeBar.Children.OfType<Button>())b.Margin=new(0,4,0,4);
                    sideTools=Root.Docked(new Border{Child=modeBar,Width=59,CornerRadius=new(22),
                        Background=Design.ReaderBar,VerticalAlignment=VerticalAlignment.Center,Margin=new(6,4,9,4)},Dock.Right);
                    foot.Height=52;
                    progress.Margin=new(18,0,20,0);
                    slider.Foreground=Design.Solid("#9EF8E8");
                    break;
                case Design.Inkline:
                    DockPanel.SetDock(foot,Dock.Top);
                    foot.Height=41;jump.FontFamily=Design.Mono;
                    counter.FontFamily=Design.Mono;
                    break;
            }
        }
        void ShowControls(bool show)
        {
            head.Visible(show); foot.Visible(show); pageBadge.Visible(!show);
            sideTools?.Visible(show);
            shell.SetReaderChrome(true, show);
            if (!show) Keyboard.ClearFocus();
        }
        internal void ToggleTools() => ShowControls(!ControlsShown);
        void Favorite()
        {
            var b = shell.FavoriteButton(place, place.Book ?? book, null, ct);
            var popup = new Popup
            {
                PlacementTarget = head,
                Placement = PlacementMode.Bottom,
                StaysOpen = false,
                AllowsTransparency = true,
                HorizontalOffset = Math.Max(0, head.ActualWidth - 230),
                Child = Box(b, Bar, 8, 8)
            };
            popup.IsOpen = true;
        }
        static Button ReaderButton(string caption, Action run, string icon)
        {
            var row = Row();
            if (icon.Length > 0) row.Put(Icon(icon, Dim, 16).Gap(right: 6));
            row.Put(Label(caption, 13, Dim));
            var button = Control(row, run); button.Padding = new(10, 6, 10, 6);
            return button;
        }
        void Reconfigure(bool persist = true)
        {
            if (persist) shell.SavePreferences();
            for (int j = 0; j < modes.Length; j++) modes[j].Background = (int)pref.Mode == j ? Design.ReaderActive : Brushes.Transparent;
            rtl.Background = pref.RightToLeft ? Design.ReaderActive : Brushes.Transparent;
            fit.Content = Label(pref.FitWidth ? "适合宽度" : "适合窗口", 13, Dim);
            Rebuild(true);
        }
        public void SetMode(ReadingMode mode) { pref.Mode = mode; Reconfigure(); }
        public void Zoom(int direction)
        {
            place.Zoom = direction == 0 ? 1 : Math.Clamp(Math.Round(place.Zoom + direction * (place.Zoom >= 2 ? 0.25 : 0.1), 2), 0.4, 4.0);
            Rebuild(true);
        }
        public void Turn(int direction)
        {
            int to = Page + direction * Step;
            if (direction < 0 && Page > 1) Jump(Math.Max(1, to));
            else if (direction > 0 && to <= Total) Jump(to);
            else shell.Note(direction > 0 ? "已到最后一页" : "已是第一页");
        }
        public void Jump(int number)
        {
            if (ct.IsCancellationRequested) return;
            if (OverviewVisible) ToggleOverview();
            Page = Math.Clamp(number, 1, Total);
            if (Strip && tops.Length == Total) Position(tops[Page - 1], false);
            else Rebuild(false);
        }
        void Wheel(object sender, MouseWheelEventArgs e)
        {
            e.Handled = true;
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) { Zoom(Math.Sign(e.Delta)); return; }
            int direction = e.Delta < 0 ? 1 : -1;
            if (Strip || (direction == 1 ? viewer.VerticalOffset + 1 < viewer.ScrollableHeight : viewer.VerticalOffset > 1))
                viewer.ScrollToVerticalOffset(viewer.VerticalOffset - e.Delta * 1.2);
            else Turn(direction);
        }
        void PanStart(object sender, MouseButtonEventArgs e)
        {
            if (e.OriginalSource is DependencyObject element && IsButton(element)) return;
            // Only the middle zone is a fullscreen gesture. Fast double taps
            // at either edge should turn two pages, never switch window mode.
            if (e.ClickCount == 2 && e.GetPosition(viewer).X / viewer.ActualWidth is >= .32 and <= .68)
            { shell.ToggleFocus(); drag = null; e.Handled = true; return; }
            if (!viewer.CaptureMouse()) return;
            moved = false;
            drag = e.GetPosition(viewer);
            initial = new(viewer.HorizontalOffset, viewer.VerticalOffset);
            e.Handled = true;
        }
        static bool IsButton(DependencyObject element)
        {
            for (DependencyObject? o = element; o is Visual; o = VisualTreeHelper.GetParent(o)) if (o is ButtonBase or ScrollBar or Slider or TextBoxBase) return true;
            return false;
        }
        bool moved;
        void Pan(object sender, MouseEventArgs e)
        {
            if (drag == null || e.LeftButton != MouseButtonState.Pressed) return;
            var diff = e.GetPosition(viewer) - drag.Value;
            if (!moved && diff.Length < 5) return;
            moved = true;
            viewer.Cursor = Cursors.Hand;
            viewer.ScrollToHorizontalOffset(initial.X - diff.X);
            viewer.ScrollToVerticalOffset(initial.Y - diff.Y);
        }
        void PanEnd(object sender, MouseButtonEventArgs e)
        {
            if (drag is not Point origin) return;
            var end = e.GetPosition(viewer);
            viewer.ReleaseMouseCapture(); viewer.Cursor = null; drag = null;
            e.Handled = true;
            if (moved || (end - origin).Length >= 5 || end.X < 0 || end.Y < 0 || end.X > viewer.ActualWidth || end.Y > viewer.ActualHeight) return;
            double x = end.X / viewer.ActualWidth;
            if (x < .32) Turn(-Direction);
            else if (x > .68) Turn(Direction);
            else ToggleTools();
        }
        public bool KeyPress(Key k)
        {
            if (k==Key.T) { ToggleOverview(); return true; }
            if (OverviewVisible) return OverviewKey(k);
            switch (k)
            {
                case Key.Left: Turn(-Direction); break;
                case Key.Right: Turn(Direction); break;
                case Key.Space: case Key.PageDown: Turn(1); break;
                case Key.PageUp: Turn(-1); break;
                case Key.Home: Jump(1); break;
                case Key.End: Jump(Total); break;
                case Key.Up: viewer.ScrollToVerticalOffset(viewer.VerticalOffset - 112); break;
                case Key.Down: viewer.ScrollToVerticalOffset(viewer.VerticalOffset + 112); break;
                case Key.Add: case Key.OemPlus: Zoom(1); break;
                case Key.Subtract: case Key.OemMinus: Zoom(-1); break;
                case Key.D0: case Key.NumPad0: Zoom(0); break;
                case Key.Escape when !ControlsShown: ShowControls(true); break;
                case Key.H: ToggleTools(); break;
                case Key.G: ShowControls(true); jump.Focus(); jump.SelectAll(); break;
                case Key.R: pref.RightToLeft = !pref.RightToLeft; Reconfigure(); break;
                case Key.M: SetMode((ReadingMode)(((int)pref.Mode + 1) % 3)); break;
                default: return false;
            }
            return true;
        }
    }
}
