using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Media;
using System.IO.Compression;
namespace Shelf;

public sealed partial class Main
{
    ContentDialog editionDialog,duplicateDialog,smartDialog,translationDialog,seriesDialog;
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
        async Task InvokeDialog(ContentDialog dialog,string part="PrimaryButton",bool wait=true){
            Button Find(DependencyObject node){
                if(node is Button b && b.Name==part)return b;
                for(int i=0;i<VisualTreeHelper.GetChildrenCount(node);i++)
                    if(Find(VisualTreeHelper.GetChild(node,i)) is Button value)return value;
                return null;
            }

            var action=Find(dialog);
            ((IInvokeProvider)new ButtonAutomationPeer(action).GetPattern(PatternInterface.Invoke)).Invoke();
            if(wait)await Until(()=>!dialogOpen);
        }
        try{
            store=new(checkRoot);
            void Login(int id){UseProfile(new(id,"Test "+id),"test");page="书库";ShowList();}
            Login(12);
            var names=new[]{"春日 · 原版","春日 · 修订版","春日 · 英文版"};
            var paths=names.Select(n=>Path.Combine(checkRoot,n+".cbz")).ToArray();
            using(var zip=ZipFile.Open(paths[0],ZipArchiveMode.Create))
                for(int i=1;i<=5;i++)zip.CreateEntryFromFile(Path.Combine(AppContext.BaseDirectory,"Native.png"),i+".png");
            foreach(var path in paths.Skip(1))File.Copy(paths[0],path);
            var pristine=File.ReadAllBytes(paths[0]);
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
                CloseReader();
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
            await OpenArchive(results.Single().LocalPath);
            await Task.Delay(400);
            Check(readingView.Current==3,"reader opens selected default at its own page");
            CloseReader();
            CheckDuplicates(null,null);
            await Until(()=>duplicateDialog?.CloseButtonText=="关闭");
            var duplicates=((StackPanel)duplicateDialog.Content).Children.OfType<ListView>().Single();
            var group=(DuplicateRow)duplicates.Items.Single();
            Check(paths.All(p=>group.Paths.Contains(p)) && results.Count==1 && library.Search().Count==3,"manual duplicate review includes all versions and changes nothing");
            await Shot("duplicate-review",440);
            duplicateDialog.Hide();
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
            translationDialog.Hide();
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
                    editionDialog.Hide();
                    await Until(()=>!dialogOpen);
                    Check(library.Editions().Count==3,"cancel retains separate files");
                }else{
                    await InvokeDialog(editionDialog);
                    await Until(()=>results.Count==2);
                    var pair=results.Single(b=>b.Versions.Length==2);
                    Check(pair.Versions.All(v=>paths.Take(2).Contains(v.Path)),"confirmed translation pair");
                    library.Separate(pair.LocalKey);
                    RefreshLibrary();
                    Check(results.Count==3 && paths.All(p=>File.ReadAllBytes(p).SequenceEqual(pristine)),"detach translations keeps files");
                }
            }
        }catch(Exception e){File.AppendAllText(trace,"FAIL "+e);}
        finally{manager?.Dispose();session.Cancel();ReleaseLibrary();store?.Dispose();Application.Current.Exit();}
    }
}
