using System.Windows.Automation;
using static NativeShelf.UI.Elements;

namespace NativeShelf.UI;

public partial class Shell
{
    // These placements are part of the shell. Body, LibrarySlot and their focus scopes
    // stay in the visual tree when the layout changes, including unfinished forms.
    bool OverlayMenu => Design.HorizontalNav || Design.StyleId == Design.Night;
    bool RailOnly => Design.StyleId == Design.Night;
    int navWidthClass;

    void ApplyShellLayout()
    {
        bool reading = tabs.Count>0 && Route.Area==Area.Reader;
        bool page = !reading && tabs.Count>0;
        int id = Design.StyleId;
        bool paper = id == Design.Paper, sea = id == Design.Sea, neon = id == Design.Aurora;
        bool night = id == Design.Night, index = id == Design.Inkline;
        bool horizontal = Design.HorizontalNav;
        if(!sea || reading) DockPill.Visible(false);
        bool small = ActualWidth < 1080 || ActualHeight < 655;
        double edge = small ? 7 : 16;
        NavColumn.Width = new(reading || horizontal || neon ? 0 : night ? (small?56:68)
            : index ? (compact ? 74 : 156) : compact ? 72 : 192);
        RightColumn.Width = new(reading || !neon ? 0 : compact ? 79 : 184);
        AbovePage.Height = new(reading || !paper ? 0 : small ? 35 : 44);
        BelowPage.Height = new(reading || !sea ? 0 : small ? 58 : 78);
        Grid.SetRow(Sidebar,paper ? 0 : sea ? 2 : 1);
        Grid.SetColumn(Sidebar,horizontal ? 1 : neon ? 2 : 0);
        Nav.Orientation = NavBottom.Orientation = horizontal ? Orientation.Horizontal : Orientation.Vertical;
        DockPanel.SetDock(NavBottom,horizontal ? Dock.Right : Dock.Bottom);
        NavScroll.VerticalScrollBarVisibility = horizontal ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto;
        NavScroll.PanningMode = horizontal ? PanningMode.None : PanningMode.VerticalOnly;
        NavDock.Margin = horizontal ? new(sea ? 7 : 0,0,sea ? 7 : 0,0) :
            night ? new(7,small ? 2 : 10,7,small ? 2 : 10) :
            compact ? new(4,5,4,4) : index ? new(6,9,6,9) : neon ? new(9,8,9,8) : new(13,13,13,12);
        Sidebar.HorizontalAlignment = sea ? HorizontalAlignment.Center : HorizontalAlignment.Stretch;
        Sidebar.Margin = sea ? new(0,small?3:7,0,small?6:12) :
            paper ? new(edge+12,0,edge+12,0) : neon ? new(0,4,small ? 5 : 12,small ? 6 : 12) : new(0);
        Sidebar.CornerRadius = new(sea ? 35 : neon ? 19 : 0);
        Sidebar.BorderThickness = sea || neon ? new(1) : paper ? new(0,2,0,1) : new(0,0,1,0);
        Sidebar.BorderBrush = paper ? Paint(Ink) : sea ? (Brush)Resources["SheetEdge"] : index ? Paint(Quiet) : Paint(Line);
        Sidebar.SetResourceReference(Border.BackgroundProperty, "Side");
        if (paper) Sidebar.Background=Brushes.Transparent;
        if (night) Sidebar.Background=Design.Wash(IsDark?"#0B1323":"#E3EDF9",IsDark?"#121E37":"#F8FCFF",90);
        if (neon) Sidebar.Background=Design.Wash(IsDark?"#292045":"#E9DEFF", IsDark?"#152E39":"#D4F5ED",83);
        if (sea) Sidebar.Background=Design.Wash(IsDark?"#FA102E3C":"#F5FFFFFF", IsDark?"#EE0A2435":"#E5DCF6FA",92);
        Sidebar.Visible(!reading);

        Wordmark.FontFamily = paper ? Design.Display : index ? Design.Mono : neon ? Design.Display : new FontFamily("Segoe UI");
        Wordmark.FontStyle = paper || neon ? FontStyles.Italic : FontStyles.Normal;
        Wordmark.FontSize = paper ? 26 : index ? 18 : neon ? 22 : 19;
        Wordmark.Text = index ? "NH/SHELF" : "NHShelf";
        Wordmark.Foreground = neon ? Paint(Primary) : Paint(Ink);
        BrandMark.Width = BrandMark.Height = index ? 23 : night ? 27 : 30;
        BrandMark.Visible(!paper && !index);
        Edition.Visible(!small && (paper || index));
        Edition.Text = paper ? "漫刊" : "/  INDEX";
        Edition.FontFamily = paper ? Design.Display : Design.Mono;
        Edition.FontWeight = FontWeights.Bold;
        Edition.FontSize = paper ? 14 : 12;
        Branding.Margin = new(small?13:paper?28:19,0,small?6:13,0);
        Navigation.Margin = new(small?5:15,0,0,0);
        Tools.Margin = new(small?4:15,0,0,0);
        if(small && ActualWidth<940 && id!=Design.Classic)
        {
            Wordmark.FontSize=paper?21:17;
            BrandMark.Width=BrandMark.Height=21;
            Branding.Margin=new(12,0,2,0);
        }
        SearchBorder.Height = index ? 31 : paper ? 33 : 37;
        SearchBorder.MaxWidth = paper ? 460 : sea ? 530 : night ? 560 : index ? 750 : 680;
        SearchBorder.BorderThickness = paper ? new(0,0,0,1) : new(1);
        SearchBorder.BorderBrush = Paint(SearchBox.IsKeyboardFocusWithin?Primary:paper?Muted:Line);
        SearchBorder.Background = SearchBox.IsKeyboardFocusWithin ? Paint(Surface) : paper ? Brushes.Transparent : Paint(Pale);
        Main.Margin = new(0);
        PagePlate.Background=null;
        PagePlate.Visible(false);
        PagePlate.BorderThickness=new(0);
        PagePlate.CornerRadius = new(0);
        PagePlate.Margin = new(0);
        PagePlate.BorderBrush = Paint(Line);
        if (reading)
        {
            TitleBar.Margin = new(0); TitleBar.CornerRadius=new(0);
            TitleBar.BorderThickness=new(0,0,0,1);
            ShowSeascape(false);
            return;
        }
        TitleBar.SetResourceReference(Border.BackgroundProperty,"ChromeBar");
        TitleBar.BorderBrush = index ? Paint(Ink) : Paint(Line);
        TitleBar.BorderThickness = paper || neon || night ? new(0) : new(0,0,0,1);
        TitleBar.CornerRadius = new(sea ? 22 : 0);
        TitleBar.Margin = sea ? new(edge,7,edge,3) : new(0);
        bool list = page && Route.IsList;
        if (paper)
        {
            TitleBar.Background=Design.Solid(Design.Palette.Ground);
            if (!list) Main.Margin=new(small ? 0 : 12,0,small ? 0 : 12,0);
        }
        if (sea)
        {
            TitleBar.BorderThickness=new(1);
            TitleBar.BorderBrush=(Brush)Resources["SheetEdge"];
            ShowSeascape(true,true);
            bool exhibition=page && Route.Area==Area.Latest;
            if(!exhibition)
            {
                PagePlate.Visible(true);
                Main.Margin = PagePlate.Margin = new(edge,small?2:8,edge,0);
                PagePlate.Background=(Brush)Resources["SheetFill"];
                PagePlate.BorderBrush=(Brush)Resources["SheetEdge"];
                PagePlate.BorderThickness=new(1);
                PagePlate.CornerRadius=new(small?15:23);
            }
        }
        else if (Seascape.Visibility==Visibility.Visible) ShowSeascape(false);
        if (neon)
        {
            PagePlate.Visible(true);
            Main.Margin=PagePlate.Margin=new(small?5:14,4,small?6:12,small?6:12);
            PagePlate.Background=Design.Solid(Design.Palette.Surface);
            PagePlate.BorderThickness=new(1);
            PagePlate.CornerRadius=new(19);
        }
        if(index && page && !list)
        {
            PagePlate.Visible(true);
            PagePlate.BorderThickness=new(0,2,0,0);
            PagePlate.BorderBrush=Paint(Ink);
        }
    }

