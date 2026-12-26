using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using NativeShelf.Core;
using NativeShelf.Bookshelf;
using NativeShelf.UI;

namespace NativeChecks;

internal static partial class Program
{
    sealed class PreviewWire(ReviewSource source):DelegatingHandler(source)
    {
        internal ConcurrentQueue<string> Media=[];
        internal ConcurrentQueue<int> Details=[];
        internal int Waiting,Aborted,Pending,Peak;
        internal int Thumbnails=>Media.Count(p=>!p.EndsWith("thumb.png")&&p.EndsWith("t.png"));
        internal int BlockId,LimitId;
        internal volatile bool HoldThumbnails;
        internal int Held,AbortedMedia;
        internal string? Missing;
        internal bool KeyOnPreview;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r,CancellationToken ct)
        {
            var u=r.RequestUri!;
            var uri=u.PathAndQuery;
            if(u.Host!="nhentai.net")
            {
                Media.Enqueue(uri);
                if(r.Headers.Authorization!=null)KeyOnPreview=true;
            }
            if(uri.StartsWith("/api/v2/galleries/")&&int.TryParse(uri.Split('/')[^1],out int id))
            {
                Details.Enqueue(id);
                if(r.Headers.Authorization!=null)KeyOnPreview=true;
                if(id==LimitId)return Reply((HttpStatusCode)429);
                if(id==BlockId)
                {
                    Interlocked.Increment(ref Waiting);
                    try{await Task.Delay(30000,ct);}
                    catch(OperationCanceledException){Interlocked.Increment(ref Aborted);throw;}
                }
            }
            if(!uri.EndsWith("t.png"))return await base.SendAsync(r,ct);
            Peak=Math.Max(Peak,Interlocked.Increment(ref Pending));
            try
            {
                if(Missing!=null&&uri.EndsWith(Missing))return Reply(HttpStatusCode.NotFound);
                if(HoldThumbnails)
                {
                    Interlocked.Increment(ref Held);
                    try{await Task.Delay(30000,ct);}
                    catch(OperationCanceledException){Interlocked.Increment(ref AbortedMedia);throw;}
                    finally{Interlocked.Decrement(ref Held);}
                }
                return await base.SendAsync(r,ct);
            }
            finally{Interlocked.Decrement(ref Pending);}
        }
    }
    static async Task HoverChecks()
    {
        string root=Fresh();
        var mock=new ReviewSource{DelayMs=4};
        var wire=new PreviewWire(mock);
        var desk=new Shelf(root,wire,true);
        var store=desk.Books;
        var session=new Session(desk,wire,true);
        var shell=Offscreen(session);
        Grid Cover(int id)=>Children<Grid>(shell.Body).First(g=>AutomationProperties.GetName(g)=="封面预览 "+id);
        void Enter(int id)=>Cover(id).RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice,Environment.TickCount){RoutedEvent=Mouse.MouseEnterEvent});
        void Exit(int id)=>Cover(id).RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice,Environment.TickCount){RoutedEvent=Mouse.MouseLeaveEvent});
        async Task<HoverStream> Activate()
        {
            await shell.Ready;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            var hover=shell.Hover??throw new Exception("no hover session");
            hover.Focus(true);
            await Until(()=>hover.Buffer.View.Length>0);
            return hover;
        }
        try
        {
            shell.Show();await shell.Ready;
            await Until(()=>Children<Image>(shell.Body).Count(i=>i.Source!=null)>8);
            var stream=await Activate();
            var pool=stream.Buffer;
            Check(pool.View.Length>0&&pool.View.Length<shell.activeTiles!.Active&&pool.View.Contains(820001),
                "preview scope uses onscreen covers and excludes virtual overscan");
            Enter(820001);Exit(820001);
            await Task.Delay(360);
            Check(stream.Playing==0&&wire.Details.IsEmpty,"fast mouse pass exits before the dwell threshold");
            await Task.Delay(900);
            Check(wire.Details.IsEmpty&&wire.Thumbnails==0&&pool.Count==0,"idle catalog and rapid pass use zero extra network and memory");
            Canvas? Popup()=>Children<Canvas>(shell).SingleOrDefault(g=>AutomationProperties.GetName(g)=="悬停内页浮层");
            var timer=Stopwatch.StartNew();
            Enter(820001);await Until(()=>stream.Pages.Length==3);
            long ms=timer.ElapsedMilliseconds;
            var clip=pool.Find(820001)!;
            var first=stream.Pages;
            Console.WriteLine($"cold trio {ms}ms including dwell, {pool.Bytes} bytes in {pool.Count} frames, peak {wire.Peak}");
            Check(clip.Frames.Count==3&&wire.Details.SequenceEqual([820001])&&wire.Thumbnails==3&&wire.Peak is >0 and <=2,
                "exactly one manifest and three thumbnail fetches, two lanes maximum");
            Check(first[0] is >1 and <=22 &&first[1] is >21 and <=43&&first[2] is >42 and <64,
                "distinct first/middle/last samples without cover and back page");
            Check(!wire.KeyOnPreview&&wire.Media.All(p=>p.EndsWith("thumb.png")||p.EndsWith("t.png")),
                "only anonymous thumbnails, no full-size page requests");
            Check(store.Visits.Count==0&&store.Pick.Count==0&&store.Items.Count==0&&store.ReaderState.Later.Count==0,
                "hover creates no book, collection, history, read position or selection");
            await Until(()=>Popup()?.IsLoaded==true);
            Check(Popup() is {IsHitTestVisible:false} popup&&Children<Image>(popup).Count(i=>i.Source!=null)==3&&
                Children<Image>(Cover(820001)).Count(i=>i.Source!=null)==1,"a floating triptych leaves the cover visible and clickable");
            await Snapshot(shell,"hover");
            await Until(()=>wire.Thumbnails==4&&first.Except(stream.Pages).Count()==1);
            Check(stream.Pages.Length==3&&wire.Thumbnails==4,"long dwell updates one slot at a time");
            try{await Until(()=>clip.Frames.Count==6);}
            catch(TimeoutException){Console.WriteLine($"rotation state active={stream.Active} playing={stream.Playing} samples={clip.Frames.Count} calls={wire.Thumbnails} pending={pool.InFlight} buffered={pool.Bytes}");throw;}
            await Task.Delay(2390);
            Check(wire.Thumbnails==6&&wire.Details.Count==1,"automatic rotation reuses six cached samples");
            Console.WriteLine($"steady dwell: manifests={wire.Details.Count} thumbnails={wire.Thumbnails} retainedBytes={pool.Bytes}");
            var previous=wire.Thumbnails;
            for(int i=1;i<=20;i++){stream.Scrub(i*.04);await Task.Delay(5);}
            await Until(()=>stream.Pages.SequenceEqual([51,52,53]));
            Check(wire.Thumbnails-previous<=3,"rapid scrubbing coalesces to the chosen three pages");
            Console.WriteLine($"20 scrub positions, {wire.Thumbnails-previous} additional thumbnails");
            for(int i=1;i<=12;i++)
            {
                int index=i*7%64;
                stream.Scrub((index+.25)/64);
                await Until(()=>stream.Pages.SequenceEqual(Enumerable.Range(Math.Clamp(index,1,62),3)));
            }
            Check(pool.Bytes>0&&pool.Bytes<=HoverBuffer.Limit&&clip.Frames.Count<=9,
                "long scrub remains within memory limit and rolling buffer");
            wire.Missing="/820001/64t.png";
            var old64=wire.Media.Count(p=>p.EndsWith(wire.Missing));
            stream.Scrub(1);
            await Until(()=>wire.Media.Count(p=>p.EndsWith(wire.Missing))>old64&&pool.InFlight==0&&stream.Pages.Length==2);
            Check(stream.Pages.SequenceEqual([62,63])&&wire.Media.Count(p=>p.EndsWith(wire.Missing))==old64+1,
                "missing thumbnail clears the stale slot without an alternate-CDN retry");
            int afterMiss=wire.Thumbnails;
            stream.Scrub(1);await Task.Delay(295);
            Check(wire.Thumbnails==afterMiss&&stream.Pages.SequenceEqual([62,63]),"failed page does not loop on repeated seek");
            wire.Missing=null;
            var existing=shell.Artwork.FileFor("galleries/820001/1t.png");
            Check(!File.Exists(existing)&&shell.Artwork.Thumbnail("galleries/820001/1t.png")==null,
                "speculative images are absent from permanent disk and shared LRU");
            Exit(820001);await Task.Delay(40);
            Check(stream.Playing==0&&stream.Page==0&&pool.Find(820001)!.Frames.Count==6&&Popup()==null
                &&Children<Image>(Cover(820001)).Count(i=>i.Source!=null)==1,"leave closes floating view and retains at most six samples while visible");
            previous=wire.Thumbnails;Enter(820001);await Until(()=>stream.Pages.Length==3);
            Check(stream.Pages.SequenceEqual(first)&&wire.Thumbnails==previous&&wire.Details.Count==1,"hover re-entry is a cache hit");
            Exit(820001);wire.HoldThumbnails=true;
            int calls=wire.Thumbnails;
            Enter(820002);await Until(()=>wire.Held==2);
            Exit(820002);await Until(()=>wire.Held==0&&wire.AbortedMedia==2);
            Check(pool.InFlight==0&&stream.Page==0&&pool.Find(820002)!.Frames.Count==0&&wire.Thumbnails==calls+2,
                "leave cancels two active transfers and never starts the queued third thumbnail");
            wire.HoldThumbnails=false;
            Enter(820001);await Until(()=>stream.Pages.Length==3);
            var grid=Children<ScrollViewer>(shell.Body).Single(v=>v.Content is Tiles);
            grid.ScrollToVerticalOffset(shell.activeTiles!.RowTop(12));
            await Until(()=>!pool.View.Contains(820001));
            Check(stream.Page==0&&pool.Find(820001)==null,"scroll offscreen releases playback in a still-mounted list");
            grid.ScrollToBottom();await Until(()=>shell.displayed.Length==48);
            await Until(()=>pool.View.Length>0&&pool.View.Any(id=>id>=820020));
            Check(pool.View.All(id=>shell.displayed.Any(c=>c.Id==id)),"infinite pagination keeps only overlapping visible works");
            int id=pool.View.First();
            Enter(id);
            await Task.Delay(580);
            await Until(()=>stream.Page>=1,2500);
            Check(stream.Playing==id&&wire.Details.Count(n=>n==id)==1,
                "overlapping pagination reuses the active card and its single manifest");
            stream.Focus(false);
            Check(pool.Count==0&&pool.Bytes==0&&pool.InFlight==0&&stream.Page==0,"loss of focus releases even the warm frames");
            stream.Focus(true);
            Click(Find(shell,"列表视图"));
            stream=await Activate();
            Check(pool.View.Length==0&&pool.Bytes==0&&!ReferenceEquals(pool,stream.Buffer),"view switch discards prior viewport");
            pool=stream.Buffer;id=pool.View.First();
            Enter(id);await Until(()=>stream.Pages.Length==3);
            Check(shell.activeTiles!.Columns==1&&stream.Playing==id,"list mode previews work with their own geometry");
            await Snapshot(shell,"hover-list");
            shell.Width=850;shell.Height=560;await Task.Delay(180);
            Check(stream.Playing==0&&Popup()==null,"layout reflow clears the departed card");
            Enter(id);await Until(()=>stream.Pages.Length==3&&Popup()?.IsLoaded==true);
            await Snapshot(shell,"hover-small");
            var canvas=Popup()!;
            var floatBox=(Border)canvas.Children[1];
            var coverBounds=new Rect(Cover(id).TranslatePoint(new(),canvas),Cover(id).RenderSize);
            Check(floatBox.ActualWidth<=520&&floatBox.ActualWidth>180&&
                !new Rect(floatBox.TranslatePoint(new(),canvas),floatBox.RenderSize).IntersectsWith(coverBounds),
                "instant re-entry renders beside the cover even before the next size change");
            int fits=0;
            foreach(double width in new[]{720,848,968,1334,1920})
            foreach(double height in new[]{495,655,799,1200})
            foreach(double col in new[]{0d,.18,.32,.49,.6,.76,1})
            foreach(double row in new[]{-.2,0,.42,.56,1,1.2})
            foreach(int count in new[]{0,1,2,3})
            {
                Rect origin=new((width-178)*col,(height-241)*row,178,241);
                Rect preview=HoverSurface.Fit(origin,new(width,height),count);
                if(preview.Left>=0&&preview.Top>=0&&preview.Right<=width&&preview.Bottom<=height&&
                    preview.Width>170&&preview.Height>=46&&!preview.IntersectsWith(origin))fits++;
            }
            Check(fits==3360,"all 3360 edge, viewport and short-book positions avoid the pointer");
            for(int length=1;length<=48;length++)
            {
                var tiny=new HoverBuffer.Clip(32);
                tiny.Initialize(Enumerable.Range(1,length).Select(i=>"galleries/32/"+i+"t.png").ToArray());
                if(tiny.First.Distinct().Count()!=Math.Min(3,length)||tiny.Next.Distinct().Count()!=Math.Min(3,length)||
                    tiny.First.Concat(tiny.Next).Any(n=>n<0||n>=length))throw new Exception("invalid short book sample");
            }
            Check(true,"samples cover one and two-page books without repeats");
            Check(stream.Dismiss()&&Popup()==null&&stream.Playing==0,"Escape can dismiss the floating panel without navigating");
            shell.Width=1336;shell.Height=852;await Task.Delay(120);
            Click(Find(shell,"下一页"));stream=await Activate();
            Check(pool.Bytes==0&&pool.View.Length==0&&stream.Page==0,"pagination discards the old stream");
            id=stream.Buffer.View.First();wire.BlockId=id;
            Enter(id);await Until(()=>wire.Waiting>0);
            shell.NewTab(new(Area.Settings));await shell.Ready;
            await Until(()=>wire.Aborted>0);
            Check(stream.Buffer.Count==0&&stream.Buffer.InFlight==0&&shell.Hover==null,"tab switch cancels an in-flight preview request");
            wire.BlockId=0;
            Click(Command(shell,"跳到联网控制"));
            Click(Command(shell,"悬停自动轮换 ·"));
            await OpenRoute(shell,Area.Latest);stream=await Activate();
            int quiet=wire.Details.Count, startFrames=wire.Thumbnails;
            await Task.Delay(1000);
            Check(wire.Details.Count==quiet && stream.Buffer.Count==0,"no idle requests when automatic rotation is disabled");
            id=stream.Buffer.View.First();
            Enter(id);await Until(()=>stream.Pages.Length==3);
            await Task.Delay(2460);
            Check(stream.Playing==id&&wire.Details.Count==quiet+1&&wire.Thumbnails==startFrames+3,"rotation off keeps a stable three thumbnails after dwell");
            Exit(id);
            await OpenRoute(shell,Area.Settings);
            Click(Command(shell,"跳到联网控制"));
            Click(Command(shell,"悬停自动轮换 ·"));
            Click(Command(shell,"悬停预览内页"));
            await OpenRoute(shell,Area.Latest);
            Check(shell.Hover==null,"preference disables all hover requests");
            store.Tracking.Hover=true;
            await OpenRoute(shell,Area.Saved);
            Check(shell.Hover==null,"no speculative traffic on local lists");
            await OpenRoute(shell,Area.Detail,820003);
            Click(Command(shell.Body,"相似作品"));stream=await Activate();
            Check(stream.Buffer.View.Length>0,"related works embedded below detail can use hover");
            stream.Focus(false);
            await OpenRoute(shell,Area.Latest);stream=await Activate();
            var local=store.Item(820001);local.Thumbs=["galleries/820001/1t.png"];
            string old=Pictures.LegacyThumb(root,local.Thumbs[0]);
            Directory.CreateDirectory(Path.GetDirectoryName(old)!);
            File.WriteAllBytes(old,ReviewArt.Draw(820001,1,true));
            session.Api.Http.Offline=true;desk.Settings.Offline=true;
            var before=wire.Details.Count;
            Enter(820001);await Until(()=>stream.Page==1);
            Check(wire.Details.Count==before&&File.Exists(old)&&!File.Exists(existing),"offline preview reuses legacy thumbnails without migration");
            Exit(820001);session.Api.Http.Offline=false;desk.Settings.Offline=false;
            var stress=new HoverBuffer(session.Api,shell.Artwork,n=>Enumerable.Range(1,30)
                .Select(i=>$"galleries/{n}/{i}t.png").ToArray());
            var ids=Enumerable.Range(820010,12).ToArray();
            stress.Restrict(ids);
            long peakBytes=0;
            int initialLoads=wire.Thumbnails;
            foreach(int n in ids)
            {
                var pack=stress.Find(n)!;
                if(!await stress.Prepare(pack,default))throw new Exception("stress manifest");
                var decoded=await Task.WhenAll(pack.First.Concat(pack.Next).Select(i=>stress.Frame(pack,i)));
                if(decoded.Any(b=>b==null)||pack.Frames.Count!=6)throw new Exception("stress frames unavailable");
                stress.Park(pack);
                peakBytes=Math.Max(stress.Bytes,peakBytes);
            }
            Console.WriteLine($"12 covers x 6 samples: requested={wire.Thumbnails-initialLoads} peak={wire.Peak} peakBytes={peakBytes} retained={stress.Count} frames");
            Check(wire.Thumbnails-initialLoads==72&&wire.Peak<=2&&peakBytes<=HoverBuffer.Limit&&
                stress.Find(ids[0])!.Frames.Count==0&&stress.Find(ids[^1])!.Frames.Count==6&&stress.Count<72,
                "real decoded images under pressure evict the oldest visible work within 16 MiB");
            stress.Restrict([]);
            Check(stress.Bytes==0&&stress.Count==0&&stress.InFlight==0&&stress.View.Length==0,
                "release a full viewport after forced eviction: zero cached frames, bytes and pending tasks");
            wire.LimitId=820002;
            Enter(820002);await Until(()=>session.Api.Http.Rates.Remaining>TimeSpan.Zero);
            Exit(820002);before=wire.Details.Count;
            Enter(820004);await Task.Delay(500);
            Check(stream.Page==0&&wire.Details.Count==before,"HTTP 429 stops thumbnail requests and leaves the usable poster in place");
            shell.Close();
            Check(stream.Buffer.Bytes==0&&stream.Buffer.View.Length==0,"closing releases viewport ownership");
        }
        finally
        {
            if(shell.IsVisible)shell.Close();
            if(Directory.Exists(root))Directory.Delete(root,true);
        }
    }
}
