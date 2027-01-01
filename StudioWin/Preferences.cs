using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Shelf.Reading;
namespace Shelf;

public sealed partial class Main
{
    record Preferences(ElementTheme Theme=ElementTheme.Default,int Cover=146,int Memory=48,int Disk=256,Position Reader=null,int LibraryOrder=0,int SavedOrder=0,
        int LanguageIndex=0,int SearchOrder=0,int ChartPeriod=0,bool ShowHot=true,bool AutoPage=true,bool Hover=true,bool ReduceMotion=false,int CacheMode=-1,bool AutoMatch=true){
        internal int Policy=>CacheMode<0?(Memory==48 && Disk==256?0:3):CacheMode;
        internal int MemoryLimit=>Policy switch{1=>32,2=>96,3=>Memory,_=>48};
        internal int DiskLimit=>Policy switch{1=>64,2=>512,3=>Disk,_=>256};
    }
    bool MotionEnabled=>preferences.AnimationsEnabled && !desktopPrefs.ReduceMotion;
    Preferences desktopPrefs=new();
    TextBlock downloadHeading;
    readonly Dictionary<string,Expander> settingSections=[];
    readonly Dictionary<string,bool> expandedSettings=[];
    StackPanel settingBody;
    void OpenSettingsGroup(string name){
        if(!settingSections.TryGetValue(name,out var section))return;
        section.IsExpanded=true;
        Frame(()=>section.StartBringIntoView(new BringIntoViewOptions{VerticalAlignmentRatio=0}));
    }

