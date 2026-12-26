#nullable disable
namespace NativeShelf.Bookshelf;

using System.IO.Compression;
partial class Engine{
 public static string Filename(Library db,int id,string fallback){
  if(db.SmartNames)return QueueFiles.Smart(db.Folder,id,db.NameFor(id,fallback));
  string pattern=db.FilenamePattern;
  if(!pattern.Contains("{id}"))pattern="{id} - "+pattern;
  // Keep a stable prefix for scans by older releases.
  if(!pattern.StartsWith("{id} - "))pattern="{id} - "+pattern.Replace("{id}","").Trim(' ','-');
  string title=db.Item(id).Title==""?fallback:db.Item(id).Name();
  var name=pattern.Replace("{id}",id.ToString()).Replace("{artist}",db.Item(id).Tag("artist")).Replace("{title}",title);
  name=string.Concat(name.Select(c=>Path.GetInvalidFileNameChars().Contains(c)?'_':c).Take(150)).TrimEnd(' ','.');
  if(name.Length>0&&char.IsHighSurrogate(name[^1]))name=name[..^1];
  return Path.Combine(db.Folder,name+".cbz");
 }
 public static int VerifyArchive(string file,int expected,CancellationToken ct){
  try{return Packages.Verify(file,expected,ct,bytes=>Format(bytes)!=null);}
  catch(UserError ex){throw new InvalidDataException(ex.Message,ex);}
 }
}
internal partial class Shelf{
 string eta="";
 HashSet<int> runningBatch;
 void AutoStart(){
  if(!db.AutoResume||db.ResumeMode==""||db.Queue.Count==0||QueueBusy)return;
  bool individual=db.ResumeMode is "single" or "one-pagewise";
  bool byPage=db.ResumeMode is "pages" or "one-pagewise";
  if(!byPage&&key==""){Note("需要有效的 API Key 才能继续下载。");return;}
  if(individual&&!db.Queue.Contains(db.ResumeId))return;
  DownloadBooks(individual?db.ResumeId:null,byPage?"":key);
 }
 void PrioritizeWaiting(int id){
  if(db.Queue.Contains(id))Priority(id);
 }
 void Priority(int id){
  if(files.ContainsKey(id)||id==active)return;
  db.Pick.Remove(id);db.MoveInQueue(id,active>0&&db.Queue.FirstOrDefault()==active?1:0);
  runningBatch?.Add(id);SaveChanges();if(view==4)Render();else{Nav();nativeList?.AvailabilityChanged(id);}Note("已优先排队 #"+id);
 }
 void DragLine(FrameworkElement row,int id){
  Point? start=null;
  row.AllowDrop=true;
  row.PreviewMouseLeftButtonDown+=(_,e)=>start=CanDragFrom(e.OriginalSource as DependencyObject,row)?e.GetPosition(row):null;
  row.PreviewMouseLeftButtonUp+=(_,_)=>start=null;
  row.PreviewMouseMove+=(_,e)=>{
   if(e.LeftButton!=MouseButtonState.Pressed||start==null||id==active||(e.GetPosition(row)-start.Value).Length<9)return;
   start=null;DragDrop.DoDragDrop(row,new DataObject("shelf-id",id),DragDropEffects.Move);
  };
  row.Drop+=(_,e)=>{
   if(e.Data.GetData("shelf-id") is not int source||source==active||id==active||!db.Queue.Contains(source))return;
   int index=db.Queue.IndexOf(id);if(index<0||source==id)return;db.MoveInQueue(source,index);Save();Render();
  };
 }
 void VerifyFiles(){
  var list=files.ToArray();_=Run(Work.Verify,async ct=>{
   var errors=new List<int>();int n=0;
   foreach(var (id,path) in list){
    ct.ThrowIfCancellationRequested();Note($"正在校验 {++n} / {list.Length}");
    int expected=db.Item(id).Pages;
    try{await Task.Run(()=>Engine.VerifyArchive(path,expected,ct),ct);}
    catch(Exception e)when(e is not OperationCanceledException){errors.Add(id);}
   }
   string Label(int id)=>LocalBooks.Independent(id)?Path.GetFileName(files.GetValueOrDefault(id))??db.Item(id).Name():"#"+id;
   return errors.Count==0?$"{n} 本文件校验通过":$"{errors.Count} 本校验异常  "+string.Join("、",errors.Take(5).Select(Label))+(errors.Count>5?"…":"");
  });
 }
}
