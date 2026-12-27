using NativeShelf.Bookshelf;
using NativeShelf.Core;
using NativeShelf.UI;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;

namespace NativeChecks;

internal static partial class Program
{
    static async Task ControlLayout(int? appearance=null, bool dark=false)
    {
        string root=Fresh();
        var source=new ReviewSource{DelayMs=1};
        if(appearance.HasValue)source.Favorites.UnionWith(Enumerable.Range(820001,44));
        var wire=new ReviewWire(source);
        var desk=new Shelf(root,wire,true);
        var db=desk.Books;
        if(appearance is int style) { db.Appearance=style; db.Theme=dark?0:1; }
        db.Covers=appearance.HasValue;
        db.Naming.ManualOrder=true;
        foreach(int id in Enumerable.Range(820001,58))
        {
            var sample=ReviewSource.Sample(id);
            bool longName=!appearance.HasValue || id%6==0;
            db.Items[id]=Example(id,longName ? "山海观测日记 第"+(id-820000)+"话 · 长标题布局与文件名预览检查" : sample.EnglishTitle,"远山");
            if(appearance.HasValue) db.Items[id].Cover=sample.Thumbnail;
        }
        db.Favorites=Enumerable.Range(820001,44).ToList();
        db.Pick=Enumerable.Range(820007,13).ToList();
        db.Queue=Enumerable.Range(820029,30).ToList();
        db.Errors[820029]="已暂停，保留完整缓存页";
        db.History.Add(new(820001,"云海备忘录.cbz","官网整包",DateTimeOffset.Now,1234567));
        var shell=Offscreen(new Session(desk,wire,true),new(Area.Queue));
        int inspected=0;
        HashSet<string> problems=[];
        void Inspect(FrameworkElement region,string title)
        {
            shell.UpdateLayout();
            var viewport=shell.Layout;
            string LabelOf(FrameworkElement item)=>(item.ToolTip as string??(item as ContentControl)?.Content as string??
                Children<TextBlock>(item).FirstOrDefault()?.Text??item.GetType().Name).Split('\n')[0];
            foreach(var item in Children<Control>(region).Where(c=>c.IsVisible && c.IsHitTestVisible && c.IsEnabled &&
                c is Button or CheckBox or ComboBox or TextBoxBase or PasswordBox or Slider))
            {
                var point=item.TranslatePoint(new Point(item.ActualWidth/2,item.ActualHeight/2),viewport);
                bool scrolled=false,scrollable=false;
                for(DependencyObject? p=VisualTreeHelper.GetParent(item);p!=null;p=VisualTreeHelper.GetParent(p))
                {
                    if(p is ScrollContentPresenter port)
                    {
                        scrollable|=port.CanVerticallyScroll || port.ExtentHeight>port.ViewportHeight;
                        var local=viewport.TranslatePoint(point,port);
                        if(local.Y<0 || local.Y>=port.ActualHeight) {scrolled=true;break;}
                    }
                }
                if(scrolled)continue;
                inspected++;
                var hit=viewport.InputHitTest(point) as DependencyObject;
                var rect=new Rect(item.TranslatePoint(new Point(),viewport),item.RenderSize);
                if(rect.Left< -1 || rect.Right>viewport.ActualWidth+1 || !scrollable && (rect.Top< -1 || rect.Bottom>viewport.ActualHeight+1) ||
                    rect.Width<8 || rect.Height<8 || hit==null || hit!=item && !item.IsAncestorOf(hit))
                {
                    problems.Add($"{title} {shell.Width}x{shell.Height} {LabelOf(item)} {rect} hits {hit?.GetType().Name}");
                }
            }
        }
        try
        {
            shell.Show();await shell.Ready;
            if (appearance.HasValue) Check(Design.StyleId==appearance && Elements.IsDark==dark,"layout uses requested style and brightness");
            foreach(var (w,h) in new[]{(850,560),(1000,615),(1080,655),(1336,852)})
            {
                shell.Width=w;shell.Height=h;
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                foreach(var area in new[]{ Area.Queue,Area.DownloadLog,Area.Selected,Area.Collection,Area.Archive,Area.VisitLog,
                    Area.Advanced,Area.Management,Area.Explore,Area.Latest,Area.Favorites,Area.History,Area.Saved,Area.Index,
                    Area.Detail,Area.Following,Area.Completion,Area.Series,Area.Mobile,Area.Settings,Area.Reader })
                {
                    await OpenRoute(shell,area,area is Area.Detail or Area.Reader or Area.Series?820003:0);
                    if(area==Area.Mobile&&shell.Mobile==null)
                        await shell.SwitchMobile(NativeShelf.Mobile.LanInterface.Available().Single(n=>n.Address.Equals(System.Net.IPAddress.Loopback)),0);
                    if(area==Area.Settings)Click(Command(shell.Body,"展开联网控制"));
                    await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                    int before=inspected;
                    Inspect(shell.Layout,area.ToString());
                    if(w==850 && area is Area.Queue or Area.Advanced or Area.Reader or Area.Detail or Area.Management or Area.Collection)
                        if (!appearance.HasValue) await Snapshot(shell,"audit-"+area);
                    if (appearance.HasValue && w==1336 && area is Area.Queue or Area.Collection or Area.Reader or Area.Explore or Area.Detail)
                    {
                        if(area==Area.Reader)await Until(()=>shell.Reader?.Displayed==true);
                        await Task.Delay(330);
                        await Snapshot(shell,"design-"+appearance+"-"+area+"-"+(dark?"dark":"light"));
                    }
                    if(area==Area.Queue)
                    {
                        var counts=Children<TextBlock>(desk).Single(t=>t.IsVisible&&
                            (t.ToolTip as string)?.StartsWith("待处理 30 本")==true);
                        var measure=Elements.Label(counts.Text,counts.FontSize);
                        measure.FontFamily=counts.FontFamily;
                        measure.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
                        Check(counts.Text.Contains("失败 1")&&measure.DesiredSize.Width<=counts.ActualWidth+1&&
                            Command(desk,"下载诊断").IsVisible&&Command(desk,"重试失败").IsVisible,
                            $"queue shows pending and failed counts alongside diagnostics and retry at {w}x{h}");
                        Click(Command(desk,"查看下载详情"));
                        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                        Inspect(desk.shade,"queue detail");
                        Click(Command(desk,"关闭   Esc"));
                        Click(Command(desk,"下载诊断"));
                        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                        Inspect(desk.shade,"CBZ diagnostics");
                        Click(Command(desk,"关闭   Esc"));
                        if(appearance.HasValue && w is 850 or 1336)
                        {
                            var tiles=desk.CurrentTiles!;
                            var viewer=Children<ScrollViewer>(desk).Single(v=>v.IsVisible&&v.Content==tiles);
                            double offset=tiles.RowTop(5)+7;
                            viewer.ScrollToVerticalOffset(offset);
                            await Until(()=>viewer.VerticalOffset==offset && tiles.Realized.ContainsKey(6));
                            var beforeDrop=db.Queue.ToArray();
                            var gesture=desk.QueueGesture!;
                            Point At(int index,int dy)=>new(22,tiles.RowTop(index)+tiles.Realized[index].Height/2-viewer.VerticalOffset+dy);
                            bool Drag(int i,int j,int dy)=>
                                gesture.Begin(Children<TextBlock>(tiles.Realized[i]).First(),At(i,0)) &&
                                gesture.Move(At(j,dy)) && gesture.Drop(At(j,dy));
                            Check(Drag(5,6,1) && db.Queue[6]==beforeDrop[5] && db.Queue[5]==beforeDrop[6],
                                $"queue inserts below the visible midpoint at +1 px, style {appearance}, width {w}");
                            await Until(()=>tiles.Realized.ContainsKey(5)&&tiles.Realized.ContainsKey(6));
                            Check(Drag(6,5,-1) && db.Queue.SequenceEqual(beforeDrop) && viewer.VerticalOffset==offset,
                                $"queue inserts above at -1 px and preserves order and scroll, style {appearance}, width {w}");
                            viewer.ScrollToTop();
                            await Until(()=>viewer.VerticalOffset==0);
                        }
                    }
                    if(area is Area.Settings or Area.Management or Area.Detail or Area.Mobile)
                    {
                        var viewer=Children<ScrollViewer>(shell.Main).FirstOrDefault(v=>v.IsVisible && v.ScrollableHeight>0 && v.ViewportHeight>70);
                        if(viewer!=null)for(double y=0;y<viewer.ScrollableHeight && y<7000;)
                        {
                            y=Math.Min(viewer.ScrollableHeight,y+viewer.ViewportHeight*.8);
                            viewer.ScrollToVerticalOffset(y);
                            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                            Inspect(viewer,area+" scrolled");
                        }
                    }
                    Check(inspected>before+2,$"{w}x{h} {area} · {inspected-before} on-screen input targets");
                }
            }
            shell.Close();
            // Keep the mock HTTP transport but exercise the production panels
            // for credentials, appearance, server hold and cache progress.
            var accountRoot=Path.Combine(root,"mock-profile");
            wire=new ReviewWire(new ReviewSource{DelayMs=2});
            desk=new Shelf(accountRoot,wire);
            desk.SetKey("preview-only");
            db=desk.Books;db.Covers=false;db.AutoCache=false;
            if(appearance is int pick){db.Appearance=pick;db.Theme=dark?0:1;}
            db.Queue=Enumerable.Range(820021,11).ToList();
            db.Pick=Enumerable.Range(830001,1500).ToList();
            db.Errors[820021]="无法取得整包 · 请等待服务器允许后重试";
            db.Naming.ManualOrder=true;
            shell=Offscreen(new Session(desk,wire),new(Area.Settings));
            shell.Width=850;shell.Height=560;shell.Show();await shell.Ready;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Inspect(shell.Layout,"credentials");
            Check(Children<PasswordBox>(shell.Body).Any(p=>p.IsVisible&&p.ActualWidth>185) &&
                  Command(shell.Body,"验证并保存").IsVisible&&Command(shell.Body,"清除密钥").IsVisible,"account input, replace and clear fit the minimum window");
            await OpenRoute(shell,Area.Management);
            Inspect(shell.Layout,"storage");
            Children<ComboBox>(desk).Single(b=>b.IsVisible&&b.Items.Contains("深色")).SelectedIndex=0;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            await OpenRoute(shell,Area.Settings);
            Click(Command(shell.Body,"跳到联网控制"));
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Inspect(shell.Layout,"network-dark");
            Check(Elements.IsDark && Buttons(shell.Body,"在线阅读 · ").Any(),"dark network preferences respond at minimum width");
            if(!appearance.HasValue)await Snapshot(shell,"network-dark");
            void Flip(string title)=>Click(Command(shell.Body,title+" ·"));
            Flip("文件下载");Flip("作品详情");Flip("关注作者");Flip("封面与缩略图");
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Check(Buttons(shell.Body,"官网整包下载 · 已保留开启 · 需文件下载").Any() &&
                Buttons(shell.Body,"逐页续传 · 已保留开启 · 需文件下载").Any() &&
                Buttons(shell.Body,"悬停自动轮换 · 已保留开启 · 仅用缓存").Any() &&
                Buttons(shell.Body,"随机一本 · 已保留开启 · 需作品详情").Any() &&
                Buttons(shell.Body,"自动检查作者 · 已保留开启 · 需关注作者").Any(),
                "dependency hints keep user choices without implying network access");
            Inspect(shell.Layout,"blocked switches");
            Command(shell.Body,"逐页续传 ·").BringIntoView();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Inspect(shell.Layout,"blocked downloads");
            if(!appearance.HasValue)await Snapshot(shell,"network-blocked");
            Flip("离线模式");
            Check(Buttons(shell.Body,"收藏与取消收藏 · 已保留开启 · 离线中").Any()&&desk.Settings.Offline,
                "offline status overrides individual permissions without erasing them");
            Flip("离线模式");Flip("文件下载");Flip("作品详情");Flip("关注作者");Flip("封面与缩略图");
            Check(Buttons(shell.Body,"逐页续传 · 已开启").Any() && Buttons(shell.Body,"自动检查作者 · 已开启").Any() &&
                  !desk.Settings.Offline&&!desk.Disabled(Feature.Favorite),"reactivation restores the saved permissions in the same controls");
            Flip("实时收藏列表");
            Check(desk.Disabled(Feature.LiveFavorites),"disable automatic requests when inspecting offline collection controls");
            foreach(var area in new[]{Area.Queue,Area.Collection,Area.Selected,Area.Advanced,Area.Management})
            {
                await OpenRoute(shell,area);
                desk.taskStatus.Visibility=desk.cachePanel.Visibility=desk.retryNow.Visibility=Visibility.Visible;
                desk.queueStatus.Text="#820023  ·  官网 CBZ  ·  1280.55 MB   50.25 MB/s    92%";
                desk.cacheStatus.Text="标签批次 123456 / 300000 · 等待前台任务";
                desk.activity.Text="正在申请官网整包，保留已缓存的完整页面";
                desk.cacheToggle.Content="继续缓存";desk.retryNow.Content="等待服务器";
                shell.SetTransfer(820023,"1234 / 2345");
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Inspect(shell.Layout,"busy-"+area);
                Console.WriteLine($"WIDTH {area} activity={desk.activity.ActualWidth:F0}, search={shell.SearchBox.ActualWidth:F0}");
                Check(desk.activity.ActualWidth>=85 && shell.SearchBox.ActualWidth>75,
                    area+" keeps space for activity text and search with a long queue and cache progress");
                if(area==Area.Queue&&!appearance.HasValue)await Snapshot(shell,"queue-dark-busy");
            }
            Check(wire.Calls.IsEmpty,"production control audit uses only mock credentials with no network operations");
            Console.WriteLine($"INSPECTED {inspected} visible controls, {problems.Count} layout issues");
            foreach(var failure in problems)Console.WriteLine("HIT "+failure);
            Check(problems.Count==0,"visible controls stay in bounds and receive hits at their centers");
        }
        finally{if(shell.IsVisible)shell.Close();await Task.Delay(120);Directory.Delete(root,true);}
    }
}
