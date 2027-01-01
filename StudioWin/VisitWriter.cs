using Api=NativeShelf.Core;
namespace Shelf;

// One connection and one ordered stream per store. The UI connection never owns a busy writer lock.
internal sealed class VisitWriter(string path) : IDisposable
{
    readonly Dictionary<(int Owner,string Edition),SavedBook> pending=[];
    readonly object gate=new();
    Api.Sqlite connection;
    Task worker;
    public event Action<int> Failed;

    Api.Sqlite Connection{
        get{
            if(connection==null){
                connection=new(path);
                connection.Run("PRAGMA busy_timeout=3000");
                connection.Run("PRAGMA secure_delete=ON");
            }
            return connection;
        }
    }

    public void Queue(int owner,SavedBook book){
        lock(gate){
            pending[(owner,book.Edition)]=book;
            worker??=Task.Run(Drain);
        }
    }
    void Drain(){
        while(true){
            KeyValuePair<(int Owner,string Edition),SavedBook> item;
            lock(gate){
                if(pending.Count==0){worker=null;return;}
                item=pending.First();
                pending.Remove(item.Key);
            }
            try{
                Connection.Run("INSERT OR REPLACE INTO shelf VALUES(?,?,?,?)",item.Key.Owner,
                    "history",item.Key.Edition,Api.Codec.Write(item.Value));
            }catch(IOException){
                lock(gate){
                    pending.TryAdd(item.Key,item.Value);
                    worker=null;
                }
                Failed?.Invoke(item.Key.Owner);
                return;
            }
        }
    }
    public async Task FlushAsync(){
        Task active;
        lock(gate){
            if(worker==null && pending.Count>0)worker=Task.Run(Drain);
            active=worker;
        }
        while(active!=null){
            await active.ConfigureAwait(false);
            lock(gate)active=worker;
        }
        lock(gate){
            if(pending.Count>0)throw new IOException("历史记录尚未保存，请检查磁盘或数据库占用后重试");
        }
    }
    public void Dispose()=>connection?.Dispose();
}
