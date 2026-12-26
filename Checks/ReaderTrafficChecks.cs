using NativeShelf.Bookshelf;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Windows;
using System.Windows.Controls;
using NativeShelf.Core;
using NativeShelf.UI;

namespace NativeChecks;

internal static partial class Program
{
    static async Task ReaderTraffic()
    {
        var root = Fresh();
        var payload = ReviewArt.Draw(820002, 0, true);
        var requests = new List<(int Page, long Time)>();
        var doc = new ReviewSource().Detail(820002);
        var waiting=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release=new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        int manifests = 0;
        int limited = 0;
        var wire = new Wire((request, token) =>
        {
            if (request.RequestUri!.Host == "nhentai.net")
            {
                if (request.RequestUri.AbsolutePath.EndsWith("cdn"))
                    return Task.FromResult(ReviewSource.Json(new Servers(["https://i1.nhentai.net"], ["https://t1.nhentai.net"])));
                manifests++; return Task.FromResult(ReviewSource.Json(doc));
            }
            int page = int.Parse(Path.GetFileNameWithoutExtension(request.RequestUri.AbsolutePath));
            lock (requests) requests.Add((page, Environment.TickCount64));
            if(page==11)
            {
                waiting.TrySetResult();
                return release.Task.WaitAsync(token);
            }
            if (limited > 0)
            {
                limited--;
                var response = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
                response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(1));
                return Task.FromResult(response);
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(payload) });
        });
        var library = new Shelf(root, wire);
        library.Settings.Preload = false;
        var session = new Session(library, wire);
        var window = new Shell(session, new(Area.Reader, Id: 820002, Page: 3)) { WindowStartupLocation = WindowStartupLocation.Manual, Left = -16000, Top = -16000, ShowInTaskbar = false, ShowActivated = false };
        try
        {
            window.Show(); await window.Ready;
            await Until(() => window.Reader is { Displayed: true, Page: 3 });
            var reader = window.Reader!;
            int before = requests.Count;
            for (int i = 0; i < 7; i++) reader.Turn(1);
            await Until(() => reader.Displayed && reader.ConfirmedPage == 10);
            Check(manifests == 1 && requests.Count == before + 1 && requests[^1].Page == 10, "seven rapid page turns issue one new image and no new manifest");
            limited = 1;
            reader.Jump(12);
            await Until(() => session.Api.Http.Rates.Remaining > TimeSpan.Zero);
            long since = requests[^1].Time; int start = requests.Count;
            reader.Jump(5); reader.Jump(8); reader.Jump(9);
            await Task.Delay(320); window.ToggleBookmark();
            Check(requests.Count == start && reader.ConfirmedPage == 10 && library.Settings.Bookmarks[0].Route.Page == 10,
                "during 429 retain last confirmed page for bookmarks and suppress intermediate requests");
            await Until(() => reader.ConfirmedPage == 9 && reader.Displayed);
            Check(requests.Count == start + 1 && requests[^1].Time - since >= 975 && requests[^1].Page == 9, "resume only final page after Retry-After");
            limited = 2;
            int older = requests.Count;
            reader.Jump(6);
            await Until(() => Children<TextBlock>(window.Body).Any(t => t.Text == "重试"));
            await Task.Delay(1150);
            Check(requests.Count == older + 2 && reader.ConfirmedPage == 9 && library.Find(doc.Id)?.Page == 9,
                "repeated 429 stops retries and preserves durable progress");
            Click(Find(window.Body, "重试"));
            await Until(() => reader.ConfirmedPage == 6);
            Check(reader.Displayed && requests.Count == older + 3, "manual retry recovers after secondary hold");
            limited = 1; reader.Jump(13);
            await Until(() => session.Api.Http.Rates.Remaining > TimeSpan.Zero);
            int held = requests.Count; reader.Jump(3);
            await Until(() => reader.ConfirmedPage == 3);
            Check(requests.Count == held && session.Api.Http.Rates.Remaining > TimeSpan.Zero, "disk and memory hits remain readable during cooldown");
            await Until(()=>session.Api.Http.Rates.Remaining<=TimeSpan.Zero);
            reader.Jump(11);
            await waiting.Task.WaitAsync(TimeSpan.FromSeconds(4));
            reader.Jump(10);
            await Until(()=>reader.Displayed&&reader.Page==10);
            reader.Jump(11);
            release.SetResult(new HttpResponseMessage(HttpStatusCode.OK){Content=new ByteArrayContent(payload)});
            await Until(()=>reader.Displayed&&reader.ConfirmedPage==11);
            Check(requests.Count(r=>r.Page==11)==1,"rapid reversal reuses a page that was still downloading");
            library.Settings.Preload=true;
            library.Settings.PreloadPages=3;
            int offset=requests.Count;
            reader.Jump(16);
            await Until(()=>reader.Displayed&&reader.Page==16&&Enumerable.Range(13,7).All(n=>session.Pictures.Cached(doc.Pages[n-1].Path)));
            var fetched=requests.Skip(offset).Select(r=>r.Page).ToArray();
            Check(fetched.First()==16&&fetched.Order().SequenceEqual(Enumerable.Range(13,7)),
                "foreground first, then three pages on each side, without duplicates");
            library.Settings.PreloadPages=1;
            reader.Jump(19);await Until(()=>reader.Displayed&&reader.Page==19);
            reader.Jump(16);await Until(()=>reader.Displayed&&reader.Page==16);
            Check(requests.Count==offset+7,"backtracking outside a reduced window uses cached images");
        }
        finally { window.Close(); await Task.Delay(120); Directory.Delete(root, true); }
    }
}
