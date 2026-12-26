#nullable disable
namespace NativeShelf.Bookshelf;

// Serialize transfers within a purpose. Other purposes use their own clocks.
sealed class TransferGate{
 readonly PriorityQueue<TaskCompletionSource,(int,long)> waiters=new();
 internal DateTimeOffset Next,SearchTime;
 bool busy;
 long sequence;
 public async Task WaitAsync(CancellationToken ct,int priority=2){
  ct.ThrowIfCancellationRequested();
  var waiter=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
  lock(waiters){
   if(!busy){busy=true;return;}
   waiters.Enqueue(waiter,(priority,++sequence));
  }
  using var registration=ct.Register(()=>waiter.TrySetCanceled(ct));
  await waiter.Task;
 }
 public void Release(){
  lock(waiters){
   while(waiters.TryDequeue(out var w,out _))if(w.TrySetResult())return;
   busy=false;
  }
 }
}
partial class Engine{
 public readonly AsyncLocal<bool> Background=new();
 readonly Dictionary<string,(SemaphoreSlim mutex,int count)> locks=new();
 async Task<T> Serialized<T>(string path,CancellationToken ct,Func<Task<T>> run){
  var pair=locks.GetValueOrDefault(path);
  var mutex=pair.mutex??new SemaphoreSlim(1);
  locks[path]=(mutex,pair.count+1);
  try{
   await mutex.WaitAsync(ct);
   try{return await run();}finally{mutex.Release();}
  }finally{
   int n=locks[path].count-1;
   if(n==0)locks.Remove(path);else locks[path]=(mutex,n);
  }
 }
 internal Pictures SharedArtwork;
 public Task<BitmapSource> Picture(string home,string path,int width,CancellationToken ct,bool offline){
  if(string.IsNullOrEmpty(path))return Task.FromResult<BitmapSource>(null);
  Task<BitmapSource> Load()=>LoadPicture(home,path,width,ct,offline);
  return SharedArtwork==null?Serialized(path,ct,Load):SharedArtwork.SerializePreview(path,ct,Load);
 }
 public Task Detail(Library db,int id,CancellationToken ct){
  var initial=db.Item(id).Thumbs;
  return Serialized("detail/"+id,ct,async()=>{if(initial==db.Item(id).Thumbs||db.Item(id).Thumbs.Length==0)await ReadDetails(db,id,ct);return true;});
 }
}
