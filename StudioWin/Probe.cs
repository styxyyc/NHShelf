using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;


namespace Shelf;
public sealed partial class Main
{
    internal static readonly bool ProbeMode=Array.Exists(Environment.GetCommandLineArgs(),a=>a is "--hover-check" or "--explore-check" or "--editions-check" or "--download-check" or "--merge-check" or "--profile-check" or "--device-check");
    readonly string output=Path.Combine(AppContext.BaseDirectory,"test");
    static double Elapsed=>(DateTime.Now-Process.GetCurrentProcess().StartTime).TotalMilliseconds;
    void Log(string stage)=>File.AppendAllText(Path.Combine(output,"log.txt"),
        $"{stage} {Elapsed:F0}ms {Root.ActualWidth}x{Root.ActualHeight} @{Root.XamlRoot.RasterizationScale} y={Scroll.VerticalOffset:F1} visible={viewport.Range()} realized={realized.Count} images={Book.Requests} opened={Book.Opened} hits={Book.Hits} rust={Core.Calls} WS={Environment.WorkingSet}\n");
    [DllImport("user32")] static extern nint GetDC(nint hwnd);
    [DllImport("user32")] static extern int ReleaseDC(nint hwnd,nint dc);
    [DllImport("user32")] static extern bool PrintWindow(nint hwnd,nint dc,int flag);
    [DllImport("gdi32")] static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32")] static extern nint CreateCompatibleBitmap(nint dc,int w,int h);
    [DllImport("gdi32")] static extern nint SelectObject(nint dc,nint obj);
    [DllImport("gdi32")] static extern bool DeleteObject(nint obj);
    [DllImport("gdi32")] static extern bool DeleteDC(nint dc);
    [DllImport("gdi32")] static extern int GetDIBits(nint dc,nint bmp,int start,int count,[Out] byte[] pixels,int[] info,int mode);
    async Task Shot(string name, int delay=600)
    {
        await Task.Delay(name=="00-first"?0:delay);
        var hwnd=WinRT.Interop.WindowNative.GetWindowHandle(this);
        int w=AppWindow.Size.Width,h=AppWindow.Size.Height;
        var pixels=Capture(hwnd,w,h);
        using var file=File.Create(Path.Combine(output,name+".png"));
        using var stream=file.AsRandomAccessStream();
        var encoder=await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId,stream);
        encoder.SetPixelData(BitmapPixelFormat.Bgra8,BitmapAlphaMode.Ignore,(uint)w,(uint)h,96,96,pixels);
        await encoder.FlushAsync();
    }
    static byte[] Capture(nint hwnd,int w,int h)
    {
        var dc=GetDC(hwnd);
        var buffer=CreateCompatibleDC(dc);
        var bitmap=CreateCompatibleBitmap(dc,w,h);
        var previous=SelectObject(buffer,bitmap);
        PrintWindow(hwnd,buffer,2);
        SelectObject(buffer,previous);
        var pixels=new byte[w*h*4];
        GetDIBits(buffer,bitmap,0,h,pixels,[40,w,-h,0x200001,0,0,0,0,0,0],0);
        DeleteObject(bitmap);
        DeleteDC(buffer);
        ReleaseDC(hwnd,dc);
        return pixels;
    }
}
