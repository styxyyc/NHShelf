using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Windows.Storage.Pickers;
using Shelf.Backup;

namespace Shelf;

public sealed partial class Main
{
    AccountBackup backup;
    Task membershipLoad=Task.CompletedTask;
    Button BackupRows(){
        var web=SettingButton("手动连接");
        web.IsEnabled=Owner>0;
        web.Click+=(_,_)=>RunShelfAction(ShelfAction.WebDav);
        var sync=SettingButton("手动同步");
        sync.IsEnabled=Owner>0;
        sync.Click+=(_,_)=>RunShelfAction(ShelfAction.WebSync);
        var export=SettingButton("导出备份");
        var restore=SettingButton("选择备份");
        export.IsEnabled=restore.IsEnabled=Owner>0;
        export.Click+=(_,_)=>RunShelfAction(ShelfAction.Export);
        restore.Click+=(_,_)=>RunShelfAction(ShelfAction.Restore);
        PreferenceRow("加密备份",export,Owner==0?"登录账户后可备份在线作品的本机收藏和阅读进度":"仅包含当前账号在线作品的本机收藏和阅读进度，不含凭据、漫画文件和下载任务");
        PreferenceRow("恢复到本机",restore,"仅合并同一账号的数据，不写入网站。缺少作品资料的旧备份只能恢复本机已知作品。");
        PreferenceRow("WebDAV 加密备份",web,Owner==0?"登录账户后可使用":"手动新建或恢复备份。不保存连接信息，不自动同步。");
        PreferenceRow("WebDAV 书架同步",sync,"仅同步当前账号在线作品的本机收藏和进度。先预览，再新建加密快照。不传播删除，不修改网站。");
        return web;
    }
    ContentDialog BackupDialog(string title,object body,string action)=>new(){
        XamlRoot=Root.XamlRoot,RequestedTheme=Root.RequestedTheme,Title=title,Content=body,
        PrimaryButtonText=action,CloseButtonText="取消",DefaultButton=ContentDialogButton.Close
    };
    ContentDialog ReviewBackup(RestorePreview plan){
        var items=plan.Items;
        var body=new StackPanel{Spacing=10};
        body.Children.Add(new TextBlock{Text=$"将合并 {items.Length} 条，跳过 {plan.Skipped} 条。仅修改当前账号的本机书架，后续同步仍以网站收藏为准。",TextWrapping=TextWrapping.Wrap});
        if(items.Length>0)body.Children.Add(new ListView{
            ItemTemplate=(DataTemplate)Root.Resources["BackupEntry"],MaxHeight=280,SelectionMode=ListViewSelectionMode.None,
            ItemsSource=items.Select(i=>(i.Kind=="history"?$"阅读 · 第 {i.Page} 页，最远 {i.Furthest} 页":"收藏")+$"\n#{i.Id}  {i.Title}").ToList()
        });
        else body.Children.Add(new TextBlock{Text="没有需要合并的记录。旧备份若缺少作品资料，只能恢复本机已知作品。",TextWrapping=TextWrapping.Wrap});
        var dialog=BackupDialog("确认恢复到本机",body,"合并到本机");
        dialog.IsPrimaryButtonEnabled=items.Length>0;
        return dialog;
    }
    enum ShelfAction { Export, Restore, Upgrade, WebDav, WebSync }
    async void RunShelfAction(ShelfAction action){
        if(dialogOpen || (Owner==0 && action!=ShelfAction.Upgrade) || readingView!=null)return;
        if(action==ShelfAction.Upgrade && (indexing.Count>0 || manager.Jobs.Any(j=>j.State is Phase.Running or Phase.Waiting))){
            Tip("请先暂停下载并等待书库更新完成");
            return;
        }
        if(syncFavorites!=null || editingFavorites || !membershipLoad.IsCompleted){
            Tip("收藏正在更新，请完成后再试");
            return;
        }
        var token=session.Token;
        dialogOpen=true;
        Nav.IsEnabled=Search.IsEnabled=Bar.IsHitTestVisible=false;
        try{
            if(action==ShelfAction.Upgrade){
                await ImportLegacy(token);
                return;
            }
            var service=backup??=new AccountBackup(DataRoot,Owner,token);
            if(action is ShelfAction.WebDav or ShelfAction.WebSync)await WebBackup(service,token,action==ShelfAction.WebSync);
            else if(action==ShelfAction.Restore)await RestoreFromFile(service,token);
            else await ExportToFolder(service,token);
        }catch(Exception e){
            if(token.IsCancellationRequested)return;
            if(action==ShelfAction.Upgrade){
                Tip(e switch{
                    FileNotFoundException or DirectoryNotFoundException=>"未找到 5.8 书库，请确认旧版使用默认数据目录",
                    IOException or UnauthorizedAccessException=>"请退出 5.8，检查书库权限和磁盘空间后重试",
                    _=>"无法导入，请核对 5.8 数据格式和当前账号"
                });
                return;
            }
            Tip(e switch{
                InvalidOperationException=>"书架状态已变化或核心不可用，请重新预览",
                IOException or UnauthorizedAccessException=>"文件读写失败，请检查目录权限及文件是否可用",
                _=>"无法处理备份，请核对文件、账号和恢复码"
            });
        }finally{
            Bar.IsHitTestVisible=Search.IsEnabled=Nav.IsEnabled=true;
            dialogOpen=false;
        }
    }
    async Task ExportToFolder(AccountBackup service,CancellationToken token){
        var folder=await new FolderPicker(AppWindow.Id).PickSingleFolderAsync();
        if(folder==null || token.IsCancellationRequested)return;
        var path=Path.Combine(folder.Path,$"NHShelf-{DateTime.Now:yyyyMMdd-HHmmss}.nhbackup");
        var code=AccountBackup.NewRecoveryCode();
        var text=new TextBox{IsReadOnly=true,Text=code,Header="恢复码",TextWrapping=TextWrapping.Wrap,IsSpellCheckEnabled=false};
        var body=new StackPanel{Spacing=12};
        body.Children.Add(new TextBlock{Text="请将恢复码与备份文件分开保存。应用不会保存恢复码，丢失后无法恢复。",TextWrapping=TextWrapping.Wrap});
        body.Children.Add(text);
        body.Children.Add(new TextBlock{Text=path,TextWrapping=TextWrapping.Wrap});
        var confirm=BackupDialog("保存恢复码",body,"已保存恢复码，导出");
        var choice=await confirm.ShowAsync();
        text.Text="";
        if(choice!=ContentDialogResult.Primary || token.IsCancellationRequested)return;
        var count=await Task.Run(()=>service.Export(path,code),token);
        if(!token.IsCancellationRequested)Tip($"已导出 {count} 条记录");
    }
    async Task RestoreFromFile(AccountBackup service,CancellationToken token){
        var picker=new FileOpenPicker(AppWindow.Id);
        picker.FileTypeFilter.Add(".nhbackup");
        var file=await picker.PickSingleFileAsync();
        if(file==null || token.IsCancellationRequested)return;
        var input=new PasswordBox{Header="输入此备份的恢复码",MaxLength=128,MinWidth=300};
        var prompt=BackupDialog("预览备份",input,"查看内容");
        if(await prompt.ShowAsync()!=ContentDialogResult.Primary || token.IsCancellationRequested)return;
        var code=input.Password.Trim();
        input.Password="";
        var path=file.Path;
        var plan=await Task.Run(()=>service.Preview(path,code),token);
        if(token.IsCancellationRequested)return;
        if(await ReviewBackup(plan).ShowAsync()!=ContentDialogResult.Primary || token.IsCancellationRequested)return;
        await ApplyBackup(plan,token);
        if(!token.IsCancellationRequested)Tip("已合并到本机书架");
    }
    async Task ApplyBackup(RestorePreview plan,CancellationToken token){
        await Task.Run(()=>plan.Source.Apply(plan),token);
        if(token.IsCancellationRequested)return;
        foreach(var (kind,saved) in plan.Writes)
            if(kind=="favorite")SetFavorite(online.Restore(saved),true);
        history.Clear();
        RestoreHistory();
        foreach(var b in history)NotifyProgress(b);
    }
}
