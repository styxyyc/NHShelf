using Microsoft.UI.Xaml.Controls;
namespace Shelf;
public sealed partial class Main
{
    async void EditDownloads(){
        var opt=manager.Settings;
        var panel=new StackPanel{Spacing=8};
        var folder=new TextBox{Header="下载目录",Text=opt.Folder};
        panel.Children.Add(folder);
        NumberBox CountBox(string name,int value){
            var box=new NumberBox{Header=name,Minimum=1,Maximum=4,Value=value,SpinButtonPlacementMode=NumberBoxSpinButtonPlacementMode.Inline};
            panel.Children.Add(box);return box;
        }
        CheckBox Toggle(string name,bool value){
            var box=new CheckBox{Content=name,IsChecked=value};panel.Children.Add(box);return box;
        }
        var tasks=CountBox("同时下载作品数",opt.Tasks);
        var images=CountBox("每本并发图片数",opt.Images);
        var auto=Toggle("加入队列后自动下载",opt.Auto);
        var artist=Toggle("按 [作者] 标题 [NH-编号] 命名",opt.ByArtist);
        var both=Toggle("同名文件保留两份（默认校验后复用）",opt.KeepBoth);
        var pack=Toggle("已授权时使用官网整包 CBZ",opt.Package);
        pack.IsEnabled=online.ApiClient.Authorized;
        if(!pack.IsEnabled)pack.Content="官网整包 CBZ（需连接账号）";
        var metadata=Toggle("逐页打包时写入 metadata.json",opt.Metadata);
        var retry=Toggle("逐页网络失败时再试一次",opt.Retry);
        panel.Children.Add(new TextBlock{Text="逐页下载自动断点恢复。更改在下次启动任务时生效。",TextWrapping=Microsoft.UI.Xaml.TextWrapping.Wrap});
        var dialog=new ContentDialog{XamlRoot=Root.XamlRoot,Title="下载设置",Content=new ScrollViewer{Content=panel},
            PrimaryButtonText="保存",CloseButtonText="取消"};
        if(dialogOpen)return;
        dialogOpen=true;
        try{if(await dialog.ShowAsync()!=ContentDialogResult.Primary)return;}
        finally{dialogOpen=false;}
        try{
            if(!Path.IsPathFullyQualified(folder.Text)||double.IsNaN(tasks.Value)||double.IsNaN(images.Value)){
                Tip("请填写完整路径和并发数");return;
            }
            manager.Configure(new(Path.GetFullPath(folder.Text),(int)tasks.Value,(int)images.Value,artist.IsChecked==true,
                both.IsChecked==true,pack.IsChecked==true,metadata.IsChecked==true,retry.IsChecked==true,auto.IsChecked==true));
        }catch(Exception e){Tip(e.Message);}
    }
}
