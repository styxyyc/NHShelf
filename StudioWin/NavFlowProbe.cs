using Microsoft.UI.Xaml;
namespace Shelf;
public sealed partial class Main
{
    char navVariant;
    readonly System.Diagnostics.Stopwatch navClock=new();
    void TraceNav(string source,string target,int direction,string phase){
        if(navVariant!=0)File.AppendAllText(Path.Combine(output,"timing.txt"),
            $"{navVariant} {navClock.ElapsedMilliseconds}ms {source} -> {target} {direction} {phase}\n");
    }
    async Task CheckNavFlow(Action<bool,string> check,Func<Func<bool>,Task> wait){
        File.WriteAllText(Path.Combine(output,"timing.txt"),"");
        navVariant='B';navClock.Start();
        // Keep page one stable until its snapshot is captured. The delayed
        // cancellation fixture is exercised separately by CheckExplore.
        desktopPrefs=desktopPrefs with{AutoPage=false};
        ExploreService.Started.TrySetResult();
        await Browse(new(),"发现",replace:true);
        await wait(()=>feed!=null && results.Count==24 && Still.Source==null && Book.Opened>0);
        var firstPage=Snapshot();
        var journal=new NavigationJournal();
        journal.Push(firstPage with{Offset=123});
        desktopPrefs=desktopPrefs with{AutoPage=true};
        Prefetch(true);
        await Append();
        await wait(()=>feed.Route.Page==2 && results.Count==48 && appending==null);
        await wait(()=>coverWindow.Matches(results));
        check(coverWindow.Reverse,"append retargets prefetch without losing reverse direction");
        journal.Remember(Snapshot(),membershipRevision);
        check(journal.TryPeek(out var restored) && restored.Feed==feed && restored.Offset==123 &&
            restored.Feed.Items==firstPage.Feed.Items,"shared list advances cursor without moving earlier anchor");
        journal.Clear();
        await Shot("start",220);
        bool Released()=>Still.Source==null && PreviousList.Visibility==Visibility.Collapsed;
        var discovery=feed;
        int depth=trail.Count;
        foreach(char variant in "ABC"){
            navVariant=variant;
            navClock.Restart();
            await Film(variant+"-down",()=>SelectPage("探索"),410);
            check(page=="探索" && Offered!=null && Released(),variant+" explore settled");
            await wait(()=>CentralImage?.Source!=null);
            navClock.Restart();
            await Film(variant+"-up",Back,410);
            check(page=="发现" && Released() && Books.ItemsSource!=null,variant+" discovery restored");
            check(feed==discovery && trail.Count==depth && query==Search.Text,$"{variant} restores exact feed and stack depth feed={feed==discovery} items={feed?.Items==discovery.Items} route={discovery.Route.Page}->{feed?.Route.Page} depth={depth}->{trail.Count} query=[{query}] search=[{Search.Text}]");
        }
        navVariant='B';
        SelectPage("历史");
        await wait(()=>page=="历史" && Released());
        SelectPage("书库");
        while(page!="书库" && navClock.ElapsedMilliseconds<4000)await Task.Delay(5);
        check(page=="书库" && Still.Source!=null,"interrupt during handoff");
        SelectPage("历史");
        await wait(()=>page=="历史" && Released());
        check(page=="历史" && Released(),"last selection wins");
        foreach(var target in new[]{"书库","历史","发现"}){
            Back();
            await wait(()=>page==target && Released());
            check(query==Search.Text && trail.Count==depth+(target=="书库"?2:target=="历史"?1:0),"interrupt back to "+target);
        }
        var deck=trail.Recall("探索",membershipRevision).Feed;
        priorExplore=deck;
        reviewExplore=true;
        var state=Snapshot();
        priorExplore=null;
        reviewExplore=false;
        check(state.Prior==null && !state.Reviewing,"discovery snapshot excludes unrelated explore history");
        var favorites=new Feed(new(NativeShelf.Core.Area.Favorites),[new Book{Favorite=true},new Book()],[],1);
        var saved=state with{Page="收藏",Feed=favorites};
        journal.Remember(saved,1);
        check(journal.Recall("收藏",1)==saved && journal.Recall("收藏",2)==null && journal.SavedPages==0,"changed membership evicts stale sidebar state");
        journal.Remember(saved,2);
        journal.Push(saved);
        journal.Push(saved with{Detail=new Book()});
        journal.RemoveUnfavorited();
        check(journal.Count==1 && journal.SavedPages==0 && journal.TryPeek(out var top) &&
            top.Feed.Items is [{Favorite:true}],"back skips pending detail and retains only confirmed favorites");
        for(int i=0;i<50;i++)journal.Push(state with{Offset=i});
        bool ordered=journal.Count==48;
        for(int i=49;i>=2 && ordered;i--){
            ordered=journal.TryPeek(out var item) && item.Offset==i;
            journal.Pop();
        }
        check(ordered && journal.Count==0,"back retains latest 48 in order");
    }
}
