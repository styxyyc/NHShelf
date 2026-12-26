using NativeShelf.Bookshelf;
using NativeShelf.Core;
using NativeShelf.UI;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Windows.Controls;
using System.Windows.Threading;

namespace NativeChecks;

internal static partial class Program
{
    static async Task ScaleChecks()
    {
        const int count = 5000, queued = 2000, localId = 970001, pages = 1201;
        string root = Fresh();
        string file = Path.Combine(root, localId + " - Mixed pages.cbz");
        var clock = Stopwatch.StartNew();
        Shell? shell = null;
        try
        {
            var seed = new Library { Folder=root, AutoCache=false, Covers=false, Theme=1 };
            for (int i=1; i<=count+queued; i++)
            {
                int id = 830000+i;
                var m=seed.Item(id);
                m.Title = $"原生画集 {i:D5} · 示例作品";
                m.Pages = 30+i%80;
                m.Tags["artist"] = ["Studio" + (i%100).ToString("D3")];
                m.Tags["tag"] = [i%2==0?"even":"odd", "城市漫游", "landscape"];
                if(i<=count)seed.Favorites.Add(id);else seed.Queue.Add(id);
            }
            seed.Item(localId).Pages = pages;
            seed.Item(localId).Title = "Mixed pages";
            seed.ReaderState.Paged=false;
            seed.Save(root);
            var art = ReviewArt.Draw(820003, 1, true);
            byte[] wide;
            using (var output = new MemoryStream())
            {
                using var image = new SixLabors.ImageSharp.Image<SixLabors.ImageSharp.PixelFormats.Rgb24>(560,310);
                image.Save(output, new SixLabors.ImageSharp.Formats.Png.PngEncoder());
                wide = output.ToArray();
            }
            using (var zip = ZipFile.Open(file, ZipArchiveMode.Create))
                for(int n=1;n<=pages;n++)
                {
                    using var member = zip.CreateEntry("chapter/"+n+".png",CompressionLevel.NoCompression).Open();
                    member.Write(n%6==0 ? wide : art);
                }
            var card = new Card(localId, "Example", NumPages:pages);
            var ct = CancellationToken.None;
            var full = new List<double>(); var index = new List<double>();
            for(int round=0; round<5; round++)
            {
                clock.Restart();var original=Packages.Inspect(card,file,ct);full.Add(clock.Elapsed.TotalMilliseconds);
                var browse = new Packages.ArchiveReader();
                clock.Restart();var opened=browse.Describe(card,file,ct);
                var source = new Packages.PageSource(Packages.ArchiveStamp.Check(file),pages,600);
                var bytes = browse.Read(source,ct);
                index.Add(clock.Elapsed.TotalMilliseconds);
                if(!bytes.SequenceEqual(wide) || opened.NumPages!=original.NumPages || opened.Pages[599].Path!=original.Pages[599].Path)
                    throw new Exception("CBZ member or numeric page order differed");
            }
            Console.WriteLine($"1201 pages {new FileInfo(file).Length/1048576d:F2} MiB. Median 5 local opens. Full scan {full.Order().ElementAt(2):F2} ms. Directory + one CRC read {index.Order().ElementAt(2):F2} ms");
            Check(index.Order().ElementAt(2)<full.Order().ElementAt(2),"numeric ZIP order preserved and first-page path faster than full verification");
            Check(Engine.VerifyArchive(file,pages,ct)==pages,"explicit verification still checks all 1201 pages");
            clock.Restart();
            var mock = new ReviewSource();
            var desk = new Shelf(root,mock,true);
            desk.Settings.Offline = true;
            var session = new Session(desk,mock,true);
            var db=desk.Books;
            shell = Offscreen(session,new(Area.Collection));
            shell.Show();await shell.Ready;
            await Until(()=>desk.ShownIds.Length==count && desk.CurrentTiles?.Active>0,30000);
            Console.WriteLine($"Cold WPF window + 7001 book records {clock.Elapsed.TotalMilliseconds:F0} ms. Collection {count} records, {desk.CurrentTiles!.Active} realized");
            Check(desk.CurrentTiles.Active<32 && desk.CurrentTiles.Active>0,"5000 favorites realize only viewport and margin");
            TextBox Search()=>Children<TextBox>(desk).Single(b=>b.IsVisible&&b.MaxLength==512);
            var input=Search();clock.Restart();
            for(int k=0;k<25;k++)input.Text=$"Studio{k:D3}";
            input.Text="Studio053";
            await Until(()=>desk.ShownIds.Length==50 && desk.ShownIds.All(id=>id%100==53));
            Console.WriteLine($"Search with 26 changes including debounce {clock.Elapsed.TotalMilliseconds:F0} ms");
            Check(desk.MatchCount==50,"last input wins across rapid full-text queries");
            input.Text="城市漫游 even";await Until(()=>desk.MatchCount==2500);
            Check(desk.ShownIds.All(id=>id%2==0),"mixed CJK and ASCII tags match in combination");
            input.Clear();await Until(()=>desk.ShownIds.Length==count);
            ScrollViewer Scroller()=>Children<ScrollViewer>(desk).Single(s=>s.IsVisible && s.Content is Tiles);
            var list=Scroller();list.ScrollToBottom();
            await Until(()=>desk.CurrentTiles?.Realized.ContainsKey(count-1)==true);
            var screen=desk.CurrentTiles!.OnScreen().Select(i=>desk.ShownIds[i]).ToHashSet();
            Check(screen.Count is >=1 and <= 24 && screen.Contains(835000) && desk.CurrentTiles.Active<32,"tail of large list virtualized and reachable");
            Click(Command(desk,"全选本屏"));await Until(()=>db.Pick.Count>0);
            Check(screen.SetEquals(db.Pick),"screen selection contains no prefetched rows");
            Click(Command(desk,"取消本屏"));await Until(()=>db.Pick.Count==0);
            string last="原生画集 01003";
            Search().Text=last;
            clock.Restart();
            await OpenRoute(shell,Area.Queue);
            await Until(()=>desk.CurrentTiles?.Active>0,30000);
            Console.WriteLine($"Queue {queued} items first layout + naming {clock.Elapsed.TotalMilliseconds:F0} ms. Realized {desk.CurrentTiles!.Active}");
            Check(desk.PendingCount==queued && desk.CurrentTiles.Active<22,"queue keeps its view independent when detached search finishes");
            Scroller().ScrollToBottom();
            await Until(()=>desk.CurrentTiles?.Realized.ContainsKey(queued-1)==true);
            Check(desk.CurrentTiles!.Active<22,"queue tail virtualized");
            int[] initialQueue=db.Queue.ToArray();
            Click(Command(desk,"开始下载"));
            Check(!desk.Busy && db.ResumeMode=="" && db.Queue.SequenceEqual(initialQueue) && db.Errors.Count==0,"offline click leaves job list and resume state intact");
            await OpenRoute(shell,Area.Collection);
            await Until(()=>desk.ShownIds.SequenceEqual(new[]{831003}));
            Check(Search().Text==last,"return after cancelled filter applies the latest query");
            clock.Restart();
            shell.Go(new(Area.Reader, Id:localId,Page:600,LocalCopy:true));
            await shell.Ready;await Until(()=>shell.Reader?.Displayed==true);
            var reader=shell.Reader!;
            Console.WriteLine($"WPF open directly to page 600, first decoded frame {clock.Elapsed.TotalMilliseconds:F0} ms");
            Check(reader.ConfirmedPage==600 && reader.VisiblePages==1,"large local book starts at requested page without reading the prefix");
            reader.ToggleOverview();
            await Until(()=>reader.OverviewTiles?.OnScreen().Contains(599)==true);
            Check(reader.OverviewTiles!.Active<24 && reader.Page==600, "large page overview centers its virtual window at page 600");
            reader.KeyPress(System.Windows.Input.Key.End);
            await Until(()=>reader.OverviewTiles?.OnScreen().Contains(1200)==true);
            Check(reader.OverviewTiles!.Active<24 && reader.Page==600,"browsing distant thumbnails does not advance reading progress");
            reader.ToggleOverview();
            reader.SetMode(ReadingMode.Strip);
            await Until(()=>reader.Displayed && reader.VisiblePages>=2);
            await Task.Delay(260);shell.UpdateLayout();
            Check(reader.Page==600 && reader.DocumentHeight>300000 && reader.VisiblePages<12,"mixed-orientation reflow holds page anchor in strip mode");
            reader.Jump(1199);reader.Jump(12);reader.Jump(1201);
            await Until(()=>reader.Displayed&&reader.Page==1201);
            await Task.Delay(200);
            Check(reader.ConfirmedPage==1201 && reader.VisiblePages<12,"rapid local jumps confirm only the visible destination");
            reader.SetMode(ReadingMode.Spread);reader.Jump(6);
            await Until(()=>reader.Displayed && reader.VisiblePages==2);
            await Task.Delay(120);
            Check(reader.ConfirmedPage==6 && reader.VisiblePages==2,"mixed portrait and landscape spread remains stable");
            await OpenRoute(shell,Area.Archive);
            var pictures=shell.Artwork;
            var previous=await pictures.Get(Packages.LocalPath(localId,1),false,460,ct);
            var stamp=File.GetLastWriteTimeUtc(file);
            using(var zip=ZipFile.Open(file,ZipArchiveMode.Update))
            {
                zip.GetEntry("chapter/1.png")!.Delete();
                using var replacement=zip.CreateEntry("chapter/1.png").Open();replacement.Write(wide);
            }
            File.SetLastWriteTimeUtc(file,stamp.AddMinutes(2));
            var updated=await pictures.Get(Packages.LocalPath(localId,1),false,460,ct);
            Check(previous.PixelWidth<previous.PixelHeight && updated.PixelWidth>updated.PixelHeight,
                "replaced archive invalidates both central-directory and decoded-page caches");
            Check(mock.Requests==0,"entire scale test uses zero network or mock requests");
            shell.Close();shell=null;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            var reopen=Library.Load(root);
            Check(reopen.Queue.Count==queued && reopen.Favorites.Count==count && reopen.Pick.Count==0 && reopen.Visits.Any(v=>v.Id==localId && v.Page==6),
                "large library, selections, updated reading progress and tasks durable after restart");
        }
        finally
        {
            if (shell?.IsVisible==true) shell.Close();
            await Task.Delay(130);
            Directory.Delete(root,true);
        }
    }
}
