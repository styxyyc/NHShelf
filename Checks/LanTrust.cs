using NativeShelf.Bookshelf;
using NativeShelf.Core;
using NativeShelf.Mobile;
using NativeShelf.UI;
using System.IO;
using System.Text.Json;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text;

namespace NativeChecks;
internal static partial class Program
{
    static async Task CheckLanUpgrade(string root,LanInterface nic,int port,bool legacyRemote)
    {
        // Exercise actual shell startup using the exact 5.4.0 binding shape.
        // Both fixtures use a test-only, previously allocated loopback port.
        var sample=Directory.CreateDirectory(Path.Combine(root,legacyRemote?"former-link":"former-lan")).FullName;
        var settings=Path.Combine(sample,"mobile-lan.json");
        var old=JsonSerializer.SerializeToUtf8Bytes(new {Address=nic.Address.ToString(),nic.Prefix,Port=port,
            Automatic=true,Remote=legacyRemote?"@link":null,Trust=legacyRemote});
        File.WriteAllBytes(settings,old);
        var demo=new ReviewSource {DelayMs=2};
        var desk=new Shelf(sample,demo,true);
        var shell=Offscreen(new Session(desk,demo,true),new(Area.Mobile));
        try
        {
            shell.Show();await shell.Ready;
            if(legacyRemote)
            {
                await Task.Delay(250);
                Check(shell.Mobile==null&&File.ReadAllBytes(settings).SequenceEqual(old)&&
                    !File.Exists(DesktopTrustedDevices.PathFor(sample)),
                    "upgrading 5.4.0 skips an automatic external connection without changing its file or granting LAN trust");
            }
            else
            {
                await Until(()=>shell.Mobile?.Running==true);
                Check(shell.Mobile is {} listener&&listener.Port==port&&listener.Adapter.Address.Equals(nic.Address)&&
                    !listener.Pairing.CanRemember,"previous LAN auto-start retains only the chosen binding and keeps trust opt-in");
            }
        }
        finally
        {
            await shell.SwitchMobile(null);
            desk.EndSession();shell.Close();
        }
    }

    static async Task TrustedLanChecks(Shell shell,LanInterface nic,string root)
    {
        async Task<MobileHost> Start(int port,bool trust)
        {
            await shell.SwitchMobile(null);
            await shell.SwitchMobile(nic,port,false,trust);
            return shell.Mobile??throw new Exception("LAN listener could not start");
        }
        var host=await Start(0,false);
        var port=host.Port;
        host=await Start(port,true);
        using var client=new HttpClient(new HttpClientHandler{UseCookies=false,UseProxy=false}){BaseAddress=new Uri(host.Url)};
        client.DefaultRequestHeaders.Add("Origin",host.Url.TrimEnd('/'));
        client.DefaultRequestHeaders.Add("X-NHShelf","mobile");
        client.DefaultRequestHeaders.Add("User-Agent","iPhone");
        Check(host.Url=="http://127.0.0.1:"+port+"/"&&host.ScanUrl.Contains("#trust=")&&
            !typeof(MobileHost).Assembly.GetManifestResourceNames().Any(n=>n.StartsWith("NHShelf.Link.")),
            "LAN build contains no bundled internet connection program and exposes only the selected address");
        using(var proxy=new HttpRequestMessage(HttpMethod.Get,"/"))
        {
            proxy.Headers.Add("X-Forwarded-For","192.168.0.33");
            Check((await client.SendAsync(proxy)).StatusCode==HttpStatusCode.Forbidden,"reverse proxy headers are rejected");
        }
        var first=host.Pairing.Current;
        Check((await client.PostAsJsonAsync("api/pair",new{code=first.Digits,remember=true,trustDays=-1})).StatusCode==HttpStatusCode.UnprocessableEntity&&
            (await client.PostAsJsonAsync("api/pair",new{code=first.Digits,trustDays=0})).StatusCode==HttpStatusCode.UnprocessableEntity&&
            first==host.Pairing.Current,"invalid or implicit trust does not consume a LAN code");
        async Task<string> Pair(int? days)
        {
            var proof=host.Pairing.Current;
            var reply=await client.PostAsJsonAsync("api/pair",new{code=days==0?proof.Scan:proof.Digits,remember=days.HasValue,trustDays=days,includeState=true});
            var cookie=reply.Headers.GetValues("Set-Cookie").Single();
            Check(reply.IsSuccessStatusCode&&cookie.StartsWith("nhs_"+port+"=")&&cookie.Contains("httponly",StringComparison.OrdinalIgnoreCase)&&
                cookie.Contains("samesite=strict",StringComparison.OrdinalIgnoreCase)&&cookie.Contains("max-age="+(days==0?365:days??7)*86400)&&
                (await reply.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("state").GetProperty("remembered").GetBoolean()==days.HasValue,
                "LAN pairing returns initial state with matching cookie duration "+(days?.ToString()??"temporary"));
            return cookie.Split(';')[0];
        }
        async Task<HttpResponseMessage> State(string credential)
        {
            using var req=new HttpRequestMessage(HttpMethod.Post,"api/action"){Content=JsonContent.Create(new{op="state"})};
            req.Headers.Add("Cookie",credential);
            return await client.SendAsync(req);
        }
        var temp=await Pair(null);
        var forever=await Pair(0);
        var week=await Pair(7);
        var file=DesktopTrustedDevices.PathFor(root);
        var saved=File.ReadAllBytes(file);
        Check(saved.Length>0&&!new[]{"127.0.0.1","iPhone",forever.Split('=')[1],week.Split('=')[1]}
            .Any(x=>saved.AsSpan().IndexOf(Encoding.UTF8.GetBytes(x))>=0),"Windows DPAPI protects LAN trust records and excludes raw cookies");
        await Task.Delay(1200);
        await Snapshot(shell,"mobile-lan-trust");
        host=await Start(port,true);
        using var permanent=await State(forever);
        using var limited=await State(week);
        Check(permanent.IsSuccessStatusCode&&permanent.Headers.Contains("Set-Cookie")&&
            (await permanent.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("permanent").GetBoolean()&&
            limited.IsSuccessStatusCode&&!limited.Headers.Contains("Set-Cookie")&&
            (await State(temp)).StatusCode==HttpStatusCode.Unauthorized,"only selected LAN trusts survive restart and only permanent browser storage renews");
        host.Pairing.Revoke(host.Pairing.Devices.Single(x=>x.Permanent).Id);
        host=await Start(port,true);
        Check((await State(forever)).StatusCode==HttpStatusCode.Unauthorized&&(await State(week)).IsSuccessStatusCode,
            "individual LAN trust revocation survives another restart");
        host=await Start(port,false);
        Check(!File.Exists(file)&&(await State(week)).StatusCode==HttpStatusCode.Unauthorized,
            "disabling desktop permission clears LAN grants");
        host=await Start(port,true);
        var another=await Pair(30);
        await shell.SwitchMobile(null);
        var changed=File.ReadAllBytes(file);
        changed[^1]^=1;File.WriteAllBytes(file,changed);
        await shell.SwitchMobile(nic,port,false,true);
        Check(shell.Mobile==null,"damaged LAN trust file keeps listener closed");
        DesktopTrustedDevices.Forget(root);
        host=await Start(port,false);
        Check((await State(another)).StatusCode==HttpStatusCode.Unauthorized,"fresh service never accepts a damaged credential");
        await shell.SwitchMobile(null);
        await CheckLanUpgrade(root,nic,port,true);
        await CheckLanUpgrade(root,nic,port,false);
    }
}
