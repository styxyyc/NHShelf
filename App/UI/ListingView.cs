using System.Windows.Threading;
using static NativeShelf.UI.Elements;

namespace NativeShelf.UI;

public partial class Shell
{
    static readonly string[] orderNames = ["最新发布", "今日热门", "本周热门", "本月热门", "总人气"];
    internal Tiles? activeTiles;
    internal Card[] displayed = [];
    async Task RenderList(Place at, bool refreshData, CancellationToken ct)
    {
        var route = at.Route;
        if (route.IsLocal)
        {
            at.Pages.Clear();
            var local = Store.Local(route);
            if (route.Page > Math.Max(1, local.NumPages))
            {
                route = at.Route = route with { Page = Math.Max(1, local.NumPages) };
                local = Store.Local(route);
            }
            at.Pages[route.Page] = local;
        }
        bool needsUpdate = false;
        if (!route.IsLocal && !refreshData && (at.Pages.Count == 0 || at.Notice != null && at.Pages.Count == 1)
            && Api.StaleList(route) is { } stale)
        {
            at.Pages[route.Page] = stale;
            at.Notice = "已显示本机缓存，正在后台更新…";
            needsUpdate = true;
        }
        else if (!route.IsLocal && (at.Pages.Count == 0 || refreshData))
        {
            var list = await Api.List(route, refreshData, ct);
            ct.ThrowIfCancellationRequested();
            at.Pages[route.Page] = list.Value; at.Notice = list.Notice;
        }
        var pages = at.Pages;
        if(at.Refine.UsesTags)await LoadLabels(at,pages.Values.SelectMany(p=>p.Result),ct);
        var host = new DockPanel { Margin = new Thickness(29, 0, 15, 0) };
        var title = host.Docked(Columns(-1, 0).Gap(0, 20, 13, 17), Dock.Top);
        var heading = title.Put(new StackPanel());
        var author = AuthorFor(route);
        string name = route.Area == Area.Tag ? (author != null ? "作者 · " : "标签 · ") + route.Caption : route.Title;
        heading.Put(SelectableLabel(name, 25, Ink, true)).ToolTip = name;
        var subtitle = heading.Put(Label("", 12, Muted).Gap(top: 3));
        var tools = title.Put(Row(), 1);
        if (PreviewingQueue) tools.Put(ActionButton("返回队列", ReturnToQueue, "back", outline: true).Gap(right: 8));
        if (author != null) tools.Put(FollowButton(author, compact).Gap(right: 8));
        if (route.Area == Area.History) tools.Put(ActionButton("全部浏览记录", () => LibraryPage(7), "time", outline: true).Gap(right: 8));
        if (route.Area == Area.Downloads) DownloadTools(host, tools, ct);
        bool searchable = route.IsLocal;
        var filter = tools.Put(new TextBox { Width = compact ? 127 : 165, FontSize = 13, Height = 34, Text = searchable ? route.Query : at.Filter, MaxLength = 512, ToolTip = searchable ? "输入后按回车查询" : "在当前已加载的作品中过滤" });
        var filterHint = Label(route.IsLocal ? "搜索记录" : "筛选已加载作品", 12, Quiet);
        var searchArea = new Grid();
        tools.Children.Remove(filter);
        searchArea.Put(filter);
        filterHint.IsHitTestVisible = false;
        searchArea.Put(filterHint.Gap(9)); filterHint.Visible(filter.Text.Length == 0);
        var clearFilter=searchArea.Put(Tool("close","清空筛选",()=>
        {
            filter.Clear();filter.Focus();
            if(searchable&&route.Query!="")Go(route with{Query="",Page=1});
        },size:13).Gap(right:3));
        clearFilter.HorizontalAlignment=HorizontalAlignment.Right;clearFilter.Width=25;clearFilter.Height=26;
        clearFilter.Visible(filter.Text.Length>0);filter.Padding=new(9,0,28,0);
        System.Windows.Automation.AutomationProperties.SetName(filter,filterHint.Text);
        tools.Put(searchArea.Gap(right: 8));
        Button? refine=null;
        if(!searchable)
        {
            refine=tools.Put(Tool("filter","详细筛选",size:17).Gap(right:7));
        }
        if(searchable)
        {
            var apply=tools.Put(Tool("search","搜索本机记录",()=>Go(route with{Query=filter.Text.Trim(),Page=1})).Gap(right:6));
            apply.Background=Paint(Pale);
        }
        if (route.Area is Area.Search or Area.Tag)
        {
            string[] values = Route.Orders;
            string[] names = orderNames;
            var sort = tools.Put(ActionButton(names[Math.Max(0, Array.IndexOf(values, route.Sort))], null, "sort", outline: true).Gap(right: 9));
            sort.Click += (_, _) => Menu(sort, values.Select((s, i) => (names[i], (Action)(() => Go(route with { Sort = s, Page = 1 },filteredFrom:at)), s == route.Sort)));
        }
        var modes = Row();
        foreach (bool list in new[] { false, true })
        {
            var toggle = modes.Put(Tool(list ? "list" : "grid", list ? "列表视图" : "网格视图", () =>
            {
                if (list == Pref.ListView) return;
                Pref.ListView = list; SavePreferences(); at.Offset = 0; Start();
            }, list == Pref.ListView ? Ink : Quiet, 17));
            toggle.Height=29;
            var label=Row();
            string ink=list==Pref.ListView?Ink:Muted;
            label.Put(Icon(list?"list":"grid",ink,16).Gap(right:5));
            label.Put(Label(list?"列表":"网格",12,ink,list==Pref.ListView));
            toggle.Content=label;toggle.Width=61;
            if(list==Pref.ListView)toggle.Background=Paint(Surface);
        }
        tools.Put(Box(modes, "#EFF1F5", 8, 3));
        var cacheLine = host.Docked(Badge(at.Notice ?? "", "#96631B", "#FFF3D8").Gap(bottom: 12), Dock.Top);
        cacheLine.Visible(at.Notice != null);
        var footer = host.Docked(Columns(-1, 0, -1).Gap(0, 10, 13, 11), Dock.Bottom);
        var range = footer.Put(Label("", 12, Muted));
        var pager = footer.Put(Row(), 1);
        var toTop = footer.Put(ActionButton("顶部", () => scroll?.ScrollToTop(), "up"), 2);
        toTop.HorizontalAlignment = HorizontalAlignment.Right;
        var listArea = host.Put(new Grid());
        var viewer = scroll = listArea.Put(Scroll(new Grid()));
        viewer.Padding = new(0, 0, 12, 0);
        var blank = listArea.Put(new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center });
        blank.Visible(false);
        Card[] cards = [];
        var hovers=PrepareHovers();
        var tiles = activeTiles = new Tiles(viewer, 0, Pref.ListView ? 0 : 160, 18,
            w => Pref.ListView ? 122 : Math.Round(w * 1.365) + 77, (i, w) => Tile(cards[i], w, Pref.ListView, ct));
        if(hovers!=null)tiles.ViewportChanged+=ids=>hovers.Viewport(ids.Where(i=>i<cards.Length).Select(i=>cards[i].Id));
        viewer.Content = tiles;
        FrameworkElement? resume = null;
        var pageCount = Math.Max(1, pages.First().Value.NumPages);
        int first = pages.Keys.First(), last = pages.Keys.Last();
        bool loading = false;
        bool suppress = true;
        var previous = pager.Put(Tool("left", "上一页", () => Change(first - 1)));
        var jump = pager.Put(new TextBox { Width = 57, Height = 29, FontSize = 13, TextAlignment = TextAlignment.Center, MaxLength = 7, ToolTip = "输入页码后按回车" });
        var pagesLabel = pager.Put(Label("", 13, Muted).Gap(9, 0, 5, 0));
        var next = pager.Put(Tool("right", "下一页", () => Change(last + 1)));
        void Change(int page)
        {
            if (page >= 1 && page <= pageCount) Go(route with { Page = page },filteredFrom:searchable?null:at);
            else Note("页码范围是 1 到 " + pageCount);
        }
        jump.KeyDown += (_, e) => { if (e.Key == Key.Enter) { if (int.TryParse(jump.Text, out int num)) Change(num); else Note("请输入有效页码"); e.Handled = true; } };
        void ApplyFilter(OnlineRule rule)
        {
            at.Refine=rule;Refresh();viewer.ScrollToTop();
        }
        void Refresh(bool paging=false)
        {
            first = pages.Keys.First(); last = pages.Keys.Last();
            var all = pages.Values.SelectMany(p => p.Result).DistinctBy(c => c.Id).ToArray();
            var prior=cards;
            cards = displayed = FilterOnline(all.Where(c => at.Filter.Length == 0 || (c.Title + " " + c.JapaneseTitle + " #" + c.Id).Contains(at.Filter, StringComparison.OrdinalIgnoreCase)),at).ToArray();
            bool filtered=at.Filter.Length>0||at.Refine!=OnlineRule.Any;
            if(refine!=null)
            {
                bool active=at.Refine!=OnlineRule.Any;
                refine.Background=Paint(active?Brand:Pale);
                refine.Content=Icon("filter",active?White:Ink,17);
                refine.ToolTip=active?"已筛选 · 点击修改或重置":"详细筛选";
            }
            string pageText = first == last ? "第 " + first + " 页" : $"第 {first} – {last} 页";
            string detail = route.Area switch
            {
                Area.Search => "“" + route.Query + "”",
                Area.Related => "来自 #" + route.Id,
                Area.Hot => "今日人气排行",
                Area.Tag => "按标签浏览",
                Area.Saved => "仅保存在本机",
                Area.History => "按最近阅读时间排列",
                Area.Downloads => "本机 CBZ 文件",
                _ => "按发布时间排序"
            };
            var total = pages.First().Value.Total;
            subtitle.Text = detail + (total != null ? "   ·   共 " + total.Value.ToString("N0") + " 本" : "");
            subtitle.ToolTip = subtitle.Text;
            range.Text = pageText + (filtered?"   ·   筛出 ":"   ·   ") + displayed.Length + " 本";
            pagesLabel.Text = "/  " + pageCount.ToString("N0");
            jump.Text = first.ToString();
            pager.Visible(pageCount > 1); previous.IsEnabled = first > 1; next.IsEnabled = last < pageCount;
            blank.Visible(displayed.Length == 0); viewer.Visible(displayed.Length != 0);
            if (displayed.Length == 0)
            {
                bool searching = filtered || route.Query != "";
                string hint = route.Area switch
                {
                    Area.Saved => "点击封面上的书签，就能在这里继续阅读。",
                    Area.Downloads => "在详情页选择下载 CBZ，完成后会在这里显示。",
                    Area.History => "开始阅读后，这里会显示最近浏览的作品和页码。",
                    _ => "可以调整搜索条件，或返回最新上架。"
                };
                blank.Content = Empty(searching ? "没有匹配的作品" : "还没有作品", searching ? "试试其他关键词或筛选条件。" : hint,
                    filtered ? "清除筛选" : "浏览最新", () => { if (filtered){filter.Clear();ApplyFilter(OnlineRule.Any);}else Go(new()); }, "book");
            }
            bool home = Pref.ResumeShelf && route.Area == Area.Latest && first == 1 && !filtered;
            tiles.SetHeader(home ? resume ??= ResumeShelf(ct) : null);
            if(paging)tiles.Reindex(prior,cards);else tiles.Refresh(displayed.Length);
        }
        filter.TextChanged += (_, _) =>
        {
            filterHint.Visible(filter.Text.Length == 0);clearFilter.Visible(filter.Text.Length>0);
            if (searchable) return;
            at.Filter = filter.Text.Trim(); Refresh(); viewer.ScrollToTop();
        };
        filter.KeyDown += (_, e) =>
        {
            if(e.Key==Key.Escape&&filter.Text.Length>0){filter.Clear();e.Handled=true;return;}
            if (e.Key == Key.Enter && searchable) { Go(route with { Query = filter.Text.Trim(), Page = 1 }); e.Handled = true; }
        };
        async Task Append(bool later)
        {
            if (loading || suppress || ct.IsCancellationRequested || !Pref.AutoLoad || !route.CanAppend || at.Filter.Length != 0) return;
            int number = later ? last + 1 : first - 1;
            if (number < 1 || number > pageCount) return;
            loading = true; Busy(true);
            range.Text = "正在加载第 " + number + " 页…";
            try
            {
                var data = await Api.List(route with { Page = number }, false, ct);
                ct.ThrowIfCancellationRequested();
                if(at.Refine.UsesTags)await LoadLabels(at,data.Value.Result,ct);
                if (data.Value.Result.Length == 0) { if (later) pageCount = last; Refresh(); Note("此页没有可显示的作品。"); return; }
                int oldIndex = Math.Clamp(tiles.FirstVisible, 0, Math.Max(0, displayed.Length - 1));
                int anchor = displayed.Length == 0 ? 0 : displayed[oldIndex].Id;
                double dy = viewer.VerticalOffset - tiles.RowTop(oldIndex);
                pages[number] = data.Value;
                if (pages.Count > 3) pages.Remove(later ? first : last);
                pageCount = Math.Max(1, data.Value.NumPages);
                at.Route = route with { Page = pages.Keys.First() };
                Refresh(true);
                int index = Array.FindIndex(displayed, c => c.Id == anchor);
                if (index >= 0) viewer.ScrollToVerticalOffset(tiles.RowTop(index) + dy);
                if (data.Notice != null) Note(data.Notice);
                await Dispatcher.Yield(DispatcherPriority.ContextIdle);
            }
            catch (Exception ex) { if (!ct.IsCancellationRequested) { Note(UserError.Explain(ex)); range.Text = "加载失败 · 滚动重试"; } }
            finally { loading = false; if (!ct.IsCancellationRequested) Busy(false); }
        }
        viewer.PreviewMouseWheel += (_, e) =>
        {
            if (e.Delta < 0 && viewer.VerticalOffset >= viewer.ScrollableHeight - 2) _ = Append(true);
            if (e.Delta > 0 && viewer.VerticalOffset <= 2) _ = Append(false);
        };
        viewer.ScrollChanged += (_, e) =>
        {
            if (e.ExtentHeightChange != 0 || e.ViewportHeightChange != 0) return;
            if (e.VerticalChange > 0 && e.VerticalOffset >= viewer.ScrollableHeight - 2) _ = Append(true);
            if (e.VerticalChange < 0 && e.VerticalOffset <= 2) _ = Append(false);
        };
        if(refine!=null)refine.Click+=(_,_)=>RefinePopup(refine,at,ApplyFilter,ct);
        Body.Content = host; Refresh();
        await Dispatcher.Yield(DispatcherPriority.ContextIdle);
        if (ct.IsCancellationRequested) return;
        viewer.ScrollToVerticalOffset(at.Offset);
        await Dispatcher.Yield(DispatcherPriority.ContextIdle);
        suppress = false;
        if (needsUpdate && !ct.IsCancellationRequested) _ = UpdateStale();
        async Task UpdateStale()
        {
            try
            {
                var data = await Api.List(route, true, ct);
                if (ct.IsCancellationRequested) return;
                if (data.Stale) at.Notice = data.Notice;
                else if (Mouse.LeftButton!=MouseButtonState.Pressed && viewer.VerticalOffset < 2 && pages.Count == 1 && at.Filter.Length == 0 && at.Refine==OnlineRule.Any && !filter.IsKeyboardFocusWithin)
                {
                    at.Notice = null; pages[route.Page] = data.Value;
                    pageCount = Math.Max(1, data.Value.NumPages);
                    Refresh();
                }
                else at.Notice = "已更新本机缓存，按 F5 查看新目录。";
            }
            catch (Exception ex)
            {
                if (ct.IsCancellationRequested) return;
                at.Notice = "保留本机缓存 · " + UserError.Explain(ex);
            }
            ((TextBlock)cacheLine.Child).Text = at.Notice ?? "";
            cacheLine.Visible(at.Notice != null);
        }
    }
}
