using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Automation;
using Shelf.Library;

namespace Shelf;

public sealed partial class Main
{
    async void BrowseSeries(object sender,RoutedEventArgs args){
        if(dialogOpen)return;
        using var scan=CancellationTokenSource.CreateLinkedTokenSource(session.Token);
        var token=scan.Token;
        var snapshot=library.Editions();
        var body=new StackPanel{Spacing=10};
        var summary=new TextBlock{Text="正在核对本地卷号和作者…",TextWrapping=TextWrapping.Wrap};
        body.Children.Add(summary);
        var dialog=new ContentDialog{Title="系列整理",XamlRoot=Root.XamlRoot,RequestedTheme=Root.RequestedTheme,
            CloseButtonText="取消",Content=body,IsPrimaryButtonEnabled=false};
        dialog.Closing+=(_,_)=>scan.Cancel();
        var owner=session.Token;
        LibraryEntry[] chosen=null;
#if SHELF_CHECKS
        seriesDialog=dialog;
#endif
        var show=Present(dialog);
        try{
            var report=await SeriesReview.ScanAsync(snapshot,token);
            if(token.IsCancellationRequested)return;
            var currentGroups=library.Editions();
            if(currentGroups.Count!=snapshot.Count || !currentGroups.Zip(snapshot).All(p=>p.First.SequenceEqual(p.Second))){summary.Text="书库已变化，请重新整理。";return;}
            dialog.CloseButtonText="关闭";
            var rows=new List<(string Label,LibraryEntry[] Entries)>();
            void Add(string heading,LibraryEntry[] group){
                var entry=group[0];
                int lang=Array.IndexOf(Book.Codes,entry.Language);
                string version=group.Length>1?$"  ·  {group.Length} 个版本":"";
                rows.Add(($"{heading}\n{entry.Title}  ·  {Book.Names[lang<0?Book.Names.Length-1:lang]}  ·  {entry.Pages} 页{version}",group));
            }
            foreach(var series in report.Series){
                var gap=series.Missing.Length==0?"":"  ·  未识别到第 "+string.Join("、",series.Missing.Take(8))+(series.Missing.Length>8?"…":"")+" 卷";
                var heading=series.Name+"  ·  "+series.Author;
                foreach(var volume in series.Volumes)
                    foreach(var group in volume.Editions){
                        Add(heading+"  ·  第 "+volume.Number+" 卷"+gap,group);
                        gap="";
                        heading=series.Name;
                    }
            }
            foreach(var extra in report.Specials)Add("特别篇与合集  ·  "+extra[0].Author,extra);
            summary.Text=$"{report.Series.Length} 个系列  ·  {report.Unresolved} 组未归类  ·  {report.Issues.Length} 个文件异常\n"+
                (report.Series.Length==0?"仅识别同名、同作者且至少有两个明确卷号的系列。":"仅按本地可识别卷号排列，空档不代表文件缺失。");
            if(rows.Count==0)return;
            var list=new ListView{MinHeight=140,MaxHeight=340,ItemsSource=rows.Select(r=>r.Label).ToList(),
                ItemTemplate=(DataTemplate)Root.Resources["BackupEntry"],SelectionMode=ListViewSelectionMode.Single};
            AutomationProperties.SetName(list,"本地卷册");
            body.Children.Add(list);
            dialog.PrimaryButtonText="阅读";
            list.SelectionChanged+=(_,_)=>{
                dialog.IsPrimaryButtonEnabled=list.SelectedIndex>=0;
                dialog.PrimaryButtonText=list.SelectedIndex>=0 && rows[list.SelectedIndex].Entries.Length>1?"选择版本":"阅读";
            };
            dialog.PrimaryButtonClick+=(_,_)=>chosen=rows[list.SelectedIndex].Entries;
        }catch(OperationCanceledException) when(token.IsCancellationRequested){}
        catch(Exception e){summary.Text="无法整理系列 · "+e.Message;}
        finally{await show;}
        if(owner.IsCancellationRequested || chosen==null)return;
        await OpenVolume(chosen);
    }
    async Task OpenVolume(LibraryEntry[] chosen){
        if(!library.Editions().Any(g=>g.SequenceEqual(chosen))){Tip("版本已变化，请重新整理");return;}
        if(chosen.Length>1)ManageEditions(chosen,false);
        else await OpenArchive(chosen[0].Path);
    }
}
