using System.Security.Cryptography;
using System.Text;

namespace NativeShelf.Core;

internal record CacheItem(DateTimeOffset Time, byte[] Body);
internal interface ICache
{
    CacheItem? Load(string scope, string path);
    void Save(string scope, string path, byte[] body);
    void Invalidate(string scope, string prefix);
}
internal sealed partial class Catalog(Transport transport, ICache cache)
{
    public Transport Http { get; } = transport;
    public string? Key { get; private set; }
    public string Scope { get; private set; } = "public";
    public bool Authorized => Key != null;
    readonly object accountGate = new();
    long favoriteRevision;
    public void UseKey(string? key)
    {
        lock (accountGate)
        {
            Key = string.IsNullOrWhiteSpace(key) ? null : NormalizeKey(key);
            Scope = Key == null ? "public" : Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Key)))[..24];
            favoriteRevision++;
        }
    }
    public void InvalidateFavorites(int id = 0)
    {
        // Do not let an older, slower list/detail request put stale flags back into the cache.
        lock (accountGate)
        {
            favoriteRevision++;
            cache.Invalidate(Scope, "favorites?");
            cache.Invalidate(Scope, id > 0 ? $"galleries/{id}?" : "galleries/");
        }
    }
    public static string NormalizeKey(string input)
    {
        string value = Regex.Replace(input.Trim().Trim('\uFEFF', '\u200B').Trim(), @"^(?:Authorization:\s*)?Key\s+", "", RegexOptions.IgnoreCase);
        if (!Regex.IsMatch(value, @"\A[!-~]{1,512}\z")) throw new UserError("请检查 API Key 是否完整，不能包含空格或换行。", ErrorKind.Auth);
        return value;
    }
    string RequireKey() => Key ?? throw new UserError("请先到设置连接官网账号。", ErrorKind.Auth);
    static T Decode<T>(Func<byte[], T> parse, byte[] data)
    {
        try { return parse(data); }
        catch (JsonException) { throw new UserError("站点返回的数据格式已变化。", ErrorKind.Format); }
    }

    async Task<Cached<T>> Query<T>(string path, int ttl, Func<byte[], T> parse, bool refresh, CancellationToken ct, bool anonymous = false, bool retry = true, bool detail = false)
    {
        ct.ThrowIfCancellationRequested();
        string scope;
        string? key;
        long version;
        bool tracksFavorites = !anonymous && (detail || path.StartsWith("favorites?", StringComparison.Ordinal));
        // Keep the separator even for the bare detail endpoint. Prefix
        // invalidation for #12 must never include #120 or #121.
        string storePath=detail&&!path.Contains('?')?path+"?include=":path;
        string cachedPath=storePath;
        CacheItem? hit;
        lock (accountGate)
        {
            scope = anonymous ? "public" : Scope;
            key = anonymous ? null : Key;
            version = favoriteRevision;
            hit = cache.Load(scope, storePath);
            if (detail && hit==null)
            {
                // A cached richer or leaner response is still a usable book
                // when the optional include flags change while offline.
                string gallery=path.Split('?')[0];
                foreach(var candidate in DetailKeys(gallery))
                {
                    if (candidate==storePath || cache.Load(scope,candidate) is not {} old) continue;
                    cachedPath=candidate; hit=old; break;
                }
            }
        }
        Cached<T>? previous = null;
        if (hit != null)
        {
            try
            {
                var model = Decode(parse, hit.Body);
                if (cachedPath==storePath && !refresh && !Http.Offline && DateTimeOffset.UtcNow - hit.Time < TimeSpan.FromMinutes(ttl)) return new(model);
                var date = hit.Time.ToLocalTime().ToString("MM-dd HH:mm");
                previous = new(model, true, "显示本机缓存 · " + date);
                if (Http.Offline) return previous;
            }
            catch (UserError) { cache.Invalidate(scope, cachedPath); }
        }
        try
        {
            var bytes = await Http.Api(path, key, ct).ConfigureAwait(false);
            T result = Decode(parse, bytes);
            ct.ThrowIfCancellationRequested();
            lock (accountGate)
            {
                if (!anonymous && scope != Scope) throw new UserError("当前账号已切换，请刷新页面。", ErrorKind.Auth);
                if (!tracksFavorites || version == favoriteRevision)
                {
                    cache.Save(scope, storePath, bytes);
                    return new(result);
                }
            }
            if (!retry) throw new UserError("收藏正在变动，请稍后刷新。");
            return await Query(path, ttl, parse, true, ct, anonymous, false, detail).ConfigureAwait(false);
        }
        catch (UserError error) when (previous != null && error.Kind is ErrorKind.Network or ErrorKind.Offline or ErrorKind.Limited)
        {
            lock (accountGate)
            {
                if ((!anonymous && scope != Scope) || (tracksFavorites && version != favoriteRevision)) throw;
                return previous with { Notice = error.Message + " " + previous.Notice };
            }
        }
    }

    static Listing ParseList(Route route, byte[] bytes)
    {
        if (RustCore.Available) return RustCore.ListingFrom(bytes, route.Area == Area.Hot);
        var list = route.Area == Area.Hot ? new Listing(Codec.Read<Card[]>(bytes)) : Codec.Read<Listing>(bytes);
        return list.Validate();
    }
    public Listing? StaleList(Route route)
    {
        if (Http.Offline || route.IsLocal || route.Area == Area.Favorites) return null;
        string path = route.Endpoint();
        var hit = cache.Load(Scope, path);
        if (hit is null || DateTimeOffset.UtcNow - hit.Time < TimeSpan.FromMinutes(5)) return null;
        try { return Decode(bytes => ParseList(route, bytes), hit.Body); }
        catch (UserError) { cache.Invalidate(Scope, path); return null; }
    }
    public Task<Cached<Listing>> List(Route route, bool refresh, CancellationToken ct)
    {
        if (route.Area == Area.Favorites) RequireKey();
        return Query(route.Endpoint(), route.Area == Area.Favorites ? 1 : 5, bytes => ParseList(route, bytes), refresh, ct);
    }
    static IEnumerable<string> DetailKeys(string path)
    {
        yield return path+"?include=related,favorite";
        yield return path+"?include=related";
        yield return path+"?include=favorite";
        yield return path+"?include=";
    }
    public Task<Cached<Book>> Details(int id, bool refresh, CancellationToken ct)
    {
        if (id <= 0) throw new UserError("作品编号无效。");
        var disabled=Http.Rates.Network.Disabled;
        bool related=(disabled&Feature.Related)==0;
        bool favorite=Authorized && (disabled&Feature.Favorite)==0;
        var include=(related,favorite) switch
        {
            (true,true)=>"?include=related,favorite", (true,false)=>"?include=related",
            (false,true)=>"?include=favorite", _=>""
        };
        return Query($"galleries/{id}"+include, 15,
            bytes => Codec.Read<Book>(bytes).Validate(id), refresh, ct, detail:true);
    }
    internal async Task<string[]> PreviewPaths(int id,bool speculative,CancellationToken ct)
    {
        if(id<=0)return [];
        ct.ThrowIfCancellationRequested();
        var path=$"galleries/{id}";
        CacheItem? recent;
        lock(accountGate)recent=DetailKeys(path).Select(key=>cache.Load(Scope,key)).FirstOrDefault(data=>data!=null);
        static string[] Paths(byte[] body,int expected)
        {
            var item=Decode(Codec.Read<Book>,body).Validate(expected);
            return item.Pages.Select(p=>p.Thumbnail!=p.Path&&MediaAddress.ValidPath(p.Thumbnail)
                ?p.Thumbnail.TrimStart('/'):"").ToArray();
        }
        if(recent!=null)
        {
            try{return await Task.Run(()=>Paths(recent.Body,id),ct).ConfigureAwait(false);}
            catch(UserError){ /* Ignore a damaged entry. Hover never edits the normal cache. */ }
        }
        if(Http.Offline)return [];
        using var use=NetworkScope.Enter(speculative?Feature.Warmup:Feature.Hover);
        int reserve=speculative?10:3;
        var wait=Http.BackgroundDelay(path,reserve);
        if(wait>TimeSpan.Zero)throw RateGate.Limited(wait);
        var bytes=await Http.PublicRead(path,reserve,ct).ConfigureAwait(false);
        return await Task.Run(()=>Paths(bytes,id),ct).ConfigureAwait(false);
    }
    public async Task<int> Random(CancellationToken ct)
    {
        var result = Codec.Read<Dictionary<string, JsonElement>>(await Http.Api("galleries/random", Key, ct));
        return result.TryGetValue("id", out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var id) && id > 0
            ? id : throw new UserError("未获取到随机作品编号。", ErrorKind.Format);
    }
    public async Task<Servers> Cdn(CancellationToken ct) =>
        (await Query("cdn", 360, Codec.Read<Servers>, false, ct, true).ConfigureAwait(false)).Value;
    public async Task<Tag[]> Tags(IEnumerable<int> ids, CancellationToken ct)
    {
        var all = ids.Where(id => id > 0).Distinct().Order().ToArray();
        List<Tag> items = [];
        foreach (var group in all.Chunk(100))
        {
            var response = await Query("tags/ids?ids=" + string.Join(',', group), 1440, Codec.Read<Tag[]>, false, ct, true);
            items.AddRange(response.Value.Where(t => t != null && group.Contains(t.Id) && !string.IsNullOrWhiteSpace(t.Name)));
        }
        return items.ToArray();
    }
    public Task<Cached<Discussion>> Comments(int id, int page, CancellationToken ct) =>
        Query($"galleries/{id}/comments?page={page}&per_page=25", 3, Codec.Read<Discussion>, false, ct);
    public static readonly string[] Types = ["tag", "artist", "group", "parody", "character", "language", "category"];
    public Task<Cached<TagIndex>> TagDirectory(string type, int page, string sort, bool refresh, CancellationToken ct)
    {
        if (!Types.Contains(type) || page < 1) throw new UserError("未知分类。");
        string order = sort == "name" ? "name" : "popular";
        return Query($"tags/{type}?sort={order}&page={page}", 30, bytes =>
        {
            var index = Codec.Read<TagIndex>(bytes);
            if (index.Result == null || index.Result.Length > 1000 || index.NumPages < 0 ||
                index.Result.Any(t => t == null || t.Id < 1 || string.IsNullOrWhiteSpace(t.Name)))
                throw new UserError("分类数据不完整。", ErrorKind.Format);
            return index;
        }, refresh, ct, true);
    }
    public async Task<Account> TestKey(string key, CancellationToken ct)
    {
        var user = Codec.Read<Account>(await Http.Api("user", NormalizeKey(key), ct));
        if (user.Id <= 0 || string.IsNullOrEmpty(user.Username)) throw new UserError("未能验证该账号。", ErrorKind.Auth);
        return user;
    }
    public async Task<Favorite> Favorite(int id, bool? desired, CancellationToken ct)
    {
        using var use=NetworkScope.Enter(Feature.Favorite);
        var scope = Scope;
        var method = desired == null ? HttpMethod.Get : desired.Value ? HttpMethod.Post : HttpMethod.Delete;
        var bytes = await Http.Api($"galleries/{id}/favorite", RequireKey(), ct, method);
        if (scope != Scope) throw new UserError("当前账号已切换，请重新确认收藏状态。");
        if (desired != null)
        {
            InvalidateFavorites(id);
            // A bodyless success is ambiguous. Confirm the new state with a separate read.
            if (bytes.Length == 0)
            {
                var state = await Favorite(id, null, ct);
                if (state.Favorited != desired) throw new UserError("官网状态未发生预期变化，请刷新后确认。");
                return state;
            }
        }
        using var doc = JsonDocument.Parse(bytes);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object || root.TryGetProperty("success", out var ok) && ok.ValueKind == JsonValueKind.False ||
            root.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(error.GetString()))
            throw new UserError("官网未确认本次操作，请刷新后核对。");
        if (!root.TryGetProperty("favorited", out var prop) && !root.TryGetProperty("is_favorited", out prop))
        {
            if (desired != null && ok.ValueKind == JsonValueKind.True)
            {
                var verified = await Favorite(id, null, ct);
                if (verified.Favorited == desired) return verified;
            }
            throw new UserError("官网没有确认收藏状态，请刷新后再试。");
        }
        if (prop.ValueKind is not (JsonValueKind.True or JsonValueKind.False) || desired != null && prop.GetBoolean() != desired)
            throw new UserError("官网状态与请求不符，请刷新后核对。");
        // The state is authoritative. Missing, null and nonnumeric counts are
        // optional metadata, never a reason to repeat a successful write.
        int? likes = root.TryGetProperty("num_favorites", out var count) &&
            count.ValueKind == JsonValueKind.Number && count.TryGetInt32(out int n) && n >= 0 ? n : null;
        return new(prop.GetBoolean(), likes);
    }
    public async Task<Uri> Download(int id, CancellationToken ct)
    {
        var link = Codec.Read<Delivery>(await Http.Api($"galleries/{id}/download?format=cbz", RequireKey(), ct, HttpMethod.Post));
        if (!Uri.TryCreate(link.Url, UriKind.Absolute, out var url) || !MediaAddress.Safe(url) ||
            link.ExpiresAt <= DateTimeOffset.UtcNow.ToUnixTimeSeconds()) throw new UserError("下载地址已过期或无效。");
        return url;
    }
}
