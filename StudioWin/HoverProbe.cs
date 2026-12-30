using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Api=NativeShelf.Core;

namespace Shelf;

public sealed partial class Main
{
    static bool HoverCheck=>Environment.GetCommandLineArgs().Contains("--hover-check");
    sealed class HoverService:HttpMessageHandler
    {
        internal static int details,previews,unexpected;
        internal static readonly TaskCompletionSource started=new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal static readonly TaskCompletionSource canceled=new(TaskCreationOptions.RunContinuationsAsynchronously);
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req,CancellationToken token)
        {
            var path=req.RequestUri.AbsolutePath;
            if(req.Method!=HttpMethod.Get || req.Headers.Authorization!=null){
                Interlocked.Increment(ref unexpected);
                throw new InvalidOperationException("Non-public read");
            }
            if(path.EndsWith("/t.png") || path.EndsWith("/p2.png")){
                bool inner=path.EndsWith("/p2.png");
                if(inner && Interlocked.Increment(ref previews)==2){
                    started.TrySetResult();
                    try{await Task.Delay(10000,token);}
                    catch(OperationCanceledException){canceled.TrySetResult();throw;}
                }
                return new(System.Net.HttpStatusCode.OK){Content=new ByteArrayContent(
                    await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory,inner?"NativeDark.png":"Native.png"),token))};
            }
            if(path.Contains("/galleries/") && int.TryParse(path.Split('/').Last(),out int id)){
                Interlocked.Increment(ref details);
                var pages=Enumerable.Range(1,3).Select(p=>new Api.PageImage(p,$"galleries/{id}/{p}.png",128,128,$"galleries/{id}/p{p}.png")).ToArray();
                var book=new Api.Book(id,new("Synthetic "+id,"","Sample"),new(pages[0].Path),new(pages[0].Path),[],3,0,pages);
                return new(System.Net.HttpStatusCode.OK){Content=new ByteArrayContent(Api.Codec.Write(book))};
            }
            Interlocked.Increment(ref unexpected);
            return new(System.Net.HttpStatusCode.NotFound);
        }
    }

    async Task CheckHover()
    {
        Directory.CreateDirectory(output);
        var trace=Path.Combine(output,"hover.txt");
        File.WriteAllText(trace,"WinUI synthetic mouse entry / non-activating window\n");
        void Check(bool ok,string label){
            if(!ok)throw new InvalidOperationException(label);
            File.AppendAllText(trace,"PASS "+label+"\n");
        }
        async Task Wait(Func<bool> ready,string label){
            for(int i=0;i<200 && !ready();i++)await Task.Delay(30);
            if(!ready())throw new TimeoutException(label);
        }
        static Image Overlay(Grid g)=>(Image)g.FindName("HoverPage");
        void Enter(Grid g)=>EnterCardForDevice(g,Microsoft.UI.Input.PointerDeviceType.Mouse);
        try{
            Check(AppWindow.Position.X< -10000 && !AppWindow.IsShownInSwitchers && DataRoot==checkRoot,"offscreen isolated window");
            store=new(checkRoot);
            UseProfile(null,null);
            var cards=Enumerable.Range(101,120).Select(id=>online.Map(new Api.Card(id,"Synthetic "+id,
                Thumbnail:$"galleries/{id}/t.png",NumPages:3))).ToList();
            feed=new(new(),cards,[],1);
            ShowList();
            await Wait(()=>Tile(Books,cards[0]) is Grid g && Picture(g)?.Source!=null && Scroll.ScrollableHeight>0,"covers");
            await Task.Delay(400);
            using var db=new Api.Sqlite(Path.Combine(checkRoot,"winui-v1.sqlite"));
            string[] SnapshotRows()=>db.Get("SELECT kind,edition,hex(data) FROM shelf ORDER BY rowid",
                r=>r.Text(0)+"/"+r.Text(1)+"/"+r.Text(2)).ToArray();
            var before=SnapshotRows();
            var tile=Tile(Books,cards[0]);
            var other=Tile(Books,cards[1]);
            var original=Picture(tile).Source;
            await Shot("hover-01-cover",100);
            Enter(tile);
            await Task.Delay(80);
            LeaveCard(tile,null);
            await Task.Delay(500);
            Check(hovering==null && tile.Translation.Y==0 && Overlay(tile).Source==null && HoverService.details==0,"quick exit before dwell: no request");
            Enter(tile);
            await Task.Delay(190);
            Check(tile.Translation.Y==(preferences.AnimationsEnabled?-3:0) && Overlay(tile).Opacity==0,
                $"lift={tile.Translation.Y} DIP, cover retained during dwell");
            await Wait(()=>Overlay(tile).Opacity==1 && Overlay(tile).Source!=null,"preview");
            await Shot("hover-02-inner",250);
            Check(HoverService.previews==1 && HoverService.details==1 && Picture(tile).Source!=Overlay(tile).Source,"page 2 thumbnail over intact cover");
            LeaveCard(tile,null);
            Check(Overlay(tile).Opacity==0 && tile.Translation.Y==0,"leave restores cover");
            Enter(other);
            await HoverService.started.Task.WaitAsync(TimeSpan.FromSeconds(6));
            Scroll.ChangeView(null,125,null,true);
            await HoverService.canceled.Task.WaitAsync(TimeSpan.FromSeconds(4));
            Check(hovering==null && Overlay(other).Source==null && other.Translation.Y==0,"scroll cancels in-flight thumbnail");
            for(int i=1;i<=8 && (tile.DataContext==cards[0] || !tile.IsLoaded);i++){
                Scroll.ChangeView(null,Scroll.ScrollableHeight*i/9,null,true);
                await Task.Delay(320);
            }
            Check(tile.IsLoaded && tile.DataContext is Book reused && reused!=cards[0] && Overlay(tile).Source==null &&
                Overlay(tile).Opacity==0 && tile.Translation.Y==0,$"recycled 101 -> {(tile.DataContext as Book)?.Id}, no stale preview");
            await Wait(()=>tile.DataContext is Book row && cache.TryGetValue(row,out var entry) &&
                Picture(tile).Source==entry.Image && Picture(tile).Source!=original,"recycled cover ownership");
            Check(Overlay(tile).Source==null,"reused cover matches new book cache entry after decode");
            await Shot("hover-03-recycled",300);
            Check(history.Count==0 && votes.Count==0 && cards.All(b=>b.Visited==default && b.Data==null) &&
                current==null && Offered==null && before.SequenceEqual(SnapshotRows()),"no history, offer, vote or stored shelf change");
            Check(HoverService.unexpected==0 && HoverService.details==2 && HoverService.previews==2,"only public covers, metadata and page thumbnails; no exposure request");
            File.AppendAllText(trace,"OK\n");
        }catch(Exception ex){
            Environment.ExitCode=1;
            File.AppendAllText(trace,$"FAIL {ex} details={HoverService.details} previews={HoverService.previews} unexpected={HoverService.unexpected}\n");
        }finally{NextNavigation();session.Cancel();store?.Dispose();Application.Current.Exit();}
    }
}
