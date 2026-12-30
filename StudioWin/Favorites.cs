using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Api=NativeShelf.Core;

namespace Shelf;

public sealed partial class Main
{
    int membershipRevision;
    void SetFavorite(Book b,bool value,bool confirmed=false)
    {
        b.Favorite=value;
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
        var data=await online.ApiClient.FavoritePage(route.Page,route.Query,"favorited",ct);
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
        }catch(Exception ex){if(!ct.IsCancellationRequested)Error(ex);}
    }
    async void Love(object sender,RoutedEventArgs e)
    {
        var button=(Button)sender;
        var b=(Book)button.DataContext;
        if(account==null){await Accounts();return;}
        if(button.Content is FontIcon heart)Appear(heart,.32f,100);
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
        editingFavorites=true;
        membershipRevision++;
        int accepted=0;
        var token=session.Token;
        try{
            foreach(var b in books){
                bool before=b.Favorite;
                SetFavorite(b,desired);
                Api.Favorite result;
                try{
                    result=await online.ApiClient.Favorite(b.Id,desired,token);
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
            editingFavorites=false;
            if(selecting && selection.Count==0)Clear();
            if(!desired && accepted>0){
                foreach(var s in trail)if(s.Feed?.Route.Area==Api.Area.Favorites)s.Feed.Items.RemoveAll(b=>!b.Favorite);
                if(page=="收藏" && feed!=null){
                    feed.Items.RemoveAll(b=>!b.Favorite);
                    if(current==null && !selecting)ShowList(Scroll.VerticalOffset);
                }
            }
        }
    }
}
