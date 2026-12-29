using NativeShelf.Bookshelf;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;

namespace NativeChecks;

internal static partial class Program
{
    const string Strong="\"fixture-v1\"";
    static HttpResponseMessage Payload(Stream stream,long? length,string? tag=Strong,string? ranges="bytes")
    {
        var result=new HttpResponseMessage(HttpStatusCode.OK){Content=new StreamContent(stream)};
        if(length!=null)result.Content.Headers.ContentLength=length;
        if(tag!=null)result.Headers.ETag=EntityTagHeaderValue.Parse(tag);
        if(ranges!=null)result.Headers.AcceptRanges.Add(ranges);
        return result;
    }
    static async Task RecoveryChecks(bool firstOnly=false)
    {
        byte[] bytes=DemoPackage(440*1024);
        byte[] replacement=DemoPackage(160*1024);
        const int cut=131071;
        int length=bytes.Length;
        var prefix=bytes[..cut];
        var suffix=bytes[cut..];
        HttpResponseMessage Short(string? tag=Strong,string? ranges="bytes")=>Payload(new MemoryStream(prefix,false),length,tag,ranges);
        HttpResponseMessage Rest(string? tag=Strong,int shift=0,int total=0,int trim=0,int adjust=0)
        {
            var response=Payload(new MemoryStream(suffix,false),suffix.Length+adjust,tag);
            response.StatusCode=HttpStatusCode.PartialContent;
            response.Content.Headers.ContentRange=new ContentRangeHeaderValue(cut+shift,length-1-trim,length+total);
            return response;
        }
        HttpResponseMessage Full()=>Payload(new MemoryStream(replacement,false),replacement.Length,"\"fresh\"");
        async Task Case(string label,Func<HttpResponseMessage> first,Func<HttpResponseMessage>? second=null,
            byte[]? expected=null,bool range=true,bool halt=false,bool limited=false,bool expired=false,bool cancel=false,
            bool stopAtDelay=false,string diagnostic="")
        {
            string root=Fresh();
            int posts=0,gets=0,saves=0;
            bool headers=true;
            using var guard=new CancellationTokenSource(TimeSpan.FromSeconds(6));
            using var cts=CancellationTokenSource.CreateLinkedTokenSource(guard.Token);
            using var http=new HttpClient(new Wire((r,token)=>{
                token.ThrowIfCancellationRequested();
                if(r.Method==HttpMethod.Post)
                {
                    posts++;
                    headers&=r.Headers.Authorization is {Scheme:"Key",Parameter:"test-only"}&&
                        r.RequestUri!.PathAndQuery.EndsWith("/download?format=cbz");
                    return Task.FromResult(expired?Reply(HttpStatusCode.OK,
                        """{"url":"https://i1.nhentai.net/fixture/body.cbz?test=temporary-ticket","expires_at":123}"""):GrantFixture());
                }
                gets++;
                headers&=r.Method==HttpMethod.Get&&r.Headers.Authorization==null&&
                    r.RequestUri!.AbsoluteUri=="https://i1.nhentai.net/fixture/body.cbz?test=temporary-ticket"&&
                    r.Headers.AcceptEncoding.Any(e=>e.Value=="identity");
                if(gets==2&&range)
                    headers&=r.Headers.Range?.Ranges.Single() is {From:cut,To:null}&&
                        r.Headers.IfRange?.EntityTag is {IsWeak:false,Tag:Strong};
                else headers&=r.Headers.Range==null&&r.Headers.IfRange==null;
                if(gets>2||gets>1&&second==null)throw new Exception("Unexpected replay "+label);
                return Task.FromResult(gets==1?first():second!());
            }));
            TimeSpan idle=TimeSpan.FromMilliseconds(cancel?3000:180);
            DateTimeOffset hold=default;
            var engine=new Engine(http,_=>{},()=>hold,value=>hold=value)
                {Gap=0,Timeouts=new(idle,idle,idle,TimeSpan.FromMilliseconds(15))};
            var db=new Library{Folder=root};
            try
            {
                string? path=null;
                bool failed=false;
                try
                {
                    var work=engine.Package(db,820001,"test-only",()=>saves++,s=>{
                        if(stopAtDelay&&s.Contains("尝试"))cts.Cancel();
                    },cts.Token);
                    if(cancel)
                    {
                        await Until(()=>engine.ReceivingPackage&&engine.Transfers.Last().Saved==cut,2000);
                        cts.Cancel();
                    }
                    path=await work;
                }
                catch(PackageUnavailable)when(expected==null&&!halt&&!cancel&&!stopAtDelay){failed=true;}
                catch(Halt)when(halt){failed=true;}
                catch(OperationCanceledException)when((cancel||stopAtDelay)&&cts.IsCancellationRequested){failed=true;}
                var entry=engine.Transfers.Single();
                var info=entry.Description()+" "+entry.Hint();
                bool details=!info.Contains("test-only")&&!info.Contains("temporary-ticket")&&!info.Contains("820001")&&
                    !info.Contains("http")&&!info.Contains(root)&&info.Contains(diagnostic);
                bool files=!Directory.EnumerateFiles(root,"*.part",SearchOption.AllDirectories).Any()&&
                    (expected==null?failed&&!Directory.EnumerateFiles(root,"*.cbz",SearchOption.AllDirectories).Any():
                    !failed&&path!=null&&File.ReadAllBytes(path).SequenceEqual(expected)&&entry.Saved==expected.Length);
                bool counts=posts==1&&gets==(expired?0:second==null?1:2)&&entry.Attempts==gets&&saves==1&&db.Grants.Count==1;
                bool status=limited?hold>DateTimeOffset.UtcNow&&engine.ServerUntil>DateTimeOffset.UtcNow:hold==default;
                if(!(counts&&headers&&files&&status&&details))Console.WriteLine($"post={posts} get={gets} headers={headers} files={files} counts={counts} status={status} details={details}");
                Check(counts&&headers&&files&&status&&details&&!guard.IsCancellationRequested&&!engine.ReceivingPackage,label);
            }
            finally{Directory.Delete(root,true);}
        }
        await Case("truncated body uses exactly one anonymous Range GET with the same strong If-Range",
            ()=>Short(),()=>Rest(),bytes,diagnostic:"续传");
        if (firstOnly) return;
        await Case("connection reset keeps the exact unaligned saved offset and verifies all bytes",
            ()=>Payload(new WaitingStream(prefix,true),length),()=>Rest(),bytes,diagnostic:"连接中断");
        await Case("an idle response body times out independently of the HTTP headers and resumes once",
            ()=>Payload(new WaitingStream(prefix),length),()=>Rest(),bytes,diagnostic:"等待数据超时");
        await Case("a 200 response to Range replaces rather than appends a different complete file",
            ()=>Short(),Full,replacement,diagnostic:"服务器返回完整文件");
        await Case("no ETag uses a clean full GET",()=>Short(null),Full,replacement,range:false);
        await Case("weak ETag is never used for If-Range",()=>Short("W/"+Strong),Full,replacement,range:false);
        await Case("Accept-Ranges none prevents range reuse",()=>Short(Strong,"none"),Full,replacement,range:false);
        await Case("response without length streams through archive validation",
            ()=>Payload(new NoLengthStream(bytes),null),expected:bytes);
        await Case("recovery rejected when the file version changes",()=>Short(),()=>Rest("\"fixture-v2\""));
        await Case("missing ETag on a partial response fails closed",()=>Short(),()=>Rest(null));
        await Case("weak ETag on a partial response fails closed",()=>Short(),()=>Rest("W/"+Strong));
        await Case("wrong Content-Range offset rejected",()=>Short(),()=>Rest(shift:1));
        await Case("wrong Content-Range total rejected",()=>Short(),()=>Rest(total:1));
        await Case("incomplete Content-Range end rejected",()=>Short(),()=>Rest(trim:1));
        await Case("inconsistent remaining Content-Length rejected",()=>Short(),()=>Rest(adjust:1));
        await Case("short chunked range body rejected after exact byte count",()=>Short(),()=>{
            var r=Rest();r.Content=new StreamContent(new NoLengthStream(suffix[..^32]));
            r.Content.Headers.ContentRange=new ContentRangeHeaderValue(cut,length-1,length);return r;
        },diagnostic:"重连后仍未完成");
        await Case("surplus chunked range data is never appended beyond the declared file",()=>Short(),()=>{
            var r=Rest();r.Content=new StreamContent(new NoLengthStream([..suffix,1]));
            r.Content.Headers.ContentRange=new ContentRangeHeaderValue(cut,length-1,length);return r;
        },diagnostic:"超过声明大小");
        await Case("unexpected partial response to initial GET rejected",()=>Rest());
        await Case("second disconnect stops without extra GET or grant",()=>Short(),()=>{
            var r=Rest();r.Content=new StreamContent(new MemoryStream(suffix[..2048],false));
            r.Content.Headers.ContentLength=suffix.Length;
            r.Content.Headers.ContentRange=new ContentRangeHeaderValue(cut,length-1,length);return r;
        },diagnostic:"重连后仍未完成");
        await Case("expiry stops a stale ticket before the first GET",Full,expired:true,diagnostic:"已过期");
        await Case("401 does not repeat the download or write a CBZ",()=>Reply(HttpStatusCode.Unauthorized),halt:true);
        await Case("403 during recovery halts instead of requesting another grant",()=>Short(),()=>Reply(HttpStatusCode.Forbidden),halt:true);
        await Case("429 preserves shared cooldown without automatic replay",()=>Reply(HttpStatusCode.TooManyRequests),limited:true);
        await Case("server unavailability is not retried as a stalled body",()=>Reply(HttpStatusCode.ServiceUnavailable));
        await Case("oversized Content-Length rejected before reading",()=>Payload(new MemoryStream(prefix,false),5L<<30));
        await Case("invalid archive does not repeat or leave a final file",()=>Payload(new MemoryStream(prefix,false),cut));
        byte[] corrupt=(byte[])bytes.Clone();corrupt[160]^=1;
        await Case("CRC mismatch leaves no file and causes no network retry",()=>Payload(new MemoryStream(corrupt,false),length));
        await Case("pause cancels a blocked read and removes temporary data",()=>Payload(new WaitingStream(prefix),length),cancel:true);
        await Case("pause during recovery delay prevents another GET",()=>Short(),stopAtDelay:true);
    }
    sealed class NoLengthStream(byte[] bytes):MemoryStream(bytes,false)
    {
        public override bool CanSeek=>false;
    }
}
