using NativeShelf.UI;
using static NativeShelf.UI.Elements;
using E = NativeShelf.UI.Elements;
using CoreCard = NativeShelf.Core.Card;

namespace NativeShelf.Bookshelf;

internal partial class Shelf
{
    // The same viewport, cards and input affordances as the online catalog.
    // Advanced commands continue to use the 4.5 selection and task models.
    int locateBook;
    CollectionView? nativeList;
    CancellationTokenSource? pageLife;
    readonly double[] offsets = new double[9];
    internal Tiles? CurrentTiles => nativeList?.Tiles ?? taskTiles;
    internal int MatchCount => matched.Count;
    internal int[] ShownIds => nativeList?.Ids ?? [];
    internal bool Eligible(int id) => Free(id);
    internal void ManageGroups(int id) => GroupsPane(id);
    internal void PickFromGrid(int id) => Toggle(id);
    internal void EditFromCard(CoreCard card) => UpdateFavorite(card.Id,!IsSaved(card.Id),null,card);
    internal void Prioritize(int id) => Priority(id);
    static readonly object RangeSurface = new();
    internal void CardInput(Button hit, CoreCard card)
    {
        hit.PreviewMouseLeftButtonDown += (_, e) =>
        {
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
            {
                e.Handled = true; Range(card.Id);
            }
        };
        hit.Tag = RangeSurface;
        if (!LocalBooks.Independent(card.Id)&&db.Covers && !files.ContainsKey(card.Id)) AttachHover(hit, card.Id);
    }
    void RememberListPosition()
    {
        if (away) return;
        if (nativeList != null) offsets[view] = nativeList.Offset;
        else if (taskViewer != null) offsets[view] = taskViewer.VerticalOffset;
    }
    void DetachNativePage()
    {
        if(projection?.Busy==true)CancelProjection();
        pageLife?.Cancel(); pageLife?.Dispose(); pageLife = null;
        nativeList = null; taskTiles = null; taskViewer = null; queueSurface=null; taskText=null; taskBar=null;
        pageSlot.Content = null;
    }
    bool ShowNativePage()
    {
        if (host == null) return false;
        bool catalog = view is 1 or 3 or 5 or 7;
        bool native = catalog || view is 2 or 4;
        foreach (var e in new FrameworkElement[] { paneHeading, filters, scroll, bar }) e.Visible(!native);
        pageSlot.Visible(native);
        cachePanel.Visible(!testing && (Scope().Length > 0 || Busy));
        taskStatus.Visible(!testing || Busy || view is 1 or 2 or 4 or 5);
        DetachNativePage();
        if (!native) return false;
        StopOfferCovers();
        pageLife = new();
        if (catalog)
        {
            nativeList = new CollectionView(this, pageLife.Token);
            nativeList.Open();
            locateBook=0;
        }
        else DrawTransfers(pageLife.Token);
        return true;
    }

    static Button Choice(string[] options, int index, Action<int> choose, string icon = "")
    {
        var button = ActionButton("", null, outline: true);
        void PaintTitle(int current)
        {
            var title = E.Row();
            if (icon.Length != 0) title.Put(Icon(icon, Muted, 15).Gap(right: 6));
            title.Put(Label(options[current], 13));
            title.Put(Icon("down", Muted, 12).Gap(8));
            button.Content = title; button.ToolTip = options[current];
        }
        index = Math.Clamp(index, 0, options.Length - 1);
        PaintTitle(index);
        button.Click += (_, _) => Menu(button, options.Select((s, i) => (s, (Action)(() =>
        {
            index = i; PaintTitle(index); choose(index);
        }), index == i)));
        return button;
    }

