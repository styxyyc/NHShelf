namespace NativeShelf.UI;

internal static class AppIcons
{
    static readonly Lazy<BitmapFrame> light = new(() => LoadFrame(false));
    static readonly Lazy<BitmapFrame> dark = new(() => LoadFrame(true));

    internal static bool SystemDark()
    {
        try
        {
            return Microsoft.Win32.Registry.GetValue(
                @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                "AppsUseLightTheme", 1) is 0;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        { return false; }
    }

    internal static Stream Open(bool useDark) =>
        typeof(AppIcons).Assembly.GetManifestResourceStream(useDark ? "NHShelf.Tray.Dark.ico" : "NHShelf.Tray.ico")
            ?? throw new InvalidDataException("缺少 NHShelf 应用图标。");

    internal static BitmapFrame WindowFrame(bool useDark) => (useDark ? dark : light).Value;

    static BitmapFrame LoadFrame(bool useDark)
    {
        using var stream = Open(useDark);
        // Preserve the ICO decoder and its full size set for the two native
        // WM_SETICON handles. WPF scales the largest frame for the title bar.
        var decoder = new IconBitmapDecoder(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        var frame = decoder.Frames.MaxBy(f => f.PixelWidth)!;
        frame.Freeze();
        return frame;
    }
}
