#nullable disable
namespace NativeShelf.Bookshelf;

// Persistent state is separate from the download queue. No account credentials are stored here.
partial class Library{
 [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
 public Discovery Explore{get;set;}=new();
}
enum Feed { Daily, Favorites, Similar }
record TasteVote(int Value,DateTimeOffset At);
record EditionMark(DateTimeOffset At,bool AddedLike);
record Ranking(int Today=0,int Week=0,int Total=0,bool Related=false,string Scope="");
record Proposal(Manga Book,Ranking Rank);
record Offer(int Id,Ranking Rank,string[] Why);
sealed class Trail{
 public DateOnly Date{get;set;}
 public int Seed{get;set;}
 public int Round{get;set;}
 public bool Preliminary{get;set;}
 public int Position{get;set;}
 public int Furthest{get;set;}=-1;
 public List<Offer> List{get;set;}=[];
 // Explicit saves remain revisitable only in the trail where they were shown.
 public HashSet<int> SavedHere{get;set;}=[];
 public string Status{get;set;}="";
 public int Pool{get;set;}
 public int FilteredEditions{get;set;}
 [System.Text.Json.Serialization.JsonIgnore]public bool Done=>Position>=List.Count;
 [System.Text.Json.Serialization.JsonIgnore]public int Current=>Done?0:List[Position].Id;
}
sealed class Discovery{
 public Feed Mode{get;set;}
 public int Source{get;set;}
 public int Size{get;set;}=12;
 public int Language{get;set;}
 public int Variety{get;set;}=20;
 public bool FilterEditions{get;set;}=true;
 public Dictionary<int,EditionSkip> EditionLog{get;set;}=new();
 public HashSet<int> KeepSeparate{get;set;}=[];
 // Keep the 4.2 text field readable, but treat selections as exact,
 // case-insensitive type/name pairs. Names containing commas stay intact.
 string exclusionText="";
 HashSet<string> legacyTerms=new(StringComparer.OrdinalIgnoreCase);
 public string Exclude{
  get=>exclusionText;
  set{
   exclusionText=value??"";
   legacyTerms=exclusionText.Split([',','，','\n'],StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries).ToHashSet(StringComparer.OrdinalIgnoreCase);
  }
 }
 public string[] LiteralExclusions{get;set;}=[];
 internal bool HasExclusions=>legacyTerms.Count>0||LiteralExclusions.Length>0;
 internal HashSet<string> ExclusionSet()=>legacyTerms.Concat(LiteralExclusions).ToHashSet(StringComparer.OrdinalIgnoreCase);
 internal void SetExclusions(IEnumerable<string> keys){
  var sorted=keys.Order(StringComparer.OrdinalIgnoreCase).ToArray();
  static bool NeedsLiteral(string s)=>s.IndexOfAny([',','，','\n','\r'])>=0;
  Exclude=string.Join("\n",sorted.Where(s=>!NeedsLiteral(s)));
  LiteralExclusions=sorted.Where(NeedsLiteral).ToArray();
 }
 public bool UseReading{get;set;}=true;
 public Dictionary<Feed,Trail> Trails{get;set;}=new();
 public Dictionary<Feed,Trail> Previous{get;set;}=new();
 // A click may finish after navigating to the reader, moving to a different
 // card, or replacing a provisional trail. Protect only actually shown slots.
 public bool KeepDisplayed(int id){
  bool shown=false;
  foreach(var t in Trails.Values.Concat(Previous.Values)){
   if(!t.List.Take(t.Furthest+1).Any(entry=>entry.Id==id))continue;
   t.SavedHere.Add(id);shown=true;
  }
  return shown;
 }
 public void Archive(Feed feed){
  if(!Trails.Remove(feed,out var old)||old.List.Count==0)return;
  old.Preliminary=false;
  if(old.Done)old.Position=0;
  Previous[feed]=old;
 }
 public void ChangePreferences(){
  foreach(var feed in Trails.Keys.ToArray())Archive(feed);
 }
 public Dictionary<int,TasteVote> Votes{get;set;}=new();
 // Manual alternate-edition marks are local feedback, never website favorites.
 public Dictionary<int,EditionMark> OtherEditions{get;set;}=new();
 public Dictionary<int,DateTimeOffset> FavoriteLikes{get;set;}=new();
 public Dictionary<int,DateOnly> Seen{get;set;}=new();
 public HashSet<int> Collected{get;set;}=[];
 public void Observe(Library db){
  Collected.UnionWith(db.Favorites);Collected.UnionWith(db.Retired);
  if(db.CursorState!=null)Collected.UnionWith(db.CursorState.Ids);
 }
 public bool Recent(int id,DateOnly date)=>Seen.TryGetValue(id,out var seen)&&date.DayNumber-seen.DayNumber<14;
 public bool Hidden(int id)=>Votes.TryGetValue(id,out var v)&&v.Value<0;
 public Trail Current(DateOnly date){
  if(!Trails.TryGetValue(Mode,out var trail))return null;
  if(Mode==Feed.Daily&&trail.Date!=date||Mode==Feed.Similar&&trail.Seed!=Source)return null;
  return trail;
 }
 public static string[] Languages=["","chinese","japanese","english",""];
 public static string LangText(string code)=>code switch{"chinese"=>"中文","japanese"=>"日文","english"=>"英文",_=>"全站"};
 public string Scope(Library db){
  if(Language>0&&Language<Languages.Length)return Languages[Language];
  IEnumerable<string> Known(Manga b)=>b.Tags.GetValueOrDefault("language",[]).Where(s=>s!=""&&Languages.Contains(s));
  if(Mode==Feed.Similar&&db.Items.TryGetValue(Source,out var seed)&&Known(seed).FirstOrDefault() is {} lang)return lang;
  var languages=new Dictionary<string,int>();
  foreach(var id in db.Favorites)if(db.Items.TryGetValue(id,out var m)&&m.Tags.TryGetValue("language",out var values))
   foreach(string name in values)if(name!=""&&Array.IndexOf(Languages,name)>=0)languages[name]=languages.GetValueOrDefault(name)+1;
  return languages.Count==0?"":languages.MaxBy(k=>k.Value).Key;
 }
 public HashSet<int> Blocked(Library db,IEnumerable<int> local,DateOnly date,int seed,IEnumerable<int> live=null,Trail replacing=null){
  Observe(db);
  var skip=new HashSet<int>(Collected){seed,0};
  skip.UnionWith(local);skip.UnionWith(db.Pick);skip.UnionWith(db.Queue);skip.UnionWith(db.History.Select(x=>x.Id));
  skip.UnionWith(db.Visits.Where(v=>v.Page>0&&v.Total>0&&v.Page>=v.Total).Select(v=>v.Id));
  skip.UnionWith(OtherEditions.Keys);
  skip.UnionWith(Votes.Where(x=>x.Value.Value!=0).Select(x=>x.Key));
  skip.UnionWith(Seen.Where(x=>date.DayNumber-x.Value.DayNumber<14).Select(x=>x.Key));
  if(live!=null)skip.UnionWith(live);
  foreach(var (mode,t) in Trails){
   if(ReferenceEquals(t,replacing))continue;
   if(mode==Feed.Daily&&t.Date!=date)continue;
   if(mode==Feed.Similar&&Mode==mode&&t.Seed!=seed)continue;
   if(date.DayNumber-t.Date.DayNumber<14)skip.UnionWith(t.List.Select(x=>x.Id));
  }
  return skip;
 }
 public bool Allowed(Manga book,Library db){
  if(Language is >=1 and <=3&&!book.Tags.GetValueOrDefault("language",[]).Contains(Languages[Language],StringComparer.OrdinalIgnoreCase))return false;
  if(!HasExclusions)return true;
  // With exclusions set, unknown tags must never silently pass the filter.
  if(book.Tags.Count==0||book.Thumbs.Length==0&&book.TagIds.Any(t=>!db.Labels.ContainsKey(t)))return false;
  bool Denied(string key)=>legacyTerms.Contains(key)||LiteralExclusions.Contains(key,StringComparer.OrdinalIgnoreCase);
  return !book.Tags.Any(pair=>pair.Value.Any(v=>Denied(v)||Denied(pair.Key+":"+v)));
 }
}

// Reuse normalized immutable tag vectors across daily, favorites and reading feeds.
// Compare the original values as well as the reference so metadata refreshes,
// including an in-place tag edit, can never silently leave a stale profile.
sealed class NormalizedFeatures {
 readonly string[][] raw;
 internal readonly string[][] Values;
 public NormalizedFeatures(Manga source) {
  var types=DiscoveryRanker.Types;
  raw=new string[types.Length][];Values=new string[types.Length][];
  for(int i=0;i<types.Length;i++){
   string[] labels=source.Tags.GetValueOrDefault(types[i],[]);
   raw[i]=labels.ToArray();
   Values[i]=labels.Length==0?[]:labels.Where(s=>!string.IsNullOrWhiteSpace(s)).Select(s=>s.Trim().ToLowerInvariant()).Distinct().ToArray();
  }
 }
 internal bool Matches(Manga source) {
  for(int i=0;i<raw.Length;i++)
   if(!raw[i].AsSpan().SequenceEqual(source.Tags.GetValueOrDefault(DiscoveryRanker.Types[i],[])))return false;
  return true;
 }
}

// A local hybrid ranker: interest profile, a current-book vector, time-decayed
// feedback, chart positions, and a greedy diversity pass over the shortlist.
sealed partial class DiscoveryRanker{
 internal static readonly string[] Types=["tag","character","parody","artist","group"];
 internal static readonly string[] Names=["标签","角色","原作","作者","社团","总热门","今日热门","本周热门"];
 internal static readonly int[][] Weights=[
  [16,4,5,6,4,8,36,21],
  [61,5,6,8,4,6,5,5],
  [52,12,12,13,5,2,2,2]
 ];
 static readonly int[][] ReferenceWeights=[
  [19,8,9,12,6,10,22,14],
  [28,11,12,21,10,8,4,6],
  [26,17,15,20,10,6,2,4]
 ];
 readonly Library db;
 readonly Discovery settings;
 readonly Feed mode;
 readonly int seed;
 readonly DateTimeOffset now;
 readonly int[] weights;
 readonly Dictionary<int,string[][]> vectors=[];
 readonly Dictionary<string,double>[] profile=Types.Select(_=>new Dictionary<string,double>()).ToArray();
 readonly Dictionary<string,double> rarity=new();
 readonly List<(string[][] vector,double strength)> votes=[];
 readonly string[][] basis;
 readonly string language;
 readonly double variety;
 readonly double neutralPopularity;
 readonly int salt;
 readonly int known;
 readonly List<string[][]> anchors=[];
 readonly HashSet<int> recentDaily=[];
 readonly double dayPenalty;
 string[][] Vector(Manga book){
  if(vectors.TryGetValue(book.Id,out var tags))return tags;
  if(book.Features==null||!book.Features.Matches(book))book.Features=new NormalizedFeatures(book);
  return vectors[book.Id]=book.Features.Values;
 }
 // Per-pool weights depend on document frequency. Keep them local to this ranker.
 sealed record WeightedTags(double Total, (int Id, double Weight)[] Ordered, HashSet<int> Membership);
 readonly Dictionary<string,int> symbols=new();
 readonly Dictionary<string[],WeightedTags> encoded=new();
 WeightedTags Encode(string[] labels){
  if(encoded.TryGetValue(labels,out var existing))return existing;
  var entries=new (int,double)[labels.Length];
  double sum=0;var membership=new HashSet<int>(labels.Length);
  for(int i=0;i<labels.Length;i++){
   var key=labels[i];
   if(!symbols.TryGetValue(key,out var id))symbols[key]=id=symbols.Count;
   double w=Importance(key);
   membership.Add(id);entries[i]=(id,w);sum+=w;
  }
  return encoded[labels]=new(sum,entries,membership);
 }
 double Importance(string label)=>rarity.GetValueOrDefault(label,1);
 sealed record Learned(Dictionary<string,double>[] weights,Signal[] feedback);
 sealed record Signal(string[][] terms,double points);
 public DiscoveryRanker(Library db,Feed mode,int seed,IEnumerable<Manga> pool,DateTimeOffset now,int round,bool adaptive=true){
  this.adaptive=adaptive;
  this.db=db;settings=db.Explore;this.mode=mode;this.seed=seed;this.now=now;
  weights=(adaptive?Weights:ReferenceWeights)[(int)mode];language=settings.Scope(db);
  variety=Math.Clamp(settings.Variety,0,50)/100d;
  salt=unchecked((DateOnly.FromDateTime(now.LocalDateTime).DayNumber*31+(int)mode)*101+seed*13+round*2957);
  basis=seed!=0&&db.Items.TryGetValue(seed,out var m)?Vector(m):null;
  var books=pool.ToArray();
  if(adaptive&&mode==Feed.Daily){
   var day=DateOnly.FromDateTime(now.LocalDateTime);
   // Earlier visible titles are hard exclusions. Give yesterday's unseen
   // suggestions a lower priority, retaining them as a small-pool fallback.
   foreach(var trail in new[]{settings.Trails.GetValueOrDefault(Feed.Daily),settings.Previous.GetValueOrDefault(Feed.Daily)}){
    if(trail==null||day.DayNumber-trail.Date.DayNumber is not (1 or 2))continue;
    recentDaily.UnionWith(trail.List.Select(o=>o.Id));
   }
   dayPenalty=(13+10*variety)*Math.Clamp(books.Length/(double)Math.Max(1,settings.Size)-1,0,1);
  }
  if(adaptive&&mode==Feed.Favorites){
   var observed=books.Where(x=>x.Likes>0||x.HasVoteCount).Select(x=>x.Likes).Order().ToArray();
   if(observed.Length>0)neutralPopularity=Math.Min(1,Math.Log(1.0+observed[observed.Length/2])/Math.Log(50001));
  }
  foreach(var g in books.SelectMany(m=>Vector(m)[0]).GroupBy(t=>t))
   rarity[g.Key]=Math.Clamp(Math.Log((books.Length+2.0)/(g.Count()+1))*.54+.36,.36,1.75);
  if(adaptive&&RustCore.Available){
   var favorites=db.Favorites.Distinct().Where(id=>db.Items.ContainsKey(id)&&!settings.Hidden(id)).ToArray();
   known=favorites.Length;
   if(mode==Feed.Favorites)anchors.AddRange(favorites.Take(11).Select(id=>Vector(db.Items[id])));
   var learned=RustCore.Discovery<Learned>(new {
    op="profile",
    favorites=favorites.Select(id=>new {id=id.ToString(),terms=Vector(db.Items[id])}),
    reading=db.Visits.Where(v=>settings.UseReading&&v.Total>0&&v.Page>=v.Total*.25).Take(40)
      .Where(v=>db.Items.ContainsKey(v.Id)&&!settings.Hidden(v.Id))
      .Select(v=>new {terms=Vector(db.Items[v.Id]),pages=v.Total,coverage=(double)v.Page/v.Total,days=(now.LocalDateTime-v.At).TotalDays}),
    votes=settings.Votes.OrderByDescending(x=>x.Value.At).Take(80).Where(x=>db.Items.ContainsKey(x.Key))
      .Select(x=>new {terms=Vector(db.Items[x.Key]),weight=x.Value.Value>0?1:-1,days=(now-x.Value.At).TotalDays})
   });
   profile=learned.weights;
   votes.AddRange(learned.feedback.Select(v=>(v.terms,v.points/100)));
   Calibrate(books);
   return;
  }
  void Learn(Manga book,double weight){
   var v=Vector(book);
   for(int i=0;i<5;i++)foreach(string name in v[i]){
    var p=profile[i];p[name]=p.GetValueOrDefault(name)+weight/Math.Sqrt(Math.Max(1,v[i].Length));
   }
  }
  int pos=0;
  foreach(int id in db.Favorites.Distinct()){
   if(!db.Items.TryGetValue(id,out var book)||settings.Hidden(id))continue;
   Learn(book,1+.5*Math.Exp(-pos++/45.0));known++;
   if(adaptive&&mode==Feed.Favorites&&known<=11)anchors.Add(Vector(book));
  }
  if(settings.UseReading){
   foreach(var visit in db.Visits.Where(v=>v.Total>0&&v.Page>0&&v.Page>=v.Total*.25).Take(40)){
    if(!db.Items.TryGetValue(visit.Id,out var book)||settings.Hidden(visit.Id))continue;
    var strength=Math.Min(1,(double)visit.Page/visit.Total)*Math.Pow(.5,Math.Max(0,(now.LocalDateTime-visit.At).TotalDays)/14);
    Learn(book,.65*strength);if(strength>.1)votes.Add((Vector(book),.055*strength));
   }
  }
  foreach(var (id,v) in settings.Votes.OrderByDescending(x=>x.Value.At).Take(80)){
   if(!db.Items.TryGetValue(id,out var book))continue;
   var w=Math.Pow(.5,Math.Max(0,(now-v.At).TotalDays)/30);
   if(v.Value>0)Learn(book,3*w);
   votes.Add((Vector(book),v.Value>0?.30*w:-.38*w));
  }
  for(int i=0;i<5;i++){
   var p=profile[i];if(p.Count==0)continue;
   double max=Math.Log(1+p.Values.Max());
   foreach(var tag in p.Keys.ToArray())p[tag]=Math.Log(1+p[tag])/max;
  }
  if(adaptive)Calibrate(books);
 }
 static double Chart(int rank)=>rank<=0?0:1/Math.Sqrt(1+(rank-1)/18.0);
 double Match(string[] a,string[] b,int type){
  if(a.Length==0||b.Length==0)return 0;
  // Vectors are deduplicated at construction. Avoid allocating an
  // intersection for every vote and every candidate at every step.
  if(a.Length>b.Length)(a,b)=(b,a);
  if(type!=0){
   foreach(var key in a)if(Array.IndexOf(b,key)>=0)return 1;
   return 0;
  }
  var left=Encode(a);var right=Encode(b);
  double overlap=0;
  foreach(var item in left.Ordered)if(right.Membership.Contains(item.Id))overlap+=item.Weight;
  return overlap==0?0:overlap/Math.Sqrt(left.Total*right.Total);
 }
 double Similarity(string[][] a,string[][] b){
  double sum=0,denom=0;
  for(int i=0;i<5;i++){
   if(a[i].Length==0&&b[i].Length==0)continue;
   int w=(adaptive?Weights:ReferenceWeights)[2][i];sum+=w*Match(a[i],b[i],i);denom+=w;
  }
  return denom==0?0:sum/denom;
 }
 double ProfileScore(string[] labels,int type){
  var p=profile[type];
  if(labels.Length==0||p.Count==0)return 0;
  if(type>0){
   double best=0;
   foreach(var label in labels)best=Math.Max(best,p.GetValueOrDefault(label));
   return best;
  }
  Span<double> top=stackalloc double[6];
  top.Clear();
  foreach(var label in labels){
   double v=p.GetValueOrDefault(label)*Importance(label);
   if(v<=top[5])continue;
   int i=5;while(i>0&&top[i-1]<v){top[i]=top[i-1];i--;}
   top[i]=v;
  }
  double sum=0;foreach(double v in top)sum+=v;
  return Math.Min(1,sum/Math.Sqrt(6*Math.Min(6,labels.Length)));
 }
 double Noise(int id){
  uint h=unchecked((uint)(salt^id*19349663));h^=h>>16;h*=0x7feb352d;h^=h>>15;h*=0x846ca68b;h^=h>>16;
  return h/(double)uint.MaxValue;
 }
 record Scored(Offer Offer,string[][] Features,double Value,double Jitter,double Familiarity,(string Label, double Weight)[] Interests);
 bool DualProfile=>adaptive&&mode==Feed.Favorites&&known>=12;
 Scored Score(Proposal item,Evidence shared=null){
  var b=item.Book;var features=Vector(b);var r=item.Rank;
  var reasons=new List<(double points,string why)>();
  double score=shared?.score??(recentDaily.Contains(b.Id)?-dayPenalty:0),memory=0;
  for(int i=0;i<5;i++){
   var labels=features[i];double learned=shared!=null?0:adaptive?PersonalScore(labels,i):ProfileScore(labels,i);
   double direct=shared?.direct[i]??(basis==null?0:Match(labels,basis[i],i));
   double value=mode==Feed.Similar?(adaptive?.98*direct+.02*learned:.90*direct+.10*learned):learned;
   var pts=shared?.points[i]??(weights[i]*value);if(shared==null)score+=pts;
   if(DualProfile){
    double familiar=ProfileScore(labels,i);
    // A less frequent author can be a deliberate favorite as well.
    if(i>0&&familiar>0)familiar=Math.Pow(familiar,.9);
    memory+=ReferenceWeights[1][i]*familiar;
   }
   if(pts<=0)continue;
   var common=(direct>0?labels.Intersect(basis[i]).OrderByDescending(Importance):labels.Where(profile[i].ContainsKey).OrderByDescending(x=>i==0&&relevance.Count>0?relevance.GetValueOrDefault(x):profile[i][x]*(i==0?Importance(x):1))).Take(i==0?2:1).ToArray();
   if(common.Length==0)continue;
   string why=direct>0?"相同"+Names[i]:known>0?"偏好"+Names[i]:"匹配"+Names[i];
   reasons.Add((pts,why+" · "+string.Join("、",common)));
  }
  var total=shared!=null?0:Math.Min(1,Math.Log(1+Math.Max(0,b.Likes))/Math.Log(50001));
  // A missing legacy popularity statistic has no evidentiary value.
  // Impute the median of measured values, never infer a dislike.
  if(adaptive&&!b.HasVoteCount&&b.Likes<=0&&r.Total==0)total=neutralPopularity;
  var all=shared?.all??Math.Max(Chart(r.Total),.8*total);
  double day=shared?.charts[0]??weights[6]*Chart(r.Today),week=shared?.charts[1]??weights[7]*Chart(r.Week);
  // Reaching two overlapping charts isn't two independent endorsements.
  double overlap=adaptive&&mode==Feed.Daily?.65*Math.Min(day,week):0;
  if(shared==null)score+=weights[5]*all+day+week-overlap;
  string scope=Discovery.LangText(r.Scope);
  if(r.Total>0)reasons.Add((weights[5]*Chart(r.Total),scope+"总热门 #"+r.Total));
  else if(b.Likes>0)reasons.Add((weights[5]*all/2,$"{b.Likes:N0} 人收藏"));
  if(r.Today>0)reasons.Add((weights[6]*Chart(r.Today),scope+"今日热门 #"+r.Today));
  if(r.Week>0)reasons.Add((weights[7]*Chart(r.Week),scope+"本周热门 #"+r.Week));
  if(r.Related&&mode==Feed.Similar){if(shared==null)score+=7;reasons.Add((7,"站点相关作品"));}
  bool sameLanguage=language!=""&&b.Tags.GetValueOrDefault("language",[]).Contains(language);
  if(shared==null&&sameLanguage)score+=adaptive?(mode==Feed.Similar?1.7:mode==Feed.Daily?languageBoost*.45:languageBoost):4;
  if(DualProfile)memory+=ReferenceWeights[1][5]*all+ReferenceWeights[1][6]*Chart(r.Today)+ReferenceWeights[1][7]*Chart(r.Week)+(sameLanguage?4:0);
  if(adaptive&&mode==Feed.Favorites){
   // Reward fresh combinations of familiar subjects and an unfamiliar
   // creator, without pushing away a reader's frequently revisited artists.
   if(familiar.Count>0&&features[3].Length>0&&!FamiliarCreator(features)&&features[0].Length>0){
    double freshness=Math.Min(1,features[0].Count(libraryLabels.ContainsKey)/5d) * (1-returnRate) * (7+variety*52);
    score+=freshness;
    if(freshness>4)reasons.Add((freshness,"熟悉题材 · 新作者"));
   }
   if(known is >0 and <12){
    var interest=SmallCollection(features);
    score+=interest;
    if(interest>9)reasons.Add((interest,"与一部收藏作品相似"));
   }
   if(DualProfile){
    var (similar, linkedArtist)=ClosestReading(features);
    double continuity=similar*(23-17*variety);
    memory+=continuity;
    score+=continuity*(linkedArtist?.32:.75);
    if(continuity>5)reasons.Add((continuity,linkedArtist?"收藏过同作者的相近作品":"与近期收藏题材相近"));
   }
   double format=lengths[LengthBucket(b.Pages)]*3;
   score+=format;
   if(format>2.6)reasons.Add((format,"符合常看的篇幅"));
  }
  double up=(shared?.positive??0)/100,down=(shared?.negative??0)/100;
  if(shared==null)foreach(var (vector,strength) in votes){
   double affinity=Similarity(features,vector);
   // A vote on a compact, partially resolved card may only carry an
   // author. Missing topic fields must not erase this exact match. Keep
   // it weaker than a full match and decay it just like the original vote.
   if(adaptive && vector[0].Length==0 && affinity<.78 && Match(features[3],vector[3],3)>0)
    affinity=.78;
   double impact=affinity*strength;
   up=Math.Max(up,impact);down=Math.Min(down,impact);
  }
  double factor=mode==Feed.Similar?.6:1;
  if(shared==null)score+=(up+down)*100*factor;
  if(up>0.045)reasons.Add((up*100*factor,settings.UseReading?"符合近期阅读或喜欢的作品":"与你喜欢的作品相似"));
  var whyList=reasons.OrderByDescending(x=>x.points).Take(3).Select(x=>x.why).ToArray();
  if(whyList.Length==0)whyList=["换个口味，探索新作品"];
  return new(new Offer(b.Id,r,whyList),features,score,Noise(b.Id),memory+(up+down)*100*factor,
      adaptive&&mode==Feed.Favorites?Interests(features[0]):[]);
 }
 // Rerank rather than discarding similar new work. The value of a matched
 // interest diminishes each time it has appeared earlier in this batch.
 double Coverage(string[][] v,Dictionary<string,int>[] counts,bool revisit){
  double bonus=0;
  for(int i=0;i<5;i++){
   double best=0;
   foreach(var label in v[i]){
    var interest=profile[i].GetValueOrDefault(label);
    if(adaptive&&mode==Feed.Similar)interest*=.12;
    if(adaptive&&mode==Feed.Favorites&&!revisit&&i>0)interest*=repeatTrust*.62;
    if(basis!=null&&basis[i].Contains(label))interest=1;
    if(i==0)interest*=Math.Min(1,Importance(label));
    best=Math.Max(best,interest/(1+counts[i].GetValueOrDefault(label)));
   }
   bonus+=best*(i switch{0=>4,1=>2,2=>3,3=>3,_=>1});
  }
  return bonus;
 }
 internal int[] BeforeDiversification(IEnumerable<Proposal> pool) =>
  pool.Where(c=>c.Book.Id!=seed).DistinctBy(p=>p.Book.Id).Select(p=>Score(p))
      .OrderByDescending(x=>x.Value).ThenBy(x=>x.Offer.Id).Select(x=>x.Offer.Id).ToArray();
 sealed record Choice(int index,bool revisit,bool fresh);
 List<Offer> RankDesktop(List<Scored> candidates,int count,List<Manga> prior,Func<int,int,bool> repeat){
  var prefix=prior.Select(Vector).ToList();
  var result=new List<Offer>();
  while(candidates.Count>0&&result.Count<count){
   var rows=candidates.ToArray();
   var choices=RustCore.Discovery<Choice[]>(new {
    op="rank",mode=(int)mode,limit=count-result.Count,prefix,seed=basis,rarity,
    variety=settings.Variety,similarity=Weights[2][..5],
    rows=rows.Select(x=>new {terms=x.Features,ranks=new[]{x.Offer.Rank.Today,x.Offer.Rank.Week,x.Offer.Rank.Total}}),
    desktop=new {profile,expected,familiar=familiar.Keys,breadth=creatorBreadth,rate=returnRate,trust=repeatTrust,dual=DualProfile,
     entries=rows.Select(x=>new {score=x.Value,memory=x.Familiarity,jitter=x.Jitter,interests=x.Interests.ToDictionary(t=>t.Label,t=>t.Weight)})}
   });
   // Only the native edition index knows which versions conflict. Resume
   // from the accepted prefix if a later Rust choice was removed.
   foreach(var choice in choices){
    var best=rows[choice.index];
    if(!candidates.Remove(best))break;
    var entry=best.Offer;
    if(choice.revisit){
     foreach(int i in new[]{3,2,1,4,0}){
      string hit=best.Features[i].Where(profile[i].ContainsKey).MaxBy(tag=>profile[i][tag]*(i==0?Importance(tag):1));
      if(hit==null)continue;
      string why="偏好"+Names[i]+" · "+hit;
      entry=entry with{Why=[why,..entry.Why.Where(w=>!w.StartsWith("熟悉题材")&&!w.StartsWith("偏好"+Names[i]+" · ")).Take(2)]};
      break;
     }
    }else if(choice.fresh)entry=entry with{Why=[best.Features[3].Length>0?"本轮新作者":"本轮新社团",..entry.Why.Take(2)]};
    result.Add(entry);
    prefix.Add(best.Features);
    if(repeat!=null)candidates.RemoveAll(x=>repeat(x.Offer.Id,entry.Id));
   }
  }
  return result;
 }
 internal readonly HashSet<int> Collapsed=[];
 public List<Offer> Rank(IEnumerable<Proposal> pool,int count,IEnumerable<int> previous=null,EditionIndex editions=null){
  Collapsed.Clear();
  if(count<=0)return [];
  bool Repeat(Manga book,Manga peer){
   if(editions==null||!editions.Repeat(book,peer))return false;
   Collapsed.Add(book.Id);return true;
  }
  var prior=(previous??[]).Where(db.Items.ContainsKey).Select(id=>db.Items[id]).ToList();
  var rows=pool.Where(c=>c.Book.Id!=seed).DistinctBy(p=>p.Book.Id).ToArray();
  var books=rows.ToDictionary(c=>c.Book.Id,c=>c.Book);
  // Candidate lists are already bounded by the fetch plan. Keeping them
  // intact lets less frequent creators compete even on a crowded chart.
  var ranked=rows.Where(p=>editions==null||!prior.Any(m=>Repeat(p.Book,m)))
    .Select(p=>readyScores.TryGetValue(p.Book.Id,out var row)?row:Score(p)).OrderByDescending(x=>x.Value).ThenBy(x=>x.Offer.Id).ToList();
  if(adaptive&&RustCore.Available)return RankDesktop(ranked,count,prior,
    editions!=null&&settings.FilterEditions?(id,peer)=>Repeat(books[id],books[peer]):null);
  var picked=new List<Offer>();
  var repetitions=new Dictionary<int,double>();
  var history=new List<string[][]>();
  int returns=0;
  var counts=Types.Select(_=>new Dictionary<string,int>()).ToArray();
  void Track(string[][] features){
   history.Add(features);
   if(adaptive&&FamiliarCreator(features))returns++;
   for(int i=0;i<5;i++)foreach(var f in features[i])counts[i][f]=counts[i].GetValueOrDefault(f)+1;
   foreach(var x in ranked){
    int id=x.Offer.Id;
    repetitions[id]=Math.Max(repetitions.GetValueOrDefault(id),Similarity(x.Features,features));
   }
  }
  foreach(var b in prior)Track(Vector(b));
  double strength=mode==Feed.Similar?.72:1;
  int Repeats(Scored x,int type){
   int n=0;
   foreach(var label in x.Features[type])n=Math.Max(n,counts[type].GetValueOrDefault(label));
   return n;
  }
  bool HasCreator(Scored x)=>x.Features[3].Length>0||x.Features[4].Length>0;
  bool NewCreator(Scored x)=>HasCreator(x)&&(x.Features[3].Length>0?Repeats(x,3):Repeats(x,4))==0;
  while(picked.Count<count&&ranked.Count>0){
   int index=history.Count;
   // Interleave established interests and discovery. A single sum can
   // push every item from the weaker signal below the entire first page.
   // A collection spanning many creators already has room to diversify
   // among familiar interests. Runs of one artist call for more novelty.
   double share=Math.Clamp(.39+.25*creatorBreadth+.60*returnRate-.46*variety,.25,.94);
   bool revisit=DualProfile&&Math.Floor(index*share+.15)<Math.Floor((index+1)*share+.15);
   bool explore=index>0&&variety>0&&Math.Floor(index*variety+.45)<Math.Floor((index+1)*variety+.45);
   double Quality(Scored x){
    double rank=revisit?x.Familiarity:x.Value;
    if(index==0)return rank+x.Jitter*variety*8;
    double maxSim=repetitions.GetValueOrDefault(x.Offer.Id);
    int artist=Repeats(x,3),circle=Repeats(x,4),series=Repeats(x,2);
    bool same=false;
    foreach(var artistName in x.Features[3])if(Array.IndexOf(history[^1][3],artistName)>=0){same=true;break;}
    double scale=strength*(.64+variety*1.8);
    double penalty=Math.Min(36,artist*7+Math.Max(0,artist-1)*5)+Math.Min(10,circle*2)+Math.Min(8,series*1.8);
    penalty+=maxSim*(explore?23:12)+(same?17:0);
    // Let strong matches survive a second appearance. Consecutive items
    // and third or later items from one creator remain expensive.
    if(DualProfile&&!revisit){
     double taste=Math.Min(1,.27+variety*1.4);
     double repeat=artist<=1?artist*2:2+Math.Min(37,(artist-1)*13);
     penalty=repeat+Math.Min(8,circle*1.3)+Math.Min(5,series*1.1)
         +maxSim*(explore?19:10)*taste+(same?22:0);
    }
    if(adaptive){
     if(!revisit)penalty+=Breadth(x.Features,counts,index,returns)*(mode==Feed.Favorites?.62:1);
     // Keep the fourth and later slots costly, even when prior scores
     // saturate. This stays soft so a sparse pool can still fill a batch.
     penalty+=Math.Max(0,artist-2)*(mode==Feed.Favorites?43:19);
    }
    double bonus=Coverage(x.Features,counts,revisit)*(explore?1.45:.85);
    if(x.Interests.Length>0)bonus+=InterestGap(x.Interests,counts[0],index);
    if(NewCreator(x))bonus+=explore?13:2;
    if(adaptive&&mode==Feed.Similar)bonus*=.48;
    if(adaptive&&mode==Feed.Favorites&&!revisit)bonus*=.34+.22*repeatTrust;
    if(explore&&mode==Feed.Daily&&x.Offer.Rank.Today==0&&(x.Offer.Rank.Week>0||x.Offer.Rank.Total>0))bonus+=5;
    // A strong link to the reader's starting book still matters in a
    // discovery slot. No mandatory creator quota or forced random pick.
    double noise=explore?10:variety*26;
    if(adaptive&&mode==Feed.Favorites&&known>=12)noise*=.56;
    return rank+(bonus-penalty)*scale+x.Jitter*noise;
   }
   var best=ranked.MaxBy(Quality);ranked.Remove(best);
   var entry=best.Offer;
   if(revisit){
    foreach(int i in new[]{3,2,1,4,0}){
     string hit=best.Features[i].Where(profile[i].ContainsKey).MaxBy(tag=>profile[i][tag]*(i==0?Importance(tag):1));
     if(hit==null)continue;
     string why="偏好"+Names[i]+" · "+hit;
     entry=entry with{Why=[why,..entry.Why.Where(w=>!w.StartsWith("熟悉题材")&&!w.StartsWith("偏好"+Names[i]+" · ")).Take(2)]};
     break;
    }
   }
   else if(explore&&NewCreator(best))entry=entry with{Why=[best.Features[3].Length>0?"本轮新作者":"本轮新社团",..entry.Why.Take(2)]};
   picked.Add(entry);
   if(editions!=null&&settings.FilterEditions){
    var chosen=books[entry.Id];
    ranked.RemoveAll(x=>Repeat(books[x.Offer.Id],chosen));
   }
   if(picked.Count>=count)break;
   Track(best.Features);
  }
  return picked;
 }
}
