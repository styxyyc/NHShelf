using Microsoft.Win32;
using NativeShelf.Bookshelf;

namespace NativeShelf.UI;

public partial class Shell
{
    readonly SemaphoreSlim fileOpens=new(1,1);
    readonly HashSet<string> checkedFileMetadata=[];
    internal Task MetadataCheck {get;private set;}=Task.CompletedTask;
    internal void ChooseLocal()
    {
        var picker=new OpenFileDialog{Title="打开漫画并加入本地书架",CheckFileExists=true,Multiselect=true,
            Filter="漫画压缩包 (*.cbz;*.zip)|*.cbz;*.zip|CBZ 漫画 (*.cbz)|*.cbz|图片 ZIP (*.zip)|*.zip"};
        if(picker.ShowDialog(this)==true)_=OpenLocalFiles(picker.FileNames);
    }
    void StartWithFiles(string[] paths)
    {
        // Restore other tabs lazily. Opening a file must not briefly navigate
        // to the old foreground web page or overwrite the previous workspace.
        if(Pref.RestoreTabs)
            foreach(var saved in Pref.OpenTabs.Take(24))
                if(saved.Route is {Page:>0} && Enum.IsDefined(saved.Route.Area))tabs.Add(new(saved.Route){View=Recall(saved)});
        var archive=tabs.FirstOrDefault(t=>t.View.Route.Area==Area.Archive);
        if(archive!=null)SelectTab(archive);
        else if(tabs.Count<24)NewTab(new(Area.Archive));
        else
        {
            var last=tabs[Math.Clamp(Pref.ActiveTab,0,tabs.Count-1)];
            last.Back.Add(last.View);last.View=new(new(Area.Archive));SelectTab(last);
        }
        Ready=OpenLocalFiles(paths);
    }
    internal async Task OpenLocalFiles(string[] inputs)
    {
        if(disposed||closing.IsCancellationRequested)return;
        if(!started)
        {
            void Once(object sender,RoutedEventArgs e)
            {
                Loaded-=Once;_=OpenLocalFiles(inputs);
            }
            Loaded+=Once;
            return;
        }
        var token=closing.Token;
        try
        {
            string[] paths=LocalBooks.Paths(inputs,true);
            await fileOpens.WaitAsync(token);
            try
            {
                int count=0;
                var errors=new List<string>();
                foreach(string path in paths)
                {
                    token.ThrowIfCancellationRequested();
                    try
                    {
                        if(count==0)Note("正在检查 "+Path.GetFileName(path)+"…");
                        var archive=await Task.Run(()=>Packages.Probe(path,token),token);
                        token.ThrowIfCancellationRequested();
                        int id=Desk.IncludeBook(archive);
                        bool first=count++==0;
                        // Progress persistence is deliberately debounced. A second
                        // launch of the visible book must keep its newest drawn page.
                        int position=Route.Id==id&&Route.LocalCopy&&Reader is {Displayed:true} active
                            ?active.ConfirmedPage:Store.Find(id)?.Page??1;
                        int page=Math.Clamp(position,1,archive.Pages);
                        var route=new Route(Area.Reader,Id:id,Page:page,LocalCopy:true);
                        var prior=tabs.FirstOrDefault(t=>t.View.Route is {Area:Area.Reader,LocalCopy:true} r&&r.Id==id);
                        if(prior!=null)
                        {
                            prior.View.Book=null;
                            prior.View.Route=route;
                            if(first)
                            {
                                if(prior==current)Start();else SelectTab(prior);
                            }
                        }
                        else if(first)
                        {
                            if(Route.Area==Area.Archive&&!PreviewingQueue||tabs.Count==24)Go(route);
                            else NewTab(route);
                        }
                        else if(tabs.Count<24)NewTab(route,false);
                        // Keep the destination per tab, including secondary launches
                        // and background books opened together in Explorer.
                        var opened=prior??(first?current:tabs.LastOrDefault(t=>t.View.Route==route));
                        if(opened!=null)
                        {
                            if(opened==previewTab){previewTab=null;trailTab=null;}
                            if(opened.Back.LastOrDefault()?.Route.Area!=Area.Archive)
                                opened.Back.Add(new Place(new(Area.Archive)));
                            opened.Back[^1].ArchiveFocus=id;
                        }
                        if(first)
                        {
                            await Ready;
                            token.ThrowIfCancellationRequested();
                            if(Route==route && Here.Book!=null)Note("已加入本地书架 · "+Desk.FileStatus(id));
                        }
                        if(Desk.MayCheckFile(id,archive)&&checkedFileMetadata.Add(archive.Signature))
                            MetadataCheck=CheckFileMetadata(MetadataCheck,id,archive,token);
                    }
                    catch(OperationCanceledException)when(token.IsCancellationRequested){return;}
                    catch(Exception ex)
                    {
                        errors.Add(Path.GetFileName(path)+" · "+UserError.Explain(ex));
                    }
                }
                if(errors.Count>0)Note((count==0?"未能打开文件":$"已打开 {count} 本")+
                    (errors.Count>1?$" · {errors.Count} 个文件未打开":"")+" · "+errors[0]);
                else if(count>1)Note($"已加入本地书架 {count} 个文件 · 已打开第一本");
            }
            finally {fileOpens.Release();}
        }
        catch(OperationCanceledException)when(token.IsCancellationRequested){}
        catch(Exception ex){ Note(UserError.Explain(ex)); }
    }
    async Task CheckFileMetadata(Task prior,int id,OpenedArchive archive,CancellationToken life)
    {
        // Only an explicit site number goes online. Never send paths, titles,
        // XML, images, hashes or account credentials for file identification.
        try
        {
            await prior;
            if(life.IsCancellationRequested||!Desk.MayCheckFile(id,archive))return;
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(life);
            timeout.CancelAfter(4500);
            using var scope=NetworkScope.Enter(Feature.Metadata,Urgency.Background);
            var path="galleries/"+archive.Hint;
            if(Api.Http.BackgroundDelay(path,6)>TimeSpan.Zero){checkedFileMetadata.Remove(archive.Signature);return;}
            var bytes=await Api.Http.PublicRead(path,6,timeout.Token);
            var book=await Task.Run(()=>Codec.Read<Book>(bytes).Validate(archive.Hint),timeout.Token);
            timeout.Token.ThrowIfCancellationRequested();
            if(!Desk.ApplyBookInfo(id,archive,book))return;
            foreach(var tab in tabs)
                foreach(var place in tab.Back.Concat(tab.Forward).Append(tab.View))
                    if(place.Route.Id==id&&place.Route.LocalCopy&&place.Book is {} local)
                    {
                        place.Book=local with{Title=book.Title,Tags=Desk.LocalTags(id)};
                        place.Notice=Desk.FileStatus(id)+" · "+Path.GetFileName(archive.File);
                    }
            if(Route.Id==id&&Route.LocalCopy)
            {
                DrawTabs();Reader?.UpdateCaption(book.Summary.Title);
                if(Route.Area==Area.Detail&&!Selection.Active){Snapshot();Start();}
                Note(Desk.FileStatus(id));
            }
        }
        catch(OperationCanceledException){checkedFileMetadata.Remove(archive.Signature);}
        catch(Exception ex)when(ex is UserError or IOException or HttpRequestException or JsonException or InvalidDataException or UnauthorizedAccessException)
        {
            checkedFileMetadata.Remove(archive.Signature);
            if(!life.IsCancellationRequested&&Route.Id==id)Note("公开资料暂不可用，已保留本机资料");
        }
    }
}
