using System.Windows.Threading;
using static NativeShelf.UI.Elements;

namespace NativeShelf.UI;

public partial class Shell
{
    internal sealed partial class ReaderView
    {
        ImageSource? lastImage;
        bool adjustingPages;
        // Keep at most one already-started online request through a quick
        // reversal. Pages still in their debounce delay are cancelled normally.
        (int Number,Sheet Sheet)? pendingTurn;
        readonly DispatcherTimer grace=new(){Interval=TimeSpan.FromMilliseconds(1200)};
        void DropPending()
        {
            grace.Stop();
            pendingTurn?.Sheet.Dispose();
            pendingTurn=null;
        }
        public int ConfirmedPage => place.Route.Page;
        sealed class Sheet(CancellationToken life) : IDisposable
        {
            public readonly CancellationTokenSource Stop = CancellationTokenSource.CreateLinkedTokenSource(life);
            public bool Fetching;
            public readonly Grid Host = new() { Background = Paint("#23262E") };
            public readonly Image Image = new() { Stretch = Stretch.Uniform };
            public void Dispose() { Stop.Cancel(); Stop.Dispose(); Image.Source = null; }
        }
        void Rebuild(bool keep)
        {
            if (ct.IsCancellationRequested) return;
            double vw = viewer.ActualWidth, vh = viewer.ActualHeight;
            if (vw <= 1 || vh <= 1) return;
            staging = true;
            double fraction = keep && heights.Length >= Page && heights[Page - 1] > 0 ?
                Math.Clamp((viewer.VerticalOffset - tops[Page - 1]) / heights[Page - 1], 0, .95) : 0;
            int length = Strip ? Total : Math.Min(Total - Page + 1, Step);
            widths = new double[Total]; heights = new double[Total]; tops = new double[Total];
            int start = Strip ? 0 : Page - 1;
            double maxWidth = vw, maxHeight = vh;
            double gap = 4;
            double y = 0;
            for (int i = start; i < start + length; i++)
            {
                var p = book.Pages[i];
                double ratio = p.Width > 0 && p.Height > 0 ? Math.Clamp((double)p.Height / p.Width, .1, 12) : 1.4;
                double fitW = Strip ? vw : ((vw - (length - 1) * gap) / length);
                double w = pref.FitWidth ? fitW : Math.Min(fitW, vh / ratio);
                widths[i] = Math.Max(1, Math.Round(w * place.Zoom));
                heights[i] = Math.Max(1, Math.Round(widths[i] * ratio));
                if (Strip)
                {
                    tops[i] = y;
                    y += heights[i] + gap;
                    maxWidth = Math.Max(maxWidth, widths[i]);
                }
                maxHeight = Math.Max(maxHeight, heights[i]);
            }
            if (Strip) maxHeight = Math.Max(vh, y - gap);
            else
            {
                maxWidth = Math.Max(vw, widths[start] + (length == 1 ? 0 : gap + widths[start + 1]));
                for (int i = start; i < start + length; i++) tops[i] = Math.Floor((maxHeight - heights[i]) / 2);
            }
            pages.Width = maxWidth; pages.Height = maxHeight;
            zoomLabel.Content = Label(Math.Round(place.Zoom * 100) + "%", 13, Dim, true);
            Position(tops[Page - 1] + fraction * heights[Page - 1], true);
        }
        void Position(double offset, bool center)
        {
            int token = ++revision; staging = true;
            if (center) viewer.ScrollToHorizontalOffset(Math.Max(0, pages.Width - viewer.ActualWidth) / 2);
            viewer.ScrollToVerticalOffset(Strip ? offset : Math.Max(0, offset - tops[Page - 1]));
            ShowRange(true);
            viewer.Dispatcher.InvokeAsync(() =>
            {
                if (ct.IsCancellationRequested || token != revision) return;
                staging = false;
                if (Strip) ShowRange();
            }, DispatcherPriority.ContextIdle);
        }
        void ShowRange(bool explicitPage = false)
        {
            if (ct.IsCancellationRequested || tops.Length == 0) return;
            if (Strip && !explicitPage)
            {
                double anchor = viewer.VerticalOffset + Math.Min(viewer.ActualHeight * .3, 160);
                var j = Array.BinarySearch(tops, anchor);
                Page = Math.Clamp(j < 0 ? ~j : j + 1, 1, Total);
                if (viewer.ScrollableHeight > 1 && viewer.VerticalOffset >= viewer.ScrollableHeight - 1) Page = Total;
            }
            int first = Page, last = Math.Min(Total, Page + Step - 1);
            if (Strip)
            {
                double top=explicitPage?tops[Page-1]:viewer.VerticalOffset;
                while(first>1&&tops[first-1]>top)first--;
                var bottom = (explicitPage ? tops[Page - 1] : viewer.VerticalOffset) + viewer.ActualHeight;
                while (last < Total && tops[last] < bottom && last < Page + 8) last++;
                // ZIP directories contain no image dimensions. Measure the
                // neighboring local sheets before they enter the viewport.
                if(place.Route.LocalCopy&&pref.Preload)
                {
                    first=Math.Max(1,first-pref.PreloadPages);
                    last=Math.Min(Total,last+pref.PreloadPages);
                }
            }
            if(pendingTurn is {} pending&&pending.Number>=first&&pending.Number<=last)
            {
                grace.Stop();pendingTurn=null;
                shown.Add(pending.Number,pending.Sheet);
                pages.Put(pending.Sheet.Host);
            }
            foreach (int n in shown.Keys.Where(k => k < first || k > last).ToArray())
            {
                var old = shown[n];
                pages.Children.Remove(old.Host); shown.Remove(n);
                if(old.Fetching&&!place.Route.LocalCopy)
                {
                    DropPending();
                    pendingTurn=(n,old);grace.Start();
                }
                else old.Dispose();
            }
            for (int n = Page; n <= last; n++) PlaceSheet(n);
            for (int n = Page - 1; n >= first; n--) PlaceSheet(n);
            UpdatePosition();
            WarmRange(first,last);
        }
        void PlaceSheet(int n)
        {
            int i = n - 1;
            if (!shown.TryGetValue(n, out var sheet))
            {
                sheet = shown[n] = new Sheet(ct);
                pages.Put(sheet.Host); sheet.Host.Put(sheet.Image);
                RenderOptions.SetBitmapScalingMode(sheet.Image, BitmapScalingMode.HighQuality);
                _ = LoadPage(n, sheet);
            }
            sheet.Host.Width = widths[i]; sheet.Host.Height = heights[i];
            Canvas.SetTop(sheet.Host, tops[i]);
            double left = (pages.Width - widths[i]) / 2;
            if (Spread && Page < Total)
            {
                left = (pages.Width - widths[Page - 1] - widths[Page] - 4) / 2;
                if ((n != Page) != pref.RightToLeft) left += 4 + widths[pref.RightToLeft ? Page : Page - 1];
            }
            Canvas.SetLeft(sheet.Host, Math.Floor(left));
        }
        async Task LoadPage(int n, Sheet sheet)
        {
            var token = sheet.Stop.Token;
            Image? placeholder = null;
            if (!Strip && !Spread && lastImage != null)
            {
                placeholder = sheet.Host.Put(new Image { Source = lastImage, Opacity = .42, Stretch = Stretch.Uniform, IsHitTestVisible = false });
            }
            var status = sheet.Host.Put(Label("正在加载第 " + n + " 页…", 13, Dim));
            status.HorizontalAlignment = HorizontalAlignment.Center;
            status.Padding = new Thickness(10, 6, 10, 6);
            status.Background = Paint("#DF20232C");
            try
            {
                var page = book.Pages[n - 1];
                if (!Packages.IsPackage(page.Path) && !pictures.Cached(page.Path) && !warming.ContainsKey(n))
                    await Task.Delay(32, token);
                BitmapSource picture;
                for (int attempt = 0; ; attempt++)
                {
                    try
                    {
                        sheet.Fetching=true;
                        picture = await pictures.Get(page.Path, false, 2800, token);
                        break;
                    }
                    catch (UserError error) when (error.Kind == ErrorKind.Limited && attempt == 0)
                    {
                        sheet.Fetching=false;
                        while (shell.Api.Http.Rates.Remaining is var hold && hold > TimeSpan.Zero)
                        {
                            status.Text = $"官网限流 · {Math.Ceiling(hold.TotalSeconds)} 秒后重试第 {n} 页";
                            await Task.Delay(TimeSpan.FromMilliseconds(Math.Clamp(hold.TotalMilliseconds, 10, 1000)), token);
                        }
                        status.Text = $"正在重试第 {n} 页…";
                    }
                }
                token.ThrowIfCancellationRequested();
                sheet.Image.Source = picture;
                if (page.Width == 0 && Packages.IsPackage(page.Path))
                {
                    // Local archives have no dimensions in the ZIP directory. Measure only the
                    // visible pages. Reflow a mixed portrait/landscape spread once per frame.
                    book.Pages[n - 1] = page with { Width = picture.PixelWidth, Height = picture.PixelHeight };
                    if (!adjustingPages)
                    {
                        adjustingPages = true;
                        _ = viewer.Dispatcher.InvokeAsync(() =>
                        {
                            adjustingPages = false;
                            if (!ct.IsCancellationRequested) Rebuild(true);
                        }, DispatcherPriority.Render);
                    }
                }
                if (n == Page) UpdatePosition();
            }
            catch (Exception e)
            {
                if (token.IsCancellationRequested) return;
                var line = sheet.Host.Put(new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
                line.Put(Label($"第 {n} 页  ·  " + UserError.Explain(e), 13, Dim, false, true).Gap(14, 0, 14, 12));
                var retry = line.Put(ActionButton("重试", () => { sheet.Host.Children.Remove(line); _ = LoadPage(n, sheet); }, "reload"));
                retry.HorizontalAlignment = HorizontalAlignment.Center;
            }
            finally
            {
                sheet.Fetching=false;
                sheet.Host.Children.Remove(status);
                if (placeholder != null) sheet.Host.Children.Remove(placeholder);
            }
        }
        void UpdatePosition()
        {
            updating = true;
            counter.Text = Spread && Page < Total ? $"{Page}–{Page+1}  /  {Total}" : $"{Page}  /  {Total}";
            if (!slider.IsMouseCaptureWithin) slider.Value = Page;
            if (!jump.IsKeyboardFocusWithin && !slider.IsMouseCaptureWithin) jump.Text = Page.ToString();
            prev.IsEnabled = Direction == 1 ? Page > 1 : Page + Step <= Total;
            next.IsEnabled = Direction == 1 ? Page + Step <= Total : Page > 1;
            updating = false;
            if (Displayed)
            {
                place.Route = place.Route with { Page = Page };
                lastImage = shown[Page].Image.Source;
            }
            if (Displayed)
            {
                progressTimer.Stop();
                progressTimer.Start();
            }
        }
        void Record()
        {
            try { shell.Store.Visit(place.Route.LocalCopy ? shell.Store.Find(book.Id)?.Card ?? book.Summary : book.Summary, ConfirmedPage); lastVisited = ConfirmedPage; }
            catch (Exception e) { shell.Note("进度没有保存 · " + UserError.Explain(e)); }
        }
        void Commit()
        {
            if (ct.IsCancellationRequested || lastImage == null) return;
            if (lastVisited != ConfirmedPage) Record();
        }

        // Reuse in-flight pages across turns. Pictures owns the bounded LRU,
        // including pages that have just scrolled out of the viewport.
        int warmFirst,warmLast,warmRadius;
        internal static (int Before,int After) WarmDistances(int radius,bool local,bool reverse)
        {
            // A 180 MiB cache holds only five 4K BGRA pages. Retain a quick
            // reversal without evicting and decoding the same pages again.
            int trailing=local?Math.Min(1,radius):radius;
            return reverse?(radius,trailing):(trailing,radius);
        }
        void WarmRange(int first,int last)
        {
            int radius=pref.Preload&&!(Strip&&place.Route.LocalCopy)?pref.PreloadPages:0;
            if(first==warmFirst&&last==warmLast&&radius==warmRadius)return;
            warmRadius=radius;
            bool reverse=first<warmFirst;
            var (before,after)=WarmDistances(radius,place.Route.LocalCopy,reverse);
            warmFirst=first;warmLast=last;
            foreach(var (n,stop) in warming.ToArray())
                if(n<first-before||n>last+after)
                {
                    warming.Remove(n);
                    stop.Cancel();
                }
            void Queue(int n)
            {
                if(n<1||n>Total||pendingTurn?.Number==n||warming.ContainsKey(n))return;
                var stop=CancellationTokenSource.CreateLinkedTokenSource(ct);
                warming.Add(n,stop);
                _=Warm(n,stop);
            }
            for(int distance=1;distance<=radius;distance++)
            {
                Queue(reverse?first-distance:last+distance);
                if(distance<=Math.Min(before,after))Queue(reverse?last+distance:first-distance);
            }
        }
        async Task Warm(int n,CancellationTokenSource stop)
        {
            try
            {
                string path=book.Pages[n-1].Path;
                await Task.Delay(place.Route.LocalCopy&&Packages.IsPackage(path)?1:70,stop.Token);
                if(!shown.ContainsKey(n))
                    await pictures.Prefetch(path,2800,stop.Token);
            }
            catch(OperationCanceledException) when(stop.IsCancellationRequested) { }
            finally
            {
                if(warming.GetValueOrDefault(n)==stop)warming.Remove(n);
                stop.Dispose();
            }
        }
    }
}
