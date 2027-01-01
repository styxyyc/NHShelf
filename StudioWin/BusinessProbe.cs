using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Api=NativeShelf.Core;
namespace Shelf;

public sealed partial class Main
{
    static string ReaderFixture()
    {
        var dir=new DirectoryInfo(AppContext.BaseDirectory);
        while(dir!=null && !Directory.Exists(Path.Combine(dir.FullName,"UI-Reference")))dir=dir.Parent;
        return Path.Combine(dir.FullName,"Preview","WinUI3-Reader","Voyage.cbz");
    }
    async Task CheckThumbnails()
    {
        Directory.CreateDirectory(output);
        var log=Path.Combine(output,"images.txt");
        File.WriteAllText(log,"");
        void Note(string text)=>File.AppendAllText(log,text+"\n");
        try{
            var disk=online.Thumbnails=new ThumbnailCache(checkRoot);
            var ct=request.Token;
            var first=await FetchFeed(new(),false,ct);
            var four=first.Items.Take(4).ToList();
            var sw=System.Diagnostics.Stopwatch.StartNew();
            var duplicate=Prime(four[0],ct);
            foreach(var b in four)_=Prime(b,ct);
            page="搜索结果";
            feed=first with{Items=four,Last=1};
            ShowList();
            for(int i=0;i<1000 && Book.Opened<4;i++){
                await Task.Delay(40);
                if(i==54)Note($"2.2s opened={Book.Opened}");
            }
            await duplicate;
            Note($"first pass ms={sw.ElapsedMilliseconds} decoded={Book.Opened} network={disk.Requests} disk={disk.DiskHits} mergedWaits={disk.Waiters} resident={resident}");
            int before=disk.Requests;
            sw.Restart();
            await Task.WhenAll(four.Select(b=>online.Media(b.FileName,true,ct)));
            Note($"disk re-read ms={sw.ElapsedMilliseconds} network={disk.Requests-before}");
            int decoded=Book.Opened;
            ShowList(prepared:[]);
            await Task.Delay(180);
            ShowList(prepared:four);
            await Task.Delay(300);
            Note($"return extraDecode={Book.Opened-decoded} network={disk.Requests-before} visible={viewport.Range()}");
        }catch(Exception e){Note(Api.UserError.Explain(e));}
        finally{Application.Current.Exit();}
    }

    async Task CheckBusiness()
    {
        Directory.CreateDirectory(output);
        var path=Path.Combine(output,"business.txt");
        File.WriteAllText(path,"Rust="+Api.RustCore.Available+"\n");
        void Note(string line)=>File.AppendAllText(path,line+"\n");
        try{
            await OpenArchive(ReaderFixture());
            await Task.Delay(850);
            await readingView.Show(3);
            Note($"archive page={readingView.Current} {readingView.Stats}");
            CloseReader();
            await Browse(new(),"发现",replace:true);
            await Task.Delay(2200);
            Note($"latest={results.Count} hot={feed?.Hot.Count} images={Book.Opened} failed={failedImages.Count} empty={Empty.Visibility}");
            if(results.Count==0)return;
            await Append();
            Note($"page={feed.Route.Page} totalLoaded={results.Count}");
            StartSelect(null,null);
            SelectLoaded(null,null);
            Note($"selected={selection.Count}");
            Download(null,null);
            Note($"submitted={downloads.Pending.Count} auto={downloads.Pending.All(r=>r.AutoStart)}");
            var inboxPath=Path.Combine(output,"probe-inbox.json");
            var inbox=new DownloadInbox(inboxPath);
            inbox.Submit([new DownloadRequest(1,"Test","",12,true)]);
            Note($"inboxReload={new DownloadInbox(inboxPath).Pending.Count}");
            var b=results[0];
            await OpenOnline(b.Id);
            await Task.Delay(2000);
            Note($"detail={current==b} tags={b.Labels.Length} pages={b.Data?.Pages.Length} related={b.Data?.Related?.Length} previews={Pages.Children.OfType<Button>().Count(t=>t.Content is Image image && image.Source!=null)}");
            if(current==null)return;
            Reader(Math.Min(2,b.Pages),false);
            for(int i=0;i<150 && b.LastPage==0;i++)await Task.Delay(200);
            Note($"onlineReader={b.LastPage} {readingView.Stats}");
            CloseReader();
            await Task.Delay(300);
            Note($"readerReturned={current==b && readingView==null} opened={Book.Opened} failures={failedImages.Count}");
            var ranked=await online.Rank(results,b);
            Note($"ranked={ranked.Count} excludesSeed={!ranked.Contains(b)}");
            Detail.ChangeView(null,Detail.ScrollableHeight,null,true);
            await Task.Delay(240);
            var offset=Detail.VerticalOffset;
            await Browse(new(Api.Area.Related,Id:b.Id),"探索",seed:b);
            await Task.Delay(450);
            Note($"explore={page} count={results.Count}");
            Back();
            await Task.Delay(400);
            Note($"restored={current==b} y={offset:F1}->{Detail.VerticalOffset:F1}");
            var tag=b.Labels.FirstOrDefault(t=>t.Type=="tag")??b.Labels.First();
            var list=await FetchFeed(new(Api.Area.Tag,Id:tag.Id),false,request.Token);
            Note($"tagged={list.Items.Count}");
            if(b.Labels.FirstOrDefault(t=>t.Type=="artist") is Api.Tag author){
                Note($"artist={(await FetchFeed(new(Api.Area.Tag,Id:author.Id),false,request.Token)).Items.Count}");
            }
            var search=await FetchFeed(new(Api.Area.Search,"language:english"),false,request.Token);
            Note($"search={search.Items.Count}");
        }catch(Exception ex){Note(ex.GetType().Name+" "+Api.UserError.Explain(ex)+" "+ex.StackTrace);}
        finally{Application.Current.Exit();}
    }
}
