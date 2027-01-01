using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;
using Api=NativeShelf.Core;

namespace Shelf;

public sealed partial class Main
{
    bool reviewExplore;
    Feed savedExplore,priorExplore;
    Book Offered=>Offer.DataContext as Book;

    async Task<Feed> BuildExplore(Feed source,Book seed,ExploreMode mode,CancellationToken token)
    {
        var pool=source.Items.Concat(source.Hot).Concat(feed?.Deck==null?feed?.Items??[]:[])
            .DistinctBy(b=>b.Id).Take(120).ToList();
        for(int i=0;i<source.Hot.Count;i++)source.Hot[i].Rank=i+1;
        var deck=new ExploreDeck(mode,source.Route.Area==Api.Area.Related?0:source.Route.Page,source.Route.Area==Api.Area.Related?int.MaxValue:source.Last);
        if(feed?.Deck?.Mode==mode && feed.Seed==seed)
            pool=pool.ExceptBy(feed.Items.Select(b=>b.Id),b=>b.Id).ToList();
        await online.Enrich(pool,token);
        token.ThrowIfCancellationRequested();
        var ranked=await RankExplore(pool,seed,deck,token);
        return source with{Items=ranked,Seed=seed,Deck=deck};
    }

    Task<List<Book>> RankExplore(List<Book> pool,Book seed,ExploreDeck deck,CancellationToken token)
    {
        return online.Rank(pool.Where(b=>!b.Favorite && b.Id!=seed?.Id),seed,history,votes.Values,(int)deck.Mode,token);
    }

    void ResumeExplore()
    {
        NextNavigation();
        SwitchList(()=>{
            trail.Push(Snapshot());
            PrepareList();
            feed=savedExplore;
            page="探索";
            Search.Text=query="";
            ShowList();
            if(returning)Frame(()=>Frame(()=>RevealList(direction:1)));
        },0,12);
    }

    void DailyExplore(object sender,RoutedEventArgs e)=>_=Browse(new(),"探索",replace:true);
    void FavoriteExplore(object sender,RoutedEventArgs e)
    {
        if(!all.Any(b=>b.Favorite && b.LocalPath==null)){Tip("请先在收藏页加载收藏作品");return;}
        _=Browse(new(),"探索",replace:true,mode:ExploreMode.Favorites);
    }
    void SimilarExplore(object sender,RoutedEventArgs e)
    {
        var seed=Offered??feed.Seed??history.FirstOrDefault(b=>b.LocalPath==null);
        if(seed==null){Tip("请在作品详情中选择「以此探索」");return;}
        Explore(seed);
    }
    void RenewExplore(object sender,RoutedEventArgs e)
    {
        var route=new Api.Route(Page:feed.Deck.More?feed.Deck.Page+1:1);
        _=Browse(route,"探索",replace:true,seed:feed.Seed,mode:feed.Deck.Mode);
    }
    void SwapExplore(object sender,RoutedEventArgs e)
    {
        if(priorExplore==null)return;
        NextNavigation();
        reviewExplore=!reviewExplore;
        (feed,priorExplore)=(priorExplore,feed);
        ShowList();
    }

    void SizeOfferControls(object sender,SizeChangedEventArgs e)
    {
        ExploreActions.Width=Math.Min(340,e.NewSize.Width);
        ExploreActions.ColumnSpacing=e.NewSize.Width<292?6:12;
    }

    void ArrangeOffer(){
        if(page!="探索")return;
        SizeFlow();
    }

    void ShowExplore()
    {
        bool active=page=="探索" && feed?.Deck!=null;
        ExplorePanel.Visibility=active?Visibility.Visible:Visibility.Collapsed;
        Books.Visibility=active?Visibility.Collapsed:Visibility.Visible;
        if(!active){Offer.DataContext=null;ClearFlow();return;}
        ArrangeOffer();
        savedExplore=feed;
        ChooseBooks.Visibility=Visibility.Collapsed;
        var deck=feed.Deck;
        deck.Locate(results);
        Heading.Text="探索";
        ExploreSource.Content=deck.Mode switch{
            ExploreMode.Favorites=>"根据收藏",
            ExploreMode.Similar=>$"相似作品 · #{feed.Seed.Id}",
            _=>"今日推荐"};
        PreviousQueue.IsEnabled=priorExplore!=null;
        PreviousQueue.Text=reviewExplore?"返回当前批":"回看上一批";
        ShowOffer(deck);
    }

    void ShowOffer(ExploreDeck deck)
    {
        bool visible=results.Count>0 && !deck.Finished;
        Offer.Visibility=visible?Visibility.Visible:Visibility.Collapsed;
        OfferText.Visibility=OfferRead.Visibility=OfferHeart.Visibility=visible?Visibility.Visible:Visibility.Collapsed;
        OfferRead.IsEnabled=OfferHeart.IsEnabled=OfferDetailsItem.IsEnabled=SeedItem.IsEnabled=MoreOffer.IsEnabled=LessOffer.IsEnabled=visible;
        if(!visible){
            UndoOffer.IsEnabled=false;
            OfferPosition.Text=OfferInfo.Text=OfferTags.Text="";
        }
        Offer.DataContext=visible?results[deck.Position]:null;
        BackOffer.IsEnabled=results.Count>0 && (deck.Position>0 || deck.Finished);
        ForwardOffer.IsEnabled=!deck.Finished && (visible || deck.More);
        var next=deck.Finished?"已完成":!visible?"继续加载":deck.Position+1==results.Count && !deck.More?"完成探索":"下一本 (→)";
        ToolTipService.SetToolTip(ForwardOffer,next);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(ForwardOffer,next);
        Empty.Visibility=visible?Visibility.Collapsed:Visibility.Visible;
        Empty.Text=deck.Finished?"本轮探索完成，可回看上一本或换一批。":"本批没有符合条件的作品，可更换语言或换一批。";
        BindFlow();
        if(Offered is not Book book)return;
        OfferPosition.Text=$"第 {deck.Position+1} 本  /  {results.Count}    ·    #{book.Id}";
        OfferInfo.Text=$"{book.Author}   ·   {book.PagesText}   ·   {book.Lang}";
        OfferTags.Text=string.Join("  ·  ",book.Tags.Take(12));
        UndoOffer.IsEnabled=votes.ContainsKey(book.Id);
        PlanImages();
        if(deck.More && results.Count-deck.Position<=3 && !reviewExplore)
            _=WarmExplore(feed,request.Token);
    }

