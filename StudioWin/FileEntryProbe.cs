using System.IO.Compression;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
namespace Shelf;

public sealed partial class Main{
    async Task CheckFileEntry(Action<bool,string> check,Func<Func<bool>,Task> until){
        var path=Path.Combine(output,"命令行 测试.cbz");
        var second=Path.Combine(output,"拖放 归档.ZIP");
        if(!File.Exists(path))
        using(var zip=ZipFile.Open(path,ZipArchiveMode.Create))
            for(int i=1;i<=5;i++)zip.CreateEntryFromFile(Path.Combine(AppContext.BaseDirectory,"Native.png"),i+".png");
        if(!File.Exists(second))File.Copy(path,second);
        var bytes=File.ReadAllBytes(path);
        await StartSession([Environment.GetCommandLineArgs()[0],path]);
        await until(()=>readingView!=null && history.Count==1);
        check(Root.AllowDrop && page=="书库" && history[0].LocalPath==path,"single file argument opens spaced Unicode CBZ");
        await readingView.Show(3);
        await Shot("direct-open",400);
        var first=readingView;
        async Task Drop(params string[] paths){
            var files=new List<IStorageItem>();
            foreach(var file in paths)files.Add(await StorageFile.GetFileFromPathAsync(file));
            var data=new DataPackage();
            data.SetStorageItems(files);
            await OpenDroppedArchive(data.GetView());
        }
        await Drop(path,second);
        check(readingView==first && first.Current==3,"multiple files leave reader unchanged");
        await Drop(Path.Combine(AppContext.BaseDirectory,"Native.png"));
        check(readingView==first,"unsupported type ignored");
        await Drop(second);
        await until(()=>readingView!=first && history.Count==2);
        check(history[0].LocalPath==second && readingView.Current==1,"StorageItems ZIP switches reader");
        await readingView.Show(4);
        await Drop(path);
        await until(()=>readingView.Current==3);
        check(history.Single(b=>b.LocalPath==second).LastPage==4,"switch back resumes independent pages");
        CloseReader();
        check(library.Search().Count==0 && manager.Jobs.Length==0 && bytes.SequenceEqual(File.ReadAllBytes(path)) &&
            bytes.SequenceEqual(File.ReadAllBytes(second)),"no indexing, downloads or archive writes");
    }
}
