using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Shelf.Backup;
using Shelf.WebDav;

namespace Shelf;

public sealed partial class Main
{
    async Task<T> DavTransfer<T>(string title,Func<CancellationToken,Task<T>> transfer,CancellationToken token){
        using var stop=CancellationTokenSource.CreateLinkedTokenSource(token);
        var dialog=BackupDialog(title,new ProgressBar{IsIndeterminate=true,MinWidth=290},"");
        bool finished=false;
        dialog.Closing+=(_,_)=>{if(!finished)stop.Cancel();};
        var showing=dialog.ShowAsync();
        T result;
        try{result=await transfer(stop.Token);}
        finally{
            finished=true;
            if(showing.Status==Windows.Foundation.AsyncStatus.Started)dialog.Hide();
            await showing;
        }
        stop.Token.ThrowIfCancellationRequested();
        return result;
    }

    async Task ConfirmRemoteRestore(ContentDialog dialog,RestorePreview plan,CancellationToken token){
        if(await dialog.ShowAsync()!=ContentDialogResult.Primary || token.IsCancellationRequested)return;
        await ApplyBackup(plan,token);
        if(!token.IsCancellationRequested)Tip("已合并到本机书架");
    }

    ContentDialog ReviewSync(RestorePreview plan,bool initial){
        var body=new StackPanel{Spacing=10};
        var diff=plan.Writes.Select(w=>"到本机 · "+(w.Kind=="history"?$"第 {w.Book.Page} 页，最远 {w.Book.Furthest} 页 · {w.Book.Edition}":"收藏")+
            $"\n#{w.Book.Card.Id}  {w.Book.Card.Title}").Concat(plan.Outgoing.Select(s=>"到快照 · "+s)).ToList();
        body.Children.Add(new TextBlock{TextWrapping=TextWrapping.Wrap,Text=initial?
            "将用当前本机书架建立新的同步起点，替换本机此前的同步基线。其他设备请使用这份新快照。旧文件不会被覆盖。":
            $"到本机 {plan.Writes.Count} 条，到快照 {plan.Outgoing.Length} 条。保留 {plan.Skipped} 条仅远端记录。不会恢复基线中本机已移除的项目。"});
        if(diff.Count>0)body.Children.Add(new ListView{ItemsSource=diff,ItemTemplate=(DataTemplate)Root.Resources["BackupEntry"],
            SelectionMode=ListViewSelectionMode.None,MaxHeight=225});
        body.Children.Add(new TextBlock{Text="仅合并本机收藏和进度。先上传新文件，再更新本机。请保留同步恢复码。",TextWrapping=TextWrapping.Wrap});
        return BackupDialog(initial?"建立同步起点":"确认同步差异",body,initial?"建立新起点":"新建快照并合并");
    }

    async Task SyncSnapshot(WebDavBackup dav,RestorePreview plan,string code,bool initial,CancellationToken token){
        var review=ReviewSync(plan,initial);
#if SHELF_CHECKS
        syncReview=review;
#endif
        if(await review.ShowAsync()!=ContentDialogResult.Primary || token.IsCancellationRequested)return;
        try{
            await DavTransfer("上传新同步快照",ct=>dav.UploadSyncAsync(plan,code,ct),token);
        }catch(InvalidOperationException){Tip("书架已变化，请重新预览");return;}
        catch(Exception){if(!token.IsCancellationRequested)Tip("上传未确认，本机未合并。请先核对远程目录。");return;}
        if(token.IsCancellationRequested)return;
        try{
            await ApplyBackup(plan,token);
            if(!token.IsCancellationRequested)Tip("已新建加密快照并更新本机同步基线");
        }catch(Exception){if(!token.IsCancellationRequested)Tip("快照已上传，本机更新未确认，请重新预览。");}
    }

