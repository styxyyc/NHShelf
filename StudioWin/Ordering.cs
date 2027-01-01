using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Api=NativeShelf.Core;
namespace Shelf;

public sealed partial class Main
{
    bool StreamPage=>page is "发现" or "搜索结果" or "排行榜";
    static readonly string[] searchOrders=["最新","每日热度","每周热度","每月热度","总热度"];
    static readonly string[] localOrders=["最新加入","热度","名称","作者"];
    static readonly string[] periods=["日榜","周榜","月榜","总榜"];
    List<Book> chartBooks=[];
    static List<Book> Ordered(List<Book> items,int order)=>order switch{
        1=>items.OrderByDescending(b=>b.Likes).ToList(),
        2=>items.OrderBy(b=>b.Title,StringComparer.CurrentCultureIgnoreCase).ToList(),
        3=>items.OrderBy(b=>b.Author is "未知作者" or "本地漫画" or null)
            .ThenBy(b=>b.Author,StringComparer.CurrentCultureIgnoreCase).ThenBy(b=>b.Title,StringComparer.CurrentCultureIgnoreCase).ToList(),
        _=>items
    };
    static void SetPlaces(IEnumerable<Book> items,Dictionary<int,int> ranks){
        foreach(var b in items){
            b.ChartNumber=ranks?.GetValueOrDefault(b.Id)??0;
            b.Update(nameof(Book.ChartNumber));
            b.Update(nameof(Book.ChartVisibility));
        }
    }
    async Task EnrichList(List<Book> items,CancellationToken token){
        await online.Enrich(items,token);
        if(!token.IsCancellationRequested && current==null && page=="收藏" && desktopPrefs.SavedOrder==3){
            var sorted=ResultsFor(page,query);
            if(!sorted.SequenceEqual(results)){
                results=sorted;
                Books.ItemsSource=results;
                PlanImages();
            }
        }
    }
    void OpenChart()=>_=Browse(new(Api.Area.Search,"pages:>0",Sort:Api.Route.Orders[1+Math.Clamp(desktopPrefs.ChartPeriod,0,3)]),"排行榜");
    string[] Choices=>page switch{"书库" or "收藏"=>localOrders,"排行榜"=>periods,"搜索结果"=>searchOrders,_=>[]};
    int OrderIndex=>page switch{
        "书库"=>desktopPrefs.LibraryOrder,"收藏"=>desktopPrefs.SavedOrder,
        _=>Array.IndexOf(Api.Route.Orders,feed?.Route.Sort)-(page=="排行榜"?1:0)
    };
    void UpdateOrder(){
        SetPlaces(chartBooks,null);
        chartBooks=page=="排行榜"?feed.Items:[];
        SetPlaces(chartBooks,feed?.Places);
        var choices=Choices;
        SortButton.Visibility=choices.Length>0?Visibility.Visible:Visibility.Collapsed;
        if(choices.Length==0)return;
        SortLabel.Text=choices[Math.Clamp(OrderIndex,0,choices.Length-1)];
        ToolTipService.SetToolTip(SortButton,"排序 · "+SortLabel.Text);
    }
    void ChooseOrder(object sender,RoutedEventArgs e){
        var menu=new MenuFlyout();
        foreach(var (name,i) in Choices.Select((name,i)=>(name,i))){
            var item=new ToggleMenuFlyoutItem{Text=name,IsChecked=i==OrderIndex};
            item.Click+=(_,_)=>ApplyOrder(i);
            menu.Items.Add(item);
        }
        menu.ShowAt(SortButton);
    }
    void ApplyOrder(int index){
        if(index==OrderIndex || current!=null)return;
        if(page is "书库" or "收藏"){
            var old=OrderIndex;
            SavePreference(page=="书库"?desktopPrefs with{LibraryOrder=index}:desktopPrefs with{SavedOrder=index});
            if(page=="收藏" && (old==1 || index==1) && feed!=null && (feed.Last>1 || feed.Route.Sort=="popular")){
                _=Browse(feed.Route with{Page=1,Sort=index==1?"popular":"favorited"},page,query,true);
                return;
            }
            ShowList();
            if(page=="收藏" && index>=2 && feed?.Last>feed?.Route.Page)Tip("按已加载收藏排序，可同步全部收藏");
            if(page=="书库" && index==1)Tip("按已有网站收藏数排序，未知热度排在最后");
        }else if(feed!=null){
            var order=Api.Route.Orders[index+(page=="排行榜"?1:0)];
            _=Browse(feed.Route with{Page=1,Sort=order},page,query,true);
        }
    }
}
