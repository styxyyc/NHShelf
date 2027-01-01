using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Api=NativeShelf.Core;

namespace Shelf;

public sealed partial class Main
{
    int membershipRevision;
    CancellationTokenSource syncFavorites,batchEdits;
    async Task WaitBudget(string path,int reserve,CancellationToken ct)
    {
        var wait=http.Rates.Availability(path,reserve);
        if(wait<=TimeSpan.Zero)return;
        Tip($"网站请求限速，约 {Math.Ceiling(wait.TotalSeconds)} 秒后继续。");
        await Task.Delay(wait+TimeSpan.FromMilliseconds(100),ct);
    }
    async void SyncCollection(object sender,RoutedEventArgs e)
    {
        if(syncFavorites!=null){syncFavorites.Cancel();return;}
        if(editingFavorites || account==null)return;
        using var source=CancellationTokenSource.CreateLinkedTokenSource(request.Token,session.Token);
        syncFavorites=source;
        try{
            var ct=source.Token;
            var collected=new List<Book>();
            int pages=1;
            for(int i=1;i<=pages;i++){
                SyncSaved.Content=$"停止同步 · 第 {i} 页";
                await WaitBudget("favorites",1,ct);
                var part=await Favorites(new(Api.Area.Favorites,Page:i),ct);
                if(i>1 && pages!=part.Last)throw new Api.UserError("收藏页数发生变化，请重新同步。");
                pages=part.Last;
                collected.AddRange(part.Items);
            }
            ct.ThrowIfCancellationRequested();
            if(collected.DistinctBy(b=>b.Id).Count()!=collected.Count)throw new Api.UserError("收藏列表有变动，请重新同步。");
            Reconcile(collected);
            feed=new(new(Api.Area.Favorites),collected,[],1);
            Search.Text=query="";
            ShowList();
            Tip($"已同步 {collected.Count} 本网站收藏");
            await EnrichList(collected,ct);
            ct.ThrowIfCancellationRequested();
            PersistLabels(collected);
        }catch(Exception ex){if(!source.IsCancellationRequested)Error(ex);}
        finally{syncFavorites=null;SyncSaved.Content="同步全部收藏";}
    }
    void PersistLabels(IEnumerable<Book> books)
    {
        foreach(var b in books.Where(b=>b.Favorite && b.Labels.Length>0))
            store.Put(Owner,"favorite",b.Id.ToString(),SavedBook.From(b));
    }
    void SetFavorite(Book b,bool value,bool confirmed=false)
    {
        b.Favorite=value;
        if(value && !all.Contains(b))all.Add(b);
        if(confirmed)b.WebConfirmed=true;
        if(current==b)HeartState();
        b.Update(nameof(Book.Glyph));
        b.Update(nameof(Book.Ink));
        b.Update(nameof(Book.Hint));
        b.Update(nameof(Book.Saved));
        foreach(var repeater in new[]{Books,Hot,Related}){
            if(Tile(repeater,b) is Grid tile)Reveal(tile,tile.Tag is true || HasFocus(tile));
        }
        if(!confirmed || account==null)return;
        if(value)store.Put(Owner,"favorite",b.Id.ToString(),SavedBook.From(b));
        else store.Remove(Owner,"favorite",b.Id.ToString());
    }
    async Task<Feed> Favorites(Api.Route route,CancellationToken ct)
    {
        var revision=membershipRevision;
        var data=await online.ApiClient.FavoritePage(route.Page,route.Query,route.Sort=="popular"?"popular":"favorited",ct);
        ct.ThrowIfCancellationRequested();
        if(revision!=membershipRevision || editingFavorites)throw new Api.UserError("收藏已变动，请刷新列表。");
        var listing=data.Deserialize<Api.Listing>(Api.Codec.Json).Validate();
        var books=listing.Result.Select(online.Map).ToList();
        foreach(var b in books)SetFavorite(b,true,true);
        if(route.Page==1 && listing.NumPages<=1 && route.Query=="")Reconcile(books);
        return new(route,books,[],listing.NumPages);
    }
    void Reconcile(List<Book> books)
    {
        var ids=books.Select(b=>b.Id).ToHashSet();
        foreach(var old in all.Where(b=>b.Favorite && !ids.Contains(b.Id)))SetFavorite(old,false,true);
    }
    async Task LoadMembership(CancellationToken ct)
    {
        try{
            var first=await Favorites(new(Api.Area.Favorites),ct);
            await online.Enrich(first.Items,ct);
            if(!ct.IsCancellationRequested)PersistLabels(first.Items);
        }catch(Exception ex){if(!ct.IsCancellationRequested)Error(ex);}
    }
    async void Love(object sender,RoutedEventArgs e)
    {
        var button=(Button)sender;
        await ToggleFavorite((Book)button.DataContext,button.Content as FontIcon);
    }
    async Task ToggleFavorite(Book b,FontIcon heart=null)
    {
        if(account==null){await Accounts();return;}
        if(heart!=null)Appear(heart,.32f,100);
        await ChangeFavorites([b],!b.Favorite);
    }
    async void BatchFavorite(object sender,RoutedEventArgs e)
    {
        if(account==null){await Accounts();return;}
        await ChangeFavorites(selection.Where(b=>b.LocalPath==null).ToArray(),ReferenceEquals(sender,SaveBatch));
    }
    async Task ChangeFavorites(Book[] books,bool desired)
    {
        if(editingFavorites || account==null || books.Length==0)return;
        syncFavorites?.Cancel();
        editingFavorites=true;HeartState();
        membershipRevision++;
        int accepted=0;
        using var batch=CancellationTokenSource.CreateLinkedTokenSource(session.Token);
        if(books.Length>1)batchEdits=batch;
        var token=batch.Token;
        try{
            foreach(var b in books){
                token.ThrowIfCancellationRequested();
                if(books.Length>1)await WaitBudget($"galleries/{b.Id}/favorite",1,token);
                bool before=b.Favorite;
                SetFavorite(b,desired);
                Api.Favorite result;
                try{
                    // Cancel between items; let an already submitted write receive its confirmation.
                    result=await online.ApiClient.Favorite(b.Id,desired,session.Token);
                }catch{
                    SetFavorite(b,before);
                    throw;
                }
                if(result.NumFavorites is int count){
                    b.Likes=count;b.Update(nameof(Book.Popularity));
                    if(current==b)Details();
                }
                SetFavorite(b,result.Favorited,true);
                accepted++;
                if(selection.Contains(b))Mark(b,false);
                if(selecting)UpdateSelection();
            }
        }catch(Exception ex){
            if(!token.IsCancellationRequested){
                if(books.Length>1)Tip($"已确认 {accepted}/{books.Length} · "+Api.UserError.Explain(ex));
                else Error(ex);
            }
        }finally{
            membershipRevision++;
            editingFavorites=false;HeartState();
            batchEdits=null;
            if(selecting && selection.Count==0)Clear();
            if(!desired && accepted>0){
                trail.RemoveUnfavorited();
                if(page=="收藏" && feed!=null){
                    feed.Items.RemoveAll(b=>!b.Favorite);
                    if(current==null){
                        var pending=selection.ToArray();
                        ShowList(Scroll.VerticalOffset);
                        foreach(var book in pending)Mark(book,true);
                        if(pending.Length>0)UpdateSelection();
                    }
                }
            }
        }
    }
}