    void SavePreference(Preferences value){
        try{store?.Put(Owner,"preferences","desktop",value);}
        catch(IOException){Tip("设置仅本次生效，请检查磁盘和数据库占用");}
        var old=desktopPrefs;
        desktopPrefs=value;
        Root.RequestedTheme=value.Theme;
        size=value.Cover;
        if(old.MemoryLimit!=value.MemoryLimit)cache.Trim(PixelBudget,targets.ContainsKey);
        if(old.DiskLimit!=value.DiskLimit)online.Thumbnails?.Resize(value.DiskLimit);
    }
    TextBlock Section(string text,string hint=null){
        var label=new TextBlock{Text=text,FontSize=17,FontWeight=Microsoft.UI.Text.FontWeights.SemiBold,Margin=new(0,16,0,6)};
        if(page=="设置"){
            settingBody=new StackPanel{Spacing=4};
            label.Margin=new(0,6,0,6);
            var section=new Expander{Header=label,Content=settingBody,HorizontalAlignment=HorizontalAlignment.Stretch,
                HorizontalContentAlignment=HorizontalAlignment.Stretch,Padding=new(4),Margin=new(0,2,0,2),
                IsExpanded=expandedSettings.GetValueOrDefault(text,text is "账户与身份" or "外观")};
            section.Expanding+=(_,_)=>expandedSettings[text]=true;
            section.Collapsed+=(_,_)=>expandedSettings[text]=false;
            settingSections[text]=section;
            PreferencesPane.Children.Add(section);
        }else PreferencesPane.Children.Add(label);
        if(hint!=null)(settingBody??PreferencesPane).Children.Add(new TextBlock{Text=hint,Opacity=.75,TextWrapping=TextWrapping.Wrap,Margin=new(0,0,0,6)});
        return label;
    }
    TextBlock PreferenceRow(string title,FrameworkElement editor,string hint=null){
        var row=new Grid{Style=(Style)PreferencesPane.Resources["PreferenceRow"],ColumnSpacing=14};
        row.ColumnDefinitions.Add(new());
        row.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        var labels=new StackPanel{VerticalAlignment=VerticalAlignment.Center,Spacing=2};
        labels.Children.Add(new TextBlock{Text=title,TextWrapping=TextWrapping.Wrap});
        var note=new TextBlock{Text=hint??"",Opacity=.72,FontSize=12,TextWrapping=TextWrapping.Wrap};
        if(hint!=null)labels.Children.Add(note);
        row.Children.Add(labels);
        editor.VerticalAlignment=VerticalAlignment.Center;
        AutomationProperties.SetName(editor,editor is Button button?button.Content.ToString():title);
        Grid.SetColumn(editor,1);
        row.Children.Add(editor);
        row.RowDefinitions.Add(new(){Height=GridLength.Auto});
        row.RowDefinitions.Add(new(){Height=GridLength.Auto});
        row.SizeChanged+=(_,e)=>{
            bool compact=e.NewSize.Width<420 && editor is not ToggleSwitch;
            Grid.SetColumnSpan(labels,compact?2:1);
            Grid.SetRow(editor,compact?1:0);
            Grid.SetColumn(editor,compact?0:1);
            Grid.SetColumnSpan(editor,compact?2:1);
            row.RowSpacing=compact?8:0;
        };
        (settingBody??PreferencesPane).Children.Add(row);
        if(page=="设置" && settingSections.Count>0){
            var section=settingSections.Keys.Last();
            settingsIndex.Add(new(section,title,$"{section} {title} {hint} {Synonyms(title)}",row));
        }
        return note;
    }
    Button SettingButton(string label){
        var button=new Button{Content=label};
        button.Loaded+=PressReady;
        return button;
    }
    void ApplySetting(Action change){
        try{change();}
        catch(Exception e){Tip("设置保存失败 · "+e.Message);ShowPreferences();}
    }
    void Choice(string title,string[] items,int index,Action<int> change){
        var box=new ComboBox{ItemsSource=items,SelectedIndex=index,MinWidth=138};
        box.SelectionChanged+=(_,_)=>{
            if(box.SelectedIndex>=0 && box.IsLoaded)ApplySetting(()=>change(box.SelectedIndex));
        };
        PreferenceRow(title,box);
    }
    ToggleSwitch SwitchSetting(string title,bool on,Action<bool> change,string hint=null){
        var toggle=new ToggleSwitch{IsOn=on,OnContent="开",OffContent="关",MinWidth=92};
        toggle.Toggled+=(_,_)=>ApplySetting(()=>change(toggle.IsOn));
        PreferenceRow(title,toggle,hint);
        return toggle;
    }
    void SizeSettings(){
        bool split=page=="设置" && Scroll.ActualWidth>=1120;
        SettingsJump.Visibility=split?Visibility.Visible:Visibility.Collapsed;
        ContentHost.MaxWidth=split?1280:960;
    }
    void ShowPreferences(){
        deviceClock.Stop();
        showPeers=null;
        bool show=page is "设置" or "设备管理";
        ContentHost.Visibility=show?Visibility.Visible:Visibility.Collapsed;
        ShelfContent.Visibility=show?Visibility.Collapsed:Visibility.Visible;
        ViewButton.Visibility=RefreshButton.Visibility=show || page is "下载" or "探索"?Visibility.Collapsed:Visibility.Visible;
        settingsSearch=null;
        settingsIndex.Clear();
        settingBody=null;
        settingSections.Clear();
        PreferencesPane.Children.Clear();
        SettingsJump.Children.Clear();
        SizeSettings();
        downloadHeading=null;
        if(!show)return;
        Heading.Text="设置";
        ChooseBooks.Visibility=Language.Visibility=Visibility.Collapsed;
        if(page=="设备管理"){DevicePage();return;}
        BuildSettingsIndex();
        Section("账户与身份");
        var manage=SettingButton(account==null?"登录账户":"管理账户");
        manage.Click+=async (_,_)=>await Accounts();
        PreferenceRow(account?.Username??"访客",manage,"更改自动保存到当前身份");
        var webLink=new HyperlinkButton{Content="云端备份与同步（WebDAV）",Padding=new(0,4,0,4)};
        settingBody.Children.Add(webLink);
        Section("外观","主题立即生效。封面尺寸用于浏览列表。");
        Choice("应用主题",["跟随系统","浅色","深色"],(int)desktopPrefs.Theme,i=>SavePreference(desktopPrefs with{Theme=(ElementTheme)i}));
        int[] sizes=[126,146,158,204];
        Choice("封面尺寸",["紧凑","默认","标准","大封面"],Array.IndexOf(sizes,size),i=>SavePreference(desktopPrefs with{Cover=sizes[i]}));
        SwitchSetting("减少动态效果",desktopPrefs.ReduceMotion,v=>SavePreference(desktopPrefs with{ReduceMotion=v}),"简化封面和导航转场。系统关闭动画时始终生效。");
        ResetGroup("外观",p=>p with{Theme=ElementTheme.Default,Cover=146,ReduceMotion=false},"恢复跟随系统、默认封面大小与系统动画偏好。");
        BrowseOptions();
        Section("阅读默认值","下次打开时生效。单独设置过的作品可在阅读器中恢复跟随。连续模式下左右翻页方向不影响垂直滚动。");
        Position Defaults()=>desktopPrefs.Reader??new();
        void Read(Position value)=>SavePreference(desktopPrefs with{Reader=value});
        Choice("阅读模式",["单页","双页","连续"],Defaults().Mode,i=>Read(Defaults() with{Mode=i}));
        Choice("页面适应",["适合窗口","适合宽度"],Defaults().Wide?1:0,i=>Read(Defaults() with{Wide=i==1}));
        SwitchSetting("从右向左翻页",Defaults().RTL,v=>Read(Defaults() with{RTL=v}));
        Choice("提前加载阅读页面",["不预读","1 页","2 页","3 页"],Defaults().Ahead,i=>Read(Defaults() with{Ahead=i}));
        ResetGroup("阅读默认值",p=>p with{Reader=null},"恢复单页、适合窗口、从左向右、提前加载两页。保留作品进度和独立设置。");
        if(manager!=null)DownloadSettings();
        Section("封面缓存","自动管理会根据滚动速度调整预加载。节省资源会缩小预加载范围和缓存。阅读页面与下载文件单独管理。");
        var capacityRows=new List<UIElement>();
        void ShowCapacity(){
            foreach(var row in capacityRows)row.Visibility=desktopPrefs.Policy==3?Visibility.Visible:Visibility.Collapsed;
        }
        Choice("浏览性能",["自动管理","节省资源","优先流畅","自定义"],desktopPrefs.Policy,i=>{
            SavePreference(desktopPrefs with{CacheMode=i});
            ShowCapacity();
        });
        int[] mem=[32,48,96,192],disk=[64,128,256,512,1024];
        Choice("封面内存占用上限",mem.Select(n=>n+" MiB").ToArray(),Array.IndexOf(mem,desktopPrefs.Memory),
            i=>SavePreference(desktopPrefs with{Memory=mem[i]}));
        capacityRows.Add(settingBody.Children.Last());
        if(online.Thumbnails is ThumbnailCache cache){
            Choice("封面缓存空间上限",disk.Select(n=>n+" MiB").ToArray(),Array.IndexOf(disk,desktopPrefs.Disk),
                i=>SavePreference(desktopPrefs with{Disk=disk[i]}));
            capacityRows.Add(settingBody.Children.Last());
            var clear=SettingButton("立即清理");
            var token=session.Token;
            TextBlock usage=null;
            clear.Click+=async (_,_)=>{
                clear.IsEnabled=false;
                try{
                    await cache.ClearAsync(token);
                    if(!token.IsCancellationRequested){Tip("已清理封面缓存");await RefreshUsage();}
                }catch(Exception e){if(!token.IsCancellationRequested)Tip(e.Message);}
                finally{clear.IsEnabled=true;}
            };
            usage=PreferenceRow("清理封面缓存",clear,"正在统计…");
            async Task RefreshUsage(){
                try{
                    var bytes=await cache.MeasureAsync(token);
                    if(!token.IsCancellationRequested)usage.Text=$"当前账户占用 {bytes/1048576d:N1} MiB。仅清理封面，保留漫画、任务和阅读记录。";
                }catch(Exception){usage.Text="暂时无法统计。仅清理封面。";}
            }
            _=RefreshUsage();

        }
        ShowCapacity();
        ResetGroup("封面缓存",p=>p with{Memory=48,Disk=256,CacheMode=0},"恢复默认封面容量。超出限制的旧封面会逐步清理，不影响漫画文件。");
        Section("旧版导入");
        var upgrade=SettingButton("预览导入");
        upgrade.IsEnabled=store!=null && library!=null;
        upgrade.Click+=(_,_)=>RunShelfAction(ShelfAction.Upgrade);
        PreferenceRow("从旧版本导入",upgrade,"6.0 原有书架按身份保留。导入 5.8 请先退出旧版，核对目标并勾选文件。只补缺，原库只读。");
        Section("备份与同步","备份用于恢复数据。书架同步需手动预览并确认。");
        var webButton=BackupRows();
        webLink.Click+=(_,_)=>{
            OpenSettingsGroup("备份与同步");
            Frame(()=>webButton.StartBringIntoView(new BringIntoViewOptions{VerticalAlignmentRatio=.3}));
        };
        Section("局域网与设备");
        DeviceSettings();
        HelpSettings();
        SettingsJump.Children.Add(new TextBlock{Text="设置分类",Opacity=.72,Margin=new(12,8,0,10)});
        foreach(var name in settingSections.Keys){
            var jump=new Button{Content=name,HorizontalAlignment=HorizontalAlignment.Stretch,
                HorizontalContentAlignment=HorizontalAlignment.Left,Padding=new(12,9,12,9),BorderThickness=new(0)};
            jump.Click+=(_,_)=>OpenSettingsGroup(name);
            SettingsJump.Children.Add(jump);
        }
    }
}
