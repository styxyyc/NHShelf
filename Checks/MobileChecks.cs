using NativeShelf.Bookshelf;
using NativeShelf.Core;
using NativeShelf.Mobile;
using NativeShelf.UI;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows.Controls;
using System.Windows.Media.Imaging;

namespace NativeChecks;

internal static partial class Program
{
    sealed class TrustedFixture : Pairing.ITrustedDevices
    {
        Pairing.SavedGrant[] stored=[];
        public Pairing.SavedGrant[] Load()=>stored;
        public void Replace(Pairing.SavedGrant[] grants)=>stored=grants;
    }
    static void TrustedPairingChecks()
    {
        var now=DateTimeOffset.UtcNow;
        var saved=new TrustedFixture();
        Pairing Boot(){var auth=new Pairing(()=>now);auth.Restore(saved);return auth;}
        const string login="http://192.168.1.15:8787/";
        var ip=IPAddress.Parse("192.168.1.2");
        var first=Boot();
        Check(first.TryPair(first.Current.Digits,ip).Key==null,"remembering a device requires the matching local origin");
        var temporary=first.TryPair(first.Current.Scan,ip,login).Key!;
        Check(first.Authorize(temporary,ip,out _,out var tempSession,login)&&tempSession.TrustedId==null&&saved.Load().Length==0,
            "temporary device stays out of the trust ledger on a LAN listener");
        var key=first.TryPair(first.Current.Digits,ip,login,true,"iPhone").Key!;
        var entry=saved.Load().Single();
        Check(entry.Digest!=key&&!JsonSerializer.Serialize(entry).Contains(login),"restored data includes neither raw cookie nor login name");
        first.Revoke(close:true);now=now.AddDays(8);
        var second=Boot();
        Check(!second.Authorize(temporary,ip,out _,out _,login)&&second.Devices.Single() is {Kind:"iPhone",TrustedUntil:not null},
            "only the selected device is trusted across restarts");
        Check(second.Authorize(key,ip,out _,out var catalog,login)&&catalog.TrustedId==entry.Digest,
            "trusted LAN device survives process shutdown and eight days idle");
        Check(!second.Authorize(key,ip,out _,out _,"http://192.168.1.16:8787/")&&
            !second.Authorize(key,IPAddress.Parse("192.168.1.3"),out _,out _,login),
            "remembered device still requires original host and local device address");
        now=now.AddDays(23);
        Check(!Boot().Authorize(key,ip,out _,out _,login)&&saved.Load().Length==0,"trusted device expires at thirty days without extending on read");
        var third=Boot();
        var next=third.TryPair(third.Current.Digits,ip,login,true).Key!;
        third.Logout(next,login);
        Check(!Boot().Authorize(next,ip,out _,out _,login),"signed-out trusted device stays signed out after restart");
        var trustedHost=Boot();
        string NewKey(int days)=>trustedHost.TryPair(trustedHost.Current.Scan,ip,login,true,"iPhone",days).Key!;
        Check(NewKey(-1)==null&&NewKey(2)==null&&NewKey(366)==null&&
            trustedHost.TryPair(trustedHost.Current.Scan,ip,login,false,"iPhone",0).Key==null,
            "invalid durations and implicit permanent grants are refused");
        var persistent=NewKey(0);
        Check(persistent!=null&&trustedHost.Devices.Single().Permanent,
            "permanent LAN grant requires an explicit selection");
        var start=now;
        var finite=Pairing.TrustPeriods.Where(d=>d>0).Select(d=>(days:d,key:NewKey(d))).ToArray();
        foreach(var item in finite)
        {
            now=start.AddDays(item.days).AddSeconds(-1);
            var before=Boot().Authorize(item.key,ip,out _,out var doc,login)&&doc.TrustedUntil==start.AddDays(item.days)&&!doc.Permanent;
            now=now.AddSeconds(1);
            Check(before&&!Boot().Authorize(item.key,ip,out _,out _,login),$"fixed {item.days}-day trust keeps its exact expiry through restarts");
        }
        now=start.AddYears(12);
        var latest=Boot();
        Check(latest.Authorize(persistent,ip,out _,out var restored,login)&&restored.Permanent&&restored.TrustedUntil==null&&latest.Devices.Length==1,
            "permanent host record survives 12 simulated years, independent of browser cookie retention");
        latest.Revoke(latest.Devices.Single().Id);
        Check(!Boot().Authorize(persistent,ip,out _,out _,login),"permanent trust can be revoked individually across restarts");
    }
    static async Task MobileChecks(string mode)
    {
        var root=Fresh();
        bool completed=false;
        var demo=new ReviewSource {DelayMs=2};
        var desk=new Shelf(root,demo,true);
        var shell=Offscreen(new Session(desk,demo,true),new(Area.Mobile));
        var loopback=LanInterface.Available().Single(n=>n.Address.Equals(IPAddress.Loopback));
        var nic=mode=="--mobile-lan"?LanInterface.Available().First(n=>LanInterface.IsPrivate(n.Address)):loopback;
        try
        {
            shell.Show();await shell.Ready;
            Check(shell.Mobile==null,"opening Mobile does not start a server");
            Check(LanInterface.IsPrivate(IPAddress.Parse("192.168.0.3"))&&
                LanInterface.IsPrivate(IPAddress.Parse("10.42.2.90"))&&LanInterface.IsPrivate(IPAddress.Parse("172.31.0.99"))&&
                !LanInterface.IsPrivate(IPAddress.Parse("172.32.0.1"))&&!LanInterface.IsPrivate(IPAddress.Any)&&
                !LanInterface.IsPrivate(IPAddress.Parse("100.100.100.100"))&&!LanInterface.IsPrivate(IPAddress.Parse("1.1.1.1")),
                "only RFC1918 interfaces plus explicit loopback preview");
            var lan=new LanInterface(IPAddress.Parse("192.168.42.17"),23,"test");
            Check(lan.Allows(IPAddress.Parse("192.168.43.3"))&&!lan.Allows(IPAddress.Parse("192.168.41.3"))&&
                !lan.Allows(IPAddress.Parse("10.0.0.2"))&&!lan.Allows(IPAddress.IPv6Loopback),"subnet boundaries including non-octet masks");
            var now=DateTimeOffset.UtcNow;
            var auth=new Pairing(()=>now);
            var qr=auth.Current;
            now=now.AddMinutes(6);
            Check(auth.TryPair(qr.Scan,IPAddress.Loopback).Key==null,"expired QR rejected");
            var ticket=auth.Current;
            var (token,_)=auth.TryPair(ticket.Digits,IPAddress.Loopback);
            Check(auth.Authorize(token,IPAddress.Loopback,out var first,out var catalog)&&
                !auth.Authorize(token,IPAddress.Parse("127.0.0.2"),out _,out _)&&auth.TryPair(ticket.Scan,IPAddress.Loopback).Key==null,
                "session is device-bound and a ticket can be used once");
            var other=auth.TryPair(auth.Current.Scan,IPAddress.Loopback).Key;
            Check(auth.Authorize(token,IPAddress.Loopback,out _,out var same)&&ReferenceEquals(same,catalog)&&
                auth.Authorize(other,IPAddress.Loopback,out _,out var independent)&&!ReferenceEquals(independent,catalog),
                "each browser retains a separate catalog, even on the same device");
            now=now.AddHours(13);
            Check(!auth.Authorize(token,IPAddress.Loopback,out _,out _)&&first.IsCancellationRequested,"idle timeout cancels active work");
            for(int i=0;i<6;i++)auth.TryPair("bad",IPAddress.Loopback);
            Check(auth.TryPair(auth.Current.Scan,IPAddress.Loopback).Limited,"pairing attempt limit enforced");
            now=now.AddMinutes(2);Check(auth.TryPair(auth.Current.Scan,IPAddress.Loopback).Key!=null,"pairing recovers after cooldown");
            // Known module matrices produced independently with ReportLab,
            // byte mode, error correction L and mask 0, without the quiet zone.
            static string SymbolHash(string url)=>Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(string.Concat(PairingQr.Rows(url)))));
            Check(SymbolHash("http://192.168.255.255:65535/#ABCDEFGHIJKLMNOPQRSTUV")==
                "CB6FF481220DB497FA37FD9E5CC56B119949D1C890EFC3C9ED97C3C0E544835B","one-time LAN QR matches a known symbol");
            Check(PairingQr.Rows("http://192.168.255.255:65535/#trust=ABCDEFGHIJKLMNOPQRSTUV").Length>=29,
                "LAN scan with optional device trust fits the extended QR symbol");
            if(mode=="--mobile-browser")
            {
                desk.Visit(ReviewSource.Sample(820007),12);
                desk.Visit(ReviewSource.Sample(820005),7);
                desk.Visit(ReviewSource.Sample(820001),16);
                desk.Mark(ReviewSource.Sample(820008),true);
            }
            await shell.SwitchMobile(nic,mode=="--mobile-lan"?8787:0);
            if(shell.Mobile is not {} host)
            {
                await using var debug=new MobileHost(shell);
                await debug.Start(nic,mode=="--mobile-lan"?8787:0);
                throw new Exception("Desktop cannot start the server.");
            }
            host.OnError=e=>{if(e is not (UserError or JsonException or OperationCanceledException))Console.WriteLine("server: "+e);};
            Check(host.Running&&host.Adapter==nic&&host.Port>0,"Kestrel bound one interface");
            if(mode=="--mobile-browser")
            {
                // Private process pipe between this throwaway demo and the local browser tests.
                Console.WriteLine("READY "+JsonSerializer.Serialize(new {url=host.Url,code=host.Pairing.Current.Digits,scan=host.ScanUrl}));
                while(true)
                {
                    var next=await Task.Run(Console.ReadLine).WaitAsync(TimeSpan.FromMinutes(15));
                    if(next=="pair")
                        Console.WriteLine("READY "+JsonSerializer.Serialize(new {url=host.Url,code=host.Pairing.Current.Digits,scan=host.ScanUrl}));
                    else if(next=="trust"||next=="ordinary")
                    {
                        var port=host.Port;
                        await shell.SwitchMobile(null);
                        await shell.SwitchMobile(loopback,port,true,next=="trust");
                        host=shell.Mobile??throw new Exception("Test LAN listener failed to restart");
                        Console.WriteLine("READY "+JsonSerializer.Serialize(new {url=host.Url,code=host.Pairing.Current.Digits,scan=host.ScanUrl}));
                    }
                    else if(next=="revoke"){host.DisconnectAll();Console.WriteLine("REVOKED");}
                    else break;
                }
                return;
            }
            if(mode=="--mobile")
            {
                TrustedPairingChecks();
                await Snapshot(shell,"mobile-access");
                var image=Children<Image>(shell.Body).First(i=>i.Source is BitmapSource {PixelWidth:296});
                Check(image.Source!=null,"desktop QR and pairing panel rendered");
            }
            var cookies=new CookieContainer();
            using var client=new HttpClient(new HttpClientHandler{UseProxy=false,CookieContainer=cookies}){BaseAddress=new Uri(host.Url),Timeout=TimeSpan.FromSeconds(35)};
            var html=await client.GetStringAsync("");
            Check(html.Contains("viewport-fit=cover")&&html.Contains("NHShelf")&&!html.Contains("preview-only"),"public shell contains no library data");
            var worker=await client.GetStringAsync("sw.js");
            Console.WriteLine("WEB "+MobileHost.WebVersion);
            var script=System.Text.RegularExpressions.Regex.Match(html,"/static/[A-F0-9]{20}/main.js").Value;
            Check(script.Length>0&&worker.Contains(script)&&!worker.Contains("/api/")&&!worker.Contains("/media/")&&
                (await client.GetStringAsync("app.webmanifest")).Contains("standalone"),"mobile build version and public offline shell share one version");
            var module=await client.GetAsync(script);
            using(var encoded=new HttpRequestMessage(HttpMethod.Get,script))
            {
                encoded.Headers.AcceptEncoding.ParseAdd("gzip");
                using var packed=await client.SendAsync(encoded);
                var data=await packed.Content.ReadAsByteArrayAsync();
                using var gzip=new System.IO.Compression.GZipStream(new MemoryStream(data),System.IO.Compression.CompressionMode.Decompress);
                using var decoded=new MemoryStream();await gzip.CopyToAsync(decoded);
                var plain=await module.Content.ReadAsByteArrayAsync();
                Check(packed.Headers.Vary.Contains("Accept-Encoding")&&packed.Headers.ETag!=module.Headers.ETag&&
                    data.Length<decoded.Length*.65&&decoded.ToArray().SequenceEqual(plain),
                    "public module compressed without changing content, representation-specific ETag");
                Console.WriteLine($"Mobile main module {decoded.Length} -> {data.Length} bytes");
                using var brMessage=new HttpRequestMessage(HttpMethod.Get,script);
                brMessage.Headers.AcceptEncoding.ParseAdd("gzip, br");
                using var compact=await client.SendAsync(brMessage);
                var br=await compact.Content.ReadAsByteArrayAsync();
                using var decoder=new BrotliStream(new MemoryStream(br),CompressionMode.Decompress);
                using var result=new MemoryStream();await decoder.CopyToAsync(result);
                Check(compact.Content.Headers.ContentEncoding.Contains("br")&&br.Length<plain.Length*.65&&
                    compact.Headers.ETag!=packed.Headers.ETag&&result.ToArray().SequenceEqual(plain),
                    "Brotli phone bundle round trip and representation-specific ETag");
                Console.WriteLine($"Mobile main bundle Brotli {br.Length} bytes");
            }
            using(var validate=new HttpRequestMessage(HttpMethod.Get,script))
            {
                validate.Headers.IfNoneMatch.Add(module.Headers.ETag!);
                Check(module.Headers.CacheControl?.MaxAge==TimeSpan.FromDays(365)&&(await client.SendAsync(validate)).StatusCode==HttpStatusCode.NotModified,
                    "immutable modules and conditional responses");
            }
            var touch=await client.GetByteArrayAsync("apple-touch-icon.png");
            Check(touch.Length>1024&&touch[0]==137&&touch[1]==80,"Home Screen icon uses the embedded original PNG");
            var day=await client.GetByteArrayAsync("mark-light.png");
            var night=await client.GetByteArrayAsync("mark-dark.png");
            Check(touch.SequenceEqual(day)&&night.Length>1024&&night[0]==137&&!night.SequenceEqual(day),
                "both appearance assets are available before pairing");
            Check((await client.GetAsync("media/820001/cover/1")).StatusCode==HttpStatusCode.Unauthorized,"images require pairing");
            Check((await client.PostAsJsonAsync("api/pair",new {code=host.Pairing.Current.Digits})).StatusCode==HttpStatusCode.Forbidden,
                "cross-site simple requests blocked");
            client.DefaultRequestHeaders.Add("X-NHShelf","mobile");
            client.DefaultRequestHeaders.Add("Origin",host.Url.TrimEnd('/'));
            using(var bad=new HttpRequestMessage(HttpMethod.Get,"/"))
            {
                bad.Headers.Host="foreign.invalid";
                Check((await client.SendAsync(bad)).StatusCode==HttpStatusCode.Forbidden,"foreign host blocked");
            }
            using(var bad=new HttpRequestMessage(HttpMethod.Post,"api/pair"){Content=JsonContent.Create(new {code=host.Pairing.Current.Digits})})
            {
                bad.Headers.Add("Origin","http://foreign.invalid");
                Check((await client.SendAsync(bad)).StatusCode==HttpStatusCode.Forbidden,"foreign origin blocked");
            }
            Check((await client.PostAsJsonAsync("api/action",new {op="state"})).StatusCode==HttpStatusCode.Unauthorized,"private route is locked");
            var proof=host.Pairing.Current;
            Check((await client.GetFromJsonAsync<JsonElement>("api/pair-options")).GetProperty("days").GetInt32()==0&&
                (await client.PostAsJsonAsync("api/pair",new{code=proof.Digits,remember=true})).StatusCode==HttpStatusCode.UnprocessableEntity,
                "default LAN listener refuses persistent browser grants");
            Check((await client.PostAsJsonAsync("api/pair",new {code="bad"})).StatusCode==HttpStatusCode.Unauthorized,"wrong code denied");
            var paired=await client.PostAsJsonAsync("api/pair",new {code=proof.Scan});
            Check(paired.IsSuccessStatusCode&&host.Pairing.Devices.Length==1,"one-time QR accepted");
            var setCookie=paired.Headers.GetValues("Set-Cookie").Single().ToLowerInvariant();
            Check(setCookie.Contains("httponly")&&setCookie.Contains("samesite=strict")&&paired.Headers.CacheControl?.NoStore==true,
                "session is HttpOnly and same-site, no cached private response");
            Check((await client.PostAsJsonAsync("api/pair",new {code=proof.Digits})).StatusCode==HttpStatusCode.Unauthorized,"cannot replay manual code");
            async Task<JsonElement> Act(object command)
            {
                using var reply=await client.PostAsJsonAsync("api/action",command);
                var text=await reply.Content.ReadAsStringAsync();
                if(!reply.IsSuccessStatusCode)throw new Exception($"{command} returned {reply.StatusCode}: {text}");
                if(text.Contains("preview-only")||text.Contains("downloadFolder")||text.Contains("dpapi")||text.Contains("NHNativeTests-")
                    ||text.Contains("https://i1.")||text.Contains("galleries/"))throw new Exception("Unexpected private field");
                return JsonSerializer.Deserialize<JsonElement>(text);
            }
            async Task<bool> Denied(object command)=>(int)(await client.PostAsJsonAsync("api/action",command)).StatusCode is >=400 and <500;
            Check((await Act(new {op="state"})).GetProperty("demo").GetBoolean(),"bound to demo session");
            Check(await Denied(new {op="state",file="hidden"})&&await Denied(new {op="files",view="open"})&&
                await Denied(new {op="list",view="latest",page=-1}),"strict request format and action allowlist");
            Check(await Denied(new {op="setting",view="network",name="invalid"})&&await Denied(new {op="forget",view="history"}),"unknown preferences and missing confirmation rejected");
            Check((await Act(new {op="list",view="latest"})).GetProperty("items").GetArrayLength()==24,"latest page");
            Check((await Act(new {op="list",view="hot"})).GetProperty("items").GetArrayLength()==12,"popular page");
            Check((await Act(new {op="list",view="search",query="language:chinese",on=true})).GetProperty("items")[0].GetProperty("language").GetString()=="中文",
                "search, language labels and recent query");
            Check((await Act(new {op="parse",query="/g/820003/8/"})).GetProperty("page").GetInt32()==8,"site link parser");
            Check((await Act(new {op="tags",view="artist"})).GetProperty("items").GetArrayLength()>0,"artist directory");
            Check((await Act(new {op="list",view="tag",id=4})).GetProperty("artist").GetProperty("id").GetInt32()==4,"tagged works");
            Check((await Act(new {op="random"})).GetProperty("id").GetInt32()>0,"random book");
            var cover=await client.GetByteArrayAsync("media/820001/cover/1");
            Check(cover.Length>100&&cover[0]==255,"mobile cover decoded and served");
            var calls=demo.Requests;
            Check((await client.GetByteArrayAsync("media/820001/cover/1")).SequenceEqual(cover)&&demo.Requests==calls,
                "encoded cover reused within authorized session");
            Task<HttpResponseMessage> DevicePage(int id,string ticket,int page)=>client.PostAsJsonAsync("api/device-page",
                new {op="devicePage",id,text=ticket,page});
            Check(await Denied(new {op="deviceBook",id=820003})&&await Denied(new {op="deviceBook",id=999998,confirm=true}),
                "device download requires a known book and explicit intent");
            var manifest=await Act(new {op="deviceBook",id=820003,confirm=true});
            var hash=manifest.GetProperty("fingerprint").GetString()!;
            Check(!(await DevicePage(820003,"wrong",1)).IsSuccessStatusCode&&!(await DevicePage(820003,hash,23)).IsSuccessStatusCode,
                "device pages bound to gallery, manifest and page range");
            using(var received=await DevicePage(820003,hash,1))
                Check(received.IsSuccessStatusCode&&received.Content.Headers.ContentType?.MediaType=="image/png"&&
                    !File.Exists(shell.Artwork.FileFor("galleries/820003/1.png"))&&desk.PendingCount==0&&desk.FileCount==0&&
                    desk.Books.History.Count==0&&desk.Books.Visits.Count==0,"device-only page bypasses desktop file, history, queue and reading journal");
            await Act(new {op="setting",view="network",name="Download",on=false});
            Check(!(await DevicePage(820003,hash,2)).IsSuccessStatusCode&&await Denied(new {op="deviceBook",id=820003,confirm=true}),
                "download permission rechecked during an active transfer");
            await Act(new {op="setting",view="network",name="Download",on=true});
            await Act(new {op="preview",id=820003});
            Check(desk.Books.Visits.Count==0,"quick preview does not count as history");
            var detail=await Act(new {op="detail",id=820003});
            Check(detail.GetProperty("related").GetArrayLength()>0&&desk.Find(820003)?.Page==0,"detail, related and visit without progress");
            Check((await Act(new {op="comments",id=820003})).GetProperty("items").GetArrayLength()>0,"comments");
            var leaf=await client.GetByteArrayAsync("media/820003/page/4");
            Check(leaf.Length>100&&leaf[0]==137&&desk.Find(820003)?.Page==0,"full-resolution page does not auto-commit progress");
            Check(await Denied(new {op="progress",id=820003,page=9999}),"unavailable page cannot be committed");
            await Act(new {op="progress",id=820003,page=4});
            await Act(new {op="bookmark",id=820003,view="read",page=4,on=true});
            await Act(new {op="later",id=820003,on=true});
            Check(desk.Find(820003) is {Page:4,Saved:>0}&&desk.Settings.Bookmarks.Count==1,"progress, saved queue and bookmarks shared with desktop");
            await Act(new {op="sync",view="full"});
            await Until(()=>!desk.Syncing);
            Check(desk.FavoriteCount==2,"unified favorites sync");
            Check((await Act(new {op="list",view="official",query="在轨道"})).GetProperty("total").GetInt32()==1&&desk.FavoriteCount==2,"official search preserves other favorites");
            await Act(new {op="favorite",id=820001,on=true});
            Check(desk.HasFavorite(820001)&&demo.SnapshotFavorites().Contains(820001),"favorite confirmed by upstream");
            Check(await Denied(new {op="favorite",id=820001,on=false}),"removal needs deliberate confirmation");
            await Act(new {op="favorite",id=820001,on=false,confirm=true});
            Check(!desk.HasFavorite(820001)&&!demo.SnapshotFavorites().Contains(820001),"unfavorite committed exactly once");
            await Act(new {op="group",id=820003,on=true,name="合成分组"});
            await Act(new {op="rule",name="筛选",on=true,filter=new {group="合成分组"}});
            var filtered=await Act(new {op="list",view="favorites",filter=new {group="合成分组",reading=2}});
            Check(filtered.GetProperty("total").GetInt32()==1&&desk.Books.Rules.Count==1,"stored groups, filters and reading states");
            await Act(new {op="selection",view="favorites",source="all",filter=new {group="合成分组"},on=true,confirm=true});
            Check(desk.IsSelected(820003)&&desk.SelectedCount==1,"batch-select matching collection");
            await Act(new {op="importIds",text="#820009 820009 /g/820011/",confirm=true});
            Check(desk.SelectedCount==3,"deduplicated link import");
            await Act(new {op="enqueue",confirm=true});
            Check(desk.PendingCount==3&&desk.SelectedCount==0&&!desk.QueueBusy,"selection enters real queue without automatic download");
            await Act(new {op="transfer",view="first",id=820009});
            Check(desk.Books.Queue.First()==820009,"reprioritize waiting book");
            var pending=desk.Books.Queue.ToArray();
            await Act(new {op="favorite",id=820009,on=true});
            Check(desk.HasFavorite(820009)&&desk.Books.Queue.SequenceEqual(pending),"cover favorite preserves download queue and priority");
            await Act(new {op="favorite",id=820009,on=false,confirm=true});
            Check(!desk.HasFavorite(820009)&&desk.Books.Queue.SequenceEqual(pending),"removing a favorite keeps its pending download");
            await Act(new {op="rename",id=820009,on=true,edit=new {author="编辑部",series="",part="",work="春日"}});
            Check((await Act(new {op="queue"})).GetProperty("items")[0].GetProperty("filename").GetString()!.Contains("春日"),"rename and preview on desktop");
            await Act(new {op="transfer",view="remove",id=820009,confirm=true});
            await Act(new {op="transfer",view="remove",id=820011,confirm=true});
            await Act(new {op="transfer",view="start",confirm=true});
            await Until(()=>!desk.QueueBusy,30000);
            Check(desk.FileCount==1&&desk.PendingCount==0&&desk.Find(820003)?.File!=null,"actual demo CBZ download, validation and archive indexing");
            Check((await Act(new {op="diagnostics"})).GetProperty("items").GetArrayLength()==1&&
                (await Act(new {op="downloadLog"})).GetProperty("total").GetInt32()==1,"transfer diagnostics and history");
            await Act(new {op="setting",view="offline",on=true});
            int before=demo.Requests;
            Check((await Act(new {op="read",id=820003})).GetProperty("local").GetBoolean(),"local preferred offline");
            Check((await client.GetByteArrayAsync("media/820003/local/4")).Length>0&&before==demo.Requests,"local page served without network");
            var localPlan=await Act(new {op="deviceBook",id=820003,confirm=true});
            Check(localPlan.GetProperty("local").GetBoolean()&&(await DevicePage(820003,localPlan.GetProperty("fingerprint").GetString()!,1)).IsSuccessStatusCode&&
                before==demo.Requests,"existing CBZ can be copied to the device offline");
            using(var download=new ZipArchive(new MemoryStream(await client.GetByteArrayAsync("book/820003"))))
                Check(download.Entries.Count==22&&download.Entries.All(e=>e.Name.EndsWith(".png")),"image-only CBZ download to phone");
            Check((await client.GetAsync("book/unknown")).StatusCode==HttpStatusCode.NotFound&&
                (int)(await client.GetAsync("media/2/unknown/12")).StatusCode>=400,"no access to arbitrary files or scriptable media");
            using var archive=new MemoryStream();
            using(var zip=new ZipArchive(archive,ZipArchiveMode.Create,true))
            {
                for(int i=1;i<=3;i++){using var file=zip.CreateEntry(i+".png").Open();file.Write(ReviewArt.Draw(820005,i,true));}
                using var note=zip.CreateEntry("unrelated.txt").Open();note.Write("private file"u8);
            }
            async Task<HttpResponseMessage> Upload(string name)
            {
                var packet=new HttpRequestMessage(HttpMethod.Post,"api/import"){Content=new ByteArrayContent(archive.ToArray())};
                packet.Content.Headers.ContentType=new("application/octet-stream");
                packet.Headers.Add("X-Book-Name",Uri.EscapeDataString(name));
                return await client.SendAsync(packet);
            }
            Check(!(await Upload("../wrong.zip")).IsSuccessStatusCode,"unsafe filename rejected");
            var upload=await Upload("合成测试.zip");
            int local=(await upload.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();
            Check(LocalBooks.Independent(local)&&desk.Find(local)?.File!=null,"image ZIP from phone indexed");
            var duplicate=await Upload("重复.cbz");
            Check((await duplicate.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("duplicate").GetBoolean()&&desk.FileCount==2,"duplicate import preserves original");
            using(var download=new ZipArchive(new MemoryStream(await client.GetByteArrayAsync("book/"+local))))
                Check(download.Entries.Count==3,"unrelated ZIP entries excluded");
            Check(await Denied(new {op="favorite",id=local,on=true})&&await Denied(new {op="enqueue",id=local,confirm=true}),"independent IDs never sent to the site");
            await Act(new {op="setting",view="offline",on=false});
            await Act(new {op="setting",view="network",name="Search",on=false});
            Check(await Denied(new {op="list",view="search",query="new query"}),"network controls apply to mobile");
            await Act(new {op="setting",view="network",name="Search",on=true});
            await Act(new {op="follow",id=4,on=true});
            await Until(()=>desk.Books.Tracking.Artists.GetValueOrDefault(4)?.Latest.Length>0);
            Check((await Act(new {op="following"})).GetProperty("total").GetInt32()==1,"follow author and establish baseline");
            await Act(new {op="check",view="following",on=true});
            await Until(()=>!shell.Checking);
            var series=await Act(new {op="series",id=820003});
            Check(series.GetProperty("items").GetArrayLength()>=2,"series lookup and edition grouping");
            var needed=series.GetProperty("needed").GetInt32();
            await Act(new {op="seriesEdit",view="select",id=820003});
            Check(needed>0&&desk.SelectedCount==needed&&desk.PendingCount==0,"series selection excludes owned works, download is explicit");
            await Act(new {op="selection",view="clear",confirm=true});
            await Act(new {op="completion",refresh=true});
            Check((await Act(new {op="exclusions",view="artist",query="press"})).GetProperty("items")
                .EnumerateArray().Any(e=>e.GetProperty("key").GetString()=="artist:tide press"),"known names shared with the desktop exclusion picker");
            await Act(new {op="taste",taste=new {size=6,language=4,variety=25,useReading=true,filterEditions=false,exclude=Array.Empty<string>()}});
            await Act(new {op="explore",view="daily",refresh=true});
            await Until(()=>!desk.QueueLoading,30000);
            var offer=await Act(new {op="explore"});
            Check(offer.GetProperty("total").GetInt32()>0,"recommendation generator shared with desktop");
            int shown=offer.GetProperty("item").GetProperty("id").GetInt32();
            await Act(new {op="feedback",view="like",id=shown});
            Check((await Act(new {op="exploreHistory",view="like"})).GetProperty("total").GetInt32()>0,"recommendation feedback and history");
            await Act(new {op="feedback",view="next",id=shown});
            await Act(new {op="feedback",view="back",id=desk.Offered});
            Check(desk.Offered==shown,"back and forward through recommendations");
            await Act(new {op="detail",id=shown});
            await Act(new {op="favorite",id=shown,on=true});
            var afterSave=await Act(new {op="explore"});
            Check(desk.Offered==shown&&afterSave.GetProperty("item").GetProperty("favorite").GetBoolean(),
                "saving from detail keeps the current recommendation in place");
            await Act(new {op="read",id=shown});
            await Act(new {op="favorite",id=shown,on=false,confirm=true});
            Check((await Act(new {op="explore"})).GetProperty("item").GetProperty("id").GetInt32()==shown&&!desk.HasFavorite(shown),
                "reader removal does not skip the recommendation");
            await Act(new {op="feedback",view="next",id=shown});
            var nextOffer=desk.Offered;
            await Act(new {op="favorite",id=shown,on=true});
            await Act(new {op="feedback",view="back",id=nextOffer});
            Check(desk.Offered==shown,"saving a previous recommendation does not break back navigation");
            await Act(new {op="favorite",id=shown,on=false,confirm=true});
            Check(Library.Load(root).Explore.Trails[Feed.Daily].SavedHere.Contains(shown),"shown position survives a library reload");
            await Act(new {op="settings"});
            await Act(new {op="backup",confirm=true});
            Check(Directory.GetFiles(Path.Combine(root,"backups"),"*-mobile-*.json").Length==1,"local backup contains no remote path argument");
            host.Pairing.Revoke(host.Pairing.Devices.Single().Id);
            Check(await Denied(new {op="state"}),"desktop disconnects active device");
            Check((await client.PostAsJsonAsync("api/pair",new {code=host.Pairing.Current.Digits})).IsSuccessStatusCode,"manual six-digit pairing");
            await client.PostAsJsonAsync("api/logout",new {});
            Check(await Denied(new {op="state"})&&host.Pairing.Devices.Length==0,"logout invalidates cookie and server session");
            await shell.SwitchMobile(null);
            Check(!host.Running&&shell.Mobile==null,"stopping service releases listener");
            await using var rebound=new MobileHost(shell);
            await rebound.Start(nic,host.Port);
            Check(await Denied(new {op="state"}),"same port can restart without old grant");
            if(mode=="--mobile")
            {
                await TrustedLanChecks(shell,loopback,root);
            }
            completed=true;
        }
        finally
        {
            await shell.SwitchMobile(null);
            desk.EndSession();shell.Close();
            await Task.Delay(130);
            var again=Library.Load(root);
            if(completed)Check(again.ReaderState.Later.ContainsKey(820003)&&again.Visits.Any(v=>v.Id==820003&&v.Page==4),
                "desktop restart retains phone progress and saved works");
            try{Directory.Delete(root,true);}catch(IOException){}
        }
    }
}
