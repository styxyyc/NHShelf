using Api=NativeShelf.Core;
namespace Shelf;

internal enum DownloadMode { Automatic, Pages, Official }
internal record Options(string Folder,int Tasks=2,int Images=2,bool ByArtist=false,bool KeepBoth=false,
    bool Package=false,bool Metadata=true,bool Retry=true,bool Auto=true,DownloadMode? Mode=null)
{
    // Missing mode is a pre-upgrade queue. Keep the original explicit preference.
    internal DownloadMode Method=>Mode??(Package?DownloadMode.Official:DownloadMode.Pages);
    internal Options Normalize()=>this with{
        Tasks=Math.Clamp(Tasks,1,4),Images=Math.Clamp(Images,1,4),
        Mode=Enum.IsDefined(Method)?Method:DownloadMode.Pages,Package=Method==DownloadMode.Official
    };
}
internal enum Phase { Waiting, Running, Paused, Failed, Completed, Removing }
internal sealed class Job
{
    public DownloadRequest Request {get;init;}
    public string Key {get;init;}=Guid.NewGuid().ToString("N");
    public Phase State {get;set;}
    public bool Indexed {get;set;}
    public string Destination {get;set;}
    public string File {get;set;}
    public string Error {get;set;}
    public string Author {get;set;}
    public Api.Book Metadata {get;set;}
    [System.Text.Json.Serialization.JsonInclude] public int Done;
    internal long Bytes,Last,Tick;
    internal string Note;
    internal CancellationTokenSource Stop;
    internal string IndexedEdition=>Indexed && State==Phase.Completed && Metadata!=null
        ?Book.WebEdition(Metadata.Id,Metadata.Cover.Path,Metadata.NumPages):null;
    internal int Total=>Metadata?.NumPages??Request.Pages;
}
internal record DownloadResult(string Path,Api.Book Metadata);
internal sealed class DownloadQueue : IDownloadSubmission, IDisposable
{
    record Store(Options Settings,List<Job> Jobs,bool Hold=false);
    bool hold;
    readonly string path;
    readonly object gate=new();
    readonly List<Job> jobs;
    readonly Func<Job,Options,CancellationToken,Task<string>> transfer;
    bool closed;
    internal Options Settings {get;private set;}
    internal event Action<DownloadResult> Completed;
    internal event Action<string> Warning;
    internal Job Find(int id){lock(gate)return jobs.FirstOrDefault(j=>j.Request.Id==id);}
    internal Job[] Jobs {get{lock(gate)return jobs.ToArray();}}
    public IReadOnlyList<DownloadRequest> Pending=>Jobs.Select(j=>j.Request).ToArray();

