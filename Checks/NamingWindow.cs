using NativeShelf.Bookshelf;
using NativeShelf.Core;
using NativeShelf.UI;
using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Text.RegularExpressions;

namespace NativeChecks;

internal static partial class Program
{
    sealed class NamingWire(ReviewSource review) : DelegatingHandler(review)
    {
        internal readonly ConcurrentQueue<int> Details = new(), Ordered = new();
        internal readonly TaskCompletionSource First = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly TaskCompletionSource Pending = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal int Tags;
        internal int CancelledIdRequests, BlockedPackages;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken token)
        {
            string url = req.RequestUri!.AbsolutePath;
            if (url == "/api/v2/tags/ids") Tags++;
            if (url == "/api/v2/galleries/8701")
            {
                if (Interlocked.Increment(ref CancelledIdRequests) == 1)
                {
                    Pending.TrySetResult();
                    await Task.Delay(TimeSpan.FromSeconds(15),token);
                }
                return ReviewSource.Json(new { id=8701, title=new { english="长街 第3卷 春雨" },
                    tags=new[] { new { type="artist", id=703, name="小林" } } });
            }
            if (url == "/api/v2/galleries/8702") return new(HttpStatusCode.Forbidden);
            if (url is "/api/v2/galleries/8701/download" or "/api/v2/galleries/8702/download") BlockedPackages++;
            var match = Regex.Match(url, @"^/api/v2/galleries/(850[1234])(/download)?$");
            if (match.Success)
            {
                int id = int.Parse(match.Groups[1].Value);
                if (match.Groups[2].Success)
                {
                    Ordered.Enqueue(id);
                    if (id == 8501) await First.Task.WaitAsync(token);
                    if (id == 8502) return new(HttpStatusCode.ServiceUnavailable);
                }
                else
                {
                    if (req.Headers.Authorization != null) throw new Exception("unexpected auth on public data");
                    Details.Enqueue(id);
                    string title = id switch { 8501 => "海上书信 - 出发", 8502 => "海上书信 第2话 抵达", _ => "海上书信 第十话 归帆" };
                    int count = id == 8502 ? 1 : ReviewSource.Sample(id).NumPages;
                    return ReviewSource.Json(new { id, title = new { english = title, japanese = "", pretty = title },
                        num_pages = count, tags = new[] { new { type = "artist", id=702, name = id == 8502 ? "白 露" : "白露" } },
                        pages = Enumerable.Range(1,count).Select(n => new { number=n, path=$"galleries/{id}/{n}.png", thumbnail=$"galleries/{id}/{n}t.png" }).ToArray() });
                }
            }
            return await base.SendAsync(req, token);
        }
    }

    static async Task NamingWindow()
    {
        var root=Fresh();
        var mock = new NamingWire(new ReviewSource { DelayMs=2 });
        var desk = new Shelf(root, mock, true);
        var db = desk.Books;
        var shell = Offscreen(new Session(desk, mock, true), new(Area.Queue));
        var books = new[] {
            Example(820003,"循星 第十话 归航","青-森","[青森] 星をたどる 第十話 帰路"),
            Example(820001,"循星 - 起点","青森","星をたどる - 旅立ち"),
            Example(820002,"循星 第二话 夏日","青 森","星をたどる 2 - 夏の星"),
            Example(820004,"城市漫步","竹田"), Example(820005,"橘子岛的夏天","竹田") };
        foreach (var m in books) { m.Cover=ReviewSource.Sample(m.Id).Thumbnail;db.Items[m.Id]=m; }
        db.Enqueue(books.Select(m=>m.Id),[]);
        try
        {
            shell.Show();await shell.Ready;await Until(()=>desk.CurrentTiles?.Active==5);
            await Task.Delay(550);
            Check(db.Queue.SequenceEqual([820001,820002,820003,820004,820005]) && mock.Ordered.IsEmpty, "queue is grouped before any download");
            Check(Children<TextBlock>(desk).Any(t=>t.Text=="[青森] 星をたどる 01 旅立ち"),"inferred first episode shown on queue row");
            await Snapshot(shell,"naming-queue");
            Click(Command(desk,"置顶"));Check(db.Queue[0]==820002&&!db.AutoOrder,"manual priority wins over smart order");
            Click(Command(desk,"恢复自动排序"));Check(db.AutoOrder&&db.Queue[0]==820001,"automatic order can be restored");
            Click(Command(desk,"命名与排序"));
            TextBox Field(string name)=>Children<TextBox>(desk).Single(t=>t.IsVisible&&(string?)t.ToolTip==name);
            shell.UpdateLayout();
            Check(desk.InDrawer,"options open on queue");
            Field("作者别名").Text="not a pair";
            Click(Command(desk,"应用到队列"));Check(desk.InDrawer&&db.Naming.Aliases.Count==0,"invalid alias lines keep pending preferences untouched");
            Field("作者别名").Text="A. Mori = 青森\nT. Takeda = 竹田";
            Click(Command(desk,"取消"));Check(!desk.InDrawer&&db.Naming.Aliases.Count==0,"cancelling settings leaves the queue untouched");
            Click(Command(desk,"命名与排序"));shell.UpdateLayout();
            Field("作者别名").Text="A. Mori = 青森\nT. Takeda = 竹田";
            await Snapshot(shell,"naming-options");
            Children<ComboBox>(desk).Single(b=>b.IsVisible&&b.Items.Contains("中文优先")).SelectedIndex=1;
            Click(Command(desk,"应用到队列"));shell.UpdateLayout();
            Check(db.Naming.Aliases.Count==2&&db.NameFor(820001).Display=="[青森] 循星 01 起点", "language selection and batch aliases applied");
            await Until(()=>desk.CurrentTiles?.Active==5);
            Click(Command(desk,"修正文件名"));shell.UpdateLayout();
            Field("集数").Text="unknown";
            Check(!Buttons(desk,"保存修正").First().IsEnabled,"invalid episode cannot be committed");
            Field("集数").Text="1";Field("作品名").Text="远行";
            await Snapshot(shell,"naming-edit");
            Click(Command(desk,"保存修正"));
            Check(db.NameFor(820001).Display=="[青森] 循星 01 远行" && db.Item(820001).Title=="循星 - 起点" &&
                Library.Load(root).Naming.Edits.ContainsKey(820001),"one title edit persisted, raw catalog title unchanged");
            Check(db.Queue.Take(3).SequenceEqual([820001,820002,820003]) && db.Queue.Take(3).All(id=>db.NameFor(id).Author=="青森"),
                "subtitle correction preserves the author spelling and episode order for siblings");
            await Until(()=>desk.CurrentTiles?.Active==5);
            Click(Command(desk,"修正文件名"));Click(Command(desk,"恢复自动识别"));
            Check(db.NameFor(820001).Inferred&&db.NameFor(820001).Work=="起点","edit can be undone");
            shell.Width=900;shell.Height=590;
            await Task.Delay(220);await Snapshot(shell,"naming-compact");
            Click(Command(desk,"命名与排序"));await Snapshot(shell,"naming-options-small");Click(Command(desk,"取消"));
            await OpenRoute(shell,Area.Management);
            Children<ComboBox>(desk).Single(b=>b.IsVisible&&b.Items.Contains("深色")).SelectedIndex=0;
            await OpenRoute(shell,Area.Queue);await Task.Delay(250);await Snapshot(shell,"naming-dark");
            Click(Command(desk,"命名与排序"));await Snapshot(shell,"naming-options-dark");Click(Command(desk,"取消"));
            await OpenRoute(shell,Area.Management);
            Children<ComboBox>(desk).Single(b=>b.IsVisible&&b.Items.Contains("浅色")).SelectedIndex=1;
            shell.Width=1290;shell.Height=820;
            db.Queue=[];db.Covers=false;
            db.Enqueue([8503,8502,8501],[]);
            await OpenRoute(shell,Area.Queue);
            Click(Command(desk,"开始下载"));
            await Until(()=>mock.Ordered.Count>0||!desk.Busy);
            Check(desk.Busy && db.Queue.SequenceEqual([8501,8502,8503])&&mock.Ordered.Single()==8501, "bare IDs resolved and sorted before the first package request");
            var plan=db.Queue.Select(id=>Engine.Filename(db,id,"")).ToArray();
            Check(Path.GetFileName(plan[0])=="[白露] 海上书信 01 出发 [NH-8501].cbz" &&
                Path.GetFileName(plan[1])=="[白露] 海上书信 02 抵达 [NH-8502].cbz","download preview includes consistent author and episode");
            db.Enqueue([820004],[]);
            Check(db.Queue.SequenceEqual([8501,8502,8503,820004]) && !Buttons(desk,"命名与排序").First().IsEnabled,"late enqueues and settings cannot reorder a running batch");
            mock.First.TrySetResult();
            await Until(()=>!desk.Busy,40000);
            Check(db.History.Count==3 && db.Queue.SequenceEqual([820004]) && mock.Ordered.SequenceEqual([8501,8502,8503]), "actual transfer follows numeric order and excludes later additions");
            Check(db.History.AsEnumerable().Reverse().Select(h=>h.Filename).SequenceEqual(plan) &&
                db.History.Select(h=>h.Mode).SequenceEqual(["官网整包","逐页续传","官网整包"]),"official packages and page fallback use the same previewed paths");
            Check(mock.Details.Count==3 && plan.All(File.Exists) && plan.All(p=>Engine.VerifyArchive(p,0,default)>0),
                "three verified CBZ archives, no duplicate metadata GET on fallback");
            await OpenRoute(shell,Area.DownloadLog);await Task.Delay(260);
            string[] VisibleFiles() => Children<TextBlock>(desk).Select(t=>t.Text).Where(s=>s.StartsWith("[白露]")).ToArray();
            var stems=plan.Select(p=>Path.GetFileNameWithoutExtension(p)).ToArray();
            Check(VisibleFiles().SequenceEqual(stems.Reverse()),"download history still opens in completion order");
            Click(Command(desk,"按文件名"));await Until(()=>VisibleFiles().Length==3);
            Check(VisibleFiles().SequenceEqual(stems) && Library.Load(root).Naming.HistoryByName &&
                db.History.Select(h=>h.Id).SequenceEqual([8503,8502,8501]),"file order groups episodes in history without modifying the log");
            await Snapshot(shell,"naming-finished");
            Click(Command(desk,"按完成时间"));await Until(()=>VisibleFiles().Length==3);
            Check(VisibleFiles().SequenceEqual(stems.Reverse())&&!db.Naming.HistoryByName,"history order is reversible");
            desk.Rescan();
            Check(desk.FileCount==3 && !desk.Eligible(8502) && desk.Find(8502)!.File==plan[1],"history, scan and duplicate guard agree on renamed files");
            db.Queue=[];db.Item(8504).Title="Lake View";db.Item(8504).TagIds=[5];
            db.Enqueue([8504],[]);await OpenRoute(shell,Area.Queue);
            int tags=mock.Tags;
            Click(Command(desk,"开始下载"));await Until(()=>!desk.Busy,30000);
            Check(mock.Tags==tags+1&&Path.GetFileName(desk.Find(8504)!.File)=="[minato] Lake View [NH-8504].cbz","artist name loaded from a batched tag request before package delivery");
            int pending=mock.Ordered.Count;
            db.Item(8601).Title="沿岸 2";db.Item(8601).TagIds=[4,8];
            db.Item(8602).Title="沿岸";db.Item(8602).TagIds=[4,9];
            db.Item(8601).Tags["language"]=["chinese"];db.Item(8602).Tags["language"]=["chinese"];
            db.Enqueue([8601,8602],[]);
            desk.Settings.Offline=true;desk.ShowPage(4);
            Check(!Buttons(desk,"补全资料").First().IsEnabled && mock.Tags==tags+1,"offline queue never fetches optional labels");
            desk.Settings.Offline=false;desk.ShowPage(4);
            Click(Command(desk,"补全资料"));await Until(()=>!desk.Busy);
            Check(mock.Tags==tags+2 && db.Queue.SequenceEqual([8602,8601]) && db.NameFor(8602).Display=="[studio echo] 沿岸 01" &&
                mock.Ordered.Count==pending && desk.FileCount==4,"metadata-only preview resolves two titles in a single batch without requesting a CBZ");
            Check(!Buttons(desk,"补全资料").Any() && Library.Load(root).Queue.SequenceEqual(db.Queue),"fully resolved previews have no redundant fetch button and are durable");
            db.Queue=[];db.Enqueue([8701],[]);desk.ShowPage(4);
            Click(Command(desk,"开始下载"));await Until(()=>mock.Pending.Task.IsCompleted);
            Click(Command(desk,"暂停下载"));await Until(()=>!desk.Busy);
            Check(mock.BlockedPackages==0 && db.Queue.SequenceEqual([8701]) && db.ResumeMode=="" &&
                !db.FreezeNames && !db.Errors.ContainsKey(8701),"cancelling metadata preparation preserves a resumable queue without a package request");
            Click(Command(desk,"补全资料"));await Until(()=>!desk.Busy);
            Check(mock.CancelledIdRequests==2 && mock.BlockedPackages==0 && db.NameFor(8701).Display=="[小林] 长街 03 春雨",
                "metadata-only preview succeeds after cancellation");
            db.Queue=[];db.Enqueue([8702],[]);desk.ShowPage(4);
            Click(Command(desk,"开始下载"));await Until(()=>!desk.Busy);
            Check(mock.BlockedPackages==0 && db.Queue.SequenceEqual([8702]) && !db.FreezeNames && !desk.Eligible(8702),
                "a denied catalog request stops the batch rather than bypassing server restrictions");
        }
        catch { await Snapshot(shell,"naming-failure"); throw; }
        finally
        {
            mock.First.TrySetResult();
            shell.Close();await Task.Delay(100);
            Directory.Delete(root,true);
        }
        await DemoNamingImport();
    }

    static async Task DemoNamingImport()
    {
        string root = Fresh();
        var demo = new ReviewSource { DelayMs=2 };
        var desk = new Shelf(root, demo, true);
        var db = desk.Books;
        var shell = Offscreen(new Session(desk, demo, true), new(Area.Selected));
        try
        {
            shell.Show(); await shell.Ready;
            await Until(()=>Buttons(desk,"批量导入").Any());
            Click(Command(desk,"批量导入"));shell.UpdateLayout();
            int[] ids = [990018018,820005,990002058,820002];
            Children<TextBox>(desk).Single(t => t.IsVisible && t.AcceptsReturn).Text = string.Join("\n",ids);
            Click(Command(desk,"预览并挑选"));
            await Until(()=>ids.All(id=>db.Item(id).Tags.ContainsKey("artist")));
            Click(Command(desk,"全选本页"));Click(Command(desk,"加入已选"));
            await Until(()=>desk.MatchCount==4 && Buttons(desk,"加入队列").Any(b=>b.IsEnabled));
            Click(Command(desk,"加入队列"));
            await Until(()=>desk.CurrentTiles?.Active==4 && db.Queue.Count==4);
            var series=db.Queue.Where(id=>id!=820005).Select(id=>db.NameFor(id).Display).ToArray();
            Check(series.SequenceEqual(["[minato] 午后的蓝色海岸 01","[minato] 午后的蓝色海岸 02","[minato] 午后的蓝色海岸 10"]),
                "unmodified demo batch import infers a first episode and orders 01, 02, 10");
            Check(db.NameFor(820005).Display=="[minato] 穿过夜色的列车" && db.History.Count==0 && !desk.Busy,
                "edition codes in alternate catalog titles never join unrelated one-shots or start a download");
            await Task.Delay(200);await Snapshot(shell,"naming-demo");
        }
        catch { await Snapshot(shell,"naming-demo-failure"); throw; }
        finally { shell.Close();await Task.Delay(100);Directory.Delete(root,true); }
    }
}
