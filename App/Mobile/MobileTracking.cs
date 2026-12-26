using NativeShelf.Bookshelf;
using NativeShelf.Mobile;

namespace NativeShelf.UI;

public partial class Shell
{
    object MobileFollowing(MobileCatalog cache,MobileRequest r)
    {
        const int size=20;
        var found=Track.Artists.Values.Where(w=>(r.View!="unread"||w.Unread.Length>0)&&
            (w.Artist.Name.Contains(r.Query,StringComparison.OrdinalIgnoreCase)||
            w.Latest.Any(c=>c.Title.Contains(r.Query,StringComparison.OrdinalIgnoreCase))))
            .OrderByDescending(w=>w.Unread.Length).ThenByDescending(w=>w.Added).ToArray();
        return new
        {
            items=found.Skip((r.Page-1)*size).Take(size).Select(w=>new
            {
                artist=MobileTag(cache,w.Artist),w.Unread,w.Checked,
                items=w.Latest.Where(c=>r.View!="unread"||w.Unread.Contains(c.Id)).Take(r.View=="unread"?120:6)
                    .Select(c=>MobileItem(cache,c)).ToArray()
            }).ToArray(),total=found.Length,page=r.Page,pages=(found.Length+size-1)/size,
            busy=sweeps.ContainsKey(Area.Following)||pendingFollows.Count>0,
            status=MobileHost.SafeMessage(checkStatus.GetValueOrDefault(Area.Following))
        };
    }
    async Task<object> MobileCompletion(MobileCatalog cache,MobileRequest r,CancellationToken ct)
    {
        Desk.EnsureFavoriteIndex();
        if(overviewRevision!=revision||r.Refresh)await AnalyzeShelf(ct);
        ct.ThrowIfCancellationRequested();
        const int size=30;
        var pages=Overview.ToDictionary(p=>p.Seed.Id);
        var found=(r.View=="muted"?mutedPlans:availablePlans).Select(plan=>(plan,page:pages.GetValueOrDefault(plan.Seed.Id)))
            .Where(row=>r.View switch
            {
                "needed"=>row.page?.Needed.Length>0,
                "versions"=>row.page?.Versions>0||row.page?.Collections>0,
                "review"=>row.page?.Reviews>0||row.page?.Missing.Length>0,
                _=>true
            })
            .Where(e=>e.plan.Seed.Title.Contains(r.Query,StringComparison.OrdinalIgnoreCase)
                ||e.plan.Seed.Artist.Contains(r.Query,StringComparison.OrdinalIgnoreCase)
                ||e.plan.Seed.Headings.Any(h=>h.Contains(r.Query,StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(row=>row.page?.Needed.Length??0).ThenByDescending(row=>row.page?.Gaps.Length??0).ToArray();
        return new
        {
            items=found.Skip((r.Page-1)*size).Take(size).Select(e=>new
            {
                item=MobileItem(cache,e.plan.Seed.Book.Info,true,e.plan.Seed.Book.Labels),
                e.plan.Seed.Title,e.plan.Seed.Artist,e.plan.Checked,e.plan.Partial,
                owned=e.page?.Owned??e.plan.Members.Length,needed=e.page?.Needed.Length??0,
                versions=e.page?.Versions??0,collections=e.page?.Collections??0,
                review=e.page?.Reviews??0,missing=e.page?.Missing??""
            }).ToArray(),total=found.Length,pages=(found.Length+size-1)/size,page=r.Page,missingTotal,
            busy=sweeps.ContainsKey(Area.Completion)||Desk.Syncing,status=MobileHost.SafeMessage(checkStatus.GetValueOrDefault(Area.Completion))
        };
    }
    async Task<(SeriesPage Page,string Status)> MobileSeries(MobileCatalog cache,int id,bool refresh,bool readOnly,CancellationToken ct)
    {
        if(!readOnly)Desk.EnsureFavoriteIndex();
        var snap=Desk.CaptureSeries();
        var catalog=await Task.Run(()=>new SeriesCatalog(snap,ct),ct);
        ct.ThrowIfCancellationRequested();
        var plan=catalog.Plans.FirstOrDefault(p=>p.Members.Contains(id));
        var report=cache.Report(id)??snap.Reports.GetValueOrDefault(id);
        SeriesBook? origin=report?.Source??catalog.Find(id)?.Book;
        if(origin==null&&cache.Card(id) is {} info)origin=SeriesOrigin(info);
        bool offline=Pref.Offline||Desk.Disabled(Feature.Series);
        bool fresh=report is {Detailed:true,Partial:false} && report.Checked<=Now && Now-report.Checked<TimeSpan.FromHours(6);
        string status=Pref.Offline?"离线模式 · 本机记录":Desk.Disabled(Feature.Series)?"系列查找已关闭 · 本机记录":"";
        if(!offline&&!readOnly&&(refresh||!fresh))
        {
            var client=new TrackingClient(Api.Http);
            try
            {
                if(origin==null||!new SeriesTitle(origin,snap.Rules).Searchable||
                    origin.Labels.All(t=>t.Type!="artist")&&origin.Info.TagIds is not {Length:>0})
                    origin=await client.Source(id,ct);
                ct.ThrowIfCancellationRequested();
                report=await client.Find(origin,snap.Rules,snap.Labels,true,ct);
                ct.ThrowIfCancellationRequested();
                cache.Keep(report);
                if(Desk.HasFavorite(id)&&!catalog.Muted(plan??new(new(origin,snap.Rules),[id],default,false)))
                {
                    KeepReport(report,plan?.Members??[id],true);
                    Desk.SaveTracking();
                }
                snap=Desk.CaptureSeries();
                catalog=await Task.Run(()=>new SeriesCatalog(snap,ct),ct);
            }
            catch(Exception e)when(!ct.IsCancellationRequested&&origin!=null)
            {status="保留本机结果 · "+MobileHost.SafeMessage(UserError.Explain(e));}
        }
        ct.ThrowIfCancellationRequested();
        if(origin==null)throw new UserError("本机还没有这本的资料，请联网后再试。");
        var page=await Task.Run(()=>report==null?
            catalog.Resolve(new(origin,snap.Rules),checkedAt:plan?.Checked??default,partial:plan?.Partial??false):
            catalog.Resolve(new(report.Source,snap.Rules),report.Matches.Select(b=>new SeriesTitle(b,snap.Rules)),report.Checked,report.Partial),ct);
        ct.ThrowIfCancellationRequested();
        return (page,status);
    }
    async Task<object> MobileTracking(MobileCatalog cache,MobileRequest r,CancellationToken ct)
    {
        switch(r.Op)
        {
            case "follow":
            {
                var tag=Track.Artists.GetValueOrDefault(r.Id)?.Artist??cache.Artist(r.Id)??AuthorFor(new(Area.Tag,Id:r.Id));
                if(tag==null||tag.Id<=0)throw new UserError("请在作者目录或作品详情重新选择。");
                if(!r.On)r.Confirmed();
                if(Track.Artists.ContainsKey(r.Id)!=r.On)ToggleFollow(tag);
                return new {following=Track.Artists.ContainsKey(r.Id)};
            }
            case "readArtist":
                ReadArtist(r.Id,r.Ref);return new {ok=true};
            case "following":return MobileFollowing(cache,r);
            case "check":
                var area=r.View=="following"?Area.Following:Area.Completion;
                if(r.On)
                {
                    if(Pref.Offline||Desk.Disabled(Lookup(area)))throw new UserError("请先在联网控制中开启此功能。");
                    CheckUpdates(area);
                }
                else PauseTracking(area);
                return new {busy=sweeps.ContainsKey(area)};
            case "completion":return await MobileCompletion(cache,r,ct);
            case "seriesEdit" when r.View=="mute":
                if(overviewRevision!=revision)await AnalyzeShelf(ct);
                ct.ThrowIfCancellationRequested();
                var plan=availablePlans.Concat(mutedPlans).FirstOrDefault(p=>p.Members.Contains(r.Id))??throw new UserError("请刷新系列列表。");
                MuteSeries(plan,r.On);return new {ok=true};
        }
        var (page,status)=await MobileSeries(cache,r.SiteId(),r.Refresh,r.Op=="seriesEdit",ct);
        if(r.Op=="seriesEdit")
        {
            if(r.View=="select")
            {
                var count=Desk.SelectSeries(page.Needed.Select(h=>h.Book));
                revision++;RefreshSeriesChoices();
                return new {changed=count};
            }
            var target=page.Items.FirstOrDefault(h=>h.Id==r.Ref)??throw new UserError("系列记录已更新，请重新查找。");
            var choices=Track.Choices.Capture();
            switch(r.View)
            {
                case "hide" when target.Kind!=Relation.Source:
                    if(r.On)Track.Hidden.Add(target.Id);else Track.Hidden.Remove(target.Id);break;
                case "prefer":
                    var versions=page.Items.Where(h=>h.Group==target.Group&&!h.Hidden).ToArray();
                    if(r.On&&(target.Hidden||versions.Length<2||versions.Any(v=>v.Saved||v.Kind==Relation.Source)))
                        throw new UserError("已有收藏或没有可选择的其他版本。");
                    choices.Prefer(versions.Select(v=>v.Id),r.On?target.Id:0);break;
                case "same":case "separate":
                    if(!CanCorrect(page,target))throw new UserError("无法更改此分集关系。");
                    choices.Corrections[target.Id]=new(page.Seed.Id,r.View=="same");break;
                case "undo":choices.Corrections.Remove(target.Id);break;
                default:throw new UserError("无法修改这条系列记录。");
            }
            Track.Choices=choices;Desk.SaveTracking();revision++;RefreshSeriesChoices();
            return new {ok=true};
        }
        return new
        {
            page.Seed.Id,page.Seed.Title,page.Seed.Artist,page.Owned,needed=page.Needed.Length,page.Versions,page.Collections,
            page.Reviews,page.Missing,page.Gaps,page.Partial,page.Checked,status,
            artists=page.Seed.Book.Labels.Where(t=>t.Type=="artist"&&t.Id>0).Select(t=>MobileTag(cache,t)).ToArray(),
            items=page.Items.Select(h=>new
            {
                item=MobileItem(cache,h.Book.Info,h.Saved,h.Book.Labels),h.Group,h.Title.PartName,h.Title.EditionText,
                kind=h.Kind.ToString(),h.Saved,h.Local,h.Hidden,h.Suggest,h.Reason,h.Preferred,h.Alternative,
                correctable=CanCorrect(page,h),corrected=h.Corrected||Track.Choices.Corrections.ContainsKey(h.Id)
            }).ToArray()
        };
    }
    static bool CanCorrect(SeriesPage page,SeriesHit hit)=>hit.Kind!=Relation.Source&&!hit.Hidden&&!hit.Saved&&!hit.Title.IsSample
        &&!hit.Title.Compilation&&!page.Seed.Ambiguous&&!page.Seed.IsSample&&!page.Seed.Compilation;
}
