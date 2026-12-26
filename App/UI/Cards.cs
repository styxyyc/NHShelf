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
        void PaintState(int id,int? likes)
        {
            if(id!=0&&id!=card.Id)return;
            bool pending=Desk.EditingFavorite(card.Id),active=Desk.DisplayFavorite(card.Id);
            string title=pending?(active?"正在收藏…":"正在取消…"):active?"取消官网收藏":"收藏到官网";
            heart.ToolTip=title+" · #"+card.Id;
            System.Windows.Automation.AutomationProperties.SetName(heart,heart.ToolTip.ToString());
            heart.Background=Paint(active?Brand:"#F7FFFFFF");
            heart.Content=Icon("heart",active?White:Ink,17);
            heart.IsEnabled=!pending;
            if(likes.HasValue&&count!=null)count.Text=Count(likes.Value);
        }
        heart.Loaded+=(_,_)=>{favoritePaint-=PaintState;favoritePaint+=PaintState;PaintState(card.Id,null);};
        heart.Unloaded+=(_,_)=>favoritePaint-=PaintState;
        PaintState(card.Id,null);
        heart.Click+=(_,e)=>{
            e.Handled=true;
            Hover?.Dismiss();
            if(!Api.Authorized){Go(new(Area.Settings));Note("官网收藏需要 API Key");return;}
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
    internal FrameworkElement Tile(Card card, double width, bool list, CancellationToken ct, bool managed = false)
    {
        var local = Store.Find(card.Id);
        bool saved = local?.Saved > 0;
        int read = local?.Page ?? 0;
        var root = new Grid();
        var layout = list ? Columns(90, -1, 0) : new Grid();
        if (!list)
        {
            layout.RowDefinitions.Add(new() { Height = new GridLength(1, GridUnitType.Star) });
            layout.RowDefinitions.Add(new() { Height = new GridLength(77) });
        }
        var cover = layout.Put(new Grid());
        bool independent=LocalBooks.Independent(card.Id);
        bool localCard = local?.File != null && (independent || managed || Route.Area == Area.Downloads || Pref.Offline);
        if (localCard || ((!managed || Desk.ShowCover) && MediaAddress.ValidPath(card.Thumbnail)))
            cover.Put(Photo(localCard ? Packages.LocalPath(card.Id, 1) : card.Thumbnail, true, 320, ct));
        else
        {
            var placeholder = cover.Put(Box(Icon("book", Quiet, 31), Pale, 10));
            var number = cover.Put(Label(independent?"本机文件":"#" + card.Id, 12, Quiet).Gap(top: 58));
            number.HorizontalAlignment = HorizontalAlignment.Center;
        }
        if (managed && read == 0 && Desk.Books.Fresh.Contains(card.Id))
            cover.Put(Badge("新增", White, Brand).Gap(7,7)).VerticalAlignment=VerticalAlignment.Top;
        string language=LanguageFor(card);
        if(!list)cover.Put(LanguageChip(language,width-(card.NumPages>0?81:17)));
        if (!list && card.NumPages > 0)
        {
            var badge = cover.Put(Box(Label(card.NumPages + " 页", 11, White, true), "#C4232632", 5).Gap(0, 0, 8, 8));
            badge.Padding = new(7, 2, 7, 2); badge.VerticalAlignment = VerticalAlignment.Bottom; badge.HorizontalAlignment = HorizontalAlignment.Right;
        }
        if (read > 0)
        {
            var top = cover.Put(Badge(read == card.NumPages ? "已读完" : "读至 " + read, White, "#DA292E3C").Gap(7, 7));
            top.VerticalAlignment = VerticalAlignment.Top;
            var bar = cover.Put(new Border { Background = Paint(Primary), VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Left, Height = 3 });
            bar.Width = (list ? 90 : width) * Math.Min(1, (double)read / Math.Max(1, card.NumPages));
        }
        var info = layout.Put(new StackPanel { VerticalAlignment = list ? VerticalAlignment.Center : VerticalAlignment.Top }.Gap(list ? 20 : 0, list ? 0 : 10, list ? 16 : 0), list ? 1 : 0, list ? 0 : 1);
        var title = info.Put(SelectableLabel(card.Title, list ? 16 : 14, Ink, true, true));
        title.MaxHeight = 2 * title.LineHeight;
        title.Height = list ? double.NaN : 2 * title.LineHeight;
        if (list && card.JapaneseTitle is { Length: > 0 } jp && jp != card.Title) info.Put(SelectableLabel(jp, 12, Muted).Gap(top: 3));
        var meta = info.Put(Row().Gap(0,list?10:3,list?0:28));
        meta.ClipToBounds=true;
        meta.Put(SelectableLabel(independent?"本机文件":"#" + card.Id, 12, Muted));
        if(list)
        {
            var lang=meta.Put(Badge(language,Primary,Tint).Gap(13));
            lang.MaxWidth=119;lang.ToolTip="作品语言 · "+language;
            System.Windows.Automation.AutomationProperties.SetName(lang,"作品语言 "+language);
        }
        if (list) meta.Put(SelectableLabel(card.NumPages + " 页", 12, Muted).Gap(18));
        TextBlock? favoriteCount=null;
        if(!independent)
        {
            meta.Put(Icon("heart", Muted, 13).Gap(list?13:8, 0, 4));
            favoriteCount=meta.Put(Label(Count(card.NumFavorites), 12, Muted));
        }
        if (!independent && local?.File != null && list) meta.Put(Badge("已下载", "#137858", "#E4F7EE").Gap(15));
        var hit = root.Put(Control(layout, () => Open(card), card.Title));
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
        void ShowMenu(bool pointer)
        {
            Hover?.Dismiss();
            var menu = new ContextMenu { PlacementTarget=more,Placement = pointer?PlacementMode.MousePoint:PlacementMode.Bottom, Padding = new Thickness(4) };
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
        if(!independent)
        {
            var heart=root.Put(CoverHeart(card,list,favoriteCount));
            if(list)heart.HorizontalAlignment=HorizontalAlignment.Left;
            if(list)heart.Margin=new Thickness(53,5,0,0);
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
                return;
            }
            toggle.Background = Paint(saved ? Brand : "#F7FFFFFF"); toggle.ToolTip = saved ? "移出稍后阅读" : "稍后阅读";
            toggle.Content = Icon(saved ? "check" : "save", saved ? White : Ink, 16);
            toggle.Opacity = saved || list || root.IsMouseOver || toggle.IsKeyboardFocused ? 1 : 0;
        }
        toggle.Click += (_, _) =>
        {
            if (!managed) saved = Mark(card, true);
            else if (Desk.InQueue(card.Id)) LibraryPage(4);
            else if (localCard) Open(card, true);
            else Desk.PickFromGrid(card.Id);
            Update();
        };
        toggle.IsKeyboardFocusedChanged += (_, _) => Update();
        root.MouseEnter += (_, _) => { title.Foreground = Paint(Primary); Update(); };
        root.MouseLeave += (_, _) => { title.Foreground = Paint(Ink); Update(); };
        if (list)
        {
            var readButton = root.Put(ActionButton(read > 0 ? "继续阅读" : "开始阅读", () => Open(card, true), "book", outline: true).Gap(right: 91));
            readButton.HorizontalAlignment = HorizontalAlignment.Right;
            info.Margin = new Thickness(20, 0, 213, 0);
            var rule = root.Put(Rule()); rule.VerticalAlignment = VerticalAlignment.Bottom;
        }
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
        popup.IsOpen = true; term.Focus();
    }
}
