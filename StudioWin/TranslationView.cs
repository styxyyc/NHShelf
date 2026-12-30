using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Automation;
using Shelf.Library;

namespace Shelf;

public sealed partial class Main
{
    static string LanguageName(EditionCandidate c)=>NativeShelf.Core.PublicationLanguage.Describe([c.Language]);

    void FindTranslations(object sender,RoutedEventArgs args)=>ReviewTranslations(manager.Jobs);

    async void ReviewTranslations(Job[] jobs){
        if(dialogOpen)return;
        var token=session.Token;
        try{
            var groups=library.Editions();
            var completed=jobs.Where(j=>j.State==Phase.Completed && j.Metadata!=null && j.File!=null)
                .Select(j=>(j.File,j.Metadata)).ToArray();
            var hits=await Task.Run(()=>EditionSuggestions.Find(groups,completed),token);
            if(token.IsCancellationRequested || page!="书库" || dialogOpen || readingView!=null)return;
            var body=new StackPanel{Spacing=12};
            body.Children.Add(new TextBlock{TextWrapping=TextWrapping.Wrap,Text=hits.Length==0?
                "未找到候选。仅检查当前账号书库中未分组、保留完整下载记录的作品。手动导入、语言不明或页数不同的版本可通过“选择”手动归组。":
                "原题、英文标题、简题、作者编号和页数一致，语言不同。请核对卷别和文件，确认归组后仍可分离。"});
            int selected=-1;
            var dialog=new ContentDialog{Title="查找翻译版本",Content=body,XamlRoot=Root.XamlRoot,RequestedTheme=Root.RequestedTheme,
                CloseButtonText=hits.Length==0?"关闭":"取消",PrimaryButtonText=hits.Length==0?"":"核对版本",IsPrimaryButtonEnabled=false};
            if(hits.Length>0){
                string Label(EditionSuggestion h)=>h.OriginalTitle+"  ·  "+h.Candidates[0].Entry.Author+"  ·  "+h.Candidates[0].Entry.Pages+" 页\n"+
                    string.Join("\n",h.Candidates.Select(c=>LanguageName(c)+"  ·  #"+c.Entry.SiteId+"  "+c.Entry.Title));
                var list=new ListView{ItemsSource=hits.Select(Label).ToList(),MaxHeight=320,
                    ItemTemplate=(DataTemplate)Root.Resources["BackupEntry"],SelectionMode=ListViewSelectionMode.Single};
                AutomationProperties.SetName(list,"翻译版本候选组");
                list.SelectionChanged+=(_,_)=>dialog.IsPrimaryButtonEnabled=list.SelectedIndex>=0;
                dialog.PrimaryButtonClick+=(_,_)=>selected=list.SelectedIndex;
                body.Children.Add(list);
            }
#if SHELF_CHECKS
            translationDialog=dialog;
#endif
            await Present(dialog);
            if(token.IsCancellationRequested || selected<0)return;
            var hit=hits[selected];
            ManageEditions(hit.Candidates.Select(c=>c.Entry).ToArray(),true,suggestion:hit);
        }catch(OperationCanceledException) when(token.IsCancellationRequested){}
        catch(Exception e){if(!token.IsCancellationRequested)Tip("查找翻译版本失败 · "+e.Message);}
    }
}
