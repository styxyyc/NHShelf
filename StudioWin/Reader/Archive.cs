using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;
using System.Runtime.InteropServices.WindowsRuntime;

namespace Shelf.Reading;

internal interface IPageSource : IDisposable
{
    string Title { get; }
    int Count { get; }
    Task<byte[]> ReadAsync(int page,CancellationToken token=default);
    Task<byte[]> PreviewAsync(int page,CancellationToken token);
}

internal sealed class Archive : IPageSource
{
    const string Core = "nhshelf_core.dll";
    [DllImport(Core)] static extern int nh_open([MarshalAs(UnmanagedType.LPUTF8Str)] string path, out nint book);
    [DllImport(Core)] static extern nuint nh_count(nint book);
    [DllImport(Core)] static extern nint nh_get(nint book, nuint index, [MarshalAs(UnmanagedType.I1)] bool nameOnly, out nuint size);
    [DllImport(Core)] static extern void nh_close(nint book);
    [DllImport(Core)] internal static extern int nh_progress(int current, int high, int from, int page, int total);
    sealed class BookHandle : SafeHandle
    {
        public override bool IsInvalid=>handle==0;
        public BookHandle(nint value):base(0,true)=>SetHandle(value);
        protected override bool ReleaseHandle(){nh_close(handle);return true;}
    }
    readonly BookHandle book;
    readonly object gate = new();
    public string Title { get; }
    public int Count { get; }
    internal readonly string Key;
    internal int Reads;
    internal static string FileKey(string path){
        var f=new FileInfo(path);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{f.FullName}|{f.Length}|{f.LastWriteTimeUtc.Ticks}")));
    }
    public Archive(string path)
    {
        Title = Path.GetFileNameWithoutExtension(path);
        Key=FileKey(path);
        if (nh_open(path, out var raw) != 0) throw new InvalidDataException("无法打开归档，请检查文件是否为有效的 CBZ 或 ZIP。");
        book=new BookHandle(raw);
        Count = checked((int)nh_count(raw));
        if (Count == 0) { Dispose(); throw new InvalidDataException("归档中没有支持的图片。"); }
    }
    public Task<byte[]> ReadAsync(int page,CancellationToken token=default) => ReadEntry(page,token);
    public Task<byte[]> PreviewAsync(int page,CancellationToken token) => ReadEntry(page,token);
    Task<byte[]> ReadEntry(int page,CancellationToken token) => Task.Run(() =>
    {
        lock (gate)
        {
            token.ThrowIfCancellationRequested();
            // nh_get borrows Rust storage until the next read. Hold the lease through the copy.
            bool held=false;
            try{
                book.DangerousAddRef(ref held);
                var ptr=nh_get(book.DangerousGetHandle(),(nuint)(page-1),false,out var size);
                if(ptr==0)throw new InvalidDataException($"第 {page} 页读取失败");
                token.ThrowIfCancellationRequested();
                var bytes=new byte[checked((int)size)];
                Marshal.Copy(ptr,bytes,0,bytes.Length);
                Reads++;
                return bytes;
            }finally{if(held)book.DangerousRelease();}
        }
    });
    public void Dispose()=>book.Dispose();
}

internal static partial class Pixels
{
    [DllImport("nhshelf_pixels.dll")] static extern int nhshelf_decode_bgra_v1(Route route, byte[] src, nuint len, uint w, uint h, [Out] byte[] dst, nuint capacity);
    internal static int Native;
    public static async Task<SoftwareBitmap> Decode(byte[] bytes)
    {
        using var file=new MemoryStream(bytes,false);
        using var stream=file.AsRandomAccessStream();
        var d = await BitmapDecoder.CreateAsync(stream);
        var w = d.PixelWidth; var h = d.PixelHeight;
        var route = Select(bytes, (int)w, (int)h, (int)w, (int)h);
        if (route is Route.RgbPng or Route.WebP)
        {
            var data = new byte[checked((int)(w * h * 4))];
            if (nhshelf_decode_bgra_v1(route, bytes, (nuint)bytes.Length, w, h, data, (nuint)data.Length) == 1)
            {
                Native++;
                return SoftwareBitmap.CreateCopyFromBuffer(data.AsBuffer(), BitmapPixelFormat.Bgra8, (int)w, (int)h, BitmapAlphaMode.Premultiplied);
            }
        }
        var scale = Math.Min(1, Math.Sqrt(12000000d / w / h));
        var transform = new BitmapTransform();
        if (scale < 1) { transform.ScaledWidth = Math.Max(1, (uint)(w * scale)); transform.ScaledHeight = Math.Max(1, (uint)(h * scale)); }
        return await d.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, transform, ExifOrientationMode.RespectExifOrientation, ColorManagementMode.ColorManageToSRgb);
    }
}
