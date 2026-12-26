using CoreCard=NativeShelf.Core.Card;

namespace NativeShelf.Bookshelf;

// All new tracking calls are anonymous, including when the rest of the UI is
// signed in. Only compact, verified matches are retained by the caller.
internal sealed class TrackingClient(Transport http, bool background=false,Action<TimeSpan>? waiting=null)
{
    async Task<T> Read<T>(string path,CancellationToken ct)
    {
        using var use=NetworkScope.Purpose(Feature.None)==Feature.None?NetworkScope.Enter(Feature.Series):null;
        http.Rates.Network.Require(NetworkScope.Purpose(Feature.Series));
        int reserve=background?3:1;
        while(true)
        {
            ct.ThrowIfCancellationRequested();
            if(http.Offline)throw new UserError("离线模式下仅显示本机记录。",ErrorKind.Offline);
            if(http.Rates.Remaining>TimeSpan.Zero)throw RateGate.Limited(http.Rates.Remaining);
            var delay=http.BackgroundDelay(path,reserve);
            if(delay<=TimeSpan.Zero)break;
            if(!background)throw RateGate.Limited(delay);
            waiting?.Invoke(delay);
            await Task.Delay(delay+TimeSpan.FromMilliseconds(75),ct);
        }
        var bytes=await http.PublicRead(path,reserve,ct).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        try{return Codec.Read<T>(bytes);}
        catch(JsonException){throw new UserError("公开目录返回的资料不完整，已保留上次结果。",ErrorKind.Format);}
    }
    async Task<Listing> GetList(Route route,CancellationToken ct) =>
        (await Read<Listing>(route.Endpoint(),ct).ConfigureAwait(false)).Validate();

