using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
namespace Shelf;

public sealed partial class Main
{
    AutoSuggestBox settingsSearch;
    readonly List<SettingMatch> settingsIndex=[];
    sealed record SettingMatch(string Group,string Title,string Words,FrameworkElement Row){
        public override string ToString()=>Group+"  ›  "+Title;
    }
    static string Synonyms(string title)=>title switch{
        "保存作品信息"=>"元数据 JSON metadata 作者 标签",
        "文件命名方式"=>"作者 文件名 命名 编号",
        "阅读模式" or "从右向左翻页"=>"方向 翻页 左右",
        "封面缓存空间上限" or "清理封面缓存"=>"磁盘 清理 空间 占用",
        "提前加载阅读页面" or "浏览性能"=>"缓存 流畅 卡顿 性能 预读 预加载",
        "设备同步"=>"手机 平板 局域网 配对",
        "加密备份" or "恢复到本机" or "从旧版本导入"=>"迁移 换电脑 还原 旧版",
        _=>title.Contains("下载")?"下载慢 网络 速度 并发":""
    };
    void BuildSettingsIndex(){
        settingsSearch=new AutoSuggestBox{PlaceholderText="搜索设置，例如「翻页」「下载慢」「清理」",QueryIcon=new SymbolIcon(Symbol.Find),
            Margin=new(0,0,0,12),HorizontalAlignment=HorizontalAlignment.Stretch};
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(settingsSearch,"搜索设置");
        PreferencesPane.Children.Add(settingsSearch);
        settingsSearch.TextChanged+=(box,e)=>{
            if(e.Reason!=AutoSuggestionBoxTextChangeReason.UserInput)return;
            box.ItemsSource=FindSettings(box.Text).Take(10).ToArray();
        };
        settingsSearch.QuerySubmitted+=(box,e)=>{
            var match=e.ChosenSuggestion as SettingMatch??FindSettings(e.QueryText).FirstOrDefault();
            if(match==null){Tip("未找到对应设置，请换一个关键词");return;}
            box.Text="";
            RevealSetting(match);
        };
    }
    IEnumerable<SettingMatch> FindSettings(string input){
        var words=(input??"").Trim().Split(' ',StringSplitOptions.RemoveEmptyEntries);
        if(words.Length==0)return [];
        return settingsIndex.Where(item=>words.All(w=>item.Words.Contains(w,StringComparison.CurrentCultureIgnoreCase)))
            .OrderByDescending(item=>item.Title.Contains(input.Trim(),StringComparison.CurrentCultureIgnoreCase));
    }
    void RevealSetting(SettingMatch match){
        if(!settingSections.TryGetValue(match.Group,out var group))return;
        if(match.Group=="封面缓存" && match.Row.Visibility==Visibility.Collapsed){
            Tip("选择自定义浏览性能后，可调整具体容量");
            OpenSettingsGroup(match.Group);
            return;
        }
        group.IsExpanded=true;
        Frame(()=>Frame(()=>{
            var row=match.Row;
            if(!row.IsLoaded || row.Visibility!=Visibility.Visible){
                group.StartBringIntoView();
                Tip("此选项取决于当前模式，请先检查本组设置");
                return;
            }
            row.StartBringIntoView(new BringIntoViewOptions{VerticalAlignmentRatio=.35,AnimationDesired=MotionEnabled});
            if(row is Grid g && g.Children.LastOrDefault() is Control control)control.Focus(FocusState.Keyboard);
            if(MotionEnabled)Appear(row,.48f,350);
        }));
    }
    void ResetGroup(string name,Func<Preferences,Preferences> reset,string scope){
        var button=SettingButton("恢复默认值");
        button.HorizontalAlignment=HorizontalAlignment.Right;
        button.Click+=async (_,_)=>{
            var dialog=new ContentDialog{XamlRoot=Root.XamlRoot,Title="恢复「"+name+"」默认值？",Content=scope,
                PrimaryButtonText="恢复默认值",CloseButtonText="取消",DefaultButton=ContentDialogButton.Close};
            dialog.PrimaryButtonClick+=(_,_)=>ApplySetting(()=>{
                SavePreference(reset(desktopPrefs));
                ShowPreferences();
                OpenSettingsGroup(name);
            });
            await Present(dialog);
        };
        settingBody.Children.Add(button);
    }
    void BrowseOptions(){
        Section("发现与探索","语言在下次进入账户时应用。新搜索和新榜单使用这里的默认排序，已打开的页面保留当前选择。");
        Choice("默认作品语言",Book.Names,desktopPrefs.LanguageIndex,i=>SavePreference(desktopPrefs with{LanguageIndex=i}));
        Choice("默认搜索排序",searchOrders,desktopPrefs.SearchOrder,i=>SavePreference(desktopPrefs with{SearchOrder=i}));
        Choice("默认排行榜周期",periods,desktopPrefs.ChartPeriod,i=>SavePreference(desktopPrefs with{ChartPeriod=i}));
        SwitchSetting("显示今日热门",desktopPrefs.ShowHot,v=>SavePreference(desktopPrefs with{ShowHot=v}),"隐藏后仍可以从发现页进入排行榜。");
        SwitchSetting("自动加载下一页",desktopPrefs.AutoPage,v=>SavePreference(desktopPrefs with{AutoPage=v}),"关闭后可在列表底部手动加载。");
        SwitchSetting("悬停预览",desktopPrefs.Hover,v=>SavePreference(desktopPrefs with{Hover=v}),"鼠标停在发现页封面上时，预览连续内页。");
        ResetGroup("发现与探索",p=>p with{LanguageIndex=0,SearchOrder=0,ChartPeriod=0,ShowHot=true,AutoPage=true,Hover=true},
            "恢复全部语言、最新排序、日榜、今日热门、自动续页与悬停预览。不改变已打开的搜索结果。");
    }
    void HelpSettings(){
        Section("快捷键与帮助");
        foreach(var line in new[]{"Alt + ←   返回上一级　　Ctrl + F   搜索　　F5   刷新",
            "多选时按住鼠标左键滑过封面。Ctrl 点选，Shift 连选，Esc 退出。",
            "探索用 ← → 切换作品。阅读时，G 跳页，T 查看总览，F11 切换全屏。",
            "Ctrl + 滚轮缩放，0 恢复适应，H 显示工具栏，M 切换阅读模式。"}){
            var note=new TextBlock{Text=line,TextWrapping=TextWrapping.Wrap,Margin=new(12,6,12,6)};
            settingBody.Children.Add(note);
            settingsIndex.Add(new("快捷键与帮助",line,"快捷键 鼠标 操作 "+line,note));
        }
#if ISOLATED_PREVIEW
        const string channel="隔离体验版";
#else
        const string channel="正式版";
#endif
        var about=new HyperlinkButton{Content="版本记录与更新",NavigateUri=new Uri("https://github.com/styxyyc/NHShelf/releases")};
        PreferenceRow("NHShelf "+typeof(Main).Assembly.GetName().Version.ToString(3),about,channel);
    }
}
