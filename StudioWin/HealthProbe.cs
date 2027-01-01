using System.Diagnostics;
using System.IO.Compression;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;
using Shelf.Reading;
namespace Shelf;
public sealed partial class Main{
    async Task CheckHealth(Action<bool,string> check,Func<Func<bool>,Task> until){
        var path=Path.Combine(checkRoot,"sample.cbz");
        using(var stream=new InMemoryRandomAccessStream()){
            var encoder=await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId,stream);
            encoder.SetPixelData(BitmapPixelFormat.Bgra8,BitmapAlphaMode.Ignore,2800,3800,96,96,new byte[2800*3800*4]);
            await encoder.FlushAsync();
            using var zip=ZipFile.Open(path,ZipArchiveMode.Create);
            for(int i=1;i<=16;i++){
                stream.Seek(0);
                using var page=zip.CreateEntry($"{i:D2}.png",CompressionLevel.NoCompression).Open();
                await stream.AsStreamForRead().CopyToAsync(page);
            }
        }
        var log=Path.Combine(output,"health.txt");
        using var proc=Process.GetCurrentProcess();
        var clock=Stopwatch.StartNew();
        double last=0,max=0;
        void Tick(object sender,object args){
            var now=clock.Elapsed.TotalMilliseconds;
            if(last>0)max=Math.Max(max,now-last);
            last=now;
        }
        void Sample(string label){
            proc.Refresh();
            File.AppendAllText(log,$"{label} ms={clock.ElapsedMilliseconds} private={proc.PrivateMemorySize64>>20} working={proc.WorkingSet64>>20} heap={GC.GetTotalMemory(false)>>20} handles={proc.HandleCount} cpuMs={proc.TotalProcessorTime.TotalMilliseconds:F0} maxGap={max:F1} tasks={ThreadPool.PendingWorkItemCount} books={all.Count} covers={cache.Bytes>>20} {readingView?.Stats}\n");
            max=0;
        }
        Microsoft.UI.Xaml.Media.CompositionTarget.Rendering+=Tick;
        try{
            Sample("start");
            int rounds=Environment.GetCommandLineArgs().Contains("--soak")?40:6;
            for(int pass=0;pass<rounds;pass++){
                for(int i=0;i<1500;i++)online.Map(new NativeShelf.Core.Card(10000+pass*1500+i,"Synthetic "+i,NumPages:16,TagIds:[1,2,3]));
                await OpenArchive(path,1);
                await until(()=>readingView?.Current==1 && history.Any(b=>b.LocalPath==path));
                readingView.Jump(6);
                await until(()=>readingView.Current==6);
                await Task.Delay(650);
                Sample("read"+pass);
                check(readingView.ReadyPage(6) && readingView.CacheCount<=2 && readingView.CacheCount>1,"full size page with bounded neighbor "+pass);
                for(int p=7;p<=14;p++){readingView.Jump(p);await Task.Delay(20);}
                var close=Stopwatch.StartNew();
                CloseReader();
                File.AppendAllText(log,$"close={close.Elapsed.TotalMilliseconds:F1}\n");
                await Task.Delay(450);
                Sample("closed"+pass);
            }
            await Task.Delay(1800);
            Sample("idle");
            check(readingView==null && history.Any(b=>b.LocalPath==path && b.Furthest>=6),"rapid turns and close");
            check(all.Count<=768,"inactive catalog trimmed");
            var owner=history.Single(b=>b.LocalPath==path);
            var progress=ProgressPath(owner.LocalKey);
            await store.Visits.FlushAsync();
            check(store.Read<SavedBook>(Owner,"history").Single(x=>x.LocalPath==path).Page==owner.LastPage,"final close persists current page");
            File.WriteAllText(progress,"{");
            await OpenArchive(path,3);
            await until(()=>readingView?.Current==3);
            var view=readingView;
            CloseReader();
            check(view.SaveError==null && Directory.GetFiles(Path.GetDirectoryName(progress),"*.invalid").Length==1,"damaged progress preserved and replaced");
            File.WriteAllText(progress,"");
            Directory.CreateDirectory(progress+".tmp");
            await OpenArchive(path,4);
            await until(()=>readingView?.Current==4);
            view=readingView;
            CloseReader();
            check(view.SaveError!=null && readingView==null && File.ReadAllText(progress)=="","denied temp path closes reader without losing original");
            await store.Visits.FlushAsync();
            var saved=store.Read<SavedBook>(Owner,"history").Single(x=>x.LocalPath==path);
            check(saved.Page==4,"ordered final history write");
            using(var blocker=new NativeShelf.Core.Sqlite(Path.Combine(checkRoot,"winui-v1.sqlite"))){
                blocker.Run("BEGIN IMMEDIATE");
                try{
                    var held=Stopwatch.StartNew();
                    for(int p=5;p<=12;p++)RecordVisit(owner,new(p,14));
                    File.AppendAllText(log,$"enqueue8Ms={held.Elapsed.TotalMilliseconds:F2}\n");
                    await Task.Delay(120);
                    check(owner.LastPage==12,"UI updates during SQLite writer contention");
                }finally{blocker.Run("ROLLBACK");}
            }
            await store.Visits.FlushAsync();
            check(store.Read<SavedBook>(Owner,"history").Single(x=>x.LocalPath==path).Page==12,"last queued visit survives lock");
            var missing=Path.Combine(checkRoot,"missing.cbz");
            await OpenArchive(missing);
            check(readingView==null,"missing file leaves reader closed");
            File.WriteAllText(missing,"not a zip");
            await OpenArchive(missing);
            check(readingView==null,"invalid archive leaves reader closed");
        }finally{Microsoft.UI.Xaml.Media.CompositionTarget.Rendering-=Tick;}
    }
}
