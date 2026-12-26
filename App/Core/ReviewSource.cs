using System.Net;
using System.Text;
using System.Web;

namespace NativeShelf.Core;

// A local, deterministic v2 transport used only by the explicitly selected demo and acceptance checks.
internal sealed class ReviewSource : HttpMessageHandler
{
    public int Requests;
    public int DelayMs = 15;
    public HashSet<int> Favorites = [820003, 820005];
    public int[] SnapshotFavorites() { lock (Favorites) return [..Favorites]; }
    bool Saved(int id) { lock (Favorites) return Favorites.Contains(id); }
    readonly Random random = new(1234);
    readonly Tag[] tags = [
        new(1,"language","chinese",158),new(2,"language","english",67),new(3,"language","japanese",99),
        new(4,"artist","studio echo",32),new(5,"artist","minato",28),new(6,"artist","tide press",14),
        new(7,"tag","landscape",408),new(8,"tag","architecture",240),new(9,"tag","photography",114),
        new(10,"category","artbook",850),new(11,"tag","travel",812),new(12,"group","paper & ink",14),
        new(13,"parody","studio journal",74),new(14,"character","aoi",21)
    ];
    public static readonly string[] Titles = [
        "群山来信 · 北方散记","午后的蓝色海岸","在轨道之外","花与形的研究","穿过夜色的列车","橘子岛的夏天",
        "海风吹过旧码头","远山的回声","城市折页 · 旅行手帐","浮光 · 湖畔速写","沿河散步的日子","雨后的建筑",
        "漫长的冬季","晨雾与灯塔","来自海边的明信片","春潮往复","河流与平原","遥远的天文台",
        "公园里的星期天","落日航线","窗台上的植物","路灯亮起之前","藏在林间的家","浪花图鉴"
    ];
    public static Card Sample(int id)
    {
        int n = (id + 7) % 24;
        string suffix = id is >= 820001 and <= 820024 ? "" :
            " · Vol. " + (id is >=820025 and <=820120 ? (id-820001)/24+1 : id%997+1);
        suffix = id switch
        {
            820003 => " 第1卷", 820027 => " 第2卷", 820051 => " 第3卷",
            820075 => " 第1卷 [English]", 820099 => " 番外", _ => suffix
        };
        return new(id, Titles[n] + suffix, "Studio Journal  /  Edition " + (n + 1).ToString("D2"), $"galleries/{id}/thumb.png",
            id == 820001 ? 64 : 16 + n * 3, 1268 + n * 487, [id==820075?2:n % 3 + 1, n % 3 + 4, n % 3 + 7, 10, 11, 12, .. (n % 2 == 0 ? Array.Empty<int>() : new[] { 13, 14 })]);
    }
    public Book Detail(int id)
    {
        var card = Sample(id);
        var pages = Enumerable.Range(1, card.NumPages).Select(i => new PageImage(i, $"galleries/{id}/{i}.png", 900, 1260, $"galleries/{id}/{i}t.png")).ToArray();
        return new(id, new(card.EnglishTitle, card.JapaneseTitle, card.EnglishTitle), new($"galleries/{id}/cover.png"),
            new(card.Thumbnail), tags.Where(t => card.TagIds!.Contains(t.Id)).ToArray(), card.NumPages, card.NumFavorites, pages, 1769875200,
            Enumerable.Range(1, 5).Select(i => Sample(id + i)).ToArray(), Saved(id));
    }
    public static HttpResponseMessage Json<T>(T obj) => new(HttpStatusCode.OK) { Content = new ByteArrayContent(Codec.Write(obj)) };
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        Interlocked.Increment(ref Requests);
        await Task.Delay(DelayMs, ct).ConfigureAwait(false);
        var url = request.RequestUri!;
        var path = url.AbsolutePath;
        if (url.Host != "nhentai.net")
        {
            if (request.Headers.Authorization != null) throw new InvalidOperationException("Unexpected credential on CDN");
            var parts = path.Split('/');
            int number = int.Parse(parts[2]);
            if (parts[1] == "demo-cbz")
            {
                using var output = new MemoryStream();
                using (var zip = new System.IO.Compression.ZipArchive(output, System.IO.Compression.ZipArchiveMode.Create, true))
                {
                    for (int i = 1; i <= Sample(number).NumPages; i++)
                    {
                        ct.ThrowIfCancellationRequested();
                        using var file = zip.CreateEntry(i.ToString("D3") + ".png", System.IO.Compression.CompressionLevel.NoCompression).Open();
                        file.Write(ReviewArt.Draw(number, i, true));
                    }
                }
                return new(HttpStatusCode.OK) { Content = new ByteArrayContent(output.ToArray()) };
            }
            int.TryParse(Regex.Match(parts[3], @"^\d+").Value, out var p);
            return new(HttpStatusCode.OK) { Content = new ByteArrayContent(ReviewArt.Draw(number, p, url.Host.StartsWith('t'))) };
        }
        string target = path["/api/v2/".Length..];
        var q = HttpUtility.ParseQueryString(url.Query);
        int page = int.TryParse(q["page"], out int parsed) ? parsed : 1;
        var items = Enumerable.Range(820001, 120).Select(Sample);
        bool key = request.Headers.Authorization?.Parameter == "preview-only";
        if ((target is "favorites" or "user" || target.EndsWith("/favorite") || target.EndsWith("/download")) && !key)
            return new(HttpStatusCode.Unauthorized);
        switch (target)
        {
            case "cdn": return Json(new Servers(["https://i1.nhentai.net"], ["https://t1.nhentai.net"]));
            case "user": return Json(new Account(1, "Review"));
            case "galleries/random": return Json(new { id = random.Next(820001, 820118) });
            case "galleries/popular": return Json(items.OrderByDescending(b => b.NumFavorites).Take(12).ToArray());
            case "tags/ids": return Json(tags.Where(t => q["ids"]!.Split(',').Contains(t.Id.ToString())).ToArray());
            case var label when label.StartsWith("tags/"):
                var index = tags.Where(t => t.Type == target[5..]);
                var found = (q["sort"] == "name" ? index.OrderBy(t => t.Name) : index.OrderByDescending(t => t.Count)).ToArray();
                return Json(new TagIndex(found, 1, found.Length));
            case "galleries/tagged": items = items.Where(c => c.TagIds!.Contains(int.Parse(q["tag_id"]!))); break;
            case "favorites": items = SnapshotFavorites().Select(Sample); break;
            case "search" or "galleries": break;
            default:
                var parts = target.Split('/');
                if (parts.Length < 2 || !int.TryParse(parts[1], out var id) || id < 1 || id == 404) return new(HttpStatusCode.NotFound);
                var book = Detail(id);
                if (parts.Length == 2) return Json(book);
                switch (parts[2])
                {
                    case "related": return Json(new Listing(book.Related!));
                    case "comments": return Json(new Discussion([new(new("Studio Echo"), 1769875200, "这是独立演示环境中的一条示例评论。")], 1, 1));
                    case "favorite":
                        lock (Favorites)
                        {
                            if (request.Method == HttpMethod.Post) Favorites.Add(id);
                            if (request.Method == HttpMethod.Delete) Favorites.Remove(id);
                            return Json(new Favorite(Favorites.Contains(id), book.NumFavorites + (Favorites.Contains(id) ? 1 : 0)));
                        }
                    case "download": return Json(new Delivery($"https://i1.nhentai.net/demo-cbz/{id}/file.cbz", DateTimeOffset.UtcNow.AddMinutes(2).ToUnixTimeSeconds()));
                    default: return new(HttpStatusCode.NotFound);
                }
        }
        string query = (q["query"] ?? q["q"] ?? "").Trim();
        foreach (var condition in query.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (condition.StartsWith("pages:>=") && int.TryParse(condition[8..], out var lower)) items = items.Where(c => c.NumPages >= lower);
            else if (condition.StartsWith("pages:<=") && int.TryParse(condition[8..], out var upper)) items = items.Where(c => c.NumPages <= upper);
            else items = items.Where(c => (c.Title + " " + string.Join(' ', tags.Where(t => c.TagIds!.Contains(t.Id)).Select(t => t.Type + ":" + t.Name)))
                .Contains(condition, StringComparison.OrdinalIgnoreCase));
        }
        if (q["sort"]?.StartsWith("popular") == true) items = items.OrderByDescending(b => b.NumFavorites);
        if (q["sort"] == "oldest") items = items.Reverse();
        var all = items.ToArray();
        return Json(new Listing(all.Skip((page - 1) * 24).Take(24).ToArray(), (all.Length + 23) / 24, all.Length));
    }
}
