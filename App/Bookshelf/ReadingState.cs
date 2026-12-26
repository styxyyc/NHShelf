using System.Web;

namespace NativeShelf.Bookshelf;

// The first two rows and the book index remain readable by 4.5. Row 3 holds
// reader-only data. The full object is also included in JSON snapshots.
internal sealed class ReadingState
{
    public Preferences Options { get; set; } = new();
    public Dictionary<int, long> Later { get; set; } = new();
    public List<string> Searches { get; set; } = [];
    public bool Converted { get; set; }
    public int Unmapped { get; set; }
    public bool Paged { get; set; }
    public bool? CloseToTray { get; set; }
    public bool NativeImported { get; set; }
    public Dictionary<int,BookFile> Opened { get; set; } = new();
    public Dictionary<int,string> Links { get; set; } = new();
    public NamingOptions? Naming { get; set; }
    public string? QueueStamp { get; set; }
    public int[]? DemoFavorites { get; set; }
}

internal record SavedTab(string Url, string Query, string Filter, int Section, double Offset, bool Rows);

partial class Library
{
    public ReadingState ReaderState { get; set; } = new();

    // 5.1 rewrites the entire options object, dropping newer fields. Keep a
    // small, separate copy so returning from 5.1 cannot re-enable traffic.
    internal bool WithoutNetworkPreferences { get; private set; }
    void LoadNetworkPreferences(Catalog catalog,string? reader)
    {
        if(reader==null || !reader.Contains("\"Opened\":",StringComparison.Ordinal))
        {
            var prior=catalog.Exec("SELECT value FROM settings WHERE id=524").FirstOrDefault();
            if(prior!=null)
            {
                try {ReaderState.Opened=JsonSerializer.Deserialize<Dictionary<int,BookFile>>(prior)??[];}
                catch(JsonException){ReaderState.Opened=[];}
            }
        }
        ReaderState.Opened??=[];
        foreach(var p in ReaderState.Opened.ToArray())
            if(p.Key<1||p.Value==null||string.IsNullOrEmpty(p.Value.File)||p.Value.Signature is not {Length:64})ReaderState.Opened.Remove(p.Key);
        // Older readers rewrite row 3. Recover this independent choice on downgrade/return.
        if(ReaderState.CloseToTray==null)
            ReaderState.CloseToTray=catalog.Exec("SELECT value FROM settings WHERE id=523").FirstOrDefault() switch
            { "tray"=>true,"exit"=>false,_=>null };
        if (reader==null || reader.Contains("\"DisabledNetwork\":",StringComparison.Ordinal)) return;
        var previous=catalog.Exec("SELECT value FROM settings WHERE id=511").FirstOrDefault();
        if (int.TryParse(previous,out var mask)) ReaderState.Options.DisabledNetwork=(Feature)mask;
        else WithoutNetworkPreferences=true;
    }
    void WriteReader(Catalog catalog)
    {
        catalog.Exec("INSERT OR REPLACE INTO settings VALUES(3,?)",JsonSerializer.Serialize(ReaderState));
        if(ReaderState.Opened.Count>0)catalog.Exec("INSERT OR REPLACE INTO settings VALUES(524,?)",JsonSerializer.Serialize(ReaderState.Opened));
        else catalog.Exec("DELETE FROM settings WHERE id=524");
        if(ReaderState.CloseToTray is {} tray)
            catalog.Exec("INSERT OR REPLACE INTO settings VALUES(523,?)",tray?"tray":"exit");
        else catalog.Exec("DELETE FROM settings WHERE id=523");
        catalog.Exec("INSERT OR REPLACE INTO settings VALUES(511,?)",((int)ReaderState.Options.DisabledNetwork).ToString());
    }
    internal void SaveReader(string root)
    {
        using var catalog = new Catalog(root);
        catalog.Exec("BEGIN IMMEDIATE");
        WriteReader(catalog);
        catalog.Exec("COMMIT");
    }

    internal static Route? FromWeb(string? link)
    {
        if (!Uri.TryCreate(link, UriKind.Absolute, out var u) || !MediaAddress.Safe(u) ||
            u.Host is not ("nhentai.net" or "www.nhentai.net")) return null;
        var query = HttpUtility.ParseQueryString(u.Query);
        int page = int.TryParse(query["page"], out int p) && p > 0 ? p : 1;
        string path = u.AbsolutePath.TrimEnd('/');
        string term = (query["q"] ?? "").Trim();
        string sort = query["sort"] ?? "date";
        if (path.Length == 0) return new(Page: page);
        if (Regex.IsMatch(path, @"^/g/[1-9]\d{0,8}(/[1-9]\d{0,5})?$"))
            return Route.FromInput(path);
        if (path == "/search" && term.Length is > 0 and <= 512)
            return new(Area.Search, term, Page: page, Sort: Route.Orders.Contains(sort) ? sort : "date");
        if (path is "/favorites" or "/user/favorites") return new(Area.Favorites, term, Page: page);
        if (path is "/popular") return new(Area.Hot);
        var parts = path.Trim('/').Split('/');
        if (parts.Length == 1 && Core.Catalog.Types.Any(t => t + "s" == parts[0])) return new(Area.Index);
        if (parts.Length == 2 && Core.Catalog.Types.Contains(parts[0]) && parts[1].Length <= 160)
            return new(Area.Search, parts[0] + ":\"" + Uri.UnescapeDataString(parts[1]).Replace('-', ' ') + "\"", Page: page);
        return null;
    }

    internal void ConvertWorkspace(string? markFile, bool restoreManager=false)
    {
        if (ReaderState.Converted) return;
        var pref = ReaderState.Options;
        bool manager=restoreManager&&RestoreTabs&&!WasWeb&&LastView is >=1 and <=8;
        int limit = manager ? 23 : 24;
        if (RestoreTabs && Windows.Count > 0)
        {
            var selected = Windows.ElementAtOrDefault(ActiveTab);
            foreach (var item in Windows.Take(limit))
            {
                if (item == null || FromWeb(item.Url) is not { } route) { ReaderState.Unmapped++; continue; }
                if (item == selected) { pref.ActiveTab = pref.OpenTabs.Count; pref.ListView = item.Rows; }
                pref.OpenTabs.Add(new(route, route.Title, item.Filter ?? "", Math.Max(0, item.Offset), item.Query ?? route.Query));
            }
        }
        if(manager)
        {
            var route = new Route((Area)((int)Area.Advanced+LastView));
            pref.ActiveTab=pref.OpenTabs.Count;
            pref.OpenTabs.Add(new(route,route.Title));
        }
        if (markFile != null && File.Exists(markFile))
        {
            try
            {
                if (new FileInfo(markFile).Length > 4_000_000) throw new InvalidDataException();
                var marks = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllBytes(markFile));
                if (marks != null)
                    foreach (var (address, title) in marks.Reverse())
                    {
                        if (FromWeb(address) is not { } route) { ReaderState.Unmapped++; continue; }
                        if (!pref.Bookmarks.Any(m => m.Route == route))
                            pref.Bookmarks.Add(new(route, string.IsNullOrWhiteSpace(title) ? route.Title : title));
                    }
            }
            catch (Exception e) when (e is JsonException or IOException or InvalidDataException or UnauthorizedAccessException)
            { ReaderState.Unmapped++; }
        }
        ReaderState.Converted = true;
    }
}
