using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using NativeShelf;
using NativeShelf.Core;
using NativeShelf.Bookshelf;
using NativeShelf.UI;

namespace NativeChecks;

internal static partial class Program
{
    sealed class TrayProbe : INotificationIcon
    {
        public int Probes, Removes, Alerts, Disposals;
        public bool Accept=true, Fail;
        public bool Ensure()
        {
            Probes++;
            if(Fail) throw new Win32Exception("simulated shell failure");
            return Accept;
        }
        public void Remove()=>Removes++;
        public bool Notify(string message) { Alerts++; return Accept; }
        public void Dispose()=>Disposals++;
    }
    static string TrayChannel(string token) => @"Local\NHShelf.TrayCheck."+token;
    static int TrayPeer(string token)
    {
        using var second=new InstanceActivation(TrayChannel(token));
        return !second.IsPrimary && second.Signalled ? 0 : 14;
    }
    static async Task SignalFromSecondProcess(string token)
    {
        var start=new ProcessStartInfo(Environment.ProcessPath!) {
            UseShellExecute=false, CreateNoWindow=true, WindowStyle=ProcessWindowStyle.Hidden
        };
        if(Path.GetFileNameWithoutExtension(start.FileName).Equals("dotnet",StringComparison.OrdinalIgnoreCase))
            start.ArgumentList.Add(typeof(Program).Assembly.Location);
        start.ArgumentList.Add("--tray-peer");
        start.ArgumentList.Add(token);
        using var peer=Process.Start(start)!;
        await peer.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
        Check(peer.Id!=Environment.ProcessId && peer.ExitCode==0,"second process signals existing instance without opening the library");
    }
    [DllImport("user32.dll")] static extern bool IsIconic(nint hwnd);
    [DllImport("user32.dll")] static extern bool IsZoomed(nint hwnd);
    static nint TrayWindow(Window window)=>new System.Windows.Interop.WindowInteropHelper(window).Handle;
    static async Task TrayChecks()
    {
        CheckAppIcons();
        var window=new Window {
            WindowStartupLocation=WindowStartupLocation.Manual,Left=-12000,Top=-12000,Width=250,Height=180,
            ShowActivated=false,ShowInTaskbar=false,Opacity=0
        };
        var probe=new TrayProbe();
        List<string> notes=[];
        using var tray=new TrayController(window,false,"NHShelf test",notes.Add,()=>{},probe);
        async Task Flush() => await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        try
        {
            window.Show();
            window.WindowState=WindowState.Minimized;
            await Flush();
            Check(window.IsVisible && !tray.Hidden && probe.Probes==0,"opt-out uses ordinary minimize and does not request an icon");
            tray.Restore();
            probe.Accept=false;
            Check(!tray.SetEnabled(true) && !tray.Registered,"registration failure is reported");
            window.WindowState=WindowState.Minimized;
            await Flush();
            Check(window.IsVisible && !tray.Hidden && window.WindowState==WindowState.Minimized,"failed icon registration cannot orphan minimized window");
            tray.Restore();
            Check(window.IsVisible && notes.Count==1 && notes[0].Contains("任务栏"),"restore explains fallback");
            probe.Fail=true;
            tray.ContinueInTray();
            await Flush();
            Check(window.IsVisible && !tray.Hidden && notes.Count==2,"Win32 failure also keeps a canceled close accessible");
            probe.Fail=false;probe.Accept=true;
            Check(tray.SetEnabled(true) && tray.Registered,"enabled icon is registered before minimizing");
            window.WindowState=WindowState.Minimized;
            tray.Restore();
            await Flush();
            Check(window.IsVisible && !tray.Hidden,"instant restore cancels stale hide callback");
            window.WindowState=WindowState.Maximized;
            await Flush();
            int before=probe.Probes;
            window.WindowState=WindowState.Minimized;
            await Flush();
            Check(!window.IsVisible && tray.Hidden && probe.Probes>before && tray.SavedState==WindowState.Maximized,
                "minimize verifies the icon and remembers maximized state");
            string token=Guid.NewGuid().ToString("N");
            using var primary=new InstanceActivation(TrayChannel(token));
            Check(primary.IsPrimary,"isolated first instance owns the test channel");
            await SignalFromSecondProcess(token);
            primary.Listen(window.Dispatcher,tray.Restore);
            await Until(()=>window.IsVisible && !tray.Hidden);
            Check(window.WindowState==WindowState.Maximized && IsZoomed(TrayWindow(window)),"second launch during initialization restores maximized window");
            window.WindowState=WindowState.Normal;
            bool closeRequested=false;
            void CancelClose(object? sender,CancelEventArgs args)
            {
                closeRequested=true;
                args.Cancel=true;
                tray.ContinueInTray();
            }
            window.Closing+=CancelClose;
            window.Close();
            window.Closing-=CancelClose;
            await Flush();
            Check(closeRequested && tray.Hidden && !window.IsVisible,"continue a task only hides after closing is canceled");
            await SignalFromSecondProcess(token);
            await Until(()=>window.IsVisible && !tray.Hidden);
            Check(window.WindowState==WindowState.Normal && !IsIconic(TrayWindow(window)),"repeat launch restores a hidden normal window");
            var legacy=TrayChannel(Guid.NewGuid().ToString("N"));
            using(var oldMutex=new Mutex(true,legacy))
            using(var newer=new InstanceActivation(legacy))
                Check(!newer.IsPrimary && !newer.Signalled,"legacy mutex without activation channel remains exclusive");
            tray.SetEnabled(false);
            tray.ContinueInTray();
            await Flush();
            Check(tray.Hidden && tray.Registered,"continue task can temporarily use the tray without changing preference");
            tray.Restore();
            Check(!tray.Registered && window.IsVisible,"temporary tray icon removed on restore");
            tray.SetEnabled(true);
            window.WindowState=WindowState.Minimized;
            await Flush();
            tray.SetEnabled(false);
            Check(!tray.Hidden && !tray.Registered && window.IsVisible,"disabling while hidden restores the window first");
            tray.SetEnabled(true);
            window.WindowState=WindowState.Minimized;
            await Flush();
            probe.Accept=false;
            int first=probe.Probes;
            tray.ShellRestarted();
            Check(tray.Hidden && !tray.Registered,"missing shell slot starts bounded recovery");
            await Until(()=>!tray.Hidden,7000);
            Check(probe.Probes-first==4 && window.IsVisible && window.WindowState==WindowState.Minimized && IsIconic(TrayWindow(window)),
                "after three retries window returns minimized without showing content");
            probe.Accept=true;
            tray.ShellRestarted();
            Check(tray.Registered && window.IsVisible,"recovered shell does not hide the fallback window");
            tray.Restore();
            tray.Alert("测试完成");
            Check(probe.Alerts==1,"completion alerts reuse the registered icon");
            tray.ContinueInTray();
        }
        finally { window.Close(); }
        await Flush();
        Check(!tray.Hidden && !tray.Registered && probe.Disposals==1,"closing cancels pending hide and disposes exactly once");
    }

