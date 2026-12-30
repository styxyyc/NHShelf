using Microsoft.Windows.Storage.Pickers;

namespace Shelf;

public sealed partial class Main
{
    void DownloadSettings(){
        downloadHeading=Section("下载","更改在下次启动任务时生效。");
        var queue=manager;
        var opt=queue.Settings;
        var pick=SettingButton("更改目录");
        var path=PreferenceRow("下载目录",pick,opt.Folder);
        pick.Click+=async (_,_)=>{
            try{
                var selected=await new FolderPicker(AppWindow.Id).PickSingleFolderAsync();
                if(selected==null || manager!=queue)return;
                queue.Configure(queue.Settings with{Folder=selected.Path});
                path.Text=selected.Path;
            }catch(Exception e){Tip(e.Message);}
        };
        SwitchSetting("加入队列后自动下载",opt.Auto,v=>queue.Configure(queue.Settings with{Auto=v}));
        Choice("同时下载作品数",["1","2","3","4"],opt.Tasks-1,i=>queue.Configure(queue.Settings with{Tasks=i+1}));
        Choice("每本并发图片数",["1","2","3","4"],opt.Images-1,i=>queue.Configure(queue.Settings with{Images=i+1}));
        SwitchSetting("按作者命名",opt.ByArtist,v=>queue.Configure(queue.Settings with{ByArtist=v}),"使用 [作者] 标题 [NH-编号] 格式");
        SwitchSetting("同名文件保留两份",opt.KeepBoth,v=>queue.Configure(queue.Settings with{KeepBoth=v}),"关闭时校验并复用已有文件");
        SwitchSetting("使用官网整包 CBZ",opt.Package,v=>queue.Configure(queue.Settings with{Package=v}),
            "需要登录并获得网站授权").IsEnabled=online.ApiClient.Authorized;
        SwitchSetting("逐页打包写入 metadata.json",opt.Metadata,v=>queue.Configure(queue.Settings with{Metadata=v}));
        SwitchSetting("逐页下载网络失败时重试一次",opt.Retry,v=>queue.Configure(queue.Settings with{Retry=v}));
    }
}
