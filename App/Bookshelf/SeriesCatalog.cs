namespace NativeShelf.Bookshelf;

internal sealed record SeriesHit(SeriesTitle Title,Relation Kind,bool Saved,bool Local,bool Hidden,bool Suggest)
{
    internal int Id=>Title.Id;
    internal SeriesBook Book=>Title.Book;
    internal string Group {get;init;}=Title.EpisodeKey;
    internal string Note {get;init;}="";
    internal bool Corrected {get;init;}
    internal bool Preferred {get;init;}
    internal bool Alternative=>Kind==Relation.Edition&&!Saved&&!Hidden;
    internal bool Confirmed=>Kind is not (Relation.Possible or Relation.Collection)&&!Title.IsSample&&!Title.Ambiguous;
    internal string Reason => Note.Length!=0?Note:Kind switch
    {
        Relation.Source => "查找起点",
        Relation.Edition => "同集或同作的其他版本",
        Relation.Extra => "番外或续篇",
        Relation.Collection => "合集或合订范围",
        Relation.Possible => "卷号或署名待核对",
        _ => "同系列 · 不同集"
    };
}
internal sealed record SeriesPage(SeriesTitle Seed,SeriesHit[] Items,int[] Gaps,DateTimeOffset Checked,bool Partial)
{
    internal SeriesHit[] Needed {get;} = Items.Where(h=>h.Suggest).ToArray();
    internal int Versions => Items.Count(h=>h.Alternative);
    internal int OwnedParts=>Items.Where(h=>h.Saved&&h.Confirmed).Select(h=>h.Group).Distinct().Count();
    internal int Collections=>Items.Count(h=>h.Kind==Relation.Collection&&!h.Hidden);
    internal int Reviews=>Items.Count(h=>h.Kind==Relation.Possible&&!h.Hidden);
    internal int Owned => Items.Count(h=>h.Saved);
    internal string Missing
    {
        get
        {
            if(Gaps.Length==0)return "";
            var missing=Gaps.Where(n=>!Needed.Any(h=>h.Title.Part?.Number==n)).ToArray();
            return missing.Length==0?"":"待核对序号 "+string.Join("、",missing.Take(6))+(missing.Length>6?"…":"");
        }
    }
}
internal sealed record SeriesPlan(SeriesTitle Seed,int[] Members,DateTimeOffset Checked,bool Partial);
internal sealed record TrackingSnapshot(Manga[] Books,Dictionary<int,LabelData> Labels,int[] Favorites,
    int[] Local,HashSet<int> Queued,HashSet<int> Selections,SeriesRules Rules,Dictionary<int,SeriesReport> Reports,HashSet<int> Hidden,HashSet<int> Muted,SeriesChoices Choices)
{
    // Capture on the dispatcher. Metadata is replaced, never mutated on a worker.
    internal static TrackingSnapshot Capture(Library db,int[] local,IEnumerable<int>? favorites=null)
    {
        var saved=(favorites??db.Favorites).Distinct().ToArray();
        var reports=db.Tracking.Reports;
        return new(db.Items.Values.Where(b=>!LocalBooks.Independent(b.Id)).Select(b=>b.Capture()).ToArray(),new(db.Labels),saved,local,[..db.Queue],[..db.Pick],
            SeriesRules.Capture(db.Naming),new(reports),new(db.Tracking.Hidden),new(db.Tracking.Muted),db.Tracking.Choices.Capture());
    }
}

