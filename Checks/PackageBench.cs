using NativeShelf.Bookshelf;
using NativeShelf.Core;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Windows.Threading;

namespace NativeChecks;

internal static partial class Program
{
    static byte[] DemoPackage(int minimumBytes=196608)
    {
        using var file=new MemoryStream();
        byte[] frame=ReviewArt.Draw(820001, 1, true);
        using (var zip=new ZipArchive(file,ZipArchiveMode.Create,true))
        {
            for (int i=1;file.Length<minimumBytes;i++)
            {
                using var output=zip.CreateEntry(i.ToString("D4")+".png",CompressionLevel.NoCompression).Open();
                output.Write(frame);
            }
        }
        return file.ToArray();
    }
    static Engine TestEngine(HttpClient http)=>new(http,_=>{},()=>default,_=>{}) { Gap=0 };
    static HttpResponseMessage GrantFixture() => Reply(HttpStatusCode.OK,
        """{"url":"https://i1.nhentai.net/fixture/body.cbz?test=temporary-ticket","expires_at":4102444800}""");

    // Feed a synthetic archive in short chunks. One busy dispatcher interval
    // must not pause the actual file transfer, even if the progress UI is late.
    sealed class UiProbe(byte[] bytes,int owner):MemoryStream(bytes,false)
    {
        internal readonly TaskCompletionSource Ready=new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly TaskCompletionSource Release=new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal long CountReceived => Interlocked.Read(ref Received);
        internal int UiCalls,Calls;
        internal long Received,End;
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer,CancellationToken ct=default)
        {
            if(Environment.CurrentManagedThreadId==owner)UiCalls++;
            Calls++;
            Ready.TrySetResult();
            await Release.Task.WaitAsync(ct).ConfigureAwait(false);
            await Task.Yield();
            int n=base.Read(buffer[..Math.Min(buffer.Length,16384)].Span);
            Interlocked.Add(ref Received,n);
            if(n==0||Received==Length)
            {
                Interlocked.CompareExchange(ref End,Stopwatch.GetTimestamp(),0);
            }
            return n;
        }
    }
    static async Task TransferChecks()
    {
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        int ui=Environment.CurrentManagedThreadId;
        string root=Fresh();
        byte[] bytes=DemoPackage(6*1024*1024);
        using var probe=new UiProbe(bytes,ui);
        using var http=new HttpClient(new Wire((r,_)=>Task.FromResult(r.Method==HttpMethod.Post ? GrantFixture() :
            new HttpResponseMessage(HttpStatusCode.OK){Content=new StreamContent(probe)})));
        var db=new Library{Folder=root};
        int wrongThread=0;
        using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(10));
        try
        {
            var task=TestEngine(http).Package(db,820001,"mock",()=>{},s=>{if(Environment.CurrentManagedThreadId!=ui)wrongThread++;},deadline.Token);
            await probe.Ready.Task.WaitAsync(deadline.Token);
            long start=Stopwatch.GetTimestamp();
            probe.Release.SetResult();
            // This is the test application's private dispatcher only.
            Thread.Sleep(650);
            long during=probe.CountReceived;
            var path=await task;
            double time=Stopwatch.GetElapsedTime(start,probe.End).TotalMilliseconds;
            Console.WriteLine($"Dispatcher pause 650 ms, bytes delivered during pause {during}/{bytes.Length}, reads on UI {probe.UiCalls}/{probe.Calls}, source drained in {time:F1} ms");
            Check(File.ReadAllBytes(path).SequenceEqual(bytes)&&db.Grants.Count==1,"file identity and single grant under UI load");
            Check(wrongThread==0,"status callbacks remain on the dispatcher");
            Check(probe.UiCalls==0&&during>bytes.Length/2,"body read and write continue without dispatcher progress");
        }
        finally {probe.Release.TrySetResult();Directory.Delete(root,true);}
        MeterChecks();
        await StreamChecks();
        await RecoveryChecks();
        await AdaptiveChecks(bytes);
        await HttpPackageChecks();
        await TransferWindow();
    }
}
