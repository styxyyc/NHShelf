namespace NativeShelf.Core;

// Resolve only labels referenced by visible listing cards. The catalog already
// splits requests at 100 IDs and caches them separately from account data.
internal sealed record OnlineLabels(int Id,string[] Authors,string[] Tags,string Language,bool Complete)
{
    internal static async Task<OnlineLabels[]> Resolve(Catalog api,IEnumerable<Card> input,
        Func<int,Tag[]> local,CancellationToken ct)
    {
        var cards=input.DistinctBy(c=>c.Id).ToArray();
        var known=cards.ToDictionary(c=>c.Id,c=>local(c.Id));
        var byId=known.Values.SelectMany(x=>x).Where(t=>t.Id>0).DistinctBy(t=>t.Id).ToDictionary(t=>t.Id);
        var missing=cards.SelectMany(c=>c.TagIds??[]).Distinct().Where(i=>i>0&&!byId.ContainsKey(i)).ToArray();
        if(missing.Length>0)
        {
            using var scope=NetworkScope.Enter(Feature.Metadata,Urgency.Interactive);
            foreach(var label in await api.Tags(missing,ct).ConfigureAwait(false))byId[label.Id]=label;
        }
        ct.ThrowIfCancellationRequested();
        return cards.Select(card=>
        {
            var ids=card.TagIds??[];
            var tags=known[card.Id].Concat(ids.Where(byId.ContainsKey).Select(n=>byId[n])).ToArray();
            var authors=tags.Where(t=>t.Type=="artist").Select(t=>t.Name).Distinct().ToArray();
            var language=PublicationLanguage.Describe(PublicationLanguage.Names(tags));
            return new OnlineLabels(card.Id,authors,tags.Select(t=>t.Name).Distinct().ToArray(),language,
                ids.Length>0?ids.All(byId.ContainsKey):tags.Length>0);
        }).ToArray();
    }
}
