#nullable disable
namespace NativeShelf.Bookshelf;

sealed partial class DiscoveryRanker
{
    readonly Dictionary<int, Scored> readyScores = [];

    sealed record Evidence(double score, double[] direct, double[] points, double[] charts,
        double all, double positive, double negative);

    Evidence[] Evaluate(Proposal[] pool)
    {
        var rows = pool.Select(p => {
            var b = p.Book;
            var terms = Vector(b);
            var r = p.Rank;
            return new {
                terms, personal=terms.Select((labels,i)=>PersonalScore(labels,i)).ToArray(),
                ranks=new[]{r.Today,r.Week,r.Total}, related=r.Related,
                likes=b.HasVoteCount || b.Likes>0 ? (int?)Math.Max(0,b.Likes) : null,
                penalty=recentDaily.Contains(b.Id)?dayPenalty:0,
                language=language!="" && b.Tags.GetValueOrDefault("language",[]).Contains(language)
                    ? (mode==Feed.Similar?1.7:mode==Feed.Daily?languageBoost*.45:languageBoost) : 0
            };
        }).ToArray();
        return RustCore.Discovery<Evidence[]>(new {
            op="score", mode=(int)mode, rows, seed=basis, rarity, weights,
            similarity=Weights[2][..5], neutral=neutralPopularity,
            feedback=votes.Select(v=>new {terms=v.vector,points=v.strength*100})
        });
    }

    static Library Capture(Library source, Feed mode, int seed, Trail prefix)
    {
        var p = source.Explore;
        var copy = new Library
        {
            Favorites = [..source.Favorites],
            Items = new(source.Favorites.Count + 128),
            Visits = p.UseReading ? source.Visits.Where(v => v.Page > 0 && v.Total > 0 && v.Page >= v.Total * .25).Take(40).ToList() : [],
            Explore = new Discovery
            {
                Mode = mode, Source = seed, UseReading = p.UseReading, Size = p.Size,
                FilterEditions = p.FilterEditions, Variety = p.Variety, Language = p.Language,
                Votes = new(p.Votes)
            }
        };
        static void Daily(Dictionary<Feed,Trail> from, Dictionary<Feed,Trail> to)
        {
            if (from.TryGetValue(Feed.Daily, out var old))
                to[Feed.Daily] = new() { Date = old.Date, List = [..old.List] };
        }
        if (mode == Feed.Daily)
        {
            Daily(p.Trails,copy.Explore.Trails);
            Daily(p.Previous,copy.Explore.Previous);
        }
        void Keep(int id)
        {
            if (!copy.Items.ContainsKey(id) && source.Items.TryGetValue(id,out var old))
                copy.Items[id] = old.Capture();
        }
        Keep(seed);
        foreach (int id in copy.Favorites) Keep(id);
        foreach (var visit in copy.Visits) Keep(visit.Id);
        foreach (int id in copy.Explore.Votes.Keys) Keep(id);
        if (prefix != null) foreach (var offer in prefix.List) Keep(offer.Id);
        return copy;
    }

    // Only scoring runs on a worker. Duplicate decisions use the live edition
    // index on the dispatcher, after checking any new feedback and cancellation.
    internal static async Task<DiscoveryRanker> Prepare(Library source,Feed mode,int seed,
        Proposal[] choices,DateTimeOffset now,int round,Trail prefix,CancellationToken ct)
    {
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            var view = Capture(source,mode,seed,prefix);
            var pool = choices.Select(p=>new Proposal(p.Book.Capture(),p.Rank)).ToArray();
            var ranked = await Task.Run(() =>
            {
                var model = new DiscoveryRanker(view,mode,seed,pool.Select(p=>p.Book),now,round);
                var scores = RustCore.Available ? model.Evaluate(pool) : null;
                int index = 0;
                foreach (var p in pool)
                {
                    ct.ThrowIfCancellationRequested();
                    model.readyScores[p.Book.Id] = model.Score(p,scores?[index++]);
                }
                return model;
            },ct);
            ct.ThrowIfCancellationRequested();
            // Retain only immutable normalized vectors. Never assign worker
            // metadata back over a newer detail or library refresh.
            foreach (var (id,item) in view.Items)
                if (item.Features != null && source.Items.TryGetValue(id,out var live) && ReferenceEquals(live.Tags,item.Tags))
                    live.Features = item.Features;
            // A completed synchronisation or a reader returning from another
            // tab may change the profile without creating a vote.
            if (!view.Favorites.SequenceEqual(source.Favorites)
                || view.Explore.UseReading!=source.Explore.UseReading
                || (view.Explore.UseReading && !view.Visits.SequenceEqual(
                    source.Visits.Where(v=>v.Page>0 && v.Total>0 && v.Page>=v.Total*.25).Take(40))))
                continue;
            var votes = source.Explore.Votes;
            if (votes.Count != view.Explore.Votes.Count || votes.Any(p => view.Explore.Votes.GetValueOrDefault(p.Key) != p.Value))
                continue;
            return ranked;
        }
    }
}
