using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using NativeShelf.Core;

namespace NativeChecks;

internal sealed class Wire(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) => respond(request, token);
}

internal static partial class Program
{
    static HttpResponseMessage Reply(HttpStatusCode status, string data = "") => new(status) { Content = new StringContent(data) };
    static async Task ProtocolChecks()
    {
        await CdnChecks();
        var ct = CancellationToken.None;
        Check(Route.FromInput("  #42  ") is { Area: Area.Detail, Id: 42 } &&
            Route.FromInput("https://nhentai.net/g/42/7/?v=1") is { Area: Area.Reader, Id: 42, Page: 7 }, "numeric / URL routes");
        await Expect(() => Task.FromResult(Route.FromInput("https://example.org/g/42/")), ErrorKind.Other, "reject foreign URLs");
        var query = new Route(Area.Search, "艺术 & language:chinese +#2", Page: 2, Sort: "popular-week");
        string path = query.Endpoint();
        Check(!path.Contains("艺术") && path.Contains("%26") && path.EndsWith("&sort=popular-week&page=2"), "encoded query and search order");
        Check(new Route(Area.Favorites, "a+b", Sort: "oldest").Endpoint() == "favorites?sort=oldest&page=1&q=a%2Bb", "favorite query and ordering");
        Check(Catalog.NormalizeKey(" Authorization: Key abc_123 ") == "abc_123", "accept pasted authorization format");
        await Expect(() => Task.FromResult(Catalog.NormalizeKey("payload\r\nextra")), ErrorKind.Auth, "key newlines rejected");
        Check(!MediaAddress.ValidPath("/galleries/../evil.jpg") && !MediaAddress.ValidPath("file:///x") &&
            !MediaAddress.ValidPath("galleries/33/img.webp?x") && MediaAddress.ValidPath("/galleries/123/2t.webp"), "CDN path validation");
        Check(!MediaAddress.Safe(new("http://i1.nhentai.net/a")) && !MediaAddress.Safe(new("https://i1.nhentai.net.example.com/")) &&
            !MediaAddress.Safe(new("https://x@nhentai.net/")) && MediaAddress.Hosts(["https://untrusted.net", "https://t2.nhentai.net"], true).Single() == "https://t2.nhentai.net",
            "media hosts restricted to HTTPS and site origins");
        using (var source = new ReviewSource())
        {
            var book = source.Detail(820001);
            var shuffled = book with { Pages = book.Pages.Reverse().ToArray() };
            Check(shuffled.Validate(book.Id).Pages[0].Number == 1, "ordered page manifest");
            await Expect(() => Task.FromResult(book.Validate(123)), ErrorKind.Format, "mismatched book rejected");
            await Expect(() => Task.FromResult((book with { Pages = book.Pages.Skip(1).ToArray() }).Validate(book.Id)), ErrorKind.Format, "missing page rejected");
            var broken = book.Pages.ToArray(); broken[0] = broken[0] with { Number = 2 };
            await Expect(() => Task.FromResult((book with { Pages = broken }).Validate(book.Id)), ErrorKind.Format, "duplicate page rejected");
            broken[0] = book.Pages[0] with { Path = "galleries/../x.webp" };
            await Expect(() => Task.FromResult((book with { Pages = broken }).Validate(book.Id)), ErrorKind.Format, "unsafe page rejected");
            var card = book.Summary;
            Check(new Listing([card, card, card with { Id = 888, Blacklisted = true }]).Validate().Result.Length == 1, "blacklist and duplicate suppression");
        }
        var now = DateTimeOffset.UtcNow;
        var gate = new RateGate(() => now);
        for (int i = 0; i < 10; i++) gate.Take("search?query=demo&page=" + (i + 1), false);
        await Expect(() => { gate.Take("search?query=another", false); return Task.CompletedTask; }, ErrorKind.Limited, "search window shared across queries");
        now = now.AddSeconds(61); gate.Take("search?q=new", false);
        for (int i = 0; i < 7; i++) gate.Take("galleries/" + (i + 1) + "/download?format=cbz", true);
        Check(gate.DownloadWait == TimeSpan.FromSeconds(301), "queued grants wait before retry");
        await Expect(() => { gate.Take("galleries/99/download?format=cbz", true); return Task.CompletedTask; }, ErrorKind.Limited, "download grants counted across IDs");
        now = now.AddSeconds(302); gate.Take("galleries/99/download?format=cbz", true);
        gate.Pause(new RetryConditionHeaderValue(now.AddMinutes(2)));
        await Expect(() => { gate.Take("user", true); return Task.CompletedTask; }, ErrorKind.Limited, "Retry-After date pauses all API lanes");
        now = now.AddMinutes(3); gate.Take("user", true);
        Check(gate.Remaining < TimeSpan.Zero, "cooldown expires");

        using (var mock = new ReviewSource())
        using (var http = new Transport(mock))
        {
            var cache = new Memory(); var api = new Catalog(http, cache);
            await Expect(() => api.List(new(Area.Favorites), false, ct), ErrorKind.Auth, "guest favorites guarded");
            await Expect(() => api.Download(1, ct), ErrorKind.Auth, "guest package guarded");
            Check(mock.Requests == 0, "no unauthorized calls sent");
            await Expect(() => api.TestKey("bad", ct), ErrorKind.Auth, "bad account key rejected");
            api.UseKey("preview-only");
            Check((await api.TestKey(api.Key!, ct)).Id > 0, "simulated key verification");
            var target = new Route(Area.Favorites);
            var start = (await api.List(target, false, ct)).Value.Result.Length;
            var added = await api.Favorite(820001, true, ct);
            Check(added.Favorited && (await api.List(target, false, ct)).Value.Result.Length == start + 1, "mock favorite POST invalidates listing");
            Check((await api.Favorite(820001, null, ct)).Favorited, "mock favorite GET confirms state");
            Check(!(await api.Favorite(820001, false, ct)).Favorited && (await api.List(target, false, ct)).Value.Result.Length == start, "mock favorite DELETE invalidates listing");
            int requestCount = mock.Requests;
            await api.Tags(Enumerable.Range(1, 237), ct);
            Check(mock.Requests - requestCount == 3, "tag ID batches at most 100 per request");
            await Expect(() => api.Details(404, true, ct), ErrorKind.Missing, "removed gallery gets explanatory 404");
        }
        var delayedList = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var readyList = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int reads=0;
        using (var http = new Transport(new Wire(async (request,token)=>
        {
            if (request.Method == HttpMethod.Post) return ReviewSource.Json(new Favorite(true,78));
            if (Interlocked.Increment(ref reads)==1)
            {
                readyList.TrySetResult(); await delayedList.Task.WaitAsync(token);
                return ReviewSource.Json(new Listing([],0,0));
            }
            return ReviewSource.Json(new Listing([ReviewSource.Sample(820001)],1,1));
        })))
        {
            var api = new Catalog(http, new Memory()); api.UseKey("mock");
            var old=api.List(new(Area.Favorites), true, ct);
            await readyList.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await api.Favorite(820001, true, ct);
            delayedList.TrySetResult();
            Check((await old).Value.Result.Single().Id==820001 && reads==2, "superseded favorites response retried after a concurrent write");
            Check((await api.List(new(Area.Favorites),false,ct)).Value.Result.Length==1 && reads==2,"late list cannot restore stale response cache");
        }
        var delayedAccount = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using (var http = new Transport(new Wire(async (request,token)=>
        {
            await delayedAccount.Task.WaitAsync(token);
            return ReviewSource.Json(new Listing([ReviewSource.Sample(820001)],1,1));
        })))
        {
            var cache = new Memory();
            var api = new Catalog(http, cache); api.UseKey("mock-A");
            string earlier=api.Scope;
            var target=new Route(Area.Favorites);
            var old=api.List(target,true,ct);
            api.UseKey("mock-B");delayedAccount.TrySetResult();
            await Expect(()=>old, ErrorKind.Auth, "results belonging to the previous account are discarded");
            Check(cache.Load(earlier,target.Endpoint())==null && cache.Load(api.Scope,target.Endpoint())==null,
                "no stale personal results cached after account change");
        }
        int emptyPosts = 0, confirmations = 0;
        using (var empty = new Transport(new Wire((r, t) =>
        {
            if (r.Method == HttpMethod.Get) { confirmations++; return Task.FromResult(ReviewSource.Json(new Favorite(true, 88))); }
            emptyPosts++; return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NoContent));
        })))
        {
            var api = new Catalog(empty, new Memory()); api.UseKey("mock");
            Check((await api.Favorite(7, true, ct)).Favorited && emptyPosts == 1 && confirmations == 1,
                "HTTP 204 reconciled via read-back without duplicate write");
            await Expect(() => api.Favorite(7, false, ct), ErrorKind.Other, "contradictory HTTP 204 read-back reported as failure");
        }
        var calls = new List<string>();
        using (var http = new Transport(new Wire((r, t) =>
        {
            string key = r.RequestUri!.AbsolutePath;
            calls.Add(key);
            if (key.StartsWith("/api/v2/galleries/") && r.Headers.Authorization?.Scheme != "Key") throw new Exception("missing auth header");
            if (r.RequestUri.Host != "nhentai.net" && r.Headers.Authorization != null) throw new Exception("secret sent to CDN");
            if (key.EndsWith("download")) return Task.FromResult(ReviewSource.Json(new Delivery("https://example.net/file", long.MaxValue)));
            if (key.EndsWith("favorite")) return Task.FromResult(Reply(HttpStatusCode.OK, "{}"));
            if (key.EndsWith("search")) return Task.FromResult(Reply(HttpStatusCode.OK, "invalid"));
            if (key.EndsWith("cdn")) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("<html></html>", Encoding.UTF8, "text/html") });
            if (key.EndsWith("user")) return Task.FromResult(Reply(HttpStatusCode.Redirect));
            if (key.EndsWith("slow"))
            {
                var resp = Reply(HttpStatusCode.TooManyRequests); resp.Headers.RetryAfter = new(TimeSpan.FromSeconds(60)); return Task.FromResult(resp);
            }
            return Task.FromResult(Reply(HttpStatusCode.OK, "test"));
        })))
        {
            var api = new Catalog(http, new Memory()); api.UseKey("fake");
            await Expect(() => api.Download(1, ct), ErrorKind.Other, "foreign signed-download destination rejected");
            await Expect(() => api.Favorite(1, false, ct), ErrorKind.Other, "empty favorite response never reported as success");
            await Expect(() => api.List(query, false, ct), ErrorKind.Format, "malformed JSON rejected");
            await Expect(() => api.Cdn(ct), ErrorKind.Network, "HTML challenge rejected");
            await Expect(() => api.TestKey("fake", ct), ErrorKind.Other, "cross-origin redirect disabled");
            await http.Media(new Uri("https://t1.nhentai.net/galleries/1/thumb.jpg"), ct);
            Check(true, "CDN requests carry no account credential");
            await Expect(() => http.Api("slow", null, ct), ErrorKind.Limited, "HTTP 429 recognized");
            int before = calls.Count;
            await Expect(() => http.Media(new("https://i1.nhentai.net/galleries/1/1.jpg"), ct), ErrorKind.Limited, "CDN honors active Retry-After");
            Check(before == calls.Count, "no immediate retry after limit");
        }
        using (var http = new Transport(new Wire((r, t) => Task.FromResult(Reply(HttpStatusCode.ServiceUnavailable)))))
        {
            var cache = new Memory(); var api = new Catalog(http, cache);
            cache.Save("public", new Route().Endpoint(), Codec.Write(new Listing([ReviewSource.Sample(123)])));
            var data = await api.List(new(), true, ct);
            Check(data.Stale && data.Value.Result[0].Id == 123 && data.Notice != null, "server failure falls back to labelled cached result");
        }
        using (var http = new Transport(new Wire(async (r, t) => { await Task.Delay(60000, t); return Reply(HttpStatusCode.OK); })))
        {
            using var cancel = new CancellationTokenSource(TimeSpan.FromMilliseconds(40));
            try { await http.Api("cdn", null, cancel.Token); throw new Exception("unexpected success"); }
            catch (OperationCanceledException) { Check(true, "in-flight network cancellation"); }
        }
    }
}
