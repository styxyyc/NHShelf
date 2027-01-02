using System.Collections.ObjectModel;
using System.Net;
using Microsoft.UI.Xaml;
using Api=NativeShelf.Core;

namespace Shelf;

public sealed partial class Main
{
    static bool ExploreProbe=>Environment.GetCommandLineArgs().Contains("--explore-check");
    sealed class ExploreService:HttpMessageHandler
    {
        internal static readonly TaskCompletionSource Started=new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal static readonly TaskCompletionSource Canceled=new(TaskCreationOptions.RunContinuationsAsynchronously);
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req,CancellationToken ct)
        {
            var path=req.RequestUri.AbsolutePath;
            if(req.Headers.Authorization!=null)throw new InvalidOperationException("Unexpected authorization");
            static Api.Card[] Cards(int first,int count)=>Enumerable.Range(first,count)
                .Select(i=>new Api.Card(i,"Synthetic "+i,Thumbnail:$"galleries/{i}/t.png",NumPages:5,TagIds:[17249])).ToArray();
            static HttpResponseMessage Reply<T>(T value)=>new(HttpStatusCode.OK){Content=new ByteArrayContent(Api.Codec.Write(value))};
            if(path.EndsWith(".png") && int.TryParse(path.Split('/')[^2],out int artId))return new(HttpStatusCode.OK){Content=new ByteArrayContent(await SampleArt(artId))};
            if(path.EndsWith(".png"))
                return new(HttpStatusCode.OK){Content=new ByteArrayContent(await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory,"Native.png"),ct))};
            if(path.EndsWith("/search")){
                bool second=req.RequestUri.Query.Contains("page=2");
                return Reply(new Api.Listing(Cards(second?801:701,24),2,48));
            }
            if(path.EndsWith("/popular"))return Reply(Cards(501,3));
            if(path.EndsWith("/related"))return Reply(new Api.Listing(Cards(601,5)));
            if(path.EndsWith("/galleries")){
                bool second=req.RequestUri.Query.Contains("page=2&");
                if(second && Started.TrySetResult()){
                    try{await Task.Delay(10000,ct);}
                    catch(OperationCanceledException){Canceled.TrySetResult();throw;}
                }
                return Reply(new Api.Listing(Cards(second?201:101,24),2,48));
            }
            if(path.EndsWith("/tags"))return Reply(new[]{new Api.Tag(17249,"language","translated")});
            if(int.TryParse(path.Split('/').Last(),out int id)){
                if(id==704)await Task.Delay(1200,ct);
                var pages=Enumerable.Range(1,5).Select(p=>new Api.PageImage(p,$"galleries/{id}/{p}.png",128,128,"")).ToArray();
                return Reply(new Api.Book(id,new("Synthetic "+id,"","Sample"),new(pages[0].Path),new(pages[0].Path),[],5,0,pages,Related:id==701 && Environment.GetCommandLineArgs().Contains("--related-motion")?Cards(901,6):null));
            }
            return new(HttpStatusCode.NotFound);
        }
    }

    [System.Diagnostics.Tracing.EventSource(Name="Shelf-RenderProbe",Guid="84d13477-dbae-4362-a04f-96884293804b")]
    sealed class LayerEvents:System.Diagnostics.Tracing.EventSource{
        public void FrameSample(int layer,int frame,int micros)=>WriteEvent(1,layer,frame,micros);
    }
    bool layerOnly;
    async Task Layers(Action<bool,string> check,Func<Func<bool>,Task> wait){
        await Browse(new(Api.Area.Search,"sample"),"搜索结果","sample");
        await wait(()=>page=="搜索结果" && Still.Source==null && coverQueue.Running==0);
        desktopPrefs=desktopPrefs with{AutoPage=false};
        var items=Enumerable.Range(3000,144).Select(i=>online.Map(new Api.Card(i,"Synthetic "+i,Thumbnail:$"galleries/{i}/t.png",NumPages:5))).ToList();
        using var events=new LayerEvents();
        var template=Books.ItemTemplate;
        int tileHeight=(int)Math.Round(Tile(Books,results[0]).ActualSize.Y);
        var flat=(DataTemplate)Microsoft.UI.Xaml.Markup.XamlReader.Load("<DataTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'><Grid Margin='4,3,4,10' Height='"+tileHeight+"' Background='SteelBlue'/></DataTemplate>");
        var images=viewport.Images.Select(i=>i.Source).OfType<Microsoft.UI.Xaml.Media.Imaging.BitmapImage>().Distinct().ToArray();
        check(images.Length>0,$"cache sources={images.Length}");
        for(int layer=0;layer<=5;layer++){
            layerOnly=layer<4;
            Root.Visibility=layer==0?Visibility.Collapsed:Visibility.Visible;
            if(layer>0){
                if(layer==3)foreach(var b in items)cache.Store(b,images[b.Id%images.Length],320,long.MaxValue,_=>false);
                if(layer==4)cache=new();
                Books.ItemsSource=null;
                Books.ItemTemplate=layer==1?flat:template;
                ShowList(prepared:items);
                await wait(()=>Scroll.ScrollableHeight>2400 && coverQueue.Running==0);
            }
            await Task.Delay(250);
            var times=new List<double>();
            var clock=System.Diagnostics.Stopwatch.StartNew();
            var done=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            int reads=Book.Requests;
            double peak=0;
            void Tick(object sender,object args){
                times.Add(clock.Elapsed.TotalMilliseconds);
                int i=times.Count;
                events.FrameSample(layer,i,(int)(times[^1]*1000));
                if(layer>0 && i<=80)Scroll.ChangeView(null,(40-Math.Abs(40-i))*60,null,true);
                peak=Math.Max(peak,Scroll.VerticalOffset);
                if(i==90)done.TrySetResult();
            }
            Microsoft.UI.Xaml.Media.CompositionTarget.Rendering+=Tick;
            try{await done.Task.WaitAsync(TimeSpan.FromSeconds(10));}
            finally{Microsoft.UI.Xaml.Media.CompositionTarget.Rendering-=Tick;}
            var gaps=times.Zip(times.Skip(1),(a,b)=>b-a).Order().ToArray();
            int shown=viewport.Images.Count(i=>i.Source!=null && i.DataContext is Book b && items.Contains(b));
            check((layer==0 || peak>=2300) && (layer<3?shown==0:shown>0) && (layer>=4 || Book.Requests==reads),
                $"layer={layer} UTC={DateTime.UtcNow:O} peak={peak} images={shown} reads={Book.Requests-reads} p50={gaps[gaps.Length/2]:F2} p95={gaps[(int)(gaps.Length*.95)]:F2} max={gaps.Last():F2} over33={gaps.Count(t=>t>33.33)}");
            File.WriteAllLines(Path.Combine(output,$"layer-{layer}.txt"),times.Select(t=>t.ToString("F4",System.Globalization.CultureInfo.InvariantCulture)));
        }
        if(Environment.GetCommandLineArgs().Contains("--clock-check")){
            bool active=interaction.Active;
            await Task.Delay(650);
            check(active && !interaction.Active,"scroll requests precision and idle releases it");
        }
    }

    async Task ScrollCheck(Action<bool,string> check,Func<Func<bool>,Task> wait){
        await Browse(new(Api.Area.Search,"sample"),"搜索结果","sample");
        await wait(()=>page=="搜索结果" && Still.Source==null);
        desktopPrefs=desktopPrefs with{AutoPage=false};
        var items=Enumerable.Range(2000,144).Select(i=>online.Map(new Api.Card(i,"Synthetic "+i,Thumbnail:$"galleries/{i}/t.png",NumPages:5))).ToList();
        items[0].Author=string.Join("、",Enumerable.Range(1,48).Select(i=>"Artist "+i));
        ShowList(prepared:items);
        await wait(()=>Scroll.ScrollableHeight>2000 && coverQueue.Running==0);
        await Shot("mixed-authors",100);
        var firstCover=Picture(Tile(Books,items[0]));
        var secondCover=Picture(Tile(Books,items[1]));
        check(Math.Abs(Top(firstCover,Scroll)-Top(secondCover,Scroll))<1 &&
            Tile(Books,items[0]).ActualHeight<Book.CardHeight+100,"long author list preserves cover alignment and compact row");
        static int Nodes(DependencyObject node){
            int n=1;
            for(int i=0;i<Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChildrenCount(node);i++)
                n+=Nodes(Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChild(node,i));
            return n;
        }
        check(realized.Count>0,$"card tree tiles={realized.Count} nodes={realized.Keys.Sum(Nodes)} first={Nodes(Tile(Books,items[0]))} size={Tile(Books,items[0]).ActualSize}");
        for(int pass=0;pass<2;pass++){
            var clock=System.Diagnostics.Stopwatch.StartNew();
            var times=new List<double>();
            void Tick(object s,object e)=>times.Add(clock.Elapsed.TotalMilliseconds);
            Microsoft.UI.Xaml.Media.CompositionTarget.Rendering+=Tick;
            int reads=Book.Requests;
            long startBytes=GC.GetAllocatedBytesForCurrentThread();
            var elapsed=0d;
            try{
                for(int i=1;i<=80;i++){
                    var t=clock.Elapsed.TotalMilliseconds;
                    Scroll.ChangeView(null,(40-Math.Abs(40-i))*60,null,true);
                    elapsed+=clock.Elapsed.TotalMilliseconds-t;
                    await Task.Delay(22);
                }
                await Task.Delay(150);
            }finally{Microsoft.UI.Xaml.Media.CompositionTarget.Rendering-=Tick;}
            var gaps=times.Zip(times.Skip(1),(a,b)=>b-a).Order().ToArray();
            var (first,last)=viewport.Range();
            var actual=realized.Where(p=>Top(p.Key,Scroll)<Scroll.ViewportHeight && Top(p.Key,Scroll)+p.Key.ActualSize.Y>0).Select(p=>p.Value).ToArray();
            check(first==actual.Min() && last==actual.Max(),"visible range matches visual coordinates");
            check(gaps.Length>1 && Scroll.VerticalOffset<1 && Picture(Tile(Books,items[0]))?.Source!=null,
                $"scroll {pass} allocatedKiB={(GC.GetAllocatedBytesForCurrentThread()-startBytes)/1024} callbacks={times.Count} p50={gaps[gaps.Length/2]:F2} p95={gaps[(int)(gaps.Length*.95)]:F2} max={gaps.Last():F2} over33={gaps.Count(t=>t>33.33)} changeMs={elapsed:F1} decode={Book.Requests-reads} plans={plansMeasured} ranges={viewport.Ranges} transforms={viewport.Transforms}");
            plansMeasured=viewport.Ranges=viewport.Transforms=0;
        }
        for(int i=0;i<5;i++){
            interaction.Pulse();
            if(!StepList(120))throw new InvalidOperationException("wheel declined");
            await Task.Delay(60);
        }
        await wait(()=>Math.Abs(Scroll.VerticalOffset-600)<1);
        check(Math.Abs(Scroll.VerticalOffset-600)<1,"wheel accumulates five notches");
        StepList(120);
        await Task.Delay(50);
        double turn=Scroll.VerticalOffset;
        StepList(-120);
        await wait(()=>Math.Abs(Scroll.VerticalOffset-turn+120)<1);
        check(Math.Abs(Scroll.VerticalOffset-turn+120)<1,"wheel reverses without carrying the old target");
        StepList(120);
        listWheel.Stop();
        Scroll.ChangeView(null,0,null,true);
        await wait(()=>Scroll.VerticalOffset<1);
        check(StepList(120,5),"coalesced wheel stays on compositor");
        await wait(()=>!listWheel.Active);
        check(Math.Abs(Scroll.VerticalOffset-600)<1,"coalesced wheel preserves five ticks");
        Scroll.ChangeView(null,0,null,true);
        await wait(()=>Scroll.VerticalOffset<1);
        check(!StepList(Scroll.ViewportHeight) && Scroll.VerticalOffset<1,"large scroll falls through after interruption");
        var (firstVisible,lastVisible)=viewport.Range();
        var buffered=realized.Where(p=>p.Value>lastVisible && p.Value<items.Count &&
            cache.ImageFor(items[p.Value])!=null && p.Key is Microsoft.UI.Xaml.Controls.Grid g &&
            Picture(g)?.IsLoaded==true && g.DataContext==items[p.Value]).ToArray();
        check(firstVisible==0 && buffered.Length>0 && buffered.All(p=>
            Picture((Microsoft.UI.Xaml.Controls.Grid)p.Key).Source==cache.ImageFor(items[p.Value])),
            $"already bound buffered covers are filled before entering viewport n={buffered.Length}");
        var burstClock=System.Diagnostics.Stopwatch.StartNew();
        double lag=0;
        for(int i=1;i<=16;i++){
            if(!StepList(120))throw new InvalidOperationException("burst declined");
            await Task.Delay(15);
            lag=Math.Max(lag,i*120-Scroll.VerticalOffset);
        }
        double releaseLag=1920-Scroll.VerticalOffset,releaseTime=burstClock.Elapsed.TotalMilliseconds;
        while(listWheel.Active && burstClock.Elapsed.TotalMilliseconds-releaseTime<1000)await Task.Delay(4);
        check(Math.Abs(Scroll.VerticalOffset-1920)<1 && !listWheel.Active,
            $"rapid wheel 16 ticks inputMs={releaseTime:F1} peakLag={lag:F1} releaseLag={releaseLag:F1} settleMs={burstClock.Elapsed.TotalMilliseconds-releaseTime:F1}");
        Scroll.ChangeView(null,0,null,true);
        await wait(()=>Scroll.VerticalOffset<1);
        StepList(120);
        StepList(-120);
        check(!listWheel.Active && Scroll.VerticalOffset<1,"immediate reversal at top cancels pending travel");
        foreach(var ticks in new[]{1,5,-3}){
            double dest=Scroll.VerticalOffset+ticks*120;
            var offsets=new List<double>();
            void Capture(object sender,object args){
                if(!listWheel.Active)offsets.Add(Scroll.VerticalOffset);
            }
            Microsoft.UI.Xaml.Media.CompositionTarget.Rendering+=Capture;
            try{
                StepList(Math.Sign(ticks)*120,Math.Abs(ticks));
                await Task.Delay(380);
            }finally{Microsoft.UI.Xaml.Media.CompositionTarget.Rendering-=Capture;}
            check(offsets.Count>0 && offsets.All(y=>Math.Abs(y-dest)<1),
                $"wheel handoff ticks={ticks} target={dest:F1} native={string.Join(",",offsets.Select(y=>y.ToString("F1")))}");
        }
        Scroll.ChangeView(null,0,null,true);
        await wait(()=>Scroll.VerticalOffset<1);
        StepList(120,18);
        await wait(()=>!listWheel.Active && Math.Abs(Scroll.VerticalOffset-2160)<1);
        Scroll.ChangeView(null,0,null,true);
        await wait(()=>Scroll.VerticalOffset<1);
        check(Scroll.VerticalOffset<1 && Books.TryGetElement(0)!=null,"distant return stays at top with first row realized");
        var scheduler=new CoverQueue();
        var testTargets=new CoverTargets();
        var launched=new Dictionary<Book,CancellationToken>();
        using var owner=new CancellationTokenSource();
        using var route=new CancellationTokenSource();
        void Dispatch()=>scheduler.Dispatch(testTargets,true,2,http.Rates,owner.Token,route.Token,
            (book,width,token,prefetch)=>launched.Add(book,token));
        testTargets.Add(items[0],new Microsoft.UI.Xaml.Controls.Image());
        scheduler.Want(items[0],160);
        scheduler.Want(items[0],352);
        foreach(var b in items.Skip(1).Take(4))scheduler.Want(b,224);
        Dispatch();
        check(scheduler.Width(items[0])==352 && launched.Count==3,"merged width and two speculative slots");
        route.Cancel();
        check(!launched[items[0]].IsCancellationRequested && launched[items[1]].IsCancellationRequested &&
            launched[items[2]].IsCancellationRequested,"page cancellation stops speculative work only");
        scheduler.Fail(items[0],false);
        scheduler.Finish(items[0],false,true);
        scheduler.Begin();
        scheduler.Want(items[0],352);
        scheduler.Reconcile(testTargets);
        Dispatch();
        check(scheduler.Failed(items[0]) && scheduler.Running==2,"visible failure does not retry while canceled work drains");
        scheduler.Begin();
        scheduler.Reconcile(testTargets);
        scheduler.Finish(items[1],true,false);
        scheduler.Finish(items[2],true,false);
        check(!scheduler.Failed(items[0]) && scheduler.Running==0,"out-of-window failure and drained jobs released");
        launched.Clear();
        scheduler.Want(items[0],224);
        Dispatch();
        owner.Cancel();
        check(launched[items[0]].IsCancellationRequested,"reentry can retry and profile cancellation stops visible work");
        scheduler.Finish(items[0],false,true);
        var bindings=new CoverTargets();
        var copies=viewport.Images.Take(3).ToArray();
        bindings.Add(items[0],copies[0]);
        bindings.Add(items[1],copies[1]);
        bindings.Add(items[0],copies[2]);
        var assigned=new List<Microsoft.UI.Xaml.Controls.Image>();
        bindings.Apply(items[0],null,(_,image,_)=>assigned.Add(image));
        bindings.Clear();
        bindings.Apply(items[0],null,(_,image,_)=>assigned.Add(image));
        check(assigned.SequenceEqual(new[]{copies[0],copies[2]}),"duplicate cover targets route once and clear on reset");
        bool Bound(CoverViewport.Target t)=>t.Image.Source!=null && t.Image.Source==cache.ImageFor(t.Book);
        foreach(double y in new[]{0d,Book.CardHeight+4,1240,2400,315}){
            Scroll.ChangeView(null,y,null,true);
            await wait(()=>Math.Abs(Scroll.VerticalOffset-y)<1);
            var expected=viewport.Images.Where(i=>i.Parent is Microsoft.UI.Xaml.Controls.Grid box && box.ActualWidth>0 && i.DataContext is Book &&
                !Inside(i,Detail) && Top(box,Scroll)<Scroll.ViewportHeight && Top(box,Scroll)+box.ActualHeight>0).ToHashSet();
            var actual=new List<CoverViewport.Target>();
            viewport.Collect(actual,false,false);
            var inFrame=realized.Count(p=>Top(p.Key,Scroll)<Scroll.ViewportHeight && Top(p.Key,Scroll)+p.Key.ActualSize.Y>0);
            check(inFrame>0 && expected.Count>0 && expected.SetEquals(actual.Select(t=>t.Image)),$"visible covers match visual coordinates y={y} n={actual.Count}/{expected.Count} realized={realized.Count} onScreen={inFrame} mounted={viewport.Images.Count()}");
            check(actual.All(Bound),$"visible covers bound to current book y={y}");
        }
        var files=Enumerable.Range(0,72).Select(i=>Path.Combine(checkRoot,$"Volume-{i:D3}.cbz")).ToArray();
        var pixels=await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory,"Native.png"));
        foreach(var file in files){
            using var archive=System.IO.Compression.ZipFile.Open(file,System.IO.Compression.ZipArchiveMode.Create);
            using var target=archive.CreateEntry("page.png").Open();
            await target.WriteAsync(pixels);
        }
        await library.ImportAsync(files);
        SelectPage("书库");
        await wait(()=>page=="书库" && Still.Source==null && Scroll.ScrollableHeight>0);
        foreach(double ratio in new[]{1d,.4,0}){
            double y=ratio*Scroll.ScrollableHeight;
            Scroll.ChangeView(null,y,null,true);
            await wait(()=>Math.Abs(Scroll.VerticalOffset-y)<1 && coverQueue.Running==0);
            var local=new List<CoverViewport.Target>();
            viewport.Collect(local,false,false);
            check(local.Count>0 && local.All(t=>t.Book.LocalPath!=null && Bound(t)),$"local covers after recycling y={y} n={local.Count}");
        }
    }
    int plansMeasured;
    async Task CheckExplore()
    {
        Directory.CreateDirectory(output);
        var trace=Path.Combine(output,"explore-integration.txt");
        File.WriteAllText(trace,"");
        void Check(bool ok,string label){
            if(!ok)throw new InvalidOperationException(label);
            File.AppendAllText(trace,"PASS "+label+"\n");
        }
        async Task Wait(Func<bool> ready){
            for(int i=0;i<250 && !ready();i++){
                if(Failure.IsOpen)throw new Exception(Failure.Message);
                await Task.Delay(30);
            }
            if(!ready())throw new TimeoutException($"{page} {feed?.Deck?.Mode} {results.Count} {Scroll.VerticalOffset}/{Scroll.ScrollableHeight} {viewport.Range()}");
            await Task.Delay(220);
        }
        async Task Deck(ExploreMode mode){
            await Wait(()=>page=="探索" && feed?.Deck?.Mode==mode && Offered!=null && current==null);
            var owner=feed;
            var first=Offered;
            if(mode==ExploreMode.Daily){
                await Wait(()=>OfferTitle.Text==first.Title && OfferRead.ActualWidth>0);
                double Y(Microsoft.UI.Xaml.FrameworkElement item)=>item.TransformToVisual(Root).TransformPoint(default).Y;
                var y=(Y(OfferTitle),Y(OfferInfo),Y(OfferTags),Y(OfferRead));
                Check(BackOffer.ActualWidth==48 && ForwardOffer.ActualHeight==48 && BackOffer.CornerRadius.TopLeft==24 && OfferRead.ActualWidth>=100 && OfferHeart.ActualHeight==48,"48 DIP circular arrows and large reading controls");
                var title=first.Title;
                var tags=first.Tags;
                first.Title=string.Concat(Enumerable.Repeat("长标题与系列名称的换行测试 ",12));
                first.Tags=Enumerable.Repeat("多语言标签",12).ToArray();
                Offer.DataContext=null;
                ShowExplore();
                await Shot("explore-long",320);
                Check(OfferHeart.DataContext==first && OfferTitle.Text==first.Title && y==(Y(OfferTitle),Y(OfferInfo),Y(OfferTags),Y(OfferRead)),"long title and tags keep fixed rows "+y);
                first.Title="短标题";
                first.Tags=[];
                Offer.DataContext=null;
                ShowExplore();
                await Shot("explore-short",300);
                Check(OfferTitle.Text==first.Title && y==(Y(OfferTitle),Y(OfferInfo),Y(OfferTags),Y(OfferRead)),"no tags keep fixed controls");
                first.Title=title;
                first.Tags=tags;
                Offer.DataContext=null;
                ShowExplore();
            }
            await Append();
            await MoveOffer(1);
            await MoveOffer(1);
            await MoveOffer(-1);
            Check(Books.ItemsSource==null && Books.Visibility==Visibility.Collapsed && More.Visibility==Visibility.Collapsed &&
                ExplorePanel.Visibility==Visibility.Visible && owner==feed && Offered!=first && Offered==results[1] &&
                feed.Deck.Position==1 && appending==null,mode+" single card, no incremental grid");
        }
        try{
            Check(RustCore.Available && AppWindow.Position.X<0 && !AppWindow.IsShownInSwitchers,"offscreen, native core");
            store=new(checkRoot);
            UseProfile(null,null);
            if(Environment.GetCommandLineArgs().Contains("--stage-mix")){
                using var process=System.Diagnostics.Process.GetCurrentProcess();
                var path=Path.Combine(checkRoot,"synthetic.cbz");
                using(var zip=System.IO.Compression.ZipFile.Open(path,System.IO.Compression.ZipArchiveMode.Create)){
                    for(int p=1;p<=6;p++){
                        using var target=zip.CreateEntry(p+".png").Open();
                        await target.WriteAsync(await SampleArt(p));
                    }
                }
                await library.ImportAsync([path]);
                await Browse(new(),"发现",replace:true);
                await Wait(()=>page=="发现" && results.Count>=20 && Still.Source==null);
                for(int i=0;i<4;i++){
                    SelectPage("探索");
                    await Wait(()=>Offered!=null && !deckMotion.Running && Still.Source==null);
                    await MoveOffer(1);
                    await Wait(()=>!deckMotion.Running && CentralImage.Source!=null);
                    var selected=Offered;
                    OfferDetail(null,null);
                    await Wait(()=>current==selected && current.Data!=null && flightSource==null);
                    Back();
                    await Wait(()=>current==null && flightSource==null);
                    Check(Offered==selected,"shared cover returns to correct work");
                    SelectPage("书库");
                    await Wait(()=>page=="书库" && results.Count==1 && Still.Source==null);
                    await OpenArchive(path,i+1,results[0]);
                    await Wait(()=>readingView?.ReadyPage(i+1)==true);
                    await readingView.Show(i+2);
                    CloseReader();
                    SelectPage("下载");
                    await Wait(()=>page=="下载" && Still.Source==null);
                    SelectPage("发现");
                    await Wait(()=>page=="发现" && Still.Source==null && coverQueue.Running==0);
                    process.Refresh();
                    Check(history.Any(b=>b.LocalPath==path && b.LastPage==i+2),
                        $"mixed {i+1} private={process.PrivateMemorySize64>>20} working={process.WorkingSet64>>20} managed={GC.GetTotalMemory(false)>>20} handles={process.HandleCount} threads={process.Threads.Count} covers={cache.Bytes>>20} cpuMs={process.TotalProcessorTime.TotalMilliseconds:F0}");
                }
                return;
            }
            if(Environment.GetCommandLineArgs().Contains("--glide")){
                await Browse(new(),"探索",replace:true);
                await Wait(()=>Offered!=null && CentralImage?.Source!=null && !deckMotion.Running && Still.Source==null);
                await MoveOffer(1);
                await Wait(()=>focusIndex==1 && !deckMotion.Running && slots.Count(s=>s.Art.Source!=null)>=4);
                File.WriteAllText(Path.Combine(output,"timing.txt"),"");
                if(Environment.GetCommandLineArgs().Contains("--stall")){
                    // The synthetic target is the only purple cover. Sample its center
                    // without yielding to the UI queue between the two captures.
                    var hwnd=WinRT.Interop.WindowNative.GetWindowHandle(this);
                    var size=AppWindow.Size;
                    double Center(){
                        var pixels=Capture(hwnd,size.Width,size.Height);
                        long x=0,count=0;
                        for(int i=0;i<pixels.Length;i+=16){
                            int b=pixels[i],g=pixels[i+1],r=pixels[i+2];
                            if(b>r+12 && r>g+10){x+=i/4%size.Width;count++;}
                        }
                        if(count<100)throw new InvalidOperationException("missing purple target");
                        return (double)x/count;
                    }
                    await MoveOffer(1);
                    await Task.Delay(60);
                    var before=Center();
                    Thread.Sleep(120);
                    var after=Center();
                    await Wait(()=>!deckMotion.Running);
                    var end=Center();
                    Check(focusIndex==2 && before>end+10,$"stall x={before:F1}->{after:F1} settled={end:F1}");
                    Check(Math.Abs(after-end)<Math.Abs(before-end)*.5,"compositor advances during UI stall");
                    return;
                }
                foreach(int step in new[]{1,1,-1,-1}){
                    int target=focusIndex+step;
                    await MeasureFrames("slide"+target,()=>_=MoveOffer(step),370);
                    Check(!deckMotion.Running && focusIndex==target && CentralImage?.DataContext==results[target] && CentralImage.Source!=null,"settled "+target);
                }
                bool reversed=false;
                await Film("reverse",()=>_=MoveOffer(1),530,t=>{
                    if(!reversed && t>=95){reversed=true;_=MoveOffer(-1);}
                });
                Check(reversed && focusIndex==1 && !deckMotion.Running && deckMotion.Offset==0 && Offered==results[1],"reversal returns to original center");
                await Film("slide",()=>_=MoveOffer(1),420);
                Check(focusIndex==2 && !deckMotion.Running && CentralImage.Source!=null,"forward slide keeps center");
                await MoveOffer(-1);
                await Task.Delay(60);
                double held=deckMotion.TakeOver();
                await Task.Delay(325);
                Check(held<0 && held>-1 && !deckMotion.Running && deckMotion.Offset==held,"drag takeover survives canceled completion");
                SettleFlow();
                SelectPage("发现");
                await Wait(()=>page=="发现" && Still.Source==null);
                Check(!deckMotion.Running && deckMotion.Offset==0 && flowDeck==null,"leaving mid-slide releases deck");
                return;
            }
            if(Environment.GetCommandLineArgs().Contains("--layers")){await Layers(Check,Wait);return;}
            if(Environment.GetCommandLineArgs().Contains("--scroll-check")){
                await ScrollCheck(Check,Wait);
                return;
            }
            if(Environment.GetCommandLineArgs().Contains("--browse-health")){
                await Browse(new(Api.Area.Search,"sample"),"搜索结果","sample");
                await Wait(()=>page=="搜索结果" && Still.Source==null && results.Count>=20);
                var books=results.Take(20).ToArray();
                using var process=System.Diagnostics.Process.GetCurrentProcess();
                var size=AppWindow.Size;
                for(int i=0;i<books.Length;i++){
                    if(i%5==0)AppWindow.ResizeClient(new((int)((i%10==0?1600:680)*Scale),(int)(850*Scale)));
                    Scroll.ChangeView(null,i%2==0?Scroll.ScrollableHeight:0,null,true);
                    await Task.Delay(90);
                    Open(books[i]);
                    await Wait(()=>current==books[i] && current.Data!=null && Poster.Source!=null);
                    Back();
                    await Wait(()=>current==null && Detail.Visibility==Visibility.Collapsed);
                    process.Refresh();
                    File.AppendAllText(trace,$"cycle={i+1} privateMiB={process.PrivateMemorySize64>>20} workingMiB={process.WorkingSet64>>20} handles={process.HandleCount} coversMiB={cache.Bytes>>20} decoding={coverQueue.Running} managedMiB={GC.GetTotalMemory(false)>>20}\n");
                }
                AppWindow.Resize(size);
                await Wait(()=>coverQueue.Running==0);
                Check(page=="搜索结果" && books.All(b=>b.Data!=null) && cache.Bytes<=PixelBudget,"20 details returned, decoders drained, covers within budget");
                return;
            }
            if(Environment.GetCommandLineArgs().Contains("--related-motion")){
                await Browse(new(Api.Area.Search,"sample"),"搜索结果","sample");
                await Wait(()=>results.Count>0);
                var parent=results[0];
                Open(parent);
                await Wait(()=>current==parent && parent.Data!=null && Detail.ScrollableHeight>0);
                Detail.ChangeView(null,Detail.ScrollableHeight,null,true);
                var child=((List<Book>)Related.ItemsSource)[0];
                for(int i=0;i<3;i++){
                    await Wait(()=>Picture(Tile(Related,child))?.Source!=null);
                    var tile=Tile(Related,child);
                    var parentOffset=Detail.VerticalOffset;
                    var art=Picture(tile).Source;
                    Check(parentOffset>0 && (child.Data==null)==(i==0),"related scroll and cache "+i);
                    void Click(){
                        Pick(tile.Children[0],null);
                        Check(relatedStart is {} p && p.Y>0 && p.Y<Surface.ActualHeight && FlyingImage.Source==art,"lift thumbnail "+i);
                    }
                    if(i==2){Click();await Task.Delay(95);Back();}
                    else{
                        if(i==0)await Film("related",Click,650);
                        else Click();
                        await Wait(()=>current==child && child.Data!=null && flightSource==null);
                        Check(Poster.Source!=null && Poster.Opacity==1 && Detail.VerticalOffset<1,"child settled "+i);
                        Back();
                    }
                    await Wait(()=>current==parent && flightSource==null && Math.Abs(Detail.VerticalOffset-parentOffset)<1);
                    Check(Poster.Opacity==1 && FlyingImage.Source==null && Layer(Detail).Clip==null,"restored parent "+i);
                }
                return;
            }
            if(Environment.GetCommandLineArgs().Contains("--nav-flow")){
                await CheckNavFlow(Check,Wait);
                return;
            }
            if(Environment.GetCommandLineArgs().Contains("--flow")){
                await CheckFlow(Check,Wait);
                return;
            }
            await Browse(new(),"发现",replace:true);
            await Wait(()=>results.Count==24 && Scroll.ScrollableHeight>0 && Core.Calls>0);
            _=Append();
            await ExploreService.Started.Task.WaitAsync(TimeSpan.FromSeconds(4));
            Check(appending!=null,"discovery append in flight");
            SelectPage("探索");
            await ExploreService.Canceled.Task.WaitAsync(TimeSpan.FromSeconds(4));
            await Wait(()=>page=="探索" && Offered!=null);
            Check(appending==null && Books.ItemsSource==null && !Failure.IsOpen && More.IsEnabled,"canceled append cannot publish into exploration");
            Back();
            await Wait(()=>page=="发现" && Still.Source==null);
            var rows=(ObservableCollection<Book>)Books.ItemsSource;
            Scroll.ChangeView(null,Scroll.ScrollableHeight,null,true);
            await Wait(()=>rows.Count==48 && appending==null);
            Check(ReferenceEquals(rows,Books.ItemsSource) && rows.SequenceEqual(results) && Book.Opened>0,"discovery preload, incremental append and covers");
            rows[0].Favorite=true;
            var offset=Scroll.VerticalOffset;
            SelectPage("探索");
            await Deck(ExploreMode.Daily);
            if(Environment.GetCommandLineArgs().Contains("--wide-switch")){
                AppWindow.ResizeClient(new((int)(2560*Scale),(int)(1400*Scale)));
                await Wait(()=>Root.ActualWidth>=2559 && !deckMotion.Running);
                await MoveOffer(1);
                await MoveOffer(1);
                await Wait(()=>focusIndex==3 && CentralImage.Source!=null && !deckMotion.Running);
                await Shot("wide-four",80);
                Check(Root.KeyboardAcceleratorPlacementMode==Microsoft.UI.Xaml.Input.KeyboardAcceleratorPlacementMode.Hidden &&
                    Root.KeyboardAccelerators.Any(k=>k.Key==Windows.System.VirtualKey.F5),"root shortcut tooltip hidden and F5 retained");
                for(int n=0;n<3;n++){
                    var watch=System.Diagnostics.Stopwatch.StartNew();
                    SelectPage("发现");
                    await Wait(()=>page=="发现" && Still.Source==null && Books.Visibility==Visibility.Visible);
                    Check(watch.ElapsedMilliseconds<3000 && results.SequenceEqual(rows),"4K discovery responsive "+watch.ElapsedMilliseconds+" ms including settle");
                    SelectPage("探索");
                    await Wait(()=>page=="探索" && Still.Source==null && !deckMotion.Running);
                    Check(focusIndex==3 && Offered==results[3],"4K restore fourth cover");
                }
                await Film("wide-switch",()=>SelectPage("发现"),420,t=>{
                    if(t>=70 && page=="发现")SelectPage("探索");
                });
                Check(page=="探索" && focusIndex==3 && Still.Source==null,"4K interrupted navigation restores fourth cover");
                return;
            }
            if(Environment.GetCommandLineArgs().Contains("--prototype")){
                await waitCards();
                async Task waitCards()=>await Wait(()=>CentralImage?.Source!=null && !deckMotion.Running);
                var deckSize=AppWindow.Size;
                AppWindow.ResizeClient(new((int)(1920*Scale),(int)(1080*Scale)));
                await Shot("explore-wide",350);
                Check(coverWidth>350 && OfferRead.TransformToVisual(Scroll).TransformPoint(default).Y+OfferRead.ActualHeight<=Scroll.ActualHeight,"wide deck grows with controls visible");
                AppWindow.Resize(deckSize);
                await waitCards();
                Root.RequestedTheme=ElementTheme.Light;
                angleFlow=18;gapFactor=1.12;Halo.Opacity=.13;SizeFlow();
                await Shot("a-light",430);
                Root.RequestedTheme=ElementTheme.Dark;
                await Shot("a-dark",450);
                angleFlow=24;gapFactor=1.01;Halo.Opacity=.27;SizeFlow();
                await Shot("b-dark",430);
                Root.RequestedTheme=ElementTheme.Light;
                await Shot("b-light",430);
                await Film("turn",()=>_=MoveOffer(1),480);
                await waitCards();
                Check(slots.Count==5 && focusIndex==2 && CentralImage.DataContext==results[2],"five reusable slots and matching center");
                await MeasureFrames("explore",()=>_=MoveOffer(-1),450);
                await MoveOffer(1);
                await MoveOffer(-1);
                await waitCards();
                Check(focusIndex==1 && deckMotion.Offset==0,"reverse interruption settles");
                await Film("detail",()=>OfferDetail(null,null),650);
                await Wait(()=>current!=null && flightSource==null);
                Back();await Wait(()=>current==null && flightSource==null);
                Check(Offered==results[1],"flow return");
            }
            FavoriteExplore(null,null);
            await Deck(ExploreMode.Favorites);
            var favorite=Offered;
            SimilarExplore(null,null);
            await Deck(ExploreMode.Similar);
            Check(feed.Seed==favorite && !results.Contains(favorite),"similar seed excluded");
            int count=results.Count;
            for(int i=1;i<count;i++)await MoveOffer(1);
            Check(results.Count>count && feed.Deck.Position==count && Books.ItemsSource==null,"continuous next batch");
            var card=Offered;
            OfferDetail(null,null);
            await Wait(()=>current==card && Detail.Visibility==Visibility.Visible);
            Back();
            await Wait(()=>current==null && Detail.Visibility==Visibility.Collapsed);
            Check(Offered==card && feed.Deck.Position==count && Books.ItemsSource==null,"detail returns to exact card");
            Back();
            await Wait(()=>Offered==favorite && feed.Deck.Mode==ExploreMode.Favorites);
            Check(feed.Deck.Position==1,"similar returns to source queue");
            Back();
            await Wait(()=>page=="发现" && Books.ItemsSource is ObservableCollection<Book>);
            File.AppendAllText(trace,$"restore panel={ExplorePanel.Visibility} offer={Offered?.Id} books={Books.Visibility} rows={rows.Count}/{results.Count} same={results.SequenceEqual(rows)} offset={offset}->{Scroll.VerticalOffset} max={Scroll.ScrollableHeight} columns={columns} size={Root.ActualWidth}x{Root.ActualHeight}\n");
            Check(ExplorePanel.Visibility==Visibility.Collapsed && Offered==null && Books.Visibility==Visibility.Visible &&
                results.SequenceEqual(rows) && Math.Abs(Scroll.VerticalOffset-offset)<2,"discovery restored, no exploration layer");
            Check(Still.Source==null && PreviousList.Visibility==Visibility.Collapsed && Detail.Visibility==Visibility.Collapsed &&
                Home.Visibility==Visibility.Visible && Hot.ItemsSource!=null,"no outgoing overlay, discovery header restored"+(Still.Source!=null || PreviousList.Visibility!=Visibility.Collapsed || Detail.Visibility!=Visibility.Collapsed || Home.Visibility!=Visibility.Visible || Hot.ItemsSource==null?$" still={Still.Source!=null}, previous={PreviousList.Visibility}, detail={Detail.Visibility}, home={Home.Visibility}, hot={Hot.ItemsSource!=null}":""));
            ResumeExplore();
            await Wait(()=>Offered!=null);
            var scale=Root.XamlRoot.RasterizationScale;
            AppWindow.ResizeClient(new((int)(420*scale),(int)(760*scale)));
            await Shot("explore-narrow",600);
            Check(ForwardOffer.TransformToVisual(Root).TransformPoint(default).X+ForwardOffer.ActualWidth<=Root.ActualWidth && OfferRead.ActualWidth>=68 && BackOffer.ActualWidth==48,"420 DIP single row and usable reading button");
            File.AppendAllText(trace,"OK\n");
        }catch(Exception ex){Environment.ExitCode=1;File.AppendAllText(trace,"FAIL "+ex);}
        finally{NextNavigation();session.Cancel();if(store!=null){await store.Visits.FlushAsync();store.Dispose();}Application.Current.Exit();}
    }
}
