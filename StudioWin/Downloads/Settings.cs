using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Windows.Storage.Pickers;
using NativeShelf.Bookshelf;

namespace Shelf;

public sealed partial class Main
{
    void DownloadSettings(){
        downloadHeading=Section("下载","设置属于当前身份。除目录和自动开始外，更改对下次开始或继续的任务生效。");
        var queue=manager;
        var opt=queue.Settings;
        var pick=SettingButton("更改目录");
        string Location()=>queue.Settings.Folder+"\n仅新任务使用此目录。已有任务保留原目录，已有文件不会移动。";
        var path=PreferenceRow("下载目录",pick,Location());
        pick.Click+=async (_,_)=>{
            try{
                var selected=await new FolderPicker(AppWindow.Id).PickSingleFolderAsync();
                if(selected==null || manager!=queue)return;
                queue.Configure(queue.Settings with{Folder=selected.Path});
                path.Text=Location();
            }catch(Exception e){Tip("下载目录未更改 · "+e.Message);}
        };
        SwitchSetting("加入队列后自动下载",opt.Auto,v=>queue.Configure(queue.Settings with{Auto=v}),
            "仅影响新任务。已暂停的任务需手动继续。");
        ComboBox SelectDownload(string[] values,int index,Action<int> change){
            var box=new ComboBox{ItemsSource=values,SelectedIndex=index,MinWidth=138};
            box.SelectionChanged+=(_,_)=>{
                if(!box.IsLoaded || box.SelectedIndex<0 || manager!=queue)return;
                ApplySetting(()=>change(box.SelectedIndex));
            };
            return box;
        }
        var method=SelectDownload(["自动选择（推荐）","逐页下载","官网整包下载"],(int)opt.Method,i=>{
            queue.Configure(queue.Settings with{Mode=(DownloadMode)i});
        });
        var description=PreferenceRow("下载方式",method,"");
        Choice("同时下载的作品数量",["1","2","3","4"],opt.Tasks-1,i=>queue.Configure(queue.Settings with{Tasks=i+1}));
        var images=SelectDownload(["1","2","3","4"],opt.Images-1,i=>queue.Configure(queue.Settings with{Images=i+1}));
        PreferenceRow("每本同时下载的图片数量",images,"仅逐页下载时生效。");
        var retry=SwitchSetting("图片下载失败后自动重试",opt.Retry,v=>queue.Configure(queue.Settings with{Retry=v}),
            "逐页下载遇到网络异常时再试一次。");
        var metadata=SwitchSetting("保存作品信息",opt.Metadata,v=>queue.Configure(queue.Settings with{Metadata=v}),
            "逐页打包时将标题、作者和标签等信息保存到漫画文件中。");
        void UpdateDownloadRows(){
            bool signed=online.ApiClient.Authorized;
            var mode=queue.Settings.Method;
            description.Text=(mode switch{
                DownloadMode.Pages=>"分别下载图片，完成后自动生成漫画文件。",
                DownloadMode.Official=>signed?"直接下载官网文件，需要网站授权。不可用时可改为逐页下载。":"当前未登录。请登录有下载权限的账户，或选择逐页下载。",
                _=>signed?"优先使用官网整包。没有整包权限或资源时改用逐页下载。":"当前未登录，将逐页下载并自动生成漫画文件。"
            })+$"\n所有作品合计最多同时传输 {Engine.PayloadLimit} 个文件。";
            foreach(FrameworkElement editor in new FrameworkElement[]{images,retry,metadata})
                if(editor.Parent is FrameworkElement row)
                    row.Visibility=mode==DownloadMode.Official?Visibility.Collapsed:Visibility.Visible;
        }
        method.SelectionChanged+=(_,_)=>UpdateDownloadRows();
        method.Loaded+=(_,_)=>UpdateDownloadRows();
        UpdateDownloadRows();
        string Example()=>"示例："+Engine.FileName(queue.Settings,123456,"作品名称","作者名称");
        TextBlock example=null;
        var naming=SelectDownload(["编号 + 标题","作者 + 标题 + 编号"],opt.ByArtist?1:0,i=>{
            queue.Configure(queue.Settings with{ByArtist=i==1});
            example.Text=Example();
        });
        example=PreferenceRow("文件命名方式",naming,Example());
        Choice("遇到同名文件时",["校验后复用","保留两个文件"],opt.KeepBoth?1:0,
            i=>queue.Configure(queue.Settings with{KeepBoth=i==1}));
    }
}