    [StructLayout(LayoutKind.Sequential)] struct TrayIdentity
    {
        public uint Size;
        public nint Window;
        public uint Id;
        public Guid Guid;
    }
    [StructLayout(LayoutKind.Sequential)] struct TrayBounds { public int Left,Top,Right,Bottom; }
    [DllImport("shell32.dll",ExactSpelling=true)]
    static extern int Shell_NotifyIconGetRect(ref TrayIdentity icon,out TrayBounds bounds);
    [DllImport("shell32.dll",ExactSpelling=true)]
    static extern bool Shell_NotifyIconW(uint action,ref NotificationIcon.IconData data);
    [DllImport("user32.dll",ExactSpelling=true)]
    static extern nint SendMessageW(nint hwnd,int message,nint wp,nint lp);
    static bool ShellKnows(NotificationIcon icon, string? stage=null)
    {
        var key=new TrayIdentity { Size=(uint)Marshal.SizeOf<TrayIdentity>(),Window=icon.Handle,Id=NotificationIcon.Id };
        int hr=Shell_NotifyIconGetRect(ref key,out var bounds);
        if(stage!=null)Console.WriteLine($"Shell_NotifyIconGetRect {stage} HRESULT=0x{hr:X8} width={bounds.Right-bounds.Left} height={bounds.Bottom-bounds.Top}");
        return hr>=0;
    }
    static void TrayCallback(NotificationIcon icon,int code,int id=(int)NotificationIcon.Id)
    {
        SendMessageW(icon.Handle,NotificationIcon.Callback,icon.Version4?0:id,code|(icon.Version4?id<<16:0));
    }
    static async Task TrayShellChecks()
    {
        string root=Fresh();
        string separate=Path.Combine(root,"独立偏好");
        using(var fresh=new Shelf(separate,new ReviewSource(),true))
        {
            fresh.SetTray(true);fresh.SaveSettings();
        }
        using(var next=new Shelf(separate,new ReviewSource(),true))
            Check(next.Books.Tray&&!next.CloseToTray,"enabling minimize alone does not silently change X on restart");
        var service=new ReviewSource();
        using var desk=new Shelf(root,service,true);
        desk.Books.Tray=true;
        var window=Offscreen(new Session(desk,service,true),new(Area.Settings));
        bool closed=false;
        try
        {
            window.Show();await window.Ready;
            var tray=desk.TrayController;
            Check(tray.Registered && tray.Icon is NotificationIcon,"real demonstration window registers the icon on startup");
            var icon=(NotificationIcon)tray.Icon!;
            Console.WriteLine($"Shell v4={icon.Version4}");
            Check(ShellKnows(icon,"shown"),"Windows has an entry for this window and icon ID");
            await OpenRoute(window,Area.Management);
            foreach(int setting in new[]{1,0,2,1})
            {
                var picker=Children<ComboBox>(desk).Single(b=>b.IsVisible && b.Items.Contains("深色"));
                picker.SelectedIndex=setting;
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                bool dark=setting==0||setting==2&&AppIcons.SystemDark();
                Check(icon.IsDark==dark && window.Icon==AppIcons.WindowFrame(dark) &&
                    window.BrandMark.Source==window.Icon && tray.Icon==icon && ShellKnows(icon),
                    $"appearance {setting} keeps the same Explorer slot and updates both WPF icons");
                CheckNativeIcon(icon.Handle,dark);
            }
            await OpenRoute(window,Area.Settings);
            using(var glyph=NotificationIcon.LoadGlyph())
            using(var pixels=glyph.ToBitmap())
            {
                int pink=0,light=0;
                for(int y=0;y<pixels.Height;y++)
                for(int x=0;x<pixels.Width;x++)
                {
                    var c=pixels.GetPixel(x,y);
                    if(c.A>=160 && c.R>160 && c.G<120 && c.B<155)pink++;
                    if(c.A>=160 && c.R>170 && c.G>170 && c.B>170)light++;
                }
                Check(pixels.Width>=16 && pixels.Width==pixels.Height && pink>pixels.Width && light>0,
                    "tray uses visible NHShelf artwork, including the light book strokes");
            }
            var query=Children<TextBox>(window.Body).Single(b=>AutomationProperties.GetName(b)=="查找设置");
            query.Text="托盘";
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Click(Find(window.Body,"定位到 最小化到系统托盘"));
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            var toggle=Command(window.Body,"最小化到系统托盘 · 已开启");
            var link=Command(window.Body,"任务栏设置");
            Check(query.Text=="" && link.IsEnabled && desk.Books.Tray,"settings search reveals switch and shortcut without changing preference");
            toggle.BringIntoView();
            await Snapshot(window,"tray-settings");
            window.Width=850; window.Height=560;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            query.Text="托盘";
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Click(Find(window.Body,"定位到 最小化到系统托盘"));
            await Snapshot(window,"tray-small");
            var a=toggle.TranslatePoint(new Point(0,0),window);
            var b=link.TranslatePoint(new Point(0,0),window);
            Check(b.X>0 && b.X+link.ActualWidth<a.X && a.X+toggle.ActualWidth<=window.ActualWidth &&
                a.Y>=0 && a.Y+toggle.ActualHeight<=window.ActualHeight,"shortcut and toggle fit the compact window");
            Click(toggle); // both options off
            Check(!desk.Books.Tray && !tray.Registered && !ShellKnows(icon,"off"),"disabling removes the Windows entry immediately");
            Click(Find(window.Body,"最小化到托盘"));
            Check(desk.CloseToTray&&tray.Registered&&!desk.Books.Tray,"close-to-tray choice works independently of minimizing");
            Click(Find(window.SystemButtons,"最小化"));
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Check(!tray.Hidden&&window.IsVisible&&IsIconic(icon.Handle),"minimize still leaves a window when only X uses tray");
            desk.BringBack();
            Click(Find(window.SystemButtons,"关闭"));
            await Until(()=>tray.Hidden);
            Check(!window.IsVisible&&ShellKnows(icon,"close-button"),"real X cancels close and hides to tray");
            TrayCallback(icon,0x202);await Until(()=>window.IsVisible&&!tray.Hidden);
            Check(Find(window.Body,"最小化到托盘").IsVisible,"X leaves the original settings page alive");
            await Snapshot(window,"tray-close-action");
            Click(Find(window.Body,"直接退出"));
            Check(!desk.CloseToTray && !tray.Registered && !ShellKnows(icon),"choosing exit removes close-only icon");
            Click(Command(window.Body,"最小化到系统托盘 · 已关闭"));
            Check(desk.Books.Tray && tray.Registered && ShellKnows(icon,"on"),"re-enabling creates the Windows entry immediately");
            Click(Find(window.SystemButtons,"最小化"));
            await Until(()=>tray.Hidden);
            Check(!window.IsVisible && ShellKnows(icon,"hidden"),"Windows retains the icon after the actual WPF window is hidden");
            tray.SetAppearance(true);
            Check(icon.IsDark && tray.Hidden && !window.IsVisible && ShellKnows(icon),
                "a hidden window can refresh its registered icon without restoring");
            tray.SetAppearance(false);
            TrayCallback(icon,0x202,99);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Check(tray.Hidden,"unrelated icon ID cannot restore window");
            TrayCallback(icon,0x202);
            await Until(()=>window.IsVisible && !tray.Hidden);
            Check(window.WindowState==WindowState.Normal && !IsIconic(icon.Handle),"single-click callback restores the window");
            window.WindowState=WindowState.Minimized;
            await Until(()=>tray.Hidden);
            // Leave the application's cached registration flag unchanged,
            // just like a real shell restart. Never touch other shell entries.
            var lost=new NotificationIcon.IconData {
                Window=icon.Handle,Identifier=NotificationIcon.Id,
                Size=(uint)Marshal.SizeOf<NotificationIcon.IconData>(),Tooltip="",Caption="",Body=""
            };
            Check(Shell_NotifyIconW(2,ref lost) && !ShellKnows(icon,"simulated-loss"),
                "remove only the test entry while the controller still believes it is registered");
            Check(NotificationIcon.TaskbarCreated!=0,"Windows taskbar recreation message registered");
            SendMessageW(icon.Handle,NotificationIcon.TaskbarCreated,0,0);
            await Until(()=>ShellKnows(icon),3000);
            Check(tray.Hidden && tray.Registered && ShellKnows(icon,"reregistered"),"TaskbarCreated re-registers icon while hidden");
            SendMessageW(icon.Handle,NotificationIcon.TaskbarCreated,0,0);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Check(ShellKnows(icon),"repeated taskbar message preserves the icon");
            TrayCallback(icon,0x401);
            await Until(()=>window.IsVisible && !tray.Hidden);
            Check(window.WindowState==WindowState.Normal && !IsIconic(icon.Handle),"keyboard selection callback restores the window");
            foreach(int code in new[]{0x203,0x400,0x405})
            {
                Click(Find(window.SystemButtons,"最小化"));
                await Until(()=>tray.Hidden);
                TrayCallback(icon,code);
                await Until(()=>window.IsVisible && !tray.Hidden);
                Check(!IsIconic(icon.Handle) && ShellKnows(icon),$"repeat hide/restore callback 0x{code:X} leaves a usable native window");
            }
            tray.ContinueInTray();
            await Until(()=>tray.Hidden);
            icon.RunMenuCommand(1);
            Check(window.IsVisible && !tray.Hidden && !IsIconic(icon.Handle),"Open command restores after continuing tasks in tray");
            tray.ContinueInTray();
            await Until(()=>tray.Hidden);
            tray.Restore();
            Click(Find(window.Body,"最小化到托盘"));
            window.Close();await Until(()=>tray.Hidden);
            icon.RunMenuCommand(2);closed=true;
            Check(!tray.Registered && !ShellKnows(icon,"closed"),"exit from hidden state removes the icon");
            using var reloaded=new Shelf(root,new ReviewSource(),true);
            Check(reloaded.Books.Tray&&reloaded.CloseToTray,"both tray preferences persist on reopening temporary library");
            var reopened=Offscreen(new Session(reloaded,new ReviewSource(),true),new(Area.Settings));
            try
            {
                reopened.Show();await reopened.Ready;
                string book=Path.Combine(root,"收起后打开, 测试.cbz");
                using(var zip=System.IO.Compression.ZipFile.Open(book,System.IO.Compression.ZipArchiveMode.Create))
                using(var page=zip.CreateEntry("1.png").Open())page.Write(ReviewArt.Draw(820004,1,true));
                string channel=Guid.NewGuid().ToString("N");
                using var owner=new InstanceActivation(TrayChannel(channel));
                Task? loading=null;
                owner.Listen(reopened.Dispatcher,reloaded.BringBack,paths=>{reloaded.BringBack();loading=reopened.OpenLocalFiles(paths);});
                Click(Find(reopened.SystemButtons,"关闭"));
                await Until(()=>reloaded.TrayController.Hidden);
                await SendBook(channel,book);
                await Until(()=>loading!=null);await loading!;
                await Until(()=>reopened.Reader is {Displayed:true});
                Check(reopened.IsVisible&&!reloaded.TrayController.Hidden&&reopened.CurrentRoute is {Area:Area.Reader,LocalCopy:true}&&
                    reloaded.Find(reopened.CurrentRoute.Id)?.File==book,"opening a file from a second process wakes the real hidden tray window directly into local reading");
                await OpenRoute(reopened,Area.Settings);
                Click(Find(reopened.Body,"直接退出"));
                bool exited=false;
                reopened.Closed+=(_,_)=>exited=true;
                Click(Find(reopened.SystemButtons,"关闭"));
                Check(exited&&!reloaded.TrayController.Registered,"explicit X exit closes even with minimize-to-tray enabled");
            }
            finally{if(reopened.IsVisible)reloaded.ExitProgram();}
        }
        finally
        {
            if(!closed)desk.ExitProgram();
            desk.Dispose();
            if(Directory.Exists(root))Directory.Delete(root,true);
        }
    }
}
