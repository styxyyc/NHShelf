using static NativeShelf.UI.Elements;
using E = NativeShelf.UI.Elements;

namespace NativeShelf.Bookshelf;

internal partial class Shelf
{
    void NamingBar(DockPanel pageRoot, int[] ids)
    {
        var line = pageRoot.Docked(Columns(0, -1, 0).Gap(bottom: 14), Dock.Top);
        var button = line.Put(ActionButton("命名与排序", NamingPane, "sort", outline: true).Gap(right: 12));
        button.IsEnabled = !QueueBusy;
        if (QueueBusy) { button.ToolTip="暂停下载或停止补全后可修改文件名"; ToolTipService.SetShowOnDisabled(button,true); }
        string summary = db.SmartNames ? "智能命名 · " + (db.Naming.ChineseFirst ? "中文优先" : "日文优先") : "编号模板";
        summary += db.AutoOrder ? "    /    作者、系列、集数" : "    /    手动顺序";
        if (db.SmartNames)
        {
            int inferred = ids.Count(id => db.NameFor(id).Inferred);
            if (inferred > 0) summary += $"    /    已补首集 {inferred} 本";
        }
        var caption = line.Put(Label(summary, 12, E.Muted), 1);
        caption.ToolTip = summary + "\n拖动或置顶会保留本队列的手动顺序。";
        var commands = line.Put(E.Row(), 2);
        if (!QueueBusy && (db.SmartNames || db.AutoOrder) && ids.Any(MissingNameData))
        {
            var load = commands.Put(ActionButton("补全资料", PreviewQueueNames, "reload", outline: true).Gap(7));
            load.IsEnabled = !Settings.Offline && !Disabled(Feature.Metadata);
            load.ToolTip = Disabled(Feature.Metadata) ? "在设置的联网控制中开启补全资料与标签" : Settings.Offline ? "离线模式下仅使用本地资料" : "联网补全标题和作者，预览文件名，不会开始下载";
            ToolTipService.SetShowOnDisabled(load, true);
        }
        if (!QueueBusy && ids.Length > 1 && !db.AutoOrder)
            commands.Put(ActionButton("恢复自动排序", RestoreQueueOrder, active: true).Gap(7));
    }

    void RestoreQueueOrder()
    {
        if (QueueBusy) return;
        db.Naming.Sort = true; db.Naming.ManualOrder = false;
        ApplyNaming("已按作者、系列、集数重新排列。");
    }

    void ApplyNaming(string message)
    {
        db.PlanQueue();
        SaveChanges();
        ClosePane(); if (view==4 && queueSurface!=null) queueSurface.Update(true); else Render(); Note(message);
    }

    void NamingPane()
    {
        if (QueueBusy) { Note("请先暂停当前任务，再调整命名。"); return; }
        Pane("命名与排序");
        var options = db.Naming;
        var smart = Add(drawer, new CheckBox { Content = "智能命名新下载的 CBZ", IsChecked = db.SmartNames, FontSize = 15, FontWeight = FontWeights.SemiBold });
        Txt(drawer, "单本只写作者和作品名。识别到同作者的续集时，唯一缺号的首集会补为 01。", 13, muted, m: new(0, 7, 0, 10));
        var lang = Row(drawer);
        var choices = new[] { "日文优先", "中文优先" };
        int language = options.ChineseFirst ? 1 : 0;
        Action? refreshExample = null;
        Combo(lang, choices, language, i => { language = i; refreshExample?.Invoke(); });
        Txt(lang, "同系列尽量统一，缺少中日文标题时使用英文。", 12, muted);
        var preview = new StackPanel();
        var box = Box(drawer, preview, 13); box.Margin = new(0, 16, 0, 15);
        var sample = Txt(preview, "", 14, ink, true);
        var note = Txt(preview, "", 12, muted, m: new(0, 6, 0, 0));
        var sort = Add(drawer, new CheckBox { Content = "自动按作者、系列和集数排列队列", IsChecked = options.Sort ?? db.SmartNames, FontSize = 14 });
        Txt(drawer, "拖动或置顶会暂时改为手动排序。重新应用自动排序或清空后重新入队即可恢复。", 12, muted, m: new(0, 6, 0, 16));
        Txt(drawer, "作者别名", 14, ink, true);
        Txt(drawer, "每行写一组「原署名 = 统一名」，例如  A. Mori = 青森。也可使用作者标签名。", 12, muted, m: new(0, 5, 0, 7));
        var aliases = Add(drawer, new TextBox
        {
            AcceptsReturn = true, Height = 96, MaxLength = 16000, VerticalContentAlignment = VerticalAlignment.Top,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, ToolTip = "作者别名",
            Text = string.Join(Environment.NewLine, options.Aliases.Select(pair => $"{pair.Key} = {pair.Value}"))
        });
        Txt(drawer, "只影响新下载的文件和队列顺序，保留书库原题、已下载文件与续传进度。", 12, muted, m: new(0, 12, 0, 0));
        var error = Txt(drawer, "", 13, accent, m: new(0, 6, 0, 0));
        void Update()
        {
            bool enabled = smart.IsChecked == true;
            lang.IsEnabled = enabled;
            sample.Text = !enabled ? db.FilenamePattern + ".cbz" : language == 1 ?
                "[青森] 海边 02 夏日来信 [NH-123].cbz" : "[青森] 海辺 02 夏の便り [NH-123].cbz";
            note.Text = enabled ? "末尾编号用于识别文件和防重。需要用 4.x 扫描时，请关闭智能命名。" :
                "沿用编号开头的文件名模板，可在书库与下载设置里编辑。";
        }
        refreshExample = Update;
        smart.Click += (_, _) => Update();
        Update();
        Btn(drawerActions, "取消", ClosePane);
        Btn(drawerActions, "应用到队列", () =>
        {
            if (QueueBusy) return;
            var map = new Dictionary<string, string>();
            var seen = new HashSet<string>();
            int line = 0;
            foreach (string raw in aliases.Text.Split('\n'))
            {
                line++;
                if (string.IsNullOrWhiteSpace(raw)) continue;
                string[] pieces = raw.Replace('＝', '=').Split('=').Select(QueueTitle.Clean).ToArray();
                if (pieces.Length != 2 || pieces.Any(p => p.Length > 100 || !QueueTitle.IsCredit(p)) || !seen.Add(QueueTitle.Fold(pieces[0])))
                { error.Text = $"第 {line} 行别名重复或格式有误，请使用「原署名 = 统一名」。"; aliases.Focus(); return; }
                map.Add(pieces[0], pieces[1]);
            }
            options.Smart = smart.IsChecked == true; options.Sort = sort.IsChecked == true;
            options.ManualOrder = false;
            options.ChineseFirst = language == 1; options.Aliases = map;
            ApplyNaming("命名与排序已保存，现有文件保持原样。");
        }, true);
    }

