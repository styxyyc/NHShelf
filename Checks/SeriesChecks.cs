using System.Diagnostics;
using System.IO;
using NativeShelf.Bookshelf;
using NativeShelf.Core;
using NativeShelf.UI;
using Card=NativeShelf.Core.Card;

namespace NativeChecks;

internal static partial class Program
{
    static SeriesBook Chapter(int id,string name,string author="Mori",string jp="",int authorId=77,string language="chinese")
    {
        Tag[] tags=author.Length>0 ? [new(authorId,"artist",author),new(language=="chinese"?1:2,"language",language)] : [];
        return new(new Card(id,name,jp,"",24,100+id,tags.Select(t=>t.Id).ToArray()),tags);
    }
    static Library SampleLibrary(IEnumerable<SeriesBook> input,params int[] favorites)
    {
        var db=new Library{Favorites=[..favorites],AutoCache=false};
        foreach(var b in input)
        {
            var m=db.Item(b.Id);
            m.Title=b.Info.Title;m.JP=b.Info.JapaneseTitle??"";m.Pretty=b.Pretty;
            m.Pages=b.Info.NumPages;m.Cover=b.Info.Thumbnail;m.Likes=b.Info.NumFavorites;
            m.Tags=b.Labels.GroupBy(x=>x.Type).ToDictionary(g=>g.Key,g=>g.Select(x=>x.Name).ToArray());
            m.TagIds=b.Labels.Select(t=>t.Id).Where(x=>x>0).ToArray();
            foreach(var t in b.Labels.Where(t=>t.Id>0))db.Labels[t.Id]=new(t.Type,t.Name);
        }
        return db;
    }
    static async Task SeriesChecks()
    {
        var rules=SeriesRules.Capture(new());
        SeriesTitle T(SeriesBook b)=>new(b,rules);
        SeriesTitle Make(int id,string text)=>T(Chapter(id,text));
        var first=Chapter(100,"(C102) [Mori] Northern Lights Vol. 1 [Chinese]","Mori","[森] 北の光 第一巻");
        var seed=T(first);
        void Verify(string s,Relation? expected,string label)
        {
            var match=seed.Compare(Make(200,s));
            Check(match==expected,label+" ["+(match?.ToString()??"excluded")+"]");
        }
        Verify("Northern Lights Vol. 2: Spring",Relation.Episode,"numbered continuation with subtitle");
        Verify("NORTHERN LIGHTS 03 [Digital]",Relation.Episode,"loose number, case and packaging");
        Verify("Northern Lights Vol. 1 [English] [digital]",Relation.Edition,"another language for the same installment");
        Verify("Northern Lights Vol. 1-3",Relation.Collection,"omnibus range spanning an owned volume");
        Verify("Northern Lights Collection",Relation.Collection,"explicit compilation");
        Verify("Northern Lights Extra",Relation.Extra,"side story not a volume");
        Verify("北の光 第十二巻 [DL版]",Relation.Episode,"bilingual bridge and Chinese numerals");
        Verify("北の光 第１巻 [中国翻訳]",Relation.Edition,"full-width numeric version");
        Verify("Northern Lights Ch. 1",Relation.Possible,"volume and chapter must not be equated");
        Verify("Northern Lights Vol. 1 Ch. 3",Relation.Possible,"full volume and partial chapter remain distinct");
        Verify("Northern Lights Vortex 2",null,"substring and same author are insufficient");
        Verify("Southern Lights Vol. 2",null,"same author with a similar title");
        Check(seed.Compare(T(Chapter(200,"Northern Lights 2","Somebody",authorId:81)))==null,"reject same name with conflicting creators");
        Check(seed.Compare(T(Chapter(200,"Northern Lights 2","")))==Relation.Possible,"uncertain artist not treated as a confirmed match");
        Check(seed.Compare(T(Chapter(200,"[Mori] Northern Lights Vol. II","")))==Relation.Episode,"byline plus Roman numeral");
        Check(Make(10,"Drift Vol. 1 Ch. 2").Compare(Make(11,"Drift Vol. 1 Ch. 3"))==Relation.Episode,"separate chapters under a volume");
        Check(Make(10,"城市轨道 第十二话").Compare(Make(11,"城市轨道 第12話 [日本語]"))==Relation.Edition,"Chinese variants and same number");
        Check(Make(10,"Blue Lake").Compare(Make(11,"Blue Lake [English]"))==Relation.Edition,"unnumbered translations");
        Check(Make(10,"Blue Lake").Compare(Make(11,"Blue Lake v2"))==Relation.Edition,"revision code has no episode number");
        Check(Make(10,"Blue Lake").Compare(Make(11,"Blue Lake 2"))==Relation.Episode,"an unnumbered original has a sequel");
        Check(Make(10,"Blue Lake 2").Compare(Make(11,"Blue Lake"))==Relation.Possible,"do not label an unnumbered item as a definite first book");
        Check(!Make(1,"[Mori] Untitled Chapter 2").Searchable,"ignore generic titles");
        var aliases=new NamingOptions();aliases.Aliases["森"]="Mori";
        var ar=SeriesRules.Capture(aliases);
        Check(new SeriesTitle(first,ar).Compare(new SeriesTitle(Chapter(201,"Northern Lights 2","森",authorId:83),ar))==Relation.Episode,
            "explicit author aliases apply across languages");
        var data=new[]{ first, Chapter(101,"Northern Lights Vol. 3"),Chapter(102,"Northern Lights Vol. 2"),
            Chapter(103,"Northern Lights Vol. 2 [English]",language:"english"), Chapter(104,"Northern Lights Vol. 1 [English]"),
            Chapter(105,"Northern Lights Bonus"),Chapter(106,"Northern Lights Vol. 4","Other",authorId:88),
            Chapter(107,"Northern Lights Vol. 4",""),Chapter(108,"Northern Lights Omnibus")};
        var db=SampleLibrary(data,100,101);
        SeriesCatalog Build()=>new(TrackingSnapshot.Capture(db,[]),default);
        var index=Build();
        var results=index.Summaries(default).Single();
        Check(index.Plans.Count==1&&results.Owned==2&&results.Gaps.SequenceEqual([2]),"merge collected titles, identify internal gap");
        Check(results.Needed.Select(h=>h.Id).ToHashSet().SetEquals([102,105])&&results.Versions==2,"one primary language per episode and one extra");
        Check(results.Items.All(h=>h.Id!=106)&&results.Items.Single(h=>h.Id==107).Kind==Relation.Possible,"credit conflict excluded, unknown visible for review");
        var multi=SampleLibrary(data,100,101,102,103,104);
        var many=new SeriesCatalog(TrackingSnapshot.Capture(multi,[]),default);
        var sparse=Chapter(100,"Northern Lights Vol. 1","");
        var page=many.Resolve(T(sparse),[T(Chapter(103,"Northern Lights Vol. 2","")),T(Chapter(129,"Northern Lights Vol. 1 [Digital]"))]);
        Check(page.Owned==5&&page.OwnedParts==3&&page.Seed.Book.Info.JapaneseTitle==first.Info.JapaneseTitle&&
            page.Items.Single(h=>h.Id==103).Title.Artist=="Mori","partial incoming metadata cannot erase credits, original names or saved translations");
        var view=new Place(new(Area.Series,Id:100)){Section="全部"};
        var rows=Shell.GroupSeries(page,view);
        Check(rows.Where(r=>r.Hit.Saved).Select(r=>r.Hit.Id).Order().SequenceEqual(multi.Favorites)&&
            rows.All(r=>r.Hit.Id!=129),"expanded by default for every saved edition; unsaved alternatives stay collapsed");
        view.ExpandedParts.Add(rows.Single(r=>r.Hit.Id==100).Hit.Group);
        rows=Shell.GroupSeries(page,view);
        Check(rows.Select(r=>r.Hit.Id).Distinct().Count()==rows.Length&&rows.Any(r=>r.Hit.Id==129),"expand remaining alternate versions without double counting");
        view.Section="已收藏";
        Check(Shell.GroupSeries(page,view).Select(r=>r.Hit.Id).Order().SequenceEqual(multi.Favorites),
            "saved-only filter includes every edition independently of expansion state");
        view.Section="待补";
        Check(Shell.GroupSeries(page,view).All(r=>!r.Hit.Saved&&r.Hit.Id!=129),"saved episodes excluded from missing-only filter");
        var otherSeed=many.Resolve(T(Chapter(126,"Northern Lights Vol. 1 [Digital]")));
        view.Section="全部";view.ExpandedParts.Clear();
        Check(Shell.GroupSeries(otherSeed,view).Where(r=>r.Hit.Saved).Select(r=>r.Hit.Id).Order().SequenceEqual(multi.Favorites),
            "all saved translations visible even from a non-favorite source of the same installment");
        var nativeOnly=Chapter(135,"北の光 第二巻");
        var prior=SampleLibrary([Chapter(100,"Northern Lights Vol. 1"),nativeOnly],100,135);
        prior.Tracking.Reports[100]=new(first,[nativeOnly],DateTimeOffset.UtcNow);
        var link=new SeriesCatalog(TrackingSnapshot.Capture(prior,[]),default);
        Check(link.Resolve(T(sparse)).Owned==2,"a missing bilingual name in a listing can be recovered from an exact-ID report");
        var bare=SampleLibrary([first,Chapter(135,"Northern Lights Vol. 2")],100,135);
        bare.Labels.Clear();bare.Item(135).Tags.Clear();
        var raw=new SeriesCatalog(TrackingSnapshot.Capture(bare,[]),default);
        Check(raw.Resolve(T(first),[]).Items.Single(h=>h.Id==135) is {Saved:true,Confirmed:true},
            "exact artist tag IDs restore a saved installment whose label was missing in the sparse listing");
        var group=SampleLibrary(Enumerable.Range(0,152).Select(i=>Chapter(1200+i,"Northern Lights Vol. "+(i+1))),Enumerable.Range(1200,152).ToArray());
        var all=new SeriesCatalog(TrackingSnapshot.Capture(group,[]),default);
        view.Section="已收藏";
        Check(Shell.GroupSeries(all.Resolve(all.Find(1200)!),view).Length==152,"saved series is not truncated to the first server or artist page");
        db.Tracking.Hidden.Add(102);
        Check(Build().Summaries(default).Single().Needed.Any(h=>h.Id==103),"hiding a translation still permits a different edition");
        db.Favorites.Add(102);
        Check(Build().Summaries(default).Single().Needed.All(h=>h.Id!=103),"collecting one edition closes the gap");
        db.Tracking.Muted.Add(101);
        Check(!Build().Summaries(default).Any(),"ignore an entire family even when another volume is the anchor");
        var now=DateTimeOffset.UtcNow;
        var watch=ArtistWatch.Create(new(77,"artist","Mori"),now)
            .Observe([data[2].Info,data[1].Info,data[0].Info],now);
        Check(watch.Unread.Length==0,"initial follow starts with a baseline");
        watch=watch.Observe([data[3].Info,data[2].Info,data[0].Info,data[4].Info],now.AddDays(1));
        Check(watch.Unread.SequenceEqual([103]),"only new uploads ahead of prior titles, not the old tail, count");
        watch=watch.Observe([data[3].Info,data[2].Info,data[0].Info],now.AddDays(2));
        Check(watch.Unread.SequenceEqual([103]),"unread list survives an identical refresh without duplication");
        var root=Fresh();
        try
        {
            db.Tracking.Artists.Add(77,watch);db.Tracking.Hover=false;
            db.Tracking.Reports[100]=new(first,[data[2]],now);
            db.Save(root);
            var original=Library.Load(root);
            Check(original.Tracking.Reports.Count==1&&original.Tracking.Artists[77].Unread.SequenceEqual([103])&&
                original.Tracking.Muted.Contains(101)&&!original.Tracking.Hover,"tracking data persists in its own row");
            original.Snapshot(root,"tracking");
            var snap=Directory.GetFiles(Path.Combine(root,"backups"),"*-tracking.json").Single();
            original.Tracking.Artists.Clear();original.SaveTracking(root);
            Check(Library.Load(root).Tracking.Artists.Count==0 && Library.RestoreBackup(root,snap).Tracking.Artists.Count==1,
                "unfollow persists, snapshot restores independent tracking data");
        }
        finally{Directory.Delete(root,true);}
        var large=SampleLibrary(Enumerable.Range(1,5000).Select(i=>Chapter(i,$"Journey of {i/5+1900} Vol. {1+i%5}")));
        // Supply a stable title before the volume number, without using years as issues.
        foreach(var b in large.Items.Values)b.Title=$"Orchard{(char)(0x4e00+(b.Id-1)/5)} Vol. {1+(b.Id-1)%5}";
        large.Favorites=large.Items.Keys.ToList();
        var timer=Stopwatch.StartNew();
        var snapLarge=TrackingSnapshot.Capture(large,[]);
        double capture=timer.Elapsed.TotalMilliseconds;
        var scan=await Task.Run(()=>new SeriesCatalog(snapLarge,default));
        var groups=await Task.Run(()=>scan.Summaries(default).ToArray());
        Console.WriteLine($"5000 favorites snapshot {capture:F2} ms, local analysis {timer.ElapsedMilliseconds} ms, {groups.Length} groups");
        Check(groups.Length==1000&&groups.All(x=>x.Owned==5&&x.Needed.Length==0),"large grouped library without duplicate suggestions");
        using var canceled=new CancellationTokenSource();canceled.Cancel();
        try{_ = new SeriesCatalog(snapLarge,canceled.Token);throw new Exception("cancel ignored");}
        catch(OperationCanceledException){Check(true,"cancel the library scan");}
        await SeriesWireChecks();
        SeriesEdgeCases();
        await SeriesScenarios();
        TrackingPersistence();
    }
}
