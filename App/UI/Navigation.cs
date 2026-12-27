using System.Windows.Threading;
using static NativeShelf.UI.Elements;

namespace NativeShelf.UI;

public partial class Shell
{
    readonly Dictionary<Area, TextBlock> badges = new();
    int navDensity;
    Button openPageButton = null!;
    void ArrangeNav(bool rebuild)
    {
        bool small = Pref.Compact || ActualWidth < 1080 || ActualHeight < 655;
        int density = ActualHeight < 615 ? 0 : ActualHeight < 730 ? 1 : ActualHeight < 835 ? 2 : 3;
        int widthClass = Design.HorizontalNav ? (int)ActualWidth : RailOnly ? (int)ActualHeight*10+(ActualWidth<940?1:0) :
            ActualWidth<940 ? 0 : ActualWidth<1080 ? 1 : 2;
        bool changed = compact != small || navDensity != density || widthClass!=navWidthClass;
        navWidthClass=widthClass;
        navDensity = density;
        compact = small;
        TransferStatus.Visible(ActualWidth >= 1000);
        if(Navigation.Children.Count>0)((Button)Navigation.Children[0]).ToolTip=OverlayMenu||ActualWidth<1080||ActualHeight<655?"打开导航菜单":small?"展开侧边栏":"收起侧边栏";
        if (ToolActions.Children.Count > 0) ToolActions.Children[0].Visible(ActualWidth >= 1000);
        if (!changed && !rebuild) return;
        if (tabs.Count != 0) DrawNav();
    }
    void NavigationMenu()
    {
        if(!OverlayMenu && ActualWidth>=1080&&ActualHeight>=655)
        {
            Pref.Compact=!Pref.Compact;SavePreferences();ArrangeNav(true);return;
        }
        // Narrow windows cannot expand the rail without hiding controls.
        // A complete labeled list remains available from the same button.
        Area[] places=[Area.Latest,Area.Explore,Area.Hot,Area.Index,Area.Random,Area.Collection,
            Area.Following,Area.Completion,Area.Saved,Area.History,Area.Archive,Area.Selected,Area.Queue,Area.Mobile,Area.Settings];
        Menu((Button)Navigation.Children[0],places.Select(a=>(new Route(a).Title,(Action)(()=>Go(new(a))),Route.Area==a))
            .Append(("账号和数据设置",(Action)OpenAccountSettings,false)));
    }
    void DrawNav()
    {
        Nav.Children.Clear(); NavBottom.Children.Clear(); badges.Clear();
        ApplyShellLayout();
        if (Route.Area==Area.Reader) return;
        int ordinal=0;
        bool index=Design.StyleId==Design.Inkline, neon=Design.StyleId==Design.Aurora;
        var activeArea = Route.Area switch
        {
            Area.Favorites => Area.Collection,
            Area.Downloads => Area.Archive,
            Area.DownloadLog => Area.Queue,
            Area.VisitLog => Area.History,
            Area.Management => Area.Settings,
            Area.Series => Area.Completion,
            Area.Tag => Area.Index,
            _ => Route.Area
        };
        void Section(string label)
        {
            if(OverlayMenu)
            {
                if (Nav.Children.Count>0)
                    Nav.Put(Design.HorizontalNav
                        ? new Border{Background=Paint(Line),Width=1,Height=19,VerticalAlignment=VerticalAlignment.Center}
                        : Rule().Gap(6,3,6,3));
                return;
            }
            if((index||neon) && !compact)
            {
                var tagline=Nav.Put(Columns(0,-1).Gap(8,navDensity<2?5:10,8,navDensity<2?3:7));
                var labelText=tagline.Put(Label(index?"/ "+label:label,12,Muted,true).Gap(right:8));
                if(index)labelText.FontFamily=Design.Mono;
                tagline.Put(Rule(),1);
                return;
            }
            if (Nav.Children.Count > 0) Nav.Put(Rule().Gap(9, navDensity<2?4:compact?7:10, 9, navDensity<2?5:compact?9:12));
            if (!compact) Nav.Put(Label(label, 12, Quiet, true).Gap(13, 1, 0, navDensity<2?3:6));
        }
        void Link(Area area, string title, string icon, bool count = false, bool bottom = false)
        {
            bool active = activeArea == area;
            void Activate()
            {
                if (area == Route.Area && area != Area.Random)
                {
                    if (area == Area.Latest) { if (Route.Page == 1) scroll?.ScrollToTop(); else Go(new()); }
                    else if (area != Area.Explore) Reload();
                    return;
                }
                Go(new(area));
            }
            ordinal++;
            if (OverlayMenu)
            {
                RailLink(area,title,icon,active,count,bottom,Activate);
                return;
            }
            var row = Columns(0, -1, 0);
            string ink=active && (index||neon) ? White : active ? Primary : Ink;
            FrameworkElement glyph=index && !compact ? Label(ordinal.ToString("00"),12,active?White:Muted) :
                Icon(icon,active ? ink : Muted, compact?15:neon?18:19);
            if(glyph is TextBlock number)number.FontFamily=Design.Mono;
            row.Put(glyph);
            if (!compact)
            {
                row.Put(Label(title, index?13:14, ink, active).Gap(index?8:12), 1);
                if (count) badges[area] = row.Put(Label("", 12, active ? ink : Quiet), 2);
            }
            else
            {
                string shortName=area switch
                {
                    Area.Latest=>"上新",Area.Explore=>"探索",Area.Hot=>"热门",Area.Index=>"分类",Area.Random=>"随机",
                    Area.Collection=>"收藏",Area.Following=>"关注",Area.Completion=>"补全",Area.Saved=>"稍后",
                    Area.History=>"历史",Area.Archive=>"本地",Area.Selected=>"已选",Area.Queue=>"下载",Area.Mobile=>"手机",_=>title
                };
                row.Put(Label(shortName,12,ink,active).Gap(5),1);
                if(area is Area.Following or Area.Completion or Area.Queue)
                {
                    var dot=badges[area]=row.Put(Label("",8,Primary,true).Gap(0,-12,-5,0),2);
                    dot.IsHitTestVisible=false;
                }
            }
            var button = (bottom ? NavBottom : Nav).Put(Control(row, Activate, title).Gap(bottom: navDensity<2?1:2));
            System.Windows.Automation.AutomationProperties.SetName(button,title);
            button.HorizontalContentAlignment = compact ? HorizontalAlignment.Center : HorizontalAlignment.Stretch;
            button.Padding = compact ? new Thickness(0) : index ? new(8,0,6,0) : new(13, 0, 12, 0);
            button.Height = compact ? (navDensity==0 ? 28 : 31) : navDensity<2?27:navDensity==2?30:34;
            Motion.OnHover(button, glyph);
            if (neon) Motion.Skate(button,row);
            if (active)
            {
                if (index || neon)
                {
                    button.Background = index ? Design.Solid(IsDark?"#AB321E":"#1C1E1C") :
                        Design.Wash("#6431CC","#9241B7",18);
                    return;
                }
                button.Background = Design.Selected();
                if (Design.StyleId != Design.Classic)
                {
                    button.BorderBrush = Design.Glass ? Design.Solid(IsDark ? "#417484" : "#FFFFFF") : Paint(Primary);
                    button.BorderThickness = Design.Glass ? new(1) :
                        Design.StyleId is Design.Inkline or Design.Paper ? new(3,0,0,0) : new(0);
                }
            }
        }
        Section("发现");
        Link(Area.Latest, "最新上架", "home");
        Link(Area.Explore, "探索队列", "compass");
        Link(Area.Hot, "今日热门", "fire");
        Link(Area.Index, "分类浏览", "grid");
        Link(Area.Random, "随机一本", "shuffle");
        Section("我的书架");
        Link(Area.Collection, "我的收藏", "heart", true);
        Link(Area.Following, "关注作者", "user", true);
        Link(Area.Completion, "系列补全", "layers", true);
        Link(Area.Saved, "稍后阅读", "save", true);
        Link(Area.History, "阅读历史", "time");
        Link(Area.Archive, "本地书架", "books", true);
        Section("下载");
        Link(Area.Selected, "已选清单", "check", true);
        Link(Area.Queue, "下载队列", "download", true);
        Link(Area.Mobile, "手机访问", "mobile", true, bottom: true);
        Link(Area.Settings, "设置", "gear", bottom: true);
        if(Design.Glass && !Nav.Children.OfType<Button>().Any(b=>
            System.Windows.Automation.AutomationProperties.GetItemStatus(b)=="当前页面"))
            DockPill.Visible(false);
        if (!compact && !OverlayMenu)
        {
            NavBottom.Put(Rule().Gap(7, 7, 7, 10));
            var row = Row();
            row.Put(Box(Icon(Pref.Offline ? "offline" : IsPreview ? "book" : "user", Primary, 17), Tint, 18, 8));
            var words = row.Put(new StackPanel().Gap(10));
            words.Put(Label(IsPreview ? "离线演示" : Pref.Offline ? "离线模式" : Api.Authorized ? "已连接账号" : "访客模式", 13, Ink, true));
            words.Put(Label(IsPreview ? "示例书库" : Pref.Offline ? "缓存与本地文件" : "账号与偏好", 11, Muted));
            var b = NavBottom.Put(Control(row, OpenAccountSettings, "账号和数据设置"));
            b.HorizontalContentAlignment = HorizontalAlignment.Left;
            b.Padding = new(7);
        }
        UpdateCounts();
    }
    void UpdateCounts()
    {
        void Set(Area area, int n)
        {
            if (!badges.TryGetValue(area, out var t)) return;
            if(area==Area.Mobile){t.Text=Mobile?.Running==true?(OverlayMenu||compact?"●":"已开启"):"";return;}
            t.Text = n == 0 ? "" : compact||OverlayMenu ? "●" : n > 9999 ? "9999+" : n.ToString();
            t.ToolTip = area==Area.Following?$"未读新作 {n} 本":area==Area.Completion?$"系列待补 {n} 本":n + " 本";
        }
        Set(Area.Mobile,0);
        Set(Area.Collection, Desk.FavoriteCount); Set(Area.Queue, Desk.PendingCount);
        Set(Area.Selected, Desk.SelectedCount); Set(Area.Archive, Desk.FileCount);
        Set(Area.Following, Track.Artists.Values.Sum(a=>a.Unread.Length)); Set(Area.Completion, missingTotal);
        Set(Area.Saved, Desk.Books.ReaderState.Later.Count);
        if (!Desk.Downloading) { TransferStatus.Text = ""; TransferStatus.ToolTip = null; }
    }