    static string ShortLink(Area area,string title) => area switch
    {
        Area.Latest=>"上新",Area.Explore=>"探索",Area.Hot=>"热门",Area.Index=>"分类",Area.Random=>"随机",
        Area.Collection=>"收藏",Area.Following=>"关注",Area.Completion=>"补全",Area.Saved=>"稍后",
        Area.History=>"历史",Area.Archive=>"本地",Area.Selected=>"已选",Area.Queue=>"下载",Area.Mobile=>"手机",_=>title
    };

    void RailLink(Area area,string title,string icon,bool active,bool count,bool bottom,Action run)
    {
        var group = bottom && !Design.HorizontalNav ? NavBottom : Nav;
        bool paper=Design.StyleId==Design.Paper, sea=Design.Glass, night=RailOnly;
        bool shortLabels = compact || ActualWidth<1200;
        string label=ShortLink(area,title);
        var content = new Grid();
        var b=group.Put(Control(content,run,title));
        b.Padding=new(0);
        b.HorizontalContentAlignment=HorizontalAlignment.Stretch;
        b.VerticalContentAlignment=VerticalAlignment.Stretch;
        AutomationProperties.SetItemStatus(b,active?"当前页面":"");
        var inner=content.Put(Row());
        inner.HorizontalAlignment=HorizontalAlignment.Center;
        var glyph=Icon(icon,active?Primary:Ink,sea ? 20 : night?19:16);
        if (sea)
        {
            b.Height = compact ? 39 : 46;
            b.Width = Math.Clamp((ActualWidth-110)/15,42,58)+(active && ActualWidth>=965 ? 45 : 0);
            inner.Put(glyph);
            if (active && ActualWidth>=965)
                inner.Put(Label(label,13,Primary,true).Gap(7));
            if(active)
            {
                b.Loaded+=(_,_)=>PlacePill(b);
                b.SizeChanged+=(_,_)=>PlacePill(b);
            }
            Motion.Dock(b,glyph);
        }
        else if(paper)
        {
            b.Height=compact ? 29 : 36;
            b.Width=Math.Floor((ActualWidth-(ActualWidth<1080||ActualHeight<655?58:76))/15);
            var t=inner.Put(Label(shortLabels ? label : title,compact?13:15,active?Primary:Ink,true));
            t.FontFamily=Design.Display;
            if(active)
            {
                var line = content.Put(new Border { Height=3,Background=Paint(Primary),VerticalAlignment=VerticalAlignment.Bottom }.Gap(9));
                line.IsHitTestVisible=false;
            }
            Motion.OnHover(b,t);
        }
        else
        {
            b.Height=Math.Clamp(Math.Floor((ActualHeight-Design.BarHeight-(compact?24:49))/15),29,49);
            b.Margin=new(0);
            inner.Put(glyph);
            ToolTipService.SetInitialShowDelay(b,180);
            ToolTipService.SetPlacement(b,PlacementMode.Right);
            if (active)
            {
                b.Background=Design.Selected();
                content.Put(new Border { Width=3,CornerRadius=new(2),Background=Paint(Primary),
                    HorizontalAlignment=HorizontalAlignment.Left,Height=19,IsHitTestVisible=false });
            }
            Motion.OnHover(b,glyph);
        }
        if(count)
        {
            var dot=content.Put(Label("",9,Primary,true).Gap(0,0,paper?1:5,0));
            dot.HorizontalAlignment=HorizontalAlignment.Right;
            dot.VerticalAlignment=VerticalAlignment.Top;
            dot.IsHitTestVisible=false;
            badges[area]=dot;
        }
    }

