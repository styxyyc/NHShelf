using NativeShelf.Bookshelf;

namespace NativeChecks;

internal static partial class Program
{
    static readonly DateTimeOffset Moment = new(2026,12,14,0,0,0,TimeSpan.Zero);
    // Topics are relevance labels for the evaluator only. The scorer sees
    // sparse, imperfect proxies in ordinary artist / subject / series tags.
    sealed record StoryCase(Proposal Entry, int Topic);
    sealed class SyntheticShelf
    {
        public Library Library = new();
        public Dictionary<int, StoryCase> Cases = new();
        public Proposal[] Pool => Cases.Values.Select(s => s.Entry).ToArray();
        readonly Random random;
        public const int FirstSeed = 9101, NextSeed = 9102, Feedback = 9103;
        public SyntheticShelf(int seed)
        {
            random = new Random(42 + 37 * seed);
            for (int n=0; n<120; n++)
            {
                int topic = n % 10 < 5 ? 0 : n % 10 < 8 ? 1 : 2;
                Manga m = Sample(1000+n, topic, n % 7);
                Library.Items[m.Id] = m; Library.Favorites.Add(m.Id);
            }
            Library.Items[FirstSeed] = Sample(FirstSeed, 6, 0);
            Library.Items[NextSeed] = Sample(NextSeed, 9, 0);
            Library.Items[Feedback] = Sample(Feedback, 1, 0);
            for (int t=0; t<12; t++)
            for (int k=0; k<24; k++)
            {
                int id = 10000 + t*24+k;
                var m = Sample(id, t, k%13);
                // Today's and weekly charts have some shared titles, but do
                // not systematically mirror the reader's own favorites.
                int day = (t is 4 or 7 && k<12) ? k*2+(t==4?1:2) : k==13 ? 25+t : 0;
                int week = (t is 5 or 7 && k<12) ? k*2+(t==5?1:2) : k==14 ? 25+t : 0;
                var rank = new Ranking(day, week, k<3 ? 12*k+t+1 : 0);
                Cases.Add(id,new(new(m,rank),t));
                Library.Items[id]=m;
            }
        }
        Manga Sample(int id,int topic,int author)
        {
            var m=new Manga{Id=id,Title="Journal "+id,Pages=random.Next(12,140),Likes=random.Next(200,18000)};
            m.Tags["tag"]=["mood "+(topic%4),"scene "+(topic*4+random.Next(3)), "palette "+(topic*2+random.Next(2)),
                "shape "+(random.Next(5)==0?random.Next(12):topic),"style "+random.Next(6),"month "+random.Next(12)];
            if (random.Next(10)>0 || id >= 9101 && id <=9103) m.Tags["artist"]=["studio "+topic+"-"+author];
            if (random.Next(10)>3) m.Tags["group"]=["crew "+topic+"-"+(author%3)];
            if (random.Next(10)>4) m.Tags["character"]=["figure "+(topic*3+random.Next(3))];
            if (random.Next(10)>3) m.Tags["parody"]=["series "+(topic*3+random.Next(3))];
            m.Tags["language"]=[random.Next(4)>0?"english":"japanese"];
            return m;
        }
        public int[] Top(Feed mode, int seed=0, int round=0, int day=0, bool block=false, int count=12)
        {
            Library.Explore.Mode=mode;Library.Explore.Source=seed;
            var when=Moment.AddDays(day);
            var blocked = block ? Library.Explore.Blocked(Library,[],DateOnly.FromDateTime(when.LocalDateTime),seed) : [];
            var choices=Pool.Where(p=>!blocked.Contains(p.Book.Id)).ToArray();
            return new DiscoveryRanker(Library,mode,seed,choices.Select(p=>p.Book),when,round)
                .Rank(choices,count).Select(x=>x.Id).ToArray();
        }
        public int Topic(int id) => Cases[id].Topic;
        public bool Chart(int id) => Cases[id].Entry.Rank.Today>0||Cases[id].Entry.Rank.Week>0;
        public string Artist(int id)=>Cases[id].Entry.Book.Tag("artist");
        public string Group(int id)=>Cases[id].Entry.Book.Tag("group");
        public double Jaccard(int id,int other)
        {
            var a=Cases[id].Entry.Book.Tags["tag"];var b=Cases[other].Entry.Book.Tags["tag"];
            return a.Intersect(b).Count()/(double)a.Union(b).Count();
        }
    }
    static int Recommend(bool reportOnly)
    {
        const int repetitions=32, k=12;
        var values = new Dictionary<string,List<double>>();
        void Add(string key,double value) { if(!values.TryGetValue(key,out var row))values[key]=row=[];row.Add(value); }
        double Mean(string key)=>values[key].Average();
        void RecordRank(SyntheticShelf s, Feed mode,int[] ids)
        {
            if (ids.Distinct().Count()!=k) throw new Exception("duplicate ID or missing result");
            string tag=mode.ToString();
            Add(tag+".charts",ids.Count(s.Chart)/(double)k);
            Add(tag+".profile",ids.Count(i=>s.Topic(i)<3)/(double)k);
            Add(tag+".seed",ids.Count(i=>s.Topic(i)==6)/(double)k);
            Add(tag+".subjects",ids.Select(s.Topic).Distinct().Count());
            Add(tag+".largestTopic",ids.GroupBy(s.Topic).Max(g=>g.Count()));
            var authors=ids.Select(s.Artist).Where(a=>a.Length!=0).ToArray();
            Add(tag+".artists",authors.Distinct().Count());
            Add(tag+".groups",ids.Select(s.Group).Where(a=>a.Length!=0).Distinct().Count());
            Add(tag+".largestArtist",authors.GroupBy(a=>a).Select(g=>g.Count()).DefaultIfEmpty(0).Max());
            Add(tag+".adjacentAuthor",ids.Zip(ids.Skip(1)).Count(p=>s.Artist(p.First)!=""&&s.Artist(p.First)==s.Artist(p.Second))/(k-1d));
            Add(tag+".jaccard",ids.SelectMany((id,index)=>ids.Skip(index+1).Select(other=>s.Jaccard(id,other))).Average());
            bool Relevant(int id)=>mode switch{Feed.Daily=>s.Chart(id),Feed.Favorites=>s.Topic(id)<3,_=>s.Topic(id)==6};
            Add(tag+".ndcg",ids.Select((n,i)=>Relevant(n)?1d/Math.Log2(i+2):0).Sum()/Enumerable.Range(0,k).Sum(i=>1d/Math.Log2(i+2)));
        }
        for(int step=0;step<repetitions;step++)
        {
            var s=new SyntheticShelf(step);
            var daily=s.Top(Feed.Daily);
            var liked=s.Top(Feed.Favorites);
            var similar=s.Top(Feed.Similar,SyntheticShelf.FirstSeed);
            RecordRank(s,Feed.Daily,daily);RecordRank(s,Feed.Favorites,liked);RecordRank(s,Feed.Similar,similar);
            Add("overlap.daily/favorites",daily.Intersect(liked).Count()/(double)k);
            Add("overlap.daily/reading",daily.Intersect(similar).Count()/(double)k);
            Add("overlap.favorites/reading",liked.Intersect(similar).Count()/(double)k);
            var changed=s.Top(Feed.Similar,SyntheticShelf.NextSeed);
            Add("changed seed hit",changed.Count(i=>s.Topic(i)==9)/(double)k);
            Add("changed seed overlap",changed.Intersect(similar).Count()/(double)k);
            if (!s.Top(Feed.Daily).SequenceEqual(daily)) throw new Exception("unstable same day order");
            Add("new round churn",1-daily.Intersect(s.Top(Feed.Daily,round:1)).Count()/(double)k);
            var profile=s.Library.Explore;
            foreach(var id in daily)profile.Seen[id]=DateOnly.FromDateTime(Moment.LocalDateTime);
            Add("next day overlap",daily.Intersect(s.Top(Feed.Daily,day:1,block:true)).Count()/(double)k);
            double Impact(int[] ids)=>ids.Select((id,i)=>s.Topic(id)==1?1d/Math.Log2(i+2):0).Sum();
            double start=Impact(liked);
            profile.Votes[SyntheticShelf.Feedback]=new(1,Moment);
            var plus=s.Top(Feed.Favorites);
            profile.Votes[SyntheticShelf.Feedback]=new(-1,Moment);
            var minus=s.Top(Feed.Favorites);
            Add("positive gain",Impact(plus)-start);Add("negative suppression",start-Impact(minus));
            Add("like beats dislike",Impact(plus)>Impact(minus)?1:0);
            profile.Votes.Clear();
            if(!s.Top(Feed.Favorites).SequenceEqual(liked)) throw new Exception("undo changed stable ranking");
            s.Library.Visits.Add(new(SyntheticShelf.Feedback,60,64,Moment.LocalDateTime));
            Add("recent gain",Impact(s.Top(Feed.Favorites))-start);
            profile.UseReading=false;
            if(!s.Top(Feed.Favorites).SequenceEqual(liked))throw new Exception("reading opt-out ineffective");
        }
        Console.WriteLine($"Fixed synthetic scenarios: {repetitions}, 288 candidates, 120 favorites each, k={k}");
        foreach(var (key,row) in values) Console.WriteLine($"{key,-27} mean={row.Average():F4}   min={row.Min():F4}   max={row.Max():F4}");
        var stress = new SyntheticShelf(33);
        int i=0;
        foreach(var item in stress.Cases.Values)
        {
            if (i++>=220)break;
            var m=item.Entry.Book;
            m.Tags["artist"]=["studio 0-0"];m.Tags["group"]=["crew 0-0"];
            m.Tags["tag"]=["mood 0","shape 0","scene 1","palette 0","style 1","month 0"];
        }
        int[] difficult=stress.Top(Feed.Favorites);
        int dominant=difficult.Count(id=>stress.Artist(id)=="studio 0-0");
        int creators=difficult.Select(stress.Artist).Where(a=>a.Length!=0).Distinct().Count();
        Console.WriteLine($"Skewed pool (220/288 one author, identical tags): dominant {dominant}/12, distinct named artists {creators}/12");
        if(reportOnly)return 0;
        Check(Mean("Daily.charts")>.60 && Mean("Daily.charts")>Mean("Favorites.charts")+.25,"daily emphasizes current charts");
        Check(Mean("Favorites.profile")>.80 && Mean("Favorites.profile")>Mean("Daily.profile")+.30,"collection emphasizes favorite topics");
        Check(Mean("Similar.seed")>.78 && Mean("changed seed hit")>.78 && Mean("changed seed overlap")<.20,"similarity follows the current book");
        Check(Mean("overlap.daily/favorites")<.40 && Mean("overlap.daily/reading")<.30 && Mean("overlap.favorites/reading")<.30,"feeds stay distinct");
        Check(Mean("positive gain")>0 && Mean("negative suppression")>0 && Mean("like beats dislike")>.80,"like/dislike changes rank in intended direction");
        Check(Mean("next day overlap")==0 && Mean("recent gain")>0,"recent signals and seen exclusions change recommendations");
        Check(Mean("Daily.artists")>=7 && Mean("Favorites.artists")>=7 && Mean("Similar.artists")>=6 &&
            Mean("Daily.adjacentAuthor")<.10 && Mean("Favorites.adjacentAuthor")<.10 && Mean("Similar.adjacentAuthor")<.10,"creator mix and adjacency");
        Check(dominant<=4 && creators>=6,"skewed pool cannot swamp a personal queue with one creator");
        Console.WriteLine($"OK {passed} recommendation gates");
        return 0;
    }
}
