using System.Net;
using System.Net.Http.Headers;

namespace NativeShelf.Core;

internal static class MediaAddress
{
    public static bool ValidPath(string? path) => path is { Length: > 0 and < 512 } &&
        Regex.IsMatch(path, @"\A/?galleries/[a-zA-Z0-9_-]+/[a-zA-Z0-9_.-]+\.(?:webp|png|jpe?g|gif|avif)\z", RegexOptions.IgnoreCase) &&
        !path.Contains("..");
    public static bool Safe(Uri u) => u.Scheme == "https" && u.IsDefaultPort && u.UserInfo == "" &&
        (u.IdnHost == "nhentai.net" || u.IdnHost.EndsWith(".nhentai.net", StringComparison.Ordinal));
    public static string[] Hosts(string[]? candidates, bool thumb)
    {
        var valid = (candidates ?? []).Where(s => Uri.TryCreate(s, UriKind.Absolute, out var u) && Safe(u)
            && u.PathAndQuery == "/" && u.Fragment == "" && Regex.IsMatch(u.Host, thumb ? @"^t\d*\.nhentai\.net$" : @"^i\d*\.nhentai\.net$"))
            .Select(s => s.TrimEnd('/')).Distinct().ToArray();
        return valid.Length == 0 ? [thumb ? "https://t1.nhentai.net" : "https://i1.nhentai.net"] : valid;
    }
}

// Sliding windows match v2 per-resource limits. HTTP 429 also stops requests in other lanes.
internal sealed class RateGate(Func<DateTimeOffset>? clock = null)
{
    internal readonly NetworkPolicy Network = new();
    readonly Dictionary<string, Queue<DateTimeOffset>> usage = new();
    readonly Func<DateTimeOffset> now = clock ?? (() => DateTimeOffset.UtcNow);
    DateTimeOffset until;
    public TimeSpan Remaining { get { lock (usage) return until - now(); } }
    public TimeSpan DownloadWait
    {
        get
        {
            lock (usage)
            {
                var next = until;
                if (usage.TryGetValue("galleries/*/download", out var queue) && queue.Count >= 7)
                {
                    var available = queue.ElementAt(queue.Count - 7).AddSeconds(301);
                    if (available > next) next = available;
                }
                return next - now();
            }
        }
    }
    public void HoldUntil(DateTimeOffset end) { lock (usage) { if (until < end) until = end; } }
    public void Pause(RetryConditionHeaderValue? after)
    {
        lock (usage)
        {
            var target = after?.Date ?? now() + (after?.Delta ?? TimeSpan.FromMinutes(1));
            if (target <= now()) target = now().AddSeconds(1);
            if (target > until) until = target;
        }
    }
    public void Take(string path, bool authorized,int reserve=0)
    {
        var next=Window(path,authorized,reserve,true);
        if(next>TimeSpan.Zero)throw Limited(next);
    }
    internal TimeSpan Availability(string path,int reserve)=>Window(path,false,reserve,false);
    TimeSpan Window(string path,bool authorized,int reserve,bool consume)
    {
        string group = Regex.Replace(path.Split('?')[0], @"/[0-9]+(?=/|$)", "/*");
        if (group.StartsWith("tags/", StringComparison.Ordinal) && group != "tags/ids") group = "tags/*";
        var (budget, seconds) = group switch
        {
            "galleries/popular" => (8, 60),
            "galleries/random" => (authorized ? 30 : 20, 60),
            "search" => (authorized ? 20 : 10, 60),
            "galleries/*" => (authorized ? 45 : 20, 60),
            "galleries/*/related" => (authorized ? 30 : 12, 60),
            "galleries/*/favorite" or "tags/ids" => (15, 60),
            "galleries/*/download" => (7, 301),
            "favorites" => (25, 60),
            "galleries/*/comments" => (authorized ? 60 : 30, 60),
            "user" => (45, 60),
            _ => (authorized ? 30 : 15, 60)
        };
        lock (usage)
        {
            var time = now();
            if (!usage.TryGetValue(group, out var q)) usage[group] = q = new();
            while (q.Count > 0 && q.Peek().AddSeconds(seconds) <= time) q.Dequeue();
            budget=Math.Max(1,budget-Math.Max(0,reserve));
            var next = q.Count >= budget ? q.ElementAt(q.Count - budget).AddSeconds(seconds) : time;
            if (until > next) next = until;
            if (next > time) return next-time;
            if(consume)q.Enqueue(time);
            return TimeSpan.Zero;
        }
    }
    public static UserError Limited(TimeSpan wait) => new($"请求较多，请在 {Math.Max(1, Math.Ceiling(wait.TotalSeconds))} 秒后重试。", ErrorKind.Limited);
}

