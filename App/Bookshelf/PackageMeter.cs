using System.Globalization;

namespace NativeShelf.Bookshelf;

// The dispatcher samples this object. The transfer worker never posts individual
// socket buffers, file writes or progress events to the WPF message queue.
internal sealed class PackageMeter(Func<long>? milliseconds=null)
{
    internal const long MiB=1024*1024;
    const int SampleMs=200, DisplayWindow=3000, SlowWindow=20000;
    readonly object state=new();
    readonly Func<long> now=milliseconds??(() => Environment.TickCount64);
    readonly Queue<(long Time,long Bytes)> history=[];
    readonly Queue<(long Time,long Bytes)> recent=[];
    long receipt, stored, started, size, readSince=-1, writeSince=-1, lastArrival;
    long longestRead, longestWrite, firstData=-1;
    long grantSince=-1, grantTime=-1, connectSince=-1, connectTime=-1, verifySince=-1, verifyTime=-1;
    long lastBucket, firstInRun, bytesOnWire, duration;
    string stage="等候申请", reason="", recovery="", final="";
    bool rangeSafe, wasFast, active;
    long? recoveryExpiry;
    long readDeadline;
    volatile bool requested;
    int attempts;
    internal DateTime When {get;}=DateTime.Now;
    internal long Saved {get{lock(state)return stored;}}
    internal bool Active {get{lock(state)return active;}}
    internal int Attempts {get{lock(state)return attempts;}}
    internal void Grant()
    {
        lock(state){grantSince=now();stage="申请官网 CBZ";}
    }
    internal void Granted()
    {
        lock(state){grantTime=now()-grantSince;grantSince=-1;}
    }
    internal void Connecting()
    {
        lock(state)
        {
            attempts++;connectSince=now();
            stage=attempts==1?"连接整包服务器":"正在重新连接";
        }
    }
    internal void Start(long offset,long? total,bool canResume,string? notice=null,long? allowRecoveryUntil=null,TimeSpan? timeout=null)
    {
        lock(state)
        {
            long t=now();
            if(connectSince>=0)connectTime=Math.Max(0,connectTime)+t-connectSince;
            connectSince=-1;
            if(attempts<=1)started=t;
            if(notice!=null)recovery=notice;
            stored=receipt=offset;size=total??0;
            history.Clear();recent.Clear();
            history.Enqueue((t,offset));recent.Enqueue((t,offset));
            lastBucket=lastArrival=t;firstInRun=-1;
            active=true;wasFast=false;rangeSafe=canResume;
            recoveryExpiry=allowRecoveryUntil;requested=false;
            readDeadline=(long)(timeout??(attempts>1?PackageTimeouts.Default.LastAttempt:
                canResume?PackageTimeouts.Default.Resumable:PackageTimeouts.Default.Ordinary)).TotalMilliseconds;
            stage=offset>0?"断点续传":attempts>1?"重新接收":"接收整包";
        }
    }
    internal void BeginRead(){lock(state)readSince=now();}
    // Only reconnect a throttled, still-live stream if it was previously fast,
    // has made very little progress for 20s, and safe byte-range recovery is possible.
    internal bool EndRead(int count)
    {
        lock(state)
        {
            long t=now();
            if(readSince>=0)longestRead=Math.Max(longestRead,t-readSince);
            readSince=-1;
            if(count<=0)return false;
            receipt+=count;bytesOnWire+=count;lastArrival=t;
            if(firstData<0)firstData=t-started;
            if(firstInRun<0)firstInRun=t;
            if(t-lastBucket<SampleMs)return false;
            lastBucket=t;
            Add(recent,t,DisplayWindow);Add(history,t,SlowWindow);
            if(t-firstInRun>=1500 && Speed(t)>=512*1024)wasFast=true;
            var window=history.Peek();
            return rangeSafe&&attempts==1&&wasFast&&t-firstInRun>=SlowWindow &&
                t-window.Time>=SlowWindow && Speed(t)<32*1024 && receipt-window.Bytes<(t-window.Time)*32*1024d/1000 &&
                EnoughRemaining && longestWrite<2000;
        }
    }
    bool EnoughRemaining=>size-receipt>Math.Max(256*1024,size/50);
    bool CanRequest(long t)
    {
        if(requested||!active||!rangeSafe||attempts!=1||!EnoughRemaining||stored<=0||
            longestWrite>=2000||writeSince>=0&&t-writeSince>=2000||firstInRun<0||
            t-firstInRun<8000||t-lastArrival>=2500||Speed(t)>=128*1024||
            !Engine.FreshForRecovery(recoveryExpiry))return false;
        var from=history.Last(sample=>sample.Time<=t-8000);
        return (receipt-from.Bytes)*1000d/(t-from.Time)<128*1024;
    }
    internal bool CanRequestRecovery {get{lock(state)return CanRequest(now());}}
    internal bool RequestRecovery()
    {
        lock(state)
        {
            if(!CanRequest(now()))return false;
            return requested=true;
        }
    }
    // A manual request waits for a complete block. The stream owner alone
    // changes connections, so a button click cannot race a write or a pause.
    internal string? RecoveryReason(bool slow)
    {
        if(!requested&&!slow)return null;
        lock(state)
        {
            bool manual=requested;requested=false;
            if(!active||attempts!=1||!rangeSafe||!EnoughRemaining||longestWrite>=2000||
                !Engine.FreshForRecovery(recoveryExpiry))return null;
            return manual?"手动重连":"整包长时间接近停滞";
        }
    }
    void Add(Queue<(long Time,long Bytes)> queue,long t,int width)
    {
        // Keep the last sample on or before the window edge as the baseline.
        while(queue.Count>1&&queue.ElementAt(1).Time<=t-width)queue.Dequeue();
        queue.Enqueue((t,receipt));
    }
    internal void BeginWrite(){lock(state)writeSince=now();}
    internal void EndWrite(int count)
    {
        lock(state)
        {
            long t=now();
            if(writeSince>=0)longestWrite=Math.Max(longestWrite,t-writeSince);
            writeSince=-1;stored+=count;
        }
    }
    internal void Retrying(string reason,bool range)
    {
        lock(state)
        {
            duration=now()-started;active=false;rangeSafe=false;
            stage="正在重新连接";this.reason=reason;recovery=range?"请求断点续传":"从头重新接收";
        }
    }
    internal void BodyReceived()
    {
        lock(state)
        {
            duration=now()-started;active=false;stage="接收完成，等待校验";
        }
    }
    internal void Verify()
    {
        lock(state)
        {
            verifySince=now();if(active)duration=verifySince-started;
            active=false;stage="校验整包";
        }
    }
    internal void Finish(string outcome)
    {
        lock(state)
        {
            var t=now();
            if(verifySince>=0){verifyTime=t-verifySince;verifySince=-1;}
            if(active)duration=t-started;
            if(grantSince>=0){grantTime=t-grantSince;grantSince=-1;}
            if(connectSince>=0){connectTime=Math.Max(0,connectTime)+t-connectSince;connectSince=-1;}
            active=false;final=outcome;
        }
    }
    double Speed(long time)
    {
        if(recent.Count==0)return 0;
        var start=recent.Peek();
        return (receipt-start.Bytes)*1000d/Math.Max(200,time-start.Time);
    }
    internal static string Rate(double bytes) => bytes switch
    {
        < 1 => "0 KB/s",
        < 0.1*MiB => Math.Max(1,bytes/1024).ToString("F0",CultureInfo.InvariantCulture)+" KB/s",
        _ => (bytes/MiB).ToString("F1",CultureInfo.InvariantCulture)+" MB/s"
    };
    static string Seconds(long ms)=>ms<0?"—":(ms/1000d).ToString("0.00",CultureInfo.InvariantCulture)+" 秒";
    string State(long t)
    {
        if(final!="")return final;
        if(!active)return stage;
        if(writeSince>=0&&t-writeSince>=2000)return $"等待写盘 {(t-writeSince)/1000} 秒";
        if(readSince>=0&&t-readSince>=2500)return $"等待数据 {(t-readSince)/1000} 秒";
        if(firstInRun<0)return "等待首批数据";
        if(t-lastArrival>=2500)return "正在写入";
        return Rate(Speed(t));
    }
    internal string Progress()
    {
        lock(state)
        {
            string mode=attempts<=1?"官网 CBZ":stage!="断点续传"?"整包重连":"整包续传";
            string amount=$"{stored/(double)MiB:F1}";
            if(size<=0)return $"{mode}  ·  {State(now())}  ·  {amount} MB";
            return $"{mode}  ·  {State(now())}  ·  {amount} / {size/(double)MiB:F1} MB  ·  {Math.Min(100,stored*100/size)}%";
        }
    }
    internal string Hint()
    {
        lock(state)
        {
            long t=now();
            if(active&&requested)return "收到请求，写完当前数据块后尝试续传。无需反复点击。";
            if(CanRequest(t))return "当前速度持续偏低，可用原地址重连一次。若服务器返回完整文件，会从头接收。";
            if(active&&writeSince>=0&&t-writeSince>=2000)
                return "正在等待本机写入。可检查下载盘的可用空间和占用情况。";
            if(active&&readSince>=0&&t-readSince>=2500)
            {
                long remaining=Math.Max(0,(readDeadline-(t-readSince)+999)/1000);
                if(remaining==0)return "等待数据超时，正在处理当前连接。";
                if(attempts>1)return $"已用原地址重连一次。再等 {remaining} 秒仍无数据，将结束本次整包传输。";
                string action=rangeSafe&&stored>0?"尝试断点续传":"尝试从头接收";
                return $"暂时没有新数据。再等 {remaining} 秒仍无数据，若地址有效将{action}。";
            }
            if(final==""&&!active)return verifySince>=0?"正在本机校验文件，完成后会保存到下载目录。":
                reason!=""?"正在尝试恢复同一份文件，不会再次申请整包。":stage+"。开始接收后显示实际速度。";
            if(longestWrite>=2000&&longestWrite>longestRead)
                return "这次有较长的写盘等待。可检查下载盘是否繁忙。";
            if(longestRead>=2500&&longestRead>longestWrite)
                return "这次有较长的收包间隔。可能与服务器或网络有关。";
            return "队列显示最近约 3 秒的速度。下方的均速按整次接收计算，包含传输中的等待时间。";
        }
    }
    internal string Description()
    {
        lock(state)
        {
            var t=now();
            long elapsed=active?t-started:duration;
            string wait=Seconds(Math.Max(longestRead,readSince>=0?t-readSince:0));
            string disk=Seconds(Math.Max(longestWrite,writeSince>=0?t-writeSince:0));
            string average=elapsed>0?Rate(bytesOnWire*1000d/elapsed):"—";
            string text=$"{When:HH:mm:ss}    {State(t)}    ·    已写入 {stored/(double)MiB:F1} MB\n"+
                $"申请 {Seconds(grantSince>=0?t-grantSince:grantTime)}    ·    连接 {Seconds(connectSince>=0?t-connectSince:connectTime)}    ·    校验 {Seconds(verifySince>=0?t-verifySince:verifyTime)}\n"+
                $"首批数据 {Seconds(firstData)}    ·    接收用时 {Seconds(elapsed)}    ·    接收均速 {average}\n最长等数据 {wait}    ·    最长写盘 {disk}";
            if(reason!="")text+="\n"+reason+"，"+recovery;
            else if(active)text+=rangeSafe?"\n断流时可尝试断点续传":"\n本次未确认可安全续传";
            return text;
        }
    }
}
