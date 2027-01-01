using Microsoft.UI.Xaml;
namespace Shelf;

public sealed partial class Main
{
    // Keep data and anchors, never UI trees or bitmaps. Cover lifetime stays with the LRU.
    sealed class NavigationJournal
    {
        readonly Dictionary<string,(State State,int Membership)> pages=[];
        readonly List<State> back=[];
        public int Count=>back.Count;
        public int SavedPages=>pages.Count;
        public void Clear(){pages.Clear();back.Clear();}
        public void Remember(State state,int membership)=>pages[state.Page]=(state,membership);
        public State Recall(string name,int membership){
            if(!pages.TryGetValue(name,out var slot))return null;
            return name=="收藏" && slot.Membership!=membership?null:slot.State;
        }
        public void Push(State value){
            if(value.Detail is {Data:null})return;
            if(back.Count==48)back.RemoveAt(0);
            back.Add(value);
        }
        public bool TryPeek(out State state){
            state=back.LastOrDefault();
            return state!=null;
        }
        public void Pop()=>back.RemoveAt(back.Count-1);
        public void RemoveUnfavorited(){
            foreach(var state in back)
                if(state.Feed?.Route.Area==NativeShelf.Core.Area.Favorites)state.Feed.Items.RemoveAll(b=>!b.Favorite);
        }
    }
    readonly NavigationJournal trail=new();
    void RememberPage(){
        if(current!=null || page is not ("发现" or "探索" or "书库" or "收藏" or "历史" or "下载" or "设置"))return;
        if(feed==null && page is "发现" or "探索" or "收藏")return;
        trail.Remember(Snapshot(),membershipRevision);
    }
    bool ResumePage(string name){
        if(name=="收藏" && (account==null || editingFavorites))return false;
        var state=trail.Recall(name,membershipRevision);
        if(state==null)return false;
        NextNavigation();
        SwitchList(()=>{
            trail.Push(Snapshot());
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
