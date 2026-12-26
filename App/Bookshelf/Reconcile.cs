#nullable disable
namespace NativeShelf.Bookshelf;

internal partial class Shelf{
 static IEnumerable<string> ImageRefs(Manga m)=>m.Thumbs.Append(m.Cover).Where(p=>Regex.IsMatch(p,@"^galleries/\d+/[\w.-]+$"));
 string MediaPrefix(string path)=>path.Split('/')[1]+"-";
 int Reconcile(List<int> ordered,HashSet<int> before,int displayed=0,int edited=0){
  db.Explore.Collected.UnionWith(before);
  var removed=before.Except(ordered).ToArray();
  if(removed.Length>0&&edited==0){paint.Cancel();if(displayed==0&&!InDrawer)detail.Cancel();}
  foreach(var id in removed){
   bool reviewed=db.Explore.KeepDisplayed(id);
   db.Retired.Add(id);
   if(!db.Items.TryGetValue(id,out var m))continue;
   foreach(string path in ImageRefs(m))db.PendingImages.Add(MediaPrefix(path));
   // Keep the open gallery's metadata and preview controls intact. It
   // leaves Favorites immediately and is no longer a background cache target.
   if(reviewed||files.ContainsKey(id)||db.ReaderState.Opened.ContainsKey(id)||displayed==id||db.ReaderState.Later.ContainsKey(id)||db.Visits.Any(v=>v.Id==id)||db.Queue.Contains(id)||db.Pick.Contains(id)||db.Groups.Values.Any(g=>g.Contains(id)))continue;
   db.Items.Remove(id);
  }
  db.Retired.ExceptWith(ordered);
  db.Favorites=ordered;
  db.CursorState=null;
  if(removed.Length>0){
   found=found.Except(removed).ToArray();
   var used=db.Items.Values.SelectMany(m=>m.TagIds).ToHashSet();
   foreach(var label in db.Labels.Keys.Where(x=>!used.Contains(x)).ToList())db.Labels.Remove(label);
  }
  // Commit the complete list before pruning files. A failed save leaves all files intact.
  if(edited>0){dirtyBooks.Add(edited);SaveChanges();}else Save();
  if(db.PendingImages.Count==0)return removed.Length;
  var keep=db.Items.Values.Where(m=>m.Id!=displayed).SelectMany(ImageRefs).Select(MediaPrefix).ToHashSet();
  db.PendingImages.ExceptWith(keep);
  if(db.PendingImages.Count==0)return removed.Length;
  engine.DropImages(db.PendingImages);
  var folder=Path.Combine(home,"thumbs");
  if(Directory.Exists(folder)&&!File.GetAttributes(folder).HasFlag(FileAttributes.ReparsePoint)){
   var failed=new HashSet<string>();
   var prefix=db.PendingImages.Count==1?db.PendingImages.First():"";
   string pattern=Regex.IsMatch(prefix,@"^[0-9]+-$")?prefix+"*":"*";
   foreach(var file in Directory.EnumerateFiles(folder,pattern)){
    var match=Regex.Match(Path.GetFileName(file),@"^(\d+-)(?:cover|thumb|\d+t?)\.(?:webp|png|jpe?g|gif|avif)(?:\.webp)?(?:\.tmp|\.repair)?$",RegexOptions.IgnoreCase);
    if(!match.Success||!db.PendingImages.Contains(match.Groups[1].Value))continue;
    try{File.Delete(file);}catch(Exception ex)when(ex is IOException or UnauthorizedAccessException){failed.Add(match.Groups[1].Value);}
   }
   db.PendingImages=failed;
  }else if(!Directory.Exists(folder))db.PendingImages.Clear();
  return removed.Length;
 }
}
