using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Api=NativeShelf.Core;

namespace Shelf;

public sealed partial class Main
{
    static bool HoverCheck=>Environment.GetCommandLineArgs().Contains("--hover-check");
    sealed class HoverService:HttpMessageHandler
    {
        internal static int details,previews,unexpected,shortId,missingId;
        internal static readonly TaskCompletionSource started=new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal static readonly TaskCompletionSource canceled=new(TaskCreationOptions.RunContinuationsAsynchronously);
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req,CancellationToken token)
        {
            var path=req.RequestUri.AbsolutePath;
            if(req.Method!=HttpMethod.Get || req.Headers.Authorization!=null){
                Interlocked.Increment(ref unexpected);
                throw new InvalidOperationException("Non-public read");
            }
            if(path.EndsWith("/t.png") || path.Contains("/p") && path.EndsWith(".png")){
                bool inner=path.Contains("/p") && path.EndsWith(".png");
                if(inner)Interlocked.Increment(ref previews);
                if(inner && path.Contains("/102/")){
                    started.TrySetResult();
                    try{await Task.Delay(10000,token);}
                    catch(OperationCanceledException){canceled.TrySetResult();throw;}
                }
                return new(System.Net.HttpStatusCode.OK){Content=new ByteArrayContent(
                    await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory,inner?"NativeDark.png":"Native.png"),token))};
            }
            if(path.Contains("/galleries/") && int.TryParse(path.Split('/').Last(),out int id)){
                Interlocked.Increment(ref details);
                var pages=Enumerable.Range(1,id==shortId?2:18).Select(p=>new Api.PageImage(p,$"galleries/{id}/{p}.png",128,128,
                    id==missingId?"":$"galleries/{id}/p{p}.png")).ToArray();
                var book=new Api.Book(id,new("Synthetic "+id,"","Sample"),new(pages[0].Path),new(pages[0].Path),[],pages.Length,0,pages);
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
        static Grid Cover(Grid g)=>(Grid)Picture(g).Parent;
        void Enter(Grid g){
            EnterCardForDevice(g,Microsoft.UI.Input.PointerDeviceType.Mouse);
            TrackPreview(Cover(g),5);
        }
        bool ClosedPreview()=>HoverLayer.Children.Count==0 && previewSurface==null;
        try{
            Check(AppWindow.Position.X< -10000 && !AppWindow.IsShownInSwitchers && DataRoot==checkRoot,"offscreen isolated window");
            store=new(checkRoot);
            UseProfile(null,null);
            var cards=Enumerable.Range(101,120).Select(id=>online.Map(new Api.Card(id,"Synthetic "+id,
                Thumbnail:$"galleries/{id}/t.png",NumPages:18))).ToList();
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
            Check(hovering==null && tile.Translation.Y==0 && ClosedPreview() && HoverService.details==0,"quick exit before dwell: no request");
            Enter(tile);
            await Task.Delay(190);
            Check(tile.Translation.Y==(preferences.AnimationsEnabled?-3:0) && HoverLayer.Children.Count==0,
                $"lift={tile.Translation.Y} DIP, cover retained during dwell");
            await Wait(()=>previewSurface?.Pages.Length==3,"preview");
            await Shot("hover-02-inner",250);
            var picks=previewSurface.Pages;
            var origin=Cover(tile).TransformToVisual(HoverLayer).TransformPoint(default);
            Check(HoverService.previews==3 && HoverService.details==1 && Picture(tile).Source==original &&
                !HoverLayer.IsHitTestVisible && Canvas.GetLeft(previewSurface.Card)>=origin.X+Cover(tile).ActualWidth &&
                picks.SequenceEqual(previewClip.First.Select(i=>i+1)) && picks.Min()>1 && picks.Max()<18,
                "side overlay, cover unchanged, sampled pages "+string.Join(",",picks));
            await Wait(()=>previewSurface.Pages.Except(picks).Count()==1,"automatic rotation");
            Check(HoverService.previews==4,"one thumbnail rotated");
            await Shot("hover-03-rotate",220);
            TrackPreview(Cover(tile),Cover(tile).ActualWidth*.5);
            TrackPreview(Cover(tile),Cover(tile).ActualWidth*.99);
            await Wait(()=>previewSurface.Pages.SequenceEqual(new[]{16,17,18}),"manual seek");
            await Shot("hover-04-seek",220);
            int reads=HoverService.previews;
            await Task.Delay(2250);
            Check(HoverService.previews==reads && previewSurface.Pages.SequenceEqual(new[]{16,17,18}),"horizontal scrub settles at 16-18 and stops rotation");
            Check(DismissPreview(true) && ClosedPreview(),"Esc dismiss");
            TrackPreview(Cover(tile),10);
            Check(ClosedPreview(),"suppressed until exit");
            CoverExit(Cover(tile),null);
            LeaveCard(tile,null);
            Enter(tile);
            await Wait(()=>previewSurface?.Pages.Length==3,"re-entry");
            Check(HoverService.details==1 && HoverService.previews==reads,"re-entry reuses manifest and frames");
            CoverExit(Cover(tile),null);
            LeaveCard(tile,null);
            Check(ClosedPreview() && tile.Translation.Y==0,"leave restores cover");
            var right=Tile(Books,cards[columns-1]);
            HoverService.shortId=cards[columns-1].Id;
            HoverService.missingId=cards[columns-2].Id;
            Enter(right);
            await Wait(()=>previewSurface?.Pages.Length==2,"short preview");
            var edge=Cover(right).TransformToVisual(HoverLayer).TransformPoint(default);
            Check(previewSurface.Pages.SequenceEqual(new[]{1,2}) &&
                Canvas.GetLeft(previewSurface.Card)+previewSurface.Card.Width<edge.X,"right edge opens left with two pages");
            await Shot("hover-05-short",220);
            LeaveCard(right,null);
            var missing=Tile(Books,cards[columns-2]);
            Enter(missing);
            await Wait(()=>previewSurface?.Card?.Child is TextBlock hint && hint.Text.Contains("暂无可用缩略图"),"missing thumbnails");
            Check(HoverService.previews==reads+2,"missing thumbnails never fall back to full pages");
            LeaveCard(missing,null);
            Enter(other);
            await HoverService.started.Task.WaitAsync(TimeSpan.FromSeconds(6));
            Scroll.ChangeView(null,125,null,true);
            await HoverService.canceled.Task.WaitAsync(TimeSpan.FromSeconds(4));
            Check(hovering==null && ClosedPreview() && other.Translation.Y==0,"scroll cancels in-flight thumbnail");
            for(int i=1;i<=8 && (tile.DataContext==cards[0] || !tile.IsLoaded);i++){
                Scroll.ChangeView(null,Scroll.ScrollableHeight*i/9,null,true);
                await Task.Delay(320);
            }
            Check(tile.IsLoaded && tile.DataContext is Book reused && reused!=cards[0] && ClosedPreview() &&
                HoverLayer.Children.Count==0 && tile.Translation.Y==0,$"recycled 101 -> {(tile.DataContext as Book)?.Id}, no stale preview");
            await Wait(()=>tile.DataContext is Book row && cache.TryGetValue(row,out var entry) &&
                Picture(tile).Source==entry.Image && Picture(tile).Source!=original,"recycled cover ownership");
            Check(ClosedPreview(),"reused cover matches new book cache entry after decode");
            await Shot("hover-06-recycled",300);
            Check(history.Count==0 && votes.Count==0 && cards.All(b=>b.Visited==default && b.Data==null) &&
                current==null && Offered==null && before.SequenceEqual(SnapshotRows()),"no history, offer, vote or stored shelf change");
            Check(HoverService.unexpected==0 && HoverService.details==4 && HoverService.previews>reads,"only public covers, metadata and page thumbnails; no exposure request");
            File.AppendAllText(trace,"OK\n");
        }catch(Exception ex){
            Environment.ExitCode=1;
            File.AppendAllText(trace,$"FAIL {ex} details={HoverService.details} previews={HoverService.previews} unexpected={HoverService.unexpected}\n");
        }finally{NextNavigation();session.Cancel();if(store!=null){await store.Visits.FlushAsync();store.Dispose();}Application.Current.Exit();}
    }
}
