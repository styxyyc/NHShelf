using System.Diagnostics;
using System.Windows.Threading;
using Microsoft.Win32;
using static NativeShelf.UI.Elements;

namespace NativeShelf.UI;

public partial class Shell
{
    void ClearViews(bool forgetSearch = false, bool keepPosition = false)
    {
        foreach (var tab in tabs)
            foreach (var view in tab.Back.Concat(tab.Forward).Append(tab.View))
            {
                view.Book = null; view.Pages.Clear(); view.Notice = null; if (!keepPosition) view.Offset = 0;
                if (forgetSearch) view.Draft = "";
            }
    }
    void SetAccount(string? key)
    {
        if (Desk.AccountInUse || changing.Count != 0) { Note("请等待收藏确认，或先暂停下载和同步，再更改账号。"); return; }
        Store.SetKey(key);
        ClearViews();
        foreach (var tab in tabs)
        {
            tab.Forward.RemoveAll(p => p.Route.Area == Area.Favorites);
            tab.Back.RemoveAll(p => p.Route.Area == Area.Favorites);
            if (tab.View.Route.Area == Area.Favorites) tab.View = new(new());
        }
        Here.Section = "官网账号";
        Start(); Note(key == null ? "已清除本机账号密钥" : "已验证并加密保存到本机");
    }
    void SetNetwork(Feature feature,bool enabled)
    {
        if(!enabled && feature==Feature.Favorite && (Desk.EditingFavorites||changing.Count!=0))
        { Note("正在确认收藏结果，请稍后再关闭。");return; }
        Pref.DisabledNetwork=enabled?Pref.DisabledNetwork&~feature:Pref.DisabledNetwork|feature;
        Desk.NetworkChanged(feature,enabled);
        if(enabled){ScheduleTracking(8);return;}
        if(feature is Feature.Authors or Feature.Series)
        {
            var area=feature==Feature.Authors?Area.Following:Area.Completion;
            sweeps.GetValueOrDefault(area)?.Stop.Cancel();
            if(feature==Feature.Authors)foreach(var pending in pendingFollows.Values.ToArray())pending.Cancel();
        }
    }
    void RenderSettings(CancellationToken ct)
    {
        var page = new StackPanel { Margin = new Thickness(30, 20, 30, 32), MaxWidth = 890 };
        var viewer = scroll = Scroll(page);
        var directory=settingsDirectory=new SettingsIndex(this,viewer,page);
        Dispatcher.InvokeAsync(() =>
        {
            if (ct.IsCancellationRequested) return;
            if (directory.JumpTo(Here.Section)) Here.Section="";
            else viewer.ScrollToVerticalOffset(Here.Offset);
        }, DispatcherPriority.ContextIdle);
        page.Put(Label(IsPreview ? "离线演示 · 使用本机示例数据" : "NHShelf    /    5.8.0", 13, Muted).Gap(0, 3, 0, 3));

        StackPanel Section(string title, string icon)
        {
            var line = page.Put(Row().Gap(0, 20, 0, 10));
            directory.Section(title,line);
            line.Put(Icon(icon, Muted, 18).Gap(right: 8));
            line.Put(Label(title, 16, Ink, true)).SetResourceReference(TextBlock.FontFamilyProperty,"HeadingFace");
            var stack = new StackPanel();
            page.Put(Box(stack, Surface, 12, 18, Line)).SetResourceReference(Border.CornerRadiusProperty,"SectionRadius");
            return stack;
        }
        Grid Setting(Panel panel, string title, string note)
        {
            if (panel.Children.Count > 0) panel.Put(Rule().Gap(0, 15, 0, 15));
            var row = panel.Put(Columns(-1, 0));
            directory.Index(title,note,row);
            var words = row.Put(new StackPanel().Gap(right: 18));
            words.Put(Label(title, 14, Ink, true));
            if (note != "") words.Put(Label(note, 12, Muted, false, true).Gap(top: 4));
            return row;
        }
        // Keep the saved choice visible while a parent switch temporarily
        // blocks the request. Re-evaluate siblings without rebuilding the page.
        Action? refreshSwitches=null;
        string? Limitation(Feature? feature)
        {
            if (feature==null) return null;
            if (Pref.Offline) return "离线中";
            return feature switch
            {
                Feature.Package or Feature.Pages when Desk.Disabled(Feature.Download) => "需文件下载",
                Feature.Download when Desk.Disabled(Feature.Package) && Desk.Disabled(Feature.Pages) => "未选下载方式",
                Feature.Random when Desk.Disabled(Feature.Detail) => "需作品详情",
                Feature.Warmup when !Track.Hover => "需悬停预览",
                Feature.Hover or Feature.Warmup when Desk.Disabled(Feature.Pictures) => "仅用缓存",
                Feature.AutoAuthors when Desk.Disabled(Feature.Authors) => "需关注作者",
                Feature.AutoSeries when Desk.Disabled(Feature.Series) => "需系列查找",
                Feature.Preload when Desk.Disabled(Feature.Reader) => "仅用本机",
                Feature.Cache when Desk.Disabled(Feature.Metadata) && Desk.Disabled(Feature.Pictures) => "无可缓存项",
                _ => null
            };
        }
        void Switch(Panel panel, string title, string note, Func<bool> read, Action<bool> write, Feature? feature=null, Button? shortcut=null)
        {
            var knob = Box(new Grid { Width = 16, Height = 16 }, White, 9);
            knob.VerticalAlignment = VerticalAlignment.Center;
            var track = Box(knob, Pale, 12, 3); track.Width = 40; track.Height = 22;
            var indicator=Row();
            var state=indicator.Put(Label("",12,Muted,true).Gap(right:8));
            indicator.Put(track);
            Button button;
            if (note=="")
            {
                var row=Columns(-1,0);
                row.Put(Label(title,13,Ink,true).Gap(right:8));
                row.Put(indicator,1);
                button=panel.Put(Control(row,null,title));
                directory.Index(title,"联网",button);
                button.HorizontalContentAlignment=HorizontalAlignment.Stretch;
                button.Background=Paint(Pale);
                button.Padding=new(11,5,10,5);
            }
            else
            {
                var entry=Setting(panel,title,note);
                button=Control(indicator,null,title);
                if(shortcut==null)entry.Put(button,1);
                else
                {
                    var actions=entry.Put(Row(),1);
                    actions.Put(shortcut.Gap(right:10));
                    actions.Put(button);
                    KeyboardNavigation.SetTabIndex(button,0);
                    entry.Tag=button;
                }
                button.Padding=new(4);
            }
            void Update()
            {
                bool active=read();
                string? reason=active ? Limitation(feature) : null;
                state.Text=reason??(active?"开":"关");
                state.Foreground=Paint(active && reason==null?Primary:Muted);
                track.Background=Paint(active && reason==null ? Brand : "#929BAD");
                knob.HorizontalAlignment = active ? HorizontalAlignment.Right : HorizontalAlignment.Left;
                button.ToolTip=title+(reason!=null ? " · 已保留开启 · "+reason : active ? " · 已开启" : " · 已关闭");
                System.Windows.Automation.AutomationProperties.SetName(button,(string)button.ToolTip);
            }
            refreshSwitches+=Update;
            Update();
            button.Click += (_, _) =>
            {
                bool before = read();
                write(!before); SavePreferences(); refreshSwitches.Invoke();
                if (before != read()) Motion.Switch(knob, read());
            };
        }

        AppearanceSettings(Section("主题外观", "image"),directory);
        var account = Section("官网账号", "user");
        if (IsPreview)
        {
            Setting(account, "演示账号", "切换收藏、下载示例 CBZ 和阅读均在本机完成。正式版与演示版使用各自的数据目录。");
        }
        else
        {
            var status = Setting(account, Api.Authorized ? "已保存 API Key" : "当前为访客",
                "浏览和阅读可直接使用。官网收藏和官网整包下载需要 API Key，密钥仅发送给官网 API，并由当前 Windows 用户加密保存。");
            status.Put(ActionButton("获取密钥", () =>
            {
                try { Process.Start(new ProcessStartInfo("https://nhentai.net/user/settings#apikeys") { UseShellExecute = true }); }
                catch { Note("无法启动默认浏览器"); }
            }, "link", outline: true), 1).ToolTip = "用系统默认浏览器打开官网密钥设置";
            var input = account.Put(Columns(-1, 0, 0).Gap(top: 13));
            var key = input.Put(new PasswordBox
            {
                Height = 36,
                BorderBrush = Paint(Line),
                BorderThickness = new(1),
                Padding = new(10, 4, 10, 4),
                VerticalContentAlignment = VerticalAlignment.Center,
                MaxLength = 544,
                ToolTip = "粘贴 API Key，不要输入账号密码"
            });
            var verify = input.Put(ActionButton("验证并保存", null, "check", true).Gap(9), 1);
            var hint = account.Put(Label("仅填写密钥，不需要账号密码。", 12, Muted, true, true).Gap(top: 7));
            verify.Click += async (_, _) =>
            {
                try
                {
                    if (Pref.Offline) { hint.Text = "请先关闭离线模式。"; return; }
                    if (Desk.Disabled(Feature.Account)) { hint.Text = "请先在联网控制里开启账号验证。"; return; }
                    if (Desk.AccountInUse || changing.Count != 0) { hint.Text = "请等待收藏确认，或先暂停下载和同步，再更改账号。"; return; }
                    var value = Catalog.NormalizeKey(key.Password);
                    if (Api.Authorized && value != Api.Key && !Approve("更换密钥", "确认后将清除上一账号的接口缓存。本机书签、阅读历史和 CBZ 会保留。", "继续")) return;
                    key.IsEnabled = verify.IsEnabled = false;
                    hint.Text = "正在向官网验证…";
                    await Api.TestKey(value, ct);
                    if (ct.IsCancellationRequested) return;
                    if (Pref.Offline || Desk.Disabled(Feature.Account)) { hint.Text = "已暂停账号验证，未保存新密钥。"; return; }
                    SetAccount(value);
                    if (Api.Key == value) key.Clear();
                }
                catch (Exception ex) { hint.Text = UserError.Explain(ex); hint.Foreground = Paint(Primary); }
                finally { verify.IsEnabled = key.IsEnabled = true; }
            };
            if (Api.Authorized) input.Put(ActionButton("清除密钥", () =>
            {
                if (Approve("清除本机密钥", "将清除本机保存的密钥和账号接口缓存，官网密钥仍然有效。", "清除")) SetAccount(null);
            }, outline: true).Gap(8), 2);
        }
        Setting(account,"备份与恢复","备份或恢复收藏、分组、进度、队列和设置。").Put(
            ActionButton("备份与恢复",()=>{LibraryPage(6);Desk.Backups();},"books",outline:true),1);
        Setting(account,"设备间同步","手机访问、局域网配对和已连接设备。").Put(
            ActionButton(Mobile?.Running==true?"管理连接":"手机访问",()=>Go(new(Area.Mobile)),"mobile",outline:true),1);
        var browse = Section("浏览与阅读", "book");
        Switch(browse, "启动时恢复上次的标签页", "保留各标签页的搜索条件、目录位置和阅读页码。", () => Pref.RestoreTabs, v =>
        {
            Pref.RestoreTabs = v; if (!v) Pref.OpenTabs.Clear();
        });

        Switch(browse, "首页显示继续阅读", "显示最近三本未读完的作品，优先打开本地副本。", () => Pref.ResumeShelf, v => Pref.ResumeShelf = v);
        var network=Section("联网控制","cloud");
        Switch(network, "离线模式", "只使用本机缓存和已下载的 CBZ，未缓存的内容需要联网。", () => Pref.Offline, v =>
        {
            if (Desk.EditingFavorites || changing.Count!=0) { Note("正在确认收藏结果，请稍后切换离线模式。"); return; }
            Pref.Offline = Api.Http.Offline = v;
            if(v){ Desk.PauseNetwork(); CancelPublicTasks(); } else { Desk.ResumeNetwork(); ScheduleTracking(8); }
            ClearViews(keepPosition:true); DrawNav(); Note(v ? "已暂停联网任务，下载和同步进度已保留" : "已恢复联网，可手动继续下载和同步");
        });
        var policy = Setting(network,"分项联网开关","优先处理收藏、当前阅读页和验证，其次是浏览，再是下载和同步。预读与自动检查排在后面。");
        var expand = policy.Put(ActionButton("展开",null,"down",outline:true),1);
        expand.ToolTip="展开联网控制";
        var items=network.Put(new StackPanel());
        items.Visible(false);
        void ShowNetwork(bool show)
        {
            items.Visible(show);
            expand.Content=Label(show?"收起":"展开",13);
            expand.ToolTip=show?"收起联网控制":"展开联网控制";
            System.Windows.Automation.AutomationProperties.SetName(expand,(string)expand.ToolTip);
            if (!show) return;
            viewer.UpdateLayout();
            var offset=network.TranslatePoint(new Point(),page).Y;
            viewer.ScrollToVerticalOffset(Math.Max(0,offset+page.Margin.Top-56));
        }
        directory.Network(items,()=>ShowNetwork(true));
        expand.Click+=(_,_)=>ShowNetwork(!items.IsVisible);
        void Group(string title,params Feature[] features)
        {
            items.Put(Label(title,13,Muted,true).Gap(0,10,0,3));
            var grid=items.Put(new System.Windows.Controls.Primitives.UniformGrid{Columns=2});
            foreach(var feature in features)
            {
                var cell=grid.Put(new StackPanel().Gap(0,2,9,2));
                Switch(cell,NetworkScope.Label(feature),"",()=>!Desk.Disabled(feature),v=>SetNetwork(feature,v),feature);
            }
        }
        Group("账号与阅读",Feature.Favorite,Feature.Reader,Feature.Account,Feature.LiveFavorites);
        // LiveFavorites controls the site view. Sync controls keeping an offline index.
        Group("浏览与搜索",Feature.Browse,Feature.Hot,Feature.Categories,Feature.Search,Feature.Detail,Feature.Comments,Feature.Related,Feature.Random);
        Group("封面与关注",Feature.Pictures,Feature.Warmup,Feature.Authors,Feature.Series);
        Group("探索、书库与文件",Feature.Explore,Feature.Sync,Feature.Metadata,Feature.Download,Feature.Package,Feature.Pages);
        items.Put(Label("「实时收藏列表」读取官网收藏，「收藏同步」在后台核对完整列表。关闭同步仍可逐页浏览。\n「文件下载」总控整包下载和逐页续传。关闭整包后只走逐页，关闭逐页后整包失败不会自动续传。\n关闭分项后仍可读本机文件和缓存。重新开启不会自动提交收藏或开始下载。",12,Muted,false,true).Gap(top:10));
        Switch(network,"自动检查作者","需开启「关注作者」。关闭自动检查后仍可手动检查。",()=>AutomaticFor(Area.Following),v=>AutomaticChecks(Area.Following,v),Feature.AutoAuthors);
        Switch(network,"自动检查系列","需开启「系列查找与补全」。关闭自动检查后仍可手动检查。",()=>AutomaticFor(Area.Completion),v=>AutomaticChecks(Area.Completion,v),Feature.AutoSeries);
        Switch(network,"后台缓存","空闲时保存收藏、已选和队列的资料与缩略图，遵守上面的封面及资料开关。",()=>Desk.Books.AutoCache,Desk.SetAutomaticCache,Feature.Cache);
        Switch(network, "滚动到边缘时加载相邻页", "按当前目录的联网权限自动翻页，最多保留连续三页。", () => Pref.AutoLoad, v => Pref.AutoLoad = v, Feature.None);
        Switch(network, "悬停预览内页", "停在封面上浮出三张缩略图，横移选页。「悬停自动轮换」开启时逐张补到六张。关闭图片联网后仅用缓存。", () => Track.Hover, v => { Track.Hover = v; Desk.SaveTracking(); }, Feature.Hover);
        Switch(network, "预加载相邻内页", "优先显示当前页，在线预读需开启「在线阅读」。", () => Pref.Preload, v => Pref.Preload = v, Feature.Preload);
        var distance=Setting(network,"阅读预载页数","在线阅读向前、向后各预载所选页数。本地单页和双页模式沿翻页方向预载，反向保留一页。手机单独设置。").Put(Row(),1);
        void ShowDistance()
        {
            distance.Children.Clear();
            foreach(int count in new[]{1,2,3})
            {
                bool chosen=Pref.PreloadPages==count;
                distance.Put(ActionButton($"{count} 页",()=>
                {
                    Pref.PreloadPages=count;SavePreferences();ShowDistance();
                },active:chosen,outline:true).Gap(left:6));
            }
        }
        ShowDistance();
        var data = Section("本机数据", "folder");
        void OpenTaskbar()
        {
            try { Process.Start(new ProcessStartInfo("ms-settings:taskbar"){UseShellExecute=true}); }
            catch(Exception ex) when(ex is System.ComponentModel.Win32Exception or InvalidOperationException or NotSupportedException)
            { Note("请右键 Windows 任务栏，打开「任务栏设置」，在系统托盘图标中找到 NHShelf。"); }
        }
        Switch(data,"最小化到系统托盘","只影响「−」最小化按钮。收起后可在右下角 ∧ 中单击图标，或再次启动 NHShelf。",
            ()=>Desk.Books.Tray,Desk.SetTray,shortcut:ActionButton("任务栏设置",OpenTaskbar,"gear",outline:true));
        var closingRow=Setting(data,"点击关闭按钮时","点 × 或按 Alt+F4 时直接退出或收进托盘。收起后下载继续，右键图标可退出。");
        var closingChoices=closingRow.Put(Row(),1);
        void ShowCloseChoices()
        {
            closingChoices.Children.Clear();
            foreach(bool hide in new[]{false,true})
            {
                bool chosen=Desk.CloseToTray==hide;
                string name=hide?"最小化到托盘":"直接退出";
                var choice=closingChoices.Put(ActionButton(name,()=>
                {
                    Desk.SetCloseToTray(hide);SavePreferences();ShowCloseChoices();
                },chosen?"check":"",active:chosen,outline:true).Gap(left:6));
                choice.Padding=new(10,6,10,6);
                choice.ToolTip=name+(chosen?" · 已选择":"")+(hide?"，后台任务继续":"，保存进度并停止任务");
                System.Windows.Automation.AutomationProperties.SetName(choice,choice.ToolTip.ToString()!);
            }
        }
        ShowCloseChoices();
        var openRow=Setting(data,"本地文件与打开方式",IsPreview?"Ctrl+O 打开 CBZ 或图片 ZIP，演示环境不会修改系统打开方式。":
            "Ctrl+O 直接阅读 CBZ 和图片 ZIP。添加候选应用只对当前 Windows 用户生效，保留默认程序。");
        var openTools=openRow.Put(Row(),1);
        openTools.Put(ActionButton("打开文件",ChooseLocal,"book",outline:true));
        if(!IsPreview && Environment.ProcessPath is {} appPath)
        {
            var cbzRow=Setting(data,"双击 CBZ 直接阅读","关联当前程序。若系统已有默认应用，请在 Windows 中搜索 .cbz 并选择 NHShelf。返回时自动定位到本地书架。");
            cbzRow.Put(ActionButton("关联 CBZ",()=>
            {
                try
                {
                    if(OpenWith.AssociateCbz(appPath))Note("已登记当前程序，双击 CBZ 即可阅读");
                    else Process.Start(new ProcessStartInfo("ms-settings:defaultapps"){UseShellExecute=true});
                }
                catch(Exception ex)when(ex is UserError or IOException or UnauthorizedAccessException or System.Security.SecurityException or System.ComponentModel.Win32Exception or InvalidOperationException)
                {Note("请右键 CBZ，选择「打开方式」→ NHShelf.exe →「始终」。");}
            },"book",outline:true),1);
            bool listed=OpenWith.Listed(appPath);
            var association=openTools.Put(ActionButton("",null,outline:true).Gap(left:6));
            void State()
            {
                association.Content=listed?"从候选移除":"添加到打开方式";
                association.ToolTip=listed?"只移除 CBZ 和 ZIP 的候选项，保留已选默认程序":"为 CBZ 和 ZIP 登记当前程序位置 · "+appPath;
            }
            State();
            association.Click+=(_,_)=>
            {
                try
                {
                    OpenWith.Set(appPath,!listed);
                    listed=OpenWith.Listed(appPath);State();
                    Note(listed?"已添加到 Windows 打开方式，默认程序保持不变":"已移除候选项，Windows 仍可能显示最近使用记录");
                }
                catch(Exception ex)when(ex is UserError or IOException or UnauthorizedAccessException or System.Security.SecurityException)
                {Note("未能更改打开方式。"+UserError.Explain(ex));}
            };
        }
        Setting(data, "书库与下载设置", "外观与图标、备份与恢复、文件名、下载间隔、托盘及启动选项。").Put(ActionButton("管理", () => LibraryPage(6), "gear", outline: true), 1);
        if (!IsPreview)
        {
            var import = Setting(data, "独立版阅读记录", "导入稍后阅读、书签和较新的阅读进度，保留已选和任务队列。CBZ 仍放在原处，账号密钥不会导入。")
                .Put(ActionButton(Desk.Books.ReaderState.NativeImported ? "再次导入" : "导入记录", null, "books", outline:true), 1);
            import.Click += async (_,_) =>
            {
                if (Desk.Busy || Desk.EditingFavorites || changing.Count!=0) { Note("请先等待收藏或下载任务结束"); return; }
                var source = Bookshelf.NativeImport.StandardFile;
                if (!File.Exists(source))
                {
                    var dialog = new OpenFileDialog {Title="选择独立版的 native-v1.sqlite", Filter="独立版书库|native-v1.sqlite|SQLite|*.sqlite" };
                    if (dialog.ShowDialog(this)!=true) return;
                    source = dialog.FileName;
                }
                import.IsEnabled=false;
                try
                {
                    var preview=await Task.Run(()=>Bookshelf.NativeImport.Preview(source,ct),ct);
                    if (ct.IsCancellationRequested) return;
                    string detail=$"找到 {preview.Records.Count} 条作品记录和 {preview.Marks.Count} 个书签。";
                    if (preview.Skipped>0) detail+=$" 跳过 {preview.Skipped} 份缺失或无效的 CBZ。";
                    if (preview.Records.Count+preview.Marks.Count==0){Note(detail);return;}
                    if(!Approve("合并独立版记录",detail+"\n\n已存在的进度保留较新的一份。原库保持只读，合并前会自动备份本机书库。","导入"))return;
                    var result=Desk.ImportNative(preview);
                    ClearViews();Start();Note(result);
                }
                catch(OperationCanceledException) when(ct.IsCancellationRequested){}
                catch(Exception ex){if(!ct.IsCancellationRequested)Note("导入未完成。"+UserError.Explain(ex));}
                finally{import.IsEnabled=true;}
            };
        }
        var folder = Setting(data, "CBZ 下载位置", IsPreview ? "示例 CBZ 仅保存到本机演示目录" : Pref.DownloadFolder);
        if (!IsPreview) folder.Put(ActionButton("选择文件夹", () =>
        {
            if (Desk.FolderInUse) { Note("请先暂停下载、补全或文件校验，再更改目录。"); return; }
            var picker = new OpenFolderDialog { Title = "选择 CBZ 下载目录", Multiselect = false };
            if (Directory.Exists(Pref.DownloadFolder)) picker.InitialDirectory = Pref.DownloadFolder;
            if (picker.ShowDialog(this) == true) { Pref.DownloadFolder = picker.FolderName; SavePreferences(); Snapshot(); Start(); }
        }, "folder", outline: true), 1);
        var cache = Setting(data, "图片缓存上限", "按最近使用时间清理图片。已下载的 CBZ 单独保存。");
        var limit = cache.Put(ActionButton(Pref.DiskMB + " MB", null, "down", outline: true), 1);
        limit.Click += (_, _) => Menu(limit, new[] { 128, 256, 512, 1024, 2048, 4096, 8192 }.Select(n => (n + " MB", (Action)(() =>
        {
            Pref.DiskMB = session.Pictures.DiskMB = n; SavePreferences(); _ = Task.Run(session.Pictures.Prune); Snapshot(); Start();
        }), n == Pref.DiskMB)));
        var clear = Setting(data, "清理缓存", "清除缓存的图片和接口响应，保留本机书签、阅读进度和已下载的文件。");
        var usage = Label("正在统计…", 12, Muted);
        var actions = clear.Put(Row(), 1); actions.Put(usage.Gap(right: 12));
        var clean = actions.Put(ActionButton("清理", null, "delete", outline: true));
        async Task Usage()
        {
            try { var bytes = await Task.Run(session.Pictures.Size); if (!ct.IsCancellationRequested) usage.Text = $"{bytes / 1048576d:F1} MB"; }
            catch (IOException) { usage.Text = "大小未知"; }
        }
        _ = Usage();
        clean.Click += async (_, _) =>
        {
            if (!Approve("清理缓存", "将清除本机缓存的图片和接口数据。离线时只能访问已下载的文件和本地记录。", "确认清理")) return;
            clean.IsEnabled = false;
            try
            {
                ClearViews(); Store.ClearCache(); await Task.Run(session.Pictures.Clear); await Usage();
                if (!ct.IsCancellationRequested) Note("缓存已清理");
            }
            catch (Exception ex) { Note(UserError.Explain(ex)); }
            finally { clean.IsEnabled = true; }
        };
        var history = Setting(data, "清除阅读与搜索历史", "会重置阅读进度，保留稍后阅读、已下载文件和官网收藏。");
        history.Put(ActionButton("清除记录", () =>
        {
            if (!Approve("清除历史", "将删除全部本地搜索记录与阅读进度，并关闭其他标签页。保留书签、已选和下载记录。此操作无法撤销。", "清除")) return;
            Store.ForgetHistory(); ClearViews(true);
            Pref.OpenTabs.Clear();
            current.Back.Clear(); current.Forward.Clear(); tabs.RemoveAll(tab => tab != current);
            SavePreferences(); Start(); Note("阅读与搜索历史已清除");
        }, outline: true), 1);
        var info = Section("使用帮助", "info");
        Setting(info, "常用快捷键", "Ctrl + K 搜索    ·    Ctrl + T 新建标签    ·    Ctrl + W 关闭标签    ·    鼠标中键后台打开\n← → 翻页    ·    M 切换模式    ·    R 切换方向    ·    G 跳页    ·    T 内页总览    ·    Ctrl + 滚轮缩放    ·    F11 专注\n点击画面中间或按 H 隐藏工具栏，再点一次恢复。双击画面中间进入或退出专注模式。");
        var location = Setting(info, "书库数据目录", Store.Root);
        location.Put(ActionButton("打开目录", () => Locate(Store.Root), "folder", outline: true), 1);
        if (!IsPreview)
        {
            var demo = Setting(info, "离线演示", "使用本机绘制的示例图书，单独体验阅读和收藏。");
            demo.Put(ActionButton("打开演示", () =>
            {
                try { Process.Start(new ProcessStartInfo(Environment.ProcessPath!) { ArgumentList = { "--demo" }, UseShellExecute = false }); }
                catch (Exception ex) { Note(UserError.Explain(ex)); }
            }, "book", outline: true), 1);
        }
    }
}
