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
        public void Remember(State state,int membership){
            pages[state.Page]=(state,membership);
            // Append extends Items in place but replaces the feed's page cursor.
            // Keep each visit's own anchor, query and position.
            if(state.Feed is not {Deck:null} latest || latest.Route.Page<=1)return;
            for(int i=0;i<back.Count;i++){
                var previous=back[i].Feed;
                if(previous?.Items==latest.Items && previous.Route.Page<latest.Route.Page)
                    back[i]=back[i] with{Feed=latest};
            }
        }
        public State Recall(string name,int membership){
            if(!pages.TryGetValue(name,out var slot))return null;
            if(name!="收藏" || slot.Membership==membership)return slot.State;
            pages.Remove(name);
            return null;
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
            pages.Remove("收藏");
            // Multiple detail entries can share a single paged favorites list.
            foreach(var items in back.Where(s=>s.Feed?.Route.Area==NativeShelf.Core.Area.Favorites)
                .Select(s=>s.Feed.Items).Distinct())
                items.RemoveAll(b=>!b.Favorite);
        }
    }
    readonly NavigationJournal trail=new();
    void RememberPage(){
        if(current!=null || page is not ("发现" or "探索" or "书库" or "收藏" or "历史" or "下载" or "设置"))return;
        if(feed==null && page is "发现" or "探索" or "收藏")return;
        trail.Remember(Snapshot(),membershipRevision);
    }
    void ApplyPageState(State state){
        feed=state.Feed;
        page=state.Page;
        Search.Text=query=state.Query;
        changing=true;
        try{Language.SelectedIndex=state.Filter;}
        finally{changing=false;}
        if(feed?.Deck!=null){
            savedExplore=feed;
            priorExplore=state.Prior;
            reviewExplore=state.Reviewing;
        }
    }
    bool ResumePage(string name){
        if(name=="收藏" && (account==null || editingFavorites))return false;
        if(trail.Recall(name,membershipRevision)==null)return false;
        NextNavigation();
        SwitchList(()=>{
            // A favorite edit can finish while the outgoing surface is captured.
            var state=trail.Recall(name,membershipRevision);
            if(state==null){Move(name);return;}
            trail.Push(Snapshot());
            PrepareList();
            ApplyPageState(state);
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
