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

    async Task WebBackup(AccountBackup service,CancellationToken token){
        var url=new TextBox{Header="已有的 HTTPS 目录",PlaceholderText="https://example.org/dav/backups/",IsSpellCheckEnabled=false};
        var user=new TextBox{Header="WebDAV 用户名",IsSpellCheckEnabled=false};
        var password=new PasswordBox{Header="WebDAV 应用密码"};
        var form=new StackPanel{Spacing=10};
        form.Children.Add(new TextBlock{Text="仅此次连接使用。请使用服务器的应用密码，不要输入 NHShelf 凭据。",TextWrapping=TextWrapping.Wrap});
        form.Children.Add(url);form.Children.Add(user);form.Children.Add(password);
        var prompt=BackupDialog("WebDAV 备份",form,"新建备份");
        prompt.SecondaryButtonText="浏览备份";
        bool uploading=false;
        try{
            var choice=await prompt.ShowAsync();
            if(choice==ContentDialogResult.None || token.IsCancellationRequested)return;
            using var dav=new WebDavBackup(new Uri(url.Text.Trim(),UriKind.Absolute),user.Text.Trim(),password.Password);
            password.Password=url.Text=user.Text="";
            if(choice==ContentDialogResult.Primary){
                await DavTransfer("检查目录",async ct=>{await dav.CheckAsync(ct);return true;},token);
                token.ThrowIfCancellationRequested();
                var code=AccountBackup.NewRecoveryCode();
                var text=new TextBox{Header="请另行保存恢复码，丢失后无法恢复",Text=code,IsReadOnly=true,TextWrapping=TextWrapping.Wrap};
                var confirm=BackupDialog("上传新的加密备份",text,"已保存恢复码，上传");
                try{
                    if(await confirm.ShowAsync()!=ContentDialogResult.Primary || token.IsCancellationRequested)return;
                }finally{text.Text="";}
                uploading=true;
                await DavTransfer("正在上传加密备份",ct=>dav.UploadAsync(service,code,ct),token);
                if(!token.IsCancellationRequested)Tip("已上传新的加密备份");
                return;
            }
            var files=await DavTransfer("读取备份列表",dav.ListAsync,token);
            token.ThrowIfCancellationRequested();
            if(files.Length==0){Tip("此目录中没有可用的 .nhbackup 文件");return;}
            var list=new ListView{ItemsSource=files.Select(f=>f.Name).ToList(),MaxHeight=230,
                ItemTemplate=(DataTemplate)Root.Resources["BackupEntry"],SelectionMode=ListViewSelectionMode.Single};
            var key=new PasswordBox{Header="所选备份的恢复码",MaxLength=128};
            var body=new StackPanel{Spacing=10};
            body.Children.Add(list);body.Children.Add(key);
            var select=BackupDialog("选择远程备份",body,"下载并预览");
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
            var plan=await DavTransfer("验证加密备份",ct=>dav.DownloadPreviewAsync(name,service,recovery,ct),token);
            token.ThrowIfCancellationRequested();
            await ConfirmRemoteRestore(ReviewBackup(plan),plan,token);
        }catch(Exception e){
            if(!token.IsCancellationRequested)Tip(uploading?"上传未确认，请先浏览远程目录核对结果":e switch{
                ArgumentException or UriFormatException=>"请检查 HTTPS 目录、用户名和应用密码",
                OperationCanceledException=>"操作已取消或连接超时",
                HttpRequestException=>"无法访问 WebDAV，请检查最终目录地址、证书和权限",
                _=>"操作未完成，请检查目录、备份格式、当前账号和恢复码"
            });
        }finally{password.Password=url.Text=user.Text="";}
    }
}
