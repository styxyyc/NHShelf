using System.Text.Json.Serialization;

namespace NativeShelf.Core;

internal enum Area { Latest, Hot, Search, Tag, Related, Favorites, Saved, History, Downloads, Detail, Reader, Settings, Random, Index, Advanced, Collection, DownloadLog, Selected, Queue, Archive, Management, VisitLog, Explore, Following, Completion, Series, Mobile }
internal record TagIndex(Tag[] Result, int NumPages = 1, int? Total = null);
internal enum ReadingMode { Single, Spread, Strip }
internal record Route(Area Area = Area.Latest, string Query = "", int Id = 0, int Page = 1, string Sort = "date", string Caption = "", bool LocalCopy = false, string TagType = "")
{
    public string Title => Area switch
    {
        Area.Latest => "最新上架",
        Area.Hot => "今日热门",
        Area.Search => "搜索结果",
        Area.Tag => Caption,
        Area.Related => "相似作品",
        Area.Favorites => "我的收藏",
        Area.Advanced => "高级搜索",
        Area.Collection => "我的收藏",
        Area.DownloadLog => "下载历史",
        Area.Selected => "已选清单",
        Area.Queue => "下载队列",
        Area.Archive => "本地书架",
        Area.Management => "书库设置",
        Area.VisitLog => "浏览历史",
        Area.Explore => "探索队列",
        Area.Following => "关注作者",
        Area.Completion => "系列补全",
        Area.Series => "同系列作品",
        Area.Saved => "稍后阅读",
        Area.History => "阅读历史",
        Area.Downloads => "下载管理",
        Area.Detail => "作品详情",
        Area.Reader => "阅读",
        Area.Settings => "设置",
        Area.Mobile => "手机访问",
        Area.Random => "随机一本",
        Area.Index => "分类浏览",
        _ => "浏览"
    };
    public bool IsDesk => Area==Area.Favorites || Area >= Area.Advanced && Area <= Area.Explore;
    public bool IsLocal => Area is Area.Saved or Area.History or Area.Downloads;
    public bool IsList => IsLocal || Area is Area.Latest or Area.Hot or Area.Search or Area.Tag or Area.Related;
    public bool CanAppend => Area is Area.Latest or Area.Search or Area.Tag;
    public static readonly string[] Orders = ["date", "popular-today", "popular-week", "popular-month", "popular"];
    public static readonly string[] FavoriteOrders = ["favorited", "newest", "oldest", "popular"];
    public static Route FromInput(string text)
    {
        text = text.Trim();
        if (text.Length == 0) return new();
        if (text.Length > 512) throw new UserError("搜索内容请控制在 512 个字符以内。");
        var match = Regex.Match(text, @"^(?:(?:https?://)?(?:www\.)?nhentai\.net/g/|/g/|#)?(\d{1,9})(?:/(\d{1,6}))?/?(?:[?#].*)?$", RegexOptions.IgnoreCase);
        if (match.Success && int.TryParse(match.Groups[1].Value, out var id) && id > 0)
            return int.TryParse(match.Groups[2].Value, out var page) && page > 0
                ? new(Area.Reader, Id: id, Page: page) : new(Area.Detail, Id: id);
        if (text.Contains("://") || text.StartsWith('#') && text.Skip(1).All(char.IsDigit))
            throw new UserError("请使用有效的作品编号或 nhentai.net/g/ 作品链接。");
        return new(Area.Search, text);
    }
    public string Endpoint()
    {
        if (RustCore.Available) {
            if (Page <= 0) throw new ArgumentOutOfRangeException(nameof(Page));
            return RustCore.Endpoint(this);
        }
        string sort = Orders.Contains(Sort) ? Sort : "date";
        string fav = FavoriteOrders.Contains(Sort) ? Sort : "favorited";
        string term = Uri.EscapeDataString(Query);
        if (Page <= 0) throw new ArgumentOutOfRangeException(nameof(Page));
        return Area switch
        {
            Area.Latest => $"galleries?page={Page}&per_page=24",
            Area.Hot => "galleries/popular",
            Area.Tag when Id > 0 => $"galleries/tagged?tag_id={Id}&sort={sort}&page={Page}&per_page=24",
            Area.Related when Id > 0 => $"galleries/{Id}/related",
            Area.Search when Query.Length > 0 => $"search?query={term}&sort={sort}&page={Page}",
            Area.Favorites => $"favorites?sort={fav}&page={Page}" + (term.Length == 0 ? "" : "&q=" + term),
            _ => throw new ArgumentException("不支持的目录")
        };
    }
}

