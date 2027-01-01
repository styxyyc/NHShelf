using System.IO.Compression;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;
using Api=NativeShelf.Core;
using Windows.System;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
namespace Shelf.Reading{
    internal sealed partial class ReaderView{
        internal Action<int,SoftwareBitmap> OnBitmapAttached;
        internal bool Detached=>disposed && ProgressChanged==null && ReturnRequested==null && Closed==null;
        internal string SavedPath=>file;
        internal void RestoreDefaults()=>((IInvokeProvider)new ButtonAutomationPeer(restore).GetPattern(PatternInterface.Invoke)).Invoke();
        internal double Offset=>view.VerticalOffset;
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
    sealed class DelayedImages(byte[] data):HttpMessageHandler{
        internal int Requests;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token){
            Interlocked.Increment(ref Requests);
            await Task.Delay(180,token);
            return new(System.Net.HttpStatusCode.OK){Content=new ByteArrayContent(data)};
        }
    }
    async Task CheckOnlineTurns(Action<bool,string> check,Func<Func<bool>,Task> until){
        const int w=2800,h=3800;
        using var stream=new InMemoryRandomAccessStream();
        var encoder=await BitmapEncoder.CreateAsync(BitmapEncoder.JpegEncoderId,stream);
        encoder.SetPixelData(BitmapPixelFormat.Bgra8,BitmapAlphaMode.Ignore,w,h,96,96,new byte[w*h*4]);
        await encoder.FlushAsync();
        stream.Seek(0);
        using var bytes=new MemoryStream();
        await stream.AsStreamForRead().CopyToAsync(bytes);
        var handler=new DelayedImages(bytes.ToArray());
        using var transport=new Api.Transport(handler);
        var catalog=new OnlineCatalog(transport,[]);
        var pages=Enumerable.Range(1,24).Select(i=>new Api.PageImage(i,$"galleries/905/{i}.jpg",w,h,"")).ToArray();
        var data=new Api.Book(905,new("Synthetic","",""),new(pages[0].Path),new(pages[0].Path),[],24,0,pages);
        var owner=catalog.Map(data.Summary);
        AttachReader(new WebPages(data,catalog),owner.Edition,1,owner);
        var r=readingView;
        SoftwareBitmap preloaded=null;
        r.OnBitmapAttached=(p,bitmap)=>{if(p==2)preloaded=bitmap;};
        await until(()=>r.ReadyPage(1) && r.Settled);
        using(var buffer=preloaded.LockBuffer(BitmapBufferAccessMode.Read))
            check(buffer.GetPlaneDescription(0).Width==w,"prefetched bitmap readable after asynchronous handoff");
        r.OnBitmapAttached=null;preloaded=null;
        int hits=0;
        foreach(int p in new[]{2,3,4,5,6,7,6,5,4}){
            bool hit=r.ReadyPage(p);
            if(hit)hits++;
            var clock=System.Diagnostics.Stopwatch.StartNew();
            r.Turn(Math.Sign(p-r.Current));
            await until(()=>r.Current==p);
            double elapsed=clock.Elapsed.TotalMilliseconds;
            await until(()=>r.Settled);
            check(r.ReadyPage(p) && r.CacheCount<=2,$"turn {p} ready={hit} ms={elapsed:F1} requests={handler.Requests} {r.Stats}");
        }
        check(hits>=8,$"prefetched turns {hits}/9");
        r.Jump(18);
        await Task.Delay(30);
        r.Jump(12);
        await until(()=>r.Current==12);
        r.Jump(16);
        CloseReader();
        check(r.Detached,"closed reader releases session subscriptions");
        await Task.Delay(400);
        check(readingView==null && owner.LastPage==12,"late callback cannot change closed reader progress");
    }
    async Task CheckInput(Action<bool,string> check,Func<Func<bool>,Task> until){
        var path=Path.Combine(checkRoot,"连续测试.cbz");
        using(var zip=ZipFile.Open(path,ZipArchiveMode.Create))
            for(int i=1;i<=96;i++)zip.CreateEntryFromFile(Path.Combine(AppContext.BaseDirectory,"Native.png"),$"{i:D3}.png");
        await OpenArchive(path);
        await Task.Delay(440);
        var r=readingView;
        await r.Show(12);
        check(r.Saved.FollowAccount,"new book inherits");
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
        // Exercise a high-rate wheel stream, independent of the display cadence.
        var clock=System.Diagnostics.Stopwatch.StartNew();
        var offsets=new List<(double Time,double Y)>();
        void Sample(object sender,object args)=>offsets.Add((clock.Elapsed.TotalMilliseconds,r.Offset-start));
        Microsoft.UI.Xaml.Media.CompositionTarget.Rendering+=Sample;
        int before=r.Reads;
        double released;
        try{
            for(int i=0;i<24;i++){
                r.ScrollWheel(-15);
                interaction.Pulse();
                await Task.Delay(8);
            }
            released=r.Offset-start;
            await until(()=>r.Settled);
            await Task.Delay(40);
        }finally{Microsoft.UI.Xaml.Media.CompositionTarget.Rendering-=Sample;}
        File.WriteAllLines(Path.Combine(output,"strip-samples.txt"),offsets.Select(o=>$"{o.Time:F2} {o.Y:F2}"));
        check(Math.Abs(r.Offset-start-432)<2 && offsets.Any(o=>o.Y>0) && offsets.Zip(offsets.Skip(1),(a,b)=>b.Y>=a.Y-.5).All(x=>x),
            $"fine wheel distance {r.Offset-start:F1}, at release {released:F1}, first {offsets.First(o=>o.Y>0).Time:F1}ms, reads {r.Reads-before}");
        await r.Show(18);
        await Task.Delay(100);
        start=r.Offset;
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
        r.Command(VirtualKey.R);
        r.Command(VirtualKey.Add);
        await until(()=>r.Settled);
        var saved=r.Saved;
        check(!saved.FollowAccount && saved.RTL && saved.Zoom==1.25,"keyboard direction and zoom override");
        var retired=readerSession;
        CloseReader();
        desktopPrefs=desktopPrefs with{Reader=new(Mode:2,Wide:true,Ahead:1)};
        async Task Reopen(){
            await OpenArchive(path);
            r=readingView;
            await until(()=>r.ReadyPage(32) && r.Settled);
        }
        await Reopen();
        retired.Dispose();
        check(retired.View==null && readingView==r && !r.Detached,"retired session cannot close reopened reader");
        check(r.Saved==saved,"book preferences survive changed account defaults");
        r.ToggleSettings();
        await Shot("reader-independent",320);
        r.RestoreDefaults();
        await until(()=>r.Saved.FollowAccount && r.Settled);
        check(r.Current==32 && r.Saved.Furthest==saved.Furthest && r.Saved.Mode==2 && !r.Saved.RTL && r.Saved.Wide && r.Saved.Ahead==1 && r.Saved.Zoom==1,"reset preserves progress and applies all options");
        await Shot("reader-inherited",350);
        CloseReader();
        desktopPrefs=desktopPrefs with{Reader=new(RTL:true,Ahead:3)};
        await Reopen();
        check(r.Saved.FollowAccount && r.Saved.Mode==0 && r.Saved.RTL && r.Saved.Ahead==3 && r.Current==32,"follows subsequent account changes");
        r.Command(VirtualKey.Left);
        await until(()=>r.Current==33 && r.Settled);
        check(r.Saved.FollowAccount,"RTL turn does not detach");
        var file=r.SavedPath;
        CloseReader();
        File.WriteAllText(file,"""{"Page":32,"Furthest":40,"Mode":1,"RTL":false,"Wide":true,"Ahead":0}""");
        await Reopen();
        check(r.Saved==new Reading.Position(32,40,1,false,true,0),"legacy settings and furthest preserved");
        r.Dispose();
        check(readingView==null && r.Detached,"direct window teardown detaches session");
    }
}
}
