using System.IO;
using System.Net;
using System.Net.Http;
using NativeShelf.Core;

namespace NativeChecks;

internal static partial class Program
{
    static async Task CdnChecks()
    {
        var root=Fresh();
        try
        {
            var hosts=new List<string>();
            using var fallback=new Transport(new Wire(async (r,token)=>
            {
                if(r.RequestUri!.AbsolutePath.EndsWith("/cdn"))
                    return ReviewSource.Json(new Servers(["https://i1.nhentai.net","https://i2.nhentai.net"],[]));
                hosts.Add(r.RequestUri.Host);
                if(r.RequestUri.Host=="i1.nhentai.net")await Task.Delay(Timeout.Infinite,token);
                return new HttpResponseMessage(HttpStatusCode.OK){Content=new ByteArrayContent(ReviewArt.Draw(1,2,true))};
            }));
            var reader=new Pictures(new Catalog(fallback,new Memory()),root);
            using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(10));
            await reader.Get("galleries/9/stalled.png",false,120,deadline.Token);
            await reader.Get("galleries/9/next.png",false,120,deadline.Token);
            Check(hosts.SequenceEqual(["i1.nhentai.net","i2.nhentai.net","i2.nhentai.net"]),
                "stalled headers switch once and the following page starts on the working image host");
            var seen=new Dictionary<string,int>();
            var ct=CancellationToken.None;
            bool personal=false;
            string URL(string name)=>"galleries/9/"+name+".png";
            using var transport=new Transport(new Wire((r,t)=>
            {
                if(r.RequestUri!.AbsolutePath.EndsWith("/cdn"))
                    return Task.FromResult(ReviewSource.Json(new Servers(["https://i1.nhentai.net"], ["https://t1.nhentai.net"])));
                if(r.Headers.Authorization!=null||r.Method!=HttpMethod.Get)personal=true;
                string name=Path.GetFileNameWithoutExtension(r.RequestUri.AbsolutePath);
                seen[name]=seen.GetValueOrDefault(name)+1;
                if(name=="reopen" && seen[name]==2)
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                        {Content=new ByteArrayContent(ReviewArt.Draw(1,2,true))});
                if(name=="missing")return Task.FromResult(Reply(HttpStatusCode.NotFound));
                if(name=="denied")return Task.FromResult(Reply(HttpStatusCode.Forbidden));
                if(name=="rate")return Task.FromResult(Reply(HttpStatusCode.TooManyRequests));
                throw new HttpRequestException(HttpRequestError.ResponseEnded);
            }));
            var api=new Catalog(transport,new Memory());
            api.UseKey("only-a-fixture");
            var page=new Pictures(api,root);
            var image=await page.Get(URL("reopen"),false,120,ct);
            Check(image.PixelHeight>0 && seen["reopen"]==2 && !personal,"interrupted full page reopens once with an anonymous GET");
            await Expect(()=>page.Get(URL("down"),false,120,ct),ErrorKind.Network,"repeated disconnect has a finite retry budget");
            await Expect(()=>page.Get(URL("thumbnail"),true,120,ct),ErrorKind.Network,"no same-host retry storm on thumbnail grids");
            await Expect(()=>page.Get(URL("missing"),false,120,ct),ErrorKind.Missing,"no same-host retry for a removed image");
            await Expect(()=>page.Get(URL("denied"),false,120,ct),ErrorKind.Auth,"no retry after access is denied");
            using var cancel=new CancellationTokenSource();
            var pending=page.Get(URL("cancel"),false,120,cancel.Token);
            cancel.Cancel();
            try{await pending;throw new InvalidOperationException("cancel lost");}
            catch(OperationCanceledException){Check(seen.GetValueOrDefault("cancel")==1,"leaving the page cancels retry delay");}
            var offline=page.Get(URL("offline"),false,120,ct);
            transport.Offline=true;
            await Expect(()=>offline,ErrorKind.Offline,"going offline prevents any queued reconnect");
            transport.Offline=false;
            await Expect(()=>page.Get(URL("rate"),false,120,ct),ErrorKind.Limited,"rate limit cannot be retried as a broken connection");
            Check(seen["down"]==2 && seen["thumbnail"]==1 && seen["offline"]==1 &&
                seen["missing"]==1 && seen["denied"]==1 && seen["rate"]==1 && !personal, "exact request budget for each image failure type");
        }
        finally { Directory.Delete(root,true); }
    }
}
