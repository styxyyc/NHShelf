using NativeShelf.Core;
using System.IO;
using System.Text.Json;

namespace NativeChecks;

internal static partial class Program
{
    static void RustImportChecks()
    {
        var fields=RustCore.ComicInfo("<ComicInfo><Penciller>A</Penciller><Web>https://nhentai.net/g/42/</Web></ComicInfo>"u8.ToArray());
        Check(fields?["Penciller"]=="A" && fields["Web"].EndsWith("/42/"),"native XML fields");
        var file=Path.GetFullPath("../../../../../Core/samples/catalog.cbz",AppContext.BaseDirectory);
        var actual=Packages.Probe(file,default);
        Check(actual is {Title:"海 & 风", Artist:"Lee", Language:"chinese", Pages:3, Conflicting:false},
            "Windows native import policy");
    }

    static void RustReaderChecks()
    {
        Check(RustCore.Available,"native reader bound");
        string file=Path.Combine(Fresh(),"漫画.cbz");
        File.Copy(Path.GetFullPath("../../../../../Core/samples/pages.cbz",AppContext.BaseDirectory),file);
        var reader=new Packages.ArchiveReader();
        var book=reader.Describe(new Card(42),file,default);
        var stamp=Packages.ArchiveStamp.Check(file);
        Check(book.NumPages==3,"actual reader index");
        using(var zip=System.IO.Compression.ZipFile.OpenRead(file)) {
            int page=0;
            foreach(int n in new[]{1,2,10}) {
                var entry=zip.GetEntry($"漫画/{n}.png")!;
                var actual=reader.Read(new(stamp,3,++page),default);
                using var expected=new MemoryStream();
                using var source=entry.Open();
                source.CopyTo(expected);
                Check(actual.SequenceEqual(expected.ToArray()),$"reader page {n}");
                if(page==1) {
                    Check(RustCore.nh_read_member(file,entry.FullName,entry.Crc32,actual,(nuint)actual.Length,()=>1)==2,
                        "cancel native member");
                    Check(RustCore.nh_read_member(file,entry.FullName,entry.Crc32^1,actual,(nuint)actual.Length,()=>0)==2,
                        "reject stale CRC");
                }
            }
        }
        using var exclusive=File.Open(file,FileMode.Open,FileAccess.Read,FileShare.None);
        Check(exclusive.Length>0,"release after reads");
    }

    static void RustShelfChecks()
    {
        Check(RustCore.Available, "bound shelf core");
        var prior = JsonSerializer.Deserialize<NativeShelf.Bookshelf.Visit>("""{"Id":42,"Page":8,"Total":10,"At":"2025-01-01T00:00:00"}""")!;
        var reread = NativeShelf.Bookshelf.Visit.Next(prior,42,2,10,DateTime.Now);
        Check(reread.Page == 2 && reread.Furthest == 8, "legacy visit and reread");
        Check(NativeShelf.Bookshelf.Visit.Next(reread,42,1,12,DateTime.Now).Furthest == 1, "different page count");
        Check(RustCore.Progress(8,8,7,4,10)==0 && RustCore.Progress(8,8,7,8,10)==8 &&
              RustCore.Progress(8,8,8,2,10)==8, "stale LAN write, retry and deliberate reread");
        var root=Fresh();
        var db=new NativeShelf.Bookshelf.Library();
        db.Visits.Add(reread);
        db.Save(root);
        var restored=NativeShelf.Bookshelf.Library.Load(root);
        Check(restored.Visits.Single() is { Page:2, Furthest:8 }, "isolated SQLite round trip");
    }

    static async Task RustChecks()
    {
        Check(RustCore.Available, "bound Rust DLL");
        Check(new Route(Area.Search, "海 +&/?", Page: 2, Sort: "invalid").Endpoint() ==
            "search?query=%E6%B5%B7%20%2B%26%2F%3F&sort=date&page=2", "escaped query and fallback sort");
        Check(new Route(Area.Favorites, "a b").Endpoint() == "favorites?sort=favorited&page=1&q=a%20b" &&
            new Route(Area.Tag, Id: 42).Endpoint() == "galleries/tagged?tag_id=42&sort=date&page=1&per_page=24",
            "favorite and tag cache paths");
        var list = RustCore.ListingFrom("""{"result":[{"id":2,"english_title":"A"},{"id":1,"blacklisted":true},{"id":2}],"num_pages":3,"total":9}"""u8.ToArray(), false);
        Check(list is { Result: [{ Id: 2, EnglishTitle: "A" }], NumPages: 3, Total: 9 } &&
            RustCore.ListingFrom("""[{"id":1}]"""u8.ToArray(), true).Result.Length == 1, "list filtering, duplicate and hot");
        try { RustCore.ListingFrom("""{"result":[{"id":1}],"num_pages":0}"""u8.ToArray(), false); throw new Exception(); }
        catch (JsonException) { Check(true, "reject inconsistent pagination"); }
        Check(!RustCore.nh_range_matches(4,10,3,9,10,7) &&
            RustCore.nh_range_matches(4,10,4,9,10,-1), "range bounds and chunked response");
        await RecoveryChecks(firstOnly:true);
    }
}
