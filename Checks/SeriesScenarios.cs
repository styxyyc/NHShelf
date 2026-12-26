using System.IO;
using System.Net;
using System.Net.Http;
using NativeShelf.Bookshelf;
using NativeShelf.Core;
using Card=NativeShelf.Core.Card;

namespace NativeChecks;

internal static partial class Program
{
    static async Task SeriesScenarios()
    {
        SeriesPage Page(Library db,int[]? local=null)
        {
            var c=new SeriesCatalog(TrackingSnapshot.Capture(db,local??[]),default);
            return c.Resolve(c.Find(db.Favorites[0])!);
        }
        var cases=new (string A,string B,Relation? Expected)[]
        {
            ("Quiet Bosk 01","Quiet Bosk 02 | 宁静林 03",Relation.Possible),
            ("Quiet Bosk 01","Quiet Bosk Ch. 2 | 宁静林 03",Relation.Possible),
            ("Quiet Bosk 01","Quiet Bosk Ch. 2 | 宁静林 02",Relation.Episode),
            ("Quiet Bosk 01","Quiet Bosk 02 preview [EN]",Relation.Possible),
            ("星の航路 第1話","星の航路 第2話試し読み [JP]",Relation.Possible),
            ("Foothills Vol 1 Ch 1","Foothills Vol 1 Ch 2-4",Relation.Collection),
            ("Foothills Vol 1 Ch 1","Foothills Vol 1 Ch 2 ~ Ch 4",Relation.Collection),
            ("Foothills Vol 1 Ch 1","Foothills Vol 1 Ch 2 + 4",Relation.Collection),
            ("星空列车 第1卷 第1话","星空列车 第1卷 第2话～第4话",Relation.Collection),
            ("Quiet Bosk Vol 1-4","Quiet Bosk Vol 2.5",Relation.Possible),
            ("Quiet Bosk Vol 1-4","Quiet Bosk Vol 2-B",Relation.Possible),
            ("Quiet Bosk Ch. 1-4","Quiet Bosk Ch 2.10",Relation.Possible),
            ("Ridge","Ridge Special Delivery",null),
            ("Ridge 1","Ridge Collection Agency 2",null),
            ("Ridge Special Delivery 1","Ridge Special Delivery 2",Relation.Episode),
            ("Route 66 01","Route 66 02",Relation.Episode),
            ("Route 66 01","Route 67 02",null),
            ("Route 66 Vol. 1","Route 66 Vol. 2",Relation.Episode),
            ("Skyline Ch 1.1","Skyline Ch 1.10",Relation.Episode),
            ("Skyline Vol 1 Ch 1.1","Skyline Vol 1 Ch 1.10",Relation.Episode),
            ("Skyline Vol 1 Ch 1","Skyline Vol 1 Ch 2 | 天际线 第1卷 第3话",Relation.Possible)
        };
        var boundaryRules=SeriesRules.Capture(new());
        int bad=0;
        foreach(var (a,b,want) in cases)
        {
            var source=new SeriesTitle(Chapter(511,a),boundaryRules);
            var alt=new SeriesTitle(Chapter(512,b),boundaryRules);
            var kind=source.Compare(alt);
            if(kind==want)continue;
            bad++;
            Console.WriteLine($"series boundary: {a} <> {b}: want {want}, got {kind} ({alt.Title}, {alt.Unit}, {alt.PartName}, {alt.EpisodeKey})");
        }
        Check(bad==0,$"{cases.Length} bilingual, sample, compound title and subchapter boundary cases");
        var set=SampleLibrary([
            Chapter(31,"Long River Vol 1"),Chapter(32,"Long River Vol 2"),Chapter(33,"Long River Vol 3"),
            Chapter(34,"Long River Vol 4"),Chapter(35,"Long River Vol 5"),Chapter(38,"Long River Vol 1-3"),
            Chapter(39,"Long River Ch. 3"),Chapter(40,"Long River Special"),Chapter(41,"Long River Vol. 2 Ch. 3")
        ],31,38,35);
        var resolved=Page(set);
        Check(resolved.Needed.Select(t=>t.Id).SequenceEqual([34,40])&&resolved.Gaps.SequenceEqual([4]),
            "saved omnibus covers numbers 2 and 3 even next to individual favorites");
        Check(resolved.Items.Single(t=>t.Id==39).Kind==Relation.Possible&&resolved.Items.Single(t=>t.Id==41).Kind==Relation.Possible,
            "range never covers a conflicting scale or a subchapter");
        var special=SampleLibrary([Chapter(11,"Shore Extra 01"),Chapter(12,"Shore Bonus 1"),
            Chapter(13,"Shore Extra 02"),Chapter(14,"Shore Omake 02 [Chinese]")],11);
        Check(Page(special).Needed.Length==1&&Page(special).Versions==2,"two categories of side-story translations grouped once");
        var extended=Chapter(15,"Shore Bonus 01");
        extended=extended with{Info=extended.Info with{NumPages=142}};
        var specials=Page(SampleLibrary([Chapter(11,"Shore Extra 01"),extended],11));
        Check(specials.Needed.Length==0&&specials.Reviews==1,"same numbered extra with incompatible page counts stays in review");
        var sparse=SampleLibrary([Chapter(21,"City Chart 1"),Chapter(22,"City Chart 95")],21,22);
        Check(Page(sparse).Gaps.Length==0,"large gaps do not invent dozens of missing episodes");
        var choices=SampleLibrary([Chapter(51,"Sun Gallery Vol. 1",language:"english"),Chapter(52,"Sun Gallery Vol. 2",language:"english"),
            Chapter(53,"Sun Gallery 第2卷",language:"chinese"),Chapter(54,"Sun Gallery Vol 1 (revised)"),
            Chapter(55,"Sun Gallery Ch 2"),Chapter(56,"Sun Gallery Vol 3 [sample]")],51);
        var prefs=choices.Tracking.Choices;
        Check(Page(choices).Needed.Single().Id==52,"prefer the collected language to a more popular release");
        prefs.Prefer([52,53],53);
        Check(Page(choices).Needed.Single().Id==53,"explicit language choice beats calculated preference");
        choices.Queue.Add(52);
        Check(Page(choices).Needed.Single().Id==52,"queue beats preference and prevents a duplicate");
        choices.Queue.Clear();
        prefs.Corrections[54]=new(51,false);prefs.Corrections[55]=new(51,true);prefs.Corrections[56]=new(51,false);
        var corrected=Page(choices);
        Check(corrected.Needed.Select(x=>x.Id).ToHashSet().SetEquals([53,54])&&
            corrected.Items.Single(h=>h.Id==55) is {Corrected:true,Kind:Relation.Edition}&&
            corrected.Items.Single(h=>h.Id==56) is {Corrected:false,Kind:Relation.Possible},
            "corrections can join or split an episode but cannot promote a preview");
        var capture=TrackingSnapshot.Capture(choices,[]);
        var temp=Fresh();
        try
        {
            choices.Save(temp);var reopened=Library.Load(temp);
            Check(reopened.Tracking.Choices.Preferred.SetEquals([53])&&Page(reopened).Needed.Length==2,
                "preferences and corrections reopen together without favorite changes");
            var back=reopened.Tracking.Choices;
            back.Preferred.Clear();back.Corrections.Clear();reopened.SaveTracking(temp);
            Check(Page(Library.Load(temp)).Needed.Single().Id==52,"undo corrections survives a second reopen");
        }
        finally{Directory.Delete(temp,true);}
        prefs.Corrections.Clear();prefs.Preferred.Clear();
        Check(new SeriesCatalog(capture,default).Summaries(default).Single().Needed.Length==2,"worker snapshot isolates user corrections");
        var dup=SampleLibrary([Chapter(61,"City Flower Ch 1"),Chapter(62,"City Flower Ch 2: Night Travel"),
            Chapter(63,"City Flower Ch 2: Forest Train")],61);
        Check(Page(dup).Needed.Length==0&&Page(dup).Reviews==2,
            "conflicting subtitles for an unowned issue block both automatic picks");
        var multi=SampleLibrary([Chapter(71,"Vacant Station 1"),Chapter(72,"Vacant Station Vol 2"),Chapter(73,"Vacant Station Ch 2"),
            Chapter(74,"Vacant Station 3"),Chapter(75,"Vacant Station Vol 3")],71);
        Check(Page(multi).Items.Single(h=>h.Id==74).Kind==Relation.Possible,"untyped number does not choose an axis in a mixed series");
        Check(Page(multi).Needed.All(h=>h.Id!=73&&h.Id!=72),
            "an untyped original cannot silently count both chapter two and volume two");
        var seed=Chapter(81,"Star Route Vol 1");
        var bridge=Chapter(82,"Star Route Vol 2",jp:"星の航路 第2巻");
        var other=Chapter(83,"星の航路 第3巻");
        var decoy=Chapter(84,"星の航路 第4巻","Another",authorId:91);
        var loop=Chapter(85,"Unrelated Vol 4",jp:"星の航路 第4巻");
        var third=Chapter(86,"Unrelated Vol 5");
        var linked=SampleLibrary([seed,bridge,other,decoy,loop,third],81);
        var known=Page(linked);
        Check(known.Needed.Any(h=>h.Id==83)&&known.Items.All(h=>h.Id!=84&&h.Id!=86),
            "an uncollected bilingual release connects one verified alias only");
        Check(Page(SampleLibrary([seed,bridge,other],81,83)).Needed.Single().Id==82,
            "a translated favorite across the bridge never reappears as missing");
        var rules=SeriesRules.Capture(new());
        List<string> paths=[];
        using var http=new Transport(new Wire((request,ct)=>
        {
            string path=Uri.UnescapeDataString(request.RequestUri!.PathAndQuery);
            paths.Add(path);
            if(request.Method!=HttpMethod.Get||request.Headers.Authorization!=null)throw new Exception("guest GET only");
            if(path.Contains("tags/ids"))return Task.FromResult(ReviewSource.Json(decoy.Labels));
            Card[] cards=path.Contains("星の航路")?[other.Info,decoy.Info,loop.Info,third.Info]:path.Contains("search?")?[bridge.Info]:[];
            return Task.FromResult(ReviewSource.Json(new Listing(cards,path.Contains("search?")?12:1)));
        }));
        var report=await new TrackingClient(http).Find(seed,rules,new Dictionary<int,LabelData>(),true,default);
        Check(report.Matches.Any(b=>b.Id==83)&&report.Matches.All(b=>b.Id!=84&&b.Id!=86),
            "online discovery searches an author-verified original title and stops before another alias hop");
        Check(paths.Count(s=>s.Contains("search?"))==4&&paths.Count<=7&&report.Detailed&&report.Partial,
            "manual search is bounded to four search pages and reports truncation");
        paths.Clear();
        using var quick=new Transport(new Wire((r,t)=>
        {
            string route=r.RequestUri!.Query;paths.Add(route);
            return Task.FromResult(ReviewSource.Json(new Listing(route.Contains("page=2")?[bridge.Info]:[new Card(89,"Something Else")],3)));
        }));
        var results=await new TrackingClient(quick,true).Find(seed,rules,new Dictionary<int,LabelData>(),false,default);
        Check(paths.Count==2&&results.Matches.Single().Id==82&&results.Partial,"background check recovers from a noisy first page within budget");
        int attempts=0;
        using var gaps=new Transport(new Wire((r,ct)=>
        {
            bool searching=r.RequestUri!.PathAndQuery.Contains("search?");
            if(searching&&++attempts==3)return Task.FromResult(Reply(HttpStatusCode.NotFound));
            return Task.FromResult(ReviewSource.Json(new Listing(searching?[other.Info]:[],searching?9:1)));
        }));
        var incomplete=await new TrackingClient(gaps).Find(bridge,rules,new Dictionary<int,LabelData>(),true,default);
        Check(attempts==4&&incomplete.Partial&&incomplete.Matches.Any(b=>b.Id==other.Id),
            "an unavailable search page consumes its request budget without discarding useful results");
        int checks=0;
        foreach(string work in new[]{"Caravan Compass","星の伝言","北岸纪事","Rêve du Jardin","우주 여행"})
        foreach(string wrapper in new[]{" [Digital]"," [French] [Pine Team]"," [English] [DL版] [v2]"," [简体中文] [嵌字组]"," (Revised)"," [Colorized]"})
        foreach(string part in new[]{"Vol. 02","Ch. 2.5","第2卷","第二話","Extra 02","前篇","第2话（下篇）","Volume 2 Chapter 3"})
        {
            var x=new SeriesTitle(Chapter(900,work+" "+part),rules);
            var y=new SeriesTitle(Chapter(901,"(C105) [Mori] "+work+" "+part+wrapper),rules);
            if(x.Compare(y)!=Relation.Edition||y.Compare(x)!=Relation.Edition)
                throw new Exception($"edition symmetry failed on {work} {part} {wrapper}: {x.EpisodeKey}/{y.EpisodeKey}");
            checks++;
        }
        Check(checks==240,"240 packaging and numbering combinations preserve edition symmetry");
    }
}
