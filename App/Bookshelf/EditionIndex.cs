#nullable disable
namespace NativeShelf.Bookshelf;

using System.Runtime.CompilerServices;

partial class Library{
 EditionIndex editions;
 internal EditionIndex Editions=>editions??=new(this);
}

// These snapshots are only for inspecting a decision locally, not new likes,
// negative training data or additional items in the user's library.
sealed record EditionSkip(DateTimeOffset At,Manga Candidate,int Reference,string ReferenceTitle,string Source,string Reason){
 // Keep large preview arrays and subsequent edits to details out of the log.
 internal static Manga Summary(Manga b)=>new(){Id=b.Id,Title=b.Title,JP=b.JP,Pretty=b.Pretty,Cover=b.Cover,Tags=b.Tags,TagIds=b.TagIds,Pages=b.Pages,Likes=b.Likes,Date=b.Date};
}

sealed class EditionIndex(Library db){
 Discovery Settings=>db.Explore;
 internal readonly EditionImages Images=new();
 readonly ConditionalWeakTable<Manga,Cached> keys=new();
 readonly Dictionary<string,List<EditionKey>> table=new();
 readonly List<EditionKey> anchors=[];
 readonly HashSet<int> favorites=[];
 readonly record struct Signature(string Primary,string Jp,string Pretty,int Pages,string Cover,string[] Thumbs,string[] Artists,string[] Groups,string[] Circles);
 sealed record Cached(Signature Signature,EditionKey Value);
 public EditionKey Key(Manga m){
  var sig=new Signature(m.Title,m.JP,m.Pretty,m.Pages,m.Cover,m.Thumbs,m.Tags.GetValueOrDefault("artist"),m.Tags.GetValueOrDefault("group"),m.Tags.GetValueOrDefault("circle"));
  if(keys.TryGetValue(m,out var item)&&sig==item.Signature)return item.Value;
  var value=new EditionKey(m);keys.AddOrUpdate(m,new(sig,value));return value;
 }
 static IEnumerable<string> Links(EditionKey m){
  if(m.Media!="")yield return "m:"+m.Media;
  foreach(string token in m.Titles)yield return "t:"+token;
  foreach(string id in m.Creators.Union(m.Bylines))yield return "a:"+id;
  foreach(string id in m.Circles)yield return "g:"+id;
 }
 int labelCount=-1;
 public void Refresh(){
  Settings.Observe(db);
  if(!Settings.FilterEditions)return;
  favorites.Clear();favorites.UnionWith(db.Favorites);
  var ids=db.Favorites.Concat(Settings.OtherEditions.Keys).Concat(Settings.Collected).Distinct().Where(db.Items.ContainsKey);
  // An earlier list may have given us only numeric tag IDs. Revisit the
  // reference once the current public batch has resolved those IDs.
  bool learned=labelCount!=db.Labels.Count;labelCount=db.Labels.Count;
  var list=new List<EditionKey>(favorites.Count);
  foreach(var id in ids){
   var b=db.Items[id];
   if((learned||!keys.TryGetValue(b,out _))&&b.TagIds.Length>0&&b.Thumbs.Length==0){
    foreach(var tag in b.TagIds){
     if(!db.Labels.TryGetValue(tag,out var v)||v.Type is not ("artist" or "group" or "circle" or "parody" or "character"))continue;
     var old=b.Tags.GetValueOrDefault(v.Type,[]);
     // An in-flight collection query or ranker may still be enumerating this dictionary.
     if(!old.Contains(v.Name,StringComparer.OrdinalIgnoreCase))b.Tags=new(b.Tags){[v.Type]=[..old,v.Name]};
    }
   }
   list.Add(Key(b));
  }
  if(anchors.SequenceEqual(list))return;
  anchors.Clear();anchors.AddRange(list);table.Clear();
  foreach(var k in list)foreach(string entry in Links(k)){
   if(!table.TryGetValue(entry,out var set))table[entry]=set=[];
   set.Add(k);
  }
 }
 IEnumerable<EditionKey> Nearby(EditionKey key,int seed){
  var seen=new HashSet<int>{key.Book.Id};
  foreach(string tag in Links(key)){
   if(!table.TryGetValue(tag,out var area))continue;
   foreach(var match in area)if(seen.Add(match.Book.Id))yield return match;
  }
  if(seed>0&&seen.Add(seed)&&db.Items.TryGetValue(seed,out var source))yield return Key(source);
 }
 bool Enabled(int id)=>Settings.FilterEditions&&!Settings.KeepSeparate.Contains(id);
 static bool SameMedia(EditionKey a,EditionKey b)=>a.Media!=""&&a.Media==b.Media;
 static bool CanCompare(EditionKey a,EditionKey b)=>a.Book.Id!=b.Book.Id&&!a.PartConflict(b)&&!a.AuthorConflict(b)
  &&(a.ComparableSize(b,true)||SameMedia(a,b)&&(a.Pages<=0||b.Pages<=0));
 // Exact titles must describe an actual work. Short titles, single common
 // words and shared headings in two subtitles cannot decide on their own.
 static bool TextProof(EditionKey a,EditionKey b){
  if(!a.CreditMatch(b)||!a.ComparableSize(b)||a.ConflictingOriginal(b))return false;
  if(a.SameOriginal(b))return true;
  if(!a.FullAlias(b))return false;
  if(a.Ambiguous&&b.Ambiguous&&a.MainLength(b)==0)return false;
  if(a.Bylines.Count>0&&b.Bylines.Count>0&&!a.Bylines.Overlaps(b.Bylines)&&a.Original==""&&b.Original=="")return false;
  return a.AuthorMatch(b)||a.MainLength(b)>=8;
 }
 // A reason is returned only with corroboration. This is deliberately not a
 // fuzzy score: a perfect taste match must never override a conflicting part.
 internal string Explain(EditionKey a,EditionKey b){
  if(!CanCompare(a,b)||a.SubjectConflict(b))return null;
  bool credit=a.CreditMatch(b),title=a.FullAlias(b);
  bool sampled=Images.HasSamples(a)&&Images.HasSamples(b);
  if(sampled){
   if(!Images.Inside(a,b))return null;
   if(credit||title||a.Circles.Overlaps(b.Circles))
    return "两张独立内页按序匹配，页数接近";
  }
  if(SameMedia(a,b)&&(title||a.MainLength(b)>=4||a.PagePhotos.Intersect(b.PagePhotos).Take(2).Count()==2))return "媒体编号与书名或内页一致";
  if(TextProof(a,b))return a.SameOriginal(b)?"原题、署名一致，页数接近":"完整书名或别名、署名一致，页数接近";
  if(!Images.Cover(a,b)||a.ConflictingOriginal(b))return null;
  if(credit&&title)return "完整书名、署名与封面匹配";
  if(title&&a.MainLength(b)>0&&a.ComparableSize(b)&&(a.Circles.Overlaps(b.Circles)||a.SameOriginal(b)))
    return "完整书名与封面匹配，页数接近";
  if(credit&&a.MainLength(b)>=4&&a.ComparableSize(b))return "完整书名、署名与封面匹配";
  // An omnibus sometimes appends the complete original title after a
  // translation. Require near-identical artwork and corroborating metadata.
  if(a.AuthorMatch(b)&&a.CollectionAlias(b)&&a.ComparableSize(b)&&Images.Get(a.Cover).Difference(Images.Get(b.Cover))<=6){
   var tags=a.Book.TagIds.Intersect(b.Book.TagIds).Count();
   if(tags>=4&&tags>=.75*a.Book.TagIds.Union(b.Book.TagIds).Count())return "合集全名、作者及封面匹配，页数接近";
  }
  return null;
 }
 // Prepare only plausible pairs and only where the candidate has local
 // images. Don't fetch details or decode every cover in a large library.
 IEnumerable<string> Files(string home,IEnumerable<Manga> books,int seed){
  foreach(var book in books){
   if(!Enabled(book.Id))continue;
   var a=Key(book);
   foreach(var b in Nearby(a,seed)){
    if(!CanCompare(a,b)||a.SubjectConflict(b))continue;
    bool pages=a.PagePhotos.Count>=2&&b.PagePhotos.Count>=2;
    bool check=pages||!TextProof(a,b)&&(a.FullAlias(b)||a.MainLength(b)>=4||a.CollectionAlias(b));
    if(!check)continue;
    bool Cached(string p)=>Images.Get(p)!=null||Engine.Cached(home,p);
    if(!Cached(a.Cover)&&(!pages||!a.PagePhotos.Any(Cached)))continue;
    yield return a.Cover;yield return b.Cover;
    if(!pages)continue;
    foreach(var path in a.PagePhotos)yield return path;
    foreach(var path in b.PagePhotos)yield return path;
   }
  }
 }
 public async Task Prepare(string home,IEnumerable<Manga> books,int seed,CancellationToken ct){
  ct.ThrowIfCancellationRequested();Refresh();
  if(!Settings.FilterEditions)return;
  await Images.Prepare(home,Files(home,books,seed),ct);
  ct.ThrowIfCancellationRequested();
 }
 // A close cover can be useful to a reader, even when the volume or
 // title says the books should NOT be merged. Compare on demand and do
 // not record anything unless the reader explicitly marks the edition.
 public async Task<EditionSkip> Possible(string home,Manga book,CancellationToken ct){
  if(!Enabled(book.Id)||Settings.Collected.Contains(book.Id)||Settings.OtherEditions.ContainsKey(book.Id))return null;
  Refresh();
  var a=Key(book);
  var near=Nearby(a,0).Where(b=>favorites.Contains(b.Book.Id)&&!a.AuthorConflict(b)&&a.CreditMatch(b))
   .OrderByDescending(b=>a.AliasLength(b)).ThenBy(b=>a.Gap(b)).Take(16).ToArray();
  if(near.Length==0)return null;
  if(Images.Get(a.Cover)!=null||Engine.Cached(home,a.Cover)){
   Images.Available(a.Cover);
   await Images.Prepare(home,near.Select(b=>b.Cover).Prepend(a.Cover),ct);
  }
  ct.ThrowIfCancellationRequested();
  if(!Enabled(book.Id)||Settings.OtherEditions.ContainsKey(book.Id))return null;
  foreach(var b in near){
   if(!db.Favorites.Contains(b.Book.Id))continue;
   bool cover=Images.Cover(a,b);
   if(!cover&&(!a.FullAlias(b)||a.PartConflict(b)||a.ConflictingOriginal(b)))continue;
   string note=cover?"与收藏的封面相近，已保留推荐":"与收藏同名，已保留推荐";
   return new(DateTimeOffset.Now,book,b.Book.Id,b.Book.Name(),"已收藏",note);
  }
  return null;
 }
 public bool AwaitCredits(Manga book,int seed){
  if(!Enabled(book.Id))return false;
  var a=Key(book);
  return a.Creators.Count==0&&Nearby(a,seed).Any(b=>CanCompare(a,b)&&a.FullAlias(b));
 }
 public bool Reject(Manga book,int seed=0,bool log=true){
  if(!Enabled(book.Id))return false;
  var key=Key(book);
  foreach(var b in Nearby(key,seed)){
   string reason=Explain(key,b);
   if(reason==null)continue;
   if(log){
    int id=b.Book.Id;
    string source=favorites.Contains(id)?"已收藏":Settings.OtherEditions.ContainsKey(id)?"已藏同作":id==seed?"阅读起点":"收藏记录";
    Record(book,b.Book,source,reason);
   }
   return true;
  }
  return false;
 }
 public bool Repeat(Manga book,Manga previous,bool log=true){
  if(!Enabled(book.Id)||!Enabled(previous.Id))return false;
  string reason=Explain(Key(book),Key(previous));
  if(reason==null)return false;
  if(log)Record(book,previous,"本轮作品",reason);
  return true;
 }
 void Record(Manga book,Manga peer,string source,string reason){
  if(Settings.EditionLog.TryGetValue(book.Id,out var prior)&&prior.Reference==peer.Id&&prior.Reason==reason&&
   prior.Source==source&&prior.Candidate.Name()==book.Name()&&DateTimeOffset.Now-prior.At<TimeSpan.FromHours(1))return;
  var shortBook=EditionSkip.Summary(book);
  var log=Settings.EditionLog;
  log[book.Id]=new(DateTimeOffset.Now,shortBook,peer.Id,peer.Name(),source,reason);
  // Keep all explicit corrections accessible even after a long time.
  while(log.Count>100+Settings.KeepSeparate.Count){
   int oldest=log.Where(x=>!Settings.KeepSeparate.Contains(x.Key)).MinBy(x=>x.Value.At).Key;
   log.Remove(oldest);
  }
 }
}
