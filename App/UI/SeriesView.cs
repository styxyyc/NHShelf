using System.Windows.Threading;
using NativeShelf.Bookshelf;
using static NativeShelf.UI.Elements;

namespace NativeShelf.UI;

public partial class Shell
{
    Action<SeriesPage,string?>? updateSeries;
    Func<Task>? refreshSeriesMarks;

    async Task RenderSeries(Place at,bool refresh,CancellationToken ct)
    {
        Desk.EnsureFavoriteIndex();
        var client=new TrackingClient(Api.Http);
        int id=at.Route.Id;
        int observed=revision;
        var snapshot=Desk.CaptureSeries();
        var catalog=await Task.Run(()=>new SeriesCatalog(snapshot,ct),ct);
        ct.ThrowIfCancellationRequested();
        var savedPlan=catalog.Plans.FirstOrDefault(p=>p.Members.Contains(id));
        if(!refresh&&at.Found==null&&snapshot.Reports.TryGetValue(id,out var cached)&&
            cached is {Detailed:true,Partial:false}&&cached.Checked<=DateTimeOffset.UtcNow&&
            DateTimeOffset.UtcNow-cached.Checked<TimeSpan.FromHours(6))at.Found=cached;
        var origin=at.Found?.Source??at.Origin??catalog.Find(id)?.Book;
        if(origin==null)
        {
            origin=await client.Source(id,ct);
            ct.ThrowIfCancellationRequested();
        }
        at.Origin=origin;
        var seed=new SeriesTitle(origin,snapshot.Rules);
        bool lookup=!Pref.Offline&&!Desk.Disabled(Feature.Series)&&(refresh||at.Found==null);
        string status="";
        SeriesPage Resolve(SeriesReport? found)=>found!=null?
            catalog.Resolve(new(found.Source,snapshot.Rules),found.Matches.Select(b=>new SeriesTitle(b,snapshot.Rules)),found.Checked,found.Partial):
            catalog.Resolve(seed,checkedAt:savedPlan?.Checked??default,partial:savedPlan?.Partial??false);
        async Task UpdateMarks()
        {
            try
            {
                int current=revision;
                var capture=Desk.CaptureSeries();
                var updated=await Task.Run(()=>new SeriesCatalog(capture,ct),ct);
                if(ct.IsCancellationRequested||current!=revision)return;
                catalog=updated;snapshot=capture;
                observed=current;
                updateSeries?.Invoke(Resolve(at.Found),null);
            }
            catch(OperationCanceledException) when(ct.IsCancellationRequested) { }
            catch(Exception error){if(!ct.IsCancellationRequested)Note(UserError.Explain(error));}
        }
        refreshSeriesMarks=UpdateMarks;
        var first=Resolve(at.Found);
        if(lookup)
        {
            DrawSeries(at,first,"正在检索公开目录…",true,ct);
            try
            {
                if(!seed.Searchable||Packages.IsPackage(origin.Info.Thumbnail)||origin.Labels.All(t=>t.Type!="artist")&&origin.Info.TagIds is not {Length:>0})
                    origin=await client.Source(id,ct);
                ct.ThrowIfCancellationRequested();
                var report=await client.Find(origin,snapshot.Rules,snapshot.Labels,true,ct);
                ct.ThrowIfCancellationRequested();
                at.Found=report;at.Origin=report.Source;
                if(report.Partial&&Api.Http.Rates.Remaining>TimeSpan.Zero)
                    status="保留部分结果 · "+RateGate.Limited(Api.Http.Rates.Remaining).Message;
                if(Desk.HasFavorite(id)&&!catalog.Muted(savedPlan??new(seed,[id],default,false)))
                {
                    KeepReport(report,savedPlan?.Members??[id],true);
                    Desk.SaveTracking();
                    _=LocalOverview();
                }
                // Apply the final report once after any simultaneous local edits.
            }
            catch(Exception e)when(!ct.IsCancellationRequested)
            {
                status="保留本机结果 · "+UserError.Explain(e);
            }
            ct.ThrowIfCancellationRequested();
            // A local edit may finish while the directory query is pending.
            if (observed!=revision) await UpdateMarks();
            ct.ThrowIfCancellationRequested();
            first=Resolve(at.Found);
        }
        if(Pref.Offline)status="离线模式 · 显示本机和上次检查结果";
        else if(Desk.Disabled(Feature.Series))status="系列查找已关闭 · 显示本机记录，可在设置的联网控制中开启";
        if (lookup && updateSeries!=null) updateSeries(first,status);
        else DrawSeries(at,first,status,false,ct);
        await Dispatcher.Yield(DispatcherPriority.ContextIdle);
    }

