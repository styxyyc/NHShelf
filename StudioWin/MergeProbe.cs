using Microsoft.UI.Xaml;
using Api=NativeShelf.Core;
namespace Shelf;

public sealed partial class Main
{
    static bool MergeProbe=>Environment.GetCommandLineArgs().Contains("--merge-check");
    sealed class SyntheticDownloads:HttpMessageHandler
    {
        internal static int started,canceled;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req,CancellationToken ct)
        {
            var path=req.RequestUri.AbsolutePath;
            if(path.EndsWith(".png")){
                if(req.Headers.Authorization!=null)throw new Exception("media authorization");
                Interlocked.Increment(ref started);
                try{await Task.Delay(180,ct);}
                catch(OperationCanceledException){Interlocked.Increment(ref canceled);throw;}
                return new(HttpStatusCode.OK){Content=new ByteArrayContent(await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory,"Native.png"),ct))};
            }
            if(!int.TryParse(path.Split('/').Last(),out int id)||req.Headers.Authorization?.Parameter!="synthetic-A")
                return new(HttpStatusCode.Forbidden);
            var pages=Enumerable.Range(1,5).Select(p=>new Api.PageImage(p,$"galleries/{id}/{p}.png",128,128,"")).ToArray();
            var book=new Api.Book(id,new("Sample "+id,"","Sample"),new(pages[0].Path),new(pages[0].Path),[],5,0,pages);
            return new(HttpStatusCode.OK){Content=new ByteArrayContent(Api.Codec.Write(book))};
        }
    }
    async Task CheckMerge(){
        Directory.CreateDirectory(output);
        var trace=Path.Combine(output,"integration.txt");
        File.WriteAllText(trace,"");
        void Check(bool ok,string message){
            if(!ok)throw new Exception(message);
            File.AppendAllText(trace,"PASS "+message+"\n");
        }
        async Task Until(Func<bool> done){
            for(int i=0;i<500&&!done();i++){
                if(manager.Jobs.FirstOrDefault(j=>j.State==Phase.Failed) is Job failed)throw new Exception(failed.Error);
                await Task.Delay(40);
            }
            if(!done())throw new TimeoutException();
        }
        try{
            store=new(DataRoot);
            void Legacy(string home,int id)=>new DownloadInbox(Path.Combine(home,"downloads.json")).Submit([new(id,"Legacy","",5,true)]);
            Legacy(DataRoot,100);
            Legacy(Path.Combine(DataRoot,"account-12"),101);
            UseProfile(null,null);
            Check(manager.Jobs.Single().Request.Id==100 && manager.Jobs.Single().State==Phase.Paused,"guest intent paused");
            void Login()=>UseProfile(new(12,"A"),"synthetic-A");
            Login();
            Check(manager.Jobs.Single().Request.Id==101,"owner legacy only");
            manager.Change(Phase.Removing,manager.Jobs);
            Login();
            Check(manager.Jobs.Length==0,"removed legacy not imported twice");
            Book Make(int id)=>online.Map(new(id,"Sample "+id,Thumbnail:"",NumPages:5));
            Enqueue([Make(201)]);
            await Until(()=>SyntheticDownloads.started>0);
            UseProfile(new(13,"B"),"synthetic-B");
            await Until(()=>SyntheticDownloads.canceled>0);
            Check(manager.Jobs.Length==0 && library.Search().Count==0,"account switch cancels old HTTP and isolates queue");
            Login();
            Check(manager.Jobs.Single().Request.Id==201,"single restored");
            Enqueue([Make(202),Make(203)]);
            await Until(()=>manager.Jobs.Any(j=>j.Done>0));
            Apply(Phase.Paused);
            await Until(()=>manager.Jobs.All(j=>j.Stop==null));
            Login();
            Check(manager.Jobs.Length==3 && manager.Jobs.All(j=>j.State==Phase.Paused),"batch pause persisted");
            Apply(Phase.Waiting);
            await Until(()=>library.Search().Count==3);
            var items=library.Search();
            Check(items.All(i=>File.Exists(i.Path)&&i.Pages==5 && i.SiteId>0&&i.Path.StartsWith(ProfileRoot)),"3 CBZ automatically indexed under owner");
            page="书库";
            ShowList();
            Check(results.Count==3 && LocalBooks("#201").Count==1 && LibraryTools.Visibility==Visibility.Visible,"library view and ID search");
            var file=items[0].Path;
            await OpenArchive(file);
            await Task.Delay(450);
            await readingView.Show(2);
            Check(readingView.Current==2 && readingView.Stats.EndsWith("error="),"reader page 2 "+readingView.Stats);
            CloseReader();
            Login();
            await OpenArchive(file);
            await Task.Delay(450);
            Check(readingView.Current==2 && readingView.Stats.EndsWith("error="),"reader restored 2 "+readingView.Stats);
            CloseReader();
            RemoveLocal(LocalBooks("").First(b=>b.LocalPath==file));
            UseProfile(new(13,"B"),"synthetic-B");
            Check(library.Search().Count==0,"other owner library empty");
            Login();
            Check(library.Search().Count==2 && File.Exists(file),"removed index stays removed on reopen, file retained");
            var report=await Track(library.ImportAsync([file,Path.GetDirectoryName(file)],session.Token));
            Check(library.Search().Count==3 && report.Issues.Count==0,"file and directory import deduplicated");
        }catch(Exception e){File.AppendAllText(trace,e.ToString());}
        finally{manager?.Dispose();session.Cancel();ReleaseLibrary();store?.Dispose();Application.Current.Exit();}
    }
}
