using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Media;
using System.IO.Compression;
namespace Shelf;

public sealed partial class Main
{
    ContentDialog editionDialog,duplicateDialog,smartDialog,translationDialog,seriesDialog,syncReview,historyDialog,ruleDialog;
    async Task CheckEditions(){
        Directory.CreateDirectory(output);
        var trace=Path.Combine(output,"editions.txt");
        File.WriteAllText(trace,"");
        void Check(bool ok,string name){
            if(!ok)throw new Exception(name);
            File.AppendAllText(trace,"PASS "+name+"\n");
        }
        async Task Until(Func<bool> test){
            for(int i=0;i<100&&!test();i++)await Task.Delay(40);
            if(!test())throw new TimeoutException();
        }
        async Task Confirm(int index,bool secondary=false){
            await Until(()=>editionDialog!=null);
            var dialog=editionDialog;
            var list=((StackPanel)dialog.Content).Children.OfType<ListView>().Single();
            list.SelectedIndex=index;
            await Shot(secondary?"versions":"create-group",480);
            var part=secondary?"SecondaryButton":"PrimaryButton";
            await InvokeDialog(dialog,part);
        }
        Button Find(DependencyObject node,Func<Button,bool> match){
            if(node is Button b && match(b))return b;
            for(int i=0;i<VisualTreeHelper.GetChildrenCount(node);i++)
                if(Find(VisualTreeHelper.GetChild(node,i),match) is Button value)return value;
            return null;
        }
        async Task InvokeDialog(ContentDialog dialog,string part="PrimaryButton",bool wait=true){
            var action=Find(dialog,b=>b.Name==part || b.Content as string==part);
            if(action?.IsEnabled!=true)throw new InvalidOperationException("Unavailable action "+part);
            // A fully off-screen popup may never finish its compositor exit transition.
            // Keep the real click, deferral, Closed event and ShowAsync result.
            var popup=VisualTreeHelper.GetOpenPopupsForXamlRoot(Root.XamlRoot).Single(p=>p.Child==dialog);
            popup.ChildTransitions.Clear();
            bool closed=false;
            dialog.Closed+=(_,_)=>closed=true;
            ((IInvokeProvider)new ButtonAutomationPeer(action).GetPattern(PatternInterface.Invoke)).Invoke();
            await Until(()=>closed && !popup.IsOpen && (!wait || !dialogOpen));
        }
        try{
            if(Environment.GetCommandLineArgs().Contains("--file-entry")){
                await CheckFileEntry(Check,Until);
                return;
            }
            if(Environment.GetCommandLineArgs().Contains("--reader-turns")){
                await CheckOnlineTurns(Check,Until);
                return;
            }
            store=new(checkRoot);
            void Login(int id){UseProfile(new(id,"Test "+id),"test");page="书库";ShowList();}
            Login(12);
            if(Environment.GetCommandLineArgs().Contains("--card-actions")){
                void Invoke(Button button)=>((IInvokeProvider)new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke)).Invoke();
                var first=online.Map(new NativeShelf.Core.Card(901,"First",Thumbnail:"galleries/901/t.png",NumPages:5));
                var second=online.Map(new NativeShelf.Core.Card(902,"Second",Thumbnail:"galleries/902/t.png",NumPages:5));
                page="搜索结果";
                var grouped=new Book{Id=-3,Title="Local",LocalPath="local.cbz",Language="und",Versions=[
                    new("a.cbz","a","A","",2,0),new("b.cbz","b","B","",3,0)]};
                ShowList(prepared:[first,second,grouped]);
                await Until(()=>Tile(Books,grouped)?.Children.Count==2);
                var picker=(Button)Tile(Books,grouped).Children[1];
                Check(picker.DataContext==grouped && picker.Content as string=="2 个版本" && picker.IsTabStop,"local version picker remains available");
                await Until(()=>Tile(Books,first)?.ActualHeight>0);
                var tile=Tile(Books,first);
                var main=(Button)tile.Children[0];
                Check(main.Focus(FocusState.Keyboard),"focus cover");
                await Until(()=>tile.Children.Count==3 && ((Button)tile.Children[1]).IsTabStop);
                var heart=(Button)tile.Children[1];
                var direct=(Button)tile.Children[2];
                Check(heart.Focus(FocusState.Keyboard) && direct.IsTabStop,"keyboard can reach quick actions");
                Invoke(heart);
                await Until(()=>first.Favorite && !editingFavorites);
                Check(((FontIcon)heart.Content).Glyph==first.Glyph && !second.Favorite,"favorite affects only focused book");
                Invoke(heart);
                await Until(()=>!first.Favorite && !editingFavorites);
                Invoke(direct);
                await Until(()=>queue.Contains(first));
                Check(!queue.Contains(second) && manager.Find(first.Id)!=null,"download uses focused edition");
                StartSelect(null,null);
                Check(!heart.IsTabStop && !direct.IsHitTestVisible,"selection disables quick actions");
                Clear();
                return;
            }
            if(Environment.GetCommandLineArgs().Contains("--lock-check")){
                var lockedPath=Path.Combine(checkRoot,"lock.cbz");
                using(var zip=ZipFile.Open(lockedPath,ZipArchiveMode.Create))
                    for(int i=1;i<=8;i++)zip.CreateEntryFromFile(Path.Combine(AppContext.BaseDirectory,"Native.png"),i+".png");
                using var blocker=new NativeShelf.Core.Sqlite(Path.Combine(checkRoot,"winui-v1.sqlite"));
                async Task Block(string name,Func<Task> operation){
                    blocker.Run("BEGIN IMMEDIATE");
                    Task pending;
                    var ticker=System.Diagnostics.Stopwatch.StartNew();
                    try{
                        pending=operation();
                        await Task.Delay(150);
                        Check(!pending.IsCompleted && ticker.ElapsedMilliseconds<2500,name+" yields while locked "+ticker.ElapsedMilliseconds+"ms");
                    }finally{blocker.Run("ROLLBACK");}
                    await pending;
                }
                await OpenArchive(lockedPath,2);
                await Until(()=>readingView?.Current==2 && readingView.Settled);
                await store.Visits.FlushAsync();
                await Block("turn, close reader and flush",async ()=>{
                    for(int i=3;i<=7;i++)await readingView.Show(i);
                    CloseReader();
                    await store.Visits.FlushAsync();
                });
                await OpenArchive(lockedPath,7);
                await Until(()=>readingView?.ReadyPage(7)==true);
                await Block("close barrier",async ()=>{
                    await readingView.Show(6);
                    await readingView.Show(7);
                    await FinishReadingAsync();
                });
                var item=history.Single();
                Check(item.LastPage==7 && store.Read<SavedBook>(12,"history").Single().Page==7,"last page durable");
                await Block("switch account",async ()=>{
                    RecordVisit(item,new(7,7));
                    await Authenticate("second-test-secret");
                });
                Check(Owner==13 && history.Count==0,"no cross-profile record");
                Login(12);
                Check(history.Single().LastPage==7,"reload progress");
                await Block("delete",()=>DeleteVisit(history.Single()));
                Check(!history.Any() && store.Read<SavedBook>(12,"history").Count==0 && File.Exists(lockedPath),"delete does not touch archive");
                return;
            }
            if(Environment.GetCommandLineArgs().Contains("--health")){
                await CheckHealth(Check,Until);
                return;
            }
            if(Environment.GetCommandLineArgs().Contains("--detail-pages")){
                await CheckDetailPages(Check,Until);
                return;
            }
            if(Environment.GetCommandLineArgs().Contains("--reader-input")){
                await CheckInput(Check,Until);
                return;
            }
            if(Environment.GetCommandLineArgs().Contains("--overview")){
                await CheckOverview(Check,Until);
                return;
            }
            if(Environment.GetCommandLineArgs().Contains("--rule-exchange")){
                await CheckRuleExchange(Login,Check,Until,InvokeDialog);
                return;
            }
            if(Environment.GetCommandLineArgs().Contains("--layout")){
                await CheckLayout(Check);
                return;
            }
            if(Environment.GetCommandLineArgs().Contains("--dav-preview")){
                var source=Path.Combine(checkRoot,"fixture");
                var path=Path.Combine(checkRoot,"test.nhbackup");
                var code=Backup.AccountBackup.NewRecoveryCode();
                var example=new SavedBook(new NativeShelf.Core.Card(42,"Synthetic",Thumbnail:"galleries/71/thumb.jpg",NumPages:50),[],DateTimeOffset.UtcNow,
                    Page:11,Furthest:30,Edition:"web-42-media-71-pages-50");
                using(var fixture=new UserStore(source)){
                    fixture.Put(Owner,"history",example.Edition,example);
                    fixture.Put(Owner,"favorite","42",example);
                    Check(new Backup.AccountBackup(source,Owner,session.Token).Export(path,code)==2,"encrypted synthetic export");
                }
                var service=new Backup.AccountBackup(checkRoot,Owner,session.Token);
                var plan=service.Preview(path,code);
                Check(plan.Items.Length==2,"remote preview fixture");
                var dialog=ReviewBackup(plan);
                var task=ConfirmRemoteRestore(dialog,plan,session.Token);
                await Shot("dav-preview",420);
                await InvokeDialog(dialog,"CloseButton");
                await task;
                Check(service.Preview(path,code).Items.Length==2 && !history.Any(b=>b.Id==42),"cancelled WebDAV review leaves both records unapplied");
                var publisher=new Backup.AccountBackup(source,Owner,session.Token);
                File.WriteAllBytes(path,publisher.SealSync(publisher.Preview(null,null,true),code));
                var local=new SavedBook(new NativeShelf.Core.Card(43,"本机作品",Thumbnail:"galleries/72/thumb.jpg",NumPages:30),[],DateTimeOffset.UtcNow);
                store.Put(Owner,"favorite","43",local);
                var diff=service.Preview(path,code,true);
                Check(diff.Outgoing.Length==1 && diff.Writes.Count==2,"both directions shown");
                using var dav=new WebDav.WebDavBackup(new Uri("https://127.0.0.1:1/test/"),"fixture","test");
                var pending=SyncSnapshot(dav,diff,code,false,session.Token);
                await Shot("dav-sync",420);
                await InvokeDialog(syncReview,"CloseButton");
                await pending;
                Check(service.Preview(path,code,true).Snapshot==diff.Snapshot,"sync cancel leaves ledger and shelf unchanged");
                return;
            }
            var names=new[]{"春日 · 原版","春日 · 修订版","春日 · 英文版"};
            var paths=names.Select(n=>Path.Combine(checkRoot,n+".cbz")).ToArray();
            using(var zip=ZipFile.Open(paths[0],ZipArchiveMode.Create))
                for(int i=1;i<=5;i++)zip.CreateEntryFromFile(Path.Combine(AppContext.BaseDirectory,"Native.png"),i+".png");
            foreach(var path in paths.Skip(1))File.Copy(paths[0],path);
            var pristine=File.ReadAllBytes(paths[0]);
            if(Environment.GetCommandLineArgs().Contains("--history-stats")){
                void Summary(int count,int done,string label){
                    page="历史";
                    ShowList();
                    Check(readingStates.Count==count && HistorySummary.Text==$"全部版本   ·   有阅读记录 {count}     已读 {done}     在读 {count-done}",label);
                }
                Summary(0,0,"empty profile");
                var info=new NativeShelf.Core.Book(71,new("测试","测试","测试"),new("galleries/1/c.jpg"),new("galleries/1/t.jpg"),
                    [],1,0,[new(1,"galleries/1/1.jpg",1,1,"galleries/1/1t.jpg")]);
                var onlineBook=online.Map(info.Summary);
                onlineBook.Data=info;
                Open(onlineBook);
                await Task.Delay(300);
                Back();
                await Until(()=>current==null && !returning);
                Summary(0,0,"detail without reader ignored");
                for(int i=0;i<2;i++){
                    await OpenArchive(paths[i]);
                    await Task.Delay(350);
                    await readingView.Show(i==0?5:3);
                    CloseReader();
                }
                Summary(2,1,"two archives, one finished");
                await OpenArchive(paths[0]);
                await Task.Delay(350);
                await readingView.Show(2);
                CloseReader();
                Summary(2,1,"revisit and backtrack preserve completion");
                Check(Detail.Visibility==Visibility.Collapsed && HistorySummary.ActualWidth>0,"summary visible on reader return");
                await Shot("history-wide",450);
                Login(13);
                Summary(0,0,"profile isolated");
                Login(12);
                Summary(2,1,"reload counts");
                var files=history.Select(b=>ProgressPath(b.Edition)).Order(StringComparer.Ordinal).ToArray();
                var original=File.ReadAllBytes(files[0]);
                using(var held=File.Open(files[1],FileMode.Open,FileAccess.Read,FileShare.None)){
                    bool blocked=false;
                    try{await store.RemoveVisitsAsync(Owner,null,Path.GetDirectoryName(files[0]));}
                    catch(IOException){blocked=true;}
                    Check(blocked && File.ReadAllBytes(files[0]).SequenceEqual(original) && store.Read<SavedBook>(Owner,"history").Count==2,"locked second file rolls back first file and both rows");
                }
                var pending=Path.Combine(Path.GetDirectoryName(files[0]),".removing");
                File.Move(files[0],Path.Combine(pending,Path.GetFileName(files[0])));
                File.WriteAllText(Path.Combine(pending,"committed.json"),"{}");
                Login(12);
                Check(File.ReadAllBytes(files[0]).SequenceEqual(original) && !Directory.EnumerateFiles(pending).Any(),"restart restores uncommitted progress and cleans committed deletion");
                AppWindow.ResizeClient(new((int)(420*Root.XamlRoot.RasterizationScale),(int)(690*Root.XamlRoot.RasterizationScale)));
                await Shot("history-compact",520);
                await DeleteVisit(history.Single(b=>b.LocalPath==paths[1]));
                Summary(1,1,"remove one record");
                for(int i=0;i<2;i++){
                    var item=new SavedBook(new NativeShelf.Core.Card(72,"在线版本",Thumbnail:$"galleries/{81+i}/t.jpg",NumPages:10),[],DateTimeOffset.UtcNow,
                        Page:3,Furthest:i==0?10:3,Edition:$"web-72-media-{81+i}-pages-10");
                    store.Put(Owner,"history",item.Edition,item);
                }
                Login(12);
                Summary(3,2,"online editions share work ID but not progress");
                ClearHistory(null,null);
                await Task.Delay(420);
                await InvokeDialog(historyDialog);
                await Until(()=>readingStates.Count==0);
                Login(12);
                Summary(0,0,"clear survives reload");
                Check(paths.All(p=>File.ReadAllBytes(p).SequenceEqual(pristine)) && store.Read<SavedBook>(Owner,"history").Count==0,"files preserved and account history empty");
                return;
            }
            if(Environment.GetCommandLineArgs().Contains("--series")){
                foreach(int number in new[]{3,1}){
                    var title="星の海 Vol. "+number;
                    var meta=new NativeShelf.Core.Book(number,new(title,title,title),new(""),new(""),
                        [new(77,"artist","Azure"),new(100,"language","japanese")],5,0,[]);
                    await library.AddDownloadAsync(paths[number-1],meta);
                }
                ShowList();
                var report=await Shelf.Library.SeriesReview.ScanAsync(library.Editions(),session.Token);
                await OpenVolume(report.Series.Single().Volumes.First().Editions.Single());
                await Until(()=>readingView!=null);
                await Task.Delay(340);
                CloseReader();
                Check(history.Any(b=>b.LocalPath==paths[0]),"series selection opens first archive");
                BrowseSeries(null,null);
                await Until(()=>seriesDialog?.PrimaryButtonText=="阅读");
                var volumes=((StackPanel)seriesDialog.Content).Children.OfType<ListView>().Single();
                Check(volumes.Items.Count==2 && volumes.Items[0].ToString().Contains("第 1 卷") && volumes.Items[0].ToString().Contains("第 2 卷"),"volume order and gap");
                volumes.SelectedIndex=0;
                await Shot("series",440);
                await InvokeDialog(seriesDialog);
                await Until(()=>readingView!=null);
                await readingView.Show(3);
                CloseReader();
                Check(history.Any(b=>b.LocalPath==paths[0] && b.LastPage==3),"series dialog opens volume one at independent progress");
                Check(library.Editions().Count==2 && history.Any(b=>b.LocalPath==paths[0]),"series opens first archive unchanged");
                return;
            }
            if(!Environment.GetCommandLineArgs().Contains("--translations")){
            await library.ImportAsync(paths);
            ShowList();
            await Task.Delay(350);
            Check(results.Count==3 && ChooseBooks.Visibility==Visibility.Visible,"identical files remain separate");
            for(int i=0;i<2;i++){
                await OpenArchive(paths[i]);
                await Task.Delay(340);
                await readingView.Show(i+2);
                CloseReader();
            }
            Select(results[0],false,true);
            Select(results[2],true,false);
            Check(selection.Count==3 && GroupBatch.IsEnabled && SubmitBatch.Visibility==Visibility.Collapsed,"Ctrl and Shift selection");
            await Shot("selected",320);
            var target=results.FindIndex(b=>b.LocalPath==paths[0]);
            GroupSelected(null,null);
            await Confirm(target);
            Check(results.Count==1 && results[0].LocalPath==paths[0] && results[0].LastPage==2,"explicit group and primary progress");
            await Shot("grouped",420);
            Check(LocalBooks("英文").Single().Versions.Length==3,"search by alternate edition");
            var versions=results[0].Versions;
            ManageEditions(versions,false);
            await Confirm(Array.FindIndex(versions,e=>e.Path==paths[1]),true);
            Check(results.Single().LastPage==3 && results.Single().LocalPath==paths[1],"default switch with independent progress");
            Login(13);
            await library.ImportAsync(paths);
            Check(LocalBooks("").Count==3,"same files isolated by profile");
            Login(12);
            Check(results.Single().LocalPath==paths[1],"group and default survive reload");
            var selected=results.Single();
            var progressFile=ProgressPath(selected.LocalKey);
            for(int pass=0;pass<4;pass++){
                var stored=System.Text.Json.JsonSerializer.Deserialize<Reading.Position>(File.ReadAllText(progressFile));
                Check(selected.LastPage==3 && stored.Page==3,"selected edition and saved page agree "+pass);
                await OpenArchive(selected.LocalPath);
                await Task.Delay(400);
                Check(readingView.Current==3 && readingView.ReadyPage(3),"reader opens selected default at its own page");
                CloseReader();
            }
            CheckDuplicates(null,null);
            await Until(()=>duplicateDialog?.CloseButtonText=="关闭");
            var duplicates=((StackPanel)duplicateDialog.Content).Children.OfType<ListView>().Single();
            var group=(DuplicateRow)duplicates.Items.Single();
            Check(paths.All(p=>group.Paths.Contains(p)) && results.Count==1 && library.Search().Count==3,"manual duplicate review includes all versions and changes nothing");
            await Shot("duplicate-review",440);
            await InvokeDialog(duplicateDialog,"CloseButton");
            await Until(()=>!dialogOpen);
            ChooseShelf(builtins[1],[]);
            Check(results.Single().LocalPath==paths[2],"unread shows alternate edition");
            ChooseShelf(builtins[2],[]);
            Check(results.Single().LocalPath==paths[1],"reading prioritizes matching default");
            ChooseShelf(builtins[3],[]);
            Check(results.Count==0,"none finished");
            ChooseShelf(builtins[4],[]);
            OpenShelfMenu(null,null);
            Check(results.Single().Versions.Length==3 && ShelfMenu.Items.Count>=7,"multi preset and menu");
            EditShelf(null);
            await Task.Delay(420);
            StackPanel Editor()=>(StackPanel)((ScrollViewer)smartDialog.Content).Content;
            var inputs=Editor().Children.OfType<TextBox>().ToArray();
            inputs[0].Text="春日在读";
            inputs[1].Text="原版";
            var row=Editor().Children.OfType<TagPanel>().Single();
            ((ComboBox)row.Children[0]).SelectedIndex=2;
            ((NumberBox)row.Children[2]).Value=5;
            await Shot("smart-editor",350);
            await InvokeDialog(smartDialog);
            Check(results.Single().LocalPath==paths[0] && LocalBooks("修订版").Count==0 && activeShelf.Rule.MultiOnly,"all conditions on one edition");
            EditShelf(activeShelf);
            await Task.Delay(420);
            Editor().Children.OfType<TextBox>().First().Text="原版阅读中";
            await InvokeDialog(smartDialog);
            Login(13);
            Check(customShelves.Length==0 && activeShelf==builtins[0],"isolated rules");
            Login(12);
            Check(activeShelf.Name=="原版阅读中" && results.Single().LastPage==2,"reload renamed shelf");
            await Shot("smart-shelf",410);
            await OpenArchive(results.Single().LocalPath);
            await Task.Delay(380);
            await readingView.Show(5);
            CloseReader();
            Check(results.Count==0,"reading refresh on close");
            DeleteShelf(activeShelf);
            await Task.Delay(420);
            await InvokeDialog(smartDialog);
            Login(12);
            Check(customShelves.Length==0 && results.Single().LocalPath==paths[1],"delete rules preserves default");
            ChooseShelf(builtins[3],[]);
            Check(results.Single().LocalPath==paths[0],"completed alternate edition");
            ChooseShelf(builtins[0],[]);
            library.Separate(results.Single().LocalKey);
            RefreshLibrary();
            Check(results.Count==2 && results.Any(b=>b.Versions.Length==2),"split one version");
            UngroupEditions(results.Single(b=>b.Versions.Length==2));
            Check(results.Count==3 && results.Sum(b=>b.LastPage)==8 && paths.All(p=>File.ReadAllBytes(p).SequenceEqual(pristine)),"ungroup preserves bytes and individual progress");
            }
            await library.ImportAsync(paths);
            ShowList();
            if(!Environment.GetCommandLineArgs().Contains("--translations")){
            ReviewTranslations([]);
            await Until(()=>translationDialog!=null);
            await Task.Delay(360);
            Check(translationDialog.PrimaryButtonText=="","no metadata scope only");
            await InvokeDialog(translationDialog,"CloseButton");
            await Until(()=>!dialogOpen);
            }
            var jobs=new Job[2];
            for(int i=0;i<2;i++){
                var lang=i==0?"japanese":"english";
                var meta=new NativeShelf.Core.Book(i+1,new($"Night Explorers [{lang}]","夜空の探検隊 第1巻","Night Explorers"),
                    new(""),new(""),[new(77,"artist","Azure"),new(100+i,"language",lang)],5,0,[]);
                await library.AddDownloadAsync(paths[i],meta);
                jobs[i]=new Job{Metadata=meta,File=paths[i],State=Phase.Completed};
            }
            var pairEntries=Shelf.Library.EditionSuggestions.Find(library.Editions(),jobs.Select(j=>(j.File,j.Metadata))).Single().Candidates.Select(c=>c.Entry).ToArray();
            Check(await ValidFiles(pairEntries) && StillSeparate(library,pairEntries),"candidate file keys and groups valid");
            library.GroupEditions(pairEntries,pairEntries[0].LocalKey);
            Check(!StillSeparate(library,pairEntries),"reject stale candidate after grouping");
            library.Separate(pairEntries[0].LocalKey);
            Check(StillSeparate(library,pairEntries) && paths.All(p=>File.ReadAllBytes(p).SequenceEqual(pristine)),"detach and keep originals");
            for(int attempt=0;attempt<2;attempt++){
                translationDialog=editionDialog=null;
                ReviewTranslations(jobs);
                await Until(()=>translationDialog!=null);
                var candidates=((StackPanel)translationDialog.Content).Children.OfType<ListView>().Single();
                Check(candidates.Items.Count==1 && library.Editions().Count==3,"candidate read only");
                candidates.SelectedIndex=0;
                await Shot("translations",420);
                await InvokeDialog(translationDialog,"PrimaryButton",false);
                await Until(()=>editionDialog!=null);
                await Task.Delay(420);
                Check(library.Editions().Count==3,"review not grouped");
                if(attempt==0){
                    await InvokeDialog(editionDialog,"CloseButton");
                    Check(library.Editions().Count==3,"cancel retains separate files");
                }else{
                    var versionList=((StackPanel)editionDialog.Content).Children.OfType<ListView>().Single();
                    Check(versionList.SelectedIndex==0 && editionDialog.IsPrimaryButtonEnabled,"default selected on review");
                    await Shot("translation-confirm",250);
                    versionList.SelectedIndex=1;
                    await InvokeDialog(editionDialog);
                    await Until(()=>results.Count==2);
                    var pair=results.Single(b=>b.Versions.Length==2);
                    Check(pair.LocalKey==pairEntries[1].LocalKey && pair.Versions.All(v=>paths.Take(2).Contains(v.Path)),"confirmed translation pair");
                    ManageEditions(pair.Versions,false,pair.LocalKey);
                    await Task.Delay(440);
                    Check(((StackPanel)editionDialog.Content).Children.OfType<ListView>().Single().SelectedIndex==0,"current version selected on manage");
                    await InvokeDialog(editionDialog,"分离此版");
                    Check(results.Count==3 && paths.All(p=>File.ReadAllBytes(p).SequenceEqual(pristine)),"detach translations keeps files");
                }
            }
        }catch(Exception e){Environment.ExitCode=1;File.AppendAllText(trace,"FAIL "+e);}
        finally{
            // Close the XAML window while its input dispatcher is still running.
            if(store!=null)await FinishReadingAsync();
            CloseShell();
        }
    }
}