    async Task WebBackup(AccountBackup service,CancellationToken token,bool sync){
        var url=new TextBox{Header="已有的 HTTPS 目录",PlaceholderText="https://example.org/dav/backups/",IsSpellCheckEnabled=false};
        var user=new TextBox{Header="WebDAV 用户名",IsSpellCheckEnabled=false};
        var password=new PasswordBox{Header="WebDAV 应用密码"};
        var form=new StackPanel{Spacing=10};
        form.Children.Add(new TextBlock{Text="仅此次连接使用。请使用服务器的应用密码，不要输入 NHShelf 凭据。",TextWrapping=TextWrapping.Wrap});
        form.Children.Add(url);form.Children.Add(user);form.Children.Add(password);
        var prompt=BackupDialog(sync?"手动同步书架":"WebDAV 备份",form,sync?"选择快照":"新建备份");
        prompt.SecondaryButtonText=sync?"建立新起点":"浏览备份";
        bool uploading=false;
        try{
            var choice=await prompt.ShowAsync();
            if(choice==ContentDialogResult.None || token.IsCancellationRequested)return;
            using var dav=new WebDavBackup(new Uri(url.Text.Trim(),UriKind.Absolute),user.Text.Trim(),password.Password);
            password.Password=url.Text=user.Text="";
            if(choice==(sync?ContentDialogResult.Secondary:ContentDialogResult.Primary)){
                await DavTransfer("检查目录",async ct=>{await dav.CheckAsync(ct);return true;},token);
                token.ThrowIfCancellationRequested();
                var code=AccountBackup.NewRecoveryCode();
                var text=new TextBox{Header="请另行保存恢复码，丢失后无法恢复",Text=code,IsReadOnly=true,TextWrapping=TextWrapping.Wrap};
                var confirm=BackupDialog(sync?"保存同步恢复码":"上传新的加密备份",text,sync?"已保存，预览":"已保存恢复码，上传");
                try{
                    if(await confirm.ShowAsync()!=ContentDialogResult.Primary || token.IsCancellationRequested)return;
                }finally{text.Text="";}
                if(sync){
                    var start=await Task.Run(()=>service.Preview(null,null,true),token);
                    token.ThrowIfCancellationRequested();
                    await SyncSnapshot(dav,start,code,true,token);
                    return;
                }
                uploading=true;
                await DavTransfer("正在上传加密备份",ct=>dav.UploadAsync(service,code,ct),token);
                if(!token.IsCancellationRequested)Tip("已上传新的加密备份");
                return;
            }
            var files=await DavTransfer("读取备份列表",dav.ListAsync,token);
            token.ThrowIfCancellationRequested();
            if(sync)files=files.Where(f=>f.Name.StartsWith("NHShelf-Sync-",StringComparison.Ordinal)).ToArray();
            if(sync && files.Length==0){Tip("未找到同步快照。请先建立新起点，普通备份可在加密备份中恢复。");return;}
            if(files.Length==0){Tip("此目录中没有可用的 .nhbackup 文件");return;}
            var list=new ListView{ItemsSource=files.Select(f=>f.Name).ToList(),MaxHeight=230,
                ItemTemplate=(DataTemplate)Root.Resources["BackupEntry"],SelectionMode=ListViewSelectionMode.Single};
            var key=new PasswordBox{Header="所选备份的恢复码",MaxLength=128};
            var body=new StackPanel{Spacing=10};
            body.Children.Add(list);body.Children.Add(key);
            var select=BackupDialog(sync?"选择同一来源的同步快照":"选择远程备份",body,"下载并预览");
            select.IsPrimaryButtonEnabled=false;
            void Update()=>select.IsPrimaryButtonEnabled=list.SelectedIndex>=0 && key.Password.Length>0;
            list.SelectionChanged+=(_,_)=>{key.Password="";Update();};
            key.PasswordChanged+=(_,_)=>Update();
            string recovery;
            try{
                if(await select.ShowAsync()!=ContentDialogResult.Primary || token.IsCancellationRequested)return;
                recovery=key.Password.Trim();
            }finally{key.Password="";}
            var name=files[list.SelectedIndex].Name;
            var plan=await DavTransfer("验证加密备份",ct=>dav.DownloadPreviewAsync(name,service,recovery,ct,sync),token);
            token.ThrowIfCancellationRequested();
            if(sync)await SyncSnapshot(dav,plan,recovery,false,token);
            else await ConfirmRemoteRestore(ReviewBackup(plan),plan,token);
        }catch(Exception e){
            if(!token.IsCancellationRequested)Tip(uploading?"上传未确认，请先浏览远程目录核对结果":e switch{
                SyncBoundary reason=>reason.Message,
                InvalidOperationException when sync=>"缺少共同基线或快照已过期。请选择同一来源的后续快照，或手动预览备份。",
                ArgumentException or UriFormatException=>"请检查 HTTPS 目录、用户名和应用密码",
                OperationCanceledException=>"操作已取消或连接超时",
                HttpRequestException=>"无法访问 WebDAV，请检查最终目录地址、证书和权限",
                _=>"操作未完成，请检查目录、备份格式、当前账号和恢复码"
            });
        }finally{password.Password=url.Text=user.Text="";}
    }
}
