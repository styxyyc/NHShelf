using NativeShelf.UI;

namespace NativeShelf.Bookshelf;

// One collection. The default order is the site's most recently favorited
// list. Search / alternative API orders are views, never deletion evidence.
internal partial class Shelf
{
    bool automaticFavorites;
    DateTimeOffset checkedFavorites,lastFavoriteAttempt;
    string checkMessage="";
    internal bool CanReadFavorites=>key.Length!=0 && !keyUnreadable && !Settings.Offline && !Disabled(Feature.LiveFavorites);
    bool CanUpdateFavorites=>CanReadFavorites && !Disabled(Feature.Sync);
    bool AwaitingAccount=>key.Length!=0&&db.NeedFullFavorites&&db.PendingNewAccount!=false;
    bool UsesRemoteOrder=>sort is 1 or 2 or 6;
    string submitted="";
    string ServerOrder=>sort switch {1=>"newest",2=>"popular",6=>"oldest",_=>"favorited"};
    bool UseProjection=>CanReadFavorites && (UsesRemoteOrder || submitted!="" || Disabled(Feature.Sync));
    internal bool ShowingOfficialResults=>!away && view==1 && projection!=null && UseProjection;
    sealed class Projection(string term,string order)
    {
        internal readonly string Term=term, Order=order;
        internal readonly List<int> Ids=[];
        internal readonly HashSet<int> Seen=[];
        internal int Page,Pages;
        internal int? Total;
        internal bool Busy,Outdated;
        internal string Failure="";
        internal bool More=>!Outdated && Page>0 && Page<Pages;
    }
    Projection? projection;
    CancellationTokenSource? projectionRequest;
    readonly HashSet<int> observedFavorites=[];
    internal bool QueryingFavorites=>projection?.Busy==true;
    internal bool FavoritePagesPending=>ShowingOfficialResults&&projection!.More;
    internal string CollectionStatus
    {
        get
        {
            if(Settings.Offline)return "离线 · 显示本机记录";
            if(key.Length==0||keyUnreadable)return "未连接账号 · 显示本机记录";
            if(Disabled(Feature.LiveFavorites))return "实时收藏已关闭 · 显示本机记录";
            if(ShowingOfficialResults && projection is {} p)
            {
                string label=p.Term.Length>0?"官网搜索":"官网收藏";
                if(p.Failure!="")return p.Failure;
                if(p.Outdated)return "收藏有变化 · 刷新可重新排序";
                return label+(p.Busy?" · 读取中…":p.More?$" · 已加载 {p.Ids.Count} 本，共 {p.Total?.ToString()??"…"} 本":$" · 共 {p.Ids.Count} 本");
            }
            if(Syncing)return "正在读取官网收藏…";
            if(checkMessage!="")return checkMessage;
            if(Paused)return $"已暂停 · 继续读取第 {db.CursorState!.Next} 页";
            return db.LastSync.Length==0?"打开后自动读取官网收藏":db.LastSync;
        }
    }
    // Opening the series UI should not depend on having visited Favorites
    // once. Only a missing/account-invalidated baseline starts a read here.
    internal void EnsureFavoriteIndex()
    {
        if(shutting||host==null||Syncing||Paused||Disabled(Feature.Series)||!CanUpdateFavorites||rates.Remaining>TimeSpan.Zero||
            DateTimeOffset.UtcNow-lastFavoriteAttempt<TimeSpan.FromSeconds(20))return;
        if(!AwaitingAccount&&!db.WebChanged&&(db.Favorites.Count>0||DateTimeOffset.UtcNow-checkedFavorites<TimeSpan.FromMinutes(1)))return;
        StartFavorites(key,false,live:true);
    }
    async Task<JsonElement> ReadOfficial(int number,CancellationToken ct)
    {
        // Preserve interactive capacity for a foreground search. Large
        // accounts wait for the next local budget window without losing the
        // durable cursor. A server-side cooldown is still honored by Transport.
        if(number>1)
        {
            while(true)
            {
                ct.ThrowIfCancellationRequested();
                if(!CanUpdateFavorites)throw new OperationCanceledException(ct);
                var delay=rates.Availability("favorites",2);
                if(delay<=TimeSpan.Zero||delay>TimeSpan.FromSeconds(75))break;
                if(!away&&view==1&&syncInfo!=null)
                    syncInfo.Text=$"已读取 {number-1} 页 · {Math.Ceiling(delay.TotalSeconds):N0} 秒后继续";
                await Task.Delay(delay+TimeSpan.FromMilliseconds(75),ct);
            }
        }
        return await host!.ReadFavorites(number,ct);
    }
    internal void OpenFavorites(bool force=false)
    {
        if(shutting || host==null || away || view!=1)return;
        if(!CanReadFavorites){nativeList?.UpdateCommands();nativeList?.Request(false);return;}
        if(UseProjection){StartProjection(force);return;}
        if(!CanUpdateFavorites||Syncing)return;
        if(Paused)
        {
            if(force)ResumeFavorites();
            return;
        }
        if(!force&&!db.WebChanged&&(DateTimeOffset.UtcNow-checkedFavorites<TimeSpan.FromSeconds(20)||
            DateTimeOffset.UtcNow-lastFavoriteAttempt<TimeSpan.FromSeconds(20)))return;
        if(!force && rates.Remaining>TimeSpan.Zero)
        {
            checkMessage="官网请求受限 · 暂时显示本机记录";nativeList?.UpdateCommands();return;
        }
        StartFavorites(key,false,live:true);
    }
    int requestedOffset;
    void ApplyOfficialRoute(Route legacy)
    {
        // Old saved /favorites URLs keep their server query, sort and page.
        query=submitted=legacy.Query;
        sort=legacy.Sort switch {"newest"=>1,"popular"=>2,"oldest"=>6,_=>0};
        page=1;
        offsets[1]=0;
        requestedOffset=(int)Math.Clamp(24L*(legacy.Page-1L),0,240000L);
    }
    void CancelProjection(bool clear=true)
    {
        projectionRequest?.Cancel();
        if(clear)projection=null;
    }
    internal void ResetFavoriteFeed()
    {
        CancelProjection();
        submitted="";requestedOffset=0;checkedFavorites=lastFavoriteAttempt=default;checkMessage="";
        observedFavorites.Clear();
    }
    internal void RefreshFavoriteProjection(int id,Favorite? state)
    {
        if(id>0)
        {
            checkedFavorites=lastFavoriteAttempt=default;
            observedFavorites.Remove(id);
            if(projection is {} p)
            {
                CancelProjection(false);
                p.Outdated=true;
                if(state?.Favorited==false){p.Seen.Remove(id);p.Ids.Remove(id);}
            }
        }
        else if(syncComplete && observedFavorites.Count>0)observedFavorites.ExceptWith(db.Favorites);
        if(!away && view==1)
        {
            nativeList?.UpdateCommands();
            nativeList?.Request(true);
        }
    }
    IEnumerable<int> VisibleFavorites()=>ShowingOfficialResults && projection is {Page:>0} p?p.Ids:FavoriteOrder();
    void StartProjection(bool force)
    {
        string term=submitted;
        if(!UseProjection || away || view!=1 || pageLife==null)return;
        if(projection is {Busy:true} pending && pending.Term==term && pending.Order==ServerOrder)return;
        if(!force && projection is {} current && current.Term==term && current.Order==ServerOrder && !current.Outdated &&
            (current.Busy||current.Page>0 && DateTimeOffset.UtcNow-checkedProjection<TimeSpan.FromSeconds(30)))return;
        CancelProjection();
        projection=new(term,ServerOrder);
        _=ReadProjectedPage(projection);
    }
    void ReadMoreFavorites()
    {
        if(projection is {More:true} p)_=ReadProjectedPage(p);
    }
    DateTimeOffset checkedProjection;
    async Task ReadProjectedPage(Projection p)
    {
        if(p.Busy||p.Outdated||pageLife==null||host==null||!UseProjection||p!=projection)return;
        using var lifetime=CancellationTokenSource.CreateLinkedTokenSource(pageLife.Token);
        projectionRequest=lifetime;
        var ct=lifetime.Token;
        p.Busy=true; p.Failure="";
        nativeList?.UpdateCommands();
        try
        {
            int number=p.Page+1;
            var data=await host.ReadFavorites(number,ct,p.Term,p.Order);
            ct.ThrowIfCancellationRequested();
            if(p!=projection||!UseProjection||shutting)return;
            int pages=data.GetProperty("num_pages").GetInt32();
            int? total=data.TryGetProperty("total",out var value)&&value.ValueKind==JsonValueKind.Number?value.GetInt32():null;
            var rows=data.GetProperty("result").EnumerateArray().ToArray();
            var ids=rows.Select(r=>r.GetProperty("id").GetInt32()).ToArray();
            if(number>1 && (pages!=p.Pages||total!=p.Total) || ids.Any(p.Seen.Contains) ||
                total!=null && (number>=pages?total!=p.Ids.Count+ids.Length:total<=p.Ids.Count+ids.Length))
            {
                p.Outdated=true;return;
            }
            foreach(var row in rows)
            {
                int id=row.GetProperty("id").GetInt32();
                ReadFavoriteMetadata(row);
                p.Ids.Add(id);p.Seen.Add(id);observedFavorites.Add(id);
            }
            p.Total=total;p.Pages=pages;p.Page=number;
            checkedProjection=DateTimeOffset.UtcNow;
            if(dirtyBooks.Count>0&&!visitTimer.IsEnabled)visitTimer.Start();
            host.FavoriteEvidenceUpdated();
        }
        catch(OperationCanceledException)when(ct.IsCancellationRequested){}
        catch(Exception error)
        {
            if(!ct.IsCancellationRequested)p.Failure=(p.Page==0?"显示本机记录 · ":"保留已读部分 · ")+UserError.Explain(error);
        }
        finally
        {
            p.Busy=false;
            if(projectionRequest==lifetime)projectionRequest=null;
            if(p==projection && !ct.IsCancellationRequested && !shutting)
            {
                nativeList?.UpdateCommands();
                nativeList?.Request(false);
                if(p.Failure=="" && p.More && requestedOffset>=p.Ids.Count && p.Page<3)ReadMoreFavorites();
            }
        }
    }
    void ReadFavoriteMetadata(JsonElement row)
    {
        var item=db.Read(row);
        MapAvailableTags(item);dirtyBooks.Add(item.Id);
    }
    void MapAvailableTags(Manga item)
    {
        if(item.TagIds.Length==0)return;
        var tags=new Dictionary<string,string[]>(item.Tags);
        var resolved=new List<LabelData>();
        foreach(int id in item.TagIds)
        {
            if(db.Labels.TryGetValue(id,out var known))resolved.Add(known);
            else if(demonstration && id is >=1 and <=3)
                resolved.Add(new("language",id switch {1=>"chinese",2=>"english",_=>"japanese"}));
            else if(PublicationLanguage.Known(id) is {} language)resolved.Add(new("language",language));
        }
        foreach(var group in resolved.GroupBy(t=>t.Type))
        {
            if(item.Thumbs.Length>0 && tags.TryGetValue(group.Key,out var old) && old.Length>0)continue;
            tags[group.Key]=group.Select(t=>t.Name).Distinct().ToArray();
        }
        item.Tags=tags;
    }

    // Auto-refresh changes local membership only after a complete, validated
    // traversal. Never delete files, labels, history or queued data on a read.
    int InstallOfficialOrder(List<int> ids,HashSet<int> before)
    {
        favoriteChange++;
        var gone=before.Except(ids).ToArray();
        db.Explore.Collected.UnionWith(before);
        db.Retired.UnionWith(gone);
        db.Retired.ExceptWith(ids);
        db.Favorites=ids;
        db.CursorState=null;
        observedFavorites.Clear();
        return gone.Length;
    }
}