// Index normalized title variants once. Group candidates by volume before
// choosing any suggestions, so one translation cannot create another gap.
internal sealed class SeriesCatalog
{
    readonly Dictionary<int,SeriesTitle> titles=[];
    readonly Dictionary<string,List<SeriesTitle>> byName=[];
    readonly Dictionary<int,List<SeriesTitle>> byArtist=[];
    readonly HashSet<int> saved,local;
    readonly TrackingSnapshot snapshot;
    internal readonly List<SeriesPlan> Plans=[];
    internal SeriesTitle? Find(int id)=>titles.GetValueOrDefault(id);
    internal SeriesCatalog(TrackingSnapshot data,CancellationToken ct)
    {
        snapshot=data;
        saved=[..data.Favorites];local=[..data.Local];
        var books=new Dictionary<int,SeriesBook>();
        // Artist tag IDs are global. A resolved public tag on one gallery
        // also documents another saved listing with the very same raw tag.
        var known=new Dictionary<int,LabelData>(data.Labels);
        foreach(var report in data.Reports.Values)
            foreach(var book in report.Matches.Prepend(report.Source))
                foreach(var tag in book.Labels)
                    if(tag.Id>0&&SeriesBook.Useful(tag.Type))known.TryAdd(tag.Id,new(tag.Type,tag.Name));
        void Add(SeriesBook b)
        {
            if(b.Info is not {Id:>0,Blacklisted:false} || b.Labels==null)return;
            books[b.Id]=books.TryGetValue(b.Id,out var previous)?previous.Enrich(b):b;
        }
        foreach(var m in data.Books){ct.ThrowIfCancellationRequested();Add(SeriesBook.From(m,known));}
        foreach(var (id,report) in data.Reports)
        {
            if(!saved.Contains(id) && !report.Matches.Any(b=>saved.Contains(b.Id)))continue;
            Add(report.Source);
            foreach(var b in report.Matches)Add(b);
        }
        foreach(var b in books.Values)
        {
            ct.ThrowIfCancellationRequested();
            var title=new SeriesTitle(b,data.Rules);titles[b.Id]=title;
            foreach(int artist in title.ArtistIds)
            {
                if(!byArtist.TryGetValue(artist,out var authored))byArtist[artist]=authored=[];
                authored.Add(title);
            }
            foreach(string key in title.Keys)
            {
                if(!byName.TryGetValue(key,out var hits))byName.Add(key,hits=[]);
                hits.Add(title);
            }
        }
        var used=new HashSet<int>();
        foreach(int id in data.Favorites)
        {
            ct.ThrowIfCancellationRequested();
            if(!used.Add(id)||!titles.TryGetValue(id,out var first)||!first.Searchable)continue;
            var siblings=Family(first,used,ct);
            // A bilingual volume is often the only bridge between two editions
            // whose catalog titles share no characters.
            var ids=siblings.Select(t=>t.Id).ToArray();
            used.UnionWith(ids);
            // Stable anchor across reordering and different translations.
            var seed=siblings.OrderByDescending(t=>!t.IsSample&&!t.Ambiguous&&!t.Supplement&&!t.Compilation).ThenByDescending(t=>t.Numbered).ThenByDescending(t=>t.Keys.Count).ThenBy(t=>t.Id).First();
            var newest=ids.Where(data.Reports.ContainsKey).Select(i=>data.Reports[i]).MaxBy(r=>r.Checked);
            Plans.Add(new(seed,ids,newest?.Checked??default,newest?.Partial??false));
        }
    }
    List<SeriesTitle> Family(SeriesTitle first,HashSet<int>? used,CancellationToken ct)
    {
        var collected=new List<SeriesTitle>{first};
        var seen=new HashSet<int>{first.Id};
        var names=new HashSet<string>();
        for(int i=0;i<collected.Count;i++)
        {
            ct.ThrowIfCancellationRequested();
            var bridge=collected[i];
            foreach(string key in bridge.Keys)
            {
                if(!names.Add(key)||!byName.TryGetValue(key,out var list))continue;
                foreach(var t in list)
                {
                    if(used?.Contains(t.Id)==true||seen.Contains(t.Id))continue;
                    if(!saved.Contains(t.Id))
                    {
                        if(t.Bridge&&bridge.Verified(t)&&bridge.Compare(t) is Relation.Episode or Relation.Edition)
                        {
                            foreach(string alias in t.Keys)
                                if(!names.Contains(alias)&&byName.TryGetValue(alias,out var translations))
                                    foreach(var other in translations)
                                        if(saved.Contains(other.Id)&&!seen.Contains(other.Id)&&used?.Contains(other.Id)!=true&&
                                            first.Verified(other)&&t.Verified(other)&&t.SameFamily(other))
                                        {seen.Add(other.Id);collected.Add(other);}
                        }
                        continue;
                    }
                    if(!first.SameCredits(t)||!bridge.SameCredits(t))continue;
                    seen.Add(t.Id);collected.Add(t);
                }
            }
        }
        return collected;
    }
    internal bool Muted(SeriesPlan group)=>group.Members.Any(snapshot.Muted.Contains);
    internal IEnumerable<SeriesPage> Summaries(CancellationToken ct)
    {
        foreach(var group in Plans)
        {
            ct.ThrowIfCancellationRequested();
            if(Muted(group))continue;
            var page=Resolve(group.Seed, checkedAt:group.Checked,partial:group.Partial);
            if(page.Items.Length>1||page.Gaps.Length!=0)yield return page;
        }
    }
    internal SeriesPage Resolve(SeriesTitle seed,IEnumerable<SeriesTitle>? incoming=null,
        DateTimeOffset checkedAt=default,bool partial=false)
    {
        SeriesTitle Combined(SeriesTitle received)=>titles.TryGetValue(received.Id,out var known)&&!ReferenceEquals(known,received)
            ?new(known.Book.Enrich(received.Book),snapshot.Rules):received;
        var fresh=incoming?.ToArray();
        seed=Combined(seed);
        var anchors=Family(seed,null,default);
        var candidates=new Dictionary<int,SeriesTitle>{{seed.Id,seed}};
        var names=anchors.SelectMany(a=>a.Keys).ToHashSet();
        void Collect(IEnumerable<string> keys)
        {
            foreach(string name in keys)
                if(byName.TryGetValue(name,out var matches))foreach(var t in matches)candidates.TryAdd(t.Id,t);
        }
        Collect(names);
        if(fresh!=null)foreach(var t in fresh)if(t.Id!=seed.Id&&!t.Book.Info.Blacklisted)candidates[t.Id]=Combined(t);
        if(fresh!=null||seed.Book.Labels.Any(x=>x.Type=="artist"&&x.Id>0&&!snapshot.Labels.ContainsKey(x.Id)))
        {
            var extra=(fresh??[]).Prepend(seed).SelectMany(t=>t.Book.Labels)
                .Where(t=>t.Type=="artist"&&t.Id>0&&!snapshot.Labels.ContainsKey(t.Id))
                .DistinctBy(t=>t.Id).ToDictionary(t=>t.Id,t=>new LabelData(t.Type,t.Name));
            if(extra.Count>0)
                foreach(var t in candidates.Values.ToArray())
                    if(t.ArtistIds.Count==0 && t.Book.Info.TagIds?.Any(extra.ContainsKey)==true)
                        candidates[t.Id]=new(t.Book.Enrich(SeriesBook.From(t.Book.Info,extra)),snapshot.Rules);
        }
        // Approximate lookup is confined to a small verified artist bucket.
        // It may add a review card but never a continuation or alias.
        if(seed.Numbered)
            foreach(int artist in seed.ArtistIds)
                if(byArtist.TryGetValue(artist,out var authored)&&authored.Count<=96)
                    foreach(var t in authored)
                        if(!candidates.ContainsKey(t.Id)&&t.Numbered&&seed.CloseName(t))candidates.TryAdd(t.Id,t);

        var anchorIds=anchors.Select(a=>a.Id).ToHashSet();
        var representatives=anchors.SelectMany(a=>a.Keys.Select(key=>(key,book:a)))
            .GroupBy(v=>(v.key,v.book.Unit,v.book.Supplement,v.book.Compilation,Split:v.book.Sub!="",Half:v.book.Division!=""))
            .Select(g=>g.First().book).DistinctBy(a=>a.Id).ToArray();
        var aliases=candidates.Values.Where(t=>t.Bridge&&t.Keys.Overlaps(names)&&t.Keys.Any(k=>!names.Contains(k))&&
            representatives.Any(a=>a.Verified(t)&&a.Compare(t) is Relation.Edition or Relation.Episode)).ToArray();
        Collect(aliases.SelectMany(t=>t.Keys).Distinct());
        var byIssue=anchors.GroupBy(a=>a.EpisodeKey).ToDictionary(g=>g.Key,g=>g.ToArray());
        var bundles=anchors.Where(t=>t.Compilation&&t.RangeEnd!=null&&!t.IsSample&&!t.Ambiguous).ToArray();
        var all=new List<SeriesHit>();
        foreach(var t in candidates.Values)
        {
            bool source=t.Id==seed.Id;
            Relation? kind=source?Relation.Source:null;
            string note="";
            if(!source)
            {
                bool linked=!seed.Keys.Overlaps(t.Keys)&&seed.Verified(t)&&(anchorIds.Contains(t.Id)||!names.Overlaps(t.Keys)&&aliases.Any(b=>b.Verified(t)&&b.Keys.Overlaps(t.Keys)));
                if(byIssue.TryGetValue(t.EpisodeKey,out var equal))
                    foreach(var other in equal)
                    {
                        if(other.Id==t.Id)continue;
                        var relation=other.Compare(t,linked);
                        if(relation==Relation.Edition){kind=relation;break;}
                        if(relation==Relation.Possible)kind=relation;
                    }
                // A credible saved range takes priority over a single other
                // volume in the same series. Never infer coverage across units.
                if(bundles.FirstOrDefault(a=>a.Covers(t)&&a.SameCredits(t)) is {} covering)
                {
                    kind=Relation.Collection;
                    note=saved.Contains(covering.Id)?"收藏的合订范围已包含这一集":"当前合订本的范围已包含这一集";
                }
                if(kind==null)
                {
                    foreach(var other in representatives)
                    {
                        if(other.Id==t.Id)continue;
                        var relation=other.Compare(t,linked);
                        if(relation==null)continue;
                        if(kind==null||kind==Relation.Possible||relation==Relation.Edition)kind=relation;
                        if(kind is Relation.Episode or Relation.Edition or Relation.Extra)break;
                    }
                    if(kind==null&&saved.Contains(t.Id))
                        kind=anchors.FirstOrDefault(a=>a.Id!=t.Id&&a.SameFamily(t))?.Compare(t);
                }
                if(kind==null)continue;
                if(kind==Relation.Possible)note=seed.ReviewReason(t);
                else if(linked&&note.Length==0)note="同一作者的双语标题相互印证";
            }
            all.Add(new(t,kind??Relation.Source,saved.Contains(t.Id),local.Contains(t.Id),!source&&!saved.Contains(t.Id)&&snapshot.Hidden.Contains(t.Id),false)
                {Note=note,Preferred=snapshot.Choices.Preferred.Contains(t.Id)});
        }
        var units=all.Where(x=>x.Confirmed&&!x.Title.Supplement&&x.Title.Unit!="").Select(x=>x.Title.Unit).Distinct().ToArray();
        var indexed=all.ToDictionary(h=>h.Id);
        for(int i=0;i<all.Count;i++)
        {
            var h=all[i];var t=h.Title;
            string unit=t.Unit.Length==0&&units.Length==1?units[0]:t.Unit;
            if(units.Length>1&&(t.Unit==""||!anchors.Any(a=>a.Unit==t.Unit))&&!t.Supplement&&h.Kind is Relation.Episode or Relation.Edition)
                h=h with{Kind=Relation.Possible,Note="卷、话并存，无法确定编号单位"};
            string key=h.Kind is Relation.Collection or Relation.Possible?"review."+h.Id:
                (t.Supplement?"":unit)+t.EpisodeKey;
            all[i]=indexed[h.Id]=h with{Group=key};
        }
        for(int i=0;i<all.Count;i++)
        {
            var h=all[i];
            if(h.Kind==Relation.Source||!snapshot.Choices.Corrections.TryGetValue(h.Id,out var choice)||
                !indexed.TryGetValue(choice.Origin,out var origin)||!origin.Confirmed||
                !origin.Saved&&origin.Kind!=Relation.Source||h.Title.IsSample||h.Title.Compilation)continue;
            all[i]=h with{Group=choice.Edition?origin.Group:"manual."+h.Id,Corrected=true,
                Kind=choice.Edition?Relation.Edition:Relation.Episode,
                Note=choice.Edition?"你已标为 #"+origin.Id+" 的其他版本":"你已确认为独立分集"};
        }
        Rank(all,anchors);
        var gaps=Gaps(all,bundles);
        var ordered=all.OrderBy(h=>h.Title.Compilation?3:h.Title.Supplement?2:1)
            .ThenBy(h=>h.Title.Part?.Number??0).ThenBy(h=>h.Title.Part?.Label,QueueNames.Natural)
            .ThenBy(h=>h.Title.Sub,QueueNames.Natural).ThenBy(h=>h.Title.Division,QueueNames.Natural)
            .ThenByDescending(h=>h.Kind==Relation.Source).ThenByDescending(h=>h.Saved)
            .ThenByDescending(h=>h.Suggest).ThenBy(h=>h.Id).ToArray();
        return new(seed,ordered,gaps,checkedAt,partial);
    }

