using System.Windows.Threading;
using System.Windows.Controls.Primitives;
using System.Windows.Shell;
using static NativeShelf.UI.Elements;

namespace NativeShelf.UI;

internal sealed class Place(Route route)
{
    public Route Route = route;
    public double Offset;
    public double? PriorHeader;
    public int? AnchorBook;
    public double WithinRow;
    public int Featured;
    public int ArchiveFocus;
    public int VisiblePage;
    public double PageOffset;
    public string Filter = "";
    internal OnlineRule Refine=OnlineRule.Any;
    internal readonly Dictionary<int,OnlineLabels> Labels=[];
    public string Section = "内页预览";
    public int CommentsPage = 1;
    public string Draft = route.Query;
    public Book? Book;
    public Bookshelf.SeriesBook? Origin;
    public Bookshelf.SeriesReport? Found;
    public readonly HashSet<string> ExpandedParts=[];
    public readonly SortedDictionary<int, Listing> Pages = new();
    public string? Notice;
    public double Zoom = 1;
    public string Name => Route.Area switch
    {
        Area.Detail or Area.Reader => Book?.Summary.Title ?? ("#" + Route.Id),
        Area.Search => Route.Query,
        _ => Route.Title
    };
}
internal sealed class BrowserTab(Route route)
{
    public Place View = new(route);
    public readonly List<Place> Back = [], Forward = [];
}

public partial class Shell : Window
{
    readonly Session session;
    ILibrary Store => session.Store;
    Catalog Api => session.Api;
    Preferences Pref => session.Settings;
    readonly List<BrowserTab> tabs = [];
    BrowserTab current = null!;
    Place Here => current.View;
    Route Route => Here.Route;
    CancellationTokenSource navigation = new();
    CancellationToken Life => navigation.Token;
    readonly CancellationTokenSource closing = new();
    readonly DispatcherTimer toastTimer = new() { Interval = TimeSpan.FromSeconds(3.2) };
    Button back = null!, clearSearch = null!;
    FrameworkElement shortcut = null!;
    readonly List<Button> tabHeaders = [];
    bool compact, focus, started, disposed;
    WindowState oldState;
    ScrollViewer? scroll;
    public bool IsPreview => session.Demo;
    internal event Action<bool>? IconAppearanceChanged;
    internal Task Ready { get; private set; } = Task.CompletedTask;

