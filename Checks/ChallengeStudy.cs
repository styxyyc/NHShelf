using NativeShelf.Bookshelf;
using System.IO;

namespace NativeChecks;

internal static partial class Program
{
    // The relevance labels are synthetic latent interests, never read back from the
    // model's score or reasons. Deliberately correlate chart rank, creator and interest.
    sealed class MixedInterests
    {
        internal Library Db = new();
        internal Dictionary<int,int> Latent = [];
        internal Proposal[] Pool;
        internal const int Reading = 20001, Vote = 20002, Switch = 20003;
        internal MixedInterests(int cohort)
        {
            var random = new Random(313319+cohort*883);
            bool Test(double chance)=>random.NextDouble()<chance;
            int main=cohort%12;
            int Label(int t)=>(t+main)%12;
            Manga Example(int id,int topic,bool complete=false)
            {
                Latent[id]=topic;
                int style=Label(topic);
                var book=Db.Item(id);
                book.Title=$"Synthetic {id}";book.Likes=Test(.20)?0:random.Next(400,18000);
                book.Pages=Test(.12)?0:random.Next(12,90);
                var labels=new List<string>{"general","common"};
                if(complete||Test(.75))labels.Add("style "+style);
                if(complete||Test(.62))labels.Add("setting "+style);
                if(complete||Test(.58))labels.Add("technique "+style);
                if(complete||Test(.82))labels.Add("era "+style/3);
                for(int j=0;j<random.Next(2,9);j++)labels.Add("accent "+random.Next(80));
                if(!complete&&Test(.25))labels.Add("style "+random.Next(12));
                if(complete||Test(.88))book.Tags["tag"]=labels.ToArray();
                if(complete||Test(.82))book.Tags["artist"]=[Test(.26)?"house":$"group {style} artist {random.Next(10)}"];
                if(complete||Test(.68))book.Tags["group"]=["circle "+(style%4)];
                if(complete||Test(.36))book.Tags["character"]=["character "+style];
                if(complete||Test(.29))book.Tags["parody"]=["series "+style];
                if(complete||Test(.91))book.Tags["language"]=[Test(.70)?"chinese":"japanese"];
                return book;
            }
            int[] counts={1,5,24,160};
            for(int i=1;i<=counts[cohort%4];i++)
            {
                int topic=i==1?0:Test(.55)?0:Test(.52)?1:Test(.75)?2:random.Next(3,12);
                Example(i,topic);Db.Favorites.Add(i);
            }
            Example(Reading,1,true);Example(Switch,9,true);Example(Vote,2,true);
            var topics=Enumerable.Range(0,300).Select(i=>i%12).OrderBy(_=>random.Next()).ToArray();
            var hot=Enumerable.Range(0,300).OrderBy(i=>random.NextDouble()+(topics[i]<3?-.14:0)).ToArray();
            var week=Enumerable.Range(0,300).OrderBy(i=>random.NextDouble()+(topics[i]==1?-.21:0)).ToArray();
            var pool=new List<Proposal>();
            for(int i=0;i<topics.Length;i++)
            {
                int now=Array.IndexOf(hot,i)+1, earlier=Array.IndexOf(week,i)+1;
                var book=Example(10000+i,topics[i]);
                pool.Add(new(book,new(now<=32?now:0,earlier<=48?earlier:0,i%4==0?1+i/4:0,topics[i]==1 && Test(.12))));
            }
            Pool=pool.ToArray();
        }
        internal int[] Top(Feed mode, bool updated=true, int source=0,int variety=20, int day=0, int size=12)
        {
            Db.Explore.Mode=mode;Db.Explore.Source=source;Db.Explore.Variety=variety;
            var model=new DiscoveryRanker(Db,mode,source,Pool.Select(p=>p.Book),Moment.AddDays(day),0,updated);
            var result=model.Rank(Pool,size);
            if(result.Select(o=>o.Id).Distinct().Count()!=size || result.Any(o=>o.Why.Length==0))
                throw new InvalidDataException("duplicates or missing explanations");
            return result.Select(o=>o.Id).ToArray();
        }
        internal int Artists(int[] list)=>list.Select(i=>Db.Items[i].Tag("artist")).Where(x=>!string.IsNullOrWhiteSpace(x)).Distinct().Count();
        internal double Adjacent(int[] list)=>list.Zip(list.Skip(1)).Count(p=>
            Db.Items[p.First].Tag("artist") is {Length:>0} a && a==Db.Items[p.Second].Tag("artist"))/(double)(list.Length-1);
        internal double Interest(int[] list,int topic)=>list.Count(i=>Latent[i]==topic)/(double)list.Length;
        internal double Affinity(int[] list)=>list.Count(i=>Latent[i]<3)/(double)list.Length;
        internal double Chart(int[] list)=>list.Count(i=>Pool[i-10000].Rank is { Today:>0 } or { Week:>0 })/(double)list.Length;
        internal double Impact(int[] list,int topic)=>list.Select((id,i)=>Latent[id]==topic?1.0/Math.Log2(2+i):0).Sum();
    }