    sealed partial class CollectionView(Shelf owner, CancellationToken lifetime)
    {
        readonly int target=owner.locateBook;
        readonly Library library = owner.db;
        readonly Shell window = owner.host!;
        readonly int section = owner.view;
        readonly ScrollViewer viewer = Scroll(new Grid());
        readonly StackPanel end = E.Row();
        readonly StackPanel batch = E.Row();
        readonly TextBlock status = Label("", 12, E.Muted);
        readonly TextBlock total = Label("", 12, E.Muted);
        readonly ContentControl blank = new() { HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center };
        readonly TextBox input = new() { MaxLength = 512, Height = 35, Padding = new(12, 4, 35, 4) };
        readonly TextBox jump = new() { Width = 54, Height = 30, TextAlignment = TextAlignment.Center, MaxLength = 7, ToolTip = "输入页码后按回车" };
        readonly TextBlock pages = Label("", 13, E.Muted);
        readonly System.Windows.Threading.DispatcherTimer debounce = new() { Interval = TimeSpan.FromMilliseconds(125) };
        Button previous = null!, next = null!, batchAction = null!, clear = null!;
        bool populated, filtered, pending;
        void Pending(bool value)
        {
            pending = value;
            end.IsEnabled = !value;
            batch.IsEnabled = !value;
            viewer.IsHitTestVisible = !value;
            if (value) total.Text = "正在筛选…";
        }
        int revision;
        HashSet<int> priorPicks = [];
        public Tiles? Tiles { get; private set; }
        public int[] Ids { get; private set; } = [];
        bool Paged => library.ReaderState.Paged;
        bool IsList => owner.Settings.ListView;
        public double Offset => viewer.VerticalOffset;
        readonly StackPanel actions = E.Row();
        public void UpdateCommands()
        {
            actions.Children.Clear();
            if (section==1 && owner.Syncing)
                actions.Put(ActionButton("暂停更新",owner.PauseSync,outline:true).Gap(right:7));
            if (section==1 && owner.Running(Work.Labels))
                actions.Put(ActionButton("停止补全",()=>owner.Stop(Work.Labels),outline:true).Gap(right:7));
            if (section == 1)
            {
                owner.syncInfo = status;
                status.Text=owner.CollectionStatus;
                if(owner.FavoritePagesPending)
                {
                    var loadMore=actions.Put(ActionButton("加载更多",owner.ReadMoreFavorites,"down",outline:true).Gap(right:7));
                    loadMore.IsEnabled=!owner.QueryingFavorites;
                }
                var complete=actions.Put(ActionButton(window.IsCompact ? "补全" : "补全系列", () => window.Go(new(Area.Completion)), "layers", outline: true).Gap(right: 7));
                complete.ToolTip="查找已收藏作品的续集和其他版本";
                if(owner.key==""||owner.keyUnreadable)
                    actions.Put(ActionButton("连接账号",()=>window.Go(new(Area.Settings)),"user",true));
                else if(!owner.Syncing)
                {
                    bool paused=owner.Paused&&!owner.UseProjection;
                    var button=actions.Put(ActionButton(paused?"继续更新":"刷新",owner.RefreshPage,"reload",true));
                    button.ToolTip=paused?$"从第 {library.CursorState!.Next} 页继续读取收藏":"刷新官网收藏    F5";
                    button.IsEnabled=!owner.QueryingFavorites;
                }
            }
            else if (section == 3)
            {
                actions.Put(ActionButton("批量导入", owner.Import, "plus", outline: true).Gap(right: 8));
                actions.Put(ActionButton("复制编号", () => { if (!pending) window.CopyIds(owner.matched); }, "copy", outline: true).Gap(right: 8));
                actions.Put(ActionButton("清空已选", () =>
                {
                    int[] cleared=[..library.Pick];if(cleared.Length==0)return;
                    library.Pick.Clear();owner.Changed();
                    window.UndoNotice($"已清空 {cleared.Length:N0} 本已选作品",()=>
                    {
                        if(!ReferenceEquals(library,owner.db))return;
                        var chosen=library.Pick.ToHashSet();
                        var restore=cleared.Where(id=>owner.Free(id)&&chosen.Add(id)).ToArray();
                        library.Pick.InsertRange(0,restore);owner.Changed();
                        window.Notice($"已恢复 {restore.Length:N0} 本到已选清单");
                    });
                }, "delete", outline: true));
            }
            else if (section == 5)
            {
                actions.Put(ActionButton("打开文件",window.ChooseLocal,"book",true).Gap(right:8)).ToolTip="打开文件并加入书架    Ctrl+O";
                actions.Put(ActionButton("打开目录", owner.OpenDir, "folder", outline: true).Gap(right: 8));
                var verify = actions.Put(ActionButton("校验文件", owner.VerifyFiles, "check", outline: true));
                verify.IsEnabled = !owner.Running(Work.Verify) && owner.files.Count > 0;
                if(owner.Running(Work.Verify))actions.Put(ActionButton("停止校验",()=>owner.Stop(Work.Verify),outline:true).Gap(7));
            }
            else
            {
                actions.Put(ActionButton("仅看阅读记录", () => window.Go(new(Area.History)), "book", outline: true).Gap(right: 7));
                actions.Put(ActionButton("清除历史", owner.ClearVisits, "delete", outline: true));
            }
            var more = actions.Put(Tool("more", "更多书架操作").Gap(7));
            more.Click += (_, _) => More(more);
        }
        public void Open()
        {
            var pane = new DockPanel { Margin = new(2, 1, 0, 0) };
            owner.pageSlot.Content = pane;
            var heading = pane.Docked(Columns(-1, 0).Gap(bottom: 13), Dock.Top);
            var title = heading.Put(new StackPanel());
            title.Put(Label(owner.titles[section], 25, E.Ink, true));
            title.Put(status.Gap(0, 3, 10));
            status.SetBinding(FrameworkElement.ToolTipProperty, new System.Windows.Data.Binding("Text") { Source = status });
            heading.Put(actions,1);
            UpdateCommands();
            var tools = pane.Docked(Columns(-1, 0).Gap(0, 0, 0, 17), Dock.Top);
            var search = tools.Put(new Grid().Gap(right: 10));
            input.Text = owner.query;
            owner.searchBox = input;
            bool official=section==1 && owner.CanReadFavorites;
            input.ToolTip=official?"输入标题、编号、作者或标签在本机筛选，按 Enter 搜索官网收藏":"标题、编号、已知作者或标签    Ctrl+F";
            search.Put(input);
            var hint = search.Put(Label(official?"筛选收藏 · 回车搜官网":"在此查找作品或作者", 13, Quiet).Gap(12, 0, official?55:30));
            hint.IsHitTestVisible = false;
            clear = search.Put(Tool("close", "清空筛选文字", () => input.Clear(), E.Muted, 13));
            clear.HorizontalAlignment = HorizontalAlignment.Right;
            void ApplySearch()
            {
                if(official && input.Text.Trim()!="")
                {
                    debounce.Stop();filtered=false;
                    owner.requestedOffset=0;owner.submitted=input.Text.Trim();
                    owner.page=1;owner.offsets[1]=0;viewer.ScrollToTop();
                    owner.StartProjection(true);
                }
                else FilterNow();
            }
            if(official)
            {
                input.Padding=new Thickness(10,4,62,4);
                var searchSite=search.Put(Tool("search","在官网收藏中搜索    Enter",ApplySearch,E.Muted,15).Gap(right:2));
                searchSite.HorizontalAlignment=HorizontalAlignment.Right;searchSite.Width=29;
                clear.Margin=new Thickness(0,0,28,0);clear.Width=26;
                System.Windows.Automation.AutomationProperties.SetName(input,"筛选收藏，按回车在官网搜索");
            }
            void UpdateInput() { hint.Visible(input.Text.Length == 0); clear.Visible(input.Text.Length > 0); }
            UpdateInput();
            input.TextChanged += (_, _) =>
            {
                if(official)owner.requestedOffset=0;
                UpdateInput(); owner.query = input.Text; owner.page = 1; filtered = true;
                // Queue the reset with this edit. A scroll or restoration that
                // arrives during the debounce must never be overwritten later.
                owner.offsets[section]=0;
                viewer.ScrollToTop();
                if(official&&owner.submitted!=""&&owner.submitted!=owner.query.Trim())
                {
                    owner.submitted=""; owner.CancelProjection();UpdateCommands();
                    if(owner.UseProjection)owner.StartProjection(false);
                    else if(owner.query.Length==0)owner.OpenFavorites();
                }
                Pending(true); computing?.Cancel(); revision++; debounce.Stop(); debounce.Start();
            };
            input.KeyDown += (_, e) => { if (e.Key == Key.Enter) { ApplySearch(); e.Handled = true; } };
            debounce.Tick += (_, _) => FilterNow();
            lifetime.Register(debounce.Stop);
            var filters = tools.Put(E.Row(), 1);
            string[] options=section==1 ? ["最近收藏","最新发布","收藏最多","页数升序","页数降序","标题排序","最早发布"] :
                ["原始顺序","最新发布","收藏最多","页数升序","页数降序","标题排序"];
            filters.Put(Choice(options,owner.sort,value=>
            {
                owner.sort=value;
                if(section==1)
                {
                    owner.CancelProjection();
                    UpdateCommands();
                    if(owner.UseProjection)owner.StartProjection(false);
                }
                Reset();
            },"sort").Gap(right:7));
            if (section != 7)
                filters.Put(Choice(["全部语言", "中文", "日文", "英文", "语言未知"], owner.localLang, value => { owner.localLang = value; Reset(); }).Gap(right: 7));
            if (section == 1)
            {
                filters.Put(Choice(["全部状态", "可下载", "已下载", "队列中", "已勾选"], owner.filter, value => { owner.filter = value; Reset(); }).Gap(right: 7));
                filters.Put(ActionButton(owner.rule == new SelectionRule() ? "筛选" : "筛选中", owner.FiltersPane, "filter", active: owner.rule != new SelectionRule(), outline: true).Gap(right: 8));
            }
            var modes = E.Row();
            foreach (bool list in new[] { false, true })
            {
                var b = modes.Put(Tool(list ? "list" : "grid", list ? "列表视图" : "网格视图", () =>
                {
                    if (IsList == list) return;
                    owner.RememberListPosition(); owner.Settings.ListView = list; owner.SaveSettings();
                    owner.Render();
                }, IsList == list ? E.Ink : Quiet, 17));
                b.Width = 32; b.Height = 29; if (IsList == list) b.Background = Paint(Surface);
            }
            filters.Put(E.Box(modes, "#EFF1F5", 8, 3));
            var bottom = pane.Docked(Columns(-1, 0, 0).Gap(0,11,0,owner.taskStatus.Visibility == Visibility.Visible ? 0 : 11), Dock.Bottom);
            bottom.Put(total);
            bottom.Put(batch, 1);
            bottom.Put(end, 2);
            previous = batch.Put(Tool("left", "上一页", () => Page(owner.page - 1)));
            batch.Put(jump);
            jump.KeyDown += (_, e) => { if (e.Key == Key.Enter) { if (int.TryParse(jump.Text, out int p)) Page(p); else jump.Text = owner.page.ToString(); e.Handled = true; } };
            batch.Put(pages.Gap(7));
            next = batch.Put(Tool("right", "下一页", () => Page(owner.page + 1)).Gap(right: 6));
            if (section != 5)
            {
                end.Put(ActionButton(Paged ? "全选本页" : "全选本屏", () => SelectScreen(true)).Gap(right: 3));
                end.Put(ActionButton(Paged ? "取消本页" : "取消本屏", () => SelectScreen(false)).Gap(right: 6));
                batchAction = end.Put(ActionButton("", () =>
                {
                    if (pending || lifetime.IsCancellationRequested) return;
                    if (section != 3) { owner.Go(3); return; }
                    int n = library.Enqueue(owner.matched.ToArray(), owner.files);
                    owner.SaveChanges(); owner.Go(4); window.Notice($"已加入 {n} 本，点击开始下载后才会下载。");
                }, main: true));
            }
            else end.Put(ActionButton("回到顶部", viewer.ScrollToTop, "up"));
            var region = pane.Put(new Grid());
            region.Put(viewer);
            viewer.Padding = new(0, 0, 12, 0);
            viewer.PanningMode = PanningMode.VerticalOnly;
            region.Put(blank); blank.Visible(false);
            Tiles = new(viewer, 0, IsList ? 0 : Math.Clamp(library.CardWidth - 25, 125, 245), 16,
                width => IsList ? 122 : Math.Round(width * 1.365) + 77,
                (index, width) =>
                {
                    var tile=window.Tile(owner.CardFor(Ids[index]),width,IsList,lifetime,managed:true);
                    if(Ids[index]==target && tile is Grid grid)
                        grid.Children.Add(new Border{BorderBrush=Paint(Brand),BorderThickness=new(2),
                            CornerRadius=new(10),IsHitTestVisible=false});
                    return tile;
                }) { FitFirstRow = !IsList };
            viewer.Content = Tiles;
            if (section != 5) InstallRangeSelection(Tiles);
            if(section==1)
            {
                viewer.ScrollChanged+=(_,e)=>
                {
                    if(e.VerticalChange>0 && e.ExtentHeightChange==0 && !Paged && viewer.VerticalOffset>=viewer.ScrollableHeight-8 &&
                       owner.Settings.AutoLoad && owner.FavoritePagesPending && !lifetime.IsCancellationRequested)
                        owner.ReadMoreFavorites();
                };
                if(owner.UseProjection)owner.StartProjection(false);
            }
            owner.KickCache();
            Refresh(restore: true);
        }
    }
}
