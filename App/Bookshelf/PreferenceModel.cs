namespace NativeShelf.Bookshelf;

// Calibrate the subject profile to the available pool. A very common
// candidate label is less informative than one repeatedly chosen by this
// reader. This model never learns a negative vote from an unseen work.
sealed partial class DiscoveryRanker
{
    readonly bool adaptive;
    readonly Dictionary<string, double> relevance = new();
    readonly Dictionary<string, int> familiar = new();
    readonly Dictionary<string, List<string[][]>> byArtist = new();
    readonly List<string[][]> recentExamples = new();
    readonly Dictionary<string, int> libraryLabels = new();
    readonly Dictionary<string,double> expected = new();
    readonly double[] lengths = new double[7];
    double languageBoost = 4, repeatTrust = 1, returnRate = 1, averageEvidence, creatorBreadth = .5;
    // Repeated creator preference varies by reader. Keep this a soft
    // expectation: a narrow pool may still contain just one creator.
    bool FamiliarCreator(string[][] vector)
    {
        foreach (var tag in vector[3]) if (familiar.ContainsKey(tag)) return true;
        return false;
    }
    double Breadth(string[][] vector, Dictionary<string, int>[] counts, int position, int returns)
    {
        if (mode == Feed.Similar || position == 0) return 0;
        double sum = 0;
        foreach (var t in vector[0])
        {
            double seen = counts[0].GetValueOrDefault(t);
            sum += Math.Max(0, seen - Math.Max(1, expected.GetValueOrDefault(t) * position)) * Math.Min(1, Importance(t));
        }
        double cost = Math.Min(17, 7 * sum / Math.Max(4, vector[0].Length));
        if (mode == Feed.Favorites && returnRate < 1 && FamiliarCreator(vector))
        {
            double above = returns - position * returnRate * (1 - variety);
            if (above > 0) cost += Math.Min(19, above * 13);
        }
        return cost;
    }
    static int LengthBucket(int n) => n switch { <= 0 => 0, <= 12 => 1, <= 24 => 2, <= 40 => 3, <= 68 => 4, <= 120 => 5, _ => 6 };

    void Calibrate(Manga[] pool)
    {
        if (mode == Feed.Similar || known < 12) return;
        var poolCounts = new Dictionary<string,double>();
        double catalogued = 0;
        int trained = 0, languages = 0, majority = 0;
        // One prolific contributor can occupy most of a query. Reduce its
        // influence on the background without hiding any of its candidates.
        var supply = new Dictionary<string,int>();
        foreach (var b in pool)
        {
            var authors = Vector(b)[3];
            if (mode == Feed.Favorites)
                foreach (var a in authors) if (!byArtist.ContainsKey(a)) byArtist.Add(a, []);
            if (authors.Length > 0) supply[authors[0]] = supply.GetValueOrDefault(authors[0]) + 1;
        }
        if (mode == Feed.Favorites)
        {
            foreach (var id in db.Favorites)
            {
                if (!db.Items.TryGetValue(id, out var b) || settings.Hidden(id)) continue;
                var v = Vector(b);
                if (v[0].Length < 3) continue;
                if (recentExamples.Count < 24) recentExamples.Add(v);
                foreach (var a in v[3])
                    if (byArtist.TryGetValue(a, out var list) && list.Count < 8) list.Add(v);
            }
        }
        int differentRuns = 0;
        double knownCreators = 0, repeated = 0;
        string? previousArtist = null;
        var lastVisit = new Dictionary<string,int>();
        var recent = new HashSet<string>();
        int credits = 0;
        int[] poolSizes = new int[7], trainingSizes = new int[7];
        foreach (var b in pool)
        {
            int bucket = LengthBucket(b.Pages);
            poolSizes[bucket]++;
            var tags = Vector(b)[0];
            if (tags.Length == 0) continue;
            var authors = Vector(b)[3];
            double mass = authors.Length == 0 ? 1 : Math.Min(1, 3.0 / supply[authors[0]]);
            catalogued += mass;
            foreach (var t in tags) poolCounts[t] = poolCounts.GetValueOrDefault(t) + mass;
        }
        // Estimate repeat-creator interest from the reader's own chronology,
        // without looking at the future holdout or other accounts.
        for (int i = db.Favorites.Count - 1; i >= 0; i--)
        {
            if (!db.Items.TryGetValue(db.Favorites[i], out var b) || settings.Hidden(b.Id)) continue;
            var v = Vector(b);
            trainingSizes[LengthBucket(b.Pages)]++;
            if (v[0].Length > 0)
            {
                trained++;
                foreach (var t in v[0]) libraryLabels[t] = libraryLabels.GetValueOrDefault(t) + 1;
            }
            // Consecutive installments count once. A return after several
            // changes of author counts even for a short reading rotation.
            if (v[3].Length > 0 && previousArtist != v[3][0])
            {
                differentRuns++;
                previousArtist = v[3][0];
            }
            foreach (var creator in v[3])
            {
                if (i < 60) { recent.Add(creator); credits++; }
                if (!lastVisit.TryGetValue(creator, out int prior) || differentRuns - prior >= 4)
                {
                    if (i < 320)
                    {
                        double weight = Math.Pow(.5,i/64d)/v[3].Length;
                        knownCreators+=weight;
                        if (familiar.ContainsKey(creator)) repeated+=weight;
                    }
                    familiar[creator] = familiar.GetValueOrDefault(creator) + 1;
                }
                lastVisit[creator] = differentRuns;
            }
            if (b.Tags.TryGetValue("language", out var values) && values.Length > 0)
            {
                languages++;
                if (values.Contains(language)) majority++;
            }
        }
        creatorBreadth = (recent.Count + 3d) / (credits + 6);
        returnRate = (repeated + 2.5) / (knownCreators + 5);
        repeatTrust = Math.Clamp(returnRate * 1.4, .12, 1);
        if (languages > 10 && language.Length > 0)
            languageBoost = 2 + 9 * Math.Clamp(((double)majority / languages - .4) / .55, 0, 1);
        if (trained < 12) return;
        foreach (var (label, count) in poolCounts)
        {
            double observed = libraryLabels.GetValueOrDefault(label);
            double rate = (observed + 2d) / (trained + 10d);
            expected[label] = count / catalogued;
            // Weak contrasts and single occurrences get little influence.
            // Both a favorite's and a proposal's tags are counted once.
            double background = (count + 1 + 14 * rate) / (catalogued + 19d);
            double lift = Math.Clamp(Math.Log(rate / background), -1.4, 1.4);
            double confidence = (count + observed) / (count + observed + 1d);
            double learned = profile[0].GetValueOrDefault(label);
            relevance[label] = .035 * learned + .965 * confidence * lift;
        }
        averageEvidence = poolCounts.Sum(pair => pair.Value * relevance[pair.Key]) / Math.Max(1, poolCounts.Values.Sum());
        if (known - trainingSizes[0] > 20)
        {
            for (int i = 1; i < lengths.Length; i++)
            {
                double p = (trainingSizes[i] + 3d) / (known - trainingSizes[0] + 18);
                double q = (poolSizes[i] + 50 * p) / (pool.Length - poolSizes[0] + 50);
                lengths[i] = Math.Clamp(Math.Log(p / q), -1, 1);
            }
        }
    }

