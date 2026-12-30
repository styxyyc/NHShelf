using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Api = NativeShelf.Core;

namespace Shelf.Backup;

internal sealed class SyncBoundary(string message):InvalidOperationException(message);

internal sealed record RestoreItem(string Kind, int Id, string Title, int Page, int Furthest);
internal sealed class RestorePreview
{
    internal required AccountBackup Source { get; init; }
    internal required string Snapshot { get; init; }
    internal required JsonNode Ledger { get; init; }
    internal required List<(string Kind, SavedBook Book)> Writes { get; init; }
    internal bool Sync => Ledger["winSyncParents"] != null;
    internal string[] Outgoing { get; init; } = [];
    internal int Skipped { get; init; }
    internal RestoreItem[] Items => Writes.Select(w => new RestoreItem(w.Kind, w.Book.Card.Id,
        w.Book.Card.Title, w.Book.Page, w.Book.Furthest)).ToArray();
}

// Lives for one authenticated session. No access to the accounts table or the network.
internal sealed class AccountBackup
{
    readonly string database, profile, progress;
    readonly int owner;
    readonly CancellationToken session;
    readonly string device = "win-" + Guid.NewGuid().ToString("N");
    const string SyncKind = "dav-sync-v1";
    const string LedgerKind = "backup-v1";

    internal AccountBackup(string dataRoot, int owner, CancellationToken session)
    {
        if (owner <= 0) throw new ArgumentOutOfRangeException(nameof(owner));
        if (!Api.RustCore.Available) throw new InvalidOperationException("请先加载已验证的 Rust 核心");
        this.owner = owner;
        this.session = session;
        profile = $"account-{owner}";
        database = Path.Combine(dataRoot, "winui-v1.sqlite");
        progress = Path.Combine(dataRoot, profile, "progress");
    }

    internal static string NewRecoveryCode() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

    record Snapshot(string Stamp, JsonNode Packet, Dictionary<int, SavedBook> Known,
        Dictionary<string, SavedBook> History, HashSet<int> Favorites, JsonNode Baseline);

    static string Identity(JsonNode row) => $"{row["work"]}/{row["edition"]}/{row["field"]}";
    static string Edition(Api.Card card) => Envelope.SiteEdition(card.Thumbnail, card.NumPages);
    static string Key(Api.Card card) => $"web-{card.Id}-{Edition(card)}";

    Snapshot Capture(Api.Sqlite db, bool sync=false)
    {
        session.ThrowIfCancellationRequested();
        string ledger=sync?SyncKind:LedgerKind;
        JsonNode baseline=null;
        var rows = db.Get("""
            SELECT kind,edition,data FROM shelf
            WHERE owner=? AND kind IN ('history','favorite',?) ORDER BY rowid DESC
            """, r => (Kind:r.Text(), Edition:r.Text(1), Data:r.Bytes(2)), owner,ledger);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var packet = Envelope.Empty(profile);
        var prior = new Dictionary<string, JsonNode>();
        var history = new Dictionary<string, SavedBook>();
        var favorites = new HashSet<int>();
        var known = new Dictionary<int, SavedBook>();
        foreach (var row in rows)
        {
            hash.AppendData(JsonSerializer.SerializeToUtf8Bytes(new[]{row.Kind,row.Edition,row.Data.Length.ToString()}));
            hash.AppendData(row.Data);
            if (row.Kind == ledger)
            {
                var previous = baseline = JsonNode.Parse(row.Data);
                foreach (var item in previous["records"].AsArray()) prior[Identity(item)] = item;
            }
        }
        foreach (var row in rows)
        {
            if (row.Kind == ledger) continue;
            var saved = Api.Codec.Read<SavedBook>(row.Data);
            var card = saved.Card;
            if (saved.LocalPath != null || !Api.LocalBooks.ValidSiteId(card.Id)) continue;
            bool reading = row.Kind == "history";
            string edition = reading ? Edition(card) : "work";
            if (reading)
            {
                if (edition == null || row.Edition != Key(card) || saved.Edition != row.Edition ||
                    card.NumPages is < 1 or > 20000 || saved.Page < 1) continue;
                history.Add(row.Edition, saved);
            }
            else if (!favorites.Add(card.Id)) continue;
            known.TryAdd(card.Id, saved);
            JsonNode value = reading ? new JsonObject {
                ["page"]=saved.Page, ["furthest"]=Math.Max(saved.Page,saved.Furthest), ["total"]=card.NumPages
            } : JsonValue.Create(true);
            var item = new JsonObject {
                ["work"]="site-"+card.Id, ["edition"]=edition, ["field"]=reading?"reading":"favorite",
                ["device"]=device, ["revision"]=1L, ["value"]=value
            };
            prior.TryGetValue(Identity(item), out var old);
            if (old != null && JsonNode.DeepEquals(old["value"], value))
            {
                packet["records"].AsArray().Add(old.DeepClone());
                continue;
            }
            item["revision"] = ((long?)old?["revision"] ?? 0) + 1;
            var extensions = new JsonObject();
            if (old?["extensions"]?["nhReadingV1"] is {} marks) extensions["nhReadingV1"] = marks.DeepClone();
            extensions["winCardV1"] = new JsonObject {
                ["title"]=card.Title, ["pages"]=card.NumPages,
                ["thumbnail"]=Api.MediaAddress.ValidPath(card.Thumbnail) ? card.Thumbnail : ""
            };
            item["extensions"] = extensions;
            packet["records"].AsArray().Add(item);
        }
        return new(Convert.ToHexString(hash.GetHashAndReset()),
            Envelope.Merge(Envelope.Empty(profile), packet, false), known, history, favorites,baseline);
    }

