using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Shelf.Upgrade;

namespace Shelf;

public sealed partial class Main
{
    async Task ImportLegacy(CancellationToken token){
        string source=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"NHShelf","shelf4.sqlite");
#if SHELF_CHECKS
        if(ProbeMode)source=Path.Combine(checkRoot,"legacy","shelf4.sqlite");
#endif
        var result=await UpgradeDialog.ShowAsync(Root,source,DataRoot,Owner,token);
        if(result==null || token.IsCancellationRequested)return;
        ReloadImportedShelf();
        var summary=$"新增历史 {result.History}，书库 {result.Files}，收藏 {result.Favorites}，关注 {result.Artists}";
        if(result.Warnings.Length==0){Tip(summary);return;}
        var body=new StackPanel{Spacing=12};
        body.Children.Add(new TextBlock{Text=summary,TextWrapping=Microsoft.UI.Xaml.TextWrapping.Wrap});
        body.Children.Add(new ListView{ItemsSource=result.Warnings,ItemTemplate=(DataTemplate)Root.Resources["BackupEntry"],
            MaxHeight=300,SelectionMode=ListViewSelectionMode.None});
        await new ContentDialog{XamlRoot=Root.XamlRoot,RequestedTheme=Root.RequestedTheme,Title="导入完成",Content=body,CloseButtonText="完成"}.ShowAsync();
    }
    void ReloadImportedShelf(){
        foreach(var tag in store.Read<NativeShelf.Core.Tag>(Owner,"artist"))authors[tag.Id]=tag;
        if(Owner>0)foreach(var saved in store.Read<SavedBook>(Owner,"favorite"))
            SetFavorite(online.Restore(saved),true);
        history.Clear();
        RestoreHistory();
        foreach(var book in history)NotifyProgress(book);
        RefreshLibrary();
    }
}