    void EditQueueName(int id)
    {
        if (QueueBusy || !db.Queue.Contains(id)) return;
        Pane("修正文件名    ·    #" + id);
        var m = db.Item(id);
        var current = db.NameFor(id);
        var prior = db.Naming.Edits.GetValueOrDefault(id);
        Txt(drawer, m.Name(), 14, ink, true);
        if (m.JP.Length > 0 && m.JP != m.Name()) Txt(drawer, m.JP, 12, muted, m: new(0, 4, 0, 0));
        if (m.Tag("artist").Length > 0) Txt(drawer, "作者标签    " + m.Tag("artist"), 12, muted, m: new(0, 5, 0, 0));
        TextBox Field(Panel parent, string label, string text)
        {
            Txt(parent, label, 13, ink, true, new(0, 16, 0, 6));
            return Add(parent, new TextBox { Text = text, ToolTip = label, MaxLength = 320 });
        }
        var author = Field(drawer, "作者", current.Author);
        var fields = Add(drawer, Columns(-1, 135));
        var series = Field(fields.Put(new StackPanel().Gap(right: 12)), "系列名", current.Series);
        var part = Field(fields.Put(new StackPanel(), 1), "集数", current.Part?.Label ?? "");
        var work = Field(drawer, "作品名", current.Work);
        Txt(drawer, "单本请留空系列名和集数。系列没有独立副标题时，可留空作品名。", 12, muted, m: new(0, 7, 0, 14));
        var panel = new StackPanel(); Box(drawer, panel, 14);
        Txt(panel, "保存为", 12, muted);
        var preview = Txt(panel, "", 14, ink, true, new(0, 5, 0, 0));
        Txt(drawer, "仅修正这本的命名。多个署名需要统一时，请在「命名与排序」里填写作者别名。", 12, muted);
        void Finish(string message)
        {
            RememberListPosition(); ApplyNaming(message);
        }
        Btn(drawerActions, "恢复自动识别", () =>
        {
            if (QueueBusy) return;
            db.Naming.Edits.Remove(id);
            Finish("已恢复自动识别。");
        }, enabled: db.Naming.Edits.ContainsKey(id));
        QueueEdit? edit = null;
        var apply = Btn(drawerActions, "保存修正", () =>
        {
            if (QueueBusy || edit == null || !db.Queue.Contains(id)) return;
            if (edit.AutomaticAuthor && edit.AutomaticSeries && edit.AutomaticWork)
            { Finish("已保留自动识别。"); return; }
            db.Naming.Edits[id] = edit;
            Finish("本书命名已修正。");
        }, true);
        void Update()
        {
            edit = null; apply.IsEnabled = false; preview.Foreground = ColorOf(accent);
            string a = QueueTitle.Clean(author.Text), s = QueueTitle.Clean(series.Text);
            string p = QueueTitle.Clean(part.Text), w = QueueTitle.Clean(work.Text);
            if (a.Length == 0) { preview.Text = "请填写作者，作者不明可填「佚名」。"; return; }
            Issue? issue = QueueTitle.ManualIssue(p);
            if ((s.Length > 0) != (p.Length > 0) || p.Length > 0 && issue == null)
            { preview.Text = "系列名和集数需一起填写。集数可用 1、2.5 或番外篇。"; return; }
            if (s.Length == 0 && w.Length == 0) { preview.Text = "请填写作品名。"; return; }
            bool autoSeries = (prior?.AutomaticSeries ?? true) && s == current.Series && (issue?.Label ?? "") == (current.Part?.Label ?? "");
            edit = new(a, s, p, w, (prior?.AutomaticAuthor ?? true) && a == current.Author, autoSeries,
                autoSeries && (prior?.AutomaticWork ?? true) && w == current.Work);
            preview.Text = Path.GetFileName(QueueFiles.Smart(db.Folder, id, new(a, s, issue, w)));
            preview.Foreground = ColorOf(ink); apply.IsEnabled = true;
        }
        foreach (var field in new[] { author, series, part, work }) field.TextChanged += (_, _) => Update();
        Update();
    }
}
