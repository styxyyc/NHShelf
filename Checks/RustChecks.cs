using NativeShelf.Core;
using System.Text.Json;

namespace NativeChecks;

internal static partial class Program
{
    static async Task RustChecks()
    {
        Check(RustCore.Available, "bound Rust DLL");
        Check(new Route(Area.Search, "海 +&/?", Page: 2, Sort: "invalid").Endpoint() ==
            "search?query=%E6%B5%B7%20%2B%26%2F%3F&sort=date&page=2", "escaped query and fallback sort");
        Check(new Route(Area.Favorites, "a b").Endpoint() == "favorites?sort=favorited&page=1&q=a%20b" &&
            new Route(Area.Tag, Id: 42).Endpoint() == "galleries/tagged?tag_id=42&sort=date&page=1&per_page=24",
            "favorite and tag cache paths");
        var list = RustCore.ListingFrom("""{"result":[{"id":2,"english_title":"A"},{"id":1,"blacklisted":true},{"id":2}],"num_pages":3,"total":9}"""u8.ToArray(), false);
        Check(list is { Result: [{ Id: 2, EnglishTitle: "A" }], NumPages: 3, Total: 9 } &&
            RustCore.ListingFrom("""[{"id":1}]"""u8.ToArray(), true).Result.Length == 1, "list filtering, duplicate and hot");
        try { RustCore.ListingFrom("""{"result":[{"id":1}],"num_pages":0}"""u8.ToArray(), false); throw new Exception(); }
        catch (JsonException) { Check(true, "reject inconsistent pagination"); }
        Check(!RustCore.nh_range_matches(4,10,3,9,10,7) &&
            RustCore.nh_range_matches(4,10,4,9,10,-1), "range bounds and chunked response");
        await RecoveryChecks(firstOnly:true);
    }
}
