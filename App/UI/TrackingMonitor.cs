using System.Windows.Threading;
using NativeShelf.Bookshelf;
using static NativeShelf.UI.Elements;
using Card=NativeShelf.Core.Card;

namespace NativeShelf.UI;

public partial class Shell
{
    readonly DispatcherTimer trackingTimer = new(DispatcherPriority.Background);
    readonly Dictionary<int,CancellationTokenSource> pendingFollows=[];
    sealed class Sweep(CancellationTokenSource stop,bool automatic)
    {
        internal readonly CancellationTokenSource Stop=stop;
        internal readonly bool Automatic=automatic;
        internal Task Task=Task.CompletedTask;
    }
    readonly Dictionary<Area,Sweep> sweeps=[];
    readonly Dictionary<Area,string> checkStatus=[];
    internal Task TrackingJob => Task.WhenAll(sweeps.Values.Select(s=>s.Task));
    internal bool Checking => sweeps.Count!=0;
    internal string TrackingStatus => checkStatus.GetValueOrDefault(Route.Area==Area.Following?Area.Following:Area.Completion,"");
    static Feature Lookup(Area area)=>area==Area.Following?Feature.Authors:Feature.Series;
    static Feature AutoLookup(Area area)=>area==Area.Following?Feature.AutoAuthors:Feature.AutoSeries;
    bool AutomaticFor(Area area)=>Track.Automatic&&!Desk.Disabled(AutoLookup(area));
    bool PausedFor(Area area)=>(area==Area.Following?Track.PausedAuthors:Track.PausedSeries)>Now;
    internal SeriesPage[] Overview { get; private set; }=[];
    SeriesPlan[] availablePlans=[],mutedPlans=[];
    TrackingState Track=>Desk.Books.Tracking;
    Action<bool>? trackingChanged;
    bool trackingStarted;
    int revision,overviewRevision=-1;
    readonly Dictionary<(bool artist,int id),DateTimeOffset> deferredChecks=[];
    bool SweepDue(bool artist,int id)=>!deferredChecks.TryGetValue((artist,id),out var until)||until<=Now;
    int TrackingCount => missingTotal+Track.Artists.Values.Sum(w=>w.Unread.Length);
    int missingTotal;
    static DateTimeOffset Now=>DateTimeOffset.UtcNow;
    static string AsOf(DateTimeOffset time)=>time==default?"尚未检查":time.ToLocalTime().ToString("MM-dd HH:mm")+" 检查";
    internal void StartTrackingTimer(int firstDelay=16)
    {
        if(trackingStarted)return;
        trackingStarted=true;
        trackingTimer.Tick+=(_,_)=>{
            trackingTimer.Stop();
            if(Checking||disposed)return;
            if(Desk.ReceivingPackage||Desk.EditingFavorites||Desk.QueueLoading||ReadingBusy||WindowState==WindowState.Minimized)
            { ScheduleTracking(45);return; }
            if(!Track.Automatic||Pref.Offline)
            {
                if(overviewRevision!=revision) _=LocalOverview();
                return;
            }
            if(Api.Http.Rates.Remaining>TimeSpan.Zero)
            { ScheduleTracking(90);return; }
            CheckUpdates();
        };
        ScheduleTracking(firstDelay);
    }
    void ScheduleTracking(int seconds)
    {
        if(!trackingStarted||disposed||closing.IsCancellationRequested)return;
        trackingTimer.Stop();
        trackingTimer.Interval=TimeSpan.FromSeconds(seconds);
        trackingTimer.Start();
    }
    void ChangeTrackingStatus(string text,Area area=Area.Following)
    {
        checkStatus[area]=text;
        trackingChanged?.Invoke(false);
    }
    void TrackingUpdate(bool redraw=true)
    {
        if(disposed||closing.IsCancellationRequested)return;
        UpdateCounts();trackingChanged?.Invoke(redraw);
    }
    void InvalidateSeries()
    {
        revision++;missingTotal=0;
        // RunChecks snapshots each batch and rechecks membership before
        // saving a result. A heart click must not cancel an unrelated scan.
        if(!Checking){checkStatus.Clear();ScheduleTracking(8);}
    }
    void CancelPublicTasks()
    {
        foreach(var job in sweeps.Values.ToArray())job.Stop.Cancel();
        foreach(var pending in pendingFollows.Values.ToArray())pending.Cancel();
        ScheduleTracking(10);
    }
    void AutomaticChecks(Area area,bool value)
    {
        if(!Track.Automatic)Pref.DisabledNetwork|=Feature.AutoAuthors|Feature.AutoSeries;
        var flag=AutoLookup(area);
        Pref.DisabledNetwork=value?Pref.DisabledNetwork&~flag:Pref.DisabledNetwork|flag;
        Track.Automatic=!Desk.Disabled(Feature.AutoAuthors)||!Desk.Disabled(Feature.AutoSeries);
        if(!value&&sweeps.TryGetValue(area,out var job)&&job.Automatic)job.Stop.Cancel();
        if(value)
        {
            if(area==Area.Following)Track.PausedAuthors=default;else Track.PausedSeries=default;
            ScheduleTracking(3);
        }
        Desk.SaveTracking();SavePreferences();TrackingUpdate(false);
    }
    async Task LocalOverview()
    {
        try {await AnalyzeShelf(closing.Token); TrackingUpdate();}
        catch(OperationCanceledException) { }
        catch(Exception e) {if(!disposed)ChangeTrackingStatus(UserError.Explain(e),Area.Completion);}
    }
    async Task AnalyzeShelf(CancellationToken ct)
    {
        int start=revision;
        var db=Desk.Books;
        var snap=Desk.CaptureSeries();
        var (plans,suppressed,groups)=await Task.Run(()=>
        {
            var local=new SeriesCatalog(snap,ct);
            var pages=local.Summaries(ct).OrderByDescending(p=>p.Needed.Length)
                .ThenByDescending(p=>p.Gaps.Length).ThenByDescending(p=>p.Checked).ToArray();
            return (local.Plans.Where(p=>!local.Muted(p)).ToArray(),local.Plans.Where(local.Muted).ToArray(),pages);
        },ct);
        ct.ThrowIfCancellationRequested();
        if(start!=revision||!ReferenceEquals(db,Desk.Books))return;
        availablePlans=plans;mutedPlans=suppressed;Overview=groups;
        missingTotal=Overview.SelectMany(page=>page.Needed).Select(hit=>hit.Id).Distinct().Count();
        overviewRevision=start;
    }