    // Joint evidence on an actual book can connect a person to a new
    // artist even when a niche theme has not yet reached the top tags.
    (double Fit,bool SameArtist) ClosestReading(string[][] candidate)
    {
        if (candidate[0].Length < 3) return default;
        double best = 0;
        bool related = false;
        void Examine(string[][] example,bool same)
        {
            double similar = Match(candidate[0],example[0],0);
            if (similar < .28) return;
            if (Match(candidate[1],example[1],1)>0) similar += .14;
            if (Match(candidate[2],example[2],2)>0) similar += .06;
            if (same)
                similar += Math.Clamp((Math.Max(creatorBreadth,returnRate)-.5)*.4,-.12,.12);
            if (similar>best) { best=similar; related=same; }
        }
        foreach (var example in recentExamples)
            Examine(example,Match(candidate[3],example[3],3)>0);
        foreach (var name in candidate[3])
            if (byArtist.TryGetValue(name, out var examples))
                foreach (var example in examples) Examine(example,true);
        return (Math.Clamp((best-.42)/.44,0,1),related);
    }

    // Common labels should not drown out a smaller, well-supported interest.
    // Estimate how much of each personal topic has already been served. For
    // sparse profiles rely on direct overlap rather than estimated prevalence.
    (string Label,double Weight)[] Interests(string[] labels)
    {
        if (labels.Length == 0 || known < 12) return [];
        return labels.Select(t => (Label:t, Weight: profile[0].GetValueOrDefault(t) *
                Math.Clamp(Importance(t)-.62,0,1) * Math.Clamp(libraryLabels.GetValueOrDefault(t)/3d,.1,1)))
            .Where(p => p.Weight>.15).OrderByDescending(p=>p.Weight).Take(5).ToArray();
    }
    double InterestGap((string Label, double Weight)[] labels, Dictionary<string,int> counted,int position)
    {
        double value=0;
        foreach(var (t,weight) in labels)
        {
            int seen=counted.GetValueOrDefault(t);
            value+=weight*(1d/(1+seen)-Math.Max(0,seen-Math.Max(1.5,position*.35))*.26);
        }
        return Math.Clamp(value*3.5,-10,10);
    }

    // When the library is small, combinations supported by the *same*
    // favorite carry more evidence than a few isolated, generic matches.
    double SmallCollection(string[][] features)
    {
        var tags = features[0];
        double best = 0;
        foreach (var reference in anchors)
        {
            double common = 0;
            foreach (var tag in tags)
                if (reference[0].Contains(tag)) common += Math.Clamp(Importance(tag)-.68,0,1);
            double affinity = Math.Min(1,common / Math.Max(2,Math.Sqrt(tags.Length*reference[0].Length)*.50));
            if (Match(features[1],reference[1],1)>0) affinity+=.32;
            if (Match(features[2],reference[2],2)>0) affinity+=.32;
            if (affinity>0 && Match(features[3],reference[3],3)>0) affinity+=.10;
            best=Math.Max(best,affinity);
        }
        return (26-variety*12)*best;
    }

    double PersonalScore(string[] labels, int type)
    {
        if (labels.Length == 0) return 0;
        if (type == 0 && relevance.Count != 0)
        {
            double sum = 0;
            foreach (var label in labels) sum += relevance.GetValueOrDefault(label);
            // Comparing means removes the old advantage of very long tag lists.
            // Center on the observed pool and shrink short descriptions.
            // Otherwise a near-empty record would outrank a detailed one
            // whenever most tag evidence is negative.
            return Math.Clamp((.39 * labels.Length + (sum - labels.Length * averageEvidence) * 2.1 + 1) / (labels.Length + 7), -.25, 1);
        }
        var score = ProfileScore(labels, type);
        if (type == 3)
        {
            int support = 0;
            foreach (var label in labels) support = Math.Max(support, familiar.GetValueOrDefault(label));
            score *= Math.Min(1, repeatTrust * (.5 + .24 * Math.Max(0, support - 1)));
        }
        if (type != 3) score *= .25 + .75 * repeatTrust;
        return score;
    }
}