    void Put(Api.Sqlite db, string kind, string key, byte[] bytes) =>
        db.Run("INSERT OR REPLACE INTO shelf(owner,kind,edition,data) VALUES(?,?,?,?)", owner,kind,key,bytes);

    internal int Export(string path, string recoveryCode)
    {
        session.ThrowIfCancellationRequested();
        using var db = new Api.Sqlite(database);
        Snapshot snapshot = null;
        db.Transaction(() => {
            snapshot = Capture(db);
            Put(db, LedgerKind, "exchange", JsonSerializer.SerializeToUtf8Bytes(snapshot.Packet));
        });
        var encrypted = Envelope.Seal(snapshot.Packet, recoveryCode);
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write)) file.Write(encrypted);
            session.ThrowIfCancellationRequested();
            File.Move(temp, path);
        }
        finally { File.Delete(temp); }
        return snapshot.Packet["records"].AsArray().Count;
    }

    static Api.Card PortableCard(int id, JsonNode item)
    {
        if (item["extensions"]?["winCardV1"] is not JsonObject card) return null;
        string title = (string)card["title"], thumbnail = (string)card["thumbnail"] ?? "";
        int pages = (int)card["pages"];
        if (string.IsNullOrWhiteSpace(title) || title.Length > 4096 || pages is < 0 or > 20000 ||
            thumbnail.Length > 0 && !Api.MediaAddress.ValidPath(thumbnail)) return null;
        return new(id, title, Thumbnail:thumbnail, NumPages:pages);
    }

    internal RestorePreview Preview(string path, string recoveryCode, bool sync=false)
    {
        session.ThrowIfCancellationRequested();
        var remote=path==null && sync ? Envelope.Empty(profile) : Envelope.Open(path, recoveryCode);
        var incoming = Envelope.Merge(Envelope.Empty(profile),remote,false);
        using var db = new Api.Sqlite(database, readOnly:true);
        var local = Capture(db,sync);
        var parents=new JsonArray();
        var retained=new HashSet<string>();
        if(sync && path!=null){
            if(!Guid.TryParseExact((string)remote["winSyncId"],"N",out _) || remote["winSyncParents"] is not JsonArray chain)
                throw new SyncBoundary("请选择同步快照，普通备份只能手动恢复。");
            if(chain.Count>=4096)throw new SyncBoundary("快照链已满，请建立新起点。");
            static string Stamp(JsonNode packet)=>Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(packet)));
            foreach(var item in chain){
                if(item?.GetValue<string>() is not {Length:64} hash || !hash.All(char.IsAsciiHexDigit))
                    throw new InvalidDataException();
                parents.Add(hash);
            }
            parents.Add(Stamp(remote));
            var baseStamp=local.Baseline==null?null:Stamp(local.Baseline);
            if(baseStamp!=null && !parents.Any(p=>p.GetValue<string>()==baseStamp))
                throw new SyncBoundary("快照已过期或不属于当前同步链。");
            var prior=local.Baseline?["records"].AsArray().ToDictionary(Identity)??new();
            var current=local.Packet["records"].AsArray().ToDictionary(Identity);
            var received=incoming["records"].AsArray().ToDictionary(Identity);
            if(prior.Keys.Any(k=>!received.ContainsKey(k)) || received.Values.Any(v=>v["value"]==null))
                throw new SyncBoundary("无法确认删除来源。");
            var adopt=new HashSet<string>();
            foreach(var (key,item) in received){
                if(!prior.TryGetValue(key,out var previous)){
                    if(current.TryGetValue(key,out var unlinked) && !JsonNode.DeepEquals(item["value"],unlinked["value"]))
                        throw new SyncBoundary("有进度冲突且没有共同基线。");
                    if(unlinked!=null)adopt.Add(key);
                    continue;
                }
                if((long)item["revision"]<(long)previous["revision"] ||
                    ((long)item["revision"]==(long)previous["revision"] && !JsonNode.DeepEquals(previous,item)))
                    throw new InvalidDataException();
                // A missing local entry is not proof of deletion. Preserve the remote copy without restoring it here.
                if(!current.ContainsKey(key))retained.Add(key);
            }
            // Identical values at first contact inherit the established event instead of a new local device ID.
            var records=local.Packet["records"].AsArray();
            for(int i=records.Count-1;i>=0;i--)if(adopt.Contains(Identity(records[i])))records.RemoveAt(i);
        }
        var accepted = Envelope.Empty(profile);
        int skipped = 0;
        var cards = new Dictionary<string,Api.Card>();
        foreach (var item in incoming["records"].AsArray())
        {
            session.ThrowIfCancellationRequested();
            string work = (string)item["work"], edition = (string)item["edition"], field = (string)item["field"];
            // Restore is additive. Never turn a deletion or an unknown extension into a local action.
            if (item["value"] == null || !work.StartsWith("site-",StringComparison.Ordinal) ||
                !int.TryParse(work.AsSpan(5), out int id) || !Api.LocalBooks.ValidSiteId(id) || work != $"site-{id}" ||
                !(field == "reading" || field == "favorite" && edition == "work"))
            { skipped++; continue; }
            local.Known.TryGetValue(id, out var existing);
            string key = $"web-{id}-{edition}";
            var card = local.History.GetValueOrDefault(key)?.Card ??
                (sync && field=="reading" ? PortableCard(id,item) : existing?.Card ?? PortableCard(id,item));
            if (card == null || field == "reading" &&
                (Key(card) != key || card.NumPages != (int)item["value"]["total"]))
            { skipped++; continue; }
            var clean = item.DeepClone();
            var ext = new JsonObject();
            if (field == "reading" && item["extensions"]?["nhReadingV1"] is {} marks)
                ext["nhReadingV1"] = marks.DeepClone();
            if (PortableCard(id,item) is {} portable)
                ext["winCardV1"] = new JsonObject {
                    ["title"]=portable.Title, ["pages"]=portable.NumPages, ["thumbnail"]=portable.Thumbnail
                };
            clean["extensions"] = ext;
            accepted["records"].AsArray().Add(clean);
            if(!retained.Contains(Identity(item)))cards[Identity(item)] = card;
        }

        if(sync && skipped>0)throw new InvalidDataException("同步快照含无法验证的记录。");
        var merged = Envelope.Merge(local.Packet, accepted, false);
        var writes = new List<(string, SavedBook)>();
        foreach (var row in merged["records"].AsArray())
        {
            if (!cards.TryGetValue(Identity(row), out var card)) continue;
            var key = Key(card);
            var now = DateTimeOffset.UtcNow;
            if ((string)row["field"] == "favorite")
            {
                if (!local.Favorites.Contains(card.Id))
                    writes.Add(("favorite", new(card, [], now, Edition:key)));
                continue;
            }
            int page = (int)row["value"]["page"], high = (int)row["value"]["furthest"];
            var old = local.History.GetValueOrDefault(key);
            if (old?.Page == page && old.Furthest == high) continue;
            writes.Add(("history", (old ?? new SavedBook(card, [], now, Edition:key)) with {
                Page=page, Furthest=high, At=now
            }));
        }
        string[] outgoing=[];
        if(sync){
            if(merged["records"].AsArray().Any(r=>(string)r["field"]=="reading" && !((string)r["edition"]).StartsWith("media-",StringComparison.Ordinal)))
                throw new SyncBoundary("进度缺少媒体版本编号，请使用普通备份。");
            var delta=Envelope.Merge(incoming,merged,true);
            outgoing=delta["records"].AsArray().Select(row=>
                (row["field"].GetValue<string>()=="favorite"?"收藏":$"第 {row["value"]["page"]} 页，最远 {row["value"]["furthest"]} 页 · {row["edition"]}")
                +"\n#"+row["work"].GetValue<string>()[5..]+"  "+row["extensions"]?["winCardV1"]?["title"]).ToArray();
            merged["winSyncId"]=Guid.NewGuid().ToString("N");
            merged["winSyncParents"]=parents;
        }
        return new RestorePreview { Source=this, Outgoing=outgoing, Snapshot=local.Stamp, Writes=writes, Ledger=merged, Skipped=skipped+retained.Count };
    }

    internal byte[] SealSync(RestorePreview plan,string code)
    {
        if(!plan.Sync || !ReferenceEquals(plan.Source,this))throw new InvalidOperationException();
        using var db=new Api.Sqlite(database,readOnly:true);
        if(Capture(db,true).Stamp!=plan.Snapshot)throw new InvalidOperationException("书架已变化。");
        return Envelope.Seal(plan.Ledger,code);
    }

    internal void Apply(RestorePreview preview)
    {
        session.ThrowIfCancellationRequested();
        if (!ReferenceEquals(preview.Source,this)) throw new InvalidOperationException("请在当前账号重新预览。");
        using var db = new Api.Sqlite(database);
        var rollback = new List<(string Path,byte[] Before)>();
        try
        {
            db.Transaction(() => {
                if (Capture(db,preview.Sync).Stamp != preview.Snapshot) throw new InvalidOperationException("书架已变化，请重新预览。");
                foreach (var (kind, saved) in preview.Writes)
                {
                    session.ThrowIfCancellationRequested();
                    string key = kind == "favorite" ? saved.Card.Id.ToString() : Key(saved.Card);
                    Put(db, kind, key, Api.Codec.Write(saved));
                    if (kind != "history") continue;
                    Directory.CreateDirectory(progress);
                    string path = Path.Combine(progress, key+".json");
                    var before = File.Exists(path) ? File.ReadAllBytes(path) : null;
                    var state = before == null ? new JsonObject() : JsonNode.Parse(before).AsObject();
                    state["Page"] = saved.Page;
                    state["Furthest"] = saved.Furthest;
                    Replace(path, JsonSerializer.SerializeToUtf8Bytes(state));
                    rollback.Add((path,before));
                }
                Put(db, preview.Sync?SyncKind:LedgerKind, "exchange", JsonSerializer.SerializeToUtf8Bytes(preview.Ledger));
                session.ThrowIfCancellationRequested();
            });
        }
        catch
        {
            foreach (var (path,before) in rollback)
                if (before == null) File.Delete(path); else Replace(path,before);
            throw;
        }
    }

    static void Replace(string path, byte[] bytes)
    {
        string temp = path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try { File.WriteAllBytes(temp, bytes); File.Move(temp,path,true); }
        finally { File.Delete(temp); }
    }
}
