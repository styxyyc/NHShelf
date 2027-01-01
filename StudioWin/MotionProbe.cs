using System;
using System.Diagnostics;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;

namespace Shelf;

public sealed partial class Main
{
    // Capture this window only, never the desktop. Timings are separate from the performance run.
    async Task Record()
    {
        string dir=Path.Combine(output,"frames");
        Directory.CreateDirectory(dir);
        await Task.Delay(850);
        var hwnd=WinRT.Interop.WindowNative.GetWindowHandle(this);
        int w=AppWindow.Size.Width,h=AppWindow.Size.Height;
        var watch=Stopwatch.StartNew();
        using var stop=new System.Threading.CancellationTokenSource();
        bool nav=Environment.GetCommandLineArgs().Contains("--navigation");
        var capture=Task.Run(async ()=>{
            while(!stop.IsCancellationRequested){
                var time=watch.ElapsedMilliseconds;
                var pixels=Capture(hwnd,w,h);
                await File.WriteAllBytesAsync(Path.Combine(dir,$"{time:D6}-{w}-{h}.bgra"),pixels);
                await Task.Delay((int)Math.Max(1,(nav?14:42)-(watch.ElapsedMilliseconds-time)));
            }
        });
        if(nav){
            await NavigationRun(watch);
            stop.Cancel();
            await capture;
            Root.RequestedTheme=ElementTheme.Dark;
            await Shot("brand-dark",350);
            return;
        }
        await Task.Delay(400);
        Move("探索");
        await Task.Delay(370);
        Back();
        await Task.Delay(370);
        var target=(Grid)Books.TryGetElement(1);
        Reveal(target,true);
        await Task.Delay(260);
        Love(target.Children[1],null);
        await Task.Delay(340);
        Reveal(target,false);
        Pick(target.Children[0],null);
        await Task.Delay(840);
        var similar=(System.Collections.Generic.List<Book>)Related.ItemsSource;
        File.WriteAllText(Path.Combine(output,"continuity.txt"),$"Related ready={similar.Count(b=>Picture(Tile(Related,b))?.Source!=null)} of {similar.Count}\n");
        if(Related.TryGetElement(0) is Grid other)Pick(other.Children[0],null);
        await Task.Delay(640);
        Back();
        await Task.Delay(550);
        Back();
        await Task.Delay(610);
        Pick(((Grid)Hot.TryGetElement(0)).Children[0],null);
        await Task.Delay(690);
        Back();
        await Task.Delay(480);
        for(int i=0;i<3;i++){
            Pick(((Grid)Books.TryGetElement(i)).Children[0],null);
            await Task.Delay(75);
            Back();
            await Task.Delay(95);
        }
        var third=(Grid)Books.TryGetElement(2);
        Scroll.ChangeView(null,Top(third,Scroll)+Scroll.VerticalOffset+50,null,true);
        await Task.Delay(300);
        third=Tile(Books,results[2]);
        var before=Top(third,Scroll);
        Pick(third.Children[0],null);
        await Task.Delay(390);
        Back();
        await Task.Delay(340);
        var after=Top(Tile(Books,results[2]),Scroll);
        File.AppendAllText(Path.Combine(output,"continuity.txt"),$"Partial id=3 y={before:F1}->{after:F1} detail={Detail.Visibility} historyDepth={trail.Count} listEnabled={Scroll.IsEnabled}");
        stop.Cancel();
        await capture;
        Scroll.ChangeView(null,3100,null,true);
        await Task.Delay(420);
        var book=results[viewport.Range().first+columns];
        var card=Tile(Books,book);
        double y=Top(card,Scroll);
        Pick(card.Children[0],null);
        await Task.Delay(280);
        AppWindow.Resize(new((int)(830*Scale),(int)(780*Scale)));
        await Task.Delay(400);
        Back();
        await Task.Delay(400);
        var found=Tile(Books,book);
        File.AppendAllText(Path.Combine(output,"continuity.txt"),$"\nResize id={book.Id} y={y:F1}->{(found==null?double.NaN:Top(found,Scroll)):F1} detail={Detail.Visibility} historyDepth={trail.Count}");
        await Shot("return-resized",0);
    }

