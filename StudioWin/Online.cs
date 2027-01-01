using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Api=NativeShelf.Core;

namespace Shelf;

public sealed partial class Main
{
#if SHELF_CHECKS
    static bool CheckProfile=>Environment.GetCommandLineArgs().Contains("--profile-check");
    readonly string checkRoot=Path.Combine(Path.GetTempPath(),"NHShelf-check-"+Guid.NewGuid().ToString("N"));
    string DataRoot=>ProbeMode?checkRoot:DevelopmentRoot;
    readonly Api.Transport http=new(HoverCheck?new HoverService():ExploreProbe?new ExploreService():MergeProbe?new SyntheticDownloads():ProbeMode?new TestService():null);
#else
    string DataRoot=>DevelopmentRoot;
    readonly Api.Transport http=new();
#endif
#if ISOLATED_PREVIEW
    static string DevelopmentRoot=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"NHShelf.Preview.Polish");
#else
    static string DevelopmentRoot=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"NHShelf.WinUI");
#endif
    async void Loaded(object sender,RoutedEventArgs e){
        if(App.StartupCheck){
            // Load the production shell without entering the user's profile or starting any network activity.
            try{
                page="设置";
                ShowList();
                await Task.Yield();
                var pixels=System.Runtime.InteropServices.NativeLibrary.Load(Path.Combine(AppContext.BaseDirectory,"nhshelf_pixels.dll"));
                System.Runtime.InteropServices.NativeLibrary.Free(pixels);
                Environment.ExitCode=RustCore.Available && host==null && Brand.Source!=null && PreferencesPane.Children.Count>0?0:2;
            }catch{Environment.ExitCode=3;}
            Application.Current.Exit();
            return;
        }
#if SHELF_CHECKS
        if(Environment.GetCommandLineArgs().Contains("--editions-check")){await CheckEditions();return;}
        if(Environment.GetCommandLineArgs().Contains("--device-check")){await CheckDevices();return;}
        if(HoverCheck){await CheckHover();return;}
        if(ExploreProbe){await CheckExplore();return;}
        if(MergeProbe){await CheckMerge();return;}
        if(DownloadProbe){downloads=ConnectDownloads();await CheckDownloadControls();return;}
        if(CheckProfile){await VerifyProfiles();return;}
#endif
        await StartSession(Environment.GetCommandLineArgs());
    }
    OnlineCatalog online;
    IDownloadSubmission downloads;
    sealed record Feed(Api.Route Route,List<Book> Items,List<Book> Hot,int Last,Book Seed=null,ExploreDeck Deck=null,Dictionary<int,int> Places=null,int Received=0);
    Feed feed;
    CancellationTokenSource request=new();
    Feed appending;
    CancellationToken BeginRequest()
    {
        NextNavigation();
        Loading.Visibility=Visibility.Visible;
        return request.Token;
    }
    Action retryRequest;
    void RetryRequest(object sender,RoutedEventArgs e)=>retryRequest?.Invoke();
    void Failed(Exception e,CancellationToken token,Action retry)
    {
        if(token.IsCancellationRequested)return;
        SyncNav();
        retryRequest=retry;
        Failure.Message=Api.UserError.Explain(e);
        Failure.IsOpen=true;
        if(results.Count==0 && feed==null && page=="发现")Empty.Text="无法加载发现内容";
        if(e is Api.UserError{Kind:Api.ErrorKind.Auth})Error(e);
    }
    async Task<Feed> FetchFeed(Api.Route route,bool refresh,CancellationToken token)
    {
        if(route.Area==Api.Area.Favorites)return await Favorites(route,token);
        var reply=(await online.ApiClient.List(route,refresh,token)).Value;
        token.ThrowIfCancellationRequested();
        var places=route is {Area:Api.Area.Search,Query:"pages:>0"}?new Dictionary<int,int>():null;
        if(places!=null)for(int i=0;i<reply.Result.Length;i++)places.TryAdd(reply.Result[i].Id,i+1);
        return new(route,reply.Result.Where(c=>!c.Blacklisted).Select(online.Map).DistinctBy(b=>b.Id).ToList(),[],reply.NumPages,Places:places,Received:reply.Result.Length);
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
    async Task Browse(Api.Route route,string target,string term="",bool replace=false,Book seed=null,ExploreMode mode=ExploreMode.Daily)
    {
        if(target=="搜索结果" && !replace && route.Sort=="date")
            route=route with{Sort=Api.Route.Orders[Math.Clamp(desktopPrefs.SearchOrder,0,4)]};
        var token=BeginRequest();
        try{
            if(feed==null)_=online.Hosts(token);
            var hot=target=="探索" || target=="发现" && desktopPrefs.ShowHot?PopularItems(replace,token):null;
            var next=await FetchFeed(route,replace,token);
            if(target is "发现" or "排行榜" or "搜索结果")
                foreach(var book in next.Items.Take(4))_=Prime(book,token);
            if(hot!=null)next.Hot.AddRange(await hot);
            if(target=="探索"){
                next=await BuildExplore(next,seed,seed==null?mode:ExploreMode.Similar,token);
            }
            token.ThrowIfCancellationRequested();
            SwitchList(()=>{
                if(!replace){RememberPage();trail.Push(Snapshot());}
                PrepareList();
                if(next.Deck!=null){priorExplore=savedExplore;reviewExplore=false;}
                feed=next;
                page=target;
                Search.Text=query=term;
                ShowList();
                if(returning)Frame(()=>Frame(()=>RevealList(direction:1)));
                if(target!="探索")_=EnrichList(next.Items.Concat(next.Hot).ToList(),token);
            },target=="搜索结果"?14:0,target=="搜索结果"?0:12);
        }catch(Exception e){Failed(e,token,()=>_=Browse(route,target,term,replace,seed,mode));}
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
        if((Loading.Visibility==Visibility.Visible) || syncFavorites!=null || appending!=null || feed==null || !(feed.Route.CanAppend || feed.Route.Area==Api.Area.Favorites) || feed.Route.Page>=feed.Last || page=="探索")return;
        var owner=feed;
        var token=request.Token;
        appending=owner;
        More.IsEnabled=false;
        try{
            var next=await FetchFeed(owner.Route with{Page=owner.Route.Page+1},false,token);
            if(owner!=feed || token.IsCancellationRequested)return;
            var added=next.Items.Except(owner.Items).ToList();
            if(page=="排行榜" && owner.Places!=null && next.Places!=null){
                foreach(var pair in next.Places)owner.Places.TryAdd(pair.Key,owner.Received+pair.Value);
                SetPlaces(added,owner.Places);
            }
            owner.Items.AddRange(added);
            feed=owner with{Route=next.Route,Last=next.Last,Received=owner.Received+next.Received};
            if(page=="收藏" && query=="" && feed.Route.Page==feed.Last)Reconcile(feed.Items);
            var offset=Scroll.VerticalOffset;
            var updated=ResultsFor(page,query);
            // Append in place so the repeater keeps its anchor and mounted covers.
            bool incremental=false;
            if(StreamPage && Books.ItemsSource is System.Collections.ObjectModel.ObservableCollection<Book> rows &&
               updated.Count>=rows.Count && rows.SequenceEqual(updated.Take(rows.Count))){
                incremental=true;
                if(updated.Count>rows.Count){
                    results=updated;
                    for(int i=rows.Count;i<updated.Count;i++)rows.Add(updated[i]);
                }
            }else{
                results=updated;
                Books.ItemsSource=results;
            }
            Heading.Text=page=="发现"?page:page is "收藏" or "排行榜"?$"{page} · {results.Count}":$"“{query}” · {results.Count}";
            UpdateMore();
            ChooseBooks.IsEnabled=results.Count>0;
            Empty.Visibility=results.Count>0?Visibility.Collapsed:Visibility.Visible;
            var appended=feed;
            Frame(()=>{
                if(token.IsCancellationRequested || !ReferenceEquals(feed,appended) || current!=null)return;
                if(!incremental)Scroll.ChangeView(null,offset,null,true);
                if(!incremental || !plan.reverse)Prefetch(false);
                PlanImages();
            });
            _=EnrichList(added,token);
        }catch(Exception ex){Failed(ex,token,()=>_=Append());}
        finally{if(ReferenceEquals(appending,owner) && !token.IsCancellationRequested){appending=null;More.IsEnabled=true;}}
    }
    async Task OpenOnline(int id,Grid origin=null,bool keyboard=false)
    {
        var ct=BeginRequest();
        try{
            var preview=origin?.DataContext as Book;
            bool staged=preview!=null && preview.Id==id && preview.Data==null && (current==null || Inside(origin,Related));
            if(staged){
                Lift(origin);
                ShowDetail(preview,true,origin,keyboard,null,[]);
            }
            if(id==0)id=await online.ApiClient.Random(ct);
            var book=await online.Detail(id,ct);
            ct.ThrowIfCancellationRequested();
            if(account!=null && !editingFavorites && book.Data.IsFavorited is bool saved)SetFavorite(book,saved,true);
            Loading.Visibility=Visibility.Collapsed;
            if(staged && current==book){
                var related=(book.Data.Related??[]).Where(c=>!c.Blacklisted && c.Id!=book.Id).DistinctBy(c=>c.Id).Select(online.Map).Take(Math.Max(6,columns)).ToList();
                ShowDetail(book,false,origin,keyboard,null,related);
            }else Open(book,true,origin,keyboard);
        }catch(Exception e){
            if(ct.IsCancellationRequested)return;
            EndFlight();
            if(current is {Data:null} && trail.TryPeek(out var prior))CommitBack(prior);
            Failed(e,ct,()=>_=OpenOnline(id,origin,keyboard));
        }
        finally{if(!ct.IsCancellationRequested)Loading.Visibility=Visibility.Collapsed;}
    }
    void Explore(Book seed)
    {
        _=Browse(new(Api.Area.Related,Id:seed.Id),"探索",seed:seed);
    }
    void SearchTag(Api.Tag label,string text)
    {
        if(label!=null)_=Browse(new(Api.Area.Tag,Id:label.Id),"搜索结果",label.Name);
        else Move("搜索结果",text);
    }
}
