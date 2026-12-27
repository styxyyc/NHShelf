using static NativeShelf.UI.Elements;
using System.Windows.Controls.Primitives;

namespace NativeShelf.UI;

public partial class Shell
{
    event Action<int,int?>? favoritePaint;
    internal void PaintFavorite(int id,int? count=null)=>favoritePaint?.Invoke(id,count);
    internal Button CoverHeart(Card card, bool list=false, TextBlock? count=null)
    {
        var heart=Tool("heart","官网收藏",size:17);
        heart.Width=heart.Height=32;
        heart.HorizontalAlignment=HorizontalAlignment.Right;
        heart.VerticalAlignment=VerticalAlignment.Top;
        heart.Margin=new Thickness(0,list?5:8,list?5:47,0);
        bool adding = false;
        void PaintState(int id,int? likes)
        {
            if(id!=0&&id!=card.Id)return;
            bool pending=Desk.EditingFavorite(card.Id),active=Desk.DisplayFavorite(card.Id);
            string title=pending?(active?"正在收藏…":"正在取消…"):active?"取消官网收藏":"收藏到官网";
            heart.ToolTip=title+" · #"+card.Id;
            System.Windows.Automation.AutomationProperties.SetName(heart,heart.ToolTip.ToString());
            heart.Background=Paint(active?Brand:"#F7FFFFFF");
            var icon = Icon("heart",active?White:Ink,17);
            heart.Content = icon;
            if (adding && active && !pending && heart.IsLoaded) Motion.Confirm(heart,icon);
            adding = pending && active;
            heart.IsEnabled=!pending;
            if(likes.HasValue&&count!=null)count.Text=Count(likes.Value);
        }
        heart.Loaded+=(_,_)=>{favoritePaint-=PaintState;favoritePaint+=PaintState;PaintState(card.Id,null);};
        heart.Unloaded+=(_,_)=>favoritePaint-=PaintState;
        PaintState(card.Id,null);
        heart.Click+=(_,e)=>{
            e.Handled=true;
            Hover?.Dismiss();
            if(!Api.Authorized){OpenAccountSettings();Note("官网收藏需要 API Key");return;}
            if(Desk.FavoriteUnavailable is string reason){Note(reason);return;}
            if(Desk.EditingFavorite(card.Id)||CheckingFavorite(card.Id))return;
            Desk.EditFromCard(card);
        };
        return heart;
    }
    void Open(Card card, bool read = false, bool background = false)
    {
        var target = read ? new Route(Area.Reader, Id: card.Id, Page: Math.Max(1, Store.Find(card.Id)?.Page ?? 1)) : new Route(Area.Detail, Id: card.Id);
        if (LocalBooks.Independent(card.Id) || Route.Area is Area.Downloads or Area.Archive || Route.LocalCopy || Pref.Offline && File.Exists(Store.Find(card.Id)?.File)) target = target with { LocalCopy = true };
        if (background || Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) NewTab(target, false);
        else Go(target);
    }
    void Copy(string value)
    {
        try { Clipboard.SetText(value); Note("已复制到剪贴板"); }
        catch (Exception) { Note("剪贴板被占用，请重试。"); }
    }
    bool Mark(Card card, bool refreshList = false)
    {
        if (Packages.IsPackage(card.Thumbnail)) card = Store.Find(card.Id)?.Card ?? card;
        bool saved = Store.Find(card.Id)?.Saved > 0;
        Store.Mark(card, !saved);
        Note(saved ? "已从稍后阅读移除" : "已加入稍后阅读");
        if (refreshList && Route.Area == Area.Saved) Reload();
        return !saved;
    }
    internal FrameworkElement Tile(Card card, double width, bool list, CancellationToken ct, bool managed = false, int entrance = -1)
    {
        var local = Store.Find(card.Id);
        bool saved = local?.Saved > 0;
        int read = local?.Page ?? 0;
        var root = new BookCell(list);
        bool essay=!list && Design.StyleId==Design.Paper;
        bool poster=!list && Design.StyleId==Design.Night;
        bool framed=!list && Design.StyleId==Design.Sea;
        bool proof=!list && Design.StyleId==Design.Inkline;
        bool pop=!list && Design.StyleId==Design.Aurora;
        double pictureWidth = list?90:essay ? Math.Clamp(Math.Floor(width*.31),99,134) : width;
        var layout = list ? Columns(90, -1, 0) : essay ? Columns(pictureWidth,-1) : new Grid();
        if (!list && !essay && !poster)
        {
            layout.RowDefinitions.Add(new() { Height = new GridLength(1, GridUnitType.Star) });
            layout.RowDefinitions.Add(new() { Height = new GridLength(proof?55:framed?62:pop?60:77) });
        }
        string serial=LocalBooks.Independent(card.Id)?"本机文件":"#"+card.Id;
        if (proof)
        {
            layout.Margin=new(10,25,10,4);
            var id=root.Put(Label(serial,11,Muted,true).Gap(10,4,36));
            id.VerticalAlignment=VerticalAlignment.Top;
            id.IsHitTestVisible=false; id.FontFamily=Design.Mono;
            Panel.SetZIndex(id,1);
        }
        if (framed)
            layout.Margin=new(9,9,9,3);
        if (essay)
            layout.Margin=new(0,1,0,14);
        if (pop)
            layout.Margin=new(6,6,6,4);
        var cover = layout.Put(new Grid());
        bool independent=LocalBooks.Independent(card.Id);
        bool localCard = local?.File != null && (independent || managed || Route.Area == Area.Downloads || Pref.Offline);
        FrameworkElement? image=null;
        if (localCard || ((!managed || Desk.ShowCover) && MediaAddress.ValidPath(card.Thumbnail)))
            image=cover.Put(Photo(localCard ? Packages.LocalPath(card.Id, 1) : card.Thumbnail, true, 320, ct,rounding:CoverRadius));
        else
        {
            var placeholder = cover.Put(Box(Icon("book", Quiet, 31), Pale, 10));
            var number = cover.Put(Label(serial, 12, Quiet).Gap(top: 58));
            number.HorizontalAlignment = HorizontalAlignment.Center;
        }
        if (managed && read == 0 && Desk.Books.Fresh.Contains(card.Id))
            cover.Put(Badge("新增", White, Brand).Gap(7,7)).VerticalAlignment=VerticalAlignment.Top;
        string language=LanguageFor(card);
        Border? flag=null, pageCount=null, readBadge=null;
        if(!list && !poster && !essay && !proof)
        {
            flag=cover.Put(LanguageChip(language,width-(card.NumPages>0?81:17)));
            if (card.NumPages > 0)
            {
                var badge = pageCount = cover.Put(Box(Label(card.NumPages + " 页", 11, White, true), "#C4232632", 5).Gap(0, 0, 8, 8));
                badge.Padding = new(7, 2, 7, 2); badge.VerticalAlignment = VerticalAlignment.Bottom; badge.HorizontalAlignment = HorizontalAlignment.Right;
            }
        }
        if (poster)
        {
            var scrim=cover.Put(new Border { IsHitTestVisible=false });
            var film=new LinearGradientBrush(Design.Color("#00071326"),Design.Color("#F7061022"),90);
            film.GradientStops.Add(new(Design.Color("#00071326"),.48));
            film.GradientStops.Add(new(Design.Color("#AA040C1D"),.76));
            film.Freeze();scrim.Background=film;
        }
        if (read > 0)
        {
            var top = readBadge = cover.Put(Badge(read == card.NumPages ? "已读完" : "读至 " + read, White, "#DA292E3C").Gap(7, 7));
            top.VerticalAlignment = VerticalAlignment.Top;
            top.MaxWidth=essay?pictureWidth-14:Math.Max(52,width-63);
            var progress=cover.Put(new Grid { VerticalAlignment=VerticalAlignment.Bottom,Height=3,IsHitTestVisible=false });
            double ratio=Math.Min(1,(double)read/Math.Max(1,card.NumPages));
            progress.ColumnDefinitions.Add(new(){Width=new GridLength(ratio,GridUnitType.Star)});
            progress.ColumnDefinitions.Add(new(){Width=new GridLength(1-ratio,GridUnitType.Star)});
            progress.Put(new Border { Background=Paint(Primary) });
        }
        var info = layout.Put(new StackPanel(),list||essay?1:0,list||essay||poster?0:1);
        info.VerticalAlignment=list||essay ? VerticalAlignment.Center : poster ? VerticalAlignment.Bottom : VerticalAlignment.Top;
        info.Margin = list ? new(20,0,213,0) : essay ? new(18,0,10,0) :
            poster ? new(12,0,11,13) : proof ? new(0,5,0,0) : pop||framed ? new(5,7,4,0) : new(0,10,0,0);
        if (essay)
        {
            var kicker=info.Put(Label(serial,12,Primary,true).Gap(0,0,32,6));
            kicker.FontFamily=Design.Mono;
        }
        string titleInk=poster?White:Ink;
        double font=essay?19:list||poster?16:proof?13:14;
        var title = info.Put(SelectableLabel(card.Title, font, titleInk, true, true));
        title.FontFamily=essay||Design.StyleId==Design.Paper?Design.Display:Design.Sans;
        title.LineHeight=Math.Ceiling(font*1.38);
        title.MaxHeight=(proof||framed||pop ? 1 : 2)*title.LineHeight;
        title.Height=list||essay||poster ? double.NaN : title.MaxHeight;
        title.ToolTip=card.Title;
        TextBlock? secondTitle=null;
        if (list && card.JapaneseTitle is { Length: > 0 } jp && jp != card.Title) secondTitle=info.Put(SelectableLabel(jp, 12, Muted).Gap(top: 3));
        var meta = info.Put(Row().Gap(0,list?10:essay?7:4,list||essay?0:24));
        meta.ClipToBounds=true;
        TextBlock? languageLabel=null;
        if(essay||proof||poster)
        {
            var chip=languageLabel=meta.Put(Label(language,proof?11:12,poster?"#FFE0B0":Muted,true));
            chip.MaxWidth=Math.Max(41, Math.Min(104,(essay ? width-pictureWidth : width)-96));
            chip.ToolTip="作品语言 · "+language;
            System.Windows.Automation.AutomationProperties.SetName(chip,"作品语言 "+language);
            if (card.NumPages>0) meta.Put(SelectableLabel(card.NumPages+" 页",proof?11:12,poster?"#EDF3FF":Muted).Gap(10));
        }
        else meta.Put(SelectableLabel(serial,12,Muted));
        if(list)
        {
            var lang=meta.Put(Badge(language,Primary,Tint).Gap(13));
            lang.MaxWidth=119;lang.ToolTip="作品语言 · "+language;
            System.Windows.Automation.AutomationProperties.SetName(lang,"作品语言 "+language);
            meta.Put(SelectableLabel(card.NumPages + " 页", 12, Muted).Gap(18));
        }
        TextBlock? favoriteCount=null;
        FrameworkElement? likesIcon=null;
        if(!independent&&!proof && !poster)
        {
            var likes=essay ? info.Put(Row().Gap(0,10,55,0)) : meta;
            likesIcon=likes.Put(Icon("heart", Muted, 13).Gap(list?13:essay?0:8, 0, 4));
            favoriteCount=likes.Put(Label(Count(card.NumFavorites), 12, Muted));
        }
        if (!independent && local?.File != null && list) meta.Put(Badge("已下载", "#137858", "#E4F7EE").Gap(15));
        var hit = root.Put(Control(layout, () => Open(card), card.Title));
        TileFrame(hit,layout,cover,info,title,list);
        if (image!=null && (poster||framed||pop)) Motion.Lens(hit,image);
        if(pop)Motion.Cascade(cover,entrance);
        PageSelection.CardSurface(hit);
        if (managed) Desk.CardInput(hit, card);
        else if(!independent&&!localCard&&!ct.IsCancellationRequested)Hover?.Bind(card.Id,cover,hit);
        hit.HorizontalContentAlignment = HorizontalAlignment.Stretch; hit.VerticalContentAlignment = VerticalAlignment.Stretch;
        hit.Padding = new(0); hit.VerticalAlignment = VerticalAlignment.Stretch;
        hit.PreviewMouseDown += (_, e) => { if (e.ChangedButton == MouseButton.Middle) { e.Handled = true; Open(card, background: true); } };
        var more=root.Put(Tool("more",independent?"更多操作 · "+card.Title:"更多操作 · #"+card.Id,size:16));
        more.HorizontalAlignment=HorizontalAlignment.Right;
        more.VerticalAlignment=list?VerticalAlignment.Center:VerticalAlignment.Bottom;
        more.Width=list?31:27;more.Height=list?31:24;more.Margin=list?new(0,0,12,0):new(0);
        if (poster)
        {
            more.Margin=new(0,0,6,9);
            more.Content=Icon("more",White,17);
        }
        if (pop||framed||essay) more.Margin=new(0,0,7,6);
        if (proof) { more.VerticalAlignment=VerticalAlignment.Top; more.Margin=new(0,0,4,0); }
        void ShowMenu(bool pointer)
        {
            Hover?.Dismiss();
            var menu = new ContextMenu { PlacementTarget=more,Placement = pointer?PlacementMode.MousePoint:PlacementMode.Bottom, Padding = new Thickness(4) };
            StyleMenu(menu,more);
            more.ContextMenu=menu;
            void Option(string label, Action action) { var item = new MenuItem { Header = label, Padding = new(12, 7, 14, 7) }; item.Click += (_, _) => action(); menu.Items.Add(item); }
            if (managed)
            {
                Option("快速预览", () => Desk.OpenPreview(card.Id));
                Option("管理分组", () => Desk.ManageGroups(card.Id));
                if (Desk.Eligible(card.Id)) Option("优先加入队列", () => Desk.Prioritize(card.Id));
                if (!independent && Api.Authorized) Option(Desk.HasFavorite(card.Id) ? "取消官网收藏" : "收藏到官网", () => Desk.EditFromCard(card));
            }
            if(managed)menu.Items.Add(new Separator());
            Option("在新页面打开", () => NewTab(new(Area.Detail, Id: card.Id, LocalCopy: localCard)));
            if(!independent)Option("查找同系列", () => FindSeries(SeriesOrigin(card)));
            if(!independent)Option("从本书探索", () => Desk.ExploreFrom(card.Id));
            Option(read > 0 ? "从第 " + read + " 页继续" : "开始阅读", () => Open(card, true));
            if (Desk.Eligible(card.Id)) Option(Picked(card.Id) ? "移出已选" : "加入已选", () => TogglePick(card));
            else if (Desk.InQueue(card.Id)) Option("查看下载队列", () => LibraryPage(4));
            Option(saved ? "从稍后阅读移除" : "加入稍后阅读", () => { Mark(card, true); if (Route.Area != Area.Saved && !managed) { Snapshot(); Start(); } });
            if(!independent)Option("查看相似作品", () => Go(new(Area.Related, Id: card.Id)));
            menu.Items.Add(new Separator());
            Option("复制标题", () => Copy(card.Title));
            if(card.JapaneseTitle is {Length:>0} original && original!=card.Title)
                Option("复制原文标题", () => Copy(original));
            if(!independent)Option("复制作品链接", () => Copy("https://nhentai.net/g/" + card.Id + "/"));
            if(!independent)Option("复制作品编号", () => Copy(card.Id.ToString()));
            if (local?.File != null)
            {
                Option("从本机文件读取", () => Go(new(Area.Reader, Id: card.Id, Page: Math.Max(1, read), LocalCopy: true)));
                Option("打开文件位置", () => Locate(local.File));
            }
            else if (!independent&&!Desk.InQueue(card.Id)) Option("下载 CBZ", () => RequestPackage(card));
            menu.IsOpen = true;
        }
        more.Click+=(_,_)=>ShowMenu(false);
        hit.MouseRightButtonUp+=(_,e)=>{ShowMenu(true);e.Handled=true;};
        hit.PreviewKeyDown+=(_,e)=>
        {
            if(e.Key==Key.Apps||e.Key==Key.F10&&Keyboard.Modifiers==ModifierKeys.Shift)
            {ShowMenu(false);e.Handled=true;}
        };
        var toggle = root.Put(Tool("save", "稍后阅读").Gap(0, list ? 0 : 9, list ? 48 : 9));
        toggle.HorizontalAlignment = HorizontalAlignment.Right;
        toggle.VerticalAlignment = list ? VerticalAlignment.Center : VerticalAlignment.Top;
        toggle.Width = 31; toggle.Height = 31;
        Button? favorite=null;
        if(!independent)
        {
            var heart=favorite=root.Put(CoverHeart(card,list,favoriteCount));
            if(list)heart.HorizontalAlignment=HorizontalAlignment.Left;
            if(list)heart.Margin=new Thickness(53,5,0,0);
            else if(Design.StyleId != Design.Classic)
            {
                // Leave the page marker and the top-right action independent even on 160px covers.
                double top=proof?29:framed?17:pop?13:essay?0:8;
                double right=proof||framed?15:pop?13:6;
                heart.Margin=new Thickness(0,top,right,0);
                toggle.Margin=new Thickness(0,top+36,right,0);
                if(essay)
                {
                    toggle.VerticalAlignment=VerticalAlignment.Bottom;
                    toggle.Margin=new(0,0,39,6);
                }
            }
        }
        void Update()
        {
            if (managed)
            {
                bool selected = Desk.IsSelected(card.Id);
                bool eligible = Desk.Eligible(card.Id);
                toggle.Background = Paint(selected ? Brand : "#F7FFFFFF");
                toggle.ToolTip = selected ? "移出已选" : eligible ? "加入已选" : Desk.InQueue(card.Id) ? "查看下载队列" : "打开本地阅读器";
                toggle.Content = Icon(selected ? "check" : eligible ? "plus" : Desk.InQueue(card.Id) ? "download" : "book", selected ? White : Ink, 16);
                toggle.Opacity = 1;
                System.Windows.Automation.AutomationProperties.SetName(toggle,(string)toggle.ToolTip);
                return;
            }
            toggle.Background = Paint(saved ? Brand : "#F7FFFFFF"); toggle.ToolTip = saved ? "移出稍后阅读" : "稍后阅读";
            toggle.Content = Icon(saved ? "check" : "save", saved ? White : Ink, 16);
            bool showToggle = saved || list || root.IsMouseOver || toggle.IsKeyboardFocused;
            toggle.Opacity = showToggle ? 1 : 0;
            toggle.IsHitTestVisible = showToggle;
            System.Windows.Automation.AutomationProperties.SetName(toggle, (string)toggle.ToolTip);
        }
        toggle.Click += (_, _) =>
        {
            if (!managed) saved = Mark(card, true);
            else if (Desk.InQueue(card.Id)) LibraryPage(4);
            else if (localCard) Open(card, true);
            else Desk.PickFromGrid(card.Id);
            Update();
            if (toggle.Content is FrameworkElement icon && (managed ? Desk.IsSelected(card.Id) : saved)) Motion.Confirm(toggle,icon);
        };
        toggle.IsKeyboardFocusedChanged += (_, _) => Update();
        root.MouseEnter += (_, _) => { title.Foreground = Paint(poster?"#FFDBA5":Primary); Update(); };
        root.MouseLeave += (_, _) => { title.Foreground = Paint(titleInk); Update(); };
        if (list)
        {
            var readButton = root.Put(ActionButton(read > 0 ? "继续阅读" : "开始阅读", () => Open(card, true), "book", outline: true).Gap(right: 91));
            readButton.HorizontalAlignment = HorizontalAlignment.Right;
            info.Margin = new Thickness(20, 0, 213, 0);
            var rule = root.Put(Rule()); rule.VerticalAlignment = VerticalAlignment.Bottom;
        }
        // A resize should not unload a thumbnail and start a second image
        // request. Reuse the existing controls and adjust only their metrics.
        root.Fit=(w,h)=>
        {
            double art=list?Math.Round(h*.735):essay?Math.Floor((h-15)*.718):w;
            if(!list && Design.StyleId==Design.Classic && favorite!=null)
            {
                bool narrow=w<154;
                favorite.Margin=new(0,8,narrow?8:47,0);
                toggle.Margin=new(0,narrow?44:9,9,0);
            }
            if(list || essay)
            {
                layout.ColumnDefinitions[0].Width=new(art);
                if(list)
                {
                    if(favorite!=null)favorite.Margin=new(art-37,5,0,0);
                    secondTitle?.Visible(h>=111);
                    info.Margin=new(h<110?13:20,0,213,0);
                    meta.Margin=new(0,h<110?3:10,0,0);
                    title.MaxHeight=(h<110?1:2)*title.LineHeight;
                }
                else
                {
                    title.FontSize=art<100?14:art<115?16:font;
                    title.LineHeight=Math.Ceiling(title.FontSize*1.38);
                    title.MaxHeight=(h<=136?1:2)*title.LineHeight;
                }
            }
            if(flag!=null)
            {
                bool small=w<(framed||pop?154:137);
                double edge=small?4:8,pad=small?4:7;
                flag.Margin=new(edge,0,0,edge);
                flag.Padding=new(pad,2,pad,2);
                if(pageCount!=null)
                {
                    pageCount.Margin=new(0,0,edge,edge);
                    pageCount.Padding=flag.Padding;
                }
                flag.MaxWidth=Math.Max(31,w-(framed?20:pop?14:0)-(pageCount==null?0:small?46:64)-edge*2);
            }
            if(languageLabel!=null)
                languageLabel.MaxWidth=Math.Max(28,Math.Min(104,(essay?w-art:w)-(essay?94:proof?85:101)));
            if(!list && !essay && favoriteCount!=null)
            {
                bool enough=w>=(framed||pop?160:138);
                likesIcon?.Visible(enough);favoriteCount.Visible(enough);
            }
            if(readBadge!=null)
            {
                // Leave room for the heart and the selection control on small art.
                bool classicPair=Design.StyleId==Design.Classic && !list && w>=154;
                double spare=essay?14:classicPair?94:61;
                bool below=!essay && art-spare<54;
                readBadge.Margin=new(6,below?42:6,0,0);
                readBadge.MaxWidth=Math.Max(36,art-(below?list?10:classicPair?12:55:spare));
            }
        };
        Update(); return root;
    }

