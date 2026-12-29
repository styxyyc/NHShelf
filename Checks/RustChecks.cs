using NativeShelf.Core;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using NativeShelf.Mobile;
using NativeShelf.UI;
using System.Text.Json;

namespace NativeChecks;

internal static partial class Program
{
    static async Task ShelfRestartChecks()
    {
        var root=Fresh();
        const int id=820003;
        var nic=LanInterface.Available().Single(n=>n.Address.Equals(IPAddress.Loopback));
        int port;
        using (var listener=new System.Net.Sockets.TcpListener(IPAddress.Loopback,0)) {
            listener.Start();
            port=((IPEndPoint)listener.LocalEndpoint).Port;
        }
        using var client=new HttpClient(new HttpClientHandler {UseProxy=false});
        client.DefaultRequestHeaders.Add("X-NHShelf","mobile");
        client.DefaultRequestHeaders.Add("Origin",$"http://127.0.0.1:{port}");
        try {
            for(int boot=0;boot<2;boot++) {
                var source=new ReviewSource();
                var desk=new NativeShelf.Bookshelf.Shelf(root,source,true);
                var session=new Session(desk,source,true);
                var shell=Offscreen(session,new(Area.Mobile));
                try {
                    shell.Show();
                    await shell.Ready;
                    await shell.SwitchMobile(nic,port,trustDevices:true);
                    var host=shell.Mobile ?? throw new Exception("No loopback host");
                    var card=ReviewSource.Sample(id);
                    if(boot==0) {
                        desk.Visit(card,4);
                        using var pair=await client.PostAsJsonAsync(host.Url+"api/pair",new {code=host.Pairing.Current.Scan,remember=true});
                        pair.EnsureSuccessStatusCode();
                    }
                    Check(host.Pairing.Devices.Single().Trusted,"trusted device restored");
                    var item=desk.Books.Items[id];
                    var edit=new {id,edition=ShelfFiles.SiteEdition(item.Cover,item.Pages),total=item.Pages,
                        @base=new {page=4,furthest=4,favorite=false,later=false},
                        value=new {page=boot==0?8:6,furthest=boot==0?8:6,favorite=false,later=false}};
                    Task<HttpResponseMessage> Push()=>client.PostAsJsonAsync(host.Url+"api/action",new {op="shelfSync",version=1,profile="guest",items=new[]{edit}});
                    if(boot==1) Check(desk.Find(id)?.Page==8,"progress reopened from disk");
                    using var reply=await Push();
                    reply.EnsureSuccessStatusCode();
                    var row=(await reply.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("changes")[0];
                    Check(row.GetProperty("same").GetBoolean() && row.GetProperty("conflict").GetBoolean()==(boot==1)
                        && row.GetProperty("value").GetProperty("page").GetInt32()==8,"Apple shape and stale baseline");
                    if(boot==1) {
                        session.Api.UseKey("synthetic-other");
                        using var switched=await Push();
                        Check(!switched.IsSuccessStatusCode && desk.Find(id)?.Page==8,"old account denied");
                        host.Pairing.Revoke(host.Pairing.Devices.Single().Id);
                        using var revoked=await Push();
                        Check(revoked.StatusCode==HttpStatusCode.Unauthorized,"revoked grant denied");
                    }
                } finally {
                    await shell.SwitchMobile(null);
                    desk.EndSession();
                    shell.Close();
                }
            }
        } finally { Directory.Delete(root,true); }
    }

    static async Task RustLanChecks(bool peer=false)
    {
        Check(RustCore.Available,"LAN progress uses Rust");
        var root=Fresh();
        var demo=new ReviewSource {DelayMs=2};
        var desk=new NativeShelf.Bookshelf.Shelf(root,demo,true);
        var shell=Offscreen(new Session(desk,demo,true),new(Area.Mobile));
        try {
            shell.Show();
            await shell.Ready;
            await shell.SwitchMobile(LanInterface.Available().Single(n=>n.Address.Equals(IPAddress.Loopback)),0);
            var host=shell.Mobile ?? throw new Exception("loopback host failed");
            if (peer) {
                var handshake=Environment.GetEnvironmentVariable("NHSHELF_PEER_FILE")!;
                const int sample=820003;
                bool automatic=Environment.GetEnvironmentVariable("NHSHELF_SYNC_PEER")=="auto";
                bool sync=automatic||Environment.GetEnvironmentVariable("NHSHELF_SYNC_PEER")=="1";
                if(sync) {
                    desk.Visit(ReviewSource.Sample(sample),4);
                    desk.Books.Favorites.Remove(sample);
                    desk.Books.ReaderState.Later.Remove(sample);
                }
                await File.WriteAllTextAsync(handshake,JsonSerializer.Serialize(new { port=host.Port, code=host.Pairing.Current.Scan }));
                try {
                    if(automatic) {
                        for(int i=0;i<220 && desk.Find(sample)?.Page!=7;i++) await Task.Delay(100);
                        Check(desk.Find(sample)?.Page==7,"reader exit automatically uploaded");
                        desk.Visit(ReviewSource.Sample(sample),9);
                        for(int i=0;i<180 && host.Pairing.Devices.Length!=0;i++) await Task.Delay(100);
                        Check(host.Pairing.Devices.Length==0,"automatic client logged out");
                        return;
                    }
                    if(sync) {
                        for(int i=0;i<600 && desk.Find(sample)?.Page!=8;i++) await Task.Delay(100);
                        Check(desk.Find(sample)?.Page==8 && desk.Books.Favorites.Contains(sample)
                            && desk.Books.ReaderState.Later.ContainsKey(sample),"Android continued and saved");
                        desk.Visit(ReviewSource.Sample(sample),10);
                    }
                    for(int i=0;i<600 && desk.Find(820003)?.Page!=2;i++) await Task.Delay(200);
                    Check(desk.Find(820003)?.Page==2,"Android paired reread");
                    if(sync) {
                        Check(desk.Books.Visits.Single(v=>v.Id==sample).Furthest==10 &&
                            !desk.Books.Favorites.Contains(sample) && !desk.Books.ReaderState.Later.ContainsKey(sample),
                            "watermark and removals");
                        for(int i=0;i<50 && host.Pairing.Devices.Length!=0;i++) await Task.Delay(100);
                        Check(host.Pairing.Devices.Length==0,"Android logout revoked grant");
                    }
                } finally { File.Delete(handshake); }
                return;
            }
            using var client=new HttpClient(new HttpClientHandler {UseProxy=false}){BaseAddress=new Uri(host.Url)};
            client.DefaultRequestHeaders.Add("X-NHShelf","mobile");
            client.DefaultRequestHeaders.Add("Origin",host.Url.TrimEnd('/'));
            using var paired=await client.PostAsJsonAsync("api/pair",new {code=host.Pairing.Current.Scan});
            paired.EnsureSuccessStatusCode();
            async Task<JsonElement> Send(object request) {
                using var reply=await client.PostAsJsonAsync("api/action",request);
                reply.EnsureSuccessStatusCode();
                return await reply.Content.ReadFromJsonAsync<JsonElement>();
            }
            const int id=820003;
            await Send(new {op="read",id});
            var saved=await Send(new {op="progress",id,page=4,basePage=0});
            Check(saved.GetProperty("page").GetInt32()==4 && desk.Find(id)?.Page==4,"paired mobile write");
            desk.Visit(ReviewSource.Sample(id),8);
            var stale=await Send(new {op="progress",id,page=5,basePage=4});
            Check(stale.GetProperty("conflict").GetBoolean() && desk.Find(id)?.Page==8,"offline replay cannot overwrite desktop");
            var reread=await Send(new {op="progress",id,page=2,basePage=8});
            Check(reread.GetProperty("furthest").GetInt32()==8 && desk.Find(id)?.Page==2,"paired reread");
        } finally {
            await shell.SwitchMobile(null);
            desk.EndSession();
            shell.Close();
        }
    }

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
