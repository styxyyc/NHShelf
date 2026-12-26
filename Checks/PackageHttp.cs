using NativeShelf.Bookshelf;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Text;

namespace NativeChecks;

internal static partial class Program
{
    // Drive the real HTTP parser and content streams entirely in memory.
    // ConnectCallback replaces sockets, DNS, TLS and all outside traffic.
    sealed class HttpFixtureStream(byte[] reply,bool stall):MemoryStream(reply,false)
    {
        readonly MemoryStream request=new();
        readonly TaskCompletionSource closed=new(TaskCreationOptions.RunContinuationsAsynchronously);
        protected override void Dispose(bool disposing)
        {
            if(disposing)closed.TrySetResult();
            base.Dispose(disposing);
        }
        internal string Headers=>Encoding.ASCII.GetString(request.ToArray());
        public override bool CanWrite=>true;
        public override void Write(byte[] buffer,int offset,int count)=>request.Write(buffer,offset,count);
        public override void Write(ReadOnlySpan<byte> bytes)=>request.Write(bytes);
        public override Task WriteAsync(byte[] buffer,int offset,int count,CancellationToken ct)
            =>request.WriteAsync(buffer,offset,count,ct);
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> bytes,CancellationToken ct=default)=>request.WriteAsync(bytes,ct);
        public override async ValueTask<int> ReadAsync(Memory<byte> bytes,CancellationToken ct=default)
        {
            if(Position>=Length&&stall)
            {
                // The HTTP handler may cancel by closing its connection rather
                // than passing a cancellable token to individual socket reads.
                await closed.Task.WaitAsync(TimeSpan.FromSeconds(3),ct).ConfigureAwait(false);
                throw new IOException("connection closed");
            }
            return base.Read(bytes.Span[..Math.Min(8192,bytes.Length)]);
        }
    }
    static async Task HttpPackageChecks()
    {
        byte[] bytes=DemoPackage(900*1024);
        const int cut=301073;
        static byte[] ReplyBytes(string headers,ReadOnlySpan<byte> body)
            =>[..Encoding.ASCII.GetBytes("HTTP/1.1 "+headers+"\r\nConnection: close\r\n\r\n"),..body];
        foreach(string scenario in new[]{"truncated","stalled","gzip","chunked","chunked-range"})
        {
            string root=Fresh();
            try
            {
                byte[] first;
                if(scenario=="gzip")
                {
                    using var memory=new MemoryStream();
                    using(var encoder=new GZipStream(memory,CompressionMode.Compress,true))encoder.Write(bytes);
                    first=ReplyBytes($"200 OK\r\nContent-Length: {memory.Length}\r\nContent-Encoding: gzip",memory.ToArray());
                }
                else if(scenario=="chunked")
                {
                    first=ReplyBytes("200 OK\r\nTransfer-Encoding: chunked",
                        [..Encoding.ASCII.GetBytes($"{bytes.Length:X}\r\n"),..bytes,.."\r\n0\r\n\r\n"u8]);
                }
                else first=ReplyBytes($"200 OK\r\nETag: {Strong}\r\nAccept-Ranges: bytes\r\nContent-Length: {bytes.Length}",bytes.AsSpan(0,cut));
                var rest=ReplyBytes($"206 Partial Content\r\nETag: {Strong}\r\nContent-Range: bytes {cut}-{bytes.Length-1}/{bytes.Length}\r\nContent-Length: {bytes.Length-cut}",bytes.AsSpan(cut));
                if(scenario=="chunked-range")
                    rest=ReplyBytes($"206 Partial Content\r\nETag: {Strong}\r\nContent-Range: bytes {cut}-{bytes.Length-1}/{bytes.Length}\r\nTransfer-Encoding: chunked",
                        [..Encoding.ASCII.GetBytes($"{bytes.Length-cut:X}\r\n"),..bytes.AsSpan(cut),.."\r\n0\r\n\r\n"u8]);
                using var a=new HttpFixtureStream(first,scenario=="stalled");
                using var b=new HttpFixtureStream(rest,false);
                var sockets=Shelf.ArchiveSockets();
                if(sockets.AllowAutoRedirect||sockets.UseCookies||sockets.AutomaticDecompression!=DecompressionMethods.None||
                    sockets.MaxConnectionsPerServer!=1||sockets.MaxResponseDrainSize!=0)throw new Exception("CBZ transport settings changed");
                sockets.UseProxy=false;
                int calls=0,grants=0;
                sockets.ConnectCallback=(_,_)=>ValueTask.FromResult<Stream>(Interlocked.Increment(ref calls) switch
                    {1=>a,2=>b,_=>throw new Exception("Unexpected extra HTTP request")});
                using var archive=new HttpMessageInvoker(sockets);
                using var client=new HttpClient(new Wire(async (request,ct)=>
                {
                    if(request.Method==HttpMethod.Post){grants++;return GrantFixture();}
                    // Never pass a signed URL to the fixture transport.
                    using var proxy=new HttpRequestMessage(HttpMethod.Get,"http://fixture.invalid/bytes");
                    foreach(var h in request.Headers)proxy.Headers.TryAddWithoutValidation(h.Key,h.Value);
                    return await archive.SendAsync(proxy,ct);
                }));
                var idle=TimeSpan.FromMilliseconds(400);
                var engine=new Engine(client,_=>{},()=>default,_=>{}){Gap=0,Timeouts=new(idle,idle,idle,TimeSpan.Zero)};
                using var stop=new CancellationTokenSource(TimeSpan.FromSeconds(6));
                var path=await engine.Package(new Library{Folder=root},820002,"fake-for-test",()=>{},_=>{},stop.Token).WaitAsync(TimeSpan.FromSeconds(8));
                bool partial=scenario is "truncated" or "stalled" or "chunked-range";
                bool range=partial?calls==2&&b.Headers.Contains($"Range: bytes={cut}-\r\n")&&b.Headers.Contains($"If-Range: {Strong}\r\n"):calls==1;
                Check(grants==1&&range&&a.Headers.Contains("Accept-Encoding: identity\r\n")&&
                    !(a.Headers+b.Headers).Contains("Authorization",StringComparison.OrdinalIgnoreCase)&&
                    File.ReadAllBytes(path).SequenceEqual(bytes)&&engine.Transfers.Single().Saved==bytes.Length,
                    $"real HTTP parser with in-memory {scenario} body produces the correct CBZ without extra grants");
            }
            finally{Directory.Delete(root,true);}
        }
    }
}
