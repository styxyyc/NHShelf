using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Shelf.Library;
namespace Shelf;

public sealed record DuplicateRow(string Label,string Paths);

public sealed partial class Main
{
    CancellationTokenSource duplicateCheck;
    async void CheckDuplicates(object sender,RoutedEventArgs args){
        if(dialogOpen || library==null || duplicateCheck!=null)return;
        using var stop=CancellationTokenSource.CreateLinkedTokenSource(session.Token);
        duplicateCheck=stop;
        var note=new TextBlock{Text="正在核对本书库中的文件大小…",TextWrapping=TextWrapping.Wrap};
        var progress=new ProgressBar{IsIndeterminate=true};
        var list=new ListView{MaxHeight=340,SelectionMode=ListViewSelectionMode.None,
            ItemTemplate=(DataTemplate)Root.Resources["DuplicatesEntry"],Visibility=Visibility.Collapsed};
        var body=new StackPanel{Spacing=12};
        body.Children.Add(note);
        body.Children.Add(progress);
        body.Children.Add(list);
        body.Children.Add(new TextBlock{Text="仅检查本次书库快照，不会删除文件或更改版本组。",TextWrapping=TextWrapping.Wrap,Opacity=.75});
        var dialog=new ContentDialog{Title="检查重复文件",Content=body,CloseButtonText="取消检查",
            RequestedTheme=Root.RequestedTheme,XamlRoot=Root.XamlRoot};
        dialog.Closing+=(_,_)=>stop.Cancel();
        var updates=new Progress<DuplicateProgress>(p=>{
            if(duplicateCheck!=stop || stop.IsCancellationRequested || progress.Visibility!=Visibility.Visible)return;
            note.Text=$"正在比对等长文件  ·  {p.Completed} / {p.Candidates}";
            progress.Maximum=Math.Max(1,p.Candidates);
            progress.IsIndeterminate=false;
            progress.Value=p.Completed;
        });
        dialogOpen=true;
#if SHELF_CHECKS
        duplicateDialog=dialog;
#endif
        try{
            var shown=dialog.ShowAsync();
            try{
                var source=library;
                var snapshot=await Track(Task.Run(()=>source.Search(),stop.Token));
                var report=await DuplicateScanner.ScanAsync(snapshot,stop.Token,updates);
                stop.Token.ThrowIfCancellationRequested();
                var rows=report.Groups.Select((g,i)=>new DuplicateRow(
                    $"第 {i+1} 组  ·  {g.Entries.Count} 份  ·  每份 {g.Length:N0} 字节",
                    string.Join("\n\n",g.Entries.Select(b=>b.Title+"\n"+b.Path))))
                    .Concat(report.Issues.Select(e=>new DuplicateRow("未能检查 · "+e.Message,e.Path))).ToList();
                note.Text=$"共 {report.UniquePaths} 个路径，已比对 {report.HashedFiles} 个文件。"+
                    (report.Groups.Count==0?"未发现完全相同的文件。":$"发现 {report.Groups.Count} 组完全相同的文件。")+
                    (report.Issues.Count==0?"":$"另有 {report.Issues.Count} 项未能检查。");
                list.ItemsSource=rows;
                if(rows.Count>0)list.Visibility=Visibility.Visible;
            }catch(OperationCanceledException) when(stop.IsCancellationRequested){}
            catch(Exception){note.Text="检查未完成，请检查文件访问权限后重试。";}
            progress.Visibility=Visibility.Collapsed;
            if(!stop.IsCancellationRequested)dialog.CloseButtonText="关闭";
            await shown;
        }finally{
            duplicateCheck=null;
            dialogOpen=false;
        }
    }
}
