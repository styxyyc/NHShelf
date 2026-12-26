namespace NativeShelf.Core;

internal sealed partial class Catalog
{
    // Fresh account responses only. The verified local collection supplies the
    // offline fallback. A stale API page must never remove local memberships.
    internal async Task<JsonElement> FavoritePage(int page,string query,string order,CancellationToken ct)
    {
        var route=new Route(Area.Favorites,query,Page:page,Sort:order);
        string account;
        lock(accountGate)account=RequireKey();
        using var priority=NetworkScope.Enter(Feature.LiveFavorites,page==1?Urgency.Interactive:Urgency.Batch);
        byte[] bytes=await Http.Api(route.Endpoint(),account,ct).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        lock(accountGate)if(account!=Key)throw new UserError("账号已切换，请刷新收藏。",ErrorKind.Auth);
        var data=Decode(Codec.Read<JsonElement>,bytes);
        ValidateFavoritePage(data,page);
        return data;
    }
    internal static void ValidateFavoritePage(JsonElement data,int page)
    {
        static UserError Invalid()=>new("官网收藏分页不完整，已保留本机记录。",ErrorKind.Format);
        if(data.ValueKind!=JsonValueKind.Object || !data.TryGetProperty("num_pages",out var pages) ||
           pages.ValueKind!=JsonValueKind.Number || !pages.TryGetInt32(out int count) ||
           count<0 || page<1 || page>Math.Max(1,count) || !data.TryGetProperty("result",out var items) ||
           items.ValueKind!=JsonValueKind.Array || items.GetArrayLength()>1000 ||
           count>1 && items.GetArrayLength()==0 || count==0 && items.GetArrayLength()!=0)throw Invalid();
        if(data.TryGetProperty("total",out var total) && total.ValueKind!=JsonValueKind.Null &&
           (total.ValueKind!=JsonValueKind.Number || !total.TryGetInt32(out int n) || n<items.GetArrayLength() ||
            count<=1 && n!=items.GetArrayLength() || count>1 && n<count))throw Invalid();
        HashSet<int> seen=[];
        foreach(var row in items.EnumerateArray())
        {
            if(row.ValueKind!=JsonValueKind.Object||!row.TryGetProperty("id",out var id) ||
               id.ValueKind!=JsonValueKind.Number || !id.TryGetInt32(out int value)||value<=0||!seen.Add(value)||
               row.TryGetProperty("blacklisted",out var blocked)&&blocked.ValueKind==JsonValueKind.True)throw Invalid();
            if(row.TryGetProperty("tag_ids",out var tags) && tags.ValueKind!=JsonValueKind.Null &&
                (tags.ValueKind!=JsonValueKind.Array || tags.EnumerateArray().Any(t=>t.ValueKind!=JsonValueKind.Number||!t.TryGetInt32(out _))))
                throw Invalid();
        }
    }
}
