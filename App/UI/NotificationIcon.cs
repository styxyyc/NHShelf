using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using Icon = System.Drawing.Icon;

namespace NativeShelf.UI;

// One shell identity per top-level window. The shell returns success from
// NIM_ADD / NIM_MODIFY even when the user keeps an icon in the overflow.
internal interface INotificationIcon : IDisposable
{
    bool Ensure();
    bool Notify(string message);
    void Remove();
}

internal sealed class NotificationIcon : INotificationIcon
{
    internal const uint Id = 1;
    internal const int Callback = 0x8000 + 0x543;
    internal static readonly int TaskbarCreated = RegisterWindowMessageW("TaskbarCreated");
    const uint Add = 0, Modify = 1, Delete = 2, SetFocus = 3, SetVersion = 4;
    const uint Message = 1, Image = 2, Tip = 4, Info = 16, ShowTip = 128;
    const int LeftUp = 0x202, DoubleClick = 0x203, RightUp = 0x205, Context = 0x7B;
    const int Select = 0x400, KeySelect = 0x401, BalloonClick = 0x405;
    readonly HwndSource source;
    readonly Action restore, exit, taskbarCreated;
    readonly string title;
    Icon glyph;
    internal bool IsDark { get; private set; }
    bool added, v4, disposed, menuOpen;
    internal nint Handle {get;}
    internal bool Version4 => v4;
    internal NotificationIcon(nint handle, string name, Action open, Action quit, Action restart, bool dark)
    {
        Handle = handle;
        source = HwndSource.FromHwnd(handle) ?? throw new InvalidOperationException("窗口尚未准备好。");
        title = name;
        restore = open;
        exit = quit;
        taskbarCreated = restart;
        glyph = LoadGlyph(dark);
        IsDark = dark;
        source.AddHook(Receive);
    }
    // ExtractAssociatedIcon can give the generic host icon in a single-file
    // build. Keep our own multi-size icon alive for the shell's full lifetime.
    internal static Icon LoadGlyph(bool dark=false)
    {
        using var stream = AppIcons.Open(dark);
        using var icon = new Icon(stream, System.Windows.Forms.SystemInformation.SmallIconSize);
        return (Icon)icon.Clone();
    }
    // The controller calls Ensure immediately afterwards, updating the same
    // Explorer slot with NIM_MODIFY even when the window is hidden.
    internal void SetAppearance(bool dark)
    {
        if (disposed || (dark==IsDark && glyph.Size==System.Windows.Forms.SystemInformation.SmallIconSize)) return;
        var replacement = LoadGlyph(dark);
        var previous = glyph;
        glyph = replacement;
        IsDark = dark;
        previous.Dispose();
    }
    IconData Data() => new()
    {
        Size = (uint)Marshal.SizeOf<IconData>(), Window = Handle, Identifier = Id,
        Tooltip = title, Caption = "", Body = ""
    };
    public bool Ensure()
    {
        if (disposed || source.IsDisposed) return false;
        var item = Data();
        item.Flags = Message | Image | Tip | ShowTip;
        item.Callback = Callback;
        item.Icon = glyph.Handle;
        if (added && Shell_NotifyIconW(Modify, ref item)) return true;
        // Explorer may have restarted, or an earlier response may have been
        // lost. Probe an existing entry on an unsuccessful add, never duplicate.
        added = Shell_NotifyIconW(Add, ref item) || Shell_NotifyIconW(Modify, ref item);
        if (!added) return false;
        item.Version = 4;
        v4 = Shell_NotifyIconW(SetVersion, ref item);
        return true;
    }
    public bool Notify(string message)
    {
        if (!added || disposed) return false;
        var item = Data();
        item.Flags = Info;
        item.Caption = title;
        item.Body = message.Length <= 254 ? message : message[..253] + "…";
        item.InfoFlags = 0x81; // NIIF_INFO | NIIF_RESPECT_QUIET_TIME
        return Shell_NotifyIconW(Modify, ref item);
    }
    public void Remove()
    {
        if (!added) return;
        added = false;
        var item = Data();
        Shell_NotifyIconW(Delete, ref item);
    }
    void Later(Action action) => source.Dispatcher.InvokeAsync(() =>
    {
        if (!disposed) action();
    });
    nint Receive(nint hwnd, int message, nint wp, nint lp, ref bool handled)
    {
        if (disposed) return 0;
        if (message == TaskbarCreated && TaskbarCreated != 0)
        {
            // The shell also broadcasts this on some DPI changes. Recheck
            // the existing slot before adding it back.
            Later(taskbarCreated);
            return 0;
        }
        if (message != Callback || !added) return 0;
        int code = (int)lp & 0xFFFF;
        uint id = v4 ? (uint)((long)lp >> 16) & 0xFFFF : (uint)wp;
        if (id != Id) return 0;
        handled = true;
        if (code is Select or KeySelect or BalloonClick or LeftUp or DoubleClick)
            Later(restore);
        else if (code == (v4 ? Context : RightUp))
            Later(() => ShowMenu(wp));
        return 0;
    }
    // Win32 menu keeps native keyboard navigation and uses physical screen
    // coordinates, including a secondary display to the left of the primary.
    void ShowMenu(nint point)
    {
        if (menuOpen || !added) return;
        var menu = CreatePopupMenu();
        if (menu == 0) { restore(); return; }
        menuOpen = true;
        uint choice = 0;
        try
        {
            if (!AppendMenuW(menu, 0, 1, "打开 NHShelf") ||
                !AppendMenuW(menu, 0x800, 0, "") ||
                !AppendMenuW(menu, 0, 2, "退出并保存"))
            { Later(restore); return; }
            var anchor = new NativePoint { X = (short)point, Y = (short)((long)point >> 16) };
            if (!v4 || (anchor.X == -1 && anchor.Y == -1)) GetCursorPos(out anchor);
            SetForegroundWindow(Handle);
            choice = TrackPopupMenuEx(menu, 0x100 | 0x2, anchor.X, anchor.Y, Handle, 0);
            PostMessageW(Handle, 0, 0, 0);
        }
        finally { DestroyMenu(menu); menuOpen = false; }
        RunMenuCommand(choice);
    }
    internal void RunMenuCommand(uint choice)
    {
        if (disposed || !added) return;
        if (choice == 1) restore();
        else if (choice == 2) exit();
        else if (choice == 0)
        {
            var item = Data();
            Shell_NotifyIconW(SetFocus, ref item);
        }
    }
    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        Remove();
        if (!source.IsDisposed) source.RemoveHook(Receive);
        glyph.Dispose();
    }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    internal struct IconData
    {
        public uint Size;
        public nint Window;
        public uint Identifier, Flags, Callback;
        public nint Icon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst=128)] public string Tooltip;
        public uint State, StateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst=256)] public string Body;
        public uint Version;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst=64)] public string Caption;
        public uint InfoFlags;
        public Guid Guid;
        public nint BalloonIcon;
    }
    [StructLayout(LayoutKind.Sequential)] struct NativePoint { public int X,Y; }
    [DllImport("shell32.dll", ExactSpelling=true)] static extern bool Shell_NotifyIconW(uint message, ref IconData item);
    [DllImport("user32.dll", ExactSpelling=true, CharSet=CharSet.Unicode)] static extern int RegisterWindowMessageW(string name);
    [DllImport("user32.dll")] static extern nint CreatePopupMenu();
    [DllImport("user32.dll", ExactSpelling=true, CharSet=CharSet.Unicode)] static extern bool AppendMenuW(nint menu,uint flags,nuint id,string text);
    [DllImport("user32.dll")] static extern bool DestroyMenu(nint menu);
    [DllImport("user32.dll")] static extern uint TrackPopupMenuEx(nint menu, uint flags, int x, int y, nint owner, nint opt);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(nint window);
    [DllImport("user32.dll", ExactSpelling=true)] static extern bool PostMessageW(nint window,int message,nint wp,nint lp);
    [DllImport("user32.dll")] static extern bool GetCursorPos(out NativePoint point);
}
