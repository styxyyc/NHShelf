using NativeShelf.Bookshelf;
using System.Windows.Threading;
using static NativeShelf.UI.Elements;
using Card=NativeShelf.Core.Card;

namespace NativeShelf.UI;

public partial class Shell
{
    static Grid FilterBox(TextBox input,string placeholder)
    {
        var field=new Grid();
        field.Put(input);
        var hint=field.Put(Label(placeholder,12,Quiet).Gap(11));
        hint.IsHitTestVisible=false;
        hint.Visible(input.Text.Length==0);
        input.TextChanged+=(_,_)=>hint.Visible(input.Text.Length==0);
        return field;
    }
    static Button NavigationRow(FrameworkElement child,Action visit,string description)
    {
        var open=Control(child,visit,description);
        open.HorizontalContentAlignment=HorizontalAlignment.Stretch;
        open.HorizontalAlignment=HorizontalAlignment.Stretch;
        open.VerticalAlignment=VerticalAlignment.Stretch;
        open.Padding=new(5,3,7,3);
        return open;
    }
    static void PhotoSlot(Panel panel,FrameworkElement photo,double w,double h)
    {
        photo.Height=h;photo.Width=w;
        photo.VerticalAlignment=VerticalAlignment.Center;
        panel.Put(photo);
    }
    internal async Task RenderTracking(Place at,CancellationToken ct)
    {
        bool series=at.Route.Area==Area.Completion;
        var section=at.Route.Area;
        bool Active()=>sweeps.ContainsKey(section);
        if(series){Desk.EnsureFavoriteIndex();await AnalyzeShelf(ct);}
        ct.ThrowIfCancellationRequested();
        var root=new DockPanel{Margin=new(27,18,16,13)};
        var intro=root.Docked(Columns(-1,0).Gap(0,0,12,16),Dock.Top);
        var heading=intro.Put(new StackPanel());
        heading.Put(Label(series?"系列补全":"关注作者",25,Ink,true));
        var sub=heading.Put(Label("",12,Muted).Gap(top:3));
        var tools=intro.Put(Row(),1);
        var bar=root.Docked(Columns(0,-1,0).Gap(0,0,12,14),Dock.Top);
        var tabs=bar.Put(Row());
        var filter=new TextBox{Text=at.Filter,MaxLength=160,Height=34,FontSize=13,Width=compact?140:182,ToolTip=series?"按作者或系列名筛选":"按作者或作品名筛选"};
        var controls=bar.Put(Row(),2);
        filter.Padding=new(9,1,7,1);
        controls.Put(FilterBox(filter,series?"筛选系列或作者":"筛选作者或作品"));
        var footer=root.Docked(Columns(-1,0).Gap(0,12,12,0),Dock.Bottom);
        var status=footer.Put(Label("",12,Muted));
        var count=footer.Put(Label("",12,Quiet).Gap(10),1);
        var stage=root.Put(new Grid());
        var viewer=scroll=stage.Put(Scroll(new Grid()));
        viewer.Padding=new(0,0,12,0);
        var empty=stage.Put(new ContentControl{VerticalContentAlignment=VerticalAlignment.Center,HorizontalContentAlignment=HorizontalAlignment.Center});
        string[] modes=series?["待补系列","有其他版本","待核对","全部系列","已忽略"]:["全部作者","未读新作"];
        if(!modes.Contains(at.Section))at.Section=modes[0];
        var list=new List<Func<FrameworkElement>>();
        var keys=new List<(int owner,int book)>();
        var tiles=new Tiles(viewer,0,0,10,_=>series?119:100,(i,w)=>list[i]());
        viewer.Content=tiles;
        (bool Checking,bool Enabled,bool Paused,bool Available)? previous=null;
        void BuildTools(bool paused,bool available)
        {
            tools.Children.Clear();
            var auto=tools.Put(ActionButton(AutomaticFor(section)?"自动检查已开":"自动检查已关",()=>AutomaticChecks(section,!AutomaticFor(section)),
                AutomaticFor(section)?"check":"time",active:AutomaticFor(section)).Gap(right:8));
            auto.ToolTip=series?"自动检查已收藏系列 · 单击切换":"自动检查关注作者 · 单击切换";
            if(Active())
                tools.Put(ActionButton("暂停检查", ()=>PauseTracking(section),outline:true));
            else
            {
                var scan=tools.Put(ActionButton(paused?"继续检查":series?"检查收藏":"检查新作",()=>CheckUpdates(at.Route.Area),"reload",true));
                scan.IsEnabled=available;
                ToolTipService.SetShowOnDisabled(scan,true);
                scan.ToolTip=!available?(Pref.Offline?"请先关闭离线模式":Desk.Disabled(Lookup(section))?"请在设置中允许此功能联网":series?"请先在我的收藏中连接账号，或恢复已忽略的系列":"请先关注作者"):series?"按系列检查已收藏作品，不会修改官网收藏":"检查各作者目录，首次检查只记录当前作品";
            }
        }
        void RefreshStatus()
        {
            bool resume=PausedFor(section)||(series?Track.ResumeSeries:Track.ResumeArtists)!=default;
            bool available=!Pref.Offline&&!Desk.Disabled(Lookup(section))&&(series?availablePlans.Length>0:Track.Artists.Count>0);
            var key=(Active(),AutomaticFor(section),resume,available);
            if(previous!=key){previous=key;BuildTools(resume,available);}
            status.Text=Pref.Offline?"离线模式 · 显示本机记录":
                Desk.Disabled(Lookup(section))?"此功能的联网开关已关闭，可在设置中开启":
                TrackingStatus!=""?TrackingStatus:PausedFor(section)?"检查已暂停，明天自动恢复":
                series?$"按作者和标题归并 · 已检查 {availablePlans.Count(p=>p.Checked!=default):N0} / {availablePlans.Length:N0} 个系列":
                pendingFollows.Count>0?"正在记录作者的现有作品…":"首次关注记录当前作品，之后有新作会在这里提示";
            status.ToolTip=status.Text;
        }
        void SwitchMode(string mode)
        {
            at.Section=mode;at.Offset=0;viewer.ScrollToTop();Rebuild();
        }
        void Rebuild(bool preserve=false)
        {
            var first=tiles.FirstVisible;
            var anchor=preserve && first>0 && first<keys.Count ? keys[first] : default;
            double y=viewer.VerticalOffset;
            tabs.Children.Clear();
            var unread=Track.Artists.Values.Sum(a=>a.Unread.Length);
            int due=Overview.Count(p=>p.Needed.Length!=0);
            int review=Overview.Count(p=>p.Reviews>0||p.Missing!="");
            int versions=Overview.Count(p=>p.Versions>0||p.Collections>0);
            sub.Text=series?$"已收藏 {Desk.FavoriteCount:N0} 本  ·  {due:N0} 个系列可补 {missingTotal:N0} 本  ·  {review:N0} 个系列待核对":
                $"已关注 {Track.Artists.Count:N0} 位作者  ·  {unread:N0} 本新作  ·  仅保存在本机";
            sub.ToolTip=sub.Text;
            foreach(string name in modes)
            {
                int n=name switch
                {
                    "待补系列"=>due,"有其他版本"=>versions,"待核对"=>review,"全部系列"=>availablePlans.Length,
                    "已忽略"=>mutedPlans.Length,"全部作者"=>Track.Artists.Count,"未读新作"=>unread,_=>0
                };
                var button=tabs.Put(ActionButton(name,()=>SwitchMode(name),active:at.Section==name).Gap(right:3));
                button.Padding=new(compact?9:12,6,compact?9:12,6);
                if(n>0&&button.Content is Panel line&&(!compact||name is "待补系列" or "待核对" or "未读新作"))
                    line.Put(Label(Count(n),11,at.Section==name?Primary:Muted,true).Gap(left:6));
            }
            list.Clear();keys.Clear();
            at.Filter=filter.Text.Trim();
            bool Matches(string s)=>s.Contains(at.Filter,StringComparison.OrdinalIgnoreCase);
            if(series)
            {
                var pages=Overview.ToDictionary(p=>p.Seed.Id);
                IEnumerable<SeriesPlan> plans=at.Section=="已忽略"?mutedPlans:availablePlans;
                var selected=plans.Select(p=>(Plan:p,Page:pages.GetValueOrDefault(p.Seed.Id)))
                    .Where(entry=>at.Section!="待补系列"||entry.Page?.Needed.Length>0)
                    .Where(entry=>at.Section!="有其他版本"||entry.Page?.Versions>0||entry.Page?.Collections>0)
                    .Where(entry=>at.Section!="待核对"||entry.Page?.Reviews>0||entry.Page?.Missing.Length>0)
                    .Where(entry=>Matches(entry.Plan.Seed.Title)||Matches(entry.Plan.Seed.Artist)||entry.Plan.Seed.Headings.Any(Matches))
                    .OrderByDescending(entry=>entry.Page?.Needed.Length??0)
                    .ThenByDescending(entry=>entry.Page?.Gaps.Length??0)
                    .ThenByDescending(entry=>entry.Page?.Versions??0);
                foreach(var item in selected)
                {
                    keys.Add((item.Plan.Seed.Id,0));
                    list.Add(()=>CompletionRow(item.Plan,item.Page,at.Section,ct));
                }
            }
            else foreach(var watch in Track.Artists.Values.OrderByDescending(w=>w.Unread.Length>0).ThenByDescending(w=>w.Added))
            {
                if(at.Section=="未读新作")
                {
                    foreach(var card in watch.Latest.Where(c=>watch.Unread.Contains(c.Id)&&(Matches(c.Title)||Matches(watch.Artist.Name))))
                    {
                        keys.Add((watch.Artist.Id,card.Id));
                        list.Add(()=>UpdateRow(watch,card,ct));
                    }
                }
                else if(Matches(watch.Artist.Name)||watch.Latest.Any(c=>Matches(c.Title)))
                {
                    keys.Add((watch.Artist.Id,0));
                    list.Add(()=>ArtistRow(watch,ct,()=>{
                        filter.Text=watch.Artist.Name;SwitchMode("未读新作");
                    }));
                }
            }
            count.Text=$"{list.Count:N0} "+(series?"个系列":at.Section=="未读新作"?"本新作":"位作者");
            viewer.Visible(list.Count!=0);empty.Visible(list.Count==0);
            if(list.Count==0)
            {
                empty.Content=filter.Text.Length!=0?Empty("未找到匹配项","换个名称试试，或清除筛选。","清除筛选",filter.Clear,"filter"):
                    !series&&Track.Artists.Count==0?Empty("从喜欢的作者开始","在作者分类或作品详情点「关注」，就能在这里查看更新。","浏览作者",()=>Go(new(Area.Index,Caption:"artist")),"user"):
                    !series?Empty("新作都看过了","有新作品时，这里会显示未读条目。","全部作者",()=>SwitchMode(modes[0]),"check"):
                    Desk.Syncing&&Desk.FavoriteCount==0?Empty("正在读取官网收藏","首次检查完成后，会自动列出可补的系列。","查看读取进度",()=>Go(new(Area.Collection)),"heart"):
                    Desk.FavoriteCount==0?Empty("先打开我的收藏","补全会从已收藏的作品出发，查找同系列的续集、番外和其他版本。","前往我的收藏",()=>Go(new(Area.Collection)),"heart"):
                    at.Section=="待核对"?Empty("没有待核对的系列","编号断档、资料不全或疑似同系列的作品会在这里列出。","全部系列",()=>SwitchMode("全部系列"),"check"):
                    at.Section=="有其他版本"?Empty("暂无其他版本","联网检查后，新找到的译本和修订版会列在这里。","全部系列",()=>SwitchMode("全部系列"),"books"):
                    at.Section=="已忽略"?Empty("暂无忽略的系列","可在这里恢复对某个系列的检查。","全部系列",()=>SwitchMode("全部系列"),"layers"):
                    at.Section=="全部系列"?Empty("暂无可检查的系列","打开我的收藏可自动读取作品，也可在更多操作中补全作者信息，或查看已忽略的系列。","我的收藏",()=>Go(new(Area.Collection)),"books"):
                    review>0?Empty("目前没有确定的待补项",$"有 {review} 个系列的分集信息需要核对，未加入一键补全。","查看待核对",()=>SwitchMode("待核对"),"books"):
                    Empty(Active()?"正在查找同系列作品":"目前没有待补提示","查看全部系列，可以核对同一集的不同版本和不确定的结果。","全部系列",()=>SwitchMode("全部系列"),"layers");
            }
            tiles.Refresh(list.Count);
            if (anchor!=default && keys.IndexOf(anchor) is int index && index>=0 && first!=index)
                viewer.ScrollToVerticalOffset(Math.Max(0,y+tiles.RowTop(index)-tiles.RowTop(first)));
            RefreshStatus();
        }
        var pending=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(80)};
        bool redrawPending=false;
        void Update(bool redraw)
        {
            if (ct.IsCancellationRequested) return;
            redrawPending|=redraw;
            if (Mouse.LeftButton==MouseButtonState.Pressed && (root.IsMouseOver || root.IsMouseCaptureWithin))
            { pending.Start();return; }
            pending.Stop();
            if(redrawPending){redrawPending=false;Rebuild(true);}else RefreshStatus();
        }
        pending.Tick+=(_,_)=>Update(false);
        ct.Register(pending.Stop);
        trackingChanged=Update;
        filter.TextChanged+=(_,_)=>{viewer.ScrollToTop();Rebuild();};
        Rebuild();Body.Content=root;UpdateCounts();
        await Dispatcher.Yield(DispatcherPriority.ContextIdle);
        if(!ct.IsCancellationRequested)viewer.ScrollToVerticalOffset(at.Offset);
    }
}
