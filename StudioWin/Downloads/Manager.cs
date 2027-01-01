using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Media;
using System.Diagnostics;
using Microsoft.UI.Xaml.Controls.Primitives;
namespace Shelf;

public sealed partial class Main
{
    DownloadQueue manager;
    readonly DispatcherTimer downloadClock=new(){Interval=TimeSpan.FromMilliseconds(500)};
    static readonly string[] filterNames=["全部","下载中","等待中","已暂停","已完成","失败"];
    static readonly Phase[] filterStates=[Phase.Running,Phase.Waiting,Phase.Paused,Phase.Completed,Phase.Failed];
    int jobFilterIndex;
    void SelectJobFilter(int index){
        jobFilterIndex=index;
        for(int i=0;i<JobFilter.Children.Count;i++)
            ((ToggleButton)JobFilter.Children[i]).IsChecked=i==index;
        if(manager!=null && page=="下载")RefreshJobs();
    }
    void ArrangeDownloadTools(){
        bool wrap=Tools.ActualWidth<460;
        Grid.SetRow(QueueActions,wrap?1:0);
        Grid.SetColumn(QueueActions,wrap?0:1);
        Grid.SetColumnSpan(QueueActions,wrap?6:5);
        int columns=DownloadPane.ActualWidth switch { >=660=>6, >=324=>3, _=>2 };
        if(JobFilter.ColumnDefinitions.Count==columns)return;
        JobFilter.ColumnDefinitions.Clear();
        JobFilter.RowDefinitions.Clear();
        for(int i=0;i<columns;i++)JobFilter.ColumnDefinitions.Add(new ColumnDefinition());
        for(int i=0;i<filterNames.Length/columns;i++)JobFilter.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        for(int i=0;i<JobFilter.Children.Count;i++){
            Grid.SetColumn((FrameworkElement)JobFilter.Children[i],i%columns);
            Grid.SetRow((FrameworkElement)JobFilter.Children[i],i/columns);
        }
    }
    void InitializeDownloads(){
        downloadClock.Tick+=(_,_)=>{if(current!=null)TaskState();else if(manager!=null && page=="下载")RefreshJobs();};
        foreach(string label in filterNames){
            int index=JobFilter.Children.Count;
            var button=new ToggleButton{Content=label,HorizontalAlignment=HorizontalAlignment.Stretch,Padding=new Thickness(4,5,4,5)};
            button.Click+=(_,_)=>SelectJobFilter(index);
            JobFilter.Children.Add(button);
        }
        DownloadPane.SizeChanged+=(_,_)=>ArrangeDownloadTools();
        SelectJobFilter(0);
        JobList.SelectionChanged+=(_,_)=>UpdateBatch();
        StartDownloads.Click+=(_,_)=>Apply(Phase.Waiting);
        PauseDownloads.Click+=(_,_)=>Apply(Phase.Paused);
        RetryDownloads.Click+=(_,_)=>Apply(Phase.Waiting,null,true);
        ClearDownloads.Click+=(_,_)=>Apply(Phase.Removing,manager.Jobs.Where(j=>j.State==Phase.Completed).ToArray());
        DownloadFolder.Click+=(_,_)=>OpenOutput(manager.Settings.Folder,true);
        DownloadOptions.Click+=(_,_)=>Move("设置",jumpToDownloads:true);
    }
    void DisconnectDownloads(){
        downloadClock.Stop();
        manager?.Dispose();
        manager=null;
        JobList.Items.Clear();
        rows.Clear();
        SelectJobFilter(0);
    }
    IDownloadSubmission ConnectDownloads(){
        var home=Owner==0?DataRoot:ProfileRoot;
        var root=Path.Combine(home,"Downloads6");
        var dispatcher=DispatcherQueue;
        var access=downloadAccess;
        var catalog=online;
        var token=session.Token;
        bool import=!File.Exists(Path.Combine(root,"queue.json"));
        Func<Job,Options,CancellationToken,Task<string>> transfer=(job,opt,ct)=>access.Transfer(job,opt,catalog,ct);
#if SHELF_CHECKS
        if(DownloadProbe)transfer=async (_,_,ct)=>{await Task.Delay(Timeout.Infinite,ct);return null;};
#endif
        var bound=manager=new DownloadQueue(root,transfer);
        if(bound.Damaged)Tip("下载记录损坏，已暂停恢复。下次保存将备份原记录，下载文件不受影响。");
        bound.Completed+=r=>dispatcher.TryEnqueue(()=>{
            if(manager!=bound || token.IsCancellationRequested)return;
            RegisterDownload(r);
            Tip("下载完成 · "+Path.GetFileName(r.Path));
        });
        bound.Warning+=s=>dispatcher.TryEnqueue(()=>{if(manager==bound && !token.IsCancellationRequested)Tip(s);});
        foreach(var job in bound.Jobs.Where(j=>j.State==Phase.Completed && !j.Indexed && j.Metadata!=null && File.Exists(j.File)))
            RegisterDownload(new(job.File,job.Metadata));
        if(import){
            var inbox=new DownloadInbox(Path.Combine(home,"downloads.json"));
            manager.Submit(inbox.Pending.Select(r=>r with{AutoStart=false}).ToArray());
        }
        manager.Pump();
        return manager;
    }
    void ShowDownloads(){
        bool show=page=="下载"&&manager!=null;
        QueueActions.Visibility=DownloadPane.Visibility=show?Visibility.Visible:Visibility.Collapsed;
        Scroll.Visibility=show?Visibility.Collapsed:Visibility.Visible;
        Language.Visibility=show || page=="书库"?Visibility.Collapsed:Visibility.Visible;
        ChooseBooks.Visibility=show?Visibility.Collapsed:Visibility.Visible;
        if(show){RefreshJobs();downloadClock.Start();}else downloadClock.Stop();
    }
    void Apply(Phase target,Job[] jobs=null,bool retry=false){
        try{
            manager.Change(target,jobs,retry);
            if(target==Phase.Removing)queue.RemoveAll(b=>jobs.Any(j=>j.Request.Id==b.Id));
        }catch(Exception e){Tip(e.Message);}
        RefreshJobs();
    }
    void OpenOutput(string path,bool folder=false){
        try{
            if(folder)Directory.CreateDirectory(path);
            else if(!File.Exists(path)||!path.EndsWith(".cbz",StringComparison.OrdinalIgnoreCase))throw new IOException("未找到 CBZ 文件");
            if(!folder){_=OpenArchive(path);return;}
            Process.Start(new ProcessStartInfo(path){UseShellExecute=true});
        }catch(Exception e){Tip(e.Message);}
    }
    static Button CommandButton(string name,Action run){
        var button=new Button{Content=name,VerticalAlignment=VerticalAlignment.Center};
        button.Click+=(_,_)=>run();return button;
    }
    static MenuFlyoutItem MenuCommand(string name,Action run){
        var item=new MenuFlyoutItem{Text=name};item.Click+=(_,_)=>run();return item;
    }
    IEnumerable<(string Name,Action Run)> Commands(Job[] set){
        if(set.Any(j=>j.State==Phase.Paused))yield return ("继续",()=>Apply(Phase.Waiting,set));
        if(set.Any(j=>j.State is Phase.Waiting or Phase.Running))yield return ("暂停",()=>Apply(Phase.Paused,set));
        if(set.Any(j=>j.State==Phase.Failed))yield return ("重试",()=>Apply(Phase.Waiting,set,true));
        if(set.Length==1&&set[0].State==Phase.Completed){
            yield return ("打开",()=>OpenOutput(set[0].File));
            yield return ("所在目录",()=>OpenOutput(Path.GetDirectoryName(set[0].File),true));
        }
        yield return (set.All(j=>j.State==Phase.Completed)?"移除记录":"取消并移除",()=>Apply(Phase.Removing,set));
    }
    Job[] SelectedJobs()=>JobList.SelectedItems.Cast<ListViewItem>().Select(i=>(Job)i.Tag).ToArray();
    void UpdateBatch(){
        var set=SelectedJobs();
        SelectedActions.Children.Clear();
        SelectedActions.Visibility=set.Length>0?Visibility.Visible:Visibility.Collapsed;
        if(set.Length==0)return;
        SelectedActions.Children.Add(new TextBlock{Text=$"已选 {set.Length}",VerticalAlignment=VerticalAlignment.Center});
        foreach(var c in Commands(set))SelectedActions.Children.Add(CommandButton(c.Name,c.Run));
    }
    record Row(ListViewItem Item,TextBlock Info,ProgressBar Bar,StackPanel Actions,TextBlock Author){
        internal Phase? Previous;
        internal string Speed="";
    }
    readonly Dictionary<Job,Row> rows=[];
    async void JobCover(Image image,Job j){
        if(string.IsNullOrEmpty(j.Request.Thumbnail))return;
        try{
            using var data=new MemoryStream(await online.Media(j.Request.Thumbnail,true,session.Token));
            using var stream=data.AsRandomAccessStream();
            var bitmap=new BitmapImage{DecodePixelWidth=110};
            await bitmap.SetSourceAsync(stream);image.Source=bitmap;
        }catch(Exception){ /* A missing cover must not interrupt a transfer. */ }
    }
    Row AddRow(Job j){
        var grid=new Grid{ColumnSpacing=12,Margin=new Thickness(0,8,0,8)};
        foreach(var width in new[]{GridLength.Auto,new GridLength(1,GridUnitType.Star),GridLength.Auto})
            grid.ColumnDefinitions.Add(new(){Width=width});
        var cover=new Image{Width=56,Height=80,Stretch=Stretch.UniformToFill};
        cover.Loaded+=(_,_)=>{if(cover.Source==null)JobCover(cover,j);};
        grid.Children.Add(cover);
        var body=new StackPanel{Spacing=4};Grid.SetColumn(body,1);grid.Children.Add(body);
        var title=new TextBlock{Text=j.Request.Title,FontSize=15,TextTrimming=TextTrimming.CharacterEllipsis};
        ToolTipService.SetToolTip(title,j.Request.Title);
        body.Children.Add(title);
        var author=new TextBlock{FontSize=12,Opacity=.72,TextTrimming=TextTrimming.CharacterEllipsis};
        body.Children.Add(author);
        var bar=new ProgressBar();body.Children.Add(bar);
        var info=new TextBlock{FontSize=12,TextWrapping=TextWrapping.Wrap};body.Children.Add(info);
        var actions=new StackPanel{Orientation=Orientation.Horizontal,Spacing=5,VerticalAlignment=VerticalAlignment.Center};
        Grid.SetColumn(actions,2);grid.Children.Add(actions);
        var item=new ListViewItem{Tag=j,Content=grid,HorizontalContentAlignment=HorizontalAlignment.Stretch};
        var menu=new MenuFlyout();
        menu.Opening+=(_,_)=>{
            menu.Items.Clear();
            foreach(var c in Commands(item.IsSelected?SelectedJobs():[j]))menu.Items.Add(MenuCommand(c.Name,c.Run));
        };
        item.ContextFlyout=menu;
        return new(item,info,bar,actions,author);
    }
    void RefreshJobs(){
        var all=manager.Jobs.Where(j=>j.State!=Phase.Removing).ToArray();
        bool active=all.Any(j=>j.State is Phase.Running or Phase.Waiting);
        StartDownloads.IsEnabled=all.Any(j=>j.State is Phase.Waiting or Phase.Paused);
        PauseDownloads.IsEnabled=active;
        RetryDownloads.IsEnabled=all.Any(j=>j.State==Phase.Failed);
        ClearDownloads.IsEnabled=all.Any(j=>j.State==Phase.Completed);
        Heading.Text=$"下载 · {all.Length}";
        Remaining.Text=$"剩余 {all.Count(j=>j.State!=Phase.Completed)}";
        for(int i=0;i<filterNames.Length;i++){
            int count=i==0?all.Length:all.Count(j=>j.State==filterStates[i-1]);
            var button=(ToggleButton)JobFilter.Children[i];
            string label=$"{filterNames[i]} {count}";
            if(!Equals(button.Content,label))button.Content=label;
        }
        var visible=all.Where(j=>jobFilterIndex==0||j.State==filterStates[jobFilterIndex-1]).ToArray();
        NoDownloads.Visibility=visible.Length==0?Visibility.Visible:Visibility.Collapsed;
        foreach(var j in rows.Keys.Except(visible).ToArray()){
            JobList.Items.Remove(rows[j].Item);rows.Remove(j);
        }
        bool changed=false;
        for(int i=0;i<visible.Length;i++){
            var j=visible[i];
            if(!rows.TryGetValue(j,out var row)){
                rows[j]=row=AddRow(j);
                JobList.Items.Insert(i,row.Item);
            }
            var state=j.State;
            if(state!=Phase.Running)row.Speed="";
            if(row.Previous!=state){
                changed=true;row.Previous=state;row.Actions.Children.Clear();
                foreach(var c in Commands([j]).Where(c=>c.Name!="所在目录"))
                    row.Actions.Children.Add(CommandButton(c.Name=="取消并移除"?"取消":c.Name,c.Run));
            }
            var now=Environment.TickCount64;
            if(state==Phase.Running&&now-j.Tick>=1000){
                long bytes=Interlocked.Read(ref j.Bytes);
                row.Speed=$" · {Math.Max(0,bytes-j.Last)*1000d/1024/(now-j.Tick):F0} KB/s";
                j.Last=bytes;j.Tick=now;
            }
            var status=state switch{Phase.Running=>"下载中"+row.Speed+" "+j.Note,Phase.Completed=>"已完成",
                Phase.Paused=>"已暂停",Phase.Failed=>"失败 · "+j.Error,_=>"等待中"};
            row.Author.Text=string.IsNullOrWhiteSpace(j.Author)?$"#{j.Request.Id}":j.Author;
            row.Bar.Maximum=Math.Max(1,j.Total);row.Bar.Value=j.Done;
            row.Bar.IsIndeterminate=state==Phase.Running&&j.Done==0;
            row.Info.Text=$"{j.Done} / {j.Total} 页 · {status}";
        }
        if(changed)UpdateBatch();
    }
}