internal sealed class Transport : IDisposable
{
    const string Base = "https://nhentai.net/api/v2/";
    readonly HttpClient client;
    public readonly RateGate Rates;
    readonly bool simulated;
    public bool Offline { get; set; }

    public Transport(HttpMessageHandler? testHandler = null, RateGate? rates = null,bool enforceBudget = false)
    {
        Rates = rates ?? new();
        simulated = testHandler != null && !enforceBudget;
        client = new(testHandler ?? new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            AutomaticDecompression = DecompressionMethods.All,
            PooledConnectionLifetime = TimeSpan.FromMinutes(4),
            ConnectTimeout = TimeSpan.FromSeconds(12),
            MaxConnectionsPerServer = 5
        })
        { Timeout = Timeout.InfiniteTimeSpan };
    }

    public Task<byte[]> Api(string path, string? key, CancellationToken ct, HttpMethod? method = null) =>
        Fetch(new Uri(Base + path), path, key, ct, method ?? HttpMethod.Get, 12 * 1024 * 1024);

    internal TimeSpan BackgroundDelay(string path,int reserve) =>
        simulated ? Rates.Remaining : Rates.Availability(path,reserve);
    internal Task<byte[]> PublicRead(string path,int reserve,CancellationToken ct) =>
        Fetch(new Uri(Base+path),path,null,ct,HttpMethod.Get,12*1024*1024,reserve);

    public Task<byte[]> Media(Uri url, CancellationToken ct,bool alternateAvailable=false) =>
        Fetch(url, "media", null, ct, HttpMethod.Get, 48 * 1024 * 1024,shortConnect:alternateAvailable);

    internal Task<byte[]> PreviewMedia(Uri url,CancellationToken ct) =>
        Fetch(url,"media",null,ct,HttpMethod.Get,3*1024*1024);

    HttpRequestMessage Request(Uri url, string? key, HttpMethod method)
    {
        if (!LocalBooks.SitePath(url))throw new UserError("本机独立文件没有官网编号。");
        if (!MediaAddress.Safe(url) || (key != null && (url.Host != "nhentai.net" || !url.AbsolutePath.StartsWith("/api/v2/", StringComparison.Ordinal))))
            throw new UserError("已阻止异常的服务地址。", ErrorKind.Format);
        var request = new HttpRequestMessage(method, url);
        request.Headers.UserAgent.ParseAdd("NHShelf/5.7.0 (Windows x64 desktop reader)");
        if (key != null) request.Headers.Authorization = new AuthenticationHeaderValue("Key", key);
        return request;
    }

    void Validate(HttpResponseMessage response)
    {
        var code = (int)response.StatusCode;
        if (code == 429)
        {
            Rates.Pause(response.Headers.RetryAfter);
            throw RateGate.Limited(Rates.Remaining);
        }
        if (code is 401 or 403) throw new UserError($"访问被拒绝（{code}），请检查密钥或站点权限。", ErrorKind.Auth);
        if (code == 404) throw new UserError("找不到该资源，可能已被移除。", ErrorKind.Missing);
        if (code != 200) throw new UserError($"服务器返回 HTTP {code}，请稍后重试。", code >= 500 ? ErrorKind.Network : ErrorKind.Other);
        if (response.Content.Headers.ContentType?.MediaType is "text/html" or "application/xhtml+xml")
            throw new UserError("站点返回了验证网页，暂时无法获取数据。", ErrorKind.Network);
    }

    async Task<byte[]> Fetch(Uri url, string lane, string? key, CancellationToken ct, HttpMethod method, int max,int reserve=0,bool shortConnect=false)
    {
        var purpose=NetworkScope.Purpose(lane=="media"?Feature.Pictures:NetworkScope.ForApi(lane));
        using var slot=await Rates.Network.Enter(purpose,lane=="media",ct).ConfigureAwait(false);
        try
        {
            if (Offline) throw new UserError("离线模式下没有这条缓存。", ErrorKind.Offline);
            using var req = Request(url, key, method);
            if (lane == "media")
            {
                if (Rates.Remaining > TimeSpan.Zero) throw RateGate.Limited(Rates.Remaining);
            }
            else if (!simulated || Rates.Remaining > TimeSpan.Zero) Rates.Take(lane, key != null,reserve);
            using var timer = CancellationTokenSource.CreateLinkedTokenSource(ct);
            // Only shorten time to response headers when a second image host
            // is available. Never cut off a large page already downloading.
            timer.CancelAfter(TimeSpan.FromSeconds(shortConnect?5:35));
            var token = timer.Token;
            using var response = await client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
            if(shortConnect)timer.CancelAfter(TimeSpan.FromSeconds(35));
            if (response.StatusCode == HttpStatusCode.NoContent && method != HttpMethod.Get && lane.EndsWith("/favorite", StringComparison.Ordinal))
                return [];
            if (response.StatusCode != HttpStatusCode.Created || method != HttpMethod.Post || !lane.EndsWith("/favorite", StringComparison.Ordinal)) Validate(response);
            if (response.Content.Headers.ContentLength > max) throw new UserError("响应超过大小限制。", ErrorKind.Format);
            await using var source = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
            using var result = new MemoryStream();
            var buf = new byte[65536];
            while (true)
            {
                int size = await source.ReadAsync(buf, token).ConfigureAwait(false);
                if (size == 0) break;
                if (result.Length + size > max) throw new UserError("响应超过大小限制。", ErrorKind.Format);
                result.Write(buf, 0, size);
            }
            return result.ToArray();
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new UserError("网络响应超时，请重试。", ErrorKind.Network); }
        catch (Exception e) when (e is HttpRequestException or IOException)
        {
            ct.ThrowIfCancellationRequested();
            // A truncated public image can be fetched afresh. Never replay
            // mutations, grants, or requests rejected by an HTTP response.
            bool disconnected = e is IOException || e is HttpRequestException
                { HttpRequestError: HttpRequestError.ResponseEnded or HttpRequestError.ConnectionError or HttpRequestError.HttpProtocolError };
            throw new UserError("网络连接中断，请检查网络后重试。", ErrorKind.Network)
                { Interrupted = lane == "media" && disconnected };
        }
    }

    public async Task StreamFile(Uri url, Stream destination, Action<long, long?> report, CancellationToken ct)
    {
        using var slot=await Rates.Network.Enter(Feature.Package,true,ct).ConfigureAwait(false);
        if (Offline) throw new UserError("离线模式下无法下载。", ErrorKind.Offline);
        if (Rates.Remaining > TimeSpan.Zero) throw RateGate.Limited(Rates.Remaining);
        using var req = Request(url, null, HttpMethod.Get);
        using var timer = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timer.CancelAfter(TimeSpan.FromSeconds(60));
        using var reply = await client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, timer.Token).ConfigureAwait(false);
        Validate(reply);
        var expected = reply.Content.Headers.ContentLength;
        await using var input = await reply.Content.ReadAsStreamAsync(timer.Token).ConfigureAwait(false);
        byte[] buf = new byte[131072];
        long total = 0;
        while (true)
        {
            timer.CancelAfter(TimeSpan.FromSeconds(60));
            int size = await input.ReadAsync(buf, timer.Token).ConfigureAwait(false);
            if (size == 0) break;
            total += size;
            if (total > 4L * 1024 * 1024 * 1024) throw new UserError("文件超过 4 GB，已停止下载。");
            await destination.WriteAsync(buf.AsMemory(0, size), ct).ConfigureAwait(false);
            report(total, expected);
        }
        if (expected.HasValue && expected != total) throw new UserError("下载不完整，请重试。");
    }
    public void Dispose() => client.Dispose();
}
