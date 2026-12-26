using System.IO;
using System.Text;
using System.Net;
using System.Net.Http;
using NativeShelf.Core;
namespace NativeChecks;

internal static partial class Program
{
    static async Task Expect(Func<Task> act, ErrorKind kind, string label)
    {
        try { await act(); }
        catch (UserError ex) when (ex.Kind == kind) { Check(true, label); return; }
        throw new Exception("Expected " + kind + ": " + label);
    }
    static async Task LocalChecks()
    {
        var root = Fresh();
        var demo = new ReviewSource();
        var card = ReviewSource.Sample(820001);
        const string key = "not-a-real-key-443311998877";
        var ct = CancellationToken.None;
        try
        {
            using (var library = new LocalLibrary(root))
            using (var http = new Transport(demo))
            {
                var api = new Catalog(http, library);
                Check(library.ReadKey() == null && library.Local(new(Area.History)).Result.Length == 0, "fresh isolated library");
                library.Settings.Mode = ReadingMode.Spread; library.Settings.Preload = false; library.SaveSettings();
                library.SetKey(key);
                Check(library.ReadKey() == key, "DPAPI round trip, disposable test key");
                var detail = (await api.Details(card.Id, false, ct)).Value;
                await api.List(new(), false, ct);
                library.Visit(card, 4); library.Mark(card, true); library.Visit(card, 23);
                Check(library.Find(card.Id) is { Page: 23, Saved: > 0 }, "progress and save remain independent");
                library.Downloaded(card, Path.Combine(root, "fictional.cbz"));
                Check(library.Local(new(Area.Saved, "studio echo")).Result.Length == 1, "local author index");
                Check(library.Local(new(Area.History, "群山")).Result.Length == 1, "Chinese search");
                Check(library.Local(new(Area.History, "%' OR 1=1 --")).Result.Length == 0, "literal bound query");
                for (int i = 0; i < 20; i++) library.Remember("sample" + i);
                library.Remember("sample14");
                Check(library.Recent().Count == 12 && library.Recent().First() == "sample14", "bounded, deduplicated recent searches");
                using var t = new Transport(new ReviewSource());
                var privateApi = new Catalog(t, library);
                privateApi.UseKey("preview-only");
                await privateApi.List(new(Area.Favorites), false, ct);
                Check(library.Load("public", new Route(Area.Favorites).Endpoint()) == null, "account data never in public cache");
                library.SetKey("other-test-account");
                Check(library.Load(privateApi.Scope, new Route(Area.Favorites).Endpoint()) == null, "key replacement invalidates previous account responses");
            }
            Check(!Directory.GetFiles(root, "*.sqlite*").Any(p => File.ReadAllBytes(p).AsSpan().IndexOf(Encoding.UTF8.GetBytes(key)) >= 0), "no cleartext key in SQLite files");
            using (var library = new LocalLibrary(root))
            using (var http = new Transport(new ReviewSource()) { Offline = true })
            {
                var api = new Catalog(http, library);
                Check(library.ReadKey() == "other-test-account" && !library.Settings.Preload && library.Settings.Mode == ReadingMode.Spread, "key and preferences survive restart");
                Check(library.Find(card.Id) is { Page: 23, Saved: > 0, Downloaded: > 0 } && library.Recent().Count == 12, "progress, downloads, searches and saves survive restart");
                var saved = await api.List(new(), true, ct);
                Check(saved.Stale && saved.Value.Result.Length == 24, "offline list replay after restart");
                Check((await api.Details(card.Id, false, ct)).Value.Pages.Length == 64, "offline detail replay after restart");
                await Expect(async () => await api.Details(100, false, ct), ErrorKind.Offline, "offline miss reported");
                library.ForgetHistory(); library.ClearCache();
                Check(library.Find(card.Id) is { Saved: > 0, Downloaded: > 0, Page: 0 } && library.Recent().Count == 0, "selective history clearing");
                await Expect(async () => await api.Details(card.Id, false, ct), ErrorKind.Offline, "response cache cleared");
                library.SetKey(null);
                Check(library.ReadKey() == null, "local sign out");
                for (int i = 0; i < 55; i++) library.Mark(ReviewSource.Sample(910001 + i), true);
                var second = library.Local(new(Area.Saved, Page: 2));
                Check(second.Total == 56 && second.NumPages == 2 && second.Result.Length == 8, "paginated local library");
            }
        }
        finally { Directory.Delete(root, true); }
    }
}
