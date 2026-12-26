namespace NativeShelf.UI;

// Viewport owner. No work starts until a dwell. The same two media lanes
// are shared by initial samples, optional rotation and manual scrubbing.
internal sealed class HoverBuffer(Catalog api,Pictures pictures,Func<int,string[]> local)
{
    internal const long Limit=16L*1024*1024;
    internal sealed class Clip(int id)
    {
        internal readonly int Id=id;
        internal string[]? Paths;
        internal int[] Valid=[], First=[], Next=[];
        internal Task<string[]>? Manifest;
        internal CancellationTokenSource Requests=new();
        internal readonly Dictionary<int,Task<BitmapSource?>> Loading=[];
        internal readonly Dictionary<int,BitmapSource> Frames=[];
        internal long Touched;
        internal void Reset()
        {
            var old=Requests;Requests=new();
            Manifest=null;Loading.Clear();
            old.Cancel();old.Dispose();
        }
        internal void Initialize(string[] paths)
        {
            Paths=paths;
            Valid=Enumerable.Range(0,paths.Length).Where(i=>MediaAddress.ValidPath(paths[i]))
                .DistinctBy(i=>paths[i].TrimStart('/')).ToArray();
            // Stay within each third of the work. Ignore cover/credits on
            // longer books. Stable picks on re-entry allow thumbnail reuse.
            int n=Valid.Length,count=Math.Min(n,3);
            int skip=n>=9?1:0;
            var random=new Random(unchecked(Id*397+n));
            First=new int[count];Next=new int[count];
            for(int i=0;i<count;i++)
            {
                int start=skip+(n-2*skip)*i/count;
                int end=skip+(n-2*skip)*(i+1)/count;
                int mid=(start+end)/2;
                First[i]=random.Next(start,Math.Max(start+1,mid));
                Next[i]=random.Next(mid,end);
            }
        }
        internal int[] Around(double fraction)
        {
            int count=Math.Min(Valid.Length,3);
            int start=Math.Clamp((int)(fraction*Valid.Length)-1,0,Valid.Length-count);
            return [..Enumerable.Range(start,count)];
        }
    }
    readonly Dictionary<int,Clip> clips=[];
    readonly SemaphoreSlim lanes=new(2);
    internal long Bytes { get; private set; }
    internal int Count=>clips.Values.Sum(c=>c.Frames.Count);
    internal int[] View=>clips.Keys.ToArray();
    internal int InFlight=>clips.Values.Sum(c=>c.Loading.Count+(c.Manifest!=null?1:0));
    internal Clip? Find(int id)=>clips.GetValueOrDefault(id);
    internal void Restrict(int[] visible)
    {
        var ids=visible.ToHashSet();
        foreach(var (id,clip) in clips.Where(pair=>!ids.Contains(pair.Key)).ToArray())
        {
            clips.Remove(id);
            foreach(int i in clip.Frames.Keys.ToArray())Drop(clip,i);
            clip.Requests.Cancel();clip.Requests.Dispose();
            clip.Paths=null;clip.Manifest=null;clip.Valid=[];clip.Loading.Clear();
        }
        foreach(int id in ids)if(id>0&&!clips.ContainsKey(id))clips[id]=new(id);
    }
    internal async Task<bool> Prepare(Clip clip,CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if(Find(clip.Id)!=clip)return false;
        clip.Touched=Stopwatch.GetTimestamp();
        if(clip.Paths!=null)return clip.Valid.Length!=0;
        string[] paths=local(clip.Id);
        if(!paths.Any(MediaAddress.ValidPath))
        {
            var generation=clip.Requests.Token;
            var pending=clip.Manifest??=api.PreviewPaths(clip.Id,false,generation);
            try{paths=await pending.WaitAsync(ct);}
            finally{if(clip.Manifest==pending&&pending.IsCompleted)clip.Manifest=null;}
            generation.ThrowIfCancellationRequested();
        }
        ct.ThrowIfCancellationRequested();
        clip.Initialize(paths);
        return clip.Valid.Length!=0;
    }
    static long Size(BitmapSource b)=>(long)b.PixelWidth*b.PixelHeight*Math.Max(4,(b.Format.BitsPerPixel+7)/8);
    void Drop(Clip clip,int index)
    {
        if(clip.Frames.Remove(index,out var f))Bytes-=Size(f);
    }
    internal void Trim(Clip clip,int[]? manual=null)
    {
        foreach(int i in clip.Frames.Keys.ToArray())
            if(!clip.First.Contains(i)&&!clip.Next.Contains(i)&&manual?.Contains(i)!=true)Drop(clip,i);
    }
    internal void Park(Clip clip)
    {
        if(Find(clip.Id)!=clip)return;
        clip.Reset();Trim(clip);
    }
    internal Task<BitmapSource?> Frame(Clip clip,int i)
    {
        if(Find(clip.Id)!=clip||clip.Paths==null||i<0||i>=clip.Valid.Length)return Task.FromResult<BitmapSource?>(null);
        if(clip.Frames.TryGetValue(i,out var cached))return Task.FromResult<BitmapSource?>(cached);
        if(clip.Loading.TryGetValue(i,out var task))return task;
        var next=Fetch(clip,i,clip.Paths[clip.Valid[i]],clip.Requests.Token);
        clip.Loading[i]=next;
        return next;
    }
    async Task<BitmapSource?> Fetch(Clip clip,int i,string path,CancellationToken ct)
    {
        await Task.Yield();
        try
        {
            await lanes.WaitAsync(ct);
            BitmapSource image;
            try{image=await pictures.PreviewFrame(path,ct);}
            finally{lanes.Release();}
            ct.ThrowIfCancellationRequested();
            if(Find(clip.Id)!=clip)return null;
            long bytes=Size(image);
            if(bytes>Limit)return null;
            if(Bytes+bytes>Limit)
            {
                foreach(var parked in clips.Values.Where(c=>c!=clip&&c.Frames.Count>0).OrderBy(c=>c.Touched))
                {
                    foreach(int frame in parked.Frames.Keys.ToArray())Drop(parked,frame);
                    if(Bytes+bytes<=Limit)break;
                }
            }
            if(Bytes+bytes>Limit)return null;
            clip.Frames[i]=image;Bytes+=bytes;
            return image;
        }
        catch(Exception e) when(e is not OutOfMemoryException) {return null;}
        finally {if(!ct.IsCancellationRequested)clip.Loading.Remove(i);}
    }
}
