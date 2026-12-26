namespace NativeShelf.Core;

// Stored in reader preferences. Never renumber an existing bit.
[Flags]
internal enum Feature
{
    None=0, Account=1, Favorite=2, Reader=4, Browse=8, Search=16, Comments=32,
    Pictures=64, Sync=128, Download=256, Metadata=512, Explore=1024,
    Authors=2048, Series=4096, Cache=8192, Hover=16384, LiveFavorites=32768,
    AutoAuthors=65536, AutoSeries=131072, Preload=262144, Package=524288, Pages=1048576,
    Detail=1<<21, Hot=1<<22, Categories=1<<23, Random=1<<24, Related=1<<25, Warmup=1<<26
}

internal enum Urgency { Immediate, Interactive, Batch, Prefetch, Background }

// Set a purpose once for a multi-request workflow. AsyncLocal follows its own
// continuation, even if another command starts on the same dispatcher thread.
internal sealed class NetworkScope : IDisposable
{
    static readonly AsyncLocal<NetworkScope?> current = new();
    readonly NetworkScope? previous = current.Value;
    readonly Feature feature;
    readonly Urgency? priority;
    NetworkScope(Feature feature, Urgency? priority)
    {
        this.feature=feature; this.priority=priority; current.Value=this;
    }
    internal static NetworkScope Enter(Feature feature,Urgency? priority=null) => new(feature,priority);
    public void Dispose() => current.Value=previous;
    internal static Feature Purpose(Feature fallback) => current.Value?.feature is { } f && f!=Feature.None ? f : fallback;
    internal static Urgency Priority(Feature purpose) => current.Value?.priority ?? purpose switch
    {
        Feature.Account or Feature.Favorite or Feature.Reader => Urgency.Immediate,
        Feature.Sync or Feature.Download or Feature.Package or Feature.Pages or Feature.Metadata => Urgency.Batch,
        Feature.Hover or Feature.Preload => Urgency.Prefetch,
        Feature.Warmup or Feature.Cache or Feature.AutoAuthors or Feature.AutoSeries => Urgency.Background,
        _ => Urgency.Interactive
    };
    internal static Feature ForApi(string path)
    {
        if (path.EndsWith("/favorite",StringComparison.Ordinal)) return Feature.Favorite;
        if (path.StartsWith("user",StringComparison.Ordinal)) return Feature.Account;
        if (path.Contains("/download?",StringComparison.Ordinal)) return Feature.Package;
        if (path.StartsWith("favorites?",StringComparison.Ordinal)) return Feature.LiveFavorites;
        if (path.StartsWith("search?",StringComparison.Ordinal)) return Feature.Search;
        if (path.Contains("/comments?",StringComparison.Ordinal)) return Feature.Comments;
        if (path.EndsWith("/related",StringComparison.Ordinal)) return Feature.Related;
        if (path.StartsWith("galleries/popular",StringComparison.Ordinal)) return Feature.Hot;
        if (path.StartsWith("galleries/random",StringComparison.Ordinal)) return Feature.Random;
        if (path.StartsWith("tags/ids?",StringComparison.Ordinal)) return Feature.Metadata;
        if (path.StartsWith("tags/",StringComparison.Ordinal) || path.StartsWith("galleries/tagged?",StringComparison.Ordinal)) return Feature.Categories;
        if (path.StartsWith("galleries/",StringComparison.Ordinal)) return Feature.Detail;
        return Feature.Browse;
    }
    internal static string Label(Feature feature) => feature switch
    {
        Feature.Account=>"账号验证", Feature.Favorite=>"收藏与取消收藏", Feature.Reader=>"在线阅读",
        Feature.Browse=>"最新上架", Feature.Detail=>"作品详情", Feature.Hot=>"今日热门",
        Feature.Categories=>"分类与标签目录", Feature.Random=>"随机一本", Feature.Related=>"相似作品",
        Feature.Warmup=>"悬停自动轮换", Feature.Search=>"在线搜索", Feature.Comments=>"评论",
        Feature.Pictures=>"封面与缩略图", Feature.Sync=>"收藏同步", Feature.Download=>"文件下载",
        Feature.Package=>"官网整包下载", Feature.Pages=>"逐页续传", Feature.Metadata=>"补全资料与标签", Feature.Explore=>"探索推荐", Feature.Authors=>"关注作者",
        Feature.Series=>"系列查找与补全", Feature.Cache=>"后台缓存", Feature.Hover=>"悬停预览",
        Feature.LiveFavorites=>"实时收藏列表", Feature.Preload=>"相邻内页预读",
        Feature.AutoAuthors=>"自动检查作者", Feature.AutoSeries=>"自动检查系列", _=>"此功能"
    };
}

