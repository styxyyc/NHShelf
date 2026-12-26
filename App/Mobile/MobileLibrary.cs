using NativeShelf.Mobile;
using CoreCard=NativeShelf.Core.Card;

namespace NativeShelf.Bookshelf;

internal partial class Shelf
{
    readonly Dictionary<Work,string> recentWork=[];
    internal void MobileSaveOptions(){SaveChanges();Nav();}
    internal void MobileInterval(int gap,int between)
    {
        if(gap is <4 or >300||between is <15 or >3600)
            throw new UserError("请求间隔为 4–300 秒，每本间隔为 15–3600 秒。");
        engine.Gap=db.Gap=gap;db.Between=between;
    }
    internal object MobileCheckStatus()=>new
    {
        verifying=Running(Work.Verify),verification=recentWork.GetValueOrDefault(Work.Verify),
        labels=Running(Work.Labels),labelStatus=recentWork.GetValueOrDefault(Work.Labels)
    };
    internal void ObserveCard(CoreCard card)
    {
        if(!LocalBooks.ValidSiteId(card.Id))return;
        Observe(card);
        MapAvailableTags(db.Item(card.Id));
    }
    void UpdateMobileLibrary()
    {
        SaveChanges();Nav();
        nativeList?.Request(false);
        if(!away&&view==4)queueSurface?.Update(true);
    }
    internal async Task<Listing> MobileOfficial(MobileRequest r,CancellationToken ct)
    {
        if(!CanReadFavorites)throw new UserError("请在电脑端连接账号并开启实时收藏。");
        var library=db;
        var version=favoriteChange;
        using var purpose=NetworkScope.Enter(Feature.LiveFavorites);
        var data=await host!.ReadFavorites(r.Page,ct,r.Query,r.Order);
        ct.ThrowIfCancellationRequested();
        if(library!=db||version!=favoriteChange||!CanReadFavorites||EditingFavorites)
            throw new UserError("收藏已发生变化，请重新加载。");
        var items=data.GetProperty("result").EnumerateArray().ToArray();
        foreach(var row in items)
        {
            ReadFavoriteMetadata(row);
            observedFavorites.Add(row.GetProperty("id").GetInt32());
        }
        if(dirtyBooks.Count>0&&!visitTimer.IsEnabled)visitTimer.Start();
        host.FavoriteEvidenceUpdated();
        int? total=data.TryGetProperty("total",out var t)&&t.ValueKind==JsonValueKind.Number?t.GetInt32():null;
        return new(items.Select(j=>CardFor(j.GetProperty("id").GetInt32())).ToArray(),data.GetProperty("num_pages").GetInt32(),total);
    }
    int favoriteChange;
    void MobileRefreshFavorites(bool force)
    {
        if(!CanUpdateFavorites||Syncing||Paused||shutting||host==null)return;
        if(!force&&(rates.Remaining>TimeSpan.Zero||DateTimeOffset.UtcNow-lastFavoriteAttempt<TimeSpan.FromSeconds(20)
            ||!db.WebChanged&&DateTimeOffset.UtcNow-checkedFavorites<TimeSpan.FromSeconds(20)))return;
        StartFavorites(key,false,live:true);
    }
    internal async Task<int[]> MobileFilter(MobileRequest r,CancellationToken ct)
    {
        if(r.View=="favorites" && r.Op=="list"&&r.Page==1&&r.On)
            MobileRefreshFavorites(r.Refresh);
        IEnumerable<int> source=r.View switch
        {
            "favorites"=>FavoriteOrder(),
            "selected"=>db.Pick,
            "archive"=>db.History.Select(h=>h.Id).Where(files.ContainsKey).Union(files.Keys.OrderDescending()),
            "history"=>db.Visits.Where(v=>v.Page>0).Select(v=>v.Id),
            "visits"=>db.Visits.Select(v=>v.Id),
            "later"=>db.ReaderState.Later.OrderByDescending(a=>a.Value).Select(a=>a.Key),
            "grouped"=>db.Groups.Values.SelectMany(ids=>ids).Where(db.Items.ContainsKey),
            _=>throw new UserError("此目录不存在。")
        };
        var library=db;
        var f=r.Filter;
        var group=f.Group==""?null:db.Groups.GetValueOrDefault(f.Group)?.ToHashSet()??[];
        var fresh=f.Fresh?db.Fresh.ToHashSet():[];
        var local=f.State is 1 or 2?files.Keys.ToHashSet():[];
        var queued=f.State is 1 or 3?db.Queue.ToHashSet():[];
        var picked=db.Pick.ToHashSet();
        var progress=new Dictionary<int,int>();
        if(f.Reading>0)foreach(var v in db.Visits)progress.TryAdd(v.Id,v.Page);
        var list=source.Distinct().Select(n=>db.Item(n).Capture()).ToArray();
        int[] ids=await Task.Run(()=>FilterBooks(list,r.Query.Trim(),f,f.Language,f.State,f.Sort,group,
            fresh,local,queued,picked,progress,null,ct),ct);
        ct.ThrowIfCancellationRequested();
        if(library!=db)throw new UserError("书库已变更，请刷新。");
        return ids;
    }