internal record Card(int Id, string EnglishTitle = "", string? JapaneseTitle = null, string Thumbnail = "",
    int NumPages = 0, int NumFavorites = 0, int[]? TagIds = null, bool Blacklisted = false)
{
    [JsonIgnore] public string Title => new[] { EnglishTitle, JapaneseTitle }.FirstOrDefault(x => !string.IsNullOrWhiteSpace(x)) ?? "作品 #" + Id;
}
internal record Tag(int Id, string Type, string Name, int Count = 0)
{
    [JsonIgnore]
    public string Category => Type switch
    {
        "language" => "语言",
        "artist" => "作者",
        "character" => "角色",
        "parody" => "原作",
        "group" => "社团",
        "category" => "分类",
        "tag" => "标签",
        _ => "其他"
    };
}
internal record PageImage(int Number, string Path, int Width, int Height, string Thumbnail);
internal record Cover(string Path, int Width = 0, int Height = 0);
internal record Titles(string English, string? Japanese, string Pretty);
internal record Book(int Id, Titles Title, Cover Cover, Cover Thumbnail, Tag[] Tags, int NumPages,
    int NumFavorites, PageImage[] Pages, long UploadDate = 0, Card[]? Related = null, bool? IsFavorited = null)
{
    [JsonIgnore]
    public Card Summary => new(Id, string.IsNullOrWhiteSpace(Title.English) ? Title.Pretty : Title.English,
        Title.Japanese, Thumbnail?.Path ?? Cover.Path, NumPages, NumFavorites, Tags.Select(t => t.Id).ToArray());
    public Book Validate(int expected)
    {
        if (Id != expected || Id <= 0 || Title == null || Cover == null || Tags == null || Tags.Any(t => t is null || t.Id <= 0 || t.Name is null) ||
            Pages == null || NumPages is < 1 or > 20000 || Pages.Length != NumPages || Pages.Any(p => p is null))
            throw new UserError("作品数据不完整，无法确认编号或页数。", ErrorKind.Format);
        Array.Sort(Pages, (a, b) => a.Number.CompareTo(b.Number));
        for (int i = 0; i < Pages.Length; i++)
            if (Pages[i].Number != i + 1 || !MediaAddress.ValidPath(Pages[i].Path))
                throw new UserError("内页编号或图片路径异常，已停止加载。", ErrorKind.Format);
        return this;
    }
}
internal record Listing(Card[] Result, int NumPages = 1, int? Total = null)
{
    public Listing Validate()
    {
        if (Result is null || Result.Length > 1000 || Result.Any(x => x is null || x.Id <= 0) ||
            NumPages < 0 || (NumPages == 0 && Result.Length != 0))
            throw new UserError("目录数据格式异常，请稍后重试。", ErrorKind.Format);
        return this with { Result = Result.Where(c => !c.Blacklisted).DistinctBy(c => c.Id).ToArray() };
    }
}
internal record Poster(string Username);
internal record Comment(Poster Poster, long PostDate, string Body);
internal record Discussion(Comment[] Result, int NumPages, int? Total);
internal record Favorite(bool Favorited, int? NumFavorites);
internal record Account(int Id, string Username);
internal record Delivery(string Url, long ExpiresAt);
internal record Servers(string[] ImageServers, string[] ThumbServers);
internal record Cached<T>(T Value, bool Stale = false, string? Notice = null);
internal enum ErrorKind { Other, Network, Auth, Missing, Limited, Format, Offline }
internal sealed class UserError(string message, ErrorKind kind = ErrorKind.Other) : Exception(message)
{
    public ErrorKind Kind { get; } = kind;
    internal bool Interrupted { get; init; }
    public static string Explain(Exception ex) => ex switch
    {
        UserError => ex.Message,
        HttpRequestException => "连接失败，请检查网络后重试。",
        OperationCanceledException => "连接超时，请重试。",
        JsonException => "接口返回格式异常。",
        IOException or UnauthorizedAccessException => "文件读写失败，请检查磁盘空间和目录权限。",
        _ => "操作未完成，请重试（" + ex.GetType().Name + "）。"
    };
}
internal static class Codec
{
    public static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };
    public static T Read<T>(byte[] data) => JsonSerializer.Deserialize<T>(data, Json) ?? throw new JsonException();
    public static byte[] Write<T>(T value) => JsonSerializer.SerializeToUtf8Bytes(value, Json);
}
