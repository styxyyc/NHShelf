using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Automation;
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
            // Turning a page alone must not detach a book from the account defaults.
            Check(readingView.Saved.FollowAccount,"new archive follows account defaults");
            readingView.Mode(0);
            await readingView.Show(2);
            Check(readingView.Current==2 && readingView.Stats.EndsWith("error="),"reader page 2 "+readingView.Stats);
            CloseReader();
            Login();
            await OpenArchive(file);
            await Task.Delay(450);
            Check(readingView.Current==2 && readingView.Stats.EndsWith("error="),"reader restored 2 "+readingView.Stats);
            CloseReader();
            if(Environment.GetCommandLineArgs().Contains("--preferences")){
                Move("书库");
                await Until(()=>page=="书库");
                Move("设置");
                await Until(()=>page=="设置" && PreferencesPane.IsLoaded);
                await Shot("settings",450);
                foreach(var section in settingSections.Values)section.IsExpanded=true;
                await Task.Delay(350);
                T Editor<T>(string label) where T:FrameworkElement=>settingSections.Values.SelectMany(s=>((StackPanel)s.Content).Children.OfType<Grid>())
                    .SelectMany(g=>g.Children.OfType<T>()).Single(c=>AutomationProperties.GetName(c)==label);
                Editor<ComboBox>("应用主题").SelectedIndex=2;
                Editor<ComboBox>("封面尺寸").SelectedIndex=3;
                Editor<ComboBox>("阅读模式").SelectedIndex=1;
                Editor<ToggleSwitch>("从右向左翻页").IsOn=true;
                Editor<ComboBox>("提前加载阅读页面").SelectedIndex=1;
                Editor<ToggleSwitch>("加入队列后自动下载").IsOn=false;
                Editor<ComboBox>("同时下载的作品数量").SelectedIndex=2;
                Editor<ComboBox>("浏览性能").SelectedIndex=3;
                Editor<ComboBox>("封面内存占用上限").SelectedIndex=2;
                Editor<ComboBox>("封面缓存空间上限").SelectedIndex=1;
                Check(Root.RequestedTheme==ElementTheme.Dark && size==204 && PixelBudget==96L*1024*1024,"appearance and memory applied");
                Scroll.ChangeView(null,Scroll.ScrollableHeight,null,true);
                await Shot("settings-storage",400);
                Check(Editor<Button>("导出备份").IsEnabled && Editor<Button>("选择备份").IsEnabled,"backup actions for authenticated profile");
                var source=Path.Combine(checkRoot,"fixture");
                var path=Path.Combine(checkRoot,"test.nhbackup");
                var code=Backup.AccountBackup.NewRecoveryCode();
                var example=new SavedBook(new Api.Card(42,"Synthetic",Thumbnail:"galleries/71/thumb.jpg",NumPages:50),[],DateTimeOffset.UtcNow,
                    Page:11,Furthest:30,Edition:"web-42-media-71-pages-50");
                using(var fixture=new UserStore(source)){
                    fixture.Put(Owner,"history",example.Edition,example);
                    fixture.Put(Owner,"favorite","42",example);
                    Check(new Backup.AccountBackup(source,Owner,session.Token).Export(path,code)==2,"encrypted synthetic export");
                }
                var service=new Backup.AccountBackup(DataRoot,Owner,session.Token);
                var plan=service.Preview(path,code);
                Check(plan.Items.Length==2 && !history.Any(b=>b.Id==42),"preview has no writes");
                dialogOpen=true;
                Nav.IsEnabled=Search.IsEnabled=Bar.IsHitTestVisible=false;
                var dialog=ReviewBackup(plan);
                var review=dialog.ShowAsync();
                await Shot("backup-preview",550);
                dialog.Hide();
                await review;
                Nav.IsEnabled=Search.IsEnabled=Bar.IsHitTestVisible=true;
                dialogOpen=false;
                Check(service.Preview(path,code).Items.Length==2,"cancel leaves shelf unchanged");
                await ApplyBackup(plan,session.Token);
                var restored=history.Single(b=>b.Id==42);
                Check(restored.Favorite && restored.LastPage==11 && restored.Furthest==30 && File.Exists(ProgressPath(example.Edition)),"local favorite, history and reader refresh");
                var folder=Path.Combine(ProfileRoot,"pictures");
                var thumb=Path.Combine(folder,"test.img");
                File.WriteAllBytes(thumb,[1,2]);
                await online.Thumbnails.ClearAsync(session.Token);
                Check(!File.Exists(thumb)&&File.Exists(file),"thumbnail purge preserves archive");
                Back();
                await Until(()=>page=="书库");
                Check(results.Count==3 && ShelfContent.Visibility==Visibility.Visible,"settings back to library");
                UseProfile(new(13,"B"),"synthetic-B");
                Check(desktopPrefs==new Preferences() && manager.Settings.Auto,"other profile defaults");
                await store.Visits.FlushAsync();store.Dispose();
                store=new(DataRoot);
                Login();
                Check(desktopPrefs.Disk==128 && size==204 && Root.RequestedTheme==ElementTheme.Dark &&
                    !manager.Settings.Auto && manager.Settings.Tasks==3,"reopen settings database and queue");
                async Task<Reading.Position> ReadState(string path){
                    await OpenArchive(path);
                    await Task.Delay(420);
                    CloseReader();
                    var key=library.Search().Single(i=>i.Path==path).LocalKey;
                    return JsonSerializer.Deserialize<Reading.Position>(File.ReadAllText(ProgressPath(key)));
                }
                var old=await ReadState(file);
                var fresh=await ReadState(items[1].Path);
                Check(old.Page==2 && !old.FollowAccount && old.Mode==0 && fresh.FollowAccount && fresh.Mode==1 && fresh.RTL && fresh.Ahead==1,"new book defaults and previous book override");
                Move("下载");
                await Until(()=>page=="下载");
                Move("设置",jumpToDownloads:true);
                await Until(()=>page=="设置" && Scroll.VerticalOffset>0);
                await Shot("settings-download",450);
                Check(Scroll.VerticalOffset>0 && PreferencesPane.ActualWidth>400 && Math.Abs(Top(downloadHeading,Scroll))<36,"download settings shortcut and panel width");
            }
            RemoveLocal(LocalBooks("").First(b=>b.LocalPath==file));
            UseProfile(new(13,"B"),"synthetic-B");
            Check(library.Search().Count==0,"other owner library empty");
            Login();
            Check(library.Search().Count==2 && File.Exists(file),"removed index stays removed on reopen, file retained");
            var report=await Track(library.ImportAsync([file,Path.GetDirectoryName(file)],session.Token));
            Check(library.Search().Count==3 && report.Issues.Count==0,"file and directory import deduplicated");
        }catch(Exception e){Environment.ExitCode=1;File.AppendAllText(trace,"FAIL "+e);}
        finally{manager?.Dispose();session.Cancel();ReleaseLibrary();if(store!=null){await store.Visits.FlushAsync();store.Dispose();}Application.Current.Exit();}
    }
}
