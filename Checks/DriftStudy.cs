using NativeShelf.Bookshelf;
using System.IO;

namespace NativeChecks;

internal static partial class Program
{
    // All ranks and popularity numbers are absent. Change only the *order*
    // of the same set of saved books, never the candidate set, to isolate
    // response to a new interest. Topic truth is not passed to the ranker.
    static int DriftStudy(bool report)
    {
        const int runs = 40, size = 12;
        var metrics = new SortedDictionary<string,List<double>>();
        void Add(string name, double score)
        {
            if (!metrics.TryGetValue(name,out var list)) metrics.Add(name,list=[]);
            list.Add(score);
        }

        for(int user=0; user<runs; user++)
        {
            var rng=new Random(7409+user*397);
            var db=new Library();
            db.Explore.Mode=Feed.Favorites;
            var truth=new Dictionary<int,int>();
            int salt=user%10;
            bool Flip(double p)=>rng.NextDouble()<p;
            Manga Title(int id,int topic,int author)
            {
                truth.Add(id,topic);
                var m=db.Item(id);
                int category=(topic+salt)%10;
                // Some features are shared across true interests and a few
                // appear by chance in unrelated works.
                var tags=new List<string>{"general","paper","story"};
                for(int j=0;j<4;j++)
                {
                    int subject=Flip(.15)?rng.Next(10):category;
                    if(Flip(.72))tags.Add($"feature {j} {subject}");
                }
                if (Flip(.75)) tags.Add("broader " + category/2);
                for(int k=0;k<rng.Next(3,10);k++)tags.Add("noise "+rng.Next(72));
                if(Flip(.95))m.Tags["tag"]=[..tags];
                if(Flip(.90))m.Tags["artist"]=["artist "+author];
                if(Flip(.80))m.Tags["group"]=["circle "+author%18];
                if(Flip(.36))m.Tags["parody"]=["series "+category];
                if(Flip(.23))m.Tags["character"]=["cast "+category];
                m.Tags["language"]=["english"];
                m.Pages=rng.Next(8,100);
                return m;
            }
            // Most history is about topics 0 and 1. The smaller block is
            // about 2 and 3. Corresponding authors never occur in the pool.
            int[] old=Enumerable.Range(1,216).ToArray(), newer=Enumerable.Range(217,24).ToArray();
            foreach(int id in old)Title(id,Flip(.67)?0:1,rng.Next(50,90));
            foreach(int id in newer)Title(id,Flip(.60)?2:3,rng.Next(90,110));
            int[] subjects=Enumerable.Range(0,300).Select(x=>x%10).OrderBy(_=>rng.Next()).ToArray();
            var pool=subjects.Select((t,i)=>new Proposal(Title(10000+i,t,rng.Next(200,290)),new())).ToArray();
            int[] Rank(bool updated, Proposal[] candidates)
            {
                var rows=new DiscoveryRanker(db,Feed.Favorites,0,candidates.Select(x=>x.Book),Moment,0,updated)
                    .Rank(candidates,size);
                if(rows.Select(x=>x.Id).Distinct().Count()!=size||rows.Any(x=>x.Why.Length==0||db.Favorites.Contains(x.Id)))
                    throw new InvalidDataException("malformed drift list");
                return rows.Select(x=>x.Id).ToArray();
            }
            double Shift(int[] result)=>result.Count(i=>truth[i] is 2 or 3)/(double)size;
            foreach(bool updated in new[]{false,true})
            {
                string arm=updated?"new":"old";
                db.Favorites=[..old,..newer];
                var early=Rank(updated,pool);
                db.Favorites=[..newer.Take(6),..old,..newer.Skip(6)];
                var six=Rank(updated,pool);
                db.Favorites=[..newer,..old];
                var late=Rank(updated,pool);
                Add(arm+".past",Shift(early));
                Add(arm+".recent6",Shift(six));
                Add(arm+".recent24",Shift(late));
                Add(arm+".change",Shift(late)-Shift(early));
                Add(arm+".responded",Shift(late)>Shift(early)?1:0);
                Add(arm+".baseInterest",late.Count(i=>truth[i]<2)/(double)size);
                Add(arm+".eitherInterest",late.Count(i=>truth[i]<4)/(double)size);
                Add(arm+".artists",late.Select(i=>db.Item(i).Tag("artist")).Where(a=>a.Length>0).Distinct().Count());
                // Permuting the inputs must not amount to an artificial refresh.
                if(updated&&!late.SequenceEqual(Rank(true,pool.Reverse().ToArray())))
                    throw new InvalidDataException("input order affected ranking");
            }
            // Contrast a repeat-creator reader with the above new-creator
            // scenario. Some recurring artists also publish unrelated works.
            var routine=Enumerable.Range(300,120).ToArray();
            foreach(int id in routine)Title(id,id%3,300+id%12);
            db.Favorites=[..routine];
            var keep=new HashSet<int>();
            var mix=Enumerable.Range(0,300).Select(i=>{
                int artist=i%60, theme=i<60?artist%10:rng.Next(10);
                if(artist<12&&i>=60&&Flip(.64))theme=artist%3;
                if(artist<12&&theme==artist%3)keep.Add(20000+i);
                return new Proposal(Title(20000+i,theme,300+artist),new());
            }).ToArray();
            foreach(bool updated in new[]{false,true})
            {
                int[] list=Rank(updated,mix);
                Add((updated?"new":"old")+".artistAndTheme",list.Count(keep.Contains)/(double)size);
            }
            Add("chance.artistAndTheme",keep.Count/(double)mix.Length);
        }
        Console.WriteLine($"{runs} simulated profiles. Same 240 saves reordered, 300 candidates, no heat or charts. Top {size}.");
        foreach(var (metric,values) in metrics)
            Console.WriteLine($"{metric,-26} mean={values.Average():F4} min={values.Min():F4} max={values.Max():F4}");
        if (report) return 0;
        double Mean(string key)=>metrics[key].Average();
        Check(Mean("new.change")>.10 && Mean("new.change")>Mean("old.change"),"recent saves shift the list more than the 4.5 comparator");
        Check(Mean("new.recent6")>Mean("new.past") && Mean("new.recent24")>Mean("new.recent6"),"additional recent saves reinforce the new interest");
        Check(Mean("new.baseInterest")>.35 && Mean("new.eitherInterest")>.75,"retain earlier interests during a short-term shift");
        Check(Mean("new.artists")>=8,"many new creators remain represented");
        Check(Mean("new.artistAndTheme")>Mean("chance.artistAndTheme")*3 && Mean("new.artistAndTheme")>Mean("old.artistAndTheme")-.05,"repeated visits to an artist stay competitive with 4.5 even when popularity is unavailable");
        Console.WriteLine($"OK {passed} recency and missing-popularity gates");
        return 0;
    }
}
