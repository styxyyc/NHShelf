using System.Security.Cryptography;
using System.Text;

namespace NativeShelf.Core;

internal sealed class LocalLibrary : ILibrary
{
    readonly Sqlite sql;
    public string Root { get; }
    public Preferences Settings { get; }
    static long Now => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    static readonly byte[] Entropy = "NHShelf.Native/account/v1"u8.ToArray();
    public LocalLibrary(string directory)
    {
        Root = Path.GetFullPath(directory);
        Directory.CreateDirectory(Root);
        sql = new(Path.Combine(Root, "native-v1.sqlite"));
        try
        {
            sql.Run("PRAGMA busy_timeout=3000");
            sql.Run("PRAGMA journal_mode=WAL");
            sql.Run("PRAGMA secure_delete=ON");
            if (sql.Get("PRAGMA user_version", r => r.Number()).Single() > 1) throw new UserError("独立版数据库版本较新，请使用更新的客户端。");
            sql.Transaction(() =>
            {
                sql.Run("CREATE TABLE IF NOT EXISTS config(name TEXT PRIMARY KEY,data BLOB NOT NULL)");
                sql.Run("CREATE TABLE IF NOT EXISTS responses(scope TEXT NOT NULL,path TEXT NOT NULL,stamp INTEGER NOT NULL,body BLOB NOT NULL,PRIMARY KEY(scope,path))");
                sql.Run("CREATE INDEX IF NOT EXISTS response_age ON responses(stamp)");
                sql.Run("CREATE TABLE IF NOT EXISTS records(id INTEGER PRIMARY KEY,card BLOB NOT NULL,terms TEXT NOT NULL,page INTEGER DEFAULT 0,visited INTEGER DEFAULT 0,saved INTEGER DEFAULT 0,file TEXT,downloaded INTEGER DEFAULT 0)");
                foreach (var field in new[] { "visited", "saved", "downloaded" })
                    sql.Run($"CREATE INDEX IF NOT EXISTS by_{field} ON records({field} DESC)");
                sql.Run("CREATE TABLE IF NOT EXISTS labels(id INTEGER PRIMARY KEY,words TEXT NOT NULL,stamp INTEGER NOT NULL)");
                sql.Run("CREATE TABLE IF NOT EXISTS searches(term TEXT PRIMARY KEY,stamp INTEGER NOT NULL)");
                sql.Run("PRAGMA user_version=1");
            });
            var config = Config("preferences");
            try { Settings = config == null ? new() : Codec.Read<Preferences>(config); }
            catch (JsonException) { Settings = new(); }
            if (!Enum.IsDefined(Settings.Mode)) Settings.Mode = ReadingMode.Single;
            Settings.DiskMB = Math.Clamp(Settings.DiskMB, 128, 8192);
            if (string.IsNullOrWhiteSpace(Settings.DownloadFolder)) Settings.DownloadFolder = Path.Combine(Root, "Downloads");
        }
        catch { sql.Dispose(); throw; }
    }
    byte[]? Config(string name) => sql.Get("SELECT data FROM config WHERE name=?", r => r.Bytes(), name).FirstOrDefault();
    public void SaveSettings() => sql.Run("INSERT OR REPLACE INTO config VALUES('preferences',?)", Codec.Write(Settings));
    public void SetKey(string? key)
    {
        byte[]? protectedBytes = null;
        if (key != null)
        {
            byte[] source = Encoding.UTF8.GetBytes(Catalog.NormalizeKey(key));
            try
            {
                protectedBytes = ProtectedData.Protect(source, Entropy, DataProtectionScope.CurrentUser);
                var confirm = ProtectedData.Unprotect(protectedBytes, Entropy, DataProtectionScope.CurrentUser);
                try { if (!CryptographicOperations.FixedTimeEquals(source, confirm)) throw new CryptographicException(); }
                finally { CryptographicOperations.ZeroMemory(confirm); }
            }
            finally { CryptographicOperations.ZeroMemory(source); }
        }
        sql.Transaction(() =>
        {
            sql.Run("DELETE FROM responses WHERE scope<>'public'");
            if (protectedBytes == null) sql.Run("DELETE FROM config WHERE name='account'");
            else sql.Run("INSERT OR REPLACE INTO config VALUES('account',?)", protectedBytes);
        });
    }
    public string? ReadKey()
    {
        var secret = Config("account");
        if (secret == null) return null;
        var raw = ProtectedData.Unprotect(secret, Entropy, DataProtectionScope.CurrentUser);
        try { return Catalog.NormalizeKey(Encoding.UTF8.GetString(raw)); }
        finally { CryptographicOperations.ZeroMemory(raw); }
    }
    public CacheItem? Load(string scope, string path) => sql.Get("SELECT stamp,body FROM responses WHERE scope=? AND path=?",
        r => new CacheItem(DateTimeOffset.FromUnixTimeMilliseconds(r.Number()), r.Bytes(1)), scope, path).FirstOrDefault();
    public void Save(string scope, string path, byte[] body)
    {
        Book? book = null;
        if (Regex.IsMatch(path, @"^galleries/\d+\?include=")) book = Codec.Read<Book>(body);
        sql.Transaction(() =>
        {
            sql.Run("INSERT OR REPLACE INTO responses VALUES(?,?,?,?)", scope, path, Now, body);
            if (book != null)
                sql.Run("INSERT OR REPLACE INTO labels VALUES(?,?,?)", book.Id, string.Join(" ", book.Tags.Select(t => t.Type + ":" + t.Name)).ToLowerInvariant(), Now);
            sql.Run("DELETE FROM responses WHERE rowid IN (SELECT rowid FROM responses ORDER BY stamp DESC LIMIT -1 OFFSET 1200)");
            sql.Run("DELETE FROM labels WHERE id NOT IN (SELECT id FROM records) AND stamp<?", Now - 30L * 86400000);
        });
    }
    public void Invalidate(string scope, string prefix) => sql.Run("DELETE FROM responses WHERE scope=? AND substr(path,1,length(?))=?", scope, prefix, prefix);
    public void ClearCache() => sql.Transaction(() => { sql.Run("DELETE FROM responses"); sql.Run("DELETE FROM labels WHERE id NOT IN (SELECT id FROM records)"); });
    public Entry? Find(int id) => sql.Get("SELECT card,page,visited,saved,file,downloaded FROM records WHERE id=?",
        r => new Entry(Codec.Read<Card>(r.Bytes()), (int)r.Number(1), r.Number(2), r.Number(3), r.Text(4), r.Number(5)), id).FirstOrDefault();
    void Record(Card card, string update, params object?[] values)
    {
        sql.Transaction(() =>
        {
            string terms = ("#" + card.Id + " " + card.Title + " " + card.JapaneseTitle).ToLowerInvariant();
            sql.Run("INSERT OR IGNORE INTO records(id,card,terms) VALUES(?,?,?)", card.Id, Codec.Write(card), terms);
            sql.Run("UPDATE records SET card=?,terms=?," + update + " WHERE id=?", [Codec.Write(card), terms, .. values, card.Id]);
            sql.Run("DELETE FROM records WHERE id=? AND saved=0 AND visited=0 AND downloaded=0", card.Id);
        });
    }
    public void Visit(Card card, int page) => Record(card, "page=?,visited=?", Math.Clamp(page, 1, Math.Max(1, card.NumPages)), Now);
    public void Mark(Card card, bool saved) => Record(card, "saved=?", saved ? Now : 0L);
    public void Downloaded(Card card, string file) => Record(card, "file=?,downloaded=?", file, Now);
    public Listing Local(Route route)
    {
        var column = route.Area switch { Area.History => "visited", Area.Downloads => "downloaded", Area.Saved => "saved", _ => throw new ArgumentException(nameof(route)) };
        var from = $" FROM records r LEFT JOIN labels t ON r.id=t.id WHERE r.{column}>0 AND instr(r.terms||' '||ifnull(t.words,''),?)>0";
        string term = route.Query.ToLowerInvariant().Trim();
        var count = (int)sql.Get("SELECT count(*)" + from, r => r.Number(), term).Single();
        var cards = sql.Get("SELECT r.card" + from + $" ORDER BY r.{column} DESC,r.id DESC LIMIT 48 OFFSET ?", r => Codec.Read<Card>(r.Bytes()), term, Math.Max(route.Page - 1, 0) * 48L);
        return new(cards.ToArray(), (count + 47) / 48, count);
    }
    public IReadOnlyList<string> Recent() => sql.Get("SELECT term FROM searches ORDER BY stamp DESC, rowid DESC LIMIT 12", r => r.Text()!);
    public void Remember(string query)
    {
        if (string.IsNullOrWhiteSpace(query)) return;
        sql.Transaction(() =>
        {
            sql.Run("INSERT OR REPLACE INTO searches VALUES(?,?)", query.Trim(), Now);
            sql.Run("DELETE FROM searches WHERE rowid IN (SELECT rowid FROM searches ORDER BY stamp DESC,rowid DESC LIMIT -1 OFFSET 12)");
        });
    }
    public void ForgetHistory() => sql.Transaction(() =>
    {
        sql.Run("DELETE FROM searches");
        sql.Run("UPDATE records SET visited=0,page=0");
        sql.Run("DELETE FROM records WHERE saved=0 AND downloaded=0");
    });
    public void Dispose() => sql.Dispose();
}
