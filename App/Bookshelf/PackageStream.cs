using System.Buffers;
using System.Net.Http.Headers;
using System.IO.Compression;

namespace NativeShelf.Bookshelf;

internal sealed record PackageTimeouts(TimeSpan Resumable,TimeSpan Ordinary,TimeSpan LastAttempt,TimeSpan RetryDelay)
{
    internal static readonly PackageTimeouts Default=new(TimeSpan.FromSeconds(18),TimeSpan.FromSeconds(40),
        TimeSpan.FromSeconds(50),TimeSpan.FromMilliseconds(750));
}

partial class Engine
{
    internal PackageTimeouts Timeouts {get;init;}=PackageTimeouts.Default;
    internal Func<long>? TransferMilliseconds {get;init;}
    internal readonly Queue<PackageMeter> Transfers=[];
    internal bool ReceivingPackage=>Transfers.Count!=0&&Transfers.Last().Active;
    const long MaxPackageBytes=4L*1024*1024*1024+32L*1024*1024;
    sealed class BrokenBody(string reason):Exception(reason);

    // Keep the same signed resource. A renewed grant is never part of recovery.
    // If-Range needs a strong ETag. A 200 on reconnection replaces the prefix.
    sealed record ResumePoint(long Offset,long Length,EntityTagHeaderValue Tag)
    {
        internal bool Matches(HttpResponseMessage response)
        {
            var headers=response.Content.Headers;
            return response.Headers.ETag is {IsWeak:false} tag && tag.Tag==Tag.Tag &&
                headers.ContentRange is {From:long from,To:long to,Length:long length} range &&
                range.Unit.Equals("bytes",StringComparison.OrdinalIgnoreCase) &&
                from==Offset && to==Length-1 && length==Length &&
                // A chunked body may omit Content-Length. CopyPayload still
                // enforces the exact remaining byte count before verification.
                (headers.ContentLength==null||headers.ContentLength==Length-Offset) && Identity(response);
        }
    }
    static bool Identity(HttpResponseMessage response)=>response.Content.Headers.ContentEncoding
        .All(e=>e.Equals("identity",StringComparison.OrdinalIgnoreCase));
    internal static bool FreshForRecovery(long? expiry)=>expiry>DateTimeOffset.UtcNow.ToUnixTimeSeconds()+30;
    static void CheckTicket(long? expiry)
    {
        if(expiry<=DateTimeOffset.UtcNow.ToUnixTimeSeconds())
            throw new PackageUnavailable("官网整包地址已过期，未重复申请");
    }
    async Task ReceivePackage(Uri address,long? expiry,string temp,PackageMeter meter,Action<string> update,CancellationToken ct)
    {
        ResumePoint? previous=null;
        await using var file=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None,
            128*1024,FileOptions.Asynchronous|FileOptions.SequentialScan);
        for(int attempt=0;attempt<2;attempt++)
        {
            ct.ThrowIfCancellationRequested();
            await Delay429(ct);
            CheckTicket(expiry);
            using var request=new HttpRequestMessage(HttpMethod.Get,address);
            request.Headers.UserAgent.ParseAdd("NHShelf/5.4.3 (Windows x64 desktop reader)");
            request.Headers.AcceptEncoding.ParseAdd("identity");
            if(previous!=null)
            {
                request.Headers.Range=new RangeHeaderValue(previous.Offset,null);
                request.Headers.IfRange=new RangeConditionHeaderValue(previous.Tag);
            }
            meter.Connecting();
            update(attempt==0?"正在连接官网 CBZ":previous!=null?"正在重新连接 · 保留已下载部分":"正在重新连接 · 从头接收");
            // Only a body interruption or an eligible slowdown can repeat the GET.
            // Refusals, rate limits, local I/O and archive errors never retry.
            using var response=await http.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,ct);
            long offset=0;
            long? size=response.Content.Headers.ContentLength;
            string? notice=null;
            if(response.StatusCode==HttpStatusCode.PartialContent)
            {
                if(previous==null||!previous.Matches(response)||file.Position!=previous.Offset)
                    throw new PackageUnavailable("整包续传的文件版本或位置不匹配，已停止合并");
                offset=previous.Offset;size=previous.Length;
                notice=$"已从 {offset/(double)PackageMeter.MiB:F1} MB 处续传";
            }
            else
            {
                PackageStatus(response);
                if(response.Content.Headers.ContentRange!=null)
                    throw new PackageUnavailable("整包响应的文件范围不正确");
                if(previous!=null)notice="服务器返回完整文件，已从头重新接收";
            }
            if(response.Content.Headers.ContentType?.MediaType is "text/html" or "application/json")
                throw new PackageUnavailable("官网没有返回 CBZ 文件");
            if(size>MaxPackageBytes||size<=0)throw new PackageUnavailable("整包大小超出允许范围");
            // Some intermediaries encode even a request for identity. In
            // that case wire offsets cannot be used for the decoded file.
            if(!Identity(response))size=null;
            if(offset==0&&file.Position!=0){file.SetLength(0);file.Position=0;}
            bool resumable=attempt==0 && size>0 && Identity(response) &&
                response.Headers.ETag is {IsWeak:false, Tag:not "*"} &&
                !response.Headers.AcceptRanges.Any(s=>s.Equals("none",StringComparison.OrdinalIgnoreCase));
            bool adaptive=resumable&&FreshForRecovery(expiry)&&response.Headers.AcceptRanges.Any(s=>s.Equals("bytes",StringComparison.OrdinalIgnoreCase));
            var deadline=attempt!=0?Timeouts.LastAttempt:resumable?Timeouts.Resumable:Timeouts.Ordinary;
            meter.Start(offset,size,resumable,notice,adaptive?expiry:null,deadline);
            try
            {
                update(meter.Progress());
                var worker=Task.Run(()=>CopyBody(response.Content,file,meter,offset,size,deadline,ct),ct);
                // Sample on the caller's dispatcher. A busy interface can skip
                // updates without ever blocking socket reads or disk writes.
                try
                {
                    while(!worker.IsCompleted)
                    {
                        if(await Task.WhenAny(worker,Task.Delay(250))==worker)break;
                        if(!worker.IsCompleted&&!ct.IsCancellationRequested)update(meter.Progress());
                    }
                }
                finally {await worker;}
                ct.ThrowIfCancellationRequested();
                return;
            }
            catch(BrokenBody interrupted)
            {
                ct.ThrowIfCancellationRequested();
                if(attempt!=0)throw new PackageUnavailable(interrupted.Message+"，重连后仍未完成");
                if(resumable&&meter.Saved>0&&meter.Saved<size)
                    previous=new(meter.Saved,size!.Value,response.Headers.ETag!);
                meter.Retrying(interrupted.Message,previous!=null);
                response.Dispose();
                CheckTicket(expiry);
                update(interrupted.Message+(previous!=null?"，尝试断点续传":"，尝试重新连接"));
                await Task.Delay(Timeouts.RetryDelay,ct);
            }
        }
        throw new PackageUnavailable("整包未完成");
    }

    static async Task CopyBody(HttpContent content,Stream target,PackageMeter meter,long offset,long? expected,
        TimeSpan idle,CancellationToken ct)
    {
        Stream input;
        try{input=await content.ReadAsStreamAsync(ct).ConfigureAwait(false);}
        catch(Exception ex)when(!ct.IsCancellationRequested&&ex is IOException or HttpRequestException or OperationCanceledException)
        {throw new BrokenBody("读取整包连接中断");}
        await using var source=Decode(input,content.Headers.ContentEncoding);
        await CopyPayload(source,target,meter,offset,expected,idle,ct).ConfigureAwait(false);
        meter.BodyReceived();
    }
    static Stream Decode(Stream input,ICollection<string> encodings)
    {
        if(encodings.Count==0)return input;
        if(encodings.Count==1)
        {
            return encodings.First().ToLowerInvariant() switch
            {
                "identity"=>input,
                "gzip"=>new GZipStream(input,CompressionMode.Decompress),
                "br"=>new BrotliStream(input,CompressionMode.Decompress),
                "deflate"=>new ZLibStream(input,CompressionMode.Decompress),
                _=>throw new PackageUnavailable("整包响应使用了无法识别的压缩方式")
            };
        }
        throw new PackageUnavailable("整包响应包含多重压缩");
    }

    // Only one read and one ordered write can be in progress. Neither buffer
    // can be reused until the write that owns it has completed.
    internal static async Task CopyPayload(Stream source,Stream target,PackageMeter meter,long offset,long? expected,
        TimeSpan idle,CancellationToken ct)
    {
        const int block=128*1024;
        byte[] read=ArrayPool<byte>.Shared.Rent(block), spare=ArrayPool<byte>.Shared.Rent(block);
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);
        ValueTask pending=default;
        long received=offset;
        try
        {
            while(true)
            {
                ct.ThrowIfCancellationRequested();
                // Surface a failed write before trying another read. If an async
                // write fails during a blocked read it cancels that read below.
                if (pending.IsCompleted)
                {
                    var done=pending;pending=default;
                    await done.ConfigureAwait(false);
                }
                int count=0;
                bool slow;
                meter.BeginRead();
                try
                {
                    timeout.CancelAfter(idle);
                    count=await source.ReadAsync(read.AsMemory(0,block),timeout.Token).ConfigureAwait(false);
                }
                catch(OperationCanceledException) when (!ct.IsCancellationRequested)
                {throw new BrokenBody("整包等待数据超时");}
                catch(Exception ex) when(ex is HttpRequestException or IOException)
                {
                    ct.ThrowIfCancellationRequested();
                    throw new BrokenBody("整包连接中断");
                }
                finally
                {
                    timeout.CancelAfter(Timeout.InfiniteTimeSpan);
                    slow=meter.EndRead(count);
                }
                var previous=pending;pending=default;
                await previous.ConfigureAwait(false);
                ct.ThrowIfCancellationRequested();
                if(count==0)break;
                received+=count;
                if(received>MaxPackageBytes||received>expected)throw new PackageUnavailable("整包超过声明大小");
                pending=Write(target,read.AsMemory(0,count),meter,timeout,ct);
                (read,spare)=(spare,read);
                if(meter.RecoveryReason(slow) is {} reason)throw new BrokenBody(reason);
            }
            if(expected.HasValue&&received!=expected)throw new BrokenBody("整包提前结束");
            meter.BeginWrite();
            try{await target.FlushAsync(ct).ConfigureAwait(false);}
            finally{meter.EndWrite(0);}
        }
        finally
        {
            try{await pending.ConfigureAwait(false);}
            finally
            {
                ArrayPool<byte>.Shared.Return(read,clearArray:true);
                ArrayPool<byte>.Shared.Return(spare,clearArray:true);
            }
        }

        static async ValueTask Write(Stream output,ReadOnlyMemory<byte> data,PackageMeter meter,CancellationTokenSource readStop,CancellationToken ct)
        {
            meter.BeginWrite();
            int written=0;
            try
            {
                await output.WriteAsync(data,ct).ConfigureAwait(false);
                written=data.Length;
            }
            catch
            {
                // The caller drains this write before returning either buffer.
                // Preserve the original disk error, even if the read times out.
                readStop.Cancel();
                throw;
            }
            finally{meter.EndWrite(written);}
        }
    }
}
