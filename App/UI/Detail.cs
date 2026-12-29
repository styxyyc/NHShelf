using System.Windows.Threading;
using static NativeShelf.UI.Elements;

namespace NativeShelf.UI;

public partial class Shell
{
    void RenderDetail(Place at, Book book, CancellationToken ct)
    {
        var card = book.Summary;
        bool independent=LocalBooks.Independent(book.Id);
        var container = new DockPanel();
        var header = container.Docked(Columns(0, -1, 0).Gap(24, 12, 25, 11), Dock.Top);
        header.Put(ActionButton(PreviewingQueue ? "返回队列" : "返回", () => { if (PreviewingQueue) ReturnToQueue(); else if (current.Back.Count > 0) Travel(false); else Go(new(), true); }, "back"));
        header.Put(SelectableLabel(independent?"本机文件详情":"作品详情    /    #" + book.Id, 13, Muted).Gap(12), 1);
        var tools = header.Put(Row(), 2);
        if(!independent)tools.Put(ActionButton("查找同系列", () => FindSeries(Bookshelf.SeriesBook.From(book)), "layers").Gap(right: 4));
        if(!independent)tools.Put(ActionButton("以这本书探索", () => Desk.ExploreFrom(book.Id), "compass").Gap(right: 6));
        if(!independent)tools.Put(SelectionControl(card).Gap(right: 6));
        var copy=tools.Put(ActionButton("复制",null,"copy",outline:true).Gap(right:5));
        copy.ToolTip=independent?"复制标题、作者和标签":"复制作品编号或链接、标题、作者和标签";
        copy.Click+=(_,_)=>
        {
            var commands=new List<(string,Action,bool)>{("复制标题",()=>Copy(card.Title),false)};
            if(card.JapaneseTitle is {Length:>0} original && original!=card.Title)
                commands.Add(("复制原文标题",()=>Copy(original),false));
            string authors=string.Join(", ",book.Tags.Where(t=>t.Type=="artist").Select(t=>t.Name));
            if(authors.Length!=0)commands.Add(("复制作者",()=>Copy(authors),false));
            if(book.Tags.Length!=0)commands.Add(("复制全部标签",()=>Copy(string.Join(", ",book.Tags.Select(t=>t.Name))),false));
            if(!independent)commands.Add(("复制编号  #"+book.Id,()=>Copy(book.Id.ToString()),false));
            if(!independent)commands.Add(("复制作品链接",()=>Copy($"https://nhentai.net/g/{book.Id}/"),false));
            Menu(copy,commands);
        };
        tools.Put(Tool("reload", "刷新详情", Reload));
        var content = new StackPanel { Margin = new Thickness(32, 4, 30, 30) };
        var viewer = scroll = container.Put(Scroll(content));
        if (at.Notice != null) content.Put(Badge(at.Notice, "#95631D", "#FFF2D6").Gap(bottom: 10));
        var main = content.Put(Columns(compact ? 166 : 222, -1));
        if (Design.Scenic || Design.StyleId==Design.Inkline) DetailsBackdrop(main);
        var cover = main.Put(Control(Photo(book.Cover.Path, true, 560, ct, rounding:CoverRadius), () => Open(card, true), "开始阅读"));
        cover.VerticalAlignment = VerticalAlignment.Top; cover.Padding = new(0);
        cover.VerticalContentAlignment = VerticalAlignment.Stretch; cover.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        cover.Height = compact ? 232 : 309;
        if (cover.Content is Grid art) FrameCover(cover,art);
        var info = main.Put(new StackPanel().Gap(compact ? 20 : 27), 1);
        var labels = info.Put(new WrapPanel().Gap(bottom: 10));
        var language=LanguageFor(card,book.Tags);
        var chip=labels.Put(Badge(language,Primary,Tint).Gap(right:7));
        System.Windows.Automation.AutomationProperties.SetName(chip,"作品语言 "+language);
        if(book.Tags.Any(t=>t.Type=="language" && t.Name=="translated") && !language.StartsWith("译本"))
            labels.Put(Badge("译本").Gap(right:7));
        foreach (var tag in book.Tags.Where(t => t.Type=="category").Take(3))
            labels.Put(Badge(tag.Name, Primary, Tint).Gap(right: 7));
        var bookTitle=info.Put(SelectableLabel(card.Title, compact ? 20 : 23, Ink, true, true));
        if (card.JapaneseTitle is { Length: > 0 } jp && card.Title != jp) info.Put(SelectableLabel(jp, 13, Muted, false, true).Gap(top: 7));
        var meta = info.Put(Row().Gap(0, 13, 0, 19));
        meta.Put(Icon("book", Muted, 16)); meta.Put(SelectableLabel(card.NumPages + " 页", 13, Muted).Gap(7, 0, 18));
        if(!independent)meta.Put(Icon("heart", Muted, 16));
        var likes = meta.Put(SelectableLabel(Count(card.NumFavorites) + " 收藏", 13, Muted).Gap(7, 0, 18));
        if(independent)likes.Visible(false);
        if (book.UploadDate is > 0 and < 253402300800)
            meta.Put(SelectableLabel(DateTimeOffset.FromUnixTimeSeconds(book.UploadDate).ToLocalTime().ToString("yyyy-MM-dd") + " 上传", 13, Muted));
        var actions = info.Put(new WrapPanel().Gap(bottom: 11));
        int page = Store.Find(card.Id)?.Page ?? 0;
        actions.Put(ActionButton(page > 0 ? "续读 · 第 " + page + " 页" : "开始阅读", () => Open(card, true), "book", true).Gap(0, 0, 8, 8));
        bool saved = Store.Find(card.Id)?.Saved > 0;
        var save = actions.Put(ActionButton(saved ? "已加入" : "稍后阅读", null, saved ? "check" : "save", active: saved, outline: !saved).Gap(0, 0, 8, 8));
        save.ToolTip=saved?"从稍后阅读移除":"加入稍后阅读，仅保存在本机";
        save.Click += (_, _) => { Mark(card); Snapshot(); Start(); };
        if(!independent)actions.Put(FavoriteButton(at, book, likes, ct).Gap(0, 0, 8, 8));
        actions.Put(ActionButton(at.Route.LocalCopy ? "文件位置" : "下载 CBZ", () => RequestPackage(card), at.Route.LocalCopy ? "folder" : "download", outline: true).Gap(0, 0, 8, 8));
        if (!independent && at.Route.LocalCopy && !Pref.Offline) actions.Put(ActionButton("官网详情", () => Go(new(Area.Detail, Id: book.Id)), "cloud", outline: true).Gap(0, 0, 8, 8));
        if(independent&&Desk.MatchedBook(book.Id) is >0 and var site && !Pref.Offline&&!Desk.Disabled(Feature.Detail))
            actions.Put(ActionButton("查看匹配作品",()=>Go(new(Area.Detail,Id:site)),"cloud",outline:true).Gap(0,0,8,8)).ToolTip="打开已核对的官网作品 #"+site;
        var tagBlock=main.Put(new StackPanel(),1);
        foreach (var group in book.Tags.GroupBy(t => t.Category).OrderBy(g => Array.IndexOf(new[] { "作者", "社团", "原作", "角色", "标签", "分类", "语言", "其他" }, g.Key)))
        {
            var row = tagBlock.Put(Columns(52, -1).Gap(bottom: 3));
            row.Put(Label(group.Key, 13, Muted).Gap(top: 3)).VerticalAlignment = VerticalAlignment.Top;
            var tags = row.Put(new WrapPanel(), 1);
            foreach (var tag in group)
            {
                if(tag.Id<=0||independent)
                {
                    tags.Put(SelectableLabel(tag.Name,12,Ink).Gap(8,5,12,6));
                    continue;
                }
                Panel pair = tag.Type == "artist" ? tags.Put(Row().Gap(right: 6)) : tags;
                var b = pair.Put(Control(SelectableLabel(tag.Name, 12, Ink), () => Go(TagRoute(tag)), tag.Name + " · " + Count(tag.Count) + " 本").Gap(0, 0, 6, 5));
                b.Padding = new(9, 4, 9, 4); b.MaxWidth = 300; b.Background = Paint(Pale);
                if (tag.Type == "artist" && tag.Id>0) pair.Put(FollowButton(tag, true).Gap(0, 0, 4, 5));
                b.PreviewMouseDown += (_, e) =>
                {
                    if (e.ChangedButton == MouseButton.Middle) { NewTab(TagRoute(tag), false); e.Handled = true; }
                };
            }
        }
        ComposeDetail(main,cover,info,tagBlock,bookTitle,labels,meta,actions);
        content.Put(Rule().Gap(0, Design.StyleId==Design.Inkline?12:23, 0, 14));
        var bar = content.Put(Columns(-1, 0).Gap(bottom: 15));
        var sections = bar.Put(Row());
        string[] names = at.Route.LocalCopy ? ["内页预览"] : ["内页预览", "相似作品", "评论"];
        foreach (var item in names)
        {
            var label = item + (item == names[0] ? "  " + book.NumPages : "");
            var b = sections.Put(ActionButton(label, () => { at.Section = item; at.Offset = Math.Max(0, bar.TranslatePoint(new Point(), content).Y - 14); Start(); },
                item == names[0] ? "grid" : item == "相似作品" ? "book" : "chat", active: at.Section == item).Gap(right: 9));
        }
        if (at.Section == names[0])
        {
            var jump = bar.Put(Row(), 1);
            jump.Put(Label("跳至", 12, Muted).Gap(right: 8));
            var number = jump.Put(new TextBox { Width = 54, MaxLength = 5, FontSize = 13, ToolTip = "输入页码，按回车跳到该页的预览" });
            var (previewWidth,previewGap)=Design.StyleId switch
            {
                Design.Paper=>(157,22), Design.Night=>(151,12), Design.Sea=>(136,18),
                Design.Aurora=>(145,12), Design.Inkline=>(112,5), _=>(131,14)
            };
            var tiles = content.Put(new Tiles(viewer, book.NumPages,previewWidth,previewGap, w => Math.Floor(w * 1.4) + 27, (i, w) =>
            {
                var frame = new Grid();
                var photo = frame.Put(Photo(book.Pages[i].Thumbnail, true, 230, ct,rounding:CoverRadius).Gap(bottom: 27));
                var caption = frame.Put(Label((i + 1).ToString(), 12, i + 1 == page ? Primary : Muted, i + 1 == page));
                caption.HorizontalAlignment = HorizontalAlignment.Center; caption.VerticalAlignment = VerticalAlignment.Bottom;
                if(Design.StyleId==Design.Inkline){caption.Text="P · "+(i+1).ToString("000");caption.FontFamily=Design.Mono;}
                if(Design.StyleId==Design.Paper){caption.FontFamily=Design.Display;caption.FontStyle=FontStyles.Italic;caption.FontSize=14;}
                var b = Control(frame, () => Go(new(Area.Reader, Id: book.Id, Page: i + 1, LocalCopy: at.Route.LocalCopy)), "阅读第 " + (i + 1) + " 页");
                b.Padding = new(0); b.VerticalContentAlignment = VerticalAlignment.Stretch; b.HorizontalContentAlignment = HorizontalAlignment.Stretch; b.VerticalAlignment = VerticalAlignment.Stretch;
                b.PreviewMouseDown += (_, e) => { if (e.ChangedButton == MouseButton.Middle) { NewTab(new(Area.Reader, Id: book.Id, Page: i + 1, LocalCopy: at.Route.LocalCopy), false); e.Handled = true; } };
                return b;
            }));
            void Jump()
            {
                if (!int.TryParse(number.Text, out var n) || n <= 0 || n > book.NumPages) { Note("请输入 1 到 " + book.NumPages + " 之间的页码"); return; }
                viewer.ScrollToVerticalOffset(tiles.TranslatePoint(new Point(), content).Y + tiles.RowTop(n - 1));
            }
            number.KeyDown += (_, e) => { if (e.Key == Key.Enter) { Jump(); e.Handled = true; } };
            jump.Put(Tool("right", "跳到预览页", Jump));
        }
        else if (at.Section == "相似作品")
        {
            var actionsBar=bar.Put(Row(),1);
            var related = (book.Related ?? []).Where(x => x != null && !x.Blacklisted && x.Id > 0).ToArray();
            if (related.Length == 0) content.Put(Label(Desk.Disabled(Feature.Related) ? "已关闭相似作品，可在设置的联网控制中开启。" : "暂无相似作品", 14, Muted));
            else
            {
                var hovers=PrepareHovers();
                static BookFormat Format(int width)=>BookFormat.For(false,width,152);
                var works=content.Put(new Tiles(viewer,related.Length,Format(Desk.Books.CardWidth),
                    (i,w)=>Tile(related[i],w,false,ct)));
                var sizing=new CoverTools(this,width=>works.Reformat(Format(width)));
                actionsBar.Put(sizing.Root.Gap(right:9));
                sizing.Adapt(bar,actionsBar,360);
                sizing.Attach(works);
                sizing.Connect(works);
                if(hovers!=null)works.ViewportChanged+=ids=>hovers.Viewport(ids.Select(i=>related[i].Id));
            }
            actionsBar.Put(ActionButton("单独打开", () => Go(new(Area.Related, Id: book.Id)), "forward"));
        }
        else _ = ShowComments(content, book.Id, at, ct);
        var top = Control(Icon("up", Muted, 18), () => viewer.ScrollToTop(), "返回顶部");
        top.HorizontalAlignment = HorizontalAlignment.Right; top.VerticalAlignment = VerticalAlignment.Bottom;
        top.Background = Paint(Pale); top.Padding = new(10); top.Margin = new(0, 0, 24, 21); top.Visible(false);
        viewer.ScrollChanged += (_, e) => top.Visible(e.VerticalOffset > 380);
        var grid = new Grid(); grid.Put(container); grid.Put(top); Body.Content = grid;
        Dispatcher.InvokeAsync(() => { if (!ct.IsCancellationRequested) viewer.ScrollToVerticalOffset(at.Offset); }, DispatcherPriority.ContextIdle);
    }

