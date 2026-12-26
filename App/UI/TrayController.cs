using System.ComponentModel;
using System.Windows.Interop;
using System.Windows.Threading;

namespace NativeShelf.UI;

// The taskbar is the fallback. Only hide an actual window after a successful
// Explorer acknowledgement. A failed registration never suppresses its button.
internal sealed class TrayController : IDisposable
{
    readonly Window window;
    readonly string title;
    readonly Action<string> note;
    readonly Action exit;
    readonly DispatcherTimer timer;
    INotificationIcon? icon;
    bool enabled, closeToTray, disposed, restoring, fallback, dark;
    int retries, generation;
    WindowState previous;
    DateTime alertUntil;
    internal bool Hidden {get; private set;}
    internal bool Registered {get; private set;}
    internal WindowState SavedState => window.WindowState==WindowState.Minimized ? previous : window.WindowState;
    internal INotificationIcon? Icon => icon;
    bool Wanted => enabled || closeToTray || Hidden || AlertActive;
    bool AlertActive => DateTime.UtcNow < alertUntil;
    const string Failure = "系统托盘暂时不可用，窗口已保留在任务栏。";
    internal TrayController(Window host, bool setting, string caption, Action<string> notice, Action quit,
        INotificationIcon? adapter=null, bool closeSetting=false, bool dark=false)
    {
        this.dark=dark;
        window=host; enabled=setting; closeToTray=closeSetting; title=caption; note=notice; exit=quit; icon=adapter;
        previous=host.WindowState==WindowState.Maximized ? WindowState.Maximized : WindowState.Normal;
        timer=new(DispatcherPriority.Background,host.Dispatcher);
        timer.Tick+=Tick;
        host.SourceInitialized+=Ready;
        host.StateChanged+=StateChanged;
        host.Closed+=Closed;
        if (new WindowInteropHelper(host).Handle!=0) Ready(null,EventArgs.Empty);
    }
    void Ready(object? sender,EventArgs e)
    {
        if (window.WindowState==WindowState.Maximized) previous=WindowState.Maximized;
        if (enabled || closeToTray) Reconcile();
    }
    void Closed(object? sender,EventArgs e) => Dispose();
    void StateChanged(object? sender,EventArgs e)
    {
        if (disposed || restoring) return;
        if (window.WindowState!=WindowState.Minimized)
        {
            previous=window.WindowState;
            if (fallback) { fallback=false; note(Failure); }
            return;
        }
        if (!enabled || Hidden) return;
        // Do not call Hide inside WM_SIZE or the Closing event. Both can
        // re-enter WPF's visibility state machine.
        int request=++generation;
        window.Dispatcher.InvokeAsync(() =>
        {
            if (request==generation && enabled && window.WindowState==WindowState.Minimized)
                HideNow();
        });
    }
    internal void ContinueInTray()
    {
        int request=++generation;
        window.Dispatcher.InvokeAsync(() =>
        {
            if (request==generation && !disposed) HideNow();
        });
    }
    bool Ensure()
    {
        if (disposed) return false;
        try
        {
            if (icon==null)
            {
                nint handle=new WindowInteropHelper(window).Handle;
                if (handle==0) return false;
                icon=new NotificationIcon(handle,title,Restore,exit,ShellRestarted,dark);
            }
            if (icon is NotificationIcon live) live.SetAppearance(dark);
            Registered=icon.Ensure();
        }
        catch(Exception e) when (e is Win32Exception or InvalidOperationException or ArgumentException or IOException
            or System.Runtime.InteropServices.ExternalException or NotSupportedException)
        { Registered=false; }
        if (Registered) retries=0;
        return Registered;
    }
    void HideNow()
    {
        if (disposed || !window.IsVisible || Hidden) return;
        if (!Ensure())
        {
            if (window.WindowState==WindowState.Minimized) fallback=true;
            else note(Failure);
            Schedule();
            return;
        }
        Hidden=true;
        try { window.Hide(); }
        finally { Hidden=!window.IsVisible; Schedule(); }
    }
    internal void SetAppearance(bool value)
    {
        if (disposed || dark==value) return;
        dark=value;
        if (Wanted && icon!=null) Reconcile();
    }
    internal bool SetClose(bool value)
    {
        if(disposed)return false;
        closeToTray=value;
        Reconcile();
        return !value || Registered;
    }
    internal bool SetEnabled(bool value)
    {
        if (disposed) return false;
        enabled=value;
        if (!enabled && Hidden) Restore();
        Reconcile();
        return !value || Registered;
    }
    internal void Restore()
    {
        if (disposed || restoring) return;
        generation++;
        restoring=true;
        try
        {
            // Show the HWND before changing its state. While hidden WPF can
            // store "Normal" without restoring the native minimized window,
            // preventing a second minimize from raising StateChanged.
            var target=SavedState;
            if (!window.IsVisible)
            {
                if (!window.ShowActivated && window.WindowState==WindowState.Maximized)
                    window.WindowState=WindowState.Normal;
                window.Show();
            }
            window.WindowState=target;
            previous=target;
            Hidden=false;
            if (window.ShowActivated) window.Activate();
            if (fallback) { fallback=false; note(Failure); }
        }
        finally { restoring=false; }
        if (!Wanted) Remove();
        else Schedule();
    }
    internal void Alert(string message)
    {
        if (disposed) return;
        if (Ensure() && icon!.Notify(message)) alertUntil=DateTime.UtcNow.AddSeconds(15);
        else if (window.IsVisible) note(message);
        Schedule();
    }
    void Tick(object? sender,EventArgs e) => Reconcile();
    internal void ShellRestarted()
    {
        retries=0;
        Reconcile();
    }
    void Reconcile()
    {
        if (disposed) return;
        if (!Wanted) { Remove(); return; }
        if (!Ensure() && Hidden && retries>=3)
        {
            // Keep the user's content private when Explorer is restarting.
            // Return as a minimized taskbar button, never as an open reader.
            generation++; Hidden=false; restoring=true; fallback=true;
            try
            {
                window.WindowState=WindowState.Minimized;
                window.Show();
            }
            finally { restoring=false; }
        }
        Schedule();
    }
    void Remove()
    {
        timer.Stop();
        icon?.Remove();
        Registered=false;
        retries=0;
    }
    void Schedule()
    {
        timer.Stop();
        if (disposed) return;
        if (!Wanted) { Remove(); return; }
        // No timer while the window is open with a registered icon.
        // Use a slow health check only when the window is actually hidden.
        double delay;
        if (!Registered && retries<3) delay=.5*(1<<retries++);
        else if (AlertActive) delay=Math.Max(.25,(alertUntil-DateTime.UtcNow).TotalSeconds);
        else if (Hidden || !Registered) delay=30;
        else return;
        timer.Interval=TimeSpan.FromSeconds(delay);
        timer.Start();
    }
    public void Dispose()
    {
        if (disposed) return;
        disposed=true;generation++;
        timer.Stop();
        timer.Tick-=Tick;
        window.SourceInitialized-=Ready;
        window.StateChanged-=StateChanged;
        window.Closed-=Closed;
        icon?.Dispose();
        icon=null; Registered=false; Hidden=false;
    }
}