    static Route TagRoute(Tag tag)=>new(Area.Tag,Id:tag.Id,Caption:tag.Name,TagType:tag.Type);
    Tag? AuthorFor(Route route)
    {
        if(route.Area!=Area.Tag||route.Id<1)return null;
        if(Track.Artists.TryGetValue(route.Id,out var known))return known.Artist;
        if(Desk.Books.Labels.TryGetValue(route.Id,out var label)&&label.Type=="artist")
            return new(route.Id,label.Type,label.Name);
        return route.TagType=="artist"&&route.Caption.Length!=0?new(route.Id,"artist",route.Caption):null;
    }
    SeriesBook SeriesOrigin(Card card)=>Desk.Books.Items.TryGetValue(card.Id,out var item)
        && !string.IsNullOrWhiteSpace(item.Title)?SeriesBook.From(item,Desk.Books.Labels):SeriesBook.From(card,Desk.Books.Labels);
    void FindSeries(SeriesBook source,string section="全部")=>Go(new(Area.Series,Id:source.Id),origin:source,section:section);
    Button FollowButton(Tag artist,bool small=false)
    {
        var b=Control("",null);
        void Draw()
        {
            bool watching=Track.Artists.ContainsKey(artist.Id);
            var row=Row();
            row.Put(Icon(watching?"check":"plus",Primary,small?13:16).Gap(right:4));
            row.Put(Label(watching?"已关注":small?"关注":"关注作者",small?12:13,Primary,true));
            b.Content=row;
            b.ToolTip=(watching?"取消关注 ":"关注作者 ")+artist.Name;
            System.Windows.Automation.AutomationProperties.SetName(b,b.ToolTip.ToString()!);
            b.Padding=small?new(8,4,8,4):new(12,7,12,7);
            b.Background=Paint(watching?Pale:Tint);
        }
        Draw();
        b.Click+=(_,_)=>{ToggleFollow(artist);Draw();};
        return b;
    }
    internal void ToggleFollow(Tag artist)
    {
        if(Track.Artists.Remove(artist.Id))
        {
            if(pendingFollows.Remove(artist.Id,out var old))old.Cancel();
            Desk.SaveTracking();TrackingUpdate();Note("已取消关注 "+artist.Name);return;
        }
        var watch=ArtistWatch.Create(artist,Now);
        Track.Artists.Add(artist.Id,watch);Desk.SaveTracking();TrackingUpdate();
        Note("已关注 "+artist.Name+" · 在「关注作者」查看新作");
        if(!Pref.Offline&&!Desk.Disabled(Feature.Authors))_=FirstLook(watch);
    }
    async Task FirstLook(ArtistWatch watch)
    {
        int id=watch.Artist.Id;
        using var work=CancellationTokenSource.CreateLinkedTokenSource(closing.Token);
        pendingFollows[id]=work;
        var target=Track;
        try
        {
            using var traffic=NetworkScope.Enter(Feature.Authors);
            var fresh=await new TrackingClient(Api.Http,true).CheckArtist(watch,work.Token);
            work.Token.ThrowIfCancellationRequested();
            if(target!=Track||Track.Artists.GetValueOrDefault(id)!=watch)return;
            Track.Artists[id]=fresh;Desk.SaveTracking();TrackingUpdate();
        }
        catch(OperationCanceledException) { }
        catch(Exception e)
        {
            if(!work.IsCancellationRequested)
                ChangeTrackingStatus("关注已保存 · "+UserError.Explain(e));
        }
        finally
        {
            if(pendingFollows.GetValueOrDefault(id)==work)pendingFollows.Remove(id);
            if(!work.IsCancellationRequested)TrackingUpdate(false);
        }
    }
    internal void ReadArtist(int id,int book=0)
    {
        if(!Track.Artists.TryGetValue(id,out var watch)||watch.Unread.Length==0)return;
        Track.Artists[id]=watch with {Unread=book==0?[]:watch.Unread.Where(i=>i!=book).ToArray()};
        Desk.SaveTracking();TrackingUpdate();
    }
    internal void PauseTracking(Area area)
    {
        if(!sweeps.TryGetValue(area,out var job))return;
        if(area==Area.Following)Track.PausedAuthors=Now.AddDays(1);else Track.PausedSeries=Now.AddDays(1);
        job.Stop.Cancel(); Desk.SaveTracking();
    }
    internal void CheckUpdates(Area? section=null)
    {
        if(disposed||closing.IsCancellationRequested)return;
        if(Pref.Offline){Note("离线模式下可查看上次检查结果");return;}
        bool automatic=section==null;
        foreach(var area in new[]{Area.Following,Area.Completion})
        {
            if(!automatic&&section!=area || sweeps.ContainsKey(area) || Desk.Disabled(Lookup(area)))continue;
            if(automatic&&(!AutomaticFor(area)||PausedFor(area)))continue;
            if(automatic&&area==Area.Following&&Track.Artists.Count==0)continue;
            var job=new Sweep(CancellationTokenSource.CreateLinkedTokenSource(closing.Token),automatic);
            sweeps[area]=job;
            job.Task=RunChecks(area,job);
        }
        if(!Checking)ScheduleTracking(90);
    }
}