    // Reuse the pending page without mutating the visible queue until the user moves.
    (Feed Owner,int Page,CancellationToken Token,Task<(List<Book> Books,int Last)> Pending) pendingExplore;
    Task<(List<Book> Books,int Last)> ExplorePage(Feed owner,CancellationToken token)
    {
        int pageNumber=owner.Deck.Page+1;
        if(pendingExplore.Owner==owner && pendingExplore.Page==pageNumber && pendingExplore.Token==token &&
            !pendingExplore.Pending.IsFaulted && !pendingExplore.Pending.IsCanceled)return pendingExplore.Pending;
        async Task<(List<Book>,int)> Fetch()
        {
            var next=await FetchFeed(new(Page:pageNumber),false,token);
            token.ThrowIfCancellationRequested();
            var pool=next.Items.ExceptBy(owner.Items.Select(b=>b.Id),b=>b.Id).ToList();
            await online.Enrich(pool,token);
            token.ThrowIfCancellationRequested();
            return (pool,next.Last);
        }
        pendingExplore=(owner,pageNumber,token,Fetch());
        return pendingExplore.Pending;
    }
    async Task WarmExplore(Feed owner,CancellationToken token)
    {
        try{await ExplorePage(owner,token);}
        catch(Exception){ /* A manual advance retries and reports the error. */ }
    }

    void ExploreKey(object sender,KeyRoutedEventArgs e)
    {
        if(page!="探索" || current!=null || readingView!=null || dialogOpen || e.Handled ||
            e.OriginalSource is TextBox or ComboBox || Down(VirtualKey.Menu) || Down(VirtualKey.Control))return;
        if(e.Key is not (VirtualKey.Left or VirtualKey.Right))return;
        e.Handled=true;
        _=MoveOffer(e.Key==VirtualKey.Left?-1:1);
    }
    void PrevOffer(object sender,RoutedEventArgs e)=>_=MoveOffer(-1);
    void NextOffer(object sender,RoutedEventArgs e)=>_=MoveOffer(1);
    async Task MoveOffer(int delta)
    {
        if(Loading.Visibility==Visibility.Visible || current!=null || feed?.Deck==null)return;
        Failure.IsOpen=false;
        var owner=feed;
        var deck=owner.Deck;
        if(delta>0 && deck.More && deck.Position+1>=results.Count){
            var token=request.Token;
            Loading.Visibility=Visibility.Visible;
            try{
                var (extra,last)=await ExplorePage(owner,token);
                if(token.IsCancellationRequested || owner!=feed)return;
                var ranked=await RankExplore(extra,owner.Seed,deck,token);
                if(owner!=feed)return;
                owner.Items.AddRange(ranked);
                deck.Appended(last);
                int before=results.Count;
                results=ResultsFor(page,query);
                if(before==0 || before==results.Count && deck.More){
                    ShowExplore();
                    if(before==results.Count)Tip("本批没有新作品，请继续加载");
                    return;
                }
            }catch(Exception ex){Failed(ex,token,()=>_=MoveOffer(delta));return;}
            finally{if(!token.IsCancellationRequested)Loading.Visibility=Visibility.Collapsed;}
        }
        deck.Step(results,delta);
        ShowOffer(deck);
        if(Scroll.VerticalOffset>0)Scroll.ChangeView(null,0,null,true);
    }

    void OfferDetail(object sender,RoutedEventArgs e){if(Offered is Book b){SnapFlow();Open(b,origin:Offer);}}
    void SeedOffer(object sender,RoutedEventArgs e){if(Offered is Book b)Explore(b);}
    void OfferVote(object sender,RoutedEventArgs e)
    {
        if(Offered is not Book book)return;
        int value=int.Parse((string)((FrameworkElement)sender).Tag);
        Vote(book,value);
        ShowExplore();
        if(value!=0)_=MoveOffer(1);
    }
    async void ReadOffer(object sender,RoutedEventArgs e)
    {
        if(Offered is not Book book)return;
        var token=BeginRequest();
        try{
            if(book.Data==null)book=await online.Detail(book.Id,token);
            token.ThrowIfCancellationRequested();
            AttachReader(new WebPages(book.Data,online),book.Edition,book.LastPage>0?book.LastPage:null,book);
        }catch(Exception ex){Failed(ex,token,()=>ReadOffer(sender,e));}
        finally{if(!token.IsCancellationRequested)Loading.Visibility=Visibility.Collapsed;}
    }
}