    void Rank(List<SeriesHit> all,List<SeriesTitle> anchors)
    {
        var languages=anchors.Where(t=>saved.Contains(t.Id)).Select(t=>t.Book.Language).Where(s=>s!="")
            .GroupBy(x=>x).ToDictionary(g=>g.Key,g=>g.Count());
        var already=all.Where(h=>h.Confirmed&&(h.Saved||h.Kind==Relation.Source)).Select(h=>h.Group).ToHashSet();
        var groups=all.Select((hit,i)=>(hit,i)).Where(x=>x.hit.Kind is Relation.Episode or Relation.Extra)
            .GroupBy(x=>x.hit.Group).ToArray();
        foreach(var cluster in groups)
        {
            bool taken=already.Contains(cluster.Key);
            var ranked=cluster.Where(x=>!x.hit.Hidden&&!x.hit.Saved)
                .OrderByDescending(x=>x.hit.Local)
                .ThenByDescending(x=>snapshot.Queued.Contains(x.hit.Id))
                .ThenByDescending(x=>snapshot.Selections.Contains(x.hit.Id))
                .ThenByDescending(x=>x.hit.Preferred)
                .ThenByDescending(x=>languages.GetValueOrDefault(x.hit.Book.Language))
                .ThenByDescending(x=>x.hit.Book.Language==(snapshot.Rules.ChineseFirst?"chinese":"japanese"))
                .ThenByDescending(x=>x.hit.Book.Info.NumFavorites).ThenBy(x=>x.hit.Id).ToArray();
            if(ranked.Length==0)continue;
            // Same number with drastically different content is not proof of
            // equivalence. In particular never bulk-pick either side blindly.
            bool conflict=ranked.Length>1&&!ranked[0].hit.Preferred&&
                ranked.Skip(1).Any(x=>ranked[0].hit.Title.Compare(x.hit.Title)==Relation.Possible);
            foreach(var (hit,i) in ranked)
            {
                if(conflict&&!taken)
                    all[i]=hit with{Kind=Relation.Possible,Note="同编号版本信息冲突，请核对",Group="review."+hit.Id};
                else if(!taken&&i==ranked[0].i)all[i]=hit with{Suggest=true};
                else all[i]=hit with{Kind=Relation.Edition};
            }
        }
    }

