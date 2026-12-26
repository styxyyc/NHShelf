using NativeShelf.Bookshelf;
using NativeShelf.Core;
using System.IO;
using System.Net.Http;
using System.Web;
using System.Windows.Threading;

namespace NativeChecks;

internal static partial class Program
{
    static async Task CandidateChecks()
    {
        const int liked=61001, seed=62001, count=5000;
        var now=Moment;
        var root=Fresh();
        try
        {
            var original=new Library { AutoCache=false,Covers=false };
            for(int i=0;i<18;i++)
            {
                original.Labels[100+i]=new("artist","Studio "+i);
                original.Labels[500+i]=new("tag","Subject "+i);
            }
            for(int i=1;i<=count;i++)
            {
                var b=original.Item(i);b.Title="Sample "+i;
                b.Tags["artist"]=["Studio "+(i%18)];b.Tags["tag"]=["Subject "+(i%18)];
                original.Favorites.Add(i);
            }
            original.Item(liked).Tags["artist"]=["New studio"];
            original.Item(seed).Tags["artist"]=["Reading studio"];
            original.Labels[901]=new("artist","New studio");
            original.Labels[902]=new("artist","Reading studio");
            var settings=original.Explore;
            settings.Language=4;settings.FilterEditions=false;
            var calls=new List<(string Kind,int Id)>();
            bool privateRequest=false;
            using var client=new HttpClient(new Wire((request,token)=>
            {
                if(request.Headers.Authorization!=null||request.Method!=HttpMethod.Get)privateRequest=true;
                var uri=request.RequestUri!;
                var q=HttpUtility.ParseQueryString(uri.Query);
                int.TryParse(q["tag_id"],out var match);
                string kind=match!=0?"match":uri.AbsolutePath.EndsWith("/related")?"related":q["sort"]??"other";
                calls.Add((kind,match));
                int origin=match!=0?match:kind switch{"related"=>9000,"popular-today"=>10000,"popular-week"=>11000,_=>12000};
                int size=kind=="related"?5:32;
                var rows=Enumerable.Range(1,size).Select(i=>new {
                    id=origin*1000+i,english_title="Mock "+origin+" / "+i,
                    num_favorites=2000+i,num_pages=20+i,
                    tag_ids=match>0?new[]{match,500+i%18}:new[]{100+i%18,500+i%18}
                });
                return Task.FromResult(ReviewSource.Json(new {num_pages=10,result=rows}));
            }));
            var engine=new Engine(client,_=>{},()=>default,_=>{}){ Gap=0 };
            int trial=0;
            async Task<Trail> Generate(Feed feed,bool cached=false)
            {
                calls.Clear();settings.Mode=feed;settings.Source=seed;
                string home=Path.Combine(root,(cached?trial:++trial).ToString());
                Directory.CreateDirectory(home);
                var source=new DiscoverySources(original,engine,home,[],now,0,_=>{});
                await Dispatcher.Yield(DispatcherPriority.Background);
                return await source.Build(CancellationToken.None);
            }
            settings.Mode=Feed.Favorites;
            var pool=Enumerable.Range(70001,420).Select(id=>
            {
                var b=original.Item(id);b.Title="New example "+id;
                b.Tags["artist"]=[id%9==0?"New studio":"Studio "+(id%18)];
                b.Tags["tag"]=["Subject "+(id%18)];
                return new Proposal(b,new Ranking(id%27,id%71));
            }).ToArray();
            string Signature(DiscoveryRanker model)=>string.Join("|",model.Rank(pool,20)
                .Select(o=>o.Id+"/"+string.Join(",",o.Why)));
            var watch=System.Diagnostics.Stopwatch.StartNew();
            var running=DiscoveryRanker.Prepare(original,Feed.Favorites,0,pool,now,0,null!,CancellationToken.None);
            var snapshotTime=watch.Elapsed.TotalMilliseconds;
            Check(!running.IsCompleted,"large ranker returns control to the dispatcher before scoring finishes");
            settings.Votes[liked]=new(1,now);
            var model=await running;
            var foreground=new DiscoveryRanker(original,Feed.Favorites,0,pool.Select(o=>o.Book),now,0);
            Check(Signature(model)==Signature(foreground),"feedback during scoring is included before publishing identical IDs and reasons");
            watch.Restart();
            var sync=DiscoveryRanker.Prepare(original,Feed.Favorites,0,pool,now,0,null!,CancellationToken.None);
            double warmTime=watch.Elapsed.TotalMilliseconds;
            var ready=await sync;
            watch.Restart();
            var signature=Signature(ready);
            double finish=watch.Elapsed.TotalMilliseconds;
            Check(signature==Signature(foreground),"worker and direct evaluation agree for unchanged signals");
            Console.WriteLine($"5000 favorites + 420 candidates. Cold snapshot {snapshotTime:F2} ms, warm {warmTime:F2} ms, final rerank {finish:F2} ms.");
            var pending = DiscoveryRanker.Prepare(original,Feed.Favorites,0,pool,now,0,null!,CancellationToken.None);
            original.Favorites.Reverse();
            original.Visits.Add(new(seed,15,20,now.LocalDateTime));
            var latest = await pending;
            Check(Signature(latest)==Signature(new DiscoveryRanker(original,Feed.Favorites,0,pool.Select(o=>o.Book),now,0)),
                "new reading and changed favorite order are observed before the ranked list is delivered");
            original.Favorites.Reverse();
            original.Visits.Clear();
            using(var cancel=new CancellationTokenSource())
            {
                var oldRun=DiscoveryRanker.Prepare(original,Feed.Favorites,0,pool,now,0,null!,cancel.Token);
                cancel.Cancel();
                try { await oldRun; throw new Exception("cancelled scoring accepted"); }
                catch(OperationCanceledException) { Check(true,"obsolete ranking discarded when the user changes modes"); }
            }
            settings.Votes.Clear();
            var cold=await Generate(Feed.Favorites);
            Check(cold.List.Count==12 && calls.Count==5 && calls.Count(r=>r.Kind=="match")==2 && calls.All(r=>r.Id!=901),
                "a collection with 5000 saves requests at most two personal topics and three charts");
            settings.Votes[liked]=new(1,now);
            var warm=await Generate(Feed.Favorites);
            Check(calls.Count==5 && calls[0]==("match",901) && calls[1].Id is >0 and <900 && warm.List.Any(o=>o.Id/1000==901),
                "one fresh like reaches both retrieval and displayed results without expanding the request budget");
            settings.Exclude="artist:New studio";
            var excluded=await Generate(Feed.Favorites);
            Check(calls.All(r=>r.Id!=901) && excluded.List.All(o=>o.Id/1000!=901),"hard exclusion wins over a positive signal before network access");
            settings.Exclude="";
            settings.Votes[liked]=new(-1,now);
            await Generate(Feed.Favorites);
            Check(calls.Count==5&&calls.All(r=>r.Id!=901),"dislike cannot be used as a positive source");
            settings.Votes[liked]=new(1,now.AddDays(-150));
            await Generate(Feed.Favorites);
            Check(calls[0].Id!=901,"an aged vote no longer monopolizes a personal source");
            settings.Votes[liked]=new(1,now);
            var daily=await Generate(Feed.Daily);
            var order=calls.Select(r=>r.Kind).ToArray();
            Check(order.SequenceEqual(new[]{"popular-today","popular-week","popular","match"}) && daily.List.Count==12,
                "daily requests three live charts first and one personal source");
            var current=await Generate(Feed.Similar);
            Check(calls[0].Kind=="related" && calls[1].Id==902 && calls.All(c=>c.Id!=901) &&
                current.List.All(o=>o.Rank.Related||o.Id/1000==902),
                "related starts from reading anchor and every result is linked to it");
            original.ReaderState.Options.Offline=true;
            var offline=await Generate(Feed.Similar,true);
            Check(calls.Count==0 && offline.List.Select(o=>o.Id).SequenceEqual(current.List.Select(o=>o.Id)),
                "offline replay of cached candidates issues no requests and keeps the same ordering");
            Check(!privateRequest && original.Pick.Count+original.Queue.Count==0 && original.Favorites.Count==count,
                "exploration sends no credentials, makes no writes and never selects or queues results");
            var ids=current.List.Select(o=>o.Id).ToArray();
            var localFiles=new HashSet<int>();
            var home=Path.Combine(root,trial.ToString());
            bool changed=false;
            var delayed=new DiscoverySources(original,engine,home,localFiles,now,0,note=>
            {
                if(note!="排列本轮作品")return;
                changed=true;
                original.Favorites.Add(ids[0]);
                settings.Votes[ids[1]]=new(-1,now);
                settings.Votes[ids[2]]=new(1,now);
                localFiles.Add(ids[3]);
                original.Pick.Add(ids[4]);
                original.Queue.Add(ids[5]);
                original.Visits.Add(new(ids[6],20,20,now.LocalDateTime));
                settings.Seen[ids[7]]=DateOnly.FromDateTime(now.LocalDateTime);
            });
            var protectedBatch=await delayed.Build(default);
            Check(changed && protectedBatch.List.Count==12 && !protectedBatch.List.Select(x=>x.Id).Intersect(ids.Take(8)).Any(),
                "last-moment favorite, votes, local, selection, queue, completed reading and seen exclusions all win");
            protectedBatch.Preliminary=true;
            protectedBatch.Position=protectedBatch.Furthest=1;
            var before=protectedBatch.List.Select(o=>o.Id).ToArray();
            settings.Trails[Feed.Similar]=protectedBatch;
            localFiles.Add(before[2]);original.Queue.Add(before[3]);
            var resumed=await new DiscoverySources(original,engine,home,localFiles,now,0,_=>{}).Build(default,resume:protectedBatch);
            var after=resumed.List.Select(o=>o.Id).ToArray();
            Check(resumed.Furthest==1 && resumed.Position==1 && before.Take(2).SequenceEqual(after.Take(2))
                && !after.Contains(before[2]) && !after.Contains(before[3]) && after.Skip(2).Intersect(before.Skip(4)).Any(),
                "resume keeps the seen prefix, replaces newly unavailable items and can retain the remaining candidates");
            Check(calls.Count==0,"in-flight change and resume exercise only the already-cached plans");
        }
        finally { Directory.Delete(root,true); }
    }
}
