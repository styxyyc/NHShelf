using System.Net;
using System.Net.Http;
using NativeShelf.Bookshelf;
using NativeShelf.Core;
using Card=NativeShelf.Core.Card;

namespace NativeChecks;

internal static partial class Program
{
    static async Task SeriesWireChecks()
    {
        var rules=SeriesRules.Capture(new());
        var a=Chapter(10,"Violet River Vol. 01",jp:"すみれ川 第1巻");
        var b=Chapter(11,"Violet River Vol. 2","Mori",language:"english");
        var c=Chapter(12,"Violet River Vol. 3","Mori",authorId:88);
        var d=Chapter(13,"Violet River Special");
        var e=Chapter(14,"Violet River Vol. 1 [English]",language:"english");
        Check(new SeriesTitle(a,rules).Compare(new(c,rules))==null,"a different artist ID with the same name cannot claim a sequel");
        int calls=0;
        List<string> seen=[];
        bool guest=true;
        using var http=new Transport(new Wire((r,ct)=>
        {
            calls++; guest&=r.Headers.Authorization==null&&r.Method==HttpMethod.Get;
            var path=Uri.UnescapeDataString(r.RequestUri!.PathAndQuery);seen.Add(path);
            if(path.Contains("tags/ids"))return Task.FromResult(ReviewSource.Json(a.Labels.Concat(b.Labels).Concat(c.Labels).ToArray()));
            if(path.Contains("galleries/tagged"))return Task.FromResult(ReviewSource.Json(new Listing([d.Info,b.Info],1)));
            if(path.Contains("/related"))return Task.FromResult(ReviewSource.Json(new Listing([e.Info,b.Info],1)));
            if(path.Contains("search?"))return Task.FromResult(ReviewSource.Json(new Listing([a.Info,b.Info,c.Info,
                new Card(15,"Other River Vol. 2"), d.Info with {Id=16,Blacklisted=true}],1)));
            return Task.FromResult(Reply(HttpStatusCode.NotFound));
        }));
        var client=new TrackingClient(http);
        var known=new Dictionary<int,LabelData>();
        var report=await client.Find(a with{Labels=[]},rules,known,true,default);
        Check(report.Matches.Select(m=>m.Id).Order().SequenceEqual([11,13,14])&&!report.Partial,
            "merge author, bilingual title, and related, skip unrelated, blocked and duplicates");
        Check(seen.Count(p=>p.Contains("search?"))==2 && seen.Any(p=>p.Contains("すみれ川"))&&known.Count==0&&report.Source.Labels.Any(t=>t.Id==77),
            "two published headings searched, labels resolved without modifying the source");
        Check(guest,"every series request was a public GET without credentials");
        seen.Clear();
        var quick=await new TrackingClient(http,true).Find(a,rules,known,false,default);
        Check(quick.Matches.Select(x=>x.Id).SequenceEqual([11])&&seen.Count(p=>p.Contains("search?"))==1&&seen.All(p=>!p.Contains("galleries")),
            "automatic check uses fewer requests and never edits favorites");
        seen.Clear();
        var local=rules with {Edits=new(){[a.Id]=new("Mori","Private Folder Name","1","private")}};
        _=await client.Find(a,local,known,false,default);
        Check(!seen.Any(p=>p.Contains("Private")),"local filenames and naming corrections never leave the computer");
        var count=calls;
        http.Offline=true;
        await Expect(()=>client.Find(a,rules,known,true,default),ErrorKind.Offline,"offline check short-circuits");
        Check(calls==count,"offline check causes no network request");
        http.Offline=false;
        using var limit=new Transport(new Wire((r,t)=>{calls++;return Task.FromResult(Reply((HttpStatusCode)429));}));
        var publicOnly=new TrackingClient(limit,true);
        await Expect(()=>publicOnly.Source(16,default),ErrorKind.Limited,"honor a 429 on a public gallery request");
        await Expect(()=>publicOnly.CheckArtist(ArtistWatch.Create(a.Labels[0],DateTimeOffset.Now),default),ErrorKind.Limited,
            "HTTP cooldown also covers other background tasks");
        Check(calls==count+1,"no retry cascade during cooldown");
        var now=DateTimeOffset.UtcNow;
        var rates=new RateGate(()=>now);
        for(int i=0;i<7;i++)rates.Take("search",false);
        Check(rates.Availability("search?query=test",3)>TimeSpan.Zero && rates.Availability("search",0)<=TimeSpan.Zero,
            "background requests reserve three foreground searches");
        bool delayed=false;
        using(var cancel=new CancellationTokenSource())
        using(var blocked=new Transport(new Wire((r,t)=>throw new Exception("should wait")),rates,true))
        {
            var reserved=new TrackingClient(blocked,true,_=>{delayed=true;cancel.Cancel();});
            try{await reserved.Find(a,rules,known,false,cancel.Token);throw new Exception("delay not canceled");}
            catch(OperationCanceledException){Check(delayed,"user can pause a quota wait immediately");}
        }
        now=now.AddSeconds(61);
        Check(rates.Availability("search",3)<=TimeSpan.Zero,"resume after request budget is replenished");
        int pages=0;
        using var active=new Transport(new Wire((r,t)=>
        {
            pages++;
            var page=r.RequestUri!.Query.Contains("page=2&")?2:1;
            return Task.FromResult(ReviewSource.Json(new Listing(page==1?[d.Info,b.Info]:[a.Info,e.Info],5)));
        }));
        var artist=ArtistWatch.Create(a.Labels[0],now).Observe([a.Info],now);
        var updated=await new TrackingClient(active).CheckArtist(artist,default);
        Check(pages==2&&updated.Unread.SequenceEqual([13,11]),"follow crosses a page boundary to find the previous upload");
        int extras=0;
        using(var interrupted=new Transport(new Wire((r,ct)=>
        {
            if(r.RequestUri!.AbsolutePath.EndsWith("/search"))return Task.FromResult(ReviewSource.Json(new Listing([b.Info])));
            extras++;
            return Task.FromResult(Reply(HttpStatusCode.TooManyRequests));
        })))
        {
            var partial=await new TrackingClient(interrupted).Find(a,rules,known,true,default);
            Check(partial.Partial&&partial.Matches.Single().Id==b.Id&&extras==1&&interrupted.Rates.Remaining>TimeSpan.Zero,
                "an optional source hit by 429 preserves title matches and stops further queries");
        }
        int bilingual=0;
        using(var fallback=new Transport(new Wire((r,ct)=>
        {
            if(r.RequestUri!.AbsolutePath.EndsWith("/search"))
            {
                bilingual++;
                return Task.FromResult(ReviewSource.Json(new Listing(bilingual==1?[new Card(899,"Unrelated")]:[b.Info])));
            }
            return Task.FromResult(ReviewSource.Json(b.Labels));
        })))
        {
            var retry=await new TrackingClient(fallback,true).Find(a,rules,known,false,default);
            Check(bilingual==2&&retry.Matches.Single().Id==b.Id,"unrelated first search triggers an alternate-language search");
        }
        using var mock=new Transport(new ReviewSource{DelayMs=0});
        var demo=new TrackingClient(mock);
        var seed=await demo.Source(820003,default);
        var works=await demo.Find(seed,rules,known,true,default);
        Check(works.Matches.Select(x=>x.Id).Order().SequenceEqual([820027,820051,820075,820099]),
            "demo catalog has two continuations, a translation and an extra");
    }
}
