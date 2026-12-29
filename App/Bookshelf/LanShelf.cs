using NativeShelf.Mobile;

namespace NativeShelf.Bookshelf;

internal partial class Shelf
{
    // Already dispatched onto the desktop UI thread by MobileAction.
    internal object SyncShelf(ShelfEdit[] edits)
    {
        if (shutting || replacingAccount || AwaitingAccount || EditingFavorites || Syncing)
            throw new UserError("书架正在更新，请稍后重试。");
        var changes = new List<object>();
        var dirty = false;
        var visits = db.Visits.ToDictionary(v=>v.Id);
        foreach (var edit in edits) {
            if (!db.Items.TryGetValue(edit.Id,out var item)) continue;
            var id = edit.Id;
            var before = edit.Base;
            var next = edit.Value ?? before!;
            visits.TryGetValue(id,out var visit);
            bool same = item.Pages == edit.Total && !db.ReaderState.Opened.ContainsKey(id)
                && edit.Edition == ShelfFiles.SiteEdition(item.Cover,item.Pages);
            int page = visit?.Total==item.Pages ? visit.Page : 0;
            int high = page>0 ? Math.Max(page,visit!.Furthest) : 0;
            bool conflict = false;
            if (same && next.Page>0 && (next.Page!=before?.Page || next.Furthest!=before?.Furthest)) {
                int far = RustCore.Progress(page,Math.Max(high,next.Furthest),before?.Page??0,next.Page,item.Pages);
                conflict = far==0 || (before!=null && page!=next.Page && high!=before.Furthest);
                if (!conflict && (page!=next.Page || high!=far)) {
                    RecordVisit(id,next.Page,item.Pages,item.Title,"");
                    int index=db.Visits.FindIndex(v=>v.Id==id);
                    db.Visits[index]=db.Visits[index] with { Furthest=far };
                    page=next.Page;
                    high=far;
                    dirty=true;
                }
            }
            // Local collection only. Never trigger remote site writes.
            bool favorite=db.Favorites.Contains(id), later=db.ReaderState.Later.ContainsKey(id);
            if (next.Favorite!=favorite && (before?.Favorite==favorite || before==null && next.Favorite)) {
                favorite=next.Favorite;
                if (favorite) db.Favorites.Insert(0,id); else db.Favorites.Remove(id);
                dirty=true;
            }
            if (next.Later!=later && (before?.Later==later || before==null && next.Later)) {
                later=next.Later;
                if (later) db.ReaderState.Later[id]=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                else db.ReaderState.Later.Remove(id);
                dirty=true;
            }
            var state = new ShelfPoint(same?page:next.Page,same?high:next.Furthest,favorite,later);
            if (state!=before || state!=next || conflict) changes.Add(new {id,value=state,conflict,same});
        }
        if (dirty) { SaveChanges(); Nav(); host?.ShelfChanged(); }
        return new {version=1,changes};
    }
}
