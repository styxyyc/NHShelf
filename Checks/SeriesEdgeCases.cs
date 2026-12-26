using System.Diagnostics;
using NativeShelf.Bookshelf;

namespace NativeChecks;

internal static partial class Program
{
    static void SeriesEdgeCases()
    {
        var rules=SeriesRules.Capture(new());
        var failed=new List<string>();
        void Case(string first,string second,Relation? expected,string explanation)
        {
            var left=new SeriesTitle(Chapter(101,first),rules);
            var right=new SeriesTitle(Chapter(102,second),rules);
            var result=left.Compare(right);
            if(result==expected)Check(true,explanation);
            else failed.Add($"{explanation}: {result?.ToString()??"none"} expected {expected?.ToString()??"none"} [{left.Title}, {left.EpisodeKey}] [{right.Title}, {right.EpisodeKey}]");
        }
        Case("Moon Ferry 01","Moon Ferry 2 [English] [Digital]",Relation.Episode,"unmarked zero-padded sequels");
        Case("Moon Ferry","Moon Ferry v2 [English]",Relation.Edition,"revision before translation in an unnumbered title");
        Case("Moon Ferry Vol. 1","Moon Ferry Vol. 1 v2 [English]",Relation.Edition,"a revision before language suffix is not vol 2");
        Case("Moon Ferry Vol. 1","Moon Ferry Vol. 2-4",Relation.Collection,"unowned bundled editions need a separate decision");
        Case("Moon Ferry Vol. 1-3","Moon Ferry Vol. 2",Relation.Collection,"a saved omnibus already covers an individual volume");
        Case("月下渡船 第一卷","月下渡船 第三卷 合订版",Relation.Collection,"explicit collection with a number");
        Case("月下渡船 第一卷","月下渡船 第1卷 [全彩版]",Relation.Edition,"color variant does not suggest a sequel");
        Case("月下渡船","月下渡船 [修订版] [Chinese]",Relation.Edition,"version followed by translation credit");
        Case("月下渡船","月下渡船 续编",Relation.Extra,"Chinese sequel marker");
        Case("月下渡船","続・月下渡船",Relation.Extra,"Japanese sequel prefix");
        Case("月下渡船","月下渡船 番外 2",Relation.Extra,"separate side story");
        Case("月下渡船 番外 1","月下渡船 番外 2",Relation.Extra,"different numbered side stories");
        Case("Moon Ferry Extra 02","Moon Ferry Extra 2 [JP]",Relation.Edition,"same numbered side story in another language");
        Case("Moon Ferry Extra 01","Moon Ferry Bonus 01 [English]",Relation.Edition,"alternate names of one numbered supplement");
        Case("Moon Ferry Bonus","Moon Ferry After Story",Relation.Extra,"distinct types of extras");
        Case("Paper Boat Vol 1 Ch. 01","Paper Boat Vol 1 Ch 02",Relation.Episode,"chapters under the same volume");
        Case("Paper Boat Vol 1","Paper Boat Vol 2 Ch 3",Relation.Possible,"partial chapter should never fill a missing entire volume");
        Case("Paper Boat 1","Paper Boat #01",Relation.Edition,"explicit and implicit edition notation");
        Case("Paper Boat 12","Paper Boat 12.5",Relation.Episode,"fractional numbering");
        Case("Blue Street Ch. 2","Blue Street Ch. 20",Relation.Episode,"exact issue identity instead of prefix");
        Case("Paper Boat Chapter 1: Dawn","Paper Boat Chapter 1: Dawn (Revised)",Relation.Edition,"revised edition with subtitle");
        Case("City Guide 2021","City Guide 2022",null,"different publication years are not volume numbers");
        Case("Waterline Vol 2","Waterline Painting Vol 3",null,"similar phrase without a shared base");
        Case("Moon Ferry 2","Moon Ferry Festival 3",null,"keyword overlap does not confer series identity");
        Case("Moon Ferry 2","Moon Ferry vol. 2 Ch. 1",Relation.Possible,"a chapter of a volume is not a translation");
        Case("月下渡船 1","月下渡船 第一话 | 月下渡船 第三話",Relation.Possible,"contradictory bilingual numbers require review");
        Case("Moon Ferry 1","Moon Ferry 1-4",Relation.Collection,"unnamed numeric range is a collection");
        if(failed.Count>0)throw new Exception(string.Join(Environment.NewLine,failed));

        var bridge=SampleLibrary([
            Chapter(21,"River Flowers Vol. 1"),Chapter(22,"River Flowers Vol. 2",jp:"川の花 第2巻"),
            Chapter(23,"川の花 第3巻"),Chapter(24,"川の花 第4巻"),Chapter(25,"川の花 第5巻","Different",authorId:88)
        ],21,22,23);
        SeriesCatalog Index(Library db)=>new(TrackingSnapshot.Capture(db,[]),default);
        var families=Index(bridge);
        Check(families.Plans.Count==1&&families.Summaries(default).Single().Owned==3,
            "a bilingual favorite joins monolingual volumes under one author");
        Check(families.Summaries(default).Single().Needed.Select(h=>h.Id).SequenceEqual([24]),
            "bridge reaches a translated sequel without merging the other artist");
        var variants=SampleLibrary([Chapter(31,"New Light Vol. 1"),Chapter(32,"New Light Vol. 2"),
            Chapter(33,"New Light Vol. 2 [English]",language:"english"),Chapter(34,"New Light Vol. 3")],31);
        variants.Queue.Add(33);
        Check(Index(variants).Summaries(default).Single().Needed.Any(h=>h.Id==33),"prefer an edition already queued over a new translation");
        variants.Queue.Clear();variants.Pick.Add(33);
        Check(Index(variants).Summaries(default).Single().Needed.Any(h=>h.Id==33),"respect an existing edition choice in selection");
        variants.Pick.Clear();variants.Favorites.Add(34);variants.Tracking.Hidden.UnionWith([32,33]);
        Check(Index(variants).Summaries(default).Single().Gaps.Length==0,"ignored versions do not continuously retrigger gap notifications");
        var mixed=SampleLibrary([Chapter(71,"North Wood Vol 1"),Chapter(73,"North Wood Ch 20")],71,73);
        Check(!Index(mixed).Summaries(default).Any(p=>p.Gaps.Length>0),"do not infer gaps across volume and chapter scales");
        var same=SampleLibrary(Enumerable.Range(1,1000).Select(i=>Chapter(i,$"Long-running Archive Chapter {i}")));
        same.Favorites=same.Items.Keys.ToList();
        var sw=Stopwatch.StartNew();
        var page=Index(same).Summaries(default).Single();
        Console.WriteLine($"1000-volume series took {sw.ElapsedMilliseconds}ms");
        Check(page.Owned==1000&&page.Needed.Length==0,"a thousand installments of one series are grouped once");
    }
}
