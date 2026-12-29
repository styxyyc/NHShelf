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
        bool seaHome=Design.Glass && route.Area==Area.Latest;
        bool inspect=Design.StyleId==Design.Inkline;
        var surface=Columns(0,-1,0);
        DisplayStand? stand=seaHome||inspect ? new(this,at,seaHome) : null;
        if(stand!=null) surface.Put(stand.Panel,seaHome?0:2);
        var host = surface.Put(new DockPanel { Margin = Design.StyleId switch
        {
            Design.Sea => new(20,0,12,0), Design.Aurora => new(20,0,7,0),
            Design.Inkline => new(16,0,3,0), Design.Night => new(22,0,5,0), _=>new(29,0,15,0)
        }},1);
        var title = host.Docked(Columns(-1, 0).Gap(0, 20, 13, 17), Dock.Top);
        if(seaHome)
        {
            var headingPlate=title.Put(GlassSheet().Gap(-16,-8,-11,-8));
            headingPlate.Visible(true);
            headingPlate.CornerRadius=new(18);
            Grid.SetColumnSpan(headingPlate,2);
            LiquidGlass.Attach(headingPlate,Seascape,LiquidGlass.Kind.Label,title);
        }
        var heading = title.Put(new StackPanel());
        var author = AuthorFor(route);
        string name = route.Area == Area.Tag ? (author != null ? "作者 · " : "标签 · ") + route.Caption : route.Title;
        var headText=heading.Put(SelectableLabel(name, 25, Ink, true));
        headText.ToolTip = name;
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


        var cacheLine = host.Docked(Badge(at.Notice ?? "", "#96631B", "#FFF3D8").Gap(bottom: 12), Dock.Top);
        cacheLine.Visible(at.Notice != null);
        var footer = host.Docked(Columns(-1, 0, -1).Gap(0, 10, 13, 11), Dock.Bottom);
        if (Design.Glass && route.Area == Area.Latest)
        {
            var plate = footer.Put(GlassSheet().Gap(-13,-5,-12,-5));
            plate.Visible(true);
            plate.CornerRadius=new(18);
            LiquidGlass.Attach(plate,Seascape,LiquidGlass.Kind.Label,footer);
            Grid.SetColumnSpan(plate,3);
        }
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
        var format=BookFormat.For(Pref.ListView,Desk.Books.CardWidth);
        int arrival=0;
        var tiles = activeTiles = new Tiles(viewer,0,format,(i,w)=>
        {
            var card=cards[i];
            var tile=Tile(card,w,format.List,ct,entrance:arrival++);
            if(inspect && !format.List && stand!=null)
            {
                tile.MouseEnter+=(_,_)=>stand.Inspect(card);
                tile.GotKeyboardFocus+=(_,_)=>stand.Inspect(card);
            }
            return tile;
        }) { FitFirstRow=Design.StyleId is Design.Night or Design.Sea or Design.Aurora };
        if(hovers!=null)
        {
            tiles.ViewportChanged+=ids=>hovers?.Viewport(ids.Where(i=>i<cards.Length).Select(i=>cards[i].Id));
            viewer.SizeChanged+=(_,_)=>hovers?.Dismiss();
        }
        viewer.Content = tiles;
        FrameworkElement? resume = null;
        bool shortWindow = ActualHeight < 705;
        bool CanSplit() => ActualWidth >= (seaHome?1070:1170) && ActualHeight >= (seaHome?705:660);
        bool split = CanSplit();
        void ChangeFormat(int width)
        {
            if(ct.IsCancellationRequested)return;
            // A list uses different hit targets. Release the old previews and
            // pending transfers before binding new targets in the same viewer.
            if(format.List!=Pref.ListView && hovers!=null)hovers=PrepareHovers();
            format=BookFormat.For(Pref.ListView,width);
            if(inspect && stand!=null)stand.Panel.Visible(split && !format.List && cards.Length>0);
            tiles.Reformat(format);
        }
        var sizing=new CoverTools(this,ChangeFormat,_=>ChangeFormat(Desk.Books.CardWidth),wideModes:true);
        toTop.PreviewMouseLeftButtonDown+=(_,_)=>sizing.CancelScroll();
        tools.Put(sizing.Root);
        sizing.Adapt(title,tools,164);
        sizing.Attach(viewer);
        sizing.Connect(tiles);
        void FitHeading()
        {
            ArrangeCatalogHeader(title,heading,headText,subtitle,footer,range,shortWindow);
        }
        FitHeading();
        Card? hero = null;
        bool home=false;
        void ChangeHeader()
        {
            if (ct.IsCancellationRequested || cards.Length == 0) return;
            double delta = viewer.VerticalOffset - tiles.HeaderHeight;
            bool atTop = viewer.VerticalOffset < 1;
            var mark=tiles.Bookmark(viewer.VerticalOffset);
            resume = null;
            RenderHeader();
            tiles.Resize(cards.Length);
            viewer.ScrollToVerticalOffset(atTop ? 0 : delta<0 ? Math.Max(0,tiles.HeaderHeight + delta)
                : tiles.Restore(mark.Index,mark.Inset));
        }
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
            sizing.CancelScroll();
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
            home = route.Area == Area.Latest && first == 1 && !filtered && cards.Length > 0;
            RenderHeader();
            if(paging)tiles.Reindex(prior,cards);else tiles.Refresh(displayed.Length);
        }
        void RenderHeader()
        {
            if (home && !ReferenceEquals(hero,cards[0])) { hero = cards[0]; resume = null; }
            bool pinned=split && (inspect ? !format.List && displayed.Length>0 : seaHome && home);
            if (stand!=null)
            {
                stand.Panel.Visible(pinned);
                stand.Panel.Width=seaHome ? Math.Clamp(ActualWidth*.25,258,365) : Math.Clamp(ActualWidth*.194,232,322);
                stand.Set(displayed);
            }

            tiles.SetHeader(home ? resume ??= HomeHeader(at,cards,ct,shortWindow,seaHome && pinned) : null);
        }

        if(stand!=null || Design.StyleId!=Design.Classic)
        {
            surface.SizeChanged += (_,_) =>
            {
                if (ct.IsCancellationRequested) return;
                if(stand!=null)stand.Panel.Width=seaHome ? Math.Clamp(ActualWidth*.25,258,365) : Math.Clamp(ActualWidth*.194,232,322);
                if(shortWindow == (ActualHeight < 705) && split==CanSplit())return;
                split=CanSplit();
                shortWindow = ActualHeight < 705;
                FitHeading();
                ChangeHeader();
            };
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
        if (RustCore.Available && (route.CanAppend || route.Area is Area.Hot or Area.Related))
        {
            CancellationTokenSource? pending = null;
            int prior = -1, tail = -1;
            tiles.ViewportChanged += async ids =>
            {
                int start = ids.Length == 0 ? -1 : ids.Min();
                int end = ids.Length == 0 ? -1 : ids.Max();
                if (start == prior && end == tail && ids.Length > 0) return;
                pending?.Cancel();
                bool reverse = prior > start;
                bool scrolling = prior >= 0 && prior != start;
                prior = start; tail = end;
                if (start < 0 || end >= cards.Length || ct.IsCancellationRequested || Pref.Offline) return;
                using var source = CancellationTokenSource.CreateLinkedTokenSource(ct);
                pending = source;
                var token = source.Token;
                try
                {
                    await Task.Delay(140,token);
                    if (end >= cards.Length) return;
                    var plan = RustCore.Ahead(start,end,cards.Length,reverse);
                    var paths = plan.indices.Where(i=>!tiles.Realized.ContainsKey(i))
                        .Select(i=>cards[i].Thumbnail).Where(MediaAddress.ValidPath).Distinct().ToArray();
                    if (plan.more && scrolling && !loading) _ = Append(!reverse);
                    foreach (var path in paths)
                    {
                        if (token.IsCancellationRequested || !Desk.Books.AutoCache || !Desk.ShowCover ||
                            Desk.Disabled(Feature.Pictures) || Desk.Disabled(Feature.Cache)) break;
                        await session.Pictures.Prefetch(path,320,token,thumb:true);
                    }
                }
                catch (OperationCanceledException) { }
                finally { if (pending == source) pending = null; }
            };
        }
        viewer.PreviewMouseWheel += (_, e) =>
        {
            if (e.Delta < 0 && viewer.VerticalOffset >= viewer.ScrollableHeight - 2) _ = Append(true);
            if (e.Delta > 0 && viewer.VerticalOffset <= 2) _ = Append(false);
        };
        viewer.ScrollChanged += (_, e) =>
        {
            if (tiles.Adjusting || e.ExtentHeightChange != 0 || e.ViewportHeightChange != 0) return;
            if (e.VerticalChange > 0 && e.VerticalOffset >= viewer.ScrollableHeight - 2) _ = Append(true);
            if (e.VerticalChange < 0 && e.VerticalOffset <= 2) _ = Append(false);
        };
        if(refine!=null)refine.Click+=(_,_)=>RefinePopup(refine,at,ApplyFilter,ct);
        Body.Content = surface; Refresh();
        await Dispatcher.Yield(DispatcherPriority.ContextIdle);
        if (ct.IsCancellationRequested) return;
        int index = at.AnchorBook is int id ? Array.FindIndex(cards, c=>c.Id==id) : -1;
        if (at.Offset > 0 && index >= 0 && tiles.RowHeight > 0)
        {
            at.Offset = tiles.Restore(index,at.WithinRow);
            at.PriorHeader = null;
        }
        else if (route.Area == Area.Latest && at.PriorHeader is double h && at.Offset > 0)
        {
            // Switching appearance in a different tab must not move the user's row.
            at.Offset = at.Offset >= h ? at.Offset + tiles.HeaderHeight - h : Math.Min(at.Offset,tiles.HeaderHeight);
            at.PriorHeader = null;
        }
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
