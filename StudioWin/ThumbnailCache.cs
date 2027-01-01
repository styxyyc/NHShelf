using System.Security.Cryptography;
using System.Text;

namespace Shelf;

// Mirrors 5.8 Pictures' path key, striped locks and last-use policy.
// Only thumbnail host content is cached. Reader pages keep their own lifetime.
internal sealed class ThumbnailCache
{
    int limit;
    internal void Resize(int mib){
        Volatile.Write(ref limit,mib);
        Trim();
    }
    internal Task<long> MeasureAsync(CancellationToken token)=>Task.Run(()=>{
        long total=0;
        foreach(var file in new DirectoryInfo(folder).EnumerateFiles("*.img")){
            token.ThrowIfCancellationRequested();
            if(file.Exists)total+=file.Length;
        }
        return total;
    },token);
    internal Task ClearAsync(CancellationToken token)=>Task.Run(async ()=>{
        foreach(var file in Directory.EnumerateFiles(folder,"*.img")){
            var gate=locks[(uint)file.GetHashCode()%locks.Length];
            await gate.WaitAsync(token);
            try{File.Delete(file);}
            finally{gate.Release();}
        }
    },token);
    readonly string folder;
    readonly SemaphoreSlim[] locks=Enumerable.Range(0,67).Select(_=>new SemaphoreSlim(1,1)).ToArray();
    long added;
    int pruning;
    internal int Requests,DiskHits,Waiters;
    internal ThumbnailCache(string root,int mib=256)
    {
        limit=mib;
        folder=Path.Combine(root,"pictures");
        Directory.CreateDirectory(folder);
        Trim();
    }
    string FileFor(string path)=>Path.Combine(folder,Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(path.TrimStart('/'))))+".img");
    internal void Invalidate(string path)
    {
        try{File.Delete(FileFor(path));}catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){}
    }
    // Share only active reads in this profile. A canceled waiter never cancels
    // the owner; a canceled owner releases waiters to elect a new one.
    readonly record struct ReadResult(byte[]? Data,System.Runtime.ExceptionServices.ExceptionDispatchInfo? Error);
    readonly Dictionary<string,TaskCompletionSource<ReadResult>> active=[];
    internal int Joined;
    internal async Task<byte[]> Read(string path,Func<CancellationToken,Task<byte[]>> fetch,CancellationToken token)
    {
        string file=FileFor(path);
        while(true){
            token.ThrowIfCancellationRequested();
            TaskCompletionSource<ReadResult> shared;
            bool owner;
            lock(active){
                owner=!active.TryGetValue(file,out shared);
                if(owner)active[file]=shared=new(TaskCreationOptions.RunContinuationsAsynchronously);
            }
            if(!owner){
                Interlocked.Increment(ref Waiters);
                var result=await shared.Task.WaitAsync(token).ConfigureAwait(false);
                result.Error?.Throw();
                if(result.Data==null)continue;
                Interlocked.Increment(ref Joined);
                return result.Data;
            }
            ReadResult resultToShare=default;
            try{
                var data=await ReadFile(file,fetch,token).ConfigureAwait(false);
                resultToShare=new(data,null);
                return data;
            }catch(Exception error) when(error is not OperationCanceledException){
                resultToShare=new(null,System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error));
                throw;
            }finally{
                lock(active)active.Remove(file);
                shared.TrySetResult(resultToShare);
            }
        }
    }
    async Task<byte[]> ReadFile(string file,Func<CancellationToken,Task<byte[]>> fetch,CancellationToken token)
    {
        var gate=locks[(uint)file.GetHashCode()%locks.Length];
        if(gate.CurrentCount==0)Interlocked.Increment(ref Waiters);
        await gate.WaitAsync(token).ConfigureAwait(false);
        try{
            try{
                var disk=await Task.Run(async ()=>{
                    if(!File.Exists(file))return null;
                    var bytes=await File.ReadAllBytesAsync(file,token).ConfigureAwait(false);
                    if(File.GetLastWriteTimeUtc(file)<DateTime.UtcNow.AddHours(-4))File.SetLastWriteTimeUtc(file,DateTime.UtcNow);
                    return bytes;
                },token).ConfigureAwait(false);
                if(disk is {Length:>0}){Interlocked.Increment(ref DiskHits);return disk;}
            }catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){}
            token.ThrowIfCancellationRequested();
            Interlocked.Increment(ref Requests);
            byte[] data=await fetch(token).ConfigureAwait(false);
            string temp=file+"."+Environment.ProcessId+".tmp";
            try{
                await File.WriteAllBytesAsync(temp,data,token).ConfigureAwait(false);
                File.Move(temp,file,true);
                if(Interlocked.Add(ref added,data.Length)>=8*1024*1024)Trim();
            }catch(Exception e) when(e is IOException or UnauthorizedAccessException){}
            finally{try{File.Delete(temp);}catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){}}
            return data;
        }finally{gate.Release();}
    }
    void Trim()
    {
        if(Interlocked.Exchange(ref pruning,1)!=0)return;
        Interlocked.Exchange(ref added,0);
        _=Task.Run(()=>{
            try{
                long size=0;
                foreach(var file in new DirectoryInfo(folder).EnumerateFiles("*.img").OrderByDescending(f=>f.LastWriteTimeUtc)){
                    size+=file.Length;
                    if(size>Volatile.Read(ref limit)*1024L*1024)file.Delete();
                }
            }catch(Exception e) when(e is IOException or UnauthorizedAccessException){}
            finally{Volatile.Write(ref pruning,0);}
        });
    }
}
