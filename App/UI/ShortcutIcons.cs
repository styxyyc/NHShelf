using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;

namespace NativeShelf.UI;

// Never create or retarget shortcuts. The portable package supplies two
// different paths so Explorer need not invalidate the entire icon cache.
internal static class ShortcutIcons
{
    internal static void Refresh(bool dark)
    {
        string? executable = Environment.ProcessPath;
        if (executable == null || !Same(Path.GetFileName(executable), "NHShelf.exe")) return;
        foreach (var folder in new[]{Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolder.Programs})
        {
            string directory = Environment.GetFolderPath(folder);
            if (string.IsNullOrEmpty(directory) || directory.StartsWith(@"\\", StringComparison.Ordinal)) continue;
            foreach (string file in new[]{"NHShelf.lnk","NHShelf.exe.lnk"})
                Update(Path.Combine(directory, file), executable, dark);
        }
    }

    static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    internal static bool Update(string link, string executable, bool dark)
    {
        if (!File.Exists(link) || !Path.IsPathFullyQualified(executable)) return false;
        string icons = Path.Combine(Path.GetDirectoryName(executable)!, "icons");
        string lightPath = Path.Combine(icons, "NHShelf.ico");
        string darkPath = Path.Combine(icons, "NHShelf-Dark.ico");
        string desired = dark ? darkPath : lightPath;
        if (!File.Exists(desired)) return false;
        object? instance = null;
        try
        {
            if ((File.GetAttributes(link) & (FileAttributes.ReparsePoint | FileAttributes.ReadOnly)) != 0) return false;
            instance = new ShellLink();
            var file = (IPersistFile)instance;
            file.Load(link, 0);
            var shortcut = (IShellLinkW)instance;
            var path = new StringBuilder(32768);
            shortcut.GetPath(path, path.Capacity, 0, 4); // SLGP_RAWPATH, no resolving or searching
            if (!Same(path.ToString(), executable)) return false;
            path.Clear();
            shortcut.GetIconLocation(path, path.Capacity, out int index);
            string current = path.ToString();
            if (index != 0 || Same(current, desired)) return false;
            if (current.Length != 0 && !Same(current, executable) &&
                !Same(current, lightPath) && !Same(current, darkPath)) return false;
            shortcut.SetIconLocation(desired, 0);
            file.Save(link, true);
            SHChangeNotify(0x00002000, 0x0005, link, 0); // SHCNE_UPDATEITEM, SHCNF_PATHW
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException
            or ExternalException or InvalidCastException or ArgumentException)
        { return false; } // A missing or locked shortcut must never block access to the reader.
        finally { if (instance != null) Marshal.ReleaseComObject(instance); }
    }

    [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
    sealed class ShellLink { }

    [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder path, int count, nint data, uint flags);
        void GetIDList(out nint id);
        void SetIDList(nint id);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder text, int count);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string text);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder path, int count);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string path);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder text, int count);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string text);
        void GetHotkey(out ushort key);
        void SetHotkey(ushort key);
        void GetShowCmd(out int command);
        void SetShowCmd(int command);
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder path, int count, out int index);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string path, int index);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    static extern void SHChangeNotify(int change, uint flags, string item, nint other);
}
