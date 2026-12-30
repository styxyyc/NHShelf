namespace Shelf;

// The engine owns transfer state, retry, pause and resume. This inbox only records intent.
internal record DownloadRequest(int Id,string Title,string Thumbnail,int Pages,bool AutoStart,string Author="");
internal interface IDownloadSubmission
{
    IReadOnlyList<DownloadRequest> Pending { get; }
    void Submit(IReadOnlyList<DownloadRequest> requests);
}
internal sealed class DownloadInbox(string path) : IDownloadSubmission
{
    public IReadOnlyList<DownloadRequest> Pending {get;private set;} =
        File.Exists(path)?JsonSerializer.Deserialize<DownloadRequest[]>(File.ReadAllText(path)):[];
    public void Submit(IReadOnlyList<DownloadRequest> requests)
    {
        if(requests.Count==0)return;
        var next=Pending.Concat(requests).DistinctBy(t=>t.Id).ToArray();
        if(path!=null){
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllBytes(path+".tmp",JsonSerializer.SerializeToUtf8Bytes(next));
            File.Move(path+".tmp",path,true);
        }
        Pending=next;
    }
}

