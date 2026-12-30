using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Api=NativeShelf.Core;

namespace Shelf;

public sealed partial class Main
{
    static bool CheckImages=>Environment.GetCommandLineArgs().Contains("--images-check");
    static bool CheckProfile=>Environment.GetCommandLineArgs().Contains("--profile-check");
    static bool CheckOnline=>Environment.GetCommandLineArgs().Contains("--online-check");
    static bool Demo=>!DownloadProbe && !MergeProbe && !CheckImages && !CheckOnline && !CheckProfile && (ProbeMode || Environment.GetCommandLineArgs().Contains("--demo"));
    readonly string checkRoot=Path.Combine(Path.GetTempPath(),"NHShelf-check-"+Guid.NewGuid().ToString("N"));
    string DataRoot=>MergeProbe || DownloadProbe || CheckProfile || CheckImages?checkRoot:ProbeMode?output:Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"NHShelf.WinUI");
    readonly Api.Transport http=new(MergeProbe?new SyntheticDownloads():CheckProfile?new TestService():null);
    OnlineCatalog online;
    IDownloadSubmission downloads;
    sealed record Feed(Api.Route Route,List<Book> Items,List<Book> Hot,int Last,Book Seed=null);
    Feed feed;
    CancellationTokenSource request=new();
    bool appending;
    CancellationToken BeginRequest()
    {
        NextNavigation();
        Loading.Visibility=Visibility.Visible;
        return request.Token;
    }
    void Failed(Exception e,CancellationToken token)
    {
        if(token.IsCancellationRequested)return;
        SyncNav();
        if(results.Count==0)Empty.Text=Api.UserError.Explain(e)+"  ·  请刷新重试";
        Error(e);
    }
    async Task<Feed> FetchFeed(Api.Route route,bool refresh,CancellationToken token)
    {
        if(route.Area==Api.Area.Favorites)return await Favorites(route,token);
        var reply=(await online.ApiClient.List(route,refresh,token)).Value;
        token.ThrowIfCancellationRequested();
        return new(route,reply.Result.Where(c=>!c.Blacklisted).Select(online.Map).DistinctBy(b=>b.Id).ToList(),[],reply.NumPages);
    }
    // Start the first row as soon as its metadata arrives, without waiting for the other feed.
    async Task Prime(Book book,CancellationToken ct)
    {
        try{
            using var priority=Api.NetworkScope.Enter(Api.Feature.Pictures,Api.Urgency.Interactive);
            await online.Media(book.FileName,true,ct);
        }catch(Exception e) when(e is OperationCanceledException or Api.UserError or IOException){}
    }
    async Task<List<Book>> PopularItems(bool refresh,CancellationToken token)
    {
        try{
            var popular=(await FetchFeed(new(Api.Area.Hot),refresh,token)).Items;
            if(page=="发现" && feed==null)
                foreach(var book in popular.Take(2))_=Prime(book,token);
            return popular;
        }
        catch(Api.UserError ex){if(!token.IsCancellationRequested)Tip(ex.Message);return [];}
    }
    async Task Browse(Api.Route route,string target,string term="",bool replace=false,Book seed=null)
    {
        var token=BeginRequest();
        try{
            if(feed==null)_=online.Hosts(token);
            var hot=target is "发现" or "探索"?PopularItems(replace,token):null;
            var next=await FetchFeed(route,replace,token);
            if(target=="发现" && feed==null)
                foreach(var book in next.Items.Take(2))_=Prime(book,token);
            if(hot!=null)next.Hot.AddRange(await hot);
            if(target=="探索"){
                var pool=next.Items.Concat(next.Hot).Concat(feed?.Items??[]).DistinctBy(b=>b.Id).Take(120).ToList();
                await online.Enrich(pool,token);
                next=next with{Items=online.Rank(pool,seed,history,votes.Values),Seed=seed};
            }
            token.ThrowIfCancellationRequested();
            SwitchList(()=>{
                if(!replace)trail.Push(Snapshot());
                PrepareList();
                feed=next;
                page=target;
                Search.Text=query=term;
                ShowList();
                if(returning)Frame(()=>Frame(()=>RevealList(direction:1)));
                if(target!="探索")_=online.Enrich(next.Items.Concat(next.Hot).ToList(),token);
            },target=="搜索结果"?14:0,target=="搜索结果"?0:12);
        }catch(Exception e){Failed(e,token);}
        finally{if(!token.IsCancellationRequested)Loading.Visibility=Visibility.Collapsed;}
    }
    async void LoadMore(object sender,RoutedEventArgs e)=>await Append();
    void UpdateMore()
    {
        More.Visibility=feed!=null && (feed.Route.CanAppend || feed.Route.Area==Api.Area.Favorites) && feed.Route.Page<feed.Last && page!="探索"?
            Visibility.Visible:Visibility.Collapsed;
    }
    async Task Append()
    {
        if(syncFavorites!=null || appending || feed==null || !(feed.Route.CanAppend || feed.Route.Area==Api.Area.Favorites) || feed.Route.Page>=feed.Last || page=="探索")return;
        var owner=feed;
        var token=request.Token;
        appending=true;
        More.IsEnabled=false;
        try{
            var next=await FetchFeed(owner.Route with{Page=owner.Route.Page+1},false,token);
            if(owner!=feed || token.IsCancellationRequested)return;
            var added=next.Items.Except(owner.Items).ToList();
            owner.Items.AddRange(added);
            feed=owner with{Route=next.Route,Last=next.Last};
            if(page=="收藏" && query=="" && feed.Route.Page==feed.Last)Reconcile(feed.Items);
            var offset=Scroll.VerticalOffset;
            results=ResultsFor(page,query);
            Books.ItemsSource=results;
            Heading.Text=page=="发现"?page:page=="收藏"?$"收藏 · {results.Count}":$"“{query}” · {results.Count}";
            UpdateMore();
            ChooseBooks.IsEnabled=results.Count>0;
            Empty.Visibility=results.Count>0?Visibility.Collapsed:Visibility.Visible;
            Frame(()=>{Scroll.ChangeView(null,offset,null,true);PlanImages();});
            _=online.Enrich(added,token);
        }catch(Exception ex){Failed(ex,token);}
        finally{appending=false;More.IsEnabled=true;}
    }
    async Task OpenOnline(int id,Grid origin=null,bool keyboard=false)
    {
        var ct=BeginRequest();
        try{
            if(id==0)id=await online.ApiClient.Random(ct);
            var book=await online.Detail(id,ct);
            ct.ThrowIfCancellationRequested();
            if(account!=null && !editingFavorites && book.Data.IsFavorited is bool saved)SetFavorite(book,saved,true);
            Open(book,true,origin,keyboard);
        }catch(Exception e){Failed(e,ct);}
        finally{if(!ct.IsCancellationRequested)Loading.Visibility=Visibility.Collapsed;}
    }
    void Explore(Book seed)
    {
        if(!Demo){_=Browse(new(Api.Area.Related,Id:seed.Id),"探索",seed:seed);return;}
        var list=online.Rank(all,seed);
        CommitMove("探索","",list);
    }
    void SearchTag(Api.Tag label,string text)
    {
        if(label!=null)_=Browse(new(Api.Area.Tag,Id:label.Id),"搜索结果",label.Name);
        else Move("搜索结果",text);
    }
}
