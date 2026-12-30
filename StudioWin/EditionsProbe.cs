using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Media;
using System.IO.Compression;
namespace Shelf;

public sealed partial class Main
{
    ContentDialog editionDialog,duplicateDialog;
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
            Button Find(DependencyObject node){
                if(node is Button b && b.Name==part)return b;
                for(int i=0;i<VisualTreeHelper.GetChildrenCount(node);i++)
                    if(Find(VisualTreeHelper.GetChild(node,i)) is Button value)return value;
                return null;
            }
            var action=Find(dialog);
            ((IInvokeProvider)new ButtonAutomationPeer(action).GetPattern(PatternInterface.Invoke)).Invoke();
            await Until(()=>!dialogOpen);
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
            library.Separate(results.Single().LocalKey);
            RefreshLibrary();
            Check(results.Count==2 && results.Any(b=>b.Versions.Length==2),"split one version");
            UngroupEditions(results.Single(b=>b.Versions.Length==2));
            Check(results.Count==3 && results.Sum(b=>b.LastPage)==5 && paths.All(p=>File.ReadAllBytes(p).SequenceEqual(pristine)),"ungroup preserves bytes and individual progress");
        }catch(Exception e){File.AppendAllText(trace,"FAIL "+e);}
        finally{manager?.Dispose();session.Cancel();ReleaseLibrary();store?.Dispose();Application.Current.Exit();}
    }
}
