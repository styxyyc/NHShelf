using System.Runtime.InteropServices;
using NativeShelf.UI;

[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
namespace NativeShelf;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        if (args is ["--export-shelf" or "--apply-shelf" or "--merge-shelf" or "--delta-shelf", ..])
        {
            try { Environment.ExitCode = Core.RustCore.Available ? Core.ShelfFiles.Exchange(args) : 2; }
            catch (Exception ex) { Console.Error.WriteLine(ex.Message); Environment.ExitCode = 1; }
            return;
        }
        if (args.Contains("--self-check") || args is ["--self-check-tray"])
        {
            Environment.ExitCode = SelfCheck.Run(args is ["--self-check-tray"]); return;
        }
        if (args.Length == 2 && args[0] == "--test")
        {
            _ = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            string log = Path.GetFullPath(args[1]);
            var scratch = Directory.CreateTempSubdirectory("NHShelfRegression-");
            try
            {
                var report = Path.Combine(scratch.FullName, "result.txt");
                Bookshelf.Tests.Run(report);
                File.Copy(report,log,true);
            }
            finally
            {
                try { scratch.Delete(recursive:true); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            }
            return;
        }
        if(args is ["--associate-cbz"])
        {
            try{Environment.ExitCode=OpenWith.AssociateCbz(Environment.ProcessPath!)?0:3;}
            catch(Exception e)when(e is UserError or IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {Environment.ExitCode=2;}
            return;
        }
        bool demo = args.Contains("--demo");
        string[] files=[];
        try
        {
            var input=args.Where(a=>a is not ("--demo" or "--sync")).ToArray();
            if(input.Length>0)files=LocalBooks.Paths(input);
        }
        catch(UserError error){MessageBox.Show(error.Message,"NHShelf");Environment.ExitCode=2;return;}
        using var single = new InstanceActivation(demo ? @"Local\NHShelf562Lan.Review" : @"Local\NHShelfQueueV1");
        if (!single.IsPrimary)
        {
            if(files.Length>0 && single.Signalled && !single.ForwardAsync(files).GetAwaiter().GetResult())
                MessageBox.Show("运行中的 NHShelf 未接收文件。请从托盘退出旧版，或在新版中按 Ctrl+O 重新打开。","NHShelf");
            else if (!single.Signalled)
                MessageBox.Show("另一个版本的 NHShelf 已在运行。请先从旧窗口或任务栏右下角 ∧ 中的旧版图标退出，再打开新版。","NHShelf 5.8.0");
            return;
        }
        var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
        var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), demo ? "NHShelf562Lan.Review" : "NHShelf");
        app.DispatcherUnhandledException += (_, e) =>
        {
            if (e.Exception is not (IOException or UnauthorizedAccessException or UserError or System.Security.Cryptography.CryptographicException)) return;
            MessageBox.Show(UserError.Explain(e.Exception), "NHShelf 5.8.0", MessageBoxButton.OK, MessageBoxImage.Warning);
            e.Handled = true;
        };
        try
        {
            var source = demo ? new ReviewSource() : null;
            var store = new Bookshelf.Shelf(root, source, demo);
            if (demo) { store.Settings.Offline = false; store.ClearCache(); }
            var session = new Session(store, source, demo);
            var window = new Shell(session, args.Contains("--sync") ? new(Area.Collection) : null,openFiles:files);
            if (!demo)
            {
                window.IconAppearanceChanged += ShortcutIcons.Refresh;
                window.Loaded += (_, _) => ShortcutIcons.Refresh(store.IsDark);
            }
            window.Loaded += (_,_) => window.StartTrackingTimer();
            app.SessionEnding += (_,_)=>store.EndSession();
            app.MainWindow = window;
            single.Listen(window.Dispatcher,store.BringBack,paths=>{store.BringBack();_=window.OpenLocalFiles(paths);});
            app.Run(window);
        }
        catch (Exception error)
        {
            MessageBox.Show("启动未完成。" + UserError.Explain(error) + "\n数据目录：" + root, "NHShelf 5.8.0", MessageBoxButton.OK, MessageBoxImage.Error);
            Environment.ExitCode = 1;
        }
    }
}
