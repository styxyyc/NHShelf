using NativeShelf.Bookshelf;
using System.IO;

namespace NativeChecks;

internal static partial class Program
{
    static void MeterChecks()
    {
        long now=0;
        var meter=new PackageMeter(()=>now);
        meter.Grant();now=500;meter.Granted();meter.Connecting();now+=400;
        meter.Start(0,1024*1024,true);
        meter.BeginRead();now+=3100;
        Check(meter.Progress().Contains("等待数据 3 秒")&&meter.Description().Contains("最长等数据 3.10 秒"),
            "network silence reported even with no progress events");
        Check(meter.Hint().Contains("再等 15 秒")&&meter.Hint().Contains("从头接收"),"first-byte timeout reports time left without promising a resume from an empty file");
        meter.EndRead(16384);
        meter.BeginWrite();now+=2200;
        Check(meter.Progress().Contains("等待写盘 2 秒")&&meter.Hint().Contains("本机写入"),"a blocked disk is distinguished from a stalled network");
        meter.EndWrite(16384);
        meter.Retrying("中断",true);meter.Connecting();now+=400;meter.Start(16384,1024*1024,false,"已续传");
        meter.BeginRead();now+=3100;
        Check(meter.Hint().Contains("已用原地址重连一次")&&meter.Hint().Contains("再等 47 秒"),"last attempt does not promise another retry");
        meter.EndRead(16384);meter.BeginWrite();meter.EndWrite(16384);
        meter.Verify();now+=200;meter.Finish("校验完成");now+=10000;
        string description=meter.Description();
        Check(description.Contains("申请 0.50 秒")&&description.Contains("连接 0.80 秒")&&
            description.Contains("校验 0.20 秒")&&description.Contains("最长写盘 2.20 秒")&&
            description.Contains("中断，已续传")&&meter is {Active:false,Attempts:2,Saved:32768},
            "diagnostics retain grant, both connections, I/O and verification timings");

        bool Throttled(bool burst,bool ranges,bool slowDisk=false,bool almostDone=false,int low=1024)
        {
            var sample=new PackageMeter(()=>now);
            sample.Connecting();
            sample.Start(0,almostDone?4*1024*1024+300*1024:48*1024*1024,ranges);
            if(slowDisk){sample.BeginWrite();now+=2201;sample.EndWrite(0);}
            bool result=false;
            int first=0;
            for(int i=0;i<104;i++)
            {
                sample.BeginRead();now+=250;
                int count=burst&&i<16?256*1024:low;
                if(sample.EndRead(count)&&!result){result=true;first=i;}
                sample.BeginWrite();sample.EndWrite(count);
                if(i==15&&burst&&!slowDisk&&!almostDone&&ranges&&low==1024)
                    Check(sample.Progress().Contains("1.0 MB/s"),"recent rate reflects the initial burst");
            }
            if(burst&&ranges&&!slowDisk&&!almostDone&&low==1024)
            {
                Check(sample.Progress().Contains("4 KB/s"),"rolling 3s speed replaces misleading lifetime average");
                // The first qualifying 20 s window contains 2 fast and 78 slow blocks.
                Check(first==93,"recovery starts only after the full 20 second average drops below 32 KiB/s");
            }
            return result;
        }
        Check(Throttled(true,true),"a previously fast, range-capable stream can recover from near-stall");
        Check(!Throttled(false,true),"a consistently slow source is not discarded");
        Check(!Throttled(true,false),"no speculative restart when the server cannot resume");
        Check(!Throttled(true,true,slowDisk:true),"slow storage prevents speculative retries");
        Check(!Throttled(true,true,almostDone:true),"near completion the remaining prefix is protected");
        Check(!Throttled(true,true,low:16*1024),"a slower but useful stream keeps its connection");
        Check(PackageMeter.Rate(31457)=="31 KB/s"&&PackageMeter.Rate(0)=="0 KB/s","very low rates do not round to 0.0 MB/s");
    }

    sealed class WaitingStream(byte[] bytes,bool broken=false):MemoryStream(bytes,false)
    {
        internal readonly TaskCompletionSource Waiting=new(TaskCreationOptions.RunContinuationsAsynchronously);
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer,CancellationToken ct=default)
        {
            if(Position<Length)return base.Read(buffer.Span);
            Waiting.TrySetResult();
            if(broken)throw new IOException("simulated disconnect");
            await Task.Delay(Timeout.Infinite,ct).ConfigureAwait(false);
            return 0;
        }
    }
    sealed class DeferredWriter(Task? failedAfter=null):MemoryStream
    {
        int pending;
        internal int MaxPending;
        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer,CancellationToken ct=default)
        {
            MaxPending=Math.Max(MaxPending,++pending);
            if(failedAfter!=null)
            {
                await failedAfter.WaitAsync(ct).ConfigureAwait(false);
                throw new IOException("test disk full");
            }
            await Task.Delay(5,ct).ConfigureAwait(false);
            base.Write(buffer.Span);
            --pending;
        }
    }
    static async Task StreamChecks()
    {
        byte[] source=new byte[1024*1024+51];
        new Random(173).NextBytes(source);
        using var input=new MemoryStream(source,false);
        using var output=new DeferredWriter();
        var meter=new PackageMeter();
        meter.Connecting();meter.Start(0,null,false);
        await Engine.CopyPayload(input,output,meter,0,null,TimeSpan.FromSeconds(3),CancellationToken.None);
        Check(output.MaxPending==1&&meter.Saved==source.Length&&output.ToArray().SequenceEqual(source),
            "double-buffered sequential writes keep byte order through delayed writes");
        Check(!meter.Progress().Contains('%'),"unknown length never produces a fake percentage");
        using var slow=new WaitingStream(source[..512]);
        using var full=new DeferredWriter(slow.Waiting.Task);
        var stalled=new PackageMeter();
        stalled.Connecting();stalled.Start(0,source.Length,true);
        using var guard=new CancellationTokenSource(TimeSpan.FromSeconds(3));
        try
        {
            await Engine.CopyPayload(slow,full,stalled,0,source.Length,TimeSpan.FromSeconds(40),guard.Token);
            throw new Exception("expected local write failure");
        }
        catch(IOException ex)when(ex.Message=="test disk full")
        {
            Check(!guard.IsCancellationRequested&&stalled.Saved==0,"disk failure interrupts a concurrent blocked read and preserves the disk error");
        }
    }
}