    static int Challenge(bool report)
    {
        const int trials=48;
        var samples=new Dictionary<string,List<double>>();
        void Add(string key,double n)
        {
            if(!samples.TryGetValue(key,out var row))samples[key]=row=[];
            row.Add(n);
        }
        double Avg(string key)=>samples[key].Average();
        static double Common(int[] a,int[] b)=>a.Intersect(b).Count()/(double)a.Length;
        for(int i=0;i<trials;i++)
        {
            var s=new MixedInterests(i);
            var db=s.Db;
            foreach(bool latest in new[]{false,true})
            {
                string k=latest?"new.":"old.";
                var d=s.Top(Feed.Daily,latest);
                var f=s.Top(Feed.Favorites,latest);
                var r=s.Top(Feed.Similar,latest,MixedInterests.Reading);
                var b=s.Top(Feed.Similar,latest,MixedInterests.Switch);
                Add(k+"daily.chart",s.Chart(d));
                Add(k+"favorites.affinity",s.Affinity(f));
                Add(k+"favorites."+db.Favorites.Count,s.Affinity(f));
                Add(k+"reading.overlappingSeed",s.Interest(r,1));
                Add(k+"reading.unfamiliarSeed",s.Interest(b,9));
                Add(k+"reading.crossSeed",Common(r,b));
                Add(k+"overlap.dailyFavorites",Common(d,f));
                Add(k+"overlap.favoritesReading",Common(f,r));
                Add(k+"overlap.dailyReading",Common(d,r));
                Add(k+"artists.favorites",s.Artists(f));
                Add(k+"artists.reading",s.Artists(r));
                Add(k+"adjacent",new[]{f,d,r}.Average(s.Adjacent));
                Add(k+"maxTopic",f.GroupBy(x=>s.Latent[x]).Max(g=>g.Count()));
                if(!latest)continue;
                foreach (int value in new[]{0,20,50})
                {
                    var longList=s.Top(Feed.Favorites,true,variety:value,size:20);
                    Add("slider."+value+".artists",s.Artists(longList));
                    Add("slider."+value+".themes",longList.Select(x=>s.Latent[x]).Distinct().Count());
                    Add("slider."+value+".affinity",s.Affinity(longList));
                    Add("slider."+value+".maxTopic",longList.GroupBy(x=>s.Latent[x]).Max(g=>g.Count()));
                }
                Add("daily.dateAloneChurn",1-Common(d,s.Top(Feed.Daily,day:1)));
                db.Explore.Trails[Feed.Daily]=new Trail {
                    Date=DateOnly.FromDateTime(Moment.LocalDateTime),
                    List=d.Select(id=>new Offer(id,new(),[])).ToList(), Furthest=-1 };
                var tomorrow = s.Top(Feed.Daily,day:1);
                Add("daily.unopenedChurn",1-Common(d,tomorrow));
                Add("daily.refreshedChart",s.Chart(tomorrow));
                db.Explore.Trails.Clear();
                double impact=s.Impact(f,2);
                double Vote(int sign,int age)
                {
                    db.Explore.Votes[MixedInterests.Vote]=new(sign,Moment.AddDays(-age));
                    return s.Impact(s.Top(Feed.Favorites),2);
                }
                double plus=Vote(1,0),minus=Vote(-1,0),oldPlus=Vote(1,150),oldMinus=Vote(-1,150);
                Add("feedback.plusGain",plus-impact);Add("feedback.minusDrop",impact-minus);
                Add("feedback.correctDirection",plus>minus?1:0);
                Add("feedback.freshDifference",plus-minus);
                Add("feedback.oldDifference",oldPlus-oldMinus);
                db.Explore.Votes.Clear();
                if(!s.Top(Feed.Favorites).SequenceEqual(f))throw new InvalidDataException("vote undo drift");
                db.Visits.Add(new(MixedInterests.Vote,1,40,Moment.LocalDateTime));
                if(!s.Top(Feed.Favorites).SequenceEqual(f))throw new InvalidDataException("brief accidental visit trained taste");
                db.Visits.Clear();
                db.Favorites.Clear();
                Add("cold.chart",s.Chart(s.Top(Feed.Daily)));
                foreach(var p in s.Pool)p.Book.Tags.Clear();
                Add("sparse.chart",s.Chart(s.Top(Feed.Daily)));
            }
        }
        Console.WriteLine("48 fixed mixed-interest profiles, 1/5/24/160 favorites, 300 shared candidates, noisy metadata, 12 results (20 for slider).");
        foreach(var (key,row) in samples.OrderBy(p=>p.Key))
            Console.WriteLine($"{key,-35} {row.Average(),8:F4}   min={row.Min():F4} max={row.Max():F4}");
        if(report)return 0;
        Check(Avg("cold.chart")>=.90 && Avg("sparse.chart")>=.90,"cold start and missing metadata still use current charts");
        Check(Avg("daily.unopenedChurn")>.45 && Avg("daily.refreshedChart")>.70,"daily refresh rotates unopened results with identical charts");
        Check(Avg("new.daily.chart")>.70 && Avg("new.favorites.affinity")>.70,"noisy metadata preserves chart and preference specialization");
        Check(Avg("new.favorites.1")>.45 && Avg("new.favorites.160")>.82,"one favorite beats chance and mature profiles concentrate on known interests");
        Check(Avg("new.reading.overlappingSeed")>.65 && Avg("new.reading.unfamiliarSeed")>.65 && Avg("new.reading.crossSeed")<.15,"reading follows overlapping and unfamiliar anchors");
        Check(Avg("new.overlap.dailyFavorites")<.50 && Avg("new.overlap.favoritesReading")<.45,"correlated chart and reading themes do not collapse the feeds");
        Check(Avg("feedback.correctDirection")>.80 && Avg("feedback.plusGain")>0 && Avg("feedback.minusDrop")>0,"explicit new votes move results in the intended direction");
        Check(Avg("feedback.oldDifference")<Avg("feedback.freshDifference")*.5,"old votes decay in influence while remaining undoable");
        Check(Avg("slider.50.artists")>Avg("slider.0.artists") && Avg("slider.50.maxTopic")<Avg("slider.0.maxTopic") && Avg("slider.50.affinity")>.58,
            "exploration slider improves creator and topic diversity while retaining interest");
        Check(Avg("new.adjacent")<.10 && Avg("new.artists.favorites")>=7,"adjacent creator repeats remain rare in the new profiles");
        Console.WriteLine($"OK {passed} additional recommendation gates");return 0;
    }
}
