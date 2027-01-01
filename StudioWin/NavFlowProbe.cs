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
        await Browse(new(),"发现",replace:true);
        await Task.Delay(650);
        TraceNav(page,page,Book.Opened,"opened still="+(Still.Source!=null));
        await wait(()=>results.Count==24 && Still.Source==null && Book.Opened>0);
        await Shot("start",220);
        bool Released()=>Still.Source==null && PreviousList.Visibility==Visibility.Collapsed;
        foreach(char variant in "ABC"){
            navVariant=variant;
            navClock.Restart();
            await Film(variant+"-down",()=>SelectPage("探索"),410);
            check(page=="探索" && Offered!=null && Released(),variant+" explore settled");
            await wait(()=>CentralImage?.Source!=null);
            navClock.Restart();
            await Film(variant+"-up",Back,410);
            check(page=="发现" && Released() && Books.ItemsSource!=null,variant+" discovery restored");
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
    }
}
