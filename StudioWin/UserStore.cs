using System.Security.Cryptography;
using System.Text;
using Api=NativeShelf.Core;

namespace Shelf;

internal sealed class UserStore : IDisposable
{
    readonly Api.Sqlite db;
    static readonly byte[] Entropy="NHShelf.Native/account/v1"u8.ToArray();
    public UserStore(string root)
    {
        Directory.CreateDirectory(root);
        db=new(Path.Combine(root,"winui-v1.sqlite"));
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
    readonly Dictionary<(int Owner,string Edition),SavedBook> visits=new();
    Task writing=Task.CompletedTask;
    bool draining;
    public event Action<int> HistoryWriteFailed;
    public void QueueVisit(int owner,SavedBook visit){
        lock(visits){
            visits[(owner,visit.Edition)]=visit;
            if(draining)return;
            draining=true;
            writing=Task.Run(DrainVisits);
        }
    }
    void DrainVisits(){
        while(true){
            KeyValuePair<(int Owner,string Edition),SavedBook> item;
            lock(visits){
                if(visits.Count==0){draining=false;return;}
                item=visits.First();
                visits.Remove(item.Key);
            }
            try{Put(item.Key.Owner,"history",item.Key.Edition,item.Value);}
            catch(IOException){HistoryWriteFailed?.Invoke(item.Key.Owner);}
        }
    }
    // No UI dispatch is needed by the writer. Finish older saves before restoring or deleting history.
    public List<T> Read<T>(int owner,string kind){
        if(kind=="history")writing.GetAwaiter().GetResult();
        return db.Get("SELECT data FROM shelf WHERE owner=? AND kind=? ORDER BY rowid DESC",
            r=>Api.Codec.Read<T>(r.Bytes()),owner,kind);
    }
    public void Remove(int owner,string kind,string edition){
        if(kind=="history")writing.GetAwaiter().GetResult();
        db.Run("DELETE FROM shelf WHERE owner=? AND kind=? AND edition=?",owner,kind,edition);
    }
    public void Dispose(){
        try{writing.GetAwaiter().GetResult();}
        finally{db.Dispose();}
    }
}

internal record SavedBook(Api.Card Card,Api.Tag[] Labels,DateTimeOffset At,int Value=0,int Page=0,int Furthest=0,string LocalPath=null,string Edition=null)
{
    public static SavedBook From(Book b,int value=0)=>new(
        new(b.Id,b.Title,Thumbnail:b.FileName,NumPages:b.Pages,NumFavorites:b.Likes,TagIds:b.TagIds),
        b.Labels,DateTimeOffset.UtcNow,value,b.LastPage,b.Furthest,b.LocalPath,b.Edition);
}
