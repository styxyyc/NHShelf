namespace NativeShelf.Bookshelf;

internal partial class Shelf
{
    void SharePause() => rates.HoldUntil(db.RetryUntil ?? default);

    // The transfer engine handles retries, queue order and resumable files.
    // Its wire requests also consume the same per-method limits as the reader.
    // CBZ files are already compressed. Keep their connection pool separate
    // from cover traffic and close an interrupted body without draining it.
    // All URL checks, queue priorities and 429 handling still run below.
    internal static SocketsHttpHandler ArchiveSockets()=>new()
    {
        AllowAutoRedirect=false,UseCookies=false,AutomaticDecompression=DecompressionMethods.None,
        PooledConnectionLifetime=TimeSpan.FromMinutes(4),ConnectTimeout=TimeSpan.FromSeconds(12),
        MaxConnectionsPerServer=1,MaxResponseDrainSize=0
    };

    sealed class LibraryHandler : DelegatingHandler
    {
        readonly Shelf shelf;
        readonly bool fake;
        readonly HttpMessageInvoker? archives;
        internal LibraryHandler(Shelf shelf, HttpMessageHandler? handler)
            : base(handler ?? new SocketsHttpHandler
            {
                AllowAutoRedirect = false, UseCookies = false,
                AutomaticDecompression = DecompressionMethods.All,
                PooledConnectionLifetime = TimeSpan.FromMinutes(4),
                ConnectTimeout = TimeSpan.FromSeconds(12), MaxConnectionsPerServer = 4
            })
        {
            this.shelf = shelf;
            fake = handler != null;
            if(!fake)archives=new HttpMessageInvoker(ArchiveSockets());
        }
        protected override void Dispose(bool disposing)
        {
            if(disposing)archives?.Dispose();
            base.Dispose(disposing);
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var url = request.RequestUri!;
            const string prefix = "/api/v2/";
            bool api = url.Host == "nhentai.net" && url.AbsolutePath.StartsWith(prefix, StringComparison.Ordinal);
            if (!LocalBooks.SitePath(url)||!MediaAddress.Safe(url) || (!api && request.Headers.Authorization != null))
                throw new Halt("已阻止异常的请求地址。");
            var use=NetworkScope.Purpose(api?NetworkScope.ForApi(url.PathAndQuery[prefix.Length..]):Feature.Pictures);
            void CheckPurpose()
            {
                shelf.rates.Network.Require(use);
                if(use==Feature.Cache) shelf.rates.Network.Require(api?Feature.Metadata:Feature.Pictures);
            }
            while (true)
            {
                CheckPurpose();
                ct.ThrowIfCancellationRequested();
                if (shelf.Settings.Offline) throw new Halt("已启用离线模式，只有缓存和本地文件可用。");
                // Keep requests available for interactive lists and details, even
                // while a sync, a queue scan and the cache share a resource.
                int reserve = NetworkScope.Priority(use) switch
                {
                    >= Urgency.Prefetch => 4,
                    Urgency.Batch when use!=Feature.Package => 2,
                    _ => 0
                };
                var remaining = shelf.rates.Remaining;
                if (!fake && remaining > TimeSpan.Zero)
                {
                    if (shelf.engine.QuickRequest.Value) throw new Halt("站点限流中，暂时使用缓存。");
                    await Task.Delay(TimeSpan.FromMilliseconds(Math.Min(600, remaining.TotalMilliseconds)), ct);
                    continue;
                }
                using var slot=await shelf.rates.Network.Enter(use,!api,ct);
                CheckPurpose();
                if (shelf.Settings.Offline) throw new Halt("已启用离线模式，只有缓存和本地文件可用。");
                try
                {
                    if (!fake && api) shelf.rates.Take(url.PathAndQuery[prefix.Length..],request.Headers.Authorization!=null,reserve);
                    if (!fake && !api && shelf.rates.Remaining>TimeSpan.Zero) continue;
                }
                catch (UserError e) when (e.Kind == ErrorKind.Limited)
                {
                    if (shelf.engine.QuickRequest.Value) throw new Halt(e.Message);
                    shelf.EngineNotice(e.Message);
                    slot.Dispose();
                    await Task.Delay(600, ct);
                    continue;
                }
                var response = archives!=null&&use==Feature.Package&&request.Method==HttpMethod.Get
                    ? await archives.SendAsync(request,ct)
                    : await base.SendAsync(request, ct);
                if (!fake && (int)response.StatusCode == 429) shelf.rates.Pause(response.Headers.RetryAfter);
                return response;
            }
        }
    }
}
