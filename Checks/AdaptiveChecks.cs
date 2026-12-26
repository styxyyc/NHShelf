using NativeShelf.Bookshelf;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;

namespace NativeChecks;

internal static partial class Program
{
    // Feed 4 MiB in 4 simulated seconds, then 4 KiB/s. The remaining
    // bytes recover naturally after 28 s unless the policy acts first.
    sealed class SpeedDrop(byte[] bytes):MemoryStream(bytes,false)
    {
        long milliseconds;
        internal long Milliseconds=>Interlocked.Read(ref milliseconds);
        internal long Delivered;
        internal int Step;
        public override ValueTask<int> ReadAsync(Memory<byte> buffer,CancellationToken ct=default)
        {
            ct.ThrowIfCancellationRequested();
            int n=Step++;
            int limit=n is >=32 and <144 ? 1024:128*1024;
            Interlocked.Add(ref milliseconds,n<32?125:250);
            int written=base.Read(buffer.Span[..Math.Min(buffer.Length,limit)]);
            Delivered+=written;
            return ValueTask.FromResult(written);
        }
    }
    static async Task AdaptiveChecks(byte[] bytes)
    {
        foreach(var scenario in new[]{"supported","not-advertised","unknown-expiry","expiring","weak"})
        {
            var root=Fresh();
            using var source=new SpeedDrop(bytes);
            int posts=0,gets=0;
            bool safe=false;
            using var http=new HttpClient(new Wire((req,_)=>{
                if(req.Method==HttpMethod.Post)
                {
                    posts++;
                    string exp=scenario=="unknown-expiry"?"":",\"expires_at\":"+
                        (scenario=="expiring"?DateTimeOffset.UtcNow.ToUnixTimeSeconds()+22:4102444800);
                    return Task.FromResult(Reply(HttpStatusCode.OK,"{\"url\":\"https://i1.nhentai.net/fixture/file.cbz\""+exp+"}"));
                }
                if(++gets==1)return Task.FromResult(Payload(source,bytes.Length,
                    scenario=="weak"?"W/"+Strong:Strong,scenario=="not-advertised"?null:"bytes"));
                int cut=checked((int)source.Delivered);
                safe=req.Headers.Range?.Ranges.Single().From==cut&&req.Headers.IfRange?.EntityTag?.Tag==Strong&&
                    req.Headers.Authorization==null&&source.Milliseconds>=23000&&source.Milliseconds<26000;
                var rest=Payload(new MemoryStream(bytes[cut..],false),bytes.Length-cut);
                rest.StatusCode=HttpStatusCode.PartialContent;
                rest.Content.Headers.ContentRange=new ContentRangeHeaderValue(cut,bytes.Length-1,bytes.Length);
                return Task.FromResult(rest);
            }));
            try
            {
                var engine=new Engine(http,_=>{},()=>default,_=>{})
                {
                    Gap=0,TransferMilliseconds=()=>source.Milliseconds,
                    Timeouts=PackageTimeouts.Default with{RetryDelay=TimeSpan.Zero}
                };
                using var stop=new CancellationTokenSource(TimeSpan.FromSeconds(8));
                string file=await engine.Package(new Library{Folder=root},820003,"demo",()=>{},_=>{},stop.Token);
                bool retaken=scenario=="supported";
                var meter=engine.Transfers.Single();
                if(retaken)Console.WriteLine($"Simulated slowdown: reconnect at {source.Milliseconds} ms, kept {source.Delivered}/{bytes.Length} bytes");
                Check(posts==1&&gets==(retaken?2:1)&&safe==retaken&&meter.Saved==bytes.Length&&
                    meter.Description().Contains("接近停滞")==retaken&&File.ReadAllBytes(file).SequenceEqual(bytes),
                    $"fast-to-stalled transfer ({scenario}) protects saved bytes and uses the correct recovery policy");
            }
            finally{Directory.Delete(root,true);}
        }
    }
}