    static int[] Gaps(List<SeriesHit> all,SeriesTitle[] bundles)
    {
        var numbers=all.Where(h=>h.Confirmed&&!h.Title.Supplement&&h.Title.Sub.Length==0&&h.Title.Division.Length==0&&
            h.Title.Part is {Number:>=1 and <=300} p&&p.Label.All(char.IsAsciiDigit)).ToArray();
        var owned=numbers.Where(h=>h.Saved||h.Kind==Relation.Source).ToArray();
        if(owned.Length==0||owned.Select(h=>h.Title.Unit).Where(s=>s!="").Distinct().Count()>1)return [];
        var known=owned.Select(h=>(int)h.Title.Part!.Number).ToHashSet();
        foreach(var bundle in bundles.Where(b=>b.SameScale(owned[0].Title)))
        {
            if(bundle.RangeEnd is not (>=1 and <=300)||bundle.Part is not {Number:>=1} start||
                decimal.Truncate(start.Number)!=start.Number||decimal.Truncate(bundle.RangeEnd.Value)!=bundle.RangeEnd.Value)continue;
            int first=(int)start.Number;known.UnionWith(Enumerable.Range(first,(int)bundle.RangeEnd.Value-first+1));
        }
        var hidden=numbers.Where(h=>h.Hidden).Select(h=>(int)h.Title.Part!.Number).ToHashSet();
        var values=known.Order().ToArray();
        List<int> missing=[];
        for(int i=1;i<values.Length;i++)
        {
            int gap=values[i]-values[i-1]-1;
            if(gap is >0 and <=24)missing.AddRange(Enumerable.Range(values[i-1]+1,gap).Except(hidden));
        }
        return [..missing];
    }
}
