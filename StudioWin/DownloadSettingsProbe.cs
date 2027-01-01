using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Automation;
using NativeShelf.Bookshelf;
using System.IO.Compression;
using Api=NativeShelf.Core;

namespace Shelf;
public sealed partial class Main
{
    sealed class FixturePackage(byte[] bytes):HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
            =>Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){Content=new ByteArrayContent(bytes)});
    }

    async Task CheckDownloadPreferences()
    {
        var trace=Path.Combine(output,"download-preferences.txt");
        File.WriteAllText(trace,"");
        void Check(bool ok,string label){
            if(!ok)throw new Exception(label);
            File.AppendAllText(trace,"PASS "+label+"\n");
        }
        Check(AppWindow.Position.X< -10000 && DataRoot==checkRoot && !AppWindow.IsShownInSwitchers,"offscreen / isolated");
        page="设置";
        ShowPreferences();
        OpenSettingsGroup("下载");
        await Task.Delay(450);
        T Editor<T>(string name) where T:FrameworkElement=>((StackPanel)settingSections["下载"].Content).Children.OfType<Grid>()
            .SelectMany(g=>g.Children.OfType<T>()).Single(e=>AutomationProperties.GetName(e)==name);
        var mode=Editor<ComboBox>("下载方式");
        var meta=Editor<ToggleSwitch>("保存作品信息");
        var count=Editor<ComboBox>("每本同时下载的图片数量");
        var retry=Editor<ToggleSwitch>("图片下载失败后自动重试");
        Check(mode.SelectedIndex==0 && mode.IsLoaded,"automatic default");
        meta.IsOn=false;
        count.SelectedIndex=3;
        retry.IsOn=false;
        Editor<ComboBox>("文件命名方式").SelectedIndex=1;
        mode.SelectedIndex=2;
        await Task.Delay(200);
        bool Rows(Visibility visibility)=>new FrameworkElement[]{count,retry,meta}.All(e=>((FrameworkElement)e.Parent).Visibility==visibility);
        Check(Rows(Visibility.Collapsed) && manager.Settings.Method==DownloadMode.Official,"official hides all page controls");
        await Shot("download-official",100);
        mode.SelectedIndex=1;
        await Task.Delay(200);
        Check(Rows(Visibility.Visible) && manager.Settings is {Images:4,Retry:false,Metadata:false,ByArtist:true,Method:DownloadMode.Pages},"pages restores saved choices");
        Check(Engine.FileName(manager.Settings,123456,"作品名称","作者名称")=="[作者名称] 作品名称 [NH-123456].cbz","actual file naming");
        await Shot("download-pages",100);

        var broken=Directory.CreateDirectory(Path.Combine(checkRoot,"broken")).FullName;
        File.WriteAllText(Path.Combine(broken,"queue.json"),"{");
        using(var repaired=new DownloadQueue(broken,(_,_,_)=>throw new InvalidOperationException())){
            Check(repaired.Damaged && repaired.Jobs.Length==0,"invalid queue does not start transfers");
            repaired.Configure(repaired.Settings);
            Check(!repaired.Damaged && File.ReadAllText(Directory.GetFiles(broken,"*.invalid").Single())=="{","original damaged queue preserved");
        }
        var blocker=Path.Combine(checkRoot,"Downloads6","queue.json.tmp");
        Directory.CreateDirectory(blocker);
        mode.SelectedIndex=0;
        await Task.Delay(250);
        Check(manager.Settings.Method==DownloadMode.Pages && Editor<ComboBox>("下载方式").SelectedIndex==1,
            "failed UI save restores persisted selection");
        Directory.Delete(blocker);
        string root=Path.Combine(checkRoot,"legacy");
        Directory.CreateDirectory(root);
        string file=Path.Combine(root,"queue.json");
        string original=Path.Combine(root,"original");
        var request=new DownloadRequest(7,"Fixture","",4,true);
        File.WriteAllText(file,JsonSerializer.Serialize(new{Settings=new{Folder=original,Package=true},Hold=true,
            Jobs=new[]{new{Request=request,State=Phase.Paused}}}));
        int starts=0;
        Task<string> Run(Job j,Options opt,CancellationToken ct){
            Interlocked.Increment(ref starts);
            return Task.FromResult(Path.Combine(opt.Folder,"sample.cbz"));
        }
        using(var q=new DownloadQueue(root,Run)){
            Check(q.Settings.Method==DownloadMode.Official && q.Jobs.Single().Destination==original,"legacy true and original folder");
            var previous=q.Settings;
            Directory.CreateDirectory(file+".tmp");
            try{q.Configure(previous with{Tasks=3});throw new Exception("write succeeded");}
            catch(Exception e) when(e is IOException or UnauthorizedAccessException){}
            try{q.Change(Phase.Waiting);throw new Exception("resume succeeded");}
            catch(Exception e) when(e is IOException or UnauthorizedAccessException){}
            Check(q.Settings==previous && q.Jobs.Single().State==Phase.Paused,"save failure rolls back settings and resume");
            Directory.Delete(file+".tmp");
            q.Configure(previous with{Folder=root,Mode=DownloadMode.Automatic});
            q.Submit([request with{Id=8}]);
        }
        using(var q=new DownloadQueue(root,Run)){
            q.Pump();
            Check(starts==0 && q.Jobs.All(j=>j.State==Phase.Paused) && q.Settings.Method==DownloadMode.Automatic,"manual hold across restart");
            q.Change(Phase.Waiting);
            for(int n=0;n<100 && q.Jobs.Any(j=>j.State!=Phase.Completed);n++)await Task.Delay(15);
            Check(q.Jobs[0].File==Path.Combine(original,"sample.cbz") && q.Jobs[1].File==Path.Combine(root,"sample.cbz"),"old and new job destinations");
        }
        Check(JsonSerializer.Deserialize<Options>("{\"Folder\":\"test\",\"Package\":false}").Method==DownloadMode.Pages,"legacy false");
        byte[] png=await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory,"Native.png"));
        var stream=new MemoryStream();
        using(var zip=new ZipArchive(stream,ZipArchiveMode.Create,true))
            for(int i=1;i<=4;i++){using var entry=zip.CreateEntry(i+".png").Open();entry.Write(png);}
        using var client=new HttpClient(new FixturePackage(stream.ToArray()));
        var engine=new Engine{http=client};
        int grants=0,media=0,active=0,peak=0;
        object sync=new();
        async Task<byte[]> Image(string path,CancellationToken token){
            lock(sync){media++;peak=Math.Max(peak,++active);}
            try{await Task.Delay(30,token);return png;}
            finally{lock(sync)active--;}
        }
        Task<Uri> Grant(CancellationToken token){grants++;return Task.FromResult(new Uri("https://fixture.invalid/book.cbz"));}
        Task<Uri> Deny(CancellationToken token)=>throw new Api.UserError("denied",Api.ErrorKind.Auth);
        Task<string> Fetch(int id,DownloadMode method,Func<CancellationToken,Task<Uri>> grant){
            var pages=Enumerable.Range(1,4).Select(p=>new Api.PageImage(p,$"galleries/{id}/{p}.png",128,128,"")).ToArray();
            var data=new Api.Book(id,new("Sample","",""),new(pages[0].Path),new(pages[0].Path),[],4,0,pages);
            return engine.Fetch(new Job{Request=request with{Id=id}},new Options(root,Images:4,Mode:method),data,Image,grant,session.Token);
        }
        using(var zip=ZipFile.OpenRead(await Fetch(10,DownloadMode.Automatic,Grant)))
            Check(zip.Entries.Count==4 && grants==1 && media==0,"automatic uses granted package unchanged");
        using(var zip=ZipFile.OpenRead(await Fetch(11,DownloadMode.Automatic,Deny)))
            Check(zip.GetEntry("metadata.json")!=null && media==4,"denied automatic uses pages with metadata");
        try{await Fetch(12,DownloadMode.Official,Deny);throw new Exception("silent fallback");}
        catch(PackageUnavailable){Check(media==4,"explicit official does not fallback");}
        try{await Fetch(13,DownloadMode.Automatic,_=>throw new Api.UserError("limited",Api.ErrorKind.Limited));throw new Exception("limit ignored");}
        catch(Api.UserError e) when(e.Kind==Api.ErrorKind.Limited){Check(media==4,"no fallback on rate limit");}
        await Task.WhenAll(Enumerable.Range(20,4).Select(i=>Fetch(i,DownloadMode.Pages,Grant)));
        Check(grants==1 && media==20 && peak==4,$"four books x four pages, peak payloads {peak}");
        await Fetch(30,DownloadMode.Automatic,null);
        Check(media==24,"guest automatic pages");
        File.AppendAllText(trace,"OK\n");
    }
}
