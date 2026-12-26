namespace NativeShelf.Core;

// Only expendable network responses live here. No account, queue, reading
// progress, favorites or bookmarks are owned by this database.
internal sealed class ResponseCache : ICache, IDisposable
{
    readonly Sqlite sql;
    public ResponseCache(string root)
    {
        Directory.CreateDirectory(root);
        sql = new(Path.Combine(root, "responses.sqlite"));
        try
        {
            sql.Run("PRAGMA busy_timeout=3000");
            sql.Run("PRAGMA secure_delete=ON");
            sql.Run("CREATE TABLE IF NOT EXISTS responses(scope TEXT NOT NULL,path TEXT NOT NULL,stamp INTEGER NOT NULL,body BLOB NOT NULL,PRIMARY KEY(scope,path))");
            sql.Run("CREATE INDEX IF NOT EXISTS response_age ON responses(stamp)");
        }
        catch { sql.Dispose(); throw; }
    }

    public CacheItem? Load(string scope, string path) => sql.Get("SELECT stamp,body FROM responses WHERE scope=? AND path=?",
        r => new CacheItem(DateTimeOffset.FromUnixTimeMilliseconds(r.Number()), r.Bytes(1)), scope, path).FirstOrDefault();
    public void Save(string scope, string path, byte[] body) => sql.Transaction(() =>
    {
        sql.Run("INSERT OR REPLACE INTO responses VALUES(?,?,?,?)", scope, path, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), body);
        sql.Run("DELETE FROM responses WHERE rowid IN (SELECT rowid FROM responses ORDER BY stamp DESC LIMIT -1 OFFSET 1200)");
    });
    public void Invalidate(string scope, string prefix) => sql.Run("DELETE FROM responses WHERE scope=? AND substr(path,1,length(?))=?", scope, prefix, prefix);
    public void ClearAccount() => sql.Run("DELETE FROM responses WHERE scope<>'public'");
    public void Clear() => sql.Run("DELETE FROM responses");
    public void Dispose() => sql.Dispose();
}
