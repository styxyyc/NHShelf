using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;

partial class Probe
{
    enum Field : uint { Title, Series, Number, Writer, Penciller, Language, Tags, Genre, PageCount }
    [DllImport(Dll)] static extern nint nh_field(nint book, Field field, out nuint size);
    [DllImport(Dll)] static extern nuint nh_cover(nint book, nuint savedPage);
    [DllImport(Dll)]
    [return: MarshalAs(UnmanagedType.I1)]
    static extern bool nh_matches(nint book, [MarshalAs(UnmanagedType.LPUTF8Str)] string query,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string language);

    record Preview(string Title, string Author, string Language, nuint Pages, BitmapSource Cover);

    static Preview ReadPreview(string path, string query, string language, nuint savedPage = 0)
    {
        if (nh_open(path, out var book) != 0) throw new InvalidDataException(path);
        try {
            if (!nh_matches(book, query, language)) return null;
            string Get(Field field) {
                var data = nh_field(book, field, out var len);
                return len == 0 ? "" : Marshal.PtrToStringUTF8(data, (int)len);
            }
            var title = Get(Field.Title);
            var series = Get(Field.Series);
            if (title == "" && series != "") title = (series + " " + Get(Field.Number)).Trim();
            if (title == "") title = Path.GetFileNameWithoutExtension(path);
            var author = Get(Field.Penciller);
            if (author == "") author = Get(Field.Writer);
            var cover = nh_get(book, nh_cover(book, savedPage), false, out var size);
            if (cover == 0) throw new InvalidDataException(path);
            var bytes = new byte[(int)size];
            Marshal.Copy(cover, bytes, 0, bytes.Length);
            using var stream = new MemoryStream(bytes);
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.StreamSource = stream;
            bitmap.DecodePixelWidth = 128;
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.EndInit();
            bitmap.Freeze();
            return new Preview(title, author, Get(Field.Language), nh_count(book), bitmap);
        } finally { nh_close(book); }
    }

    static int Browse(string[] paths)
    {
        var query = new TextBox { Width = 220 };
        var language = new TextBox { Width = 60 };
        var search = new Button { Content = "筛选", IsDefault = true };
        var bar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8) };
        foreach (var item in new Control[] { new Label { Content = "关键词" }, query,
            new Label { Content = "语言代码" }, language, search }) bar.Children.Add(item);
        var results = new ListBox();
        var panel = new DockPanel();
        DockPanel.SetDock(bar, Dock.Top);
        panel.Children.Add(bar);
        panel.Children.Add(results);
        var window = new Window { Title = "NHShelf · 本地预览", Content = panel, Width = 620, Height = 540 };
        async void Refresh(object sender, RoutedEventArgs e) {
            search.IsEnabled = false;
            results.Items.Clear();
            string words = query.Text, lang = language.Text.Trim();
            try {
                foreach (var path in paths) {
                    if (!window.IsVisible) break;
                    try {
                        var item = await Task.Run(() => ReadPreview(path, words, lang));
                        if (item == null) continue;
                        var row = new StackPanel { Orientation = Orientation.Horizontal };
                        row.Children.Add(new Image { Source = item.Cover, Width = 96, Height = 132 });
                        row.Children.Add(new TextBlock { Margin = new Thickness(12),
                            Text = $"{item.Title}\n{item.Author}\n{item.Language} · {item.Pages} 页" });
                        results.Items.Add(row);
                    } catch (Exception ex) when (ex is IOException or InvalidDataException or NotSupportedException or FileFormatException) {
                        results.Items.Add($"无法预览 {Path.GetFileName(path)}");
                    }
                }
                if (results.Items.Count == 0) results.Items.Add("没有匹配的作品");
            } finally { search.IsEnabled = true; }
        }
        window.Loaded += Refresh;
        search.Click += Refresh;
        return new Application().Run(window);
    }
}