    void Filters()
    {
        var popup = new Popup { PlacementTarget = ToolActions, Placement = PlacementMode.Bottom, StaysOpen = false, AllowsTransparency = true, VerticalOffset = 6 };
        var form = new StackPanel { Width = 312 };
        var header=form.Put(Columns(-1,0).Gap(bottom:8));
        header.Put(Label("高级搜索",18,Ink,true));
        header.Put(Tool("close","关闭高级搜索",()=>popup.IsOpen=false),1);
        form.Put(Label("全站关键词（可选）",13,Muted).Gap(bottom:6));
        var term = form.Put(new TextBox { Text = SearchBox.Text, MaxLength = 450, Height = 37, ToolTip = "关键词或搜索语法" });
        form.Put(Label("语言", 13, Muted).Gap(0, 14, 0, 6));
        var choices = new[] { "全部语言", "中文", "日文", "英文" };
        var values = new[] { "", "language:chinese", "language:japanese", "language:english" };
        var lang = form.Put(new ComboBox { ItemsSource = choices, SelectedIndex = 0, Height = 34, Padding = new(6) });
        form.Put(Label("页数范围", 13, Muted).Gap(0, 14, 0, 6));
        var range = form.Put(Columns(-1, 34, -1));
        var min = range.Put(new TextBox { MaxLength = 5, Height = 34, ToolTip = "最少页数" });
        range.Put(Label("至", 13, Muted), 1).HorizontalAlignment = HorizontalAlignment.Center;
        var max = range.Put(new TextBox { MaxLength = 5, Height = 34, ToolTip = "最多页数" }, 2);
        term.Text = Regex.Replace(term.Text, @"(?<!\S)(?:language:(?:chinese|english|japanese)|pages:[<>]=\d+)(?!\S)", token =>
        {
            if (token.Value.StartsWith("language:")) lang.SelectedIndex = Array.IndexOf(values, token.Value);
            else if (token.Value.StartsWith("pages:>=")) min.Text = token.Value[8..];
            else max.Text = token.Value[8..];
            return "";
        }).Trim();
        form.Put(Label("按热度或日期排序", 13, Muted).Gap(0, 14, 0, 6));
        var order = form.Put(new ComboBox { ItemsSource = orderNames, SelectedIndex = Math.Max(0, Array.IndexOf(Route.Orders, Route.Sort)), Height = 34, Padding = new(6) });
        var warning = form.Put(Label("", 12, Primary).Gap(top: 6));
        void Apply()
        {
            var list = new List<string> { term.Text.Trim(), values[lang.SelectedIndex] };
            int lower = 0, upper = 99999;
            if ((min.Text.Length > 0 && (!int.TryParse(min.Text, out lower) || lower < 1)) ||
               (max.Text.Length > 0 && (!int.TryParse(max.Text, out upper) || upper < lower || upper < 1))) { warning.Text = "请填写有效页数，最大值不能小于最小值。"; return; }
            if (min.Text.Length > 0) list.Add("pages:>=" + lower);
            if (max.Text.Length > 0) list.Add("pages:<=" + upper);
            var query = string.Join(" ", list.Where(x => x != ""));
            if (query.Length == 0) { warning.Text = "请添加关键词、语言或页数条件。"; return; }
            popup.IsOpen = false; Store.Remember(query);
            Go(new(Area.Search, query, Sort: Route.Orders[order.SelectedIndex]));
        }
        var line = form.Put(Row().Gap(top: 10)); line.HorizontalAlignment = HorizontalAlignment.Right;
        line.Put(ActionButton("重置", () => { term.Clear(); lang.SelectedIndex = 0; min.Clear(); max.Clear(); order.SelectedIndex = 0; warning.Text = ""; }).Gap(right: 8));
        line.Put(ActionButton("应用筛选", Apply, "search", true));
        popup.Child = Box(form, Surface, 12, 20, Line);
        form.PreviewKeyDown += (_, e) => { if (e.Key == Key.Enter) Apply(); if (e.Key == Key.Escape) popup.IsOpen = false; };
        popup.IsOpen = true; Motion.Fade(popup.Child,.65); term.Focus();
    }
}
