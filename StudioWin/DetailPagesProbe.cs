using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Api=NativeShelf.Core;

namespace Shelf;
public sealed partial class Main{
    async Task CheckDetailPages(Action<bool,string> check,Func<Func<bool>,Task> until){
        void Click(Button b)=>((IInvokeProvider)new ButtonAutomationPeer(b).GetPattern(PatternInterface.Invoke)).Invoke();
        var originalSize=AppWindow.Size;
        var pages=Enumerable.Range(1,64).Select(i=>new Api.PageImage(i,$"galleries/901/{i}.png",128,128,$"galleries/901/{i}t.png")).ToArray();
        var book=new Api.Book(901,new("远山与海 · 第三卷","","远山与海 · 第三卷"),new(pages[0].Path),new(pages[0].Thumbnail),[],64,0,pages);
        var local=Path.Combine(checkRoot,"[NH-901] 海.cbz");
        using(var zip=System.IO.Compression.ZipFile.Open(local,System.IO.Compression.ZipArchiveMode.Create)){
            using(var cover=zip.CreateEntry("1.png").Open())await cover.WriteAsync(await SampleArt(1));
            using var data=zip.CreateEntry("metadata.json").Open();
            System.Text.Json.JsonSerializer.Serialize(data,book with{NumPages=1,Pages=[pages[0]],NumFavorites=71});
        }
        var testFolder=Path.Combine(checkRoot,"index-test");
        using(var index=new Library.LocalLibrary(testFolder)){
            var added=(await index.ImportAsync([local])).Entries.Single();
            check(added.SiteId==901 && index.Search().Single().Likes==71,"embedded ID and popularity");
            index.Associate(added,index.Cached(added.LocalKey) with{NumFavorites=84});
        }
        using(var index=new Library.LocalLibrary(testFolder)){
            var saved=index.Search().Single();
            check(saved.Likes==84 && index.Cached(saved.LocalKey).Id==901,"updated popularity and offline detail survive reopen");
            check(Library.LocalLibrary.Candidates("NH-22 [NH-33].cbz").Length==2,"ambiguous IDs remain separate");
        }
        var match=Path.Combine(checkRoot,"海岸 [NH-902].cbz");
        var ambiguous=Path.Combine(checkRoot,"NH-902 NH-903.cbz");
        using(var zip=System.IO.Compression.ZipFile.Open(match,System.IO.Compression.ZipArchiveMode.Create)){
            using var cover=zip.CreateEntry("1.png").Open();
            await cover.WriteAsync(await SampleArt(2));
        }
        File.Copy(match,ambiguous);
        var original=await File.ReadAllBytesAsync(match);
        await library.ImportAsync([local,match,ambiguous]);
        ShowList();
        await until(()=>matchingBooks==null);
        var ranked=Ordered(LocalBooks(""),1);
        check(ranked.Select(b=>b.Likes).SequenceEqual(new[]{120,71,-1}) && ranked[0].Author=="北川","automatic library match, popularity order and ambiguous last");
        var after=await File.ReadAllBytesAsync(match);
        check(original.SequenceEqual(after) && library.Cached(ranked[0].LocalKey).Id==902,"matched archive unchanged and offline data cached");
        var linked=results.Single(b=>b.LocalPath==match);
        await until(()=>Tile(Books,linked)!=null);
        Click((Button)Tile(Books,linked).Children[0]);
        await until(()=>current==linked && Poster.Source!=null && flightSource==null);
        check(readingView==null && Detail.Visibility==Visibility.Visible && current.Data.Id==902 && Number.Text.Contains("0902"),"library card opens corresponding cached detail before reading");
        Click(PrimaryRead);
        await until(()=>readingView!=null);
        check(current.LocalPath==match && readingView.Current==1,"local details read linked archive");
        CloseReader();
        Back();
        await until(()=>current==null && Detail.Visibility==Visibility.Collapsed);
        var card=online.Map(book.Summary);
        card.Data=book;
        ShowDetail(card,true,null,false,null,[]);
        await Shot("detail-actions",650);
        card.Labels=[new(100,"artist","北川"),new(101,"parody","远山"),new(102,"character","远山"),new(103,"category","画集"),new(104,"group","松风社"),..Enumerable.Range(1,36).Select(i=>new Api.Tag(i,"tag","旅行手记 "+i))];
        card.Author="北川";card.Update(nameof(Book.Author));
        card.LastPage=12;card.Furthest=20;
        ShowDetail(card,false,null,false,null,[]);
        await Shot("sample",360);
        var title=card.Title;
        card.Title=string.Concat(Enumerable.Repeat("漫长的海岸线和山间的小路 · ",16));card.Update(nameof(Book.Title));
        await Shot("long-title",180);
        check(DetailTitle.ActualHeight<82 && DetailTitle.MaxLines==2,"long title bounded");
        card.Title=title;card.Update(nameof(Book.Title));
        await BlurPrototype();
        foreach(var theme in new[]{ElementTheme.Light,ElementTheme.Dark}){
            Root.RequestedTheme=theme;
            foreach(var mode in Enum.GetValues<BackdropStyle>()){
                backdropStyle=mode;PaintDetail();
                await Shot($"compare-{theme}-{mode}",190);
            }
        }
        backdropStyle=BackdropStyle.Light;PaintDetail();
        check(Glow.Color.A>0 && Art.ImageSource!=null,"cover tint sampled and blur produced");
        AppWindow.ResizeClient(new(1920,1080));
        await Shot("native-1920",300);
        check(PreviewScroll.TransformToVisual(Detail).TransformPoint(default).Y+PreviewScroll.ActualHeight<=Detail.ActualHeight,"physical 1920x1080 strip fits");
        var tags=(TagPanel)((Grid)Tags.Children[3]).Children[1];
        var more=(Button)tags.Children.Last();
        check(Tags.Children.Count==5 && more.Visibility==Visibility.Visible && ReadingProgressBar.Value==18.75,"typed rows + overflow + real progress");
        await Film("switch-strip",()=>Click(NearPage),260);
        await until(()=>stripStart==12);
        check(Pages.Children.Count==8 && stripStart==12,"resume strip");
        await until(()=>Pages.Children.Cast<Button>().All(t=>((Image)((Grid)t.Content).Children[0]).Source!=null));
        await Shot("near",50);
        Click(NearPage);await until(()=>stripStart==1);
        check(Pages.Children.Cast<Button>().All(t=>((Image)((Grid)t.Content).Children[0]).Source!=null),"return to first eight reuses decoded pages");
        await Film("tags",()=>Click(more),310);
        check(tags.Children.All(t=>t.Visibility==Visibility.Visible),"show all tags");
        await Film("fold",()=>Click(more),270);
        foreach(var (w,h) in new[]{(2560,1400),(1920,1080),(1600,900),(1366,768),(1280,720),(800,760),(420,720)}){
            var scale=Root.XamlRoot.RasterizationScale;
            AppWindow.ResizeClient(new((int)(w*scale),(int)(h*scale)));
            await Shot($"size-{w}",240);
            if(w==2560)check(DetailContent.ActualWidth>2100 && Poster.ActualWidth>424 && Pages.Children[0].ActualSize.X>245 && PreviewScroll.ScrollableWidth<2,"4K detail grows beyond RC1 limits");
            if(w==1920)check(Poster.ActualWidth>290 && DetailContent.ActualWidth>1450 && PreviewScroll.ScrollableWidth<2,"wide detail and all eight previews");
            if(w>=1280)check(PreviewScroll.TransformToVisual(Detail).TransformPoint(default).Y+PreviewScroll.ActualHeight<=Detail.ActualHeight,$"strip fits {w} scale {Root.XamlRoot.RasterizationScale}");
        }
        AppWindow.Resize(originalSize);
        Root.RequestedTheme=ElementTheme.Default;
        card.LastPage=card.Furthest=0;card.Labels=[];
        ShowDetail(card,false,null,false,null,[]);
        await Task.Delay(270);
        var actions=(TagPanel)PrimaryRead.Parent;
        check(actions.Children.Count==4 && actions.Children.Cast<Button>().All(b=>b.IsEnabled && b.ActualWidth>0)
            && actions.ActualWidth>=actions.Children.Sum(b=>b.ActualSize.X)+18 && actions.TransformToVisual(Meta).TransformPoint(default).Y>=Meta.Children[0].ActualSize.Y,"four actions below title");
        check(PreviewScroll.Visibility==Visibility.Visible && Pages.Children.Count==8 && ExpandPages.Content as string=="展开全部","initial eight pages");
        check(!card.WebConfirmed && DetailHeart.Opacity<1,"unconfirmed favorite separate from site count");
        manager.Submit([new DownloadRequest(card.Id,card.Title,card.FileName,card.Pages,false,card.Author)]);
        var job=manager.Find(card.Id);
        TaskState();
        check(DownloadLabel.Text=="继续下载","paused job");
        job.State=Phase.Running;job.Done=32;TaskState();
        check(DownloadLabel.Text=="50%","running progress");
        job.State=Phase.Failed;await until(()=>DownloadLabel.Text=="重试");
        var downloaded=Path.Combine(checkRoot,"NH-901.cbz");
        var pageBytes=await SampleArt(3);
        using(var zip=System.IO.Compression.ZipFile.Open(downloaded,System.IO.Compression.ZipArchiveMode.Create)){
            foreach(var page in pages){
                using var entry=zip.CreateEntry(page.Number+".png").Open();
                await entry.WriteAsync(pageBytes);
            }
        }
        var indexed=await library.AddDownloadAsync(downloaded,book,session.Token);
        job.State=Phase.Completed;job.File=downloaded;job.Metadata=book;job.Indexed=true;TaskState();
        check(DownloadLabel.Text=="打开本地","completed file");
        card.LastPage=17;card.Furthest=33;Details();
        var requests=fullRequests;
        Click(PrimaryRead);
        await until(()=>readingView?.Current==17 && history.Contains(card));
        check(fullRequests==requests && ReadLabel.Text=="继续阅读","download resumes online edition at 17 without web pages");
        readingView.Jump(64);
        await until(()=>card.LastPage==64);
        CloseReader();
        check(ReadLabel.Text=="重新阅读","download completion returns to detail");
        Click(PrimaryRead);
        await until(()=>readingView?.Current==1 && card.LastPage==1);
        CloseReader();
        check(fullRequests==requests && card.Furthest==64 && !File.Exists(ProgressPath(indexed.LocalKey)),"restart at one keeps furthest and separate archive progress");
        check(ReadLabel.Text=="继续阅读","reread is resumable even with a completed history");
        Click(PrimaryRead);
        await until(()=>readingView?.Current==1);
        readingView.Jump(8);
        await until(()=>card.LastPage==8);
        CloseReader();
        check(card.Caption.StartsWith("继续阅读") && ReadLabel.Text=="继续阅读","reread card and detail agree");
        Click(DetailDownload);
        await until(()=>readingView?.Current==8);
        check(!File.Exists(ProgressPath(indexed.LocalKey)) && fullRequests==requests,"local button shares edition without web fallback");
        CloseReader();
        Click(PrimaryRead);
        await until(()=>readingView?.Current==8);
        check(fullRequests==requests && card.Furthest==64,"download resumes reread at 8, not 1 or 64");
        CloseReader();
        OpenOutput(downloaded);
        await until(()=>readingView?.Current==8);
        check(readingView.SavedPath==ProgressPath(card.Edition) && fullRequests==requests,"download list uses the same indexed edition");
        CloseReader();
        job.File=local+".absent";TaskState();
        check(DownloadLabel.Text=="文件不可用","missing file");
        manager.Change(Phase.Removing,[job]);TaskState();
        check(DownloadLabel.Text=="下载","removed job clears detail");
        card.LastPage=card.Furthest=64;Details();
        check(ReadLabel.Text=="重新阅读","finished");
        card.LastPage=card.Furthest=0;Details();
        var heart=(Button)actions.Children[1];
        Click(heart);
        await until(()=>card.Favorite && !editingFavorites);
        await Shot("detail-favorite",200);
        Click(heart);
        await until(()=>!card.Favorite && !editingFavorites);
        check(((FontIcon)heart.Content).Glyph==card.Glyph,"favorite toggle and restore");
        await Film("expand",()=>Click(ExpandPages),320);
        await until(()=>AllPages.TryGetElement(9)!=null);
        await Shot("detail-expanded",1150);
        check(AllPages.ItemsSourceView.Count==64 && ExpandPages.Content as string=="收起","expand 64 pages");
        Click(ExpandPages);
        await until(()=>AllPages.Visibility==Visibility.Collapsed);
        await Shot("detail-collapsed",300);
        check(PreviewScroll.Visibility==Visibility.Visible && ExpandPages.Content as string=="展开全部","collapse restores strip");
        Click(ExpandPages);
        await until(()=>AllPages.Visibility==Visibility.Visible && Detail.ScrollableHeight>=860);
        await Film("mini",()=>Detail.ChangeView(null,860,null,true),280);
        check(Mini.Visibility==Visibility.Visible,"mini appears");
        await until(()=>Math.Abs(Detail.VerticalOffset-860)<1 && AllPages.TryGetElement(32)!=null);
        await until(()=>Enumerable.Range(27,36).All(i=>AllPages.TryGetElement(i) is Button b && ((Image)((Grid)b.Content).Children[0]).Source!=null));
        await Shot("detail-target",200);
        var offset=Detail.VerticalOffset;
        var tile=(Button)AllPages.TryGetElement(32);
        var y=tile.TransformToVisual(Detail).TransformPoint(default).Y;
        check(y>=0 && y<Detail.ActualHeight && ((Image)((Grid)tile.Content).Children[0]).Source!=null,"page 33 visible");
        Click(tile);
        await until(()=>readingView?.Current==33);
        await Shot("detail-reader",450);
        check(readingView.Current==33,"jump to page 33");
        await Film("readerBack",()=>{for(int i=0;i<2 && readingView!=null;i++)readingView.Command(Windows.System.VirtualKey.Escape);},330);
        await Shot("detail-return",450);
        check(readingView==null && current==card && ReadLabel.Text=="继续阅读","return to same work");
        check(AllPages.Visibility==Visibility.Visible && Math.Abs(Detail.VerticalOffset-offset)<1,$"return offset {offset} -> {Detail.VerticalOffset}");
        await Film("mini-out",()=>Detail.ChangeView(null,0,null,true),270);
        await until(()=>Detail.VerticalOffset==0 && Mini.Visibility==Visibility.Collapsed);
        Click(PrimaryRead);
        await until(()=>readingView?.Current==33);
        check(card.LastPage==33,"primary action resumes page 33");
        CloseReader();
        AppWindow.ResizeClient(new((int)(420*Root.XamlRoot.RasterizationScale),(int)(720*Root.XamlRoot.RasterizationScale)));
        await Shot("detail-small",600);
        check(actions.Children.Cast<Button>().All(b=>b.TransformToVisual(Detail).TransformPoint(default).X+b.ActualWidth<=Detail.ActualWidth),"420 DIP actions fit");
    }
}
