using System.Runtime.InteropServices;

namespace NativeShelf.Core;

// Use the inbox Windows SQLite library, UTF-16 bindings and transient copies of all parameters.
internal sealed class Sqlite : IDisposable
{
    const string Dll = "winsqlite3.dll";
    [DllImport(Dll, ExactSpelling = true, CharSet = CharSet.Unicode)] static extern int sqlite3_open16(string name, out nint db);
    [DllImport(Dll, ExactSpelling = true)] static extern int sqlite3_open_v2([MarshalAs(UnmanagedType.LPUTF8Str)] string name, out nint db, int flags, nint vfs);
    [DllImport(Dll, ExactSpelling = true)] static extern int sqlite3_db_readonly(nint db, [MarshalAs(UnmanagedType.LPUTF8Str)] string name);
    [DllImport(Dll, ExactSpelling = true)] static extern int sqlite3_close(nint db);
    [DllImport(Dll, ExactSpelling = true, CharSet = CharSet.Unicode)] static extern int sqlite3_prepare16_v2(nint db, string sql, int length, out nint stmt, nint tail);
    [DllImport(Dll, ExactSpelling = true, CharSet = CharSet.Unicode)] static extern int sqlite3_bind_text16(nint stmt, int index, string val, int size, nint lifetime);
    [DllImport(Dll, ExactSpelling = true)] static extern int sqlite3_bind_int64(nint stmt, int index, long val);
    [DllImport(Dll, ExactSpelling = true)] static extern int sqlite3_bind_blob(nint stmt, int index, byte[] bytes, int size, nint lifetime);
    [DllImport(Dll, ExactSpelling = true)] static extern int sqlite3_bind_null(nint stmt, int index);
    [DllImport(Dll, ExactSpelling = true)] static extern int sqlite3_step(nint stmt);
    [DllImport(Dll, ExactSpelling = true)] static extern nint sqlite3_column_text16(nint stmt, int col);
    [DllImport(Dll, ExactSpelling = true)] static extern long sqlite3_column_int64(nint stmt, int col);
    [DllImport(Dll, ExactSpelling = true)] static extern nint sqlite3_column_blob(nint stmt, int col);
    [DllImport(Dll, ExactSpelling = true)] static extern int sqlite3_column_bytes(nint stmt, int col);
    [DllImport(Dll, ExactSpelling = true)] static extern int sqlite3_finalize(nint stmt);
    nint db;
    readonly object sync = new();
    public Sqlite(string path, bool readOnly = false)
    {
        try
        {
            if (readOnly)
            {
                Check(sqlite3_open_v2(path, out db, 1 /* SQLITE_OPEN_READONLY */, 0));
                if (sqlite3_db_readonly(db, "main") != 1) throw new IOException("书库未以只读方式打开。");
                Run("PRAGMA query_only=ON");
                Run("PRAGMA busy_timeout=2500");
            }
            else Check(sqlite3_open16(path, out db));
        }
        catch { Dispose(); throw; }
    }
    static void Check(int result)
    {
        if (result != 0) throw new IOException("SQLite error " + result);
    }
    public readonly struct Row(nint stmt)
    {
        public string? Text(int col = 0) => Marshal.PtrToStringUni(sqlite3_column_text16(stmt, col));
        public long Number(int col = 0) => sqlite3_column_int64(stmt, col);
        public byte[] Bytes(int col = 0)
        {
            var ptr = sqlite3_column_blob(stmt, col);
            var data = new byte[sqlite3_column_bytes(stmt, col)];
            if (data.Length != 0) Marshal.Copy(ptr, data, 0, data.Length);
            return data;
        }
    }
    public List<T> Get<T>(string sql, Func<Row, T> read, params object?[] values)
    {
        lock (sync)
        {
            ObjectDisposedException.ThrowIf(db == 0, this);
            Check(sqlite3_prepare16_v2(db, sql, -1, out var stmt, 0));
            try
            {
                for (int i = 0; i < values.Length; i++)
                {
                    int k = i + 1;
                    Check(values[i] switch
                    {
                        null => sqlite3_bind_null(stmt, k),
                        int number => sqlite3_bind_int64(stmt, k, number),
                        long number => sqlite3_bind_int64(stmt, k, number),
                        byte[] bytes => sqlite3_bind_blob(stmt, k, bytes, bytes.Length, -1),
                        string text => sqlite3_bind_text16(stmt, k, text, checked(text.Length * 2), -1),
                        _ => throw new InvalidOperationException("Unrecognized SQLite parameter")
                    });
                }
                List<T> rows = [];
                int rc;
                while ((rc = sqlite3_step(stmt)) == 100) rows.Add(read(new(stmt)));
                if (rc != 101) Check(rc);
                return rows;
            }
            finally { sqlite3_finalize(stmt); }
        }
    }
    public void Run(string sql, params object?[] args) => Get(sql, _ => 0, args);
    public void Transaction(Action task)
    {
        lock (sync)
        {
            Run("BEGIN IMMEDIATE");
            try { task(); Run("COMMIT"); }
            catch { Run("ROLLBACK"); throw; }
        }
    }
    public void Dispose()
    {
        lock (sync) if (db != 0) { sqlite3_close(db); db = 0; }
    }
}
