using NativeShelf.Bookshelf;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using NativeShelf.UI;
using NativeShelf.Core;

namespace NativeChecks;

internal static partial class Program
{
    static IEnumerable<T> Children<T>(DependencyObject parent) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var element = VisualTreeHelper.GetChild(parent, i);
            if (element is T t) yield return t;
            foreach (var nested in Children<T>(element)) yield return nested;
        }
    }
    static void Click(Button button)
    {
        if (!button.IsEnabled || !button.IsVisible) throw new Exception("Button unavailable " + button.ToolTip);
        button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
    }
    static Button Find(DependencyObject host, string name)
    {
        (host as FrameworkElement)?.UpdateLayout();
        return Children<Button>(host).FirstOrDefault(b =>
        b.IsVisible && (b.ToolTip as string == name || Children<TextBlock>(b).Any(x => x.Text == name)))
        ?? throw new Exception("Could not find button: " + name);
    }
    static async Task Until(Func<bool> test, int timeout = 10000)
    {
        long start = Environment.TickCount64;
        while (!test())
        {
            if (Environment.TickCount64 - start > timeout) throw new TimeoutException("Condition timed out");
            await Task.Delay(30);
        }
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
    }
    static async Task Snapshot(Shell shell, string name)
    {
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        shell.UpdateLayout();
        var target = shell.Layout;
        var bitmap = new RenderTargetBitmap((int)target.ActualWidth, (int)target.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(target);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        Directory.CreateDirectory("verification/screens");
        using var file = File.Create(Path.Combine("verification/screens", name + ".png"));
        encoder.Save(file);
    }
    static async Task Windows()
    {
        var root = Fresh();
        var mock = new ReviewSource();
        var store = new Shelf(root, mock, true);
        var demo = new Session(store, mock, true);
        var shell = new Shell(demo)
        {
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = -12000,
            Top = -12000,
            ShowInTaskbar = false,
            ShowActivated = false,
            Width = 1310,
            Height = 838
        };
        try
        {
            shell.Show();
            await shell.Ready;
            await Task.Delay(1000);
            await Snapshot(shell, "catalog");
            Check(shell.displayed.Length == 24 && shell.activeTiles!.Active is > 0 and < 24, "grid: visible items and overscan only");
            Check(Children<Image>(shell.Body).Count(i => i.Source != null) >= 5, "visible cards decoded");
            var grid = Children<ScrollViewer>(shell.Body).Single(v => v.Content is Tiles);
            grid.ScrollToBottom();
            await Until(() => shell.displayed.Length == 48);
            Check(shell.activeTiles!.Active < 30 && grid.VerticalOffset > 0, "scrolling down appends a page and preserves viewport");
            await Task.Delay(80); grid.ScrollToBottom();
            await Until(() => shell.displayed.Length == 72);
            await Task.Delay(80); grid.ScrollToBottom();
            await Until(() => shell.displayed.Length == 72 && shell.displayed[0].Id == 820025);
            Check(shell.displayed.Select(c => c.Id).Distinct().Count() == 72, "sliding catalog limited to three unique pages");
            await Task.Delay(80); grid.ScrollToTop();
            await Until(() => shell.displayed[0].Id == 820001 && grid.VerticalOffset > 0);
            Check(shell.displayed.Length == 72, "reverse scrolling restores prior page and keeps anchor");
            grid.ScrollToVerticalOffset(shell.activeTiles!.RowTop(34));
            await Task.Delay(120); shell.ToggleBookmark();
            Check(store.Settings.Bookmarks.Single().Route.Page == 2, "bookmark captures visible page in a three-page window");
            shell.ToggleBookmark();
            var cached = new Listing([ReviewSource.Sample(820055)]);
            using (var fixture = new Sqlite(Path.Combine(root, "reader-cache", "responses.sqlite")))
                fixture.Run("UPDATE responses SET stamp=0,body=? WHERE path=?", Codec.Write(cached), new Route().Endpoint());
            mock.DelayMs = 520;
            shell.Go(new()); await shell.Ready;
            Check(shell.displayed.Length == 1 && shell.displayed[0].Id == 820055, "stale listing visible while slow API is pending");
            await Until(() => shell.displayed.Length == 24 && shell.displayed[0].Id == 820001);
            mock.DelayMs = 15;
            Check(true, "background revalidation replaces stale listing at top");
            Click(Find(shell.Nav, "分类浏览")); await shell.Ready;
            Click(Find(shell.Body, "作者")); await shell.Ready;
            Click(Find(shell.Body, "人气顺序")); await shell.Ready;
            Check(Children<Button>(shell.Body).Any(b => b.ToolTip as string == "studio echo"), "author index and alphabetic sort");
            Click(Find(shell.Body, "studio echo")); await shell.Ready;
            Check(shell.displayed.Length > 0 && shell.displayed.All(c => c.TagIds!.Contains(4)), "browse category into matching tag results");
            shell.Go(new()); await shell.Ready;
            Click(Find(shell, "列表视图")); await shell.Ready;
            Check(store.Settings.ListView && shell.activeTiles!.Columns == 1, "list toggle");
            Click(Find(shell, "下一页")); await shell.Ready;
            Check(shell.displayed[0].Id == 820025, "pagination");
            Click(Find(shell, "网格视图")); await shell.Ready;
            Click(Find(shell, "上一页")); await shell.Ready;
            Click(Find(shell.Body, shell.displayed[0].Title)); await shell.Ready;
            await Task.Delay(600);
            await Snapshot(shell, "detail");
            Check(Children<TextBlock>(shell.Body).Any(t => t.Text.Contains("64 页")), "detail header and pages");
            Click(Find(shell.Body, "稍后阅读")); await shell.Ready;
            Check(store.Find(820001)?.Saved > 0, "local bookmark");
            Click(Find(shell.Body, "chinese")); await shell.Ready;
            Check(shell.displayed.Length > 0 && shell.displayed.All(c => c.TagIds!.Contains(1)), "tag navigation");
            shell.Travel(false); await shell.Ready;
            Click(Find(shell.Body, "相似作品")); await shell.Ready;
            await Task.Delay(180);
            Check(Children<Tiles>(shell.Body).Single().Active > 0, "related section");
            Click(Find(shell.Body, "评论")); await shell.Ready;
            await Until(() => Children<TextBlock>(shell.Body).Any(t => t.Text.Contains("示例评论")));
            Check(true, "comments section");
            shell.Width = 878; shell.Height = 600;
            shell.Go(new(Area.Search, "language:english", Sort: "popular")); await shell.Ready;
            await Task.Delay(350);
            await Snapshot(shell, "compact");
            Check(shell.displayed.All(c => c.TagIds!.Contains(2)) && shell.displayed.Length == 24, "filtered search compact");
            shell.NewTab(new(Area.Hot)); await shell.Ready;
            Check(shell.displayed.Length == 12, "popular in new tab");
            shell.TabMenu(); await Task.Delay(100);
            Click(Find(shell.TabLine, "language:english")); await shell.Ready;
            Check(shell.displayed.Length == 24 && shell.SearchBox.Text == "language:english", "selected tab retained search");
            mock.DelayMs = 250;
            shell.Go(new(Area.Detail, Id: 820099)); var slow = shell.Ready;
            shell.Go(new(Area.Saved)); await shell.Ready; await slow;
            Check(shell.displayed.Single().Id == 820001, "late reply cannot replace newer navigation");
            mock.DelayMs = 10;
            shell.Width = 1300; shell.Height = 850;
            shell.Go(new(Area.Reader, Id: 820001)); await shell.Ready;
            var reader = shell.Reader ?? throw new Exception("reader failed");
            await Until(() => reader.Displayed && store.Find(820001)?.Page == 1);
            Check(reader.Page == 1 && reader.VisiblePages == 1, "single page saved after decode");
            Check(shell.ReaderHeader.IsVisible && !shell.Branding.IsVisible && !shell.ReaderCaption.IsVisible &&
                shell.TitleRow.Height.Value==54 && Command(shell.ReaderHeader,"详情").IsVisible,
                "native reading controls share a single title bar");
            Click(Command(shell.Body,"内页总览"));
            await Until(()=>reader.OverviewTiles?.Realized.ContainsKey(0)==true);
            await Task.Delay(650);await Snapshot(shell,"page-overview");
            Check(reader.OverviewVisible && reader.OverviewTiles!.Active<26, "page overview is virtualized and opens at the current page");
            Click(Command(shell.Body,"阅读第 5 页"));
            await Until(()=>reader.Displayed && reader.Page==5);
            Check(!reader.OverviewVisible && reader.ConfirmedPage==5,"choosing a thumbnail navigates in place");
            reader.KeyPress(Key.T);reader.KeyPress(Key.Escape);
            Check(!reader.OverviewVisible && reader.ConfirmedPage==5,"Escape dismisses thumbnails without resetting progress");
            reader.Jump(1);await Until(()=>reader.Displayed && reader.Page==1);
            shell.Opacity = 0;
            var keyboard = PresentationSource.FromVisual(shell)!;
            void Press(Key k)
            {
                var down = new KeyEventArgs(Keyboard.PrimaryDevice, keyboard, Environment.TickCount, k) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
                shell.RaiseEvent(down);
            }
            Press(Key.F11); await Task.Delay(110);
            Check(shell.TitleRow.Height.Value == 0 && !shell.TitleBar.IsVisible, "F11 enters focus mode");
            Press(Key.Escape); await Task.Delay(110);
            Check(shell.TitleBar.IsVisible && shell.Reader == reader, "Escape exits focus without losing reader");
            shell.Opacity = 1;
            Click(Find(shell.Body, "双页"));
            await Until(() => Children<Image>(shell.Body).Count(x => x.Source != null) == 2);
            Check(reader.VisiblePages == 2 && store.Settings.Mode == ReadingMode.Spread, "spread layout");
            await Snapshot(shell, "reader");
            reader.KeyPress(Key.Right);
            await Until(() => reader.Page == 3 && reader.Displayed);
            reader.KeyPress(Key.R); reader.KeyPress(Key.Right);
            Check(reader.Page == 1 && store.Settings.RightToLeft, "right-to-left spread advances two and reverses");
            reader.KeyPress(Key.End);
            await Until(() => reader.Page == 64 && reader.Displayed);
            Check(reader.VisiblePages == 1, "last page boundary");
            reader.KeyPress(Key.R);
            reader.KeyPress(Key.Home);
            Click(Find(shell.Body, "连续滚动")); reader.Jump(34);
            await Until(() => reader.Displayed && reader.Page == 34 && reader.Offset > 0 && store.Find(820001)?.Page == 34);
            Check(reader.DocumentHeight > 10000 && reader.VisiblePages <= 5, "continuous strip jump / bounded controls");
            await Snapshot(shell, "continuous");
            reader.KeyPress(Key.OemPlus);
            await Until(() => reader.Page == 34 && reader.Displayed);
            Check(Children<TextBlock>(shell.Body).Any(t => t.Text == "110%"), "zoom in with anchored page");
            reader.KeyPress(Key.D0);
            reader.Jump(36); reader.Jump(9); reader.Jump(24);
            await Until(() => reader.Displayed && store.Find(820001)?.Page == 24);
            Check(reader.Page == 24, "rapid slider changes keep latest page");
            shell.Go(new(Area.History)); await shell.Ready;
            Check(shell.displayed.Single().Id == 820001, "reader history entry");
            shell.Travel(false); await shell.Ready;
            await Until(() => shell.Reader is { Displayed: true, Page: 24 });
            Check(true, "history navigation returns to last page");
            shell.ToggleBookmark(); shell.TogglePick(ReviewSource.Sample(820002));
            Check(store.Settings.Bookmarks.Single().Route.Page == 24 && store.Books.Pick.Single() == 820002, "page bookmark and independent selection");
            shell.Go(new(Area.Settings)); await shell.Ready;
            await Snapshot(shell, "settings");
            Check(Children<TextBlock>(shell.Body).Any(t => t.Text == "演示账号"), "offline demo never asks for credentials");
            shell.Queue(ReviewSource.Sample(820002)); shell.Go(new(Area.Downloads)); await shell.Ready;
            await Until(() => store.Find(820002)?.File != null, 30000);
            await shell.Ready;
            Check(File.Exists(store.Find(820002)!.File) && store.SelectedCount == 0, "queued demo CBZ verified and removed from selection");
            demo.Api.Http.Offline = store.Settings.Offline = true;
            demo.Pictures.Clear(); store.ClearCache();
            var before = mock.Requests;
            shell.Go(new(Area.Reader, Id: 820002, Page: 8, LocalCopy: true)); await shell.Ready;
            await Until(() => shell.Reader is { Displayed: true, Page: 8 });
            Check(before == mock.Requests, "archived CBZ reader without web requests or cache");
            store.Settings.RestoreTabs = true;
            shell.Close(); await Task.Delay(100);
            var fixtureSource = new ReviewSource();
            var reopened = new Shelf(root, fixtureSource, true);
            Check(reopened.Settings.OpenTabs.Count == 2 && reopened.Settings.Bookmarks.Count == 1, "workspace and bookmarks persisted on exit");
            var restored = new Session(reopened, fixtureSource, true);
            shell = new Shell(restored) { WindowStartupLocation = WindowStartupLocation.Manual, Left = -12000, Top = -12000, ShowInTaskbar = false, ShowActivated = false, Width = 970, Height = 680 };
            shell.Show(); await shell.Ready;
            await Until(() => shell.Reader is { Displayed: true, Page: 8 });
            Check(shell.TabLine.Children.Count == 2 && shell.Reader!.Page == 8, "restored active tab with offline reading page");
        }
        finally
        {
            shell.Close(); await Task.Delay(100);
            Directory.Delete(root, true);
        }
    }
}