    void DrawTabs()
    {
        TabLine.Children.Clear(); tabHeaders.Clear();
        var title = Row();
        string color = Route.Area == Area.Reader ? "#D9DEEB" : Ink;
        title.Put(Icon("layers", color, 17)); title.Put(Label(tabs.Count.ToString(), 13, color, true).Gap(6));
        openPageButton.Content = title;
        ReaderCaption.Text = Here.Name;
        foreach (var tab in tabs)
        {
            bool active = tab == current;
            var row = Columns(-1, 32);
            row.Height = 42;
            var text = Label(tab.View.Name, 13, active ? Primary : Ink, active);
            var select = row.Put(Control(text, () => { OpenPages.IsOpen = false; SelectTab(tab); }, tab.View.Name));
            select.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            select.Padding = new(11, 5, 2, 5);
            select.HorizontalAlignment = HorizontalAlignment.Stretch;
            tabHeaders.Add(select);
            row.Put(Tool("close", "关闭页面  Ctrl+W", () => CloseTab(tab), Muted, 13), 1);
            var card = TabLine.Put(Box(row, active ? Tint : Surface).Gap(bottom: 2));
            card.PreviewMouseDown += (_, e) => { if (e.ChangedButton == MouseButton.Middle) { CloseTab(tab); e.Handled = true; } };
            card.MouseRightButtonUp += (_, _) => Menu(select, [
                ("新建页面",()=>NewTab(new()),false),("复制此页",()=>NewTab(tab.View.Route),false),
                ("关闭其他页面",()=>{tabs.RemoveAll(t=>t!=tab);SelectTab(tab);DrawTabs();},false),
                ("关闭",()=>CloseTab(tab),false)]);
        }
    }
    internal void TabMenu()
    {
        OpenPages.PlacementTarget = openPageButton;
        OpenPages.IsOpen = true;
        _ = Dispatcher.InvokeAsync(() =>
        {
            int i = tabs.IndexOf(current);
            if (i >= 0 && i < tabHeaders.Count) { tabHeaders[i].BringIntoView(); tabHeaders[i].Focus(); }
        }, DispatcherPriority.Loaded);
    }
}