    void DrawSeries(Place at,SeriesPage page,string status,bool loading,CancellationToken ct)
    {
        var root=new DockPanel {Margin=new(26,14,16,14)};
        var head=root.Docked(Columns(0,-1,0).Gap(0,0,12,10),Dock.Top);
        head.Put(ActionButton("返回",()=>{if(current.Back.Count!=0)Travel(false);else Go(new(Area.Detail,Id:at.Route.Id),true);},"back"));
        head.Put(Label("同系列作品",15,Ink,true).Gap(9),1);
        var controls=head.Put(Row(),2);
        controls.Put(ActionButton("系列补全",()=>Go(new(Area.Completion)),"layers",outline:true).Gap(right:8));
        var lookupAgain=controls.Put(ActionButton("重新检索",Reload,"reload",outline:true));
        var summary=Columns(-1,0);
        var description=summary.Put(new StackPanel().Gap(3,0,7));
        var name=description.Put(SelectableLabel(page.Seed.Title,21,Ink,true));
        var descriptionLine=description.Put(SelectableLabel("",13,Muted).Gap(top:4));
        var batch=summary.Put(Row(),1);
        root.Docked(Box(summary,Pale,11,12).Gap(0,0,12,10),Dock.Top);
        var bar=root.Docked(Columns(-1,0).Gap(0,0,12,8),Dock.Top);
        var tabs=bar.Put(new WrapPanel {VerticalAlignment=VerticalAlignment.Center});
        var by=bar.Put(Row(),1);
        var foot=root.Docked(Columns(-1,0).Gap(0,10,12,0),Dock.Bottom);
        var tip=foot.Put(Label("",12,Muted));
        void Describe()
        {
            lookupAgain.IsEnabled=!loading&&!Pref.Offline&&!Desk.Disabled(Feature.Series);
            lookupAgain.ToolTip=loading?"正在检查公开目录":Pref.Offline?"关闭离线模式后可重新检索":Desk.Disabled(Feature.Series)?"可在设置中打开系列查找联网开关":"重新查询公开标题、作者和关联作品";
            ToolTipService.SetShowOnDisabled(lookupAgain,true);
            name.Text=page.Seed.Title;name.ToolTip=page.Seed.Book.Info.Title;
            var meta=new List<string>();
            if(page.Seed.Artist.Length!=0)meta.Add(page.Seed.Artist);
            meta.Add(page.OwnedParts==page.Owned?$"已收藏 {page.Owned} 本":$"已收藏 {page.Owned} 本（{page.OwnedParts} 集）");meta.Add($"待补 {page.Needed.Length} 本");meta.Add($"未收藏的其他版本 {page.Versions}");
            descriptionLine.Text=string.Join("   ·   ",meta);descriptionLine.ToolTip=descriptionLine.Text;
            by.Children.Clear();
            var author=page.Seed.Book.Labels.FirstOrDefault(t=>t.Type=="artist"&&t.Id>0);
            if(author!=null)
            {
                by.Put(ActionButton("作者作品",()=>Go(TagRoute(author)),"user").Gap(right:5));
                by.Put(FollowButton(author,compact));
            }
            var hints=new List<string>();
            if(page.Missing.Length>0)hints.Add(page.Missing);
            if(status!="")hints.Add(status);
            else
            {
                if(page.Partial)hints.Add("只查到部分结果");
                if(page.Checked!=default)hints.Add(AsOf(page.Checked));
                hints.Add(page.Items.Length==1?"暂未找到同系列的其他作品，可到作者目录继续查找":"已收藏版本全部显示 · 待补每集选一版");
            }
            tip.Text=string.Join("  ·  ",hints);tip.ToolTip=tip.Text;
        }
        var count=foot.Put(Label("",12,Quiet).Gap(left:10),1);
        var stage=root.Put(new Grid());
        var viewer=scroll=stage.Put(Scroll(new Grid()));
        viewer.Padding=new(0,0,12,0);
        var empty=stage.Put(new ContentControl{VerticalContentAlignment=VerticalAlignment.Center,HorizontalContentAlignment=HorizontalAlignment.Center});
        SeriesRow[] visible=[];
        string[] modes=["全部","已收藏","待补","其他版本","合集","待核对","已忽略"];
        if(!modes.Contains(at.Section))at.Section="全部";
        SeriesHit[] ReadyToPick()
        {
            var covered=page.Items.Where(h=>h.Kind is not (Relation.Possible or Relation.Collection)
                &&(h.Local||Picked(h.Id)||Desk.HasFavorite(h.Id)||Desk.InQueue(h.Id)))
                .Select(h=>h.Group).ToHashSet();
            return page.Needed.Where(h=>!covered.Contains(h.Group)&&Desk.Eligible(h.Id)).ToArray();
        }
        void UpdateBatch()
        {
            batch.Children.Clear();
            var add=ReadyToPick();
            if(add.Length!=0)
            {
                var bulk=batch.Put(ActionButton($"待补 {add.Length} 本加入已选",()=>
                {
                    var selected=Desk.SelectSeries(ReadyToPick().Select(h=>h.Book));
                    UpdateSelected();RefreshRows();Note($"已选 {selected} 本 · 可在已选清单确认下载");
                },"plus",true));
                bulk.ToolTip="只选每集的一个版本，跳过已选、已收藏、已下载及队列中的作品";
                bulk.IsEnabled=!loading;
            }
            else if(page.Items.Any(h=>Picked(h.Id)))
                batch.Put(ActionButton("查看已选",Selections,"check",true));
            else if(page.Items.Any(h=>Desk.InQueue(h.Id)))
                batch.Put(ActionButton("查看队列",()=>LibraryPage(4),"download",outline:true));
        }
        Tiles? tiles=null;
        void RefreshRows()
        {
            tabs.Children.Clear();
            foreach(string label in modes)
            {
                var action=tabs.Put(ActionButton(label,()=>{at.Section=label;viewer.ScrollToTop();RefreshRows();},active:at.Section==label).Gap(right:4));
                if(label=="其他版本")action.ToolTip="尚未收藏的同集译本和其他版本";
                action.Padding=compact?new(6,6,6,6):new(9,6,9,6);
                if(action.Content is Panel line)
                {
                    int n=label switch
                    {
                        "已收藏"=>page.Owned,"待补"=>page.Needed.Length,"其他版本"=>page.Versions,
                        "合集"=>page.Collections,
                        "已忽略"=>page.Items.Count(h=>h.Hidden),"待核对"=>page.Reviews,_=>0
                    };
                    if(n!=0&&(!compact||label is "已收藏" or "待补"))line.Put(Label(n.ToString(),11,at.Section==label?Primary:Muted,true).Gap(left:5));
                }
            }
            visible=GroupSeries(page,at);
            int entries=visible.Count(v=>!v.Child);
            count.Text=at.Section is "全部" or "待补"?$"{entries:N0} 组 · {visible.Sum(r=>r.Child?0:r.Versions.Length)} 本":$"共 {visible.Length:N0} 本";
            empty.Visible(visible.Length==0);viewer.Visible(visible.Length>0);
            if(visible.Length==0)
                empty.Content=Empty("当前分类没有结果",loading?"正在检查公开目录。":"可返回全部作品，或在联网后重新检索。","全部作品",()=>{at.Section="全部";RefreshRows();},"books");
            UpdateBatch();tiles?.Refresh(visible.Length);
        }
        tiles=new Tiles(viewer,0,0,8,_=>108,(i,w)=>SeriesItem(visible[i],page,at,loading,ct,RefreshRows));
        viewer.Content=tiles;
        SeriesPage? queued=null;
        string? notice=null;
        var defer=new DispatcherTimer { Interval=TimeSpan.FromMilliseconds(75) };
        void Apply()
        {
            if (ct.IsCancellationRequested||queued==null){defer.Stop();return;}
            if(Mouse.LeftButton==MouseButtonState.Pressed && (root.IsMouseOver || root.IsMouseCaptureWithin))
            { defer.Start();return; }
            defer.Stop();
            int first=tiles.FirstVisible;
            int anchor=first>0 && first<visible.Length ? visible[first].Hit.Id : 0;
            double y=viewer.VerticalOffset;
            page=queued;queued=null;
            if(notice!=null){status=notice;notice=null;loading=false;}
            Describe();RefreshRows();
            int index=Array.FindIndex(visible,h=>h.Hit.Id==anchor);
            if(index>=0 && index!=first)viewer.ScrollToVerticalOffset(Math.Max(0,y+tiles.RowTop(index)-tiles.RowTop(first)));
        }
        defer.Tick+=(_,_)=>Apply();
        ct.Register(defer.Stop);
        updateSeries=(result,message)=>{queued=result;if(message!=null)notice=message;Apply();};
        Describe();RefreshRows();Body.Content=root;
        if(at.Offset>0)viewer.Loaded+=(_,_)=>viewer.ScrollToVerticalOffset(at.Offset);
    }
}
