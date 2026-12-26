using NativeShelf.Bookshelf;
using NativeShelf.Core;
using NativeShelf.UI;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net;
using System.Windows.Controls;
using System.Windows.Threading;

namespace NativeChecks;

internal static partial class Program
{
    sealed class Trickle(byte[] data):MemoryStream(data,false)
    {
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer,CancellationToken ct=default)
        {
            await Task.Delay(190,ct).ConfigureAwait(false);
            return base.Read(buffer.Span[..Math.Min(buffer.Length,4096)]);
        }
    }
    sealed class BodyWire(ReviewSource mock,byte[] prefix):DelegatingHandler(mock)
    {
        internal int Grants,Bodies,Hearts,Pages;
        internal byte[]? Slow;
        internal long Offset;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage req,CancellationToken ct)
        {
            string path=req.RequestUri!.AbsolutePath;
            if(path.EndsWith("/download"))
            {
                Grants++;
                return Task.FromResult(GrantFixture());
            }
            if(path=="/fixture/body.cbz")
            {
                Bodies++;
                if(Slow is {} data)
                {
                    if(req.Headers.Range==null)return Task.FromResult(Payload(new Trickle(data),data.Length));
                    Offset=req.Headers.Range.Ranges.Single().From!.Value;
                    var result=Payload(new MemoryStream(data[(int)Offset..],false),data.Length-Offset);
                    result.StatusCode=HttpStatusCode.PartialContent;
                    result.Content.Headers.ContentRange=new ContentRangeHeaderValue(Offset,data.Length-1,data.Length);
                    return Task.FromResult(result);
                }
                return Task.FromResult(Payload(new WaitingStream(prefix),42*1024*1024));
            }
            if(path.EndsWith("/favorite"))Hearts++;
            if(path.EndsWith("/galleries/820001"))Pages++;
            return base.SendAsync(req,ct);
        }
    }
    static async Task TransferWindow()
    {
        string root=Fresh();
        var wire=new BodyWire(new ReviewSource{DelayMs=5},new byte[7*1024*1024]);
        var desk=new Shelf(root,wire,true);
        var db=desk.Books;
        db.Covers=false;db.Naming.Sort=false;db.Naming.Smart=false;
        db.Queue=Enumerable.Range(820001,9).ToList();
        int n=0;
        foreach(int id in db.Queue)db.Item(id).Title="演示作品  "+(++n).ToString("D2");
        var shell=Offscreen(new Session(desk,wire,true),new(Area.Queue));
        shell.Width=850;shell.Height=560;
        string Text()=>string.Join(" ",Children<TextBlock>(desk.shade).Where(x=>x.IsVisible).Select(x=>x.Text));
        bool PartExists()=>Directory.EnumerateFiles(root,"*.part",SearchOption.AllDirectories).Any();
        try
        {
            shell.Show();await shell.Ready;
            Click(Command(desk,"下载诊断"));
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Check(Text().Contains("还没有整包记录")&&!Buttons(desk,"复制诊断").Single().IsEnabled,
                "empty diagnostics explain the scope and disable copy");
            Click(Command(desk,"关闭   Esc"));
            Click(Command(desk,"开始下载"));
            await Until(()=>desk.ReceivingPackage);
            await desk.ChangeFavorite(820080,true,fromReader:true);
            Check(desk.ReceivingPackage&&desk.HasFavorite(820080)&&wire.Hearts==1&&wire.Grants==1&&wire.Bodies==1,
                "a foreground favorite succeeds exactly once while a package body stalls");
            await Until(()=>desk.queueStatus.Text.Contains("等待数据"),6000);
            Check(desk.queueStatus.Text.Contains("7.0 / 42.0 MB")&&desk.queueStatus.Text.Contains("16%"),
                "stalled transfer keeps its real saved progress");
            Check(desk.activity.Text.Contains("等待数据")&&shell.TransferStatus.Text=="16%",
                "queue footer is current and toolbar uses the percentage instead of the decimal MB pair");
            await Snapshot(shell,"cbz-stalled");
            Click(Command(desk,"下载诊断"));
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            var summary=Text();
            Check(summary.Contains("再等 ")&&summary.Contains("尝试断点续传"),"stalled drawer includes a live countdown for a resumable response");
            Check(summary.Contains("最长等数据")&&summary.Contains("最长写盘")&&summary.Contains("等待数据")&&
                !summary.Contains("820001")&&!summary.Contains("演示作品")&&!summary.Contains("temporary-ticket")&&
                !summary.Contains("preview-only")&&!summary.Contains("http")&&Command(desk,"复制诊断").IsEnabled,
                "diagnostics work during a stall without including a title, ID, URL or key");
            await Snapshot(shell,"cbz-diagnostics");
            await Until(()=>Text()!=summary,1800);
            Click(Command(desk,"关闭   Esc"));
            await OpenRoute(shell,Area.Reader,820077);
            await Until(()=>shell.Reader is {Displayed:true,ConfirmedPage:1});
            Check(desk.ReceivingPackage&&desk.HasFavorite(820080)&&wire.Bodies==1&&wire.Grants==1,
                "the reader obtains and decodes its current page during a stalled CBZ");
            await OpenRoute(shell,Area.Queue);
            await Until(()=>Children<TextBlock>(desk).Any(t=>t.IsVisible&&t.Text.Contains("等待数据")&&t.Text.Contains("16%")));
            Check(wire.Bodies==1&&wire.Grants==1&&db.Queue.Count==9&&desk.ReceivingPackage,
                "returning from reading restores the same download and position without another request");
            Click(Command(desk,"暂停下载"));await Until(()=>!desk.QueueBusy);
            Check(!desk.ReceivingPackage&&db.Queue.Count==9&&wire.Bodies==1&&wire.Pages==0&&
                !db.Errors.Any()&&!PartExists()&&desk.activity.Text.Contains("重新申请整包")&&shell.TransferStatus.Text=="",
                "manual pause stops the body, leaves the queue intact and explains how to restart");
            await OpenRoute(shell,Area.DownloadLog);
            Click(Command(desk,"下载诊断"));
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Check(Text().Contains("已停止")&&!Text().Contains("正在等待数据"),"history diagnostics retain a cancelled transfer");
            Click(Command(desk,"关闭   Esc"));
            await OpenRoute(shell,Area.Queue);
            Click(Command(desk,"开始下载"));await Until(()=>desk.ReceivingPackage&&wire.Bodies==2);
            await OpenRoute(shell,Area.Settings);
            Click(Command(shell.Body,"跳到联网控制"));
            Click(Command(shell.Body,"官网整包下载 ·"));
            await Until(()=>!desk.QueueBusy);
            Check(!desk.ReceivingPackage&&desk.Disabled(Feature.Package)&&!desk.Disabled(Feature.Pages)&&!PartExists()&&
                db.Queue.Count==9&&wire.Pages==0&&wire.Bodies==2&&wire.Grants==2&&!db.Errors.Any(),
                "switching off package downloads cancels a stalled body with no auto-restart or page fallback");
            Click(Command(shell.Body,"官网整包下载 ·"));
            db.Queue=[820001];wire.Slow=DemoPackage(2*1024*1024);
            await OpenRoute(shell,Area.Queue);
            Click(Command(desk,"开始下载"));await Until(()=>desk.ReceivingPackage);
            Click(Command(desk,"下载诊断"));
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Check(!Buttons(desk,"尝试断点续传").Any(),"manual reconnection stays hidden at startup");
            await Until(()=>Buttons(desk,"尝试断点续传").Any(),14500);
            Check(wire.Bodies==3&&wire.Grants==3&&Text().Contains("持续偏低")&&Text().Contains("KB/s"),
                "a source slow from the start stays connected and offers a single optional recovery");
            await Snapshot(shell,"cbz-slow");
            Click(Command(desk,"尝试断点续传"));
            await Until(()=>!desk.QueueBusy);
            string? file=Engine.Existing(root,820001);
            Check(wire.Grants==3&&wire.Bodies==4&&wire.Offset>0&&wire.Offset<wire.Slow.Length&&
                db.Queue.Count==0&&file!=null&&File.ReadAllBytes(file).SequenceEqual(wire.Slow)&&!PartExists(),
                "manual recovery completes the same archive once, from the last saved byte");
            await Until(()=>Text().Contains("整包校验通过"));
            Check(Text().Contains("手动重连")&&!Buttons(desk,"尝试断点续传").Any(),
                "completed transfers record recovery and cannot be restarted from the panel");
        }
        finally
        {
            if(desk.QueueBusy){desk.PauseQueue();await Until(()=>!desk.QueueBusy);}
            shell.Close();await Task.Delay(100);Directory.Delete(root,true);
        }
    }
}
