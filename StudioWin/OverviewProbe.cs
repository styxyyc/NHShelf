using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Windows.System;
using System.IO.Compression;
using Api=NativeShelf.Core;

namespace Shelf.Reading{
    internal sealed partial class ReaderView{
        internal string Diagnostic=>$"offset {browser?.VerticalOffset} total {browser?.ExtentHeight} height {browser?.ActualHeight} cols {columns} page height {pages?.Height} current {Current}";
        internal void OpenFromBar(){
            var entry=top.Children.OfType<StackPanel>().Single().Children.OfType<Button>().Single(b=>Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(b)=="内页总览");
            ((IInvokeProvider)new ButtonAutomationPeer(entry).GetPattern(PatternInterface.Invoke)).Invoke();
        }
        internal int Tiles=>tiles.Count;
        internal int Ready=>tiles.Values.Count(t=>t.Image.Source!=null);
        internal int Cursor=>cursor;
        internal bool Centered=>tiles.ContainsKey(Current) && Canvas.GetTop(tiles[Current].Button)>=browser.VerticalOffset-1 &&
            Canvas.GetTop(tiles[Current].Button)+RowHeight-10<=browser.VerticalOffset+browser.ActualHeight+1;
        internal int Reads=>(source as Archive)?.Reads??0;
        internal void ActivateTile(int n)=>((IInvokeProvider)new ButtonAutomationPeer(tiles[n].Button).GetPattern(PatternInterface.Invoke)).Invoke();
        internal bool Opened=>overview!=null;
        internal Position Saved=>state;
    }
}
namespace Shelf{
public sealed partial class Main{
    static int fullRequests,thumbRequests,pendingThumb,cancelThumb;
    static async Task<HttpResponseMessage> OverviewResponse(string path,CancellationToken ct){
        bool thumb=path.EndsWith("t.png");
        if(thumb){Interlocked.Increment(ref thumbRequests);Interlocked.Increment(ref pendingThumb);}
        else Interlocked.Increment(ref fullRequests);
        try{
            await Task.Delay(thumb?45:path.EndsWith("/901/8.png")?800:10,ct);
            return new(System.Net.HttpStatusCode.OK){Content=new ByteArrayContent(Environment.GetCommandLineArgs().Contains("--detail-pages")?await SampleArt(5):await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory,"Native.png"),ct))};
        }catch(OperationCanceledException){if(thumb)Interlocked.Increment(ref cancelThumb);throw;}
        finally{if(thumb)Interlocked.Decrement(ref pendingThumb);}
    }
    async Task CheckOverview(Action<bool,string> check,Func<Func<bool>,Task> until){
        const int count=360;
        var path=Path.Combine(checkRoot,"分页阅读.cbz");
        using(var zip=ZipFile.Open(path,ZipArchiveMode.Create)){
            for(int i=1;i<=count;i++)zip.CreateEntryFromFile(Path.Combine(AppContext.BaseDirectory,"Native.png"),$"{i:D3}.png");
        }
        await OpenArchive(path);
        await Task.Delay(430);
        var r=readingView;
        await r.Show(181);
        var before=r.Saved;
        int reads=r.Reads;
        await Shot("reader-toolbar",280);
        r.OpenFromBar();
        await until(()=>r.Tiles>0 && r.Ready==r.Tiles);
        await Shot("overview-local",320);
        check(r.Centered && r.Cursor==181 && r.Reads-reads<=r.Tiles+1 && r.Tiles<count/3,$"local current page visible, {r.Tiles} thumbnails, {r.Reads-reads} reads of {count}");
        for(int i=0;i<4;i++){
            r.Command(VirtualKey.Home);
            await Task.Delay(120);
            check(r.Cursor==1,"Home reaches first page");
            r.Command(VirtualKey.End);
            await Task.Delay(310);
            check(r.Cursor==count && r.Tiles>0,$"End at {r.Cursor} ready {r.Ready}/{r.Tiles} {r.Diagnostic}");
        }
        await until(()=>r.Cursor==count && r.Ready==r.Tiles);
        r.Command(VirtualKey.Escape);
        check(!r.Opened && before==r.Saved,"Esc leaves current and furthest unchanged");
        r.Command(VirtualKey.T);
        await until(()=>r.Tiles>0 && r.Centered);
        r.Command(VirtualKey.Right);
        r.Command(VirtualKey.Enter);
        await until(()=>r.Current==182);
        check(!r.Opened && r.Saved.Furthest==182,"keyboard jump");
        r.Command(VirtualKey.T);
        await until(()=>r.Tiles>0 && r.Centered);
        r.ActivateTile(181);
        await until(()=>r.Current==181);
        check(!r.Opened && r.Saved.Furthest==182,"tile click preserves furthest");
        var saved=r.Saved;
        r.Command(VirtualKey.T);
        await until(()=>r.Tiles>0);
        check(r.PreviewCommand(VirtualKey.Left,true) && !r.Opened && readingView==r && r.Saved==saved,"Alt+Left closes overview without turning");
        check(!r.PreviewCommand(VirtualKey.Left,false),"plain Left still reaches page controls");
        check(r.PreviewCommand(VirtualKey.Left,true) && readingView==null && Root.KeyboardAccelerators.All(k=>k.IsEnabled),"Alt+Left exits reader and restores shortcuts");
        var pages=Enumerable.Range(1,count).Select(i=>new Api.PageImage(i,$"galleries/901/{i}.png",128,128,$"galleries/901/{i}t.png")).ToArray();
        var book=new Api.Book(901,new("网络阅读","","网络阅读"),new(pages[0].Path),new(pages[0].Thumbnail),[],count,0,pages);
        var card=online.Map(book.Summary);
        card.Data=book;
        AttachReader(new WebPages(book,online),card.Edition,1,card);
        await Task.Delay(430);
        r=readingView;
        await r.Show(126);
        check(r.Current==126,"online reader ready "+r.Stats);
        before=r.Saved;
        int full=fullRequests;
        r.Command(VirtualKey.T);
        await until(()=>r.Tiles>0 && r.Ready==r.Tiles);
        await Shot("overview-web",310);
        check(r.Centered && thumbRequests>0 && thumbRequests<=r.Tiles && fullRequests==full,$"online {thumbRequests} thumbnail requests, no extra originals");
        r.Command(VirtualKey.End);
        await until(()=>pendingThumb>0);
        r.Command(VirtualKey.Back);
        await until(()=>pendingThumb==0);
        check(before==r.Saved && fullRequests==full && cancelThumb>0,"pending web previews cancelled without progress");
        AppWindow.ResizeClient(new((int)(540*Root.XamlRoot.RasterizationScale),(int)(650*Root.XamlRoot.RasterizationScale)));
        await Task.Delay(420);
        r.Command(VirtualKey.T);
        await until(()=>r.Tiles>0 && r.Centered && r.Tiles==r.Ready);
        await Shot("overview-narrow",390);
        r.ActivateTile(127);
        await until(()=>r.Current==127);
        check(r.Saved.Furthest==127 && !r.Opened,"online narrow click jump");
        CloseReader();
    }
}
}