// Separate API and image pools. One slot is reserved for current-page/user
// actions, another for browsing. No running POST, DELETE or file is replayed.
internal sealed class RequestPool
{
    sealed class Waiter(Urgency urgency)
    {
        internal readonly Urgency Priority=urgency;
        internal readonly TaskCompletionSource Ready=new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal int Bypassed;
    }
    sealed class Lease(RequestPool pool, Urgency urgency) : IDisposable
    {
        int released;
        public void Dispose()
        {
            if (Interlocked.Exchange(ref released,1)!=0) return;
            lock (pool.waiting) { pool.Count(urgency,-1); pool.Dispatch(); }
        }
    }
    readonly List<Waiter> waiting=[];
    int active, ordinary, bulk;
    void Count(Urgency urgency,int change)
    {
        active+=change;
        if (urgency!=Urgency.Immediate) ordinary+=change;
        if (urgency>=Urgency.Batch) bulk+=change;
    }
    internal async Task<IDisposable> Enter(Urgency priority,CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var item=new Waiter(priority);
        lock (waiting) { waiting.Add(item); Dispatch(); }
        using var registration=ct.Register(()=>
        {
            lock (waiting)
            {
                if (waiting.Remove(item)) item.Ready.TrySetCanceled(ct);
            }
        });
        await item.Ready.Task.ConfigureAwait(false);
        return new Lease(this,priority);
    }
    void Dispatch()
    {
        while (active<4 && waiting.Count>0)
        {
            // FIFO within a tier. After eight bypasses give an older request
            // the next eligible slot, never consuming a reserved one.
            Waiter? best=null;
            foreach (var item in waiting)
            {
                if (item.Priority!=Urgency.Immediate && ordinary>=3 ||
                    item.Priority>=Urgency.Batch && bulk>=2) continue;
                if (item.Bypassed>=8) { best=item; break; }
                if (best==null || item.Priority<best.Priority) best=item;
            }
            if (best==null) return;
            foreach (var item in waiting)
            {
                if (item==best) break;
                item.Bypassed++;
            }
            waiting.Remove(best); Count(best.Priority,1); best.Ready.SetResult();
        }
    }
}

internal sealed class NetworkPolicy
{
    readonly RequestPool api=new(), media=new();
    internal volatile Feature Disabled;
    internal void Require(Feature purpose)
    {
        if (purpose is Feature.Package or Feature.Pages) Require(Feature.Download);
        if (purpose==Feature.Warmup) Require(Feature.Hover);
        if (purpose==Feature.Hover) Require(Feature.Pictures);
        if ((Disabled & purpose)!=0)
            throw new UserError($"已关闭「{NetworkScope.Label(purpose)}」，可在设置的联网控制中开启。",ErrorKind.Offline);
    }
    internal async Task<IDisposable> Enter(Feature purpose,bool image,CancellationToken ct)
    {
        Require(purpose);
        var lease=await (image?media:api).Enter(NetworkScope.Priority(purpose),ct).ConfigureAwait(false);
        try { ct.ThrowIfCancellationRequested(); Require(purpose); return lease; }
        catch { lease.Dispose(); throw; }
    }
}