    void PlacePill(Button link)
    {
        if(!Design.Glass || !link.IsVisible || !link.IsLoaded || !Nav.IsAncestorOf(link) || link.ActualWidth<=0)return;
        var p=link.TranslatePoint(new Point(),IndicatorPlane);
        double previous=Canvas.GetLeft(DockPill);
        bool glide=DockPill.IsVisible && double.IsFinite(previous) && Design.Strength>=2;
        if(DockPill.RenderTransform is TransformGroup group && group.Children[1] is TranslateTransform slide)
            previous+=slide.X;
        double destination=p.X+2;
        Canvas.SetLeft(DockPill,destination);Canvas.SetTop(DockPill,p.Y+2);
        DockPill.Width=Math.Max(4,link.ActualWidth-4);
        DockPill.Height=Math.Max(4,link.ActualHeight-4);
        DockPill.Background=Design.Wash(IsDark?"#F03E7181":"#F8FCFFFF",IsDark?"#CE0D3949":"#E38ED9E8",75);
        DockPill.BorderBrush=Design.Wash(IsDark?"#C6DDFDFF":"#FFFFFFFF",IsDark?"#5561B5D9":"#C8DBFFFF",74);
        DockPill.Visible(true);
        if(glide && Math.Abs(previous-destination)>2)
            Motion.Glide(DockPill,previous-destination);
        else DockPill.RenderTransform=Transform.Identity;
    }
}