    internal bool Damaged {get;private set;}
    internal DownloadQueue(string root,Func<Job,Options,CancellationToken,Task<string>> run)
    {
        path=Path.Combine(root,"queue.json");
        Directory.CreateDirectory(root);
        transfer=run;
        Store saved=null;
        if(File.Exists(path)){
            try{
                saved=JsonSerializer.Deserialize<Store>(File.ReadAllBytes(path));
                if(saved?.Jobs==null || saved.Jobs.Any(j=>j?.Request==null))throw new JsonException();
            }catch(JsonException){
                Damaged=true;
                saved=null;
            }
        }
        Settings=saved?.Settings?.Normalize()??new(Path.Combine(root,"Files"),Mode:DownloadMode.Automatic);
        jobs=saved?.Jobs??[];
        hold=saved?.Hold??false;
        jobs.RemoveAll(j=>j.State==Phase.Removing);
        foreach(var j in jobs){
            j.Destination??=Settings.Folder;
            if(j.State==Phase.Running)j.State=Phase.Waiting;

            if(j.State==Phase.Completed)j.Done=j.Total;
        }
    }
    void Save(){
        File.WriteAllBytes(path+".tmp",JsonSerializer.SerializeToUtf8Bytes(new Store(Settings,jobs,hold)));
        if(Damaged){
            File.Replace(path+".tmp",path,path+"."+Guid.NewGuid().ToString("N")+".invalid");
            Damaged=false;
        }else File.Move(path+".tmp",path,true);
    }
    public void Submit(IReadOnlyList<DownloadRequest> requests){
        lock(gate){
            int before=jobs.Count;
            foreach(var r in requests)
                if(!jobs.Any(j=>j.Request.Id==r.Id&&j.State!=Phase.Removing))jobs.Add(new(){Request=r,Author=r.Author,Destination=Settings.Folder,
                    State=r.AutoStart&&Settings.Auto&&!hold?Phase.Waiting:Phase.Paused});
            try{Save();}catch{jobs.RemoveRange(before,jobs.Count-before);throw;}
            Pump();
        }
    }
    internal void MarkIndexed(string file){
        lock(gate){
            var job=jobs.Find(j=>j.File==file && j.State==Phase.Completed);
            if(job==null || closed)return;
            job.Indexed=true;
            Save();
        }
    }
    internal void Configure(Options value){
        lock(gate){
            ObjectDisposedException.ThrowIf(closed,this);
            var previous=Settings;
            Settings=value.Normalize();
            try{Save();}catch{Settings=previous;throw;}
            Pump();
        }
    }
    internal void Change(Phase target,IEnumerable<Job> selected=null,bool retry=false){
        lock(gate){
            var previous=jobs.Select(j=>(Job:j,j.State)).ToArray();
            bool wasHeld=hold;
            if(selected==null&&!retry)hold=target==Phase.Paused;
            foreach(var j in selected??jobs.ToArray()){
                if(target==Phase.Waiting){
                    if(j.State==(retry?Phase.Failed:Phase.Paused))j.State=Phase.Waiting;
                }else if(target==Phase.Removing || target==Phase.Paused && j.State is Phase.Waiting or Phase.Running){
                    j.State=target;
                    if(target==Phase.Removing&&j.Stop==null)jobs.Remove(j);
                }
            }
            if(target!=Phase.Paused && !jobs.Any(j=>j.State==Phase.Paused))hold=false;
            try{Save();}catch{
                hold=wasHeld;
                jobs.Clear();
                foreach(var item in previous){item.Job.State=item.State;jobs.Add(item.Job);}
                throw;
            }
            foreach(var j in jobs)
                if(j.State is Phase.Paused or Phase.Removing)j.Stop?.Cancel();
            Pump();
        }
    }
    internal void Pump(){
        lock(gate){
            if(closed)return;
            int slots=Settings.Tasks-jobs.Count(j=>j.Stop!=null);
            foreach(var j in jobs.Where(j=>j.State==Phase.Waiting&&j.Stop==null).Take(slots).ToArray()){
                j.Stop=new();
                j.State=Phase.Running;
                j.Done=0;j.Bytes=j.Last=0;j.Tick=Environment.TickCount64;
                j.Note=j.Error=null;
                var opt=Settings with{Folder=j.Destination??Settings.Folder};
                _=Task.Run(()=>Run(j,opt));
            }
        }
    }
    async Task Run(Job j,Options opt){
        string file=null,error=null;
        try{file=await transfer(j,opt,j.Stop.Token);}
        catch(OperationCanceledException) when(j.Stop.IsCancellationRequested){}
        catch(Exception e){error=e is HttpRequestException?"连接失败，请重试":e.Message;}
        lock(gate){
            j.Stop.Dispose();j.Stop=null;
            if(j.State==Phase.Removing)jobs.Remove(j);
            else if(file!=null){
                j.File=file;j.State=Phase.Completed;j.Done=j.Total;
            }else if(j.State==Phase.Running&&!closed){
                j.Error=error??"传输中断";j.State=Phase.Failed;
            }
            if(closed)return;
            try{Save();}catch(Exception e) when(e is IOException or UnauthorizedAccessException){Warning?.Invoke("下载记录保存失败");}
            Pump();
        }
        if(file!=null)Completed?.Invoke(new(file,j.Metadata));
    }
    public void Dispose(){
        lock(gate){
            closed=true;
            foreach(var j in jobs)j.Stop?.Cancel();
        }
    }
}