    internal readonly PageSelection Selection;
    internal Shell(Session session, Route? initial = null, Action<string>? copyText = null, string[]? openFiles = null)
    {
        this.session = session;
        SetTheme(Desk.IsDark, Desk.Books.Appearance);
        InitializeComponent();
        LiquidGlass.Attach(TitleBar,Seascape,LiquidGlass.Kind.Bar);
        LiquidGlass.Attach(Sidebar,Seascape,LiquidGlass.Kind.Dock);
        LiquidGlass.Attach(PagePlate,Seascape,LiquidGlass.Kind.Sheet);
        Selection=new(this,copyText??Copy);
        Width = Math.Min(Width, SystemParameters.WorkArea.Width);
        Height = Math.Min(Height, SystemParameters.WorkArea.Height);
        if (IsPreview) Title += " · 离线演示";
        SystemButtons.Put(Tool("minus", "最小化", () => WindowState = WindowState.Minimized, Ink, 14));
        var maximize = SystemButtons.Put(Tool("single", "最大化 / 还原", () => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized, Ink, 14));
        SystemButtons.Put(Tool("close", "关闭", Close, Ink, 16));
        foreach (Button b in SystemButtons.Children) { b.Width = 45; b.Height = 40; }
        StateChanged += (_, _) => Frame.Margin = WindowState == WindowState.Maximized && !focus ? new Thickness(7) : new Thickness(0);
        openPageButton = TabActions.Put(Control("", TabMenu, "打开的页面  Ctrl+Tab"));
        NewPage.Put(ActionButton("新建", () => { OpenPages.IsOpen = false; NewTab(new()); }, "plus"));
        OpenPages.PreviewKeyDown += (_,e) => { if (e.Key == Key.Escape) { OpenPages.IsOpen = false; e.Handled = true; } };
        Navigation.Put(Tool("menu", "展开或收起侧边栏", NavigationMenu));
        back = Navigation.Put(Tool("back", "返回  Alt+←", () => Travel(false)));
        back.MouseRightButtonUp += (_, _) => Menu(back, [
            ("前进   Alt + →", () => Travel(true), false), ("刷新   F5", Reload, false)]);
        SearchLeft.Put(Icon("search", Muted, 18));
        shortcut = SearchRight.Put(Badge("Ctrl K", Muted, "#E9ECF2").Gap(right: 3));
        clearSearch = SearchRight.Put(Tool("close", "清空搜索", () => { SearchBox.Clear(); SearchBox.Focus(); }, Muted, 14));
        clearSearch.Width=25;clearSearch.Height=26;
        var submit=SearchRight.Put(ActionButton("搜索",()=>RunSearch(SearchBox.Text),main:true).Gap(left:2));
        submit.Padding=new(7,3,7,3);submit.ToolTip="全站搜索  Enter";submit.Visible(false);
        SearchBox.ToolTip = "全站搜索作品、标签或编号    Ctrl+K";
        void SearchHint()
        {
            bool empty = SearchBox.Text.Length == 0;
            Hint.Text = SearchBorder.ActualWidth < 270 ? "全站搜索" : "搜索作品、标签或编号";
            Hint.Visible(empty);
            shortcut.Visible(empty && SearchBorder.ActualWidth >= 266);
            clearSearch.Visible(!empty&&SearchBorder.ActualWidth>=145);submit.Visible(!empty);
        }
        SearchBorder.SizeChanged += (_, _) => SearchHint();
        SearchBox.TextChanged += (_, _) =>
        {
            SearchHint();
            if (started) Here.Draft = SearchBox.Text;
        };
        clearSearch.Visible(false);
        SearchBox.GotKeyboardFocus += (_, _) => { SearchBorder.BorderBrush = Paint(Primary); SearchBorder.Background = Paint(Surface); };
        SearchBox.LostKeyboardFocus += (_, _) => { SearchBorder.BorderBrush = Paint(Line); SearchBorder.Background = Design.StyleId==Design.Paper?Brushes.Transparent:Paint(Pale); };
        SearchBox.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { RunSearch(SearchBox.Text); e.Handled = true; }
            if (e.Key == Key.Down && Store.Recent().Count != 0) { RecentMenu(); e.Handled = true; }
        };
        ToolActions.Put(Tool("time", "最近搜索", RecentMenu).Gap(right: 5));
        ToolActions.Put(Tool("save", "页面书签", Bookmarks).Gap(right: 5));
        ToolActions.Put(ActionButton("筛选", Filters, "filter", outline: true)).ToolTip="高级搜索 · 语言、页数和排序";
        selectionButton = ToolActions.Put(ActionButton("已选 0", Selections, "check", outline: true).Gap(8));
        LibrarySlot.Content = Desk;
        Desk.Attach(this);
        UpdateSelected();
        toastTimer.Tick += (_, _) => DismissNote();
        UndoMessage.Click+=(_,_)=>UndoRecent();
        SizeChanged += (_, _) => { if (started) ArrangeNav(false); };
        Loaded += (_, _) =>
        {
            if (started) return;
            started = true;
            ArrangeNav(true);
            RestoreMobile();
            if(openFiles is {Length:>0})StartWithFiles(openFiles);
            else if (initial == null && Pref.RestoreTabs && Pref.OpenTabs.Count != 0) RestoreWorkspace();
            else NewTab(initial ?? new());
            Desk.Begin();
            if (session.StartupNote != null) Note(session.StartupNote);
        };
        Closing += OnClosing;
        Closed += (_, _) =>
        {
            disposed = true; toastTimer.Stop(); session.Dispose();
        };
    }

    void SavePreferences()
    {
        try { Store.SaveSettings(); } catch (Exception e) { Note(UserError.Explain(e)); }
    }
    Action? pendingUndo;
    void DismissNote()
    {
        pendingUndo=null;toastTimer.Stop();Message.Visible(false);
        UndoMessage.Visible(false);Message.IsHitTestVisible=false;
    }
    void UndoRecent()
    {
        var action=pendingUndo;DismissNote();
        try{action?.Invoke();}catch(Exception error){Note(UserError.Explain(error));}
    }
    internal void UndoNotice(string message,Action action)
    {
        Note(message);
        pendingUndo=action;UndoMessage.Visible(true);Message.IsHitTestVisible=true;
        toastTimer.Interval=TimeSpan.FromSeconds(8);
    }
    void Note(string text)
    {
        if (disposed) return;
        DismissNote();toastTimer.Interval=TimeSpan.FromSeconds(3.2);
        MessageText.Text = text;
        Message.Visible(true); Motion.Fade(Message, .6); toastTimer.Stop(); toastTimer.Start();
    }
    void Busy(bool yes)
    {
        Progress.IsIndeterminate = yes;
        Progress.Visible(yes);
    }
    void Snapshot()
    {
        if (current == null) return;
        if (scroll != null && Route.Area != Area.Reader) Here.Offset = scroll.VerticalOffset;
        Here.VisiblePage = 0;
        // The same record can move from a newspaper column to an inspection pane.
        // Preserve the actual book at the start of the row, including on restore.
        Here.AnchorBook = null;
        if (Route.IsList && activeTiles is { RowHeight: > 0 } grid && displayed.Length > 0 &&
            Here.Offset > 0 && Here.Offset >= grid.HeaderHeight)
        {
            var (i,within) = grid.Bookmark(Here.Offset);
            Here.AnchorBook = displayed[i].Id;
            Here.WithinRow = within;
        }
        if (Route.Area == Area.Latest && activeTiles != null) Here.PriorHeader = activeTiles.HeaderHeight;
        if (Here.Pages.Count > 1 && activeTiles is { RowHeight: > 0 } tiles && displayed.Length > 0)
        {
            int start = Math.Clamp(tiles.FirstAt(Here.Offset), 0, displayed.Length - 1);
            var page = Here.Pages.FirstOrDefault(pair => pair.Value.Result.Any(card => card.Id == displayed[start].Id));
            if (page.Key > 0)
            {
                int item = Array.FindIndex(page.Value.Result, c => c.Id == displayed[start].Id);
                Here.VisiblePage = page.Key;
                Here.PageOffset = Math.Max(0, tiles.RowTop(item) + (Here.Offset - tiles.RowTop(start)) - (page.Key == 1 ? 0 : tiles.HeaderHeight));
            }
        }
        Here.Draft = SearchBox.Text;
    }
    internal void NewTab(Route route, bool activate = true)
    {
        if (tabs.Count >= 24) { Note("最多可打开 24 个标签页。"); return; }
        var tab = new BrowserTab(route);
        tabs.Add(tab);
        if (activate) SelectTab(tab); else DrawTabs();
    }
    void SelectTab(BrowserTab tab)
    {
        if (current == tab) return;
        OpenPages.IsOpen = false;
        Snapshot(); current = tab;
        Start();
    }
    void CloseTab(BrowserTab tab)
    {
        int index = tabs.IndexOf(tab); if (index < 0) return;
        var returnTab = tab == previewTab && tab == current ? trailTab : null;
        if (tab == previewTab || tab == trailTab) { previewTab = null; trailTab = null; }
        tabs.Remove(tab);
        if (tabs.Count == 0) NewTab(new());
        else if (returnTab != null && tabs.Contains(returnTab)) SelectTab(returnTab);
        else if (tab == current) SelectTab(tabs[Math.Min(index, tabs.Count - 1)]);
        else DrawTabs();
    }
    void Push(List<Place> stack)
    {
        stack.Add(Here);
        if (stack.Count > 50) stack.RemoveAt(0);
        if (stack.Count > 5)
        {
            var old = stack[^6]; old.Book = null;
            old.Pages.Clear();
        }
    }
    internal void Go(Route route, bool replace = false, Bookshelf.SeriesBook? origin = null, string? section = null,Place? filteredFrom=null)
    {
        // A deliberate move into a persistent area makes the reused tab a regular tab.
        if (PreviewingQueue && (route.IsDesk || route.IsLocal || route.Area is Area.Latest or Area.Hot or Area.Index or Area.Settings or Area.Favorites or Area.Random or Area.Following or Area.Completion))
        {
            if (route.Area == Area.Explore) { ReturnToQueue(); return; }
            previewTab = null; trailTab = null;
        }
        Snapshot();
        if (!replace) Push(current.Back);
        current.Forward.Clear();
        current.View = new(route) { Origin = origin };
        if(filteredFrom!=null){current.View.Refine=filteredFrom.Refine;current.View.Filter=filteredFrom.Filter;}
        if (section != null) current.View.Section = section;
        Start();
    }
    internal void Travel(bool next)
    {
        var from = next ? current.Forward : current.Back;
        if (from.Count == 0)
        {
            if (!next && PreviewingQueue) { ReturnToQueue(); return; }
            if (!next && Route is { Area:Area.Reader, LocalCopy:true })
            {
                current.Back.Add(new Place(new(Area.Archive)){ArchiveFocus=Route.Id});
                Travel(false);return;
            }
            if (!next && Route.Area == Area.Reader) Go(new(Area.Detail, Id: Route.Id, LocalCopy: Route.LocalCopy), true);
            return;
        }
        Snapshot(); Push(next ? current.Back : current.Forward);
        current.View = from[^1]; from.RemoveAt(from.Count - 1);
        Start();
    }
    internal void Reload()
    {
        Snapshot(); Here.Book = null; Here.Pages.Clear(); Here.Notice = null; Here.Offset = 0;
        Start(true);
    }
    void Start(bool refreshData = false)
    {
        if (disposed) return;
        OpenPages.IsOpen = false;
        Selection.Clear();
        StopHovers();trackingChanged = null; updateSeries=null; refreshSeriesMarks=null;
        navigation.Cancel(); navigation.Dispose(); navigation = new();
        scroll = null; Reader = null; ReaderHeader.Content = null; updateDetailFavorite = null; activeTiles = null; displayed = [];
        Body.Content = null;settingsSearch=null; settingsDirectory=null; refreshAppearance=null; DismissNote();
        if (focus && Route.Area != Area.Reader) ToggleFocus();
        bool reading = Route.Area == Area.Reader;
        Sidebar.Visible(!reading); Tools.Visible(!reading); Navigation.Visible(!reading);
        SetReaderChrome(reading, false); Body.Visible(!Route.IsDesk); LibrarySlot.Visible(Route.IsDesk);
        DrawNav(); DrawTabs();
        Motion.OpenPage(Main, !reading && !refreshData);
        back.Visible(current.Back.Count != 0 && Route.Area != Area.Detail);
        SearchBox.Text = Here.Draft;
        Keyboard.ClearFocus();
        if (Route.IsDesk)
        {
            Busy(false);
            Desk.ShowPage(Route.Area==Area.Favorites ? 1 : (int)Route.Area - (int)Area.Advanced,
                Route.Area==Area.Favorites?Route:null,refreshData,Here.ArchiveFocus);
            Here.ArchiveFocus=0;
            Ready = Task.CompletedTask;
            return;
        }
        Desk.LeavePage();
        Ready = RenderAsync(Here, refreshData, Life);
    }
    async Task RenderAsync(Place at, bool refreshData, CancellationToken ct)
    {
        Busy(true);
        try
        {
            Body.Content = Empty("正在加载…", "", null, null, "cloud");
            if (at.Route.Area == Area.Random)
            {
                Api.Http.Rates.Network.Require(Feature.Detail);
                var id = await Api.Random(ct); ct.ThrowIfCancellationRequested();
                at.Route = new(Area.Detail, Id: id);
            }
            if (at.Route.IsList) await RenderList(at, refreshData, ct);
            else if (at.Route.Area is Area.Following or Area.Completion) await RenderTracking(at, ct);
            else if (at.Route.Area == Area.Series) await RenderSeries(at, refreshData, ct);
            else if (at.Route.Area == Area.Settings) RenderSettings(ct);
            else if (at.Route.Area == Area.Mobile) RenderMobile(ct);
            else if (at.Route.Area == Area.Index) await RenderDirectory(at, refreshData, ct);
            else
            {
                if (at.Book == null || refreshData)
                {
                    var local = Store.Find(at.Route.Id);
                    if (at.Route.LocalCopy || LocalBooks.Independent(at.Route.Id) || Pref.Offline && File.Exists(local?.File))
                    {
                        if (local?.File == null || !File.Exists(local.File)) throw new UserError("找不到已下载的文件。", ErrorKind.Missing);
                        at.Route = at.Route with { LocalCopy = true }; at.Section = "内页预览";
                        at.Book = await Task.Run(() => session.Pictures.Archives.Describe(local.Card, local.File, ct), ct);
                        ct.ThrowIfCancellationRequested();
                        at.Book=at.Book with {Tags=Desk.LocalTags(local.Card.Id)};
                        var status=Desk.FileStatus(local.Card.Id);
                        at.Notice = "本机 "+Path.GetExtension(local.File)[1..].ToUpperInvariant()+" · "+Path.GetFileName(local.File)+(status==""?"":" · "+status);
                    }
                    else
                    {
                        using var use=NetworkScope.Enter(at.Route.Area==Area.Reader?Feature.Reader:Feature.Detail);
                        var data = await Api.Details(at.Route.Id, refreshData, ct);
                        at.Book = data.Value; at.Notice = data.Notice;
                    }
                    ct.ThrowIfCancellationRequested();
                }
                Desk.ObserveBook(at.Book, at.Route.LocalCopy, at.Route.Area == Area.Detail);
                DrawTabs();
                if (at.Route.Area == Area.Detail) RenderDetail(at, at.Book, ct);
                else ShowReader(at, at.Book, ct);
            }
            await Dispatcher.Yield(DispatcherPriority.ContextIdle);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception error) when (!ct.IsCancellationRequested)
        {
            bool auth = error is UserError { Kind: ErrorKind.Auth };
            Body.Content = Empty(auth ? "连接官网账号" : "暂时无法显示", UserError.Explain(error),
                auth ? "打开设置" : "重新加载", auth ? OpenAccountSettings : Reload, auth ? "key" : "offline", () => { if (PreviewingQueue || current.Back.Count > 0) Travel(false); else Go(new(), true); });
            await Dispatcher.Yield(DispatcherPriority.ContextIdle);
        }
        catch (Exception) when (ct.IsCancellationRequested) { }
        finally { if (!ct.IsCancellationRequested) Busy(false); }
    }
    static StackPanel Empty(string title, string note, string? button, Action? action, string icon, Action? back = null)
    {
        var panel = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, MaxWidth = 470 };
        var stamp = Box(Icon(icon, Muted, 27), Pale, 34, 18); stamp.HorizontalAlignment = HorizontalAlignment.Center;
        panel.Put(stamp.Gap(bottom: 15));
        panel.Put(Label(title, 19, Ink, true)).TextAlignment = TextAlignment.Center;
        panel.Put(Label(note, 13, Muted, false, true).Gap(0, 7, 0, 19)).TextAlignment = TextAlignment.Center;
        var actions = panel.Put(Row()); actions.HorizontalAlignment = HorizontalAlignment.Center;
        if (back != null) actions.Put(ActionButton("返回", back, outline: true).Gap(right: 10));
        if (button != null) actions.Put(ActionButton(button, action, main: true));
        return panel;
    }
    void RunSearch(string text)
    {
        try
        {
            var route = Route.FromInput(text);
            if (route.Area == Area.Search) Store.Remember(route.Query);
            Go(route);
        }
        catch (Exception e) { Note(UserError.Explain(e)); }
    }
    void RecentMenu()
    {
        var recent = Store.Recent();
        if (recent.Count == 0) { Note("还没有搜索记录"); return; }
        Menu((Button)ToolActions.Children[ToolActions.Children[0].IsVisible ? 0 : 1], recent.Select(s => (s.Length > 42 ? s[..42] + "…" : s, (Action)(() => RunSearch(s)), false)));
    }
    void ExtraButtons(object sender, MouseButtonEventArgs e)
    {
        if (!started || e.ChangedButton is not (MouseButton.XButton1 or MouseButton.XButton2)) return;
        e.Handled = true;
        if (Mouse.LeftButton == MouseButtonState.Pressed || Mouse.Captured != null) return;
        if (Desk.InDrawer) { if (e.ChangedButton == MouseButton.XButton1) Desk.CloseDrawer(); return; }
        if (Reader?.OverviewVisible == true) { Reader.ToggleOverview(); return; }
        Travel(e.ChangedButton == MouseButton.XButton2);
    }
    void HandleKeys(object sender, KeyEventArgs e)
    {
        if (!started) return;
        if (Selection.KeyDown(e.Key,Keyboard.Modifiers,Keyboard.FocusedElement)){e.Handled=true;return;}
        if (Desk.HandleKey(e)) return;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        bool input = Keyboard.FocusedElement is TextBoxBase or PasswordBox or ComboBox;
        if (Keyboard.FocusedElement is ButtonBase && key == Key.Space ||
            Keyboard.FocusedElement is Slider && key is Key.Left or Key.Right or Key.Up or Key.Down or Key.Home or Key.End or Key.PageUp or Key.PageDown) return;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
        {
            if(!input && Route.Area!=Area.Reader && (Route.Area!=Area.Settings || coverTools?.Root.IsKeyboardFocusWithin==true) &&
                coverTools?.Shortcut(key,Keyboard.Modifiers)==true){e.Handled=true;return;}
            if(key==Key.O&&Keyboard.Modifiers==ModifierKeys.Control)ChooseLocal();
            else if(key==Key.Z&&!input&&pendingUndo!=null&&Keyboard.Modifiers==ModifierKeys.Control)UndoRecent();
            else if (key == Key.D) ToggleBookmark();
            else if (key == Key.T) NewTab(new());
            else if (key == Key.W) CloseTab(current);
            else if (key == Key.Tab) SelectTab(tabs[(tabs.IndexOf(current) + (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? -1 : 1) + tabs.Count) % tabs.Count]);
            else if(key==Key.F&&Route.Area==Area.Settings&&settingsSearch!=null){settingsSearch.Focus();settingsSearch.SelectAll();}
            else if (key is Key.K or Key.F or Key.L && Route.Area != Area.Reader) { SearchBox.Focus(); SearchBox.SelectAll(); }
            else if (!input && Route.Area == Area.Reader && ReaderKeys(key)) { }
            else return;
        }
        else if (Keyboard.Modifiers == ModifierKeys.Alt && key is Key.Left or Key.Right) Travel(key == Key.Right);
        else if (key == Key.Escape && Hover?.Dismiss()==true) { }
        else if (key == Key.Escape && input) Keyboard.ClearFocus();
        else if (input) return;
        else if (key == Key.F5) Reload();
        else if (key == Key.Escape && Reader?.OverviewVisible == true) Reader.ToggleOverview();
        else if (key == Key.Escape && focus) ToggleFocus();
        else if (Route.Area == Area.Reader && ReaderKeys(key)) { }
        else if (key is Key.Escape or Key.Back) Travel(false);
        else return;
        e.Handled = true;
    }
}
