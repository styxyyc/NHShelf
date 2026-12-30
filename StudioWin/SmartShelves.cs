using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Shelf.Library;

namespace Shelf;

public sealed partial class Main
{
    sealed record SmartShelf(string Id,string Name,SmartRule Rule);
    sealed record ShelfOptions(string Selected,SmartShelf[] Custom);
    static readonly SmartShelf[] builtins=[
        new("all","全部作品",new()),
        new("unread","未读",new("unread")),
        new("reading","在读",new("reading")),
        new("finished","已读",new("finished")),
        new("multi","多版本",new(MultiOnly:true))
    ];
    static readonly string[] states=["all","unread","reading","finished"];
    SmartShelf activeShelf=builtins[0];
    SmartShelf[] customShelves=[];
    void ShowShelfName(){
        ShelfLabel.Text=activeShelf.Id=="all"?"智能书架":activeShelf.Name;
        ToolTipService.SetToolTip(ShelfPicker,"智能书架 · "+activeShelf.Name);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(ShelfPicker,"智能书架 · "+activeShelf.Name);
    }
    void LoadSmartShelves(){
        var saved=store.Read<ShelfOptions>(Owner,"smart-shelves").FirstOrDefault();
        customShelves=saved?.Custom??[];
        activeShelf=builtins.Concat(customShelves).FirstOrDefault(s=>s.Id==saved?.Selected)??builtins[0];
        ShowShelfName();
    }
    bool SaveShelves(SmartShelf shelf,SmartShelf[] custom){
        try{store.Put(Owner,"smart-shelves","rules",new ShelfOptions(shelf.Id,custom));}
        catch(Exception){Tip("书架设置保存失败，请检查可用空间");return false;}
        customShelves=custom;
        activeShelf=shelf;
        ShowShelfName();
        return true;
    }
    void ChooseShelf(SmartShelf shelf,SmartShelf[] custom){
        if(!SaveShelves(shelf,custom))return;
        NextNavigation();
        ShowList();
    }

    HashSet<string> MatchingEditions(List<LibraryEntry[]> groups,string search){
        var items=new List<SmartItem>();
        foreach(var group in groups)
            foreach(var entry in group){
                if(search.Length>0 && !LocalLibrary.Matches(entry,search))continue;
                readingStates.TryGetValue(entry.LocalKey,out var progress);
                items.Add(new(entry.LocalKey,entry.Title,entry.Author,entry.Language,entry.Pages,
                    progress.Current,progress.Furthest,progress.Finished,group.Length>1));
            }
        return SmartRules.Filter(items.ToArray(),activeShelf.Rule).ToHashSet(StringComparer.Ordinal);
    }