    async Task ShowComments(StackPanel content, int id, Place at, CancellationToken ct)
    {
        var status = content.Put(Label("正在读取评论…", 14, Muted));
        try
        {
            var data = await Api.Comments(id, at.CommentsPage, ct);
            if (ct.IsCancellationRequested) return;
            var list = data.Value;
            status.Text = list.Result.Length == 0 ? "暂无评论" : data.Notice ?? "";
            status.Visible(status.Text.Length != 0);
            foreach (var comment in list.Result)
            {
                var row = content.Put(new StackPanel().Gap(4, 8, 4, 12));
                string date = comment.PostDate is > 0 and < 253402300800 ? DateTimeOffset.FromUnixTimeSeconds(comment.PostDate).ToLocalTime().ToString("yyyy-MM-dd") : "";
                row.Put(SelectableLabel((comment.Poster?.Username ?? "匿名") + "    " + date, 13, Muted, true));
                row.Put(SelectableLabel(comment.Body, 14, Ink, false, true).Gap(0, 5, 0, 14));
                row.Put(Rule());
            }
            if (list.NumPages > 1)
            {
                var line = content.Put(Row());
                foreach (int step in new[] { -1, 1 })
                {
                    int target = at.CommentsPage + step;
                    var b = line.Put(ActionButton(step < 0 ? "上一页评论" : "下一页评论", () => { at.CommentsPage = target; Start(); }, outline: true).Gap(right: 12));
                    b.IsEnabled = target >= 1 && target <= list.NumPages;
                }
            }
            await Dispatcher.Yield(DispatcherPriority.ContextIdle);
            if (!ct.IsCancellationRequested) scroll?.ScrollToVerticalOffset(at.Offset);
        }
        catch (Exception e) { if (!ct.IsCancellationRequested) { status.Visible(true); status.Text = UserError.Explain(e); } }
    }

