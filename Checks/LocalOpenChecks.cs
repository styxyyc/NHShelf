using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Controls;
using System.Windows.Threading;
using NativeShelf;
using NativeShelf.UI;
using NativeShelf.Core;
using NativeShelf.Bookshelf;

namespace NativeChecks;

internal static partial class Program
{
    [DllImport("shell32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern bool SHGetPathFromIDListEx(nint item,StringBuilder buffer,uint length,uint flags);
    static int FilePeer(string channel,string file)
    {
        using var second=new InstanceActivation(TrayChannel(channel));
        return !second.IsPrimary&&second.ForwardAsync([file]).GetAwaiter().GetResult()?0:17;
    }
    static async Task SendBook(string channel,string path)
    {
        var start=new ProcessStartInfo(Environment.ProcessPath!) {
            UseShellExecute=false,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden
        };
        if(Path.GetFileNameWithoutExtension(start.FileName).Equals("dotnet",StringComparison.OrdinalIgnoreCase))
            start.ArgumentList.Add(typeof(Program).Assembly.Location);
        start.ArgumentList.Add("--open-peer");start.ArgumentList.Add(channel);start.ArgumentList.Add(path);
        using var peer=Process.Start(start)!;
        await peer.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
        Check(peer.Id!=Environment.ProcessId&&peer.ExitCode==0,"a real secondary process delivers an acknowledged file to the running reader");
    }
    static async Task LocalOpenChecks()
    {
        string root=Fresh(),home=Directory.CreateDirectory(Path.Combine(root,"库")).FullName;
        string folder=Directory.CreateDirectory(Path.Combine(root,"测试 甲, 乙 & 书")).FullName;
        string Make(string name,int artwork,int count,string? metadata=null,bool duplicate=false)
        {
            var target=Path.Combine(folder,name);
            using var output=File.Create(target);
            using var zip=new ZipArchive(output,ZipArchiveMode.Create);
            void Add(string file,byte[] bytes)
            {
                using var page=zip.CreateEntry(file,CompressionLevel.NoCompression).Open();page.Write(bytes);
            }
            if(metadata!=null)Add("ComicInfo.xml",Encoding.UTF8.GetBytes(metadata));
            var art=ReviewArt.Draw(820000+artwork,artwork,true);
            for(int i=1;i<=count;i++)Add("第一卷/"+(duplicate?1:i)+".png",art);
            return target;
        }
        var wire=new ReviewWire(new ReviewSource{DelayMs=3});
        var desk=new Shelf(home,wire,true);
        var db=desk.Books;
        db.AutoCache=false;
        var first=Make("未编号 [上], 图册.cbz",1,4,"<ComicInfo><Title>山间散记</Title><Writer>安然</Writer><LanguageISO>zh-Hans</LanguageISO><PageCount>4</PageCount></ComicInfo>");
        var second=Make("第二册.ZIP",2,3,"<ComicInfo><Series>雨夜来信</Series><Number>02</Number><Penciller>秋山</Penciller><LanguageISO>ja</LanguageISO></ComicInfo>");
        var window=Offscreen(new Session(desk,wire,true),files:[first]);
        var ct=CancellationToken.None;
        async Task ReadyBook()
        {
            await window.Ready;
            await Until(()=>window.Reader is {Displayed:true});
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        }
        try
        {
            Check(LocalBooks.Paths([first,first.ToUpperInvariant()]).Length==1&&LocalBooks.Normalize(Path.GetRelativePath(Environment.CurrentDirectory,first))==first,
                "relative paths become absolute and duplicate arguments collapse independently of case");
            foreach(string value in new[]{@"\\server\share\test.cbz",@"\\?\C:\test.cbz",@"C:\test.cbz:stream.zip",@"C:\aux.zip","https://example.org/file.zip","--test","error.exe"})
            {
                bool blocked=false;
                try { LocalBooks.Normalize(value); }catch(UserError){blocked=true;}
                Check(blocked,"reject non-book, device, remote or alternate stream input before any IO");
            }
            var registry=new Dictionary<(string,string),string>{[(".zip","")]="CompressedFolder",[(".cbz","")]="PreviousReader"};
            string? Read(string key,string value)=>registry.GetValueOrDefault((key,value));
            void Write(string key,string name,string? value)
            {
                if(value==null)registry.Remove((key,name));else registry[(key,name)]=value;
            }
            string app=Path.Combine(folder,"NHShelf.exe");
            OpenWith.Apply(app,true,Read,Write);
            Check(registry.Any(p=>p.Key.Item1.EndsWith(@"\open\command")&&p.Value=="\""+app+"\" \"%1\"")&&
                OpenWith.Lists.All(k=>registry.Keys.Any(p=>p.Item1==k)),"open-with plan quotes both paths and registers candidates for both formats");
            OpenWith.Apply(app,false,Read,Write);
            Check(Read(".zip","")=="CompressedFolder"&&Read(".cbz","")=="PreviousReader"&&
                !registry.Keys.Any(p=>OpenWith.Lists.Contains(p.Item1)||p.Item1.Contains("UserChoice")),"listing and unlisting never change Windows defaults");
            var prior=registry.ToArray();
            bool denied=false;
            try{OpenWith.Apply(Path.Combine(root,"moved.exe"),true,Read,(k,n,v)=>{if(k==OpenWith.Lists[1])throw new IOException();Write(k,n,v);});}
            catch(IOException){denied=true;}
            Check(denied&&registry.Count==prior.Length&&prior.All(p=>Read(p.Key.Item1,p.Key.Item2)==p.Value),
                "failure on second association rolls back the first and restores the previous executable");
            OpenWith.Apply(app,true,Read,Write,true,false);
            Check(Read(".cbz","")=="PreviousReader"&&!registry.Keys.Any(p=>p.Item1==OpenWith.Lists[1]),"CBZ action preserves another default and ignores ZIP");
            Check(Read(@"Applications\NHShelf.exe\shell\open\command","")=="\""+app+"\" \"%1\"",
                "Explorer manual EXE selection follows the new portable directory");
            registry.Remove((".cbz",""));
            OpenWith.Apply(app,true,Read,Write,true,true);
            Check(Read(".cbz","")=="NHShelf.OpenBook.1"&&Read(".zip","")=="CompressedFolder","an unassigned CBZ extension opens directly in the registered reader");
            var stamp=Packages.ArchiveStamp.Check(first);
            bool selected=false;
            FileLocation.Select(first,(item,count,children,flags)=>{
                var result=new StringBuilder(4000);
                selected=item!=0&&count==0&&children==0&&flags==0&&SHGetPathFromIDListEx(item,result,4000,0)&&
                    string.Equals(result.ToString(),first,StringComparison.OrdinalIgnoreCase);
                return 0;
            });
            Check(selected,"Windows resolves a single file PIDL, not its parent, including commas, spaces and Chinese characters");
            Check(FileLocation.Explorer(first,true).Arguments=="/select,\""+first+"\""&&FileLocation.Explorer(folder,false).ArgumentList.Single()==folder,
                "Explorer fallback selects the quoted file, directory commands still enter their folder");
            string missingNote="";
            FileLocation.Show(first+".missing",message=>missingNote=message,true);
            Check(missingNote.Length>0,"a vanished file gives feedback without silently opening the wrong folder");
            window.Show();await ReadyBook();
            int firstId=window.CurrentRoute.Id;
            Check(window.CurrentRoute is {Area:Area.Reader,LocalCopy:true,Page:1} && LocalBooks.Independent(firstId)&&
                desk.FileCount==1&&desk.Find(firstId)?.File==first,"cold launch indexes the original file and opens the native reader");
            Check(db.Item(firstId).Title=="山间散记"&&db.Item(firstId).Tags["artist"].Single()=="安然"&&
                db.Item(firstId).Tags["language"].Single()=="chinese"&&db.Item(firstId).Pages==4,
                "embedded title, author, ISO language and real page count");
            Check(wire.Calls.IsEmpty&&stamp==Packages.ArchiveStamp.Check(first)&&!Directory.EnumerateFiles(home,"*.cbz").Any(),
                "no initial online request, source mutation or copy for an ordinary file");
            Check(!Buttons(window.ReaderHeader,"官网收藏").Any()&&Buttons(window.ReaderHeader,"打开文件位置").Any()&&
                !Buttons(window.ReaderHeader,"复制当前页链接").Any(),"independent books have file location and no fake site actions");
            await Snapshot(window,"opened-local-reader");
            window.Travel(false);
            await Until(()=>window.CurrentRoute.Area==Area.Archive&&desk.CurrentTiles?.OnScreen().Any(i=>desk.ShownIds[i]==firstId)==true);
            Check(true,"cold file opens return to the visible local book");
            window.Travel(true);await ReadyBook();
            window.Reader!.Jump(3);await Until(()=>window.CurrentRoute.Page==3&&window.Reader.Displayed);
            await window.OpenLocalFiles([first]);await ReadyBook();
            Check(desk.FileCount==1&&window.CurrentRoute.Id==firstId&&window.CurrentRoute.Page==3,"repeat open preserves identity and resumes reading");
            Click(Command(window.ReaderHeader,"详情"));await window.Ready;
            Check(!Buttons(window.Body,"官网详情").Any()&&!Buttons(window.Body,"查找同系列").Any()&&
                Buttons(window.Body,"文件位置").Any()&&Children<TextBlock>(window.Body).Any(b=>b.Text=="安然"),"local metadata is selectable on the detail page without account controls");
            await Snapshot(window,"opened-local-detail");
            await OpenRoute(window,Area.Archive);
            Check(Buttons(desk,"打开文件并加入书架").Any()&&desk.ShownIds.Contains(firstId),"shelf has the keyboard-accessible file action and the book");
            string channel=Guid.NewGuid().ToString("N");
            using var single=new InstanceActivation(TrayChannel(channel));
            Task? opening=null;
            single.Listen(window.Dispatcher,desk.BringBack,paths=>{desk.BringBack();opening=window.OpenLocalFiles(paths);});
            await SendBook(channel,second);
            await Until(()=>opening!=null);await opening!;await ReadyBook();
            int secondId=window.CurrentRoute.Id;
            Check(firstId!=secondId&&desk.FileCount==2&&desk.Find(secondId)?.File==second&&db.Item(secondId).Name()=="雨夜来信 02",
                "warm ZIP launch via same-user IPC opens the right book in the existing process");
            using(var peer=new InstanceActivation(TrayChannel(channel)))
            {
                Check(!await peer.ForwardAsync(["relative.cbz"],500)&&!await peer.ForwardAsync([@"\\source\a.zip"],500),
                    "only canonical local paths can cross the instance pipe");
            }
            string moved=Path.Combine(folder,"已经改名.cbz");File.Move(first,moved);
            await window.OpenLocalFiles([moved]);await ReadyBook();
            Check(window.CurrentRoute.Id==firstId&&desk.Find(firstId)?.File==moved&&desk.FileCount==2,"renamed content recovers its existing shelf entry");
            var copy=Path.Combine(folder,"副本.cbz");File.Copy(moved,copy);
            await window.OpenLocalFiles([copy]);await ReadyBook();
            Check(desk.FileCount==2&&window.CurrentRoute.Id==firstId&&window.CurrentRoute.Page==3,"byte-identical copies do not duplicate rows or lose the reading page");
            var invalid=Path.Combine(folder,"损坏.cbz");File.WriteAllText(invalid,"not a zip");
            var duplicate=Make("重复页.cbz",5,3,duplicate:true);
            var empty=Make("空白.zip",3,0,"<ComicInfo/>");
            int b=desk.FileCount;
            await window.OpenLocalFiles([invalid,duplicate,empty,first]);
            Check(desk.FileCount==b&&window.CurrentRoute.Id==firstId,"missing, damaged, duplicate and empty files do not create records or steal the reader");
            var odd=Make("资料异常.zip",4,5,"<!DOCTYPE ComicInfo [<!ENTITY name SYSTEM 'file:///Z:/no'>]><ComicInfo><Title>&name;</Title></ComicInfo>");
            var conflict=Make("不一致 [NH-820027].cbz",6,7,"<ComicInfo><Title>本地名称</Title><Web>https://nhentai.net/g/820003/</Web><PageCount>8</PageCount></ComicInfo>");
            await window.OpenLocalFiles([invalid,conflict,odd]);await ReadyBook();
            int conflictId=window.CurrentRoute.Id;
            Check(desk.FileCount==b+2&&LocalBooks.Independent(conflictId)&&db.Item(conflictId).Pages==7&&desk.FileStatus(conflictId).Contains("冲突"),
                "multiple files skip bad archives, open the first readable one and refuse contradictory IDs or declared page counts");
            Check(db.Items.Values.Any(m=>m.Name()=="资料异常")&&wire.Calls.IsEmpty,"invalid XML or DTD is ignored and no local data is sent");
            var known=db.Item(812345);known.Title="长夜星河";known.Pages=6;known.JP="星の道";known.Tags["artist"]=["北辰"];
            var verified=Make("812345 - 长夜星河.cbz",7,6);
            await window.OpenLocalFiles([verified]);await ReadyBook();
            Check(window.CurrentRoute.Id==known.Id&&desk.Find(known.Id)?.File==verified&&db.Item(known.Id).JP=="星の道"&&wire.Calls.IsEmpty,
                "matching site ID, title and page count reuse metadata without a request");
            var wrong=Make("812345 - 另外一本.cbz",8,6);
            await window.OpenLocalFiles([wrong]);await ReadyBook();
            Check(LocalBooks.Independent(window.CurrentRoute.Id)&&desk.Find(known.Id)?.File==verified&&db.Item(known.Id).Title=="长夜星河",
                "a mislabeled file cannot overwrite a different verified book with the same number");
            db.Queue.Add(812346);var queued=db.Item(812346);queued.Title="海边漫步";queued.Pages=8;
            await window.OpenLocalFiles([Make("812346 - 海边漫步.cbz",9,8)]);await ReadyBook();
            Check(LocalBooks.Independent(window.CurrentRoute.Id)&&desk.InQueue(812346)&&desk.Find(812346)?.File==null,
                "an active queue identity is never hijacked by an outside file");
            var official=db.Item(812347);official.Title="秋日邮局";official.JP="秋の便り";official.Pages=4;
            string misleading=Make("812347 - 秋日邮局.zip",12,4,"<ComicInfo><Title>另一本书</Title><PageCount>4</PageCount></ComicInfo>");
            await window.OpenLocalFiles([misleading]);await ReadyBook();
            Check(LocalBooks.Independent(window.CurrentRoute.Id)&&desk.MatchedBook(window.CurrentRoute.Id)==0&&desk.Find(official.Id)?.File==null,
                "a matching filename cannot override contradictory embedded title evidence");
            string explicitWeb=Make("没有文件名线索.cbz",13,4,"<ComicInfo><Title>秋日邮局</Title><Web>https://nhentai.net/g/812347/</Web></ComicInfo>");
            await window.OpenLocalFiles([explicitWeb]);await ReadyBook();
            Check(window.CurrentRoute.Id==812347&&desk.Find(812347)?.File==explicitWeb&&wire.Calls.IsEmpty,
                "an exact embedded gallery link plus title and page count matches from the local catalog");
            string changed=Make("可替换的图片.zip",14,6);
            await window.OpenLocalFiles([changed]);await ReadyBook();int replaced=window.CurrentRoute.Id;
            window.Reader!.Jump(4);await Until(()=>window.CurrentRoute.Page==4&&window.Reader.Displayed);
            Make("可替换的图片.zip",15,3);
            await window.OpenLocalFiles([changed]);await ReadyBook();
            Console.WriteLine($"replacement identity changed {window.CurrentRoute.Id!=replaced}, new page {window.CurrentRoute.Page}, old file detached {desk.Find(replaced)?.File==null}, original page {desk.Find(replaced)?.Page}");
            Check(window.CurrentRoute.Id!=replaced&&window.CurrentRoute.Page==1&&desk.Find(replaced)?.File==null&&desk.Find(replaced)?.Page==4,
                "replacement at an existing path receives a fresh identity and the old reading record is not reassigned");
            var stale=Packages.Probe(changed,ct);
            File.SetLastWriteTimeUtc(changed,File.GetLastWriteTimeUtc(changed).AddMinutes(-5));
            bool refused=false;
            try{desk.IncludeBook(stale);}catch(UserError){refused=true;}
            Check(refused,"archive modification between inspection and indexing cancels the commit");
            await window.OpenLocalFiles([changed]);await ReadyBook();
            var fetched=ReviewSource.Sample(820003);
            var lookup=Make(fetched.EnglishTitle+" [NH-820003].cbz",10,fetched.NumPages);
            await window.OpenLocalFiles([lookup]);await ReadyBook();await window.MetadataCheck;
            int fetchedId=window.CurrentRoute.Id;
            Console.WriteLine("PUBLIC "+string.Join(",",wire.Calls)+" credential headers "+wire.WithKey.Count+" "+desk.FileStatus(fetchedId));
            Check(wire.Calls.Count==1&&wire.Calls.All(p=>p.EndsWith("/galleries/820003"))&&wire.WithKey.IsEmpty,
                "only an explicit public gallery ID is sent, no account header, title, local ID or file content");
            Check(db.Item(fetchedId).JP==fetched.JapaneseTitle&&db.Item(fetchedId).Tags.ContainsKey("artist")&&desk.FileStatus(fetchedId).Contains("已核对"),
                "background public metadata must match ID, title and pages before enrichment");
            Click(Command(window.ReaderHeader,"详情"));await window.Ready;
            Check(Buttons(window.Body,"查看匹配作品").Any()&&!Buttons(window.Body,"官网收藏").Any(),
                "only the verified ID can navigate to a separate site detail without turning local IDs into favorites");
            desk.Settings.DisabledNetwork|=Feature.Metadata;desk.SaveSettings();
            await window.OpenLocalFiles([Make("私人书名 [NH-820009].cbz",16,5)]);await ReadyBook();await window.MetadataCheck;
            Check(wire.Calls.Count==1,"metadata permission suppresses all public lookup even when a number is present");
            desk.Settings.DisabledNetwork&=~Feature.Metadata;
            desk.Settings.Offline=true;desk.SaveSettings();
            int reads=wire.Calls.Count;
            await window.OpenLocalFiles([Make("离线 [NH-820004].cbz",11,7)]);await ReadyBook();await window.MetadataCheck;
            Check(reads==wire.Calls.Count&&LocalBooks.Independent(window.CurrentRoute.Id)&&db.Favorites.Count==0,
                "opening in offline mode cannot fetch metadata or edit favorites");
            await OpenRoute(window,Area.DownloadLog);
            Check(Buttons(desk,"打开文件位置").Any(),"the transfer history has a precise file location action");
            await OpenRoute(window,Area.Archive);await Task.Delay(170);
            Check(desk.ShownIds.Distinct().Count()==desk.FileCount&&desk.ShownIds.Contains(secondId)&&desk.ShownIds.Contains(fetchedId),"rescan preserves ZIP files and deduplicates linked gallery numbers");
            await Snapshot(window,"opened-local-shelf");
            for(int k=0;k<16;k++)
                desk.IncludeBook(Packages.Probe(Make($"定位样本 {k}.cbz",30+k,2),ct));
            desk.Settings.ListView=true;
            var focusFile=Make("书架定位.cbz",55,3);
            foreach(bool paged in new[]{true,false})
            {
                db.ReaderState.Paged=paged;
                await OpenRoute(window,Area.DownloadLog);
                await window.OpenLocalFiles([focusFile]);await ReadyBook();
                int focusId=window.CurrentRoute.Id;
                window.Travel(false);
                await Until(()=>window.CurrentRoute.Area==Area.Archive&&desk.CurrentTiles?.OnScreen().Any(i=>desk.ShownIds[i]==focusId)==true);
                Check(paged?desk.ShownIds.Length<=12:Array.IndexOf(desk.ShownIds,focusId)>12,
                    paged?"return selects correct shelf page after a warm open":"return scrolls continuous shelf to the target after a repeated open");
            }
            b=desk.FileCount;
            desk.ExitProgram();await Task.Delay(100);
            wire=new(new ReviewSource());
            desk=new Shelf(home,wire,true);
            window=Offscreen(new Session(desk,wire,true),files:[copy]);
            window.Show();await ReadyBook();
            Check(desk.FileCount==b&&desk.Find(secondId)?.File==second&&window.CurrentRoute.Id==firstId&&window.CurrentRoute.Page==3,
                "restart restores the file index and the last local reading page");
            Check(desk.Books.Item(fetchedId).JP==fetched.JapaneseTitle&&desk.Books.Queue.SequenceEqual([812346])&&wire.Calls.IsEmpty,
                "verified metadata, queue and no-network file launch survive a restart");
        }
        finally
        {
            if(window.IsLoaded)desk.ExitProgram();
            await Task.Delay(120);Directory.Delete(root,true);
        }
    }
}