    void OpenShelfMenu(object sender,object args){
        ShelfMenu.Items.Clear();
        void Add(SmartShelf shelf){
            var item=MenuCommand(shelf.Name,()=>ChooseShelf(shelf,customShelves));
            if(activeShelf.Id==shelf.Id)item.Icon=new FontIcon{Glyph="\uE73E"};
            ShelfMenu.Items.Add(item);
        }
        foreach(var preset in builtins)Add(preset);
        if(customShelves.Length>0)ShelfMenu.Items.Add(new MenuFlyoutSeparator());
        foreach(var shelf in customShelves)Add(shelf);
        ShelfMenu.Items.Add(new MenuFlyoutSeparator());
        ShelfMenu.Items.Add(MenuCommand("新建智能书架…",()=>EditShelf(null)));
        if(customShelves.Any(s=>s.Id==activeShelf.Id)){
            ShelfMenu.Items.Add(MenuCommand("编辑规则或重命名…",()=>EditShelf(activeShelf)));
            ShelfMenu.Items.Add(MenuCommand("删除此书架…",()=>DeleteShelf(activeShelf)));
        }
        ShelfMenu.Items.Add(new MenuFlyoutSeparator());
        ShelfMenu.Items.Add(MenuCommand("导入规则…",()=>ExchangeRules(true)));
        var export=MenuCommand("导出规则…",()=>ExchangeRules(false));
        export.IsEnabled=customShelves.Length>0;
        ShelfMenu.Items.Add(export);
    }
    async void EditShelf(SmartShelf existing){
        if(dialogOpen)return;
        var token=session.Token;
        var rule=existing?.Rule??activeShelf.Rule;
        var name=new TextBox{Header="书架名称",MaxLength=28,Text=existing?.Name??"",PlaceholderText="例如 长篇在读"};
        var queryBox=new TextBox{Header="标题或作者包含",MaxLength=120,Text=rule.Query,PlaceholderText="不限"};
        var state=new ComboBox{Header="阅读状态",ItemsSource=new[]{"不限","未读","在读","已读"},
            SelectedIndex=Array.IndexOf(states,rule.State),MinWidth=112};
        var language=new ComboBox{Header="语言",ItemsSource=Book.Names,SelectedIndex=Array.IndexOf(Book.Codes,rule.Language),MinWidth=118};
        var pages=new NumberBox{Header="最少页数",Minimum=0,Maximum=20000,Value=rule.MinPages,Width=110,
            SpinButtonPlacementMode=NumberBoxSpinButtonPlacementMode.Compact};
        var multi=new CheckBox{Content="仅多版本作品",IsChecked=rule.MultiOnly};
        var row=new TagPanel();
        row.Children.Add(state);row.Children.Add(language);row.Children.Add(pages);
        var body=new StackPanel{Spacing=10};
        body.Children.Add(name);body.Children.Add(queryBox);body.Children.Add(row);body.Children.Add(multi);
        body.Children.Add(new TextBlock{Text="同一版本须满足全部条件。没有语言资料的文件归入“未知”。",
            TextWrapping=TextWrapping.Wrap,Opacity=.74});
        var error=new TextBlock{TextWrapping=TextWrapping.Wrap,Visibility=Visibility.Collapsed};
        body.Children.Add(error);
        var dialog=new ContentDialog{Title=existing==null?"新建智能书架":"编辑智能书架",
            Content=new ScrollViewer{Content=body},XamlRoot=Root.XamlRoot,RequestedTheme=Root.RequestedTheme,
            PrimaryButtonText="保存",CloseButtonText="取消"};
        SmartShelf result=null;
        dialog.PrimaryButtonClick+=(_,e)=>{
            var label=name.Text.Trim();
            var issue=label.Length==0?"请输入书架名称":
                builtins.Concat(customShelves).Any(s=>s.Id!=existing?.Id && s.Name.Equals(label,StringComparison.OrdinalIgnoreCase))?
                "此名称已被使用":!double.IsInteger(pages.Value)?"最少页数请填写整数，0 表示不限":"";
            if(issue.Length>0){
                error.Text=issue;
                error.Visibility=Visibility.Visible;
                e.Cancel=true;
                return;
            }
            result=new(existing?.Id??Guid.NewGuid().ToString("N"),label,
                new(states[state.SelectedIndex],queryBox.Text.Trim(),Book.Codes[language.SelectedIndex],(int)pages.Value,multi.IsChecked==true));
        };
#if SHELF_CHECKS
        smartDialog=dialog;
#endif
        await Present(dialog);
        if(token.IsCancellationRequested || result==null)return;
        ChooseShelf(result,existing==null?[..customShelves,result]:
            customShelves.Select(s=>s.Id==existing.Id?result:s).ToArray());
    }
    async void DeleteShelf(SmartShelf shelf){
        if(dialogOpen)return;
        var token=session.Token;
        var dialog=new ContentDialog{Title="删除智能书架？",Content=$"仅删除“{shelf.Name}”的筛选规则。文件、版本组和阅读进度都会保留。",
            XamlRoot=Root.XamlRoot,RequestedTheme=Root.RequestedTheme,PrimaryButtonText="删除书架",CloseButtonText="取消",
            DefaultButton=ContentDialogButton.Close};
        bool yes=false;
        dialog.PrimaryButtonClick+=(_,_)=>yes=true;
#if SHELF_CHECKS
        smartDialog=dialog;
#endif
        await Present(dialog);
        if(yes && !token.IsCancellationRequested)ChooseShelf(builtins[0],customShelves.Where(s=>s.Id!=shelf.Id).ToArray());
    }
}
