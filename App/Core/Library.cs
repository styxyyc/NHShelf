namespace NativeShelf.Core;

internal record MemoryPage(Route Route, string Name, string Filter = "", double Offset = 0, string Draft = "", string Section = "内页预览", double Zoom = 1, double? HomeHeader = null,
    int? AnchorBook = null, double WithinRow = 0);
internal sealed class Preferences
{
    public bool ListView { get; set; }
    public bool AutoLoad { get; set; } = true;
    public int PreloadPages { get; set => field = Math.Clamp(value, 1, 3); } = 2;
    public bool Preload { get; set; } = true;
    public bool ResumeShelf { get; set; } = true;
    public bool RightToLeft { get; set; }
    public bool FitWidth { get; set; }
    public ReadingMode Mode { get; set; }
    public bool Compact { get; set; }
    public int DiskMB { get; set; } = 1024;
    public bool Offline { get; set; }
    public Feature DisabledNetwork { get; set; }
    public string DownloadFolder { get; set; } = "";
    public bool RestoreTabs { get; set; }
    public int ActiveTab { get; set; }
    public List<MemoryPage> OpenTabs { get; set; } = [];
    public List<MemoryPage> Bookmarks { get; set; } = [];
    public List<Card> Picks { get; set; } = [];
}
internal record Entry(Card Card, int Page = 0, long Visited = 0, long Saved = 0, string? File = null, long Downloaded = 0);
internal interface ILibrary : ICache, IDisposable
{
    string Root { get; }
    Preferences Settings { get; }
    void SaveSettings();
    Entry? Find(int id);
    void Mark(Card card, bool saved);
    void Visit(Card card, int page);
    void Downloaded(Card card, string file);
    Listing Local(Route route);
    IReadOnlyList<string> Recent();
    void Remember(string query);
    void ForgetHistory();
    void ClearCache();
    void SetKey(string? key);
    string? ReadKey();
}
internal sealed class Session : IDisposable
{
    public readonly ILibrary Store;
    public readonly Catalog Api;
    public readonly Pictures Pictures;
    public Preferences Settings => Store.Settings;
    public bool Demo { get; }
    public string? StartupNote;
    public Session(ILibrary store, HttpMessageHandler? handler = null, bool demo = false)
    {
        Store = store; Demo = demo;
        Api = new Catalog(new Transport(handler, (store as Bookshelf.Shelf)?.Rates) { Offline = Settings.Offline }, store);
        try { Api.UseKey(demo ? "preview-only" : store.ReadKey()); }
        catch (Exception) { StartupNote = "无法读取本机密钥，当前使用访客模式。"; }
        Pictures = new Pictures(Api, store.Root, store) { DiskMB = Settings.DiskMB };
        _ = Task.Run(Pictures.Prune);
    }
    public void Dispose() { Api.Http.Dispose(); Store.Dispose(); }
}
