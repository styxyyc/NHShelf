using NativeShelf.UI;
using static NativeShelf.UI.Elements;
using E = NativeShelf.UI.Elements;

namespace NativeShelf.Bookshelf;

internal partial class Shelf
{
    Tiles? taskTiles;
    ScrollViewer? taskViewer;

    void DrawTransfers(CancellationToken lifetime)
    {
        if (view == 4)
        {
            queueSurface = new QueueSurface(this,lifetime);
            queueSurface.Update();
            return;
        }
        var entries = CompletedRows();
        var pageRoot = new DockPanel { Margin = new(2, 1, 1, 0) };
        pageSlot.Content = pageRoot;
        var head = pageRoot.Docked(Columns(-1, 0).Gap(bottom: 18), Dock.Top);
        var words = head.Put(new StackPanel());
        words.Put(Label("下载历史", 25, E.Ink, true));
        string summary = $"共 {entries.Length:N0} 条  ·  按{(db.Naming.HistoryByName ? "文件名" : "完成时间")}排列";
        var caption = words.Put(Label(summary, 12, E.Muted).Gap(0, 4, 12));
        caption.ToolTip = summary;
        TransferCommands(head, true, []);
        var viewer = taskViewer = Scroll(new Grid());
        viewer.Padding = new(0, 0, 12, 0);
        var records = entries;
        if (entries.Length != 0)
        {
            var bar = pageRoot.Docked(Columns(-1, 0).Gap(bottom: 17), Dock.Top);
            var find = bar.Put(new Grid());
            bar.Put(ActionButton(db.Naming.HistoryByName ? "按完成时间" : "按文件名", () =>
            {
                db.Naming.HistoryByName = !db.Naming.HistoryByName;
                offsets[2] = 0; SaveChanges(); Render();
            }, "sort", outline: true).Gap(10), 1).ToolTip = db.Naming.HistoryByName ?
                "最近下载的排在前面" : "按实际文件名排列，智能命名的同一系列会排在一起";
            var field = searchBox = find.Put(new TextBox { Text = query, Height = 36, MaxLength = 512, Padding = new(12, 4, 30, 4) });
            var hint = find.Put(Label("搜索标题、编号或文件名", 13, Quiet).Gap(12));
            hint.IsHitTestVisible = false;
            find.Put(Tool("close", "清空搜索", field.Clear, E.Muted, 13)).HorizontalAlignment = HorizontalAlignment.Right;
            void Match()
            {
                hint.Visible(field.Text.Length == 0);
                query = field.Text.Trim();
                records = query.Length == 0 ? entries : entries.Where(h => Path.GetFileName(h.Filename).Contains(query, StringComparison.OrdinalIgnoreCase) ||
                    db.Item(h.Id).Match(query)).ToArray();
                caption.Text = query == "" ? summary : $"找到 {records.Length:N0} 条记录";
            }
            Match();
            field.TextChanged += (_, _) =>
            {
                Match(); viewer.ScrollToTop(); taskTiles?.Refresh(records.Length);
            };
        }
        taskText = null; taskBar = null;
        if (entries.Length == 0)
        {
            var empty = pageRoot.Put(new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
            empty.Put(Icon("time", E.Muted, 34));
            empty.Put(Label("还没有下载记录", 18, E.Ink, true).Gap(0, 15, 0, 6)).TextAlignment = TextAlignment.Center;
            empty.Put(Label("完成后会在这里显示文件大小和下载方式", 13, E.Muted)).TextAlignment = TextAlignment.Center;
            empty.Put(ActionButton("查看下载队列", () => Go(4), main: true).Gap(top: 19)).HorizontalAlignment = HorizontalAlignment.Center;
            return;
        }
        var tiles = taskTiles = new Tiles(viewer, records.Length, 0, TransferGap, _ => TransferHeight,
            (i, _) => HistoryRow(records[i], lifetime));
        pageRoot.Put(viewer); viewer.Content = tiles;
        _ = Dispatcher.InvokeAsync(() =>
        {
            if (!lifetime.IsCancellationRequested) viewer.ScrollToVerticalOffset(offsets[view]);
        }, System.Windows.Threading.DispatcherPriority.ContextIdle);
    }

    void TransferCommands(Grid head, bool past, int[] ids)
    {
        var commands = head.Put(E.Row(), 1);
        commands.Put(ActionButton(past ? "下载队列" : "下载历史", () => Go(past ? 4 : 2), past ? "download" : "time", outline: true).Gap(right: 7));
        commands.Put(ActionButton("下载诊断",PackageDiagnostics,"pulse",outline:true).Gap(right:7));
        commands.Put(ActionButton("下载目录",OpenDir,"folder",outline:true).Gap(right:7)).ToolTip="打开下载目录";
        if (!past && QueueBusy) commands.Put(ActionButton(PreparingNames ? "停止补全" : "暂停下载", PauseQueue, main: true));
        else if (!past && ids.Length != 0)
        {
            if (ids.Any(db.Errors.ContainsKey))
                commands.Put(ActionButton("重试失败", () => { retryFailed = true; AskForPack(null); }, "reload", outline: true).Gap(right: 7));
            commands.Put(ActionButton("开始下载", Start, "download", true)).ToolTip = DownloadHint;
            var options = commands.Put(Tool("more", "更多下载操作").Gap(6));
            options.Click += (_, _) => Menu(options, [
                ("只用逐页续传", () => DownloadBooks(null, ""), false),
                ("下载设置", () => Go(6), false),
                ("清空等待列表", () =>
                {
                    if (QueueBusy || !host!.Confirm("清空下载队列", "未完成的任务将移出队列。已缓存的页面和本地文件会保留。", "清空")) return;
                    db.Queue.Clear(); db.Errors.Clear(); db.ResumeMode = ""; SaveChanges(); Render();
                }, false)
            ]);
        }
    }

    CompletedBook[] CompletedRows()
    {
        var records = db.History.ToList();
        var paths = records.Select(h => h.Filename).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var (id, path) in files)
        {
            if (!paths.Add(path)) continue;
            var file = new FileInfo(path);
            if (file.Exists) records.Add(new(id, path, "本地文件", file.LastWriteTime, file.Length));
        }
        return db.Naming.HistoryByName
            ? records.OrderBy(h => Path.GetFileName(h.Filename), QueueNames.Natural).ThenByDescending(h => h.Time).ToArray()
            : records.OrderByDescending(h => h.Time).ToArray();
    }
    FrameworkElement TransferCover(int id, CancellationToken token)
    {
        var m = db.Item(id);
        if (files.ContainsKey(id) || db.Covers && MediaAddress.ValidPath(m.Cover))
            return host!.Photo(files.ContainsKey(id) ? Packages.LocalPath(id, 1) : m.Cover, true, 180, token);
        return E.Box(Icon("book", Quiet, 23), Pale);
    }
    FrameworkElement HistoryRow(CompletedBook item, CancellationToken token)
    {
        var row = Columns(55, -1, 0).Gap(12, 11, 16, 11);
        row.Put(TransferCover(item.Id, token));
        var data = row.Put(new StackPanel { VerticalAlignment = VerticalAlignment.Center }.Gap(16, 0, 14), 1);
        string title = Path.GetFileNameWithoutExtension(item.Filename);
        data.Put(Label(title, 14, E.Ink, true)).ToolTip = item.Filename;
        data.Put(Label($"{item.Time.LocalDateTime:yyyy-MM-dd  HH:mm}    ·    {item.Mode}    ·    {item.Bytes / 1048576d:N2} MB", 12, E.Muted).Gap(top: 7));
        bool exists = File.Exists(item.Filename) && LocalBooks.Supported(item.Filename);
        var buttons = row.Put(E.Row(), 2);
        if (exists && files.ContainsKey(item.Id)) buttons.Put(ActionButton("本地阅读", () => OpenOnline(item.Id, true), "book", active: true).Gap(right: 7));
        if(exists)buttons.Put(Tool("folder","打开文件位置",()=>FileLocation.Show(item.Filename,Note,true)).Gap(right:7));
        buttons.Put(ActionButton(exists ? "打开 "+Path.GetExtension(item.Filename)[1..].ToUpperInvariant() : "文件已移走", () => Open(item.Filename), outline: true)).IsEnabled = exists;
        return TransferFrame(row,false,0);
    }
    static double TransferGap=>Design.StyleId switch
    {
        Design.Inkline=>0,Design.Paper=>3,Design.Night=>7,Design.Sea=>13,_=>10
    };
    static double TransferHeight=>Design.StyleId switch
    {
        Design.Inkline=>82,Design.Paper=>91,Design.Night=>109,Design.Sea=>99,Design.Aurora=>96,_=>102
    };
    static Border TransferFrame(Grid row,bool running,int index)
    {
        int design=Design.StyleId;
        var panel=E.Box(row,Surface,design==Design.Classic?12:Design.Current.Radius,border:running?Primary:Line);
        if (design is Design.Paper or Design.Inkline)
        {
            panel.CornerRadius=new(0);
            panel.BorderThickness=new(running?4:0,0,0,1);
            if(design==Design.Inkline && index%2==1)panel.Background=Paint(Pale);
            row.Margin=new(4,6,13,6);
        }
        if (design==Design.Night)
        {
            panel.Background=Design.Wash(Design.Palette.Fill,Design.Palette.Surface,10);
            panel.BorderThickness=new(3,0,0,0);
        }
        if (design==Design.Sea)
        {
            panel.Background=Design.Wash(E.IsDark?"#AF0F3042":"#D9FDFFFF",E.IsDark?"#C6214155":"#BEE4F4FC",50);
            if(!running)panel.BorderBrush=Design.Wash("#B0FFFFFF","#4371B7CD",64);
        }
        if(design==Design.Aurora)
        {
            panel.Background=Design.Wash(Design.Palette.Surface,Design.Palette.Fill,13);
            if(running)panel.BorderBrush=Design.Wash("#8855EB","#14BEAE",23);
        }
        return panel;
    }
    FrameworkElement WaitingRow(int id, int index, CancellationToken token)
    {
        var row = Columns(42, 55, -1, 0).Gap(8, 11, 15, 11);
        var handle = row.Put(new Grid { Background=Brushes.Transparent });
        var grip = handle.Put(new StackPanel { VerticalAlignment=VerticalAlignment.Center, HorizontalAlignment=HorizontalAlignment.Center });
        var cover = row.Put(TransferCover(id, token), 1);
        var number=grip.Put(Label((index+1).ToString(Design.StyleId==Design.Inkline?"000":"0"),12,Quiet));
        number.TextAlignment=TextAlignment.Center;
        number.FontFamily=Design.StyleId==Design.Inkline?Design.Mono:Design.Heading;
        if(Design.StyleId==Design.Paper)
        {
            number.FontStyle=FontStyles.Italic;
            number.Foreground=Paint(Primary);
            number.FontSize=16;
        }
        if(Design.StyleId==Design.Aurora)
        {
            number.Foreground=Paint(E.White);
            number.Background=Design.Wash("#6446B7","#2C607F");
            number.Padding=new(5,2,5,2);
        }
        if (active!=id)
        {
            grip.Put(Icon("grip",Quiet,15).Gap(top:3));
            handle.Tag=cover.Tag=dragHandle;
            handle.ToolTip=cover.ToolTip="按住拖动排序，Esc 取消";
            handle.Cursor=cover.Cursor=Cursors.SizeNS;
        }
        var data = row.Put(new StackPanel { VerticalAlignment = VerticalAlignment.Center }.Gap(16, 0, 14), 2);
        string original = db.Item(id).Name();
        string path = Engine.Filename(db, id, original);
        string preview = db.SmartNames && QueueFiles.Identify(path, out _, out string formatted) ? formatted : original;
        var title = data.Put(Control(Label(preview, 14, E.Ink, true), () => ShowBook(db.Item(id)), "查看下载详情"));
        title.ToolTip = $"查看下载详情    ·    #{id}\n{original}\n保存为    {Path.GetFileName(path)}";
        title.Padding = new(0); title.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        if (active == id)
        {
            taskText = data.Put(Label(progress, 12, Primary).Gap(top: 4));
            taskBar = data.Put(new ProgressBar { Height = 4, Foreground = Paint(Primary), BorderThickness = new(0), Background = Paint(Line) }.Gap(top: 8));
            Progress(progress);
        }
        else
        {
            bool failure = db.Errors.TryGetValue(id, out var error);
            string state = !db.SmartNames ? "" : db.Naming.Edits.ContainsKey(id) ? "    ·    已修正" :
                db.NameFor(id).Inferred ? "    ·    已补首集" : db.NameFor(id).Author == QueueNames.Unknown ? "    ·    作者待确认" : "";
            var words = data.Put(Label(failure ? $"#{id}    ·    {error}" : $"#{id}    ·    等待下载{state}", 12, failure ? Primary : E.Muted).Gap(top: 6));
            words.ToolTip = words.Text;
        }
        var actions = row.Put(E.Row(), 3);
        if (active == id) actions.Put(Badge("下载中", Primary, Tint));
        else if (QueueBusy) actions.Put(ActionButton(runningBatch!=null?"下一本":"置顶", () => PrioritizeWaiting(id), "up", outline: true));
        else
        {
            if (db.SmartNames) actions.Put(ActionButton("改名", () => EditQueueName(id)).Gap(right: 4)).ToolTip = "修正文件名";
            actions.Put(ActionButton("置顶", () =>
            {
                if (!QueueBusy) PrioritizeWaiting(id);
            }, "up", outline: true).Gap(right: 7)).IsEnabled = index > 0;
            var remove=actions.Put(ActionButton("移出",()=>
            {
                if(QueueBusy||db.Queue.IndexOf(id) is not (>=0 and var position))return;
                var originalLibrary=db;
                bool failed=db.Errors.Remove(id,out var prior);
                db.Queue.RemoveAt(position);SaveChanges();Render();
                host!.UndoNotice($"已将 #{id} 移出队列，缓存仍保留",()=>
                {
                    if(QueueBusy||originalLibrary!=db||!Free(id)||db.Pick.Contains(id))
                    {host.Notice("队列状态已改变，未重复添加");return;}
                    db.Queue.Insert(Math.Min(position,db.Queue.Count),id);
                    if(failed&&prior!=null)db.Errors[id]=prior;
                    SaveChanges();Render();host.Notice("已恢复到原队列位置");
                });
            }));
            remove.ToolTip="移出队列";remove.Padding=new(8,6,8,6);
        }
        var item = TransferFrame(row,active==id,index);
        item.Tag=id;
        return item;
    }
}