    internal async Task<ArtistWatch> CheckArtist(ArtistWatch watch,CancellationToken ct)
    {
        if(watch.Artist.Id<=0||watch.Artist.Type!="artist")throw new UserError("请从作者标签进入。");
        List<CoreCard> latest=[];
        var seen=watch.Latest.Select(c=>c.Id).ToHashSet();
        for(int p=1;p<=4;p++)
        {
            var data=await GetList(new(Area.Tag,Id:watch.Artist.Id,Page:p),ct).ConfigureAwait(false);
            latest.AddRange(data.Result);
            if(seen.Count==0||data.Result.Any(c=>seen.Contains(c.Id))||p>=data.NumPages||data.Result.Length==0) break;
        }
        if(latest.Count>0&&latest.All(c=>c.TagIds is {Length:>0} && !c.TagIds.Contains(watch.Artist.Id)))
            throw new UserError("作者目录与原标签不符，已保留上次结果。",ErrorKind.Format);
        return watch.Observe(latest,DateTimeOffset.UtcNow);
    }
    internal async Task<SeriesBook> Source(int id,CancellationToken ct)
    {
        if(id<=0)throw new UserError("请先选择作品。");
        var book=await Read<Book>($"galleries/{id}",ct).ConfigureAwait(false);
        return SeriesBook.From(book.Validate(id));
    }
    internal async Task<SeriesReport> Find(SeriesBook source,SeriesRules rules,
        IReadOnlyDictionary<int,LabelData> known,bool deep,CancellationToken ct)
    {
        // Use a local copy of newly resolved IDs so background inspection
        // doesn't rewrite the user's original metadata or labels.
        var additions=new Dictionary<int,LabelData>();
        foreach(var tag in source.Labels.Where(t=>t.Id>0))additions.TryAdd(tag.Id,new(tag.Type,tag.Name));
        bool partial=false,stop=false;
        bool OptionalFailure(UserError e)
        {
            if(e.Kind is ErrorKind.Limited or ErrorKind.Network)stop=true;
            partial=true;return true;
        }
        SeriesBook Enrich(SeriesBook b)
        {
            var extra=SeriesBook.From(b.Info,known).Labels.Concat(SeriesBook.From(b.Info,additions).Labels);
            return b with { Labels=b.Labels.Concat(extra).OrderByDescending(t=>t.Id>0).DistinctBy(t=>(t.Type,t.Name)).ToArray() };
        }
        async Task Resolve(IEnumerable<CoreCard> cards,int batches)
        {
            var ids=cards.SelectMany(c=>c.TagIds??[]).Where(i=>i>0&&!known.ContainsKey(i)&&!additions.ContainsKey(i))
                .Distinct().Take(batches*100+1).ToArray();
            if(ids.Length>batches*100)partial=true;
            foreach(var chunk in ids.Take(batches*100).Chunk(100))
            {
                var tags=await Read<Tag[]>("tags/ids?ids="+string.Join(',',chunk),ct).ConfigureAwait(false);
                var expected=chunk.ToHashSet();
                foreach(var t in tags)
                    if(t!=null&&expected.Contains(t.Id)&&!string.IsNullOrWhiteSpace(t.Name)&&SeriesBook.Useful(t.Type))
                        additions[t.Id]=new(t.Type,t.Name);
                foreach(var key in chunk)additions.TryAdd(key,new("",""));
            }
        }
        source=Enrich(source);
        if(!source.Labels.Any(t=>t.Type=="artist")&&source.Info.TagIds is {Length:>0})
        {
            await Resolve([source.Info],1).ConfigureAwait(false);
            source=Enrich(source);
        }
        var start=new SeriesTitle(source,rules);
        if(!start.Searchable)throw new UserError("作品缺少可识别的系列名，请先查看详情。");
        var pool=new Dictionary<int,CoreCard>();
        void Add(IEnumerable<CoreCard> cards)
        {
            foreach(var card in cards.Where(c=>c.Id!=source.Id&&!c.Blacklisted)) pool.TryAdd(card.Id,card);
        }
        // Search only public title variants. Local naming corrections and paths
        // may affect ranking but must never leave the device.
        var published=rules.Edits.ContainsKey(source.Id) ? new SeriesTitle(source, rules with {Edits=[]}) : start;
        static string Query(string heading)=>Regex.Replace(heading,@"[\s:""(){}\[\]\-+*!^~|\\]+"," ").Trim();
        var terms=published.Headings.Select(Query).Where(s=>s.Length is >=2 and <=240).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if(terms.Count==0)throw new UserError("没有合适的系列关键词。");
        // Spend the second query on the other script, not just punctuation or
        // another romanization. Reserve capacity for normal interactive search.
        if(terms.Count>2)
        {
            var alt=terms.FindIndex(1,s=>QueueTitle.HasNativeText(s)!=QueueTitle.HasNativeText(terms[0]));
            if(alt>1)(terms[1],terms[alt])=(terms[alt],terms[1]);
        }
        var publicRules=rules with{Edits=[],Aliases=[]};
        var publicSeed=new SeriesTitle(source,publicRules);
        SeriesTitle Public(CoreCard c)=>new(Enrich(new(c,[])),publicRules);
        int attempted=0,successful=0;
        int limit=deep?4:2;
        var follow=new Queue<(string word,int page)>();
        async Task Search(string word,int p)
        {
            if(stop||attempted>=limit)return;
            // A failed optional page has already used a public request.
            attempted++;
            try
            {
                var data=await GetList(new(Area.Search,word,Page:p),ct).ConfigureAwait(false);
                successful++;
                Add(data.Result);
                if(data.NumPages>p&&data.Result.Length>0)follow.Enqueue((word,p+1));
            }
            catch(UserError e)when(successful>0&&OptionalFailure(e)){ }
        }
        for(int i=0;i<Math.Min(terms.Count,2)&&!stop;i++)
        {
            if(!deep&&i>0&&pool.Values.Any(c=>publicSeed.Compare(Public(c)) is Relation.Episode or Relation.Extra))break;
            await Search(terms[i],1).ConfigureAwait(false);
        }
        if(deep&&!stop)
        {
            async Task Supplement(Route route)
            {
                try{Add((await GetList(route,ct).ConfigureAwait(false)).Result);}
                catch(UserError e)when(OptionalFailure(e)){ }
            }
            if(source.Labels.FirstOrDefault(t=>t.Type=="artist"&&t.Id>0) is {} artist)
                await Supplement(new(Area.Tag,Id:artist.Id)).ConfigureAwait(false);
            if(!stop)await Supplement(new(Area.Related,Id:source.Id)).ConfigureAwait(false);
            // Only one extra public alias, witnessed on a verified bilingual
            // record. Never generate search terms from a local naming edit.
            if(terms.Count==1&&!stop)
            {
                var bridgeName=pool.Values.Select(Public).Where(t=>t.Bridge&&publicSeed.Verified(t)&&
                    publicSeed.Compare(t) is Relation.Episode or Relation.Edition)
                    .SelectMany(t=>t.Headings).Where(h=>!publicSeed.Keys.Contains(SeriesTitle.Name(h)))
                    .Select(Query).Where(h=>h.Length is >=2 and <=180)
                    .GroupBy(h=>h,StringComparer.OrdinalIgnoreCase).OrderByDescending(g=>g.Count()).FirstOrDefault()?.Key;
                if(bridgeName!=null)await Search(bridgeName,1).ConfigureAwait(false);
            }
            while(!stop&&attempted<limit&&follow.TryDequeue(out var next))
                await Search(next.word,next.page).ConfigureAwait(false);
        }
        else if(!deep&&!stop&&successful==1&&terms.Count==1&&follow.TryPeek(out var second)&&
            !pool.Values.Any(c=>publicSeed.Compare(Public(c)) is Relation.Episode or Relation.Extra))
        {
            follow.Dequeue();
            await Search(second.word,second.page).ConfigureAwait(false);
        }
        if(follow.Count!=0)partial=true;
        ct.ThrowIfCancellationRequested();
        // Filter by title before resolving unfamiliar IDs. One verified
        // bilingual release can connect two catalogs without recursive search.
        var scanned=pool.Values.Select(c=>new SeriesTitle(Enrich(new(c,[])),rules)).ToArray();
        var bridgeKeys=scanned.Where(t=>t.Bridge&&start.Verified(t)&&start.Compare(t) is Relation.Edition or Relation.Episode)
            .SelectMany(t=>t.Keys).ToHashSet();
        var plausible=scanned.Where(t=>t.Keys.Overlaps(start.Keys)||t.Keys.Overlaps(bridgeKeys)||
            t.Numbered&&start.Numbered&&start.CloseName(t)).OrderByDescending(t=>t.ArtistIds.Overlaps(start.ArtistIds))
            .ThenByDescending(t=>t.Keys.Overlaps(start.Keys)).ThenByDescending(t=>t.Numbered).ToArray();
        if(!stop)
        {
            try{await Resolve(plausible.Take(144).Select(t=>t.Book.Info),deep?3:2).ConfigureAwait(false);}
            catch(UserError e)when(OptionalFailure(e)){ }
        }
        var final=plausible.Select(t=>new SeriesTitle(Enrich(t.Book),rules)).ToArray();
        var bridges=final.Where(t=>t.Bridge&&start.Verified(t)&&start.Compare(t) is Relation.Episode or Relation.Edition).ToArray();
        List<(SeriesBook book,int rank)> matches=[];
        foreach(var other in final)
        {
            ct.ThrowIfCancellationRequested();
            bool linked=!start.Keys.Overlaps(other.Keys)&&start.Verified(other)&&bridges.Any(b=>b.SameFamily(other));
            var relation=start.Compare(other,linked);
            if(relation==null)continue;
            int rank=bridges.Contains(other)?0:relation switch
            {
                Relation.Episode or Relation.Extra=>1,Relation.Edition=>2,Relation.Collection=>3,_=>4
            };
            matches.Add((other.Book,rank));
        }
        if(matches.Count>120)partial=true;
        return new(source,matches.OrderBy(m=>m.rank).Take(120).Select(m=>m.book).ToArray(),DateTimeOffset.UtcNow,partial,deep);
    }
}
