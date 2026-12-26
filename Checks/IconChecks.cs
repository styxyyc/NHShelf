using System.IO;
using System.Runtime.InteropServices;
using NativeShelf.UI;

namespace NativeChecks;

internal static partial class Program
{
    static void CheckNativeIcon(nint hwnd, bool dark)
    {
        foreach(int index in new[]{0,1}) // WM_GETICON, small + large
        {
            var handle=SendMessageW(hwnd,0x007F,index,0);
            Check(handle!=0,"window has a native icon handle");
            using var icon=System.Drawing.Icon.FromHandle(handle);
            using var bitmap=icon.ToBitmap();
            var corner=bitmap.GetPixel(bitmap.Width/2,bitmap.Height/8);
            Check(corner.A>200 && (dark ? corner.R<100 : corner.R>200),
                $"native icon {index} matches the selected appearance");
        }
    }

    static void CheckAppIcons()
    {
        foreach (bool dark in new[]{false,true})
        {
            var frame=AppIcons.WindowFrame(dark);
            int[] widths=[16,20,24,28,32,36,40,48,60,64,72,80,96,128,192,256];
            Check(frame.IsFrozen && frame.PixelWidth==256 && frame.Decoder!.Frames.Select(f=>f.PixelWidth).Order().SequenceEqual(widths),
                "window artwork preserves all 16 high-DPI frames");
            using var glyph=NotificationIcon.LoadGlyph(dark);
            using var bitmap=glyph.ToBitmap();
            var bg=bitmap.GetPixel(bitmap.Width/2,bitmap.Height/8);
            var book=bitmap.GetPixel(bitmap.Width/4,bitmap.Height/2);
            Check(bg.A>200 && book.A>200 && (dark ? bg.R<100 && book.G<160 : bg.R>200 && book.G>180),
                "tray background and book colors match the appearance");
        }
        string root=Fresh();
        try
        {
            string target=Path.Combine(root,"NHShelf.exe"), link=Path.Combine(root,"NHShelf.exe.lnk");
            string folder=Directory.CreateDirectory(Path.Combine(root,"icons")).FullName;
            string light=Path.Combine(folder,"NHShelf.ico"),darkPath=Path.Combine(folder,"NHShelf-Dark.ico");
            File.WriteAllBytes(target,[]);
            foreach(string file in new[]{light,darkPath})
            {
                using var source=AppIcons.Open(file==darkPath);
                using var destination=File.Create(file);
                source.CopyTo(destination);
            }
            Check(!ShortcutIcons.Update(link,target,true)&&!File.Exists(link),"no desktop shortcut is created automatically");
            dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell",true)!)!;
            try
            {
                dynamic shortcut=shell.CreateShortcut(link);
                shortcut.TargetPath=target;
                shortcut.WorkingDirectory=root;
                shortcut.Arguments="--sync";
                shortcut.Save();
                Marshal.ReleaseComObject(shortcut);
                Check(!ShortcutIcons.Update(link,Path.Combine(root,"different.exe"),false),"other shortcuts are left alone");
                foreach (var night in new[]{false,true,false})
                {
                    Check(ShortcutIcons.Update(link,target,night)&&!ShortcutIcons.Update(link,target,night),
                        "shortcut appearance change is idempotent");
                    dynamic saved=shell.CreateShortcut(link);
                    string file=saved.IconLocation;
                    string path=saved.TargetPath, args=saved.Arguments;
                    Check(file.StartsWith(night?darkPath:light,StringComparison.OrdinalIgnoreCase) &&
                        path.Equals(target,StringComparison.OrdinalIgnoreCase) && args=="--sync",
                        "only the shortcut icon changes, retaining its target and arguments");
                    Marshal.ReleaseComObject(saved);
                }
                dynamic custom=shell.CreateShortcut(link);
                custom.IconLocation=target+",7";
                custom.Save();
                Marshal.ReleaseComObject(custom);
                Check(!ShortcutIcons.Update(link,target,true),"respect a custom shortcut icon");
            }
            finally { Marshal.ReleaseComObject(shell); }
        }
        finally { Directory.Delete(root,true); }
    }
}
