using System.IO.Compression;
using Microsoft.UI.Xaml.Controls;
namespace Shelf.Reading{
    internal sealed partial class ReaderView{
        internal double Offset=>view.VerticalOffset;
        internal double Height=>view.ActualHeight;
        internal bool Settled=>!moving && pending.Count==0;
        internal bool ReadyPage(int p)=>cache.GetValueOrDefault(p)?.IsCompletedSuccessfully==true;
        internal int CacheCount=>cache.Count;
        internal double PageRatio=> (view.VerticalOffset+view.ActualHeight/2-Canvas.GetTop(visible[Current]))/visible[Current].Height;
        internal bool Filled=>visible.Any(kv=>Canvas.GetTop(kv.Value)<=Offset+2 && Canvas.GetTop(kv.Value)+kv.Value.Height+4>=Offset);
        internal int Pending=>pending.Count;
    }
}
namespace Shelf{
public sealed partial class Main{
    async Task CheckInput(Action<bool,string> check,Func<Func<bool>,Task> until){
        var path=Path.Combine(checkRoot,"连续测试.cbz");
        using(var zip=ZipFile.Open(path,ZipArchiveMode.Create))
            for(int i=1;i<=96;i++)zip.CreateEntryFromFile(Path.Combine(AppContext.BaseDirectory,"Native.png"),$"{i:D3}.png");
        await OpenArchive(path);
        await Task.Delay(440);
        var r=readingView;
        await r.Show(12);
        check(r.ReadyPage(14)&&r.ReadyPage(11),"forward preload and reversal buffer");
        int reads=r.Reads;
        r.ScrollWheel(-30);r.ScrollWheel(-30);r.ScrollWheel(-30);
        check(r.Current==12,"small wheel deltas accumulate");
        r.ScrollWheel(-30);
        check(r.Current==13 && r.Reads<=reads+1,"cached turn without decode wait");
        r.ScrollWheel(120);
        await until(()=>r.Settled);
        check(r.Current==12 && r.ReadyPage(10) && r.ReadyPage(13),"reverse preload");
        for(int i=0;i<18;i++)r.ScrollWheel(-120);
        for(int i=0;i<12;i++)r.ScrollWheel(120);
        await until(()=>r.Current==18 && r.Settled);
        check(r.CacheCount<=4,"rapid reversal ends at page 18, cache "+r.CacheCount);
        r.Mode(2);
        await until(()=>r.Saved.Mode==2 && r.Offset>1000 && r.Settled);
        var start=r.Offset;
        for(int i=0;i<4;i++)r.ScrollWheel(-120);
        await Task.Delay(35);
        var early=r.Offset;
        await until(()=>r.Settled);
        await Task.Delay(45);
        check(early>start && Math.Abs(r.Offset-start-576)<2,$"coalesced strip distance {r.Offset-start:F1}, early {early-start:F1}");
        r.ScrollWheel(-120);
        await Task.Delay(35);
        var reverse=r.Offset;
        r.ScrollWheel(120);
        await until(()=>r.Settled);
        check(r.Offset<reverse,"reversal drops forward residual");
        for(int i=0;i<14;i++){r.ScrollWheel(-120);await Task.Delay(16);}
        await until(()=>r.Settled);
        await Task.Delay(150);
        check(r.Current>18 && r.Filled && r.CacheCount<=6,"continuous crosses pages "+r.Stats);
        await Shot("continuous",240);
        await r.Show(30);
        await Task.Delay(120);
        double anchor=r.PageRatio;
        r.ScrollWheel(120,true);
        await Task.Delay(200);
        check(Math.Abs(anchor-r.PageRatio)<.01,$"zoom anchor {anchor:F3} to {r.PageRatio:F3}");
        r.Zoom(0);
        r.Mode(1);
        await Task.Delay(160);
        r.Turn(1);
        await until(()=>r.Current==32 && r.Settled);
        check(r.ReadyPage(33),"dual-page turn");
        CloseReader();
    }
}
}
