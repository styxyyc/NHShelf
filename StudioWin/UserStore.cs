using System.Security.Cryptography;
using System.Text;
using Api=NativeShelf.Core;

namespace Shelf;

internal sealed class UserStore : IDisposable
{
    readonly Api.Sqlite db;
    readonly string path;
    internal readonly VisitWriter Visits;
    static readonly byte[] Entropy="NHShelf.Native/account/v1"u8.ToArray();
    public UserStore(string root)
    {
        Directory.CreateDirectory(root);
        path=Path.Combine(root,"winui-v1.sqlite");
        db=new(path);
        Visits=new(path);
        db.Run("PRAGMA busy_timeout=3000");
        db.Run("PRAGMA secure_delete=ON");
        db.Run("CREATE TABLE IF NOT EXISTS accounts(id INTEGER PRIMARY KEY,name TEXT NOT NULL,secret BLOB NOT NULL,active INTEGER)");
        db.Run("CREATE TABLE IF NOT EXISTS shelf(owner INTEGER,kind TEXT,edition TEXT,data BLOB,PRIMARY KEY(owner,kind,edition))");
    }
    public List<Api.Account> Accounts=>db.Get("SELECT id,name FROM accounts ORDER BY active DESC,name",r=>new Api.Account((int)r.Number(),r.Text(1)));
    public int Active=>db.Get("SELECT id FROM accounts WHERE active=1",r=>(int)r.Number()).FirstOrDefault();
    public string Key(int id)
    {
        var blob=db.Get("SELECT secret FROM accounts WHERE id=?",r=>r.Bytes(),id).Single();
        var raw=ProtectedData.Unprotect(blob,Entropy,DataProtectionScope.CurrentUser);
        try{return Api.Catalog.NormalizeKey(Encoding.UTF8.GetString(raw));}
        finally{CryptographicOperations.ZeroMemory(raw);}
    }
    public void Remember(Api.Account account,string key)
    {
        var raw=Encoding.UTF8.GetBytes(Api.Catalog.NormalizeKey(key));
        try{
            var blob=ProtectedData.Protect(raw,Entropy,DataProtectionScope.CurrentUser);
            var test=ProtectedData.Unprotect(blob,Entropy,DataProtectionScope.CurrentUser);
            try{if(!CryptographicOperations.FixedTimeEquals(raw,test))throw new CryptographicException();}
            finally{CryptographicOperations.ZeroMemory(test);}
            db.Transaction(()=>{
                db.Run("UPDATE accounts SET active=0 WHERE active=1");
                db.Run("INSERT OR REPLACE INTO accounts VALUES(?,?,?,1)",account.Id,account.Username,blob);
            });
        }finally{CryptographicOperations.ZeroMemory(raw);}
    }
    public void Forget(int id)=>db.Run("DELETE FROM accounts WHERE id=?",id);
    public void Put<T>(int owner,string kind,string edition,T record)=>
        db.Run("INSERT OR REPLACE INTO shelf VALUES(?,?,?,?)",owner,kind,edition,Api.Codec.Write(record));
    public List<T> Read<T>(int owner,string kind){
        return db.Get("SELECT data FROM shelf WHERE owner=? AND kind=? ORDER BY rowid DESC",
            r=>Api.Codec.Read<T>(r.Bytes()),owner,kind);
    }
    public void Remove(int owner,string kind,string edition){
        db.Run("DELETE FROM shelf WHERE owner=? AND kind=? AND edition=?",owner,kind,edition);
    }
    // A committed deletion has no history row. A rollback (including process exit)
    // leaves the row in place, so its staged progress belongs back at the original path.
    internal void RecoverVisits(int owner,string folder){
        string pending=Path.Combine(folder,".removing");
        if(!Directory.Exists(pending))return;
        foreach(var file in Directory.EnumerateFiles(pending,"*.json")){
            string key=Path.GetFileNameWithoutExtension(file);
            string original=Path.Combine(folder,Path.GetFileName(file));
            if(db.Get("SELECT 1 FROM shelf WHERE owner=? AND kind='history' AND edition=?",r=>r.Number(),owner,key).Count>0){
                if(!File.Exists(original))File.Move(file,original);
            }else File.Delete(file);
        }
    }
    internal async Task RemoveVisitsAsync(int owner,string edition,string folder){
        await Visits.FlushAsync().ConfigureAwait(false);
        await Task.Run(()=>{
            using var db=new Api.Sqlite(path);
            db.Run("PRAGMA busy_timeout=3000");
            db.Run("PRAGMA secure_delete=ON");
            string pending=Path.Combine(folder,".removing");
            var staged=new List<(string File,string Temp)>();
            try{
                db.Transaction(()=>{
                    List<string> keys=edition!=null?[edition]:db.Get("SELECT edition FROM shelf WHERE owner=? AND kind='history' ORDER BY edition",r=>r.Text(),owner);
                    foreach(var key in keys){
                        if(key!=Path.GetFileName(key) || string.IsNullOrEmpty(key) || key.Contains(':'))throw new InvalidDataException("无效阅读记录");
                        var file=Path.Combine(folder,key+".json");
                        if(Directory.Exists(folder)){
                            Directory.CreateDirectory(pending);
                            var temp=Path.Combine(pending,key+".json");
                            try{File.Move(file,temp);staged.Add((file,temp));}
                            catch(FileNotFoundException){ /* A visit may have no per-book settings. */ }
                        }
                        db.Run("DELETE FROM shelf WHERE owner=? AND kind='history' AND edition=?",owner,key);
                    }
                });
            }catch{
                foreach(var entry in staged)File.Move(entry.Temp,entry.File);
                throw;
            }
            foreach(var entry in staged){
                try{File.Delete(entry.Temp);}
                catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){
                    System.Diagnostics.Trace.TraceWarning("Deferred progress cleanup until next profile load");
                }
            }
        }).ConfigureAwait(false);
    }
    public void Dispose(){
        Visits.Dispose();
        db.Dispose();
    }
}

internal record SavedBook(Api.Card Card,Api.Tag[] Labels,DateTimeOffset At,int Value=0,int Page=0,int Furthest=0,string LocalPath=null,string Edition=null)
{
    public static SavedBook From(Book b,int value=0)=>new(
        new(b.Id,b.Title,Thumbnail:b.FileName,NumPages:b.Pages,NumFavorites:b.Likes,TagIds:b.TagIds),
        b.Labels,DateTimeOffset.UtcNow,value,b.LastPage,b.Furthest,b.LocalPath,b.Edition);
}
