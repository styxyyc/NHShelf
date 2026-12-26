#nullable disable
namespace NativeShelf.Bookshelf;

// Compare runs of ordered IDs. New favorites at the front can shift all
// following page boundaries, so compare at the old position of each first ID.
sealed class FavoriteMatch{
 public const int Required=5;
 readonly IReadOnlyList<int> prior;
 readonly Dictionary<int,int> indexes=[];
 public int Pages{get;private set;}
 public int NextIndex{get;private set;}=-1;
 public FavoriteMatch(IReadOnlyList<int> old,FavoriteCursor resume){
  prior=old;
  for(int i=0;i<old.Count;i++)indexes.TryAdd(old[i],i);
  if(resume is {Stable:>0,NextIndex:>0}&&resume.NextIndex<=prior.Count){
   Pages=resume.Stable;NextIndex=resume.NextIndex;
  }
 }
 public void Observe(List<int> scanned,int start){
  int count=scanned.Count-start;
  if(count==0||!indexes.TryGetValue(scanned[start],out int pos)||pos+count>prior.Count||
     start==0&&pos!=0||Pages>0&&pos!=NextIndex){
   Reset();return;
  }
  for(int i=0;i<count;i++)if(scanned[start+i]!=prior[pos+i]){Reset();return;}
  NextIndex=pos+count;Pages++;
 }
 void Reset(){Pages=0;NextIndex=-1;}
}
