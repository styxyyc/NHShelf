using System.IO;
using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Runtime.Loader;
using System.Text.Json;
using NativeShelf.Bookshelf;
using NativeShelf.Core;
using NativeShelf.UI;
using Store45 = NativeShelf.Bookshelf.Catalog;

namespace NativeChecks;

internal static partial class Program
{
    static async Task Compatibility()
    {
        var root = Fresh();
        string source=Directory.CreateDirectory(Path.Combine(root, "独立版")).FullName;
        string desk=Directory.CreateDirectory(Path.Combine(root,"书库")).FullName;
        string from=Path.Combine(source,"native-v1.sqlite");
        string cbz=Path.Combine(source,"linked-original.cbz");
        static string Sum(string p)=>Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(p)));
        try
        {
            if(!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("NHSHELF_50_DLL")))
                RoundTrip50(Directory.CreateDirectory(Path.Combine(root,"previous","书库")).FullName);
            if(!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("NHSHELF_51_DLL")))
                RoundTrip51(Directory.CreateDirectory(Path.Combine(root,"previous51","书库")).FullName);
            if(!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("NHSHELF_511_DLL")))
                RoundTrip51(Directory.CreateDirectory(Path.Combine(root,"previous511","书库")).FullName,true);
            if(!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("NHSHELF_512_DLL")))
                RoundTrip51(Directory.CreateDirectory(Path.Combine(root,"previous512","书库")).FullName,true,true);
            if(!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("NHSHELF_52_DLL")))
                RoundTrip52(Directory.CreateDirectory(Path.Combine(root,"previous52","书库")).FullName);
            if(!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("NHSHELF_521_DLL")))
                RoundTrip52(Directory.CreateDirectory(Path.Combine(root,"previous521","书库")).FullName,true);
            if(!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("NHSHELF_522_DLL")))
                RoundTrip52(Directory.CreateDirectory(Path.Combine(root,"previous522","书库")).FullName,tray:true);
            if(!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("NHSHELF_523_DLL")))
                RoundTrip52(Directory.CreateDirectory(Path.Combine(root,"previous523","书库")).FullName,browse:true);
            if(!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("NHSHELF_543_DLL")))
                RoundTrip52(Directory.CreateDirectory(Path.Combine(root,"previous543","书库")).FullName,browse:true,mobile:true,icons:true);
            if(!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("NHSHELF_561_DLL")))
                RoundTrip560(Directory.CreateDirectory(Path.Combine(root,"previous561","书库")).FullName,true);
            if(!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("NHSHELF_560_DLL")))
                RoundTrip560(Directory.CreateDirectory(Path.Combine(root,"previous560","书库")).FullName);
            if(!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("NHSHELF_550_DLL")))
                RoundTrip550(Directory.CreateDirectory(Path.Combine(root,"previous550","书库")).FullName);
            if(!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("NHSHELF_540_DLL")))
                RoundTrip52(Directory.CreateDirectory(Path.Combine(root,"previous540","书库")).FullName,browse:true,mobile:true);
            if(!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("NHSHELF_530_DLL")))
                RoundTrip52(Directory.CreateDirectory(Path.Combine(root,"previous530","书库")).FullName,browse:true,lan:true);
            var first=ReviewSource.Sample(820008) with {NumPages=3};
            var second=ReviewSource.Sample(820010);
            var third=ReviewSource.Sample(820011);
            var anchor=new Route(Area.Reader,Id:first.Id,Page:2,LocalCopy:true);
            using(var zip=ZipFile.Open(cbz,ZipArchiveMode.Create))
            for(int i=1;i<=3;i++)
            {
                using var file=zip.CreateEntry(i+".png").Open();file.Write(ReviewArt.Draw(first.Id,i,true));
            }
            using(var local=new LocalLibrary(source))
            {
                local.Visit(first,2);local.Mark(first,true);local.Downloaded(first,cbz);
                local.Settings.Bookmarks.Add(new(anchor,"第二页",Zoom:1.4));
                local.Settings.Picks.Add(third);
                local.Settings.OpenTabs.Add(new(new(Area.Detail,Id:second.Id),"示例"));
                local.Visit(second,2);local.Mark(second,true);
                local.Downloaded(third,Path.Combine(source,"missing.cbz"));
                local.Remember("fixture-only");local.SaveSettings();
            }
            using(var sql=new Sqlite(from))
                sql.Run("INSERT OR REPLACE INTO config VALUES('account',?)",new byte[]{4,5,6,7});
            string before=Sum(from), bytes=Sum(cbz);
            var old=new Library {Folder=desk,Queue=[900111,900114],Pick=[900112],Favorites=[second.Id],
                Visits=[new(second.Id,6,second.NumPages,DateTime.Now.AddHours(1))],Groups=new(){["沿海"]=[second.Id]},
                LastView=4, RestoreTabs=true,WasWeb=false,AutoCache=false};
            old.Windows.Add(new("https://nhentai.net/g/820008/2/","","",0,15,true));
            old.Windows.Add(new("https://other.invalid/g/1/","","",0,0,false));
            old.Windows.Add(new("https://nhentai.net/search/?q=language%3Aenglish&page=2","","",0,23,false));
            old.Explore.Votes[900113]=new(1,DateTimeOffset.UtcNow);
            old.Item(900111).Title="任务一";old.Item(900111).Tags["artist"]=["Zed"];
            old.Item(900114).Title="任务三";old.Item(900114).Tags["artist"]=["Aster"];old.Item(900112).Title="任务二";
            old.Item(second.Id).Title="本机优先的旧标题";old.Save(desk);
            using(var sql = new Sqlite(Store45.PathFor(desk)))sql.Run("DELETE FROM settings WHERE id IN (3,4)");
            CompareAgainst45(desk, false);
            var review=new ReviewSource();
            var store=new Shelf(desk,review);
            var beforeUpgrade=Directory.GetFiles(Path.Combine(desk,"backups"),"*-before-5.1.json").Single();
            var preserved=JsonSerializer.Deserialize<Library>(File.ReadAllBytes(beforeUpgrade))!;
            Check(preserved.Favorites.SequenceEqual(old.Favorites) && preserved.Queue.SequenceEqual(old.Queue) &&
                preserved.Windows.Count==old.Windows.Count && !preserved.ReaderState.Converted,
                "first 5.2 open preserves a pre-conversion snapshot of the 4.5 data");
            var shell=Offscreen(new Session(store,review));
            try
            {
                shell.Show();await shell.Ready;
                Check(shell.CurrentRoute.Area==Area.Queue && shell.PageCount==3 && store.ViewId==4,
                    "4.5 active manager page restored ahead of inactive browser tabs");
                Check(store.Settings.OpenTabs[0].Route is { Area:Area.Reader, Id:820008,Page:2 }
                    && store.Settings.OpenTabs[1].Route is { Area:Area.Search, Query:"language:english", Page:2 },
                    "legacy work URLs become native page and search routes");
                Check(store.Books.ReaderState.Unmapped==1 && store.Books.Windows.Count==3,
                    "unrecognized links retained in old workspace without navigation");
                Check(!store.Books.AutoOrder && !store.Books.PlanQueue() && store.Books.Queue.SequenceEqual(old.Queue),
                    "opening the native queue preserves existing 4.5 priorities even with smart filenames");
                store.Books.Naming.Aliases["A. Mori"]="青森";
                store.Books.Naming.Edits[900111]=new("青森","沿海","2","回信");
                store.Books.Naming.ChineseFirst=true;
                var plan=await Task.Run(()=>NativeImport.Preview(from,default));
                Check(plan.Records.Count==2&&plan.Marks.Count==1&&plan.Skipped==1,
                    "standalone preview ignores missing files and reads only requested record types");
                Check(store.Books.ReaderState.Later.Count==0 && !store.Books.ReaderState.NativeImported,
                    "preview alone leaves current library unchanged");
                store.ImportNative(plan);
                string backup=Directory.GetFiles(Path.Combine(desk,"backups"),"*-before-native-import.json").Single();
                Check(store.Books.ReaderState.Later.Count==2 && store.Settings.Bookmarks.Single().Route==anchor &&
                    store.Settings.Bookmarks.Single().Zoom==1.4, "saved items and page bookmark import together");
                Check(store.Find(first.Id)?.Page==2&&store.Find(second.Id)?.Page==6&&store.Books.Item(second.Id).Title=="本机优先的旧标题",
                    "newest progress wins, established metadata protected");
                Check(store.Find(first.Id)?.File==cbz && store.FileCount==1 && !store.Eligible(first.Id),
                    "outside CBZ is linked in place and protected from duplicate download");
                Check(store.Books.Favorites.SequenceEqual(old.Favorites) && store.Books.Queue.SequenceEqual(old.Queue)
                    && store.Books.Pick.SequenceEqual(old.Pick) && store.Books.Explore.Votes.ContainsKey(900113),
                    "import cannot enqueue, replace online favorites or reset feedback");
                Check(store.ReadKey()==null && !File.Exists(Path.Combine(desk,"favorites-key.dpapi")) &&
                     store.Recent().Count==0 && store.Settings.OpenTabs.Count==3,
                    "independent credentials, active tabs, search and pending selections never transfer");
                store.ImportNative(plan);
                Check(store.Settings.Bookmarks.Count==1&&store.Books.Visits.Count==2&&store.Books.ReaderState.Links.Count==1,
                    "second import is idempotent");
                shell.Go(anchor); await shell.Ready;
                await Until(()=>shell.Reader is {Displayed:true,Page:2});
                Check(shell.Reader!.Page==2,"linked file works in the native page reader");
                shell.Close();
                Check(before==Sum(from) && bytes==Sum(cbz),"standalone database and CBZ remain byte-identical");
                var automatic=Library.Load(desk);
                automatic.Naming.ManualOrder=false;
                automatic.Naming.Sort=true;
                automatic.Tracking.Hover=false;
                automatic.Tracking.Choices.Preferred.Add(41);
                automatic.Tracking.Choices.Corrections[41]=new(second.Id,true);
                automatic.Tracking.Artists[4]=ArtistWatch.Create(new(4,"artist","studio echo"),DateTimeOffset.UtcNow);
                automatic.Tracking.Reports[second.Id]=new(Chapter(second.Id,"Winter Vol 1"),[Chapter(41,"Winter Vol 2")],DateTimeOffset.UtcNow);
                automatic.Save(desk);
                Check(Library.Load(desk).AutoOrder, "a matching queue stamp keeps the user's automatic ordering");
                CompareAgainst45(desk,true);
                var updated=Library.Load(desk);
                Check(!updated.Tracking.Hover&&updated.Tracking.Artists.ContainsKey(4)&&updated.Tracking.Reports[second.Id].Matches.Single().Id==41,
                    "5.1 authors, settings and saved matches survive a genuine 4.5 round trip");
                Check(updated.Tracking.Choices.Preferred.SetEquals([41])&&updated.Tracking.Choices.Corrections.GetValueOrDefault(41)==new SeriesCorrection(second.Id,true),
                    "4.5 rewrite preserves 5.2 edition preferences and corrections");
                updated.PlanQueue();
                Check(!updated.AutoOrder && updated.Queue.SequenceEqual(old.Queue.AsEnumerable().Reverse()),
                    "4.5 reprioritization after a 5.2 save survives another 5.2 open");
                updated.Queue.Clear();
                updated.Enqueue(old.Queue, new());
                Check(updated.AutoOrder, "starting a fresh queue re-enables the chosen automatic ordering");
                Check(updated.Naming.ChineseFirst && updated.Naming.Aliases["A. Mori"]=="青森" &&
                    updated.NameFor(900111).Display=="[青森] 沿海 02 回信" && updated.Item(900111).Title=="任务一",
                    "queue name overrides, aliases and catalog title survive a genuine 4.5 save");
                Check(updated.ReaderState.Later.Count==2&&updated.ReaderState.Links[first.Id]==cbz &&
                    updated.Explore.Votes.Count==1 && updated.Groups["沿海"].Contains(second.Id),
                    "row three and exploration signals survive a genuine 4.5 save");
                var rollback=Library.RestoreBackup(desk,backup);
                Check(rollback.Queue.SequenceEqual(old.Queue)&&rollback.ReaderState.Later.Count==0&&
                    rollback.ReaderState.Links.Count==0 && rollback.ReaderState.Options.Bookmarks.Count==0 &&
                    rollback.Groups["沿海"].SetEquals(old.Groups["沿海"])&&bytes==Sum(cbz),
                    "pre-import snapshot restores 4.5 state without touching external books");
                string redo=Directory.GetFiles(Path.Combine(desk,"backups"),"*-before-restore.json").Single();
                var after=Library.RestoreBackup(desk,redo);
                Check(after.ReaderState.Later.Count==2 && after.ReaderState.Options.Bookmarks.Single().Route==anchor,
                    "automatic before-restore backup can recover merged state");
            }
            finally{ if(shell.IsVisible)shell.Close(); }
        }
        finally{await Task.Delay(100);Directory.Delete(root,true);}
    }

    static void CompareAgainst45(string root,bool after,bool version50=false,bool version51=false,bool version511=false,bool version52=false,bool version521=false,bool version522=false,bool version523=false,bool version530=false,bool version512=false,bool version540=false,bool version543=false,bool version550=false,bool version560=false,bool version561=false)
    {
        // WPF identifies resources by short assembly name. Keep the two
        // versions in separate processes, as in a real application restart.
        string token=Guid.NewGuid().ToString("N");
        string marker=Path.Combine(root, ".fixture-"+token);
        File.WriteAllText(marker,token);
        var start=new ProcessStartInfo(Environment.ProcessPath!)
        {
            UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,
            RedirectStandardError=true
        };
        if(Path.GetFileNameWithoutExtension(start.FileName).Equals("dotnet",StringComparison.OrdinalIgnoreCase))
            start.ArgumentList.Add(typeof(Program).Assembly.Location);
        start.Environment["NHSHELF_COMPAT_TOKEN"]=token;
        start.ArgumentList.Add("--compat-worker");start.ArgumentList.Add(root);start.ArgumentList.Add((version561?"561-":version560?"560-":version550?"550-":version543?"543-":version540?"540-":version530?"530-":version523?"523-":version522?"522-":version521?"521-":version52?"52-":version512?"512-":version511?"511-":version51?"51-":version50?"50-":"")+(after?"after":"before"));
        using var worker=Process.Start(start)!;
        if(!worker.WaitForExit(30000)){worker.Kill();throw new TimeoutException("compatibility worker");}
        File.Delete(marker);
        if(worker.ExitCode!=0)throw new InvalidOperationException("Compatibility worker: "+worker.StandardError.ReadToEnd());
        Check(worker.StandardOutput.ReadToEnd().Contains("PASS"),
            version561?(after?"actual 5.6.1 saves the 5.6.2 reader and cover settings":"actual 5.6.1 writes the themed fixture"):
            version560?(after?"actual 5.6.0 reopens and saves the 5.6.2 miniature cover setting":"actual 5.6.0 saves its legacy 230-pixel cover preference"):
            version550?(after?"actual 5.5.0 reopens and saves the 5.6.2 themed library":"actual 5.5.0 writes its legacy compact and disabled-motion preferences"):
            version543?(after?"actual 5.4.3 reopens and saves the 5.6.2 themed library":"actual 5.4.3 writes the original appearance and mobile fixture"):
            version540?(after?"actual 5.4.0 saves the 5.6.2 library with mobile reading progress":"actual 5.4.0 writes the previous mobile fixture"):
            version530?(after?"actual 5.3.0 saves the 5.6.2 library with mobile reading progress":"actual 5.3.0 writes the LAN fixture"):
            version512?(after?"actual 5.1.2 reopens and saves the library":"actual 5.1.2 writes the fixture"):
            version523?(after?"actual 5.2.3 saves the 5.6.2 library with local files":"actual 5.2.3 writes the browse fixture"):
            version522?(after?"actual 5.2.2 saves the 5.6.2 library with local files":"actual 5.2.2 writes the tray fixture"):
            version521?(after?"actual 5.2.1 reopens and saves the 5.6.2 queue and tray preference":"actual 5.2.1 writes the tray fixture"):
            version52?(after?"actual 5.2 reopens and saves a 5.6.2 queue":"actual 5.2 writes the download fixture"):
            version511?(after?"actual 5.1.1 saved the 5.2 library":"actual 5.1.1 wrote the fixture"):
            version51?(after?"actual 5.1 saved the 5.2 library":"actual 5.1 wrote the fixture"):
            version50?(after?"actual 5.0 binary reopens and saves 5.2 data":"actual 5.0 fixture writer"):after?"actual 4.5 binary reopens and saves the 5.2 library":"original 4.5 writes the source fixture");
    }
    static int CompatibilityWorker(string fixture,string step)
    {
        try
        {
            string root=Path.GetFullPath(fixture);
            string? tag=Environment.GetEnvironmentVariable("NHSHELF_COMPAT_TOKEN");
            if(!Guid.TryParseExact(tag,"N",out _) || !root.StartsWith(Path.Combine(Path.GetTempPath(),"NHNativeTests-"), StringComparison.OrdinalIgnoreCase)
                || !root.EndsWith(Path.DirectorySeparatorChar+"书库") ||
                !File.Exists(Path.Combine(root,".fixture-"+tag)))return 4;
            if(step is "561-before" or "561-after")Work550(root,step=="561-after",true,true);
            else if(step is "560-before" or "560-after")Work550(root,step=="560-after",true);
            else if(step is "550-before" or "550-after")Work550(root,step=="550-after");
            else if(step is "543-before" or "543-after")Work50(root,step=="543-after",version52:true,mobile:true,icons:true);
            else if(step is "540-before" or "540-after")Work50(root,step=="540-after",version52:true,mobile:true);
            else if(step is "530-before" or "530-after")Work50(root,step=="530-after",version52:true,lan:true);
            else if(step is "512-before" or "512-after")Work50(root,step=="512-after",version51:true,transfer:true);
            else if(step is "523-before" or "523-after")Work50(root,step=="523-after",version52:true,browse:true);
            else if(step is "522-before" or "522-after")Work50(root,step=="522-after",version52:true,tray:true);
            else if(step is "521-before" or "521-after")Work50(root,step=="521-after",patch:true,version52:true);
            else if(step is "52-before" or "52-after")Work50(root,step=="52-after",version52:true);
            else if(step is "511-before" or "511-after")Work50(root,step=="511-after",true,true);
            else if(step is "51-before" or "51-after")Work50(root,step=="51-after",true);
            else if(step is "50-before" or "50-after")Work50(root,step=="50-after");
            else Work45(root,step=="after");
            return 0;
        }
        catch(Exception e){Console.Error.WriteLine(e);return 1;}
    }
    static void Work45(string root,bool after)
    {
        // Optional exact cross-version acceptance test. The shipping app has
        // no link, compile reference, or runtime dependency on this assembly.
        var historical=Environment.GetEnvironmentVariable("NHSHELF_45_DLL");
        var filename=Path.GetFullPath(string.IsNullOrWhiteSpace(historical)
            ? Path.Combine("..","src","bin","Release","net10.0-windows","win-x64","NHShelf.dll")
            : historical);
        if(!File.Exists(filename))throw new FileNotFoundException("Set NHSHELF_45_DLL or build NHShelf 4.5 in ../src to run --compat.");
        var alc=new AssemblyLoadContext("4.5 compatibility",isCollectible:true);
        try
        {
            var dll=alc.LoadFromAssemblyPath(filename);
            if(dll.GetName().Version is not { Major:4, Minor:5 })throw new InvalidOperationException("Expected 4.5");
            var type=dll.GetType("Library",true)!;
            var value=type.GetMethod("Load")!.Invoke(null,[root])!;
            var data=JsonSerializer.SerializeToElement(value,type);
            Check(data.GetProperty("Queue")[0].GetInt32()==900111&&data.GetProperty("Pick")[0].GetInt32()==900112&&
                data.GetProperty("Favorites")[0].GetInt32()==820010 && data.GetProperty("Groups").GetProperty("沿海")[0].GetInt32()==820010
                &&data.GetProperty("Windows").GetArrayLength()==3,
                after?"actual 4.5 binary reopens merged database with queue, groups and windows":"actual 4.5 fixture writer recognizes its source library");
            if (after) ((List<int>)type.GetProperty("Queue")!.GetValue(value)!).Reverse();
            type.GetMethod("Save")!.Invoke(value,[root]);
        }
        finally{alc.Unload();}
    }
}
