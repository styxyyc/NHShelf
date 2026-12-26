using System.Runtime.InteropServices;

namespace NativeShelf.UI;

// A file's absolute shell item selects exactly that file, including names with
// spaces, commas or non-ASCII characters. Directory actions still enter it.
internal static class FileLocation
{
    [DllImport("shell32.dll", CharSet=CharSet.Unicode, ExactSpelling=true)]
    static extern int SHParseDisplayName(string name, nint context, out nint item, uint mask, nint attributes);
    [DllImport("shell32.dll", ExactSpelling=true)]
    static extern int SHOpenFolderAndSelectItems(nint item, uint count, nint children, uint flags);

    internal static void Select(string path, Func<nint,uint,nint,uint,int>? invoke=null)
    {
        // Called on the WPF STA. Ownership of the PIDL stays with this caller.
        nint item=0;
        try
        {
            Marshal.ThrowExceptionForHR(SHParseDisplayName(path,0,out item,0,0));
            if(item==0)throw new IOException("无法确定文件位置。");
            Marshal.ThrowExceptionForHR((invoke??SHOpenFolderAndSelectItems)(item,0,0,0));
        }
        finally { if(item!=0)Marshal.FreeCoTaskMem(item); }
    }
    internal static ProcessStartInfo Explorer(string path, bool select)
    {
        var launch=new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe"))
            {UseShellExecute=false};
        if(select)launch.Arguments="/select,\""+path+"\"";
        else launch.ArgumentList.Add(path);
        return launch;
    }
    internal static void Show(string path, Action<string> notify, bool requireFile=false)
    {
        try
        {
            if(string.IsNullOrWhiteSpace(path))throw new UserError("找不到文件位置。");
            string full=Path.GetFullPath(path);
            bool file=File.Exists(full);
            if(file)
            {
                try { Select(full); return; }
                catch(Exception ex) when(ex is COMException or ArgumentException or IOException or UnauthorizedAccessException or ExternalException)
                {
                    if(!File.Exists(full))throw new UserError("文件已移走，请刷新本地书架。");
                }
            }
            else if(requireFile || !Directory.Exists(full))throw new UserError("位置不存在或文件已移走，请刷新本地书架。");
            using var explorer=Process.Start(Explorer(full,file));
        }
        catch(Exception ex){notify(UserError.Explain(ex));}
    }
}
