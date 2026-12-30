using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Automation;
using Shelf.Library;

namespace Shelf;

public sealed partial class Main
{
    static Task<bool> ValidFiles(LibraryEntry[] entries)=>Task.Run(()=>entries.All(entry=>{
        using var archive=new Reading.Archive(entry.Path);
        return archive.Key==entry.LocalKey && archive.Count==entry.Pages;
    }));
    static bool StillSeparate(LocalLibrary source,LibraryEntry[] entries)=>
        source.Editions().Where(g=>g.Length==1).Select(g=>g[0]).ToHashSet().IsSupersetOf(entries);

    void EditionClick(object sender,RoutedEventArgs args){
        var book=(Book)((Button)sender).DataContext;
        if(selecting)Select(book,Down(Windows.System.VirtualKey.Shift),true);
        else ManageEditions(book.Versions,false,book.LocalKey);
    }
    void GroupSelected(object sender,RoutedEventArgs args){
        if(page!="书库" || selection.Count<2)return;
        ManageEditions(results.Where(selection.Contains).SelectMany(b=>b.Versions).ToArray(),true);
    }
    void UngroupEditions(Book book){
        library.Ungroup(book.LocalKey);
        RefreshLibrary();
        Tip("版本已分开，各自的阅读进度已保留");
    }
    async void ManageEditions(LibraryEntry[] entries,bool creating,string displayed=null,EditionSuggestion suggestion=null){
        if(dialogOpen || entries.Length<2)return;
        var source=library;
        var body=new StackPanel{Spacing=12};
        body.Children.Add(new TextBlock{
            Text=creating?$"将 {entries.Length} 个文件归为一组。请选择默认阅读版本，文件和进度各自保留。":
                "筛选时优先显示符合条件的版本，阅读其他版本不会更改默认设置。",
            TextWrapping=TextWrapping.Wrap});
        var visits=history.Where(b=>b.LocalKey!=null).ToDictionary(b=>b.LocalKey);
        string Label(LibraryEntry entry){
            var progress=visits.TryGetValue(entry.LocalKey,out var visit) && visit.LastPage>0?$"  ·  读至第 {visit.LastPage} 页":"";
            var language=suggestion==null?"":LanguageName(suggestion.Candidates.Single(c=>c.Entry==entry))+"  ·  ";
            return language+(!creating && entry==entries[0]?"默认  ·  ":"")+entry.Title+$"  ·  {entry.Pages} 页"+progress+"\n"+entry.Path;
        }
        var list=new ListView{
            ItemsSource=entries.Select(Label).ToList(),MaxHeight=310,
            ItemTemplate=(DataTemplate)Root.Resources["BackupEntry"],SelectionMode=ListViewSelectionMode.Single};
        list.SelectedIndex=Math.Max(0,Array.FindIndex(entries,v=>v.LocalKey==displayed));
        AutomationProperties.SetName(list,"选择阅读版本");
        body.Children.Add(list);
        var dialog=new ContentDialog{XamlRoot=Root.XamlRoot,RequestedTheme=Root.RequestedTheme,
            Title=creating?"归为多版本":"管理版本",Content=body,CloseButtonText="取消",
            PrimaryButtonText=creating?"确认归组":"阅读此版",SecondaryButtonText=creating?"":"设为默认"};
        if(suggestion!=null)dialog.PrimaryButtonClick+=async (_,e)=>{
            var pending=e.GetDeferral();
            try{
                if(!await ValidFiles(entries) || source!=library || !StillSeparate(source,entries))
                    throw new InvalidOperationException("文件或版本组已变化，请重新查找");
            }catch(Exception ex){
                e.Cancel=true;
                dialog.IsPrimaryButtonEnabled=false;
                ((TextBlock)body.Children[0]).Text="无法归组 · "+ex.Message;
            }finally{pending.Complete();}
        };
        bool split=false,detach=false;
        if(!creating){
            var actions=new TagPanel();
            var separate=SettingButton("分离此版");
            separate.Click+=(_,_)=>{if(list.SelectedIndex>=0){detach=true;dialog.Hide();}};
            actions.Children.Add(separate);
            var all=SettingButton("解除版本组");
            all.Click+=(_,_)=>{split=true;dialog.Hide();};
            actions.Children.Add(all);
            body.Children.Add(actions);
        }
        void Update(){
            dialog.IsPrimaryButtonEnabled=list.SelectedIndex>=0;
            dialog.IsSecondaryButtonEnabled=list.SelectedIndex>0;
        }
        list.SelectionChanged+=(_,_)=>Update();
        Update();
        dialogOpen=true;
        ContentDialogResult choice;
#if SHELF_CHECKS
        editionDialog=dialog;
#endif
        try{choice=await dialog.ShowAsync();}
        finally{dialogOpen=false;}
        if(source!=library)return;
        try{
            if(split)source.Ungroup(entries[0].LocalKey);
            else if(list.SelectedIndex<0)return;
            else{
                var chosen=entries[list.SelectedIndex];
                if(detach)source.Separate(chosen.LocalKey);
                else if(choice==ContentDialogResult.None)return;
                else if(!creating && choice==ContentDialogResult.Primary){await OpenArchive(chosen.Path);return;}
                else if(suggestion!=null && !StillSeparate(source,entries)){Tip("版本组已变化，请重新查找");return;}
                else source.GroupEditions(entries,chosen.LocalKey);
            }
            RefreshLibrary();
            Tip(split || detach?"已分开，文件和进度已保留":creating?"已归为多版本":"默认版本已更新");
        }catch(Exception e){if(source==library)Tip("无法更新版本组 · "+e.Message);}
    }
}