    [System.Runtime.InteropServices.DllImport("user32",EntryPoint="SendMessageW")]
    static extern nint WindowMessage(nint hwnd,uint message,nint parameter,nint data);
    async Task NavigationRun(Stopwatch watch)
    {
        var hwnd=WinRT.Interop.WindowNative.GetWindowHandle(this);
        var report=new System.Text.StringBuilder();
        report.AppendLine($"WM_GETICON small={WindowMessage(hwnd,0x7f,0,0)!=0} large={WindowMessage(hwnd,0x7f,1,0)!=0}");
        void Choose(string target){
            var item=Nav.MenuItems.OfType<NavigationViewItem>().Single(n=>n.Content.ToString()==target);
            Nav.SelectedItem=item;
            SelectPage(target);
        }
        var log=new System.Text.StringBuilder("ms,page,id,offset,count,visible,ready,empty,detail\n");
        void SampleFrame(object sender,object args){
            int shown=0,ready=0;
            foreach(var (el,i) in realized){
                double y=Top(el,Scroll);
                if(y>=Scroll.ViewportHeight || y+el.ActualSize.Y<=0)continue;
                shown++;
                if(i<results.Count && el is Grid g && g.DataContext==results[i] && Picture(g)?.Source!=null)ready++;
            }
            log.AppendLine($"{watch.ElapsedMilliseconds},{page},{current?.Id},{Scroll.VerticalOffset:F0},{results.Count},{shown},{ready},{Empty.Visibility},{Detail.Visibility}");
        }
        Microsoft.UI.Xaml.Media.CompositionTarget.Rendering+=SampleFrame;
        await Task.Delay(220);
        Scroll.ChangeView(null,2200,null,true);
        await Task.Delay(350);
        foreach(var target in new[]{"探索","收藏","历史","发现","探索","发现"}){
            Choose(target);
            await Task.Delay(360);
        }
        Pick(((Grid)Books.TryGetElement(1)).Children[0],null);
        await Task.Delay(420);
        var tag=(Button)((TagPanel)((Grid)Tags.Children[0]).Children[1]).Children[0];
        VisualStateManager.GoToState(tag,"PointerOver",false);
        await Shot("tag-hover",120);
        VisualStateManager.GoToState(tag,"Normal",false);
        report.AppendLine($"Tag {tag.Content} {tag.ActualWidth}x{tag.ActualHeight} keyboard={tag.Focus(FocusState.Keyboard)}");
        await Shot("tag-focus",180);
        var peer=new ButtonAutomationPeer(tag);
        ((IInvokeProvider)peer.GetPattern(PatternInterface.Invoke)).Invoke();
        await Task.Delay(430);
        Back();
        await Task.Delay(360);
        Back();
        await Task.Delay(360);
        foreach(var target in new[]{"探索","收藏","历史","探索","发现"}){
            Choose(target);
            await Task.Delay(65);
        }
        await Task.Delay(380);
        Language.SelectedIndex=1;
        await Task.Delay(420);
        Language.SelectedIndex=0;
        await Task.Delay(420);
        Microsoft.UI.Xaml.Media.CompositionTarget.Rendering-=SampleFrame;
        File.WriteAllText(Path.Combine(output,"controls.txt"),report.ToString());
        File.WriteAllText(Path.Combine(output,"navigation.csv"),log.ToString());
    }