    readonly HashSet<int> changing = [];
    internal bool CheckingFavorite(int id) => changing.Contains(id);
    Action<bool?, int?>? updateDetailFavorite;
    Button FavoriteButton(Place at, Book book, TextBlock? likes, CancellationToken ct)
    {
        bool? value = book.IsFavorited ?? (Desk.HasFavorite(book.Id) ? true : null);
        bool verifyAgain = false;
        var button = ActionButton("官网收藏", null, "heart", outline: true);
        void Update()
        {
            string text = value == true ? "已收藏" : "官网收藏";
            var row = Row(); row.Put(Icon(value == true ? "check" : "heart", value == true ? Primary : Ink, 16).Gap(right: 7));
            row.Put(Label(text, 13, value == true ? Primary : Ink));
            button.Content = row; button.ToolTip = Desk.FavoriteUnavailable ?? (value == true ? "取消官网收藏" : "收藏到官网");
        }
        if (at.Route.Area == Area.Detail) updateDetailFavorite = (confirmed, count) =>
        {
            if (ct.IsCancellationRequested) return;
            value = confirmed;
            verifyAgain = !confirmed.HasValue;
            if (likes != null && count.HasValue) likes.Text = Count(count.Value) + " 收藏";
            Update();
        };
        Update();
        button.Click += async (_, _) =>
        {
            if (!Api.Authorized) { OpenAccountSettings(); Note("官网收藏需要 API Key"); return; }
            if (Desk.FavoriteUnavailable is string reason) { Note(reason); return; }
            if (Desk.EditingFavorite(book.Id) || !changing.Add(book.Id)) { Note("正在确认收藏状态"); return; }
            button.IsEnabled = false;
            button.Content = value==true?"准备取消…":"正在收藏…";
            try
            {
                if (value == null || at.Notice != null || verifyAgain)
                {
                    var check = await Api.Favorite(book.Id, null, ct);
                    if (ct.IsCancellationRequested) return;
                    verifyAgain = false;
                    if (value != check.Favorited && (value.HasValue || check.Favorited))
                    {
                        value = check.Favorited;
                        at.Book = book with { IsFavorited = value, NumFavorites = check.NumFavorites ?? book.NumFavorites };
                        Note(check.Favorited ? "已在官网收藏" : "官网上未收藏该作品");
                        return;
                    }
                    value = check.Favorited;
                }
                if (value == true && !Approve("取消官网收藏", "将从" + (IsPreview ? "演示" : "官网") + "收藏中移除 #" + book.Id + "，本机阅读记录不变。", "确认移除")) return;
                button.Content = value==true?"正在取消…":"正在收藏…";
                if(!ct.IsCancellationRequested&&at.Route.Area==Area.Reader)Reader?.UpdateHeart(value!=true);
                var result = await Desk.ChangeFavorite(book.Id, value != true, fromReader: true);
                value = result!.Favorited;
                if (likes != null && result.NumFavorites != null) likes.Text = Count(result.NumFavorites.Value) + " 收藏";
                Note(value == true ? "已加入收藏" : "已取消收藏");
            }
            catch (Exception ex)
            {
                verifyAgain = true;
                if(!ct.IsCancellationRequested&&at.Route.Area==Area.Reader)Reader?.UpdateHeart(value);
                if (!ct.IsCancellationRequested) { Note(UserError.Explain(ex)); }
            }
            finally { changing.Remove(book.Id); if (!ct.IsCancellationRequested) { Update(); button.IsEnabled = true; } }
        };
        return button;
    }
    bool Approve(string title, string message, string confirm)
    {
        var dialog = new Window
        {
            Owner = this,
            Title = title,
            Width = 424,
            SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false,
            Background = Paint(Surface),
            FontFamily = FontFamily,
            Resources = Resources
        };
        var panel = new StackPanel { Margin = new Thickness(24) };
        panel.Put(Label(title, 19, Ink, true)); panel.Put(Label(message, 14, Muted, false, true).Gap(0, 12, 0, 21));
        var row = panel.Put(Row()); row.HorizontalAlignment = HorizontalAlignment.Right;
        row.Put(ActionButton("取消", () => dialog.DialogResult = false, outline: true).Gap(right: 10)).IsCancel = true;
        row.Put(ActionButton(confirm, () => dialog.DialogResult = true, main: true));
        dialog.Content = panel; return dialog.ShowDialog() == true;
    }
}
