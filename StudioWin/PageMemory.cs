using Microsoft.UI.Xaml;
namespace Shelf;

public sealed partial class Main
{
    // Keep data and anchors, never UI trees or bitmaps. Cover lifetime stays with the LRU.
    readonly Dictionary<string,(State State,int Membership)> pagesByName=[];
    void RememberPage(){
        if(current!=null || page is not ("发现" or "探索" or "书库" or "收藏" or "历史" or "下载" or "设置"))return;
        if(feed==null && page is "发现" or "探索" or "收藏")return;
        pagesByName[page]=(Snapshot(),membershipRevision);
    }
    bool ResumePage(string name){
        if(!pagesByName.TryGetValue(name,out var slot))return false;
        if(name=="收藏" && (account==null || editingFavorites || slot.Membership!=membershipRevision))return false;
        var state=slot.State;
        NextNavigation();
        SwitchList(()=>{
            PushState(Snapshot());
            PrepareList();
            feed=state.Feed;
            page=name;
            Search.Text=query=state.Query;
            changing=true;
            Language.SelectedIndex=state.Filter;
            changing=false;
            if(feed?.Deck!=null){
                savedExplore=feed;
                priorExplore=state.Prior;
                reviewExplore=state.Reviewing;
            }
            ShowList(state.Offset);
            Frame(()=>Restore(state,null));
            if(feed!=null && page!="探索")_=EnrichList(feed.Items,request.Token);
        },0,12);
        return true;
    }
    void PushState(State value){
        if(value.Detail is {Data:null})return;
        if(trail.Count>=48){
            var recent=trail.Take(47).Reverse().ToArray();
            trail.Clear();
            foreach(var item in recent)trail.Push(item);
        }
        trail.Push(value);
    }
    int busyVersion;
    async void LoadingChanged(DependencyObject sender,DependencyProperty prop){
        int version=++busyVersion;
        Loading.Opacity=0;
        Loading.IsActive=false;
        SlowRequest.Visibility=Visibility.Collapsed;
        if(Loading.Visibility!=Visibility.Visible)return;
        await Task.Delay(800);
        if(version!=busyVersion)return;
        Loading.IsActive=true;
        Loading.Opacity=1;
        await Task.Delay(1200);
        if(version==busyVersion)SlowRequest.Visibility=Visibility.Visible;
    }
}