    internal async Task<object> MobileLibrary(MobileRequest r,Func<int,CoreCard> card,CancellationToken ct)
    {
        int changed=0;
        string name=r.Name.Trim();
        switch(r.Op)
        {
            case "sync":
                if(r.View=="pause"){PauseSync();break;}
                if(!CanUpdateFavorites)throw new UserError("请在电脑上连接账号，并开启实时收藏和收藏同步。");
                if(!Syncing)StartFavorites(key,r.View=="resume"&&Paused,allPages:r.View=="full",live:true);
                break;
            case "labels":
                if(r.On)
                {
                    if(Syncing||Paused||Settings.Offline||Disabled(Feature.Metadata))throw new UserError("请联网并完成收藏同步后再补全资料。");
                    var ids=db.Favorites.ToArray();
                    _=Run(Work.Labels,async token=>{
                        await engine.Tags(db,ids,(n,t)=>Note($"标签  ·  {n} / {t}"),token);
                        return "作者和标签已更新。";
                    });
                }
                else Stop(Work.Labels);
                break;
            case "files":
                if(r.View=="rescan")
                {
                    if(FolderInUse)throw new UserError("下载或校验进行中，请稍后再扫描。");
                    Rescan();UpdateMobileLibrary();
                }
                else if(r.View=="verify")VerifyFiles();
                else if(r.View=="stop")Stop(Work.Verify);
                else throw new UserError("文件操作无效。");
                break;
            case "selection":
            {
                if(r.View=="clear"){r.Confirmed();changed=db.Pick.Count;db.Pick.Clear();}
                else
                {
                    int[] ids=r.Source=="all"?await MobileFilter(r,ct):r.Ids.Length>0?r.Ids:[r.Id];
                    if(r.Source=="all")r.Confirmed();
                    if(r.On)
                    {
                        var picked=db.Pick.ToHashSet();
                        var additions=ids.Distinct().Where(n=>Free(n)&&LocalBooks.ValidSiteId(n)&&!picked.Contains(n))
                            .Select(card).ToArray();
                        foreach(var c in additions)
                        {
                            ObserveCard(c);db.Retired.Remove(c.Id);db.Pick.Add(c.Id);changed++;
                        }
                    }
                    else
                    {
                        var remove=ids.ToHashSet();
                        changed=db.Pick.RemoveAll(remove.Contains);
                    }
                }
                if(changed!=0)UpdateMobileLibrary();
                break;
            }
            case "importIds":
            {
                var ids=Engine.Parse(r.Text).Where(LocalBooks.ValidSiteId).Distinct().Take(1001).ToArray();
                if(ids.Length is 0 or >1000)throw new UserError("请填写 1 至 1000 个有效编号或作品链接。");
                var found=ids.Where(n=>Free(n)&&!db.Pick.Contains(n)).ToArray();
                if(!r.Confirm)return new {ids=found,skipped=ids.Length-found.Length};
                foreach(int n in found){db.Item(n);dirtyBooks.Add(n);db.Pick.Add(n);db.Retired.Remove(n);}
                changed=found.Length;UpdateMobileLibrary();break;
            }
            case "enqueue":
                r.Confirmed();
                if(r.Id>0)
                {
                    var c=card(r.SiteId());
                    if(!Free(c.Id))throw new UserError("该作品已在本机或下载队列中。");
                    ObserveCard(c);db.Retired.Remove(c.Id);
                    if(r.On)
                    {
                        StartMobileDownload(c.Id,false,r.View=="pages");
                        changed=1;
                    }
                    else changed=db.Enqueue([c.Id],files);
                }
                else
                {
                    var ids=r.Source=="filtered"?(await MobileFilter(r with {View="selected"},ct)).Intersect(db.Pick).ToArray():db.Pick.ToArray();
                    changed=db.Enqueue(ids.Where(LocalBooks.ValidSiteId),files);
                }
                UpdateMobileLibrary();break;
            case "group":
                if(name.Length is 0 or >128||name.Any(char.IsControl))throw new UserError("请填写有效的分组名称。");
                if(r.View=="delete")
                {
                    r.Confirmed();db.Groups.Remove(name);
                    if(rule.Group==name)rule=rule with {Group=""};
                }
                else
                {
                    int[] ids=r.Ids.Length>0?r.Ids:r.Id>0?[r.Id]:[];
                    var cards=ids.Select(card).ToArray();
                    if(!db.Groups.ContainsKey(name)&&!r.On)throw new UserError("分组不存在。");
                    db.Groups.TryAdd(name,[]);
                    foreach(var c in cards)
                    {
                        if(r.On)ObserveCard(c);
                        if(r.On?db.Groups[name].Add(c.Id):db.Groups[name].Remove(c.Id))changed++;
                    }
                }
                UpdateMobileLibrary();break;
            case "rule":
                if(name.Length is 0 or >128||name.Any(char.IsControl))throw new UserError("请输入筛选名称。");
                if(r.On)db.Rules[name]=r.Filter with {Query=r.Query};
                else{r.Confirmed();db.Rules.Remove(name);}
                SaveChanges();break;
            case "forget":
                r.Confirmed();
                if(r.View=="recent"){db.ReaderState.Searches.Clear();SaveChanges();}
                else if(r.View=="history"){ForgetHistory();nativeList?.Request(false);}
                else throw new UserError("无效的历史记录操作。");
                break;
            case "backup":
                r.Confirmed();
                db.WriteSnapshot(home,"mobile-"+DateTime.Now.ToString("yyyyMMdd-HHmmss"));
                break;
            default:throw new UserError("手机端不支持此操作。");
        }
        return new {changed,selected=SelectedCount,queue=PendingCount,Syncing,Paused};
    }
}
