#nullable disable
namespace NativeShelf.Bookshelf;

using System.Runtime.InteropServices;
using System.Text;
sealed class Catalog:IDisposable{
 const string dll="winsqlite3";
 [DllImport(dll,CharSet=CharSet.Unicode)]static extern int sqlite3_open16(string path,out IntPtr conn);
 [DllImport(dll)]static extern int sqlite3_close(IntPtr c);
 [DllImport(dll)]static extern IntPtr sqlite3_errmsg16(IntPtr c);
 [DllImport(dll,CharSet=CharSet.Unicode)]static extern int sqlite3_prepare16_v2(IntPtr c,string sql,int len,out IntPtr stmt,IntPtr tail);
 [DllImport(dll,CharSet=CharSet.Unicode)]static extern int sqlite3_bind_text16(IntPtr s,int i,string val,int n,IntPtr destructor);
 [DllImport(dll)]static extern int sqlite3_step(IntPtr stmt);
 [DllImport(dll)]static extern IntPtr sqlite3_column_text16(IntPtr stmt,int i);
 [DllImport(dll)]static extern int sqlite3_finalize(IntPtr stmt);
 IntPtr handle;
 public static string PathFor(string root)=>Path.Combine(root,"shelf4.sqlite");
 public Catalog(string root){
  Check(sqlite3_open16(PathFor(root),out handle));
  try{
   Exec("PRAGMA busy_timeout=3000");
   Exec("CREATE TABLE IF NOT EXISTS settings(id INTEGER PRIMARY KEY,value TEXT)");
   Exec("CREATE TABLE IF NOT EXISTS books(id INTEGER PRIMARY KEY,value TEXT)");
   Exec("CREATE VIRTUAL TABLE IF NOT EXISTS lookup USING fts5(terms,tokenize='trigram')");
  }catch{Dispose();throw;}
 }
 public void Dispose(){if(handle!=IntPtr.Zero){sqlite3_close(handle);handle=IntPtr.Zero;}}
 void Check(int rc){if(rc!=0)throw new IOException("书库读写失败 "+Marshal.PtrToStringUni(sqlite3_errmsg16(handle)));}
 public List<string> Exec(string sql,params string[] values){
  Check(sqlite3_prepare16_v2(handle,sql,-1,out var stmt,IntPtr.Zero));
  try{
   for(int i=0;i<values.Length;i++)Check(sqlite3_bind_text16(stmt,i+1,values[i],values[i].Length*2,new IntPtr(-1)));
   List<string> rows=new();int rc;
   while((rc=sqlite3_step(stmt))==100)rows.Add(Marshal.PtrToStringUni(sqlite3_column_text16(stmt,0)));
   if(rc!=101)Check(rc);return rows;
  }finally{sqlite3_finalize(stmt);}
 }
}
partial class Library{
 readonly Dictionary<int,string> written=new();
 internal bool WithoutNativeState { get; private set; }
 public static Library Load(string home){
  Directory.CreateDirectory(home);
  if(File.Exists(Catalog.PathFor(home))){
   using var c=new Catalog(home);
   var json=c.Exec("SELECT value FROM settings WHERE id=1").FirstOrDefault();
   if(json!=null){
    var db=JsonSerializer.Deserialize<Library>(json)??throw new InvalidDataException();
    // 4.0 only writes settings row 1. Keep the exploration state independently
    // so that opening an older launcher cannot silently erase progress.
    var explore=c.Exec("SELECT value FROM settings WHERE id=2").FirstOrDefault();
    if(explore!=null)db.Explore=JsonSerializer.Deserialize<Discovery>(explore)??new();
    var reader=c.Exec("SELECT value FROM settings WHERE id=3").FirstOrDefault();
    db.WithoutNativeState=reader==null;
    if(reader!=null)db.ReaderState=JsonSerializer.Deserialize<ReadingState>(reader)??new();
    db.LoadAppearance(c);
    db.LoadNetworkPreferences(c,reader);
    db.LoadTracking(c);
    db.PreserveExistingQueue();
    db.Explore.Observe(db);
    foreach(var row in c.Exec("SELECT value FROM books")){
     var m=JsonSerializer.Deserialize<Manga>(row);db.Items[m.Id]=m;db.written[m.Id]=row;
    }
    return db;
   }
  }
  var legacy=Legacy(home);legacy.PreserveExistingQueue();legacy.Save(home);return legacy;
 }
 public void SaveExplore(string home){
  Explore.Observe(this);
  using var c=new Catalog(home);
  c.Exec("INSERT OR REPLACE INTO settings VALUES(2,?)",JsonSerializer.Serialize(Explore));
 }
 public void Save(string home)=>Commit(home,null);
 public void SaveChanges(string home,IEnumerable<int> touched)=>Commit(home,touched.Distinct().ToArray());
 void Commit(string home,int[] touched){
  Explore.Observe(this);
  Directory.CreateDirectory(home);
  using var c=new Catalog(home);
  var items=Items;
  string settings;
  var explore=Explore;
  var reader=ReaderState;
  reader.QueueStamp=QueueStamp();
  var tracking=Tracking;
  try{Items=[];Explore=null;ReaderState=null;Tracking=null;settings=JsonSerializer.Serialize(this);}finally{Items=items;Explore=explore;ReaderState=reader;Tracking=tracking;}
  var next=new Dictionary<int,string>(touched?.Length??items.Count);
  var removed=touched==null?written.Keys.Except(items.Keys).ToArray():touched.Where(id=>!items.ContainsKey(id)).ToArray();
  c.Exec("BEGIN IMMEDIATE");
  c.Exec("INSERT OR REPLACE INTO settings VALUES(1,?)",settings);
  c.Exec("INSERT OR REPLACE INTO settings VALUES(2,?)",JsonSerializer.Serialize(Explore));
  WriteReader(c);
  if(touched==null)WriteAppearance(c);
  bool updateTracking=touched==null||WithoutTracking||WithoutChoices;
  if(updateTracking)WriteTracking(c);
  foreach(var id in removed){
   c.Exec("DELETE FROM books WHERE id=?",id.ToString());c.Exec("DELETE FROM lookup WHERE rowid=?",id.ToString());
  }
  IEnumerable<KeyValuePair<int,Manga>> changes=touched==null?items:touched.Where(items.ContainsKey).Select(id=>new KeyValuePair<int,Manga>(id,items[id]));
  foreach(var (id,m) in changes){
   var json=JsonSerializer.Serialize(m);
   if(written.TryGetValue(id,out var previous)&&previous==json)continue;
   next[id]=json;var k=id.ToString();
   c.Exec("INSERT OR REPLACE INTO books VALUES(?,?)",k,json);
   c.Exec("INSERT OR REPLACE INTO lookup(rowid,terms) VALUES(?,?)",k,string.Join(" ",k,m.Title,m.JP,string.Join(" ",m.Tags.Values.SelectMany(x=>x))));
  }
  c.Exec("COMMIT");if(updateTracking)TrackingCommitted();foreach(var id in removed)written.Remove(id);foreach(var x in next)written[x.Key]=x.Value;
 }
 public HashSet<int> SearchIndex(string home,string text){
  var parts=text.Split(' ',StringSplitOptions.RemoveEmptyEntries).Select(x=>x.TrimStart('#')).Where(x=>x.EnumerateRunes().Count()>=3).ToArray();
  if(parts.Length==0||parts.Length>32||text.Length>1024)return null;
  using var c=new Catalog(home);
  var expr=string.Join(" AND ",parts.Select(p=>"\""+p.Replace("\"","\"\"")+"\""));
  return c.Exec("SELECT rowid FROM lookup WHERE lookup MATCH ?",expr).Select(int.Parse).ToHashSet();
 }
 public void Snapshot(string home,string name){
  Save(home);
  WriteSnapshot(home,name);
 }
 // Preserve the source library before issuing the first write of reader settings.
 internal void WriteSnapshot(string home,string name){
  var dir=Directory.CreateDirectory(Path.Combine(home,"backups")).FullName;
  var path=Path.Combine(dir,DateTime.Now.ToString("yyyyMMdd-HHmmss-fff")+"-"+name+".json");
  File.WriteAllBytes(path+".tmp",JsonSerializer.SerializeToUtf8Bytes(this));File.Move(path+".tmp",path);
  foreach(var f in Directory.GetFiles(dir,"*-auto.json").OrderDescending().Skip(7))File.Delete(f);
 }
 public static Library RestoreBackup(string root,string path){
  var current=Load(root);var backup=JsonSerializer.Deserialize<Library>(File.ReadAllBytes(path))??throw new InvalidDataException();
  if(backup.Items==null||backup.Favorites==null||backup.Queue==null||backup.Items.Any(p=>p.Value.Id!=p.Key))throw new InvalidDataException();
  backup.Tracking??=new();backup.Tracking.Normalize();
  backup.PreserveExistingQueue();
  current.Snapshot(root,"before-restore");
  foreach(var id in current.Items.Keys)backup.written[id]="";
  backup.Save(root);return backup;
 }
}