    async Task MotionProbe(double dpi)
    {
        Directory.CreateDirectory(output);
        var log=Path.Combine(output,"motion.txt");
        File.WriteAllText(log,$"Scale={dpi} Animations={preferences.AnimationsEnabled}\n");
        void Report(string step)=>File.AppendAllText(log,$"{step} y={Scroll.VerticalOffset:F1} range={viewport.Range()} opened={Book.Opened} hits={Book.Hits} merged={merged} discarded={discarded} entries={cache.Count} pixelsBytes={resident} peak={peakBytes} evicted={evicted} WS={Environment.WorkingSet}\n");
        await Task.Delay(650);
        Report("start");
        async Task Visit(Grid tile,string name)
        {
            var book=(Book)tile.DataContext;
            var sw=Stopwatch.StartNew();
            Pick(tile.Children[0],null);
            double opened=sw.Elapsed.TotalMilliseconds;
            var render=new TaskCompletionSource<double>();
            Frame(()=>render.SetResult(sw.Elapsed.TotalMilliseconds));
            var first=await render.Task;
            bool ready=Poster.Source!=null && current==book && PrimaryRead.IsEnabled;
            await Task.Delay(350);
            Report($"{name} id={book.Id} handler={opened:F2}ms rendering={first:F2}ms ready={ready} width={(Poster.Source as BitmapImage)?.DecodePixelWidth}");
        }
        await Visit((Grid)Hot.TryGetElement(0),"hot");
        Back();
        await Task.Delay(360);
        Report("hot-back");
        var second=(Grid)Books.TryGetElement(1);
        Reveal(second,true);
        Love(second.Children[1],null);
        QuickDownload(second.Children[2],null);
        Report($"book2-favorite={results[1].Favorite} queued={queue.Contains(results[1])}");
        await Visit(second,"latest");
        var parent=current;
        var other=(Grid)Related.TryGetElement(0);
        await Visit(other,"related");
        Back();
        await Task.Delay(350);
        Report($"nested-back={current==parent}");
        Author(null,null);
        await Task.Delay(220);
        bool byAuthor=results.Contains(parent) && query==parent.Author;
        Back();
        await Task.Delay(320);
        Report($"author-back={byAuthor && current==parent}");
        Move("搜索结果",parent.Tags[0]);
        await Task.Delay(220);
        bool byTag=results.Contains(parent);
        Back();
        await Task.Delay(320);
        Report($"tag-back={byTag && current==parent}");
        Back();
        await Task.Delay(380);
        for(int i=0;i<6;i++){
            Pick(((Grid)Books.TryGetElement(i)).Children[0],null);
            await Task.Delay(38);
            Back();
            await Task.Delay(22);
        }
        await Task.Delay(380);
        Report($"rapid-clean={current==null && Detail.Visibility==Visibility.Collapsed && trail.Count==0}");
        Move("搜索结果","星野");
        await Task.Delay(350);
        await Visit((Grid)Books.TryGetElement(2),"search");
        Back();
        await Task.Delay(350);
        Report($"query={query}");
        Back();
        await Task.Delay(350);
        for(int i=1;i<=44;i++){Scroll.ChangeView(null,i*340,null,true);await Task.Delay(53);}
        await Task.Delay(440);
        Report("forward");
        for(int i=43;i>=38;i--){Scroll.ChangeView(null,i*340,null,true);await Task.Delay(48);}
        await Task.Delay(420);
        Report("reverse");
        var original=results[viewport.Range().first+columns];
        var anchorTile=Tile(Books,original);
        var y=Top(anchorTile,Scroll);
        await Visit(anchorTile,"mid");
        Back();
        await Task.Delay(380);
        Report($"same id={original.Id} relative={y:F1}->{Top(Tile(Books,original),Scroll):F1}");
        await Visit(Tile(Books,original),"before_resize");
        AppWindow.Resize(new((int)(830*dpi),(int)(780*dpi)));
        await Task.Delay(650);
        Back();
        await Task.Delay(500);
        var restored=Tile(Books,original);
        Report($"resize id={original.Id} relative={y:F1}->{(restored==null?double.NaN:Top(restored,Scroll)):F1}");
        await Shot("return-resized",50);
        var check=Tile(Books,original);
        if(check!=null){
            Open(original,true,check);
            await Task.Delay(270);
            Nav.IsPaneOpen=true;
            size=204;
            ArrangeCards();
            await Task.Delay(460);
            Back();
            await Task.Delay(430);
            var large=Tile(Books,original);
            Report($"large id={original.Id} relative={y:F1}->{(large==null?double.NaN:Top(large,Scroll)):F1}");
            Nav.IsPaneOpen=false;
        }
        for(int i=0;i<42 && Scroll.VerticalOffset+1<Scroll.ScrollableHeight;i++){Scroll.ChangeView(null,Scroll.VerticalOffset+410,null,true);await Task.Delay(42);}
        await Task.Delay(450);
        Report("last");
    }
}
