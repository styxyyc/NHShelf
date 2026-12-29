using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

partial class Probe
{
    const string Dll = "nhshelf_core.dll";
    [DllImport(Dll)] static extern int nh_open([MarshalAs(UnmanagedType.LPUTF8Str)] string path, out nint book);
    [DllImport(Dll)] static extern nuint nh_count(nint book);
    [DllImport(Dll)] static extern nint nh_get(nint book, nuint page, [MarshalAs(UnmanagedType.I1)] bool name, out nuint size);
    [DllImport(Dll)] static extern void nh_close(nint book);

    [STAThread]
    static int Main(string[] args)
    {
        if (args is ["--check-local"]) return CheckLocal();
        if (args is ["--verify", var file, var count] && nuint.TryParse(count, out var expected))
            return Verify(file, expected);
        if (args.Length > 0 && args[0].EndsWith("-shelf", StringComparison.Ordinal)) return NativeShelf.Core.ShelfFiles.Exchange(args);
        if (args.Length > 0) return Browse(args);
        const string path = "samples/pages.cbz";
        if (nh_open("samples/truncated.cbz", out _) != 2 || nh_open(path, out var book) != 0)
            return 1;
        var image = new Image { Width = 192, Height = 288 };
        var window = new Window { Content = image, SizeToContent = SizeToContent.WidthAndHeight };
        async Task Show(nuint index, CancellationToken token)
        {
            var bytes = await Task.Run(() => {
                var ptr = nh_get(book, index, false, out var size);
                if (ptr == 0) throw new InvalidDataException();
                var copy = new byte[(int)size];
                Marshal.Copy(ptr, copy, 0, copy.Length);
                return copy;
            });
            if (token.IsCancellationRequested) return;
            using var stream = new MemoryStream(bytes);
            image.Source = BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            window.Title = $"NHShelf {index + 1}/3";
            await Task.Delay(400);
        }
        void Check(uint color)
        {
            var frame = new RenderTargetBitmap(192, 288, 96, 96, PixelFormats.Pbgra32);
            frame.Render(image);
            var pixel = new uint[1];
            frame.CopyPixels(new Int32Rect(96, 144, 1, 1), pixel, 4, 0);
            if (pixel[0] != color) throw new InvalidDataException($"{pixel[0]:X8}");
            Console.WriteLine($"{window.Title} {color:X8}");
        }
        int result = 1;
        bool running = true;
        window.Closing += (_, e) => e.Cancel = running;
        window.ContentRendered += async (_, _) => {
            try {
                if (nh_count(book) != 3) throw new InvalidDataException();
                nuint i = 0;
                foreach (var n in new[] {1, 2, 10}) {
                    var ptr = nh_get(book, i++, true, out var len);
                    var name = Marshal.PtrToStringUTF8(ptr, (int)len);
                    Console.WriteLine(name);
                    if (name != $"漫画/{n}.png") throw new InvalidDataException();
                }
                await Show(0, default);
                Check(0xffff0000);
                using var cancel = new CancellationTokenSource();
                var stale = Show(2, cancel.Token);
                cancel.Cancel();
                await stale;
                Check(0xffff0000);
                await Show(1, default);
                Check(0xff008000);
                result = 0;
            } catch (Exception e) { Console.Error.WriteLine(e); }
            finally { running = false; window.Close(); }
        };
        try { new Application().Run(window); }
        finally { nh_close(book); }
        using var exclusive = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None);
        Console.WriteLine("exclusive reopen OK");
        return result;
    }
}
