using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Api=NativeShelf.Core;

namespace Shelf;

public sealed partial class Main
{
    void ShowAuthors()
    {
        Authors.Visibility=page=="关注作者"?Visibility.Visible:Visibility.Collapsed;
        Authors.ItemsSource=page=="关注作者"?authors.Values.OrderBy(x=>x.Name).ToList():null;
    }
    void VisitAuthor(object sender,RoutedEventArgs e)
    {
        var artist=(Api.Tag)((Button)sender).DataContext;
        SearchTag(artist,artist.Name);
    }
    void ToggleAuthor(Api.Tag artist)
    {
        if(artist.Type!="artist" || artist.Id<=0)return;
        if(authors.ContainsKey(artist.Id)){
            store.Remove(Owner,"artist",artist.Id.ToString());
            authors.Remove(artist.Id);
        }else{
            store.Put(Owner,"artist",artist.Id.ToString(),artist);
            authors.Add(artist.Id,artist);
        }
        if(current!=null){Details();Appear(Follow,.52f,110);}
        else if(page=="关注作者")ShowList(Scroll.VerticalOffset);
    }
    void Unfollow(object sender,RoutedEventArgs args)=>ToggleAuthor((Api.Tag)((Button)sender).DataContext);
    void Subscribe(object sender,RoutedEventArgs args)
    {
        var artists=current.Labels.Where(t=>t.Type=="artist").ToList();
        if(artists.Count==1){ToggleAuthor(artists[0]);return;}
        var menu=new MenuFlyout();
        foreach(var artist in artists){
            var item=new MenuFlyoutItem{Text=(authors.ContainsKey(artist.Id)?"取消关注 · ":"关注 · ")+artist.Name};
            item.Click+=(_,_)=>ToggleAuthor(artist);
            menu.Items.Add(item);
        }
        menu.ShowAt(Follow);
    }
    void Vote(Book book,int value)
    {
        if(store==null)return;
        if(value==0){
            votes.Remove(book.Id);
            store.Remove(Owner,"vote",book.Id.ToString());
        }else{
            var mark=SavedBook.From(book,value);
            store.Put(Owner,"vote",book.Id.ToString(),mark);
            votes[book.Id]=mark;
        }
        Tip(value switch{1=>"将推荐更多同类作品",-1=>"已减少此类推荐",_=>"已撤销推荐反馈"});
    }
    void Rate(object sender,RoutedEventArgs args)=>Vote(current,int.Parse((string)((MenuFlyoutItem)sender).Tag));
    void AddFeedback(MenuFlyout menu,Book book)
    {
        foreach(var (value,label) in new[]{(1,"更多类似作品"),(-1,"不感兴趣"),(0,"撤销推荐反馈")}){
            if(value==0 && !votes.ContainsKey(book.Id))continue;
            var item=new MenuFlyoutItem{Text=label};
            item.Click+=(_,_)=>Vote(book,value);
            menu.Items.Add(item);
        }
    }
}
