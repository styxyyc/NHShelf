using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace NativeShelf.UI;

// Only the explicit CBZ action may register an unassigned extension.
// Never overwrite Windows UserChoice or the default ZIP application.
internal static class OpenWith
{
    const string Prog="NHShelf.OpenBook.1";
    const string Root=@"Software\Classes\";
    internal static readonly string[] Lists=[@".cbz\OpenWithProgids",@".zip\OpenWithProgids"];
    internal static (string Key,string Name,string Value)[] Values(string executable)
    {
        if(!Path.IsPathFullyQualified(executable)||!Path.GetExtension(executable).Equals(".exe",StringComparison.OrdinalIgnoreCase)
            ||executable.Contains('"'))throw new UserError("请从正式版的 NHShelf.exe 启动后添加。");
        string path=Path.GetFullPath(executable);
        return [
            (Prog,"","NHShelf 漫画"),
            (Prog+@"\Application","ApplicationName","NHShelf"),
            (Prog+@"\DefaultIcon","","\""+path+"\",0"),
            (Prog+@"\shell\open","MultiSelectModel","Document"),
            (Prog+@"\shell\open\command","","\""+path+"\" \"%1\""),
            (Lists[0],Prog,""),(Lists[1],Prog,"")
        ];
    }
    static string? Read(string key,string name)
    {
        using var entry=Registry.CurrentUser.OpenSubKey(Root+key);
        return entry?.GetValue(name,null,RegistryValueOptions.DoNotExpandEnvironmentNames) as string;
    }
    internal static bool Listed(string executable)
    {
        try{return Values(executable).All(v=>string.Equals(Read(v.Key,v.Name),v.Value,StringComparison.OrdinalIgnoreCase));}
        catch(Exception ex)when(ex is UnauthorizedAccessException or IOException or System.Security.SecurityException or UserError)
        {return false;}
    }
    // The same plan runs against a temporary in-memory registry in the tests.
    internal static void Apply(string executable,bool add,Func<string,string,string?> read,Action<string,string,string?> write,bool cbzOnly=false,bool unassigned=false)
    {
        var plan=Values(executable);
        if(cbzOnly)
        {
            plan=plan.Where(v=>v.Key!=Lists[1]).ToArray();
            // Explorer stores a manually selected EXE as Applications\NHShelf.exe.
            // Refresh that path as well when the portable folder changes.
            if(Path.GetFileName(executable).Equals("NHShelf.exe",StringComparison.OrdinalIgnoreCase))
                plan=[..plan,(@"Applications\NHShelf.exe\shell\open\command","",plan.Single(v=>v.Key==Prog+@"\shell\open\command").Value)];
            if(add&&unassigned&&string.IsNullOrEmpty(read(".cbz","")))plan=[..plan,(".cbz","",Prog)];
        }
        // Keep the class command valid for users who separately selected
        // NHShelf as their default app in Windows. Remove only our list entries.
        if(!add)plan=plan.Where(v=>Lists.Contains(v.Key)).ToArray();
        var rollback=new Stack<(string key,string name,string? value)>();
        try
        {
            foreach(var v in plan)
            {
                string? prior=read(v.Key,v.Name);
                string? value=add?v.Value:null;
                if(value==prior)continue;
                write(v.Key,v.Name,value);
                rollback.Push((v.Key,v.Name,prior));
            }
        }
        catch
        {
            while(rollback.TryPop(out var p))
                try{write(p.key,p.name,p.value);}catch(Exception ex)when(ex is IOException or UnauthorizedAccessException or System.Security.SecurityException){}
            throw;
        }
    }
    [DllImport("shell32.dll",ExactSpelling=true)]
    static extern void SHChangeNotify(int change,uint flags,nint item1,nint item2);
    internal static bool AssociateCbz(string executable)
    {
        using var choice=Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\FileExts\.cbz\UserChoice");
        using var extension=Registry.ClassesRoot.OpenSubKey(".cbz");
        var handler=choice?.GetValue("ProgId") as string??extension?.GetValue("") as string;
        Set(executable,true,true,string.IsNullOrEmpty(handler));
        return string.IsNullOrEmpty(handler)||string.Equals(handler,Prog,StringComparison.OrdinalIgnoreCase)||
            string.Equals(handler,@"Applications\NHShelf.exe",StringComparison.OrdinalIgnoreCase);
    }
    internal static void Set(string executable,bool add,bool cbzOnly=false,bool unassigned=false)
    {
        if(!File.Exists(executable)||Path.GetFileName(executable).Equals("dotnet.exe",StringComparison.OrdinalIgnoreCase))
            throw new UserError("请从正式版的 NHShelf.exe 启动后添加。");
        Apply(executable,add,Read,(key,name,value)=>
        {
            if(value==null)
            {
                using var entry=Registry.CurrentUser.OpenSubKey(Root+key,true);
                entry?.DeleteValue(name,false);
            }
            else
            {
                using var entry=Registry.CurrentUser.CreateSubKey(Root+key,true);
                entry.SetValue(name,value,RegistryValueKind.String);
            }
        },cbzOnly,unassigned);
        SHChangeNotify(0x08000000,0,0,0);
    }
}
