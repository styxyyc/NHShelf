using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Api=NativeShelf.Core;

namespace Shelf;

public sealed partial class Main
{
    UserStore store;
    DownloadAccess downloadAccess;
    Api.Account account;
    int Owner=>account?.Id??0;
    string ProfileRoot=>Path.Combine(DataRoot,Owner==0?"guest":"account-"+Owner);
    CancellationTokenSource session=new();
    bool authenticating,editingFavorites;
    readonly Dictionary<int,Api.Tag> authors=[];
    readonly Dictionary<int,SavedBook> votes=[];
    void UseProfile(Api.Account identity,string key)
    {
        if(readingView!=null)CloseReader();
        NextNavigation();
        demand.Clear();targets.Clear();
        _=StopDevices();
        DisconnectDownloads();
        session.Cancel();
        matchingBooks=null;matchAgain=false;scannedBooks=false;
        MatchCommand.Text="按 NH 编号匹配缺失信息（联网）";
        ReleaseLibrary();
        Toast.Visibility=Visibility.Collapsed;
        session=new();
        backup=null;
        membershipLoad=Task.CompletedTask;
        Clear();
        PrepareList();
        RevealList();
        trail.Clear();
        colors.Clear();
        expandedSettings.Clear();
        savedExplore=priorExplore=null;
        feed=null;
        page="发现";
        Search.Text=query="";
        Search.ItemsSource=null;
        changing=true;
        Language.SelectedIndex=0;
        changing=false;
        account=identity;
        AccountItem.Content=identity?.Username??"账户";
        ToolTipService.SetToolTip(AccountItem,identity==null?"登录或切换账户":$"{identity.Username} · #{identity.Id}");
        all=[];
        history.Clear();
        queue.Clear();
        authors.Clear();
        votes.Clear();
        cache=new();failedImages.Clear();
        desktopPrefs=store.Read<Preferences>(Owner,"preferences").FirstOrDefault()??new();
        changing=true;
        Language.SelectedIndex=Math.Clamp(desktopPrefs.LanguageIndex,0,Book.Names.Length-1);
        changing=false;
        Root.RequestedTheme=desktopPrefs.Theme;
        size=desktopPrefs.Cover;
        online=new(http,all){Thumbnails=new ThumbnailCache(ProfileRoot,desktopPrefs.DiskLimit)};
        online.ApiClient.UseKey(key);
        downloadAccess=new(online.ApiClient,Owner,session.Token);
        foreach(var label in store.Read<Api.Tag>(Owner,"artist"))authors[label.Id]=label;
        foreach(var record in store.Read<SavedBook>(Owner,"vote")){
            votes[record.Card.Id]=record;
            online.Restore(record);
        }
        foreach(var saved in store.Read<SavedBook>(Owner,"favorite")){
            var b=online.Restore(saved);
            b.Favorite=true;
        }
        RestoreHistory();
        library=new(ProfileRoot);
        AutoLink.IsChecked=desktopPrefs.AutoMatch;
        LoadSmartShelves();
        downloads=ConnectDownloads();
        library.RestoreDownloadLanguages(manager.Jobs.Where(j=>j.State==Phase.Completed && j.Indexed)
            .Select(j=>(j.File,j.Metadata)));
        foreach(var job in downloads.Pending)queue.Add(online.Map(new(job.Id,job.Title,Thumbnail:job.Thumbnail,NumPages:job.Pages)));
        ShowList(prepared:[]);
        Empty.Text="正在加载最新作品…";
    }
    async Task Authenticate(string key,int expected=0)
    {
        key=Api.Catalog.NormalizeKey(key);
        var verified=await online.ApiClient.TestKey(key,session.Token);
        if(expected!=0 && verified.Id!=expected)throw new Api.UserError("账号与已有记录不符，请重新输入 API Key。");
        await store.Visits.FlushAsync();
        await Task.Run(()=>store.Remember(verified,key));
        UseProfile(verified,key);
    }
    async Task StartSession(string[] args)
    {
        store=new(DataRoot);
        var dispatcher=DispatcherQueue;
        store.Visits.Failed+=id=>dispatcher.TryEnqueue(()=>{
            if(id==Owner)Tip("历史记录未写入，请检查磁盘和数据库占用");
        });
        int saved=store.Active;
        authenticating=true;
        Loading.Visibility=Visibility.Visible;
        if(saved!=0)Empty.Text="正在验证登录状态…";
        try{
            if(saved!=0)await Authenticate(store.Key(saved),saved);
            else UseProfile(null,null);
        }catch(Exception e){
            UseProfile(null,null);
            Tip("账号验证失败，暂以访客浏览。请在账户中重试。"+Api.UserError.Explain(e));
        }finally{authenticating=false;}
        if(LaunchArchive(args) is string path){
            NextNavigation();
            page="书库";
            ShowList();
            await OpenArchive(path);
            return;
        }
        await LoadHome();
    }
    internal static string LaunchArchive(string[] args)
    {
        if(args is not [_,var file] || !File.Exists(file))return null;
        return Path.GetExtension(file).ToLowerInvariant() is ".cbz" or ".zip" ? Path.GetFullPath(file) : null;
    }
    async Task LoadHome()
    {
        if(account!=null)membershipLoad=LoadMembership(session.Token);
        await Browse(new(),"发现",replace:true);
    }
    async Task Accounts()
    {
        if(dialogOpen || authenticating || editingFavorites){Tip("请等待当前账号操作完成");return;}
        var panel=new StackPanel{Spacing=12,MinWidth=300};
        var saved=new ComboBox{Header="切换账户",HorizontalAlignment=HorizontalAlignment.Stretch};
        saved.Items.Add("使用新的 API Key");
        var list=store.Accounts;
        foreach(var a in list)saved.Items.Add($"{a.Username}   ·   #{a.Id}");
        saved.SelectedIndex=0;
        var password=new PasswordBox{Header="网站 API Key",PlaceholderText="粘贴完整密钥",MaxLength=560};
        var status=new TextBlock{TextWrapping=TextWrapping.Wrap,MaxWidth=380};
        saved.SelectionChanged+=(_,_)=>{password.Visibility=saved.SelectedIndex==0?Visibility.Visible:Visibility.Collapsed;password.Password="";};
        if(list.Count>0)panel.Children.Add(saved);
        panel.Children.Add(password);
        panel.Children.Add(new TextBlock{Text="仅使用当前 Windows 用户的加密存储。退出登录会移除本机保存的当前密钥。",TextWrapping=TextWrapping.Wrap,MaxWidth=360});
        panel.Children.Add(status);
        var dialog=new ContentDialog{XamlRoot=Root.XamlRoot,RequestedTheme=Root.RequestedTheme,
            Title=account==null?"登录 NHShelf":$"{account.Username}  ·  #{Owner}",Content=panel,
            PrimaryButtonText="登录或切换",SecondaryButtonText=account==null?"":"退出登录",CloseButtonText="取消"};
        bool changed=false;
        dialog.PrimaryButtonClick+=async (_,args)=>{
            var deferral=args.GetDeferral();
            authenticating=true;
            dialog.IsPrimaryButtonEnabled=dialog.IsSecondaryButtonEnabled=false;
            status.Text="正在验证账户…";
            try{
                int index=saved.SelectedIndex-1;
                int id=index<0?0:list[index].Id;
                await Authenticate(id==0?password.Password:store.Key(id),id);
                changed=true;
            }catch(Exception e){args.Cancel=true;status.Text=Api.UserError.Explain(e);}
            finally{
                authenticating=false;
                dialog.IsPrimaryButtonEnabled=dialog.IsSecondaryButtonEnabled=true;
                deferral.Complete();
            }
        };
        dialog.Closing+=(_,args)=>{if(authenticating)args.Cancel=true;};
        dialog.SecondaryButtonClick+=async (_,args)=>{
            var deferral=args.GetDeferral();
            authenticating=true;
            try{
                int id=Owner;
                await store.Visits.FlushAsync();
                await Task.Run(()=>store.Forget(id));
                UseProfile(null,null);
                changed=true;
            }catch(Exception e){args.Cancel=true;status.Text=Api.UserError.Explain(e);}
            finally{authenticating=false;deferral.Complete();}
        };
        await Present(dialog);
        password.Password="";
        if(changed)await LoadHome();
    }
    void Error(Exception error)
    {
        if(account!=null && error is Api.UserError{Kind:Api.ErrorKind.Auth})
            {AccountItem.Content="重新登录";Tip("登录已失效或权限不足，请从左下角账户重新登录。");}
        else Tip(Api.UserError.Explain(error));
    }
}
