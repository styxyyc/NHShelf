#nullable disable
namespace NativeShelf.Bookshelf;

using System.Globalization;
using System.Text;

// Work identity is separate from recommendation similarity. Characters, tags,
// reading habits and chart scores cannot prove that two editions are the same.
sealed class EditionKey{
 public readonly Manga Book;
 public readonly HashSet<string> Titles=[],MainTitles=[],StrictTitles=[],Creators=[],Circles=[],Bylines=[];
 public readonly HashSet<string> Parts=[],Numbers=[];
 public readonly string Media;
 public readonly int Pages;
 public string Original="";
 public string Primary="",Heading="";
 readonly Dictionary<string,HashSet<string>> units=[];
 public bool Ambiguous;
 bool bilingual;
 public bool Collection=>Parts.Contains("omnibus");
 public readonly List<string> PagePhotos=[];
 public string Cover=>Book.Cover;
 const RegexOptions Options=RegexOptions.Compiled|RegexOptions.IgnoreCase|RegexOptions.CultureInvariant;
 static readonly Regex MediaPath=new(@"^galleries/([1-9]\d*)/(?:thumb|cover|\d+t)\.[\w.]+$",Options);
 static readonly Regex Event=new(@"^\s*[\(（](?:c\s*\d{1,4}|comi(?:c|k)et\s*\d+|comitia\s*\d+|comic1[^()]*|例大祭\d*)\)\s*",Options);
 static readonly Regex Credit=new(@"^\s*(?:\[(?<s>[^\[\]]{1,120})\]|【(?<s>[^【】]{1,120})】)\s*(?=\S)",Options);
 static readonly Regex Bracket=new(@"\[(?<s>[^\[\]]{1,160})\]|【(?<s>[^【】]{1,160})】|\((?<s>[^()]{1,160})\)",Options);
 static readonly Regex Alias=new(@"\s*[|｜]\s*|\s+(?:/|=)\s+",Options);
 static readonly Regex Locale=new(@"^(?:(?:英|韓|韩|中|西|露|仏|独|德|法|俄|越|和)(?:訳|译|譯)|(?:日本|中国|中國|英|韓国|韓國|韩国|法|英國|英国|スペイン|イタリア|ロシア|フランス|ドイツ|ポルトガル|ベトナム|インドネシア|タイ|ポーランド|トルコ|アラビア)(?:語|语)(?:訳|译|譯|版)?|(?:韓|韩|英|日|越|法|西|德|俄|泰|繁體中|简体中|簡體中)文(?:版)?|(?:korean|english|chinese|japanese|spanish|portuguese|russian|french|italian|vietnamese|thai|indonesian|german|polish|dutch|turkish)(?: version| edition| translation| translated| tl)?)$",Options);
 static readonly Regex Packaging=new(@"(?:漢化|汉化|翻[訳译譯]|翻譯|[簡简繁]體|简体|中文|修正|掃圖|扫图|嵌字|カラー化|digital|uncensored|decensored|censored|scanlat|translation|translated|^comic[\s　]|^revista\s|^magazine\s|^(?:dl|dlsite|web|fanbox|pixiv|patreon|raw|eng|chn|jp|cn|kr|ch|zh|es|en|fr|de|ko|ja|full color|カラー|無修|电子|電子|數位|数码|數碼|デジタル|配信)(?:[ 　_-]*版)?$)",Options);
 static readonly Regex Serial=new(@"(?<![\p{L}])(?:vol(?:ume)?|ch(?:ap(?:ter)?)?|episode|ep|part|pt|book|issue|season|act|side|no)(?:[. #:\-]*\d+(?:\.\d+)?|[. #:\-]+(?:[ivxlcdm]+|[a-z]|zero|one|two|three|four|five|six|seven|eight|nine|ten))\b|第\s*[\d一二三四五六七八九十百零〇壱弐参]+\s*[話话章卷巻集部冊册編篇回]|[\d一二三四五六七八九十]+[巻卷話话篇章]|(?:上|下|中|前|後|后|完結|完结)[巻卷編编篇册冊部]|番外|総集|總集|总集|合集|合本|完全版|全巻|全卷|続編|续集|續集|外伝|外传|外傳|おまけ|後日談|后日谈|(?<![\p{L}])(?:extra|bonus|omnibus|anthology|compilation|collection|sequel|prequel|special|omake|appendix|spinoff|side story|after story|remake|prologue|epilogue|final|ex)(?:\b|$)",Options);
 static readonly Regex HeadingBreak=new(@"\s*[|:]\s*|\s+[/=~\-–—]\s+",Options);
 static readonly Regex Generic=new(@"^(?:untitled|unknown|misc|gallery|illustration|artwork|image|comic|sketch|omake|sample|special|original|extra|fanart|volume|chapter|episode|collection|anthology|omnibus|artbook|compilation)(?:s|collection|book|gallery|\d)*$",Options);
 static readonly Regex Compilation=new(@"^(?:総集|總集|总集|合集|合本|omnibus|anthology|compilation|collection)$",Options);
 static readonly Regex Unit=new(@"(?:(?<=\s)|^)(?:vol(?:ume)?|ch(?:ap(?:ter)?)?|episode|ep|part|pt|book|issue|season|act|side|no)\.?\s*[-.#:]?\s*\d+(?:\.\d+)?\b|第?\s*[\d一二三四五六七八九十百零〇壱弐参]+\s*[話话章卷巻集部冊册編篇回]",Options);
 static readonly Regex TrailingPart=new(@"(?:^|[\s()\[\]【】\-])(?:[a-d]|[ivx]{1,6}|[上中下前後后])(?=$|[\s)\]】]+$)|[上中下前後后]$|\+$",Options);
 static readonly Regex Digit=new(@"\d+(?:[.]\d+)?",Options);
 static readonly Regex White=new(@"\s+",Options);
 static string Fold(string s){
  if(string.IsNullOrWhiteSpace(s))return "";
  s=s.Length>1000?"":s;
  try{s=s.Normalize(NormalizationForm.FormKC);}catch(ArgumentException){return "";}
  return White.Replace(s.ToLowerInvariant()," ").Trim();
 }
 static string Key(string s){
  var value=new StringBuilder(s.Length);
  foreach(char c in s){
   if(char.IsLetterOrDigit(c))value.Append(c);
   else if(c=='+')value.Append('+');
  }
  return value.ToString();
 }
 static string Name(string s)=>Key(Fold(s));
 static bool Format(string s)=>Locale.IsMatch(s.Trim())||Packaging.IsMatch(s.Trim());
 static void Tags(HashSet<string> set,IEnumerable<string> labels){
  foreach(var text in labels){
   string key=Name(text);
   if(key.Length>0&&key is not ("unknown" or "anonymous" or "various" or "variousartists" or "unknownartist" or "multipleartists" or "anthology" or "佚名" or "合同誌" or "不明" or "無名" or "合集"))set.Add(key);
  }
 }
 public EditionKey(Manga b){
  Book=b;
  Media=MediaPath.Match(b.Cover??"").Groups[1].Value;
  Pages=b.Pages>0?b.Pages:b.Thumbs.Length;
  Tags(Creators,b.Tags.GetValueOrDefault("artist",[]));Tags(Circles,b.Tags.GetValueOrDefault("group",[]));
  Tags(Circles,b.Tags.GetValueOrDefault("circle",[]));
  Parse(b.Title,false);Parse(b.JP,true);
  if(!string.IsNullOrWhiteSpace(b.Pretty)&&b.Pretty!=b.Title&&b.Pretty!=b.JP)Parse(b.Pretty,false,true);
  foreach(var file in b.Thumbs.Take(6))if(!string.IsNullOrEmpty(file))PagePhotos.Add(file);
 }
 void Parse(string raw,bool japanese,bool pretty=false){
  string s=Fold(raw);if(s=="")return;
  s=Event.Replace(s,"");bool authorConsumed=false;
  for(int i=0;i<5;i++){
   var match=Credit.Match(s);if(!match.Success)break;
   string credit=match.Groups["s"].Value;
   if(Unit.IsMatch(credit)||Serial.IsMatch(credit)||Regex.IsMatch(credit,@"^(?:\d+|[ivx]{1,6}|[上中下前後后])$"))break;
   if(!Format(credit)){
    if(authorConsumed)break;
    authorConsumed=true;
    if(!pretty&&Name(credit).Length>=2)Bylines.Add(Name(credit));
   }
   s=s[match.Length..];s=Event.Replace(s,"");
  }
  string Clean(string text,bool all)=>Bracket.Replace(text,m=>{
   string body=m.Groups["s"].Value;
   if(Format(body)&&!Unit.IsMatch(body)&&!Serial.IsMatch(body))return " ";
   if(Serial.IsMatch(body)||TrailingPart.IsMatch(" "+body)||Digit.IsMatch(body))return m.Value;
   return all?" ":m.Value;
  }).Trim();
  string clean=Clean(s,false);
  if(clean.Length==0)return;
  // A shortened title cannot prove identity, but it can specify an issue
  // missing from the two long names. Protect those numbers as well.
  if(!pretty||Digit.IsMatch(clean)||Serial.IsMatch(clean)||TrailingPart.IsMatch(clean)){
   foreach(var piece in Alias.Split(clean)){
    foreach(Match m in Digit.Matches(piece))Numbers.Add(m.Value.TrimStart('0') is {Length:>0} n?n:"0");
    foreach(Match m in Serial.Matches(piece)){
     string word=Key(m.Value);
     if(Digit.Match(word) is {Success:true} number){
      var kind=(word.StartsWith("vol")||word.StartsWith("book")||word.EndsWith("卷")||word.EndsWith("巻"))?"volume":
       (word.StartsWith("ch")||word.StartsWith("ep")||word.EndsWith("話")||word.EndsWith("话")||word.EndsWith("章"))?"chapter":
       word.StartsWith("season")?"season":word.StartsWith("part")||word.StartsWith("pt")?"part":"other";
      if(!units.TryGetValue(kind,out var numbers))units[kind]=numbers=[];
      numbers.Add(number.Value.TrimStart('0'));continue;
     }
     if(word.Length>0)Parts.Add(Compilation.IsMatch(word)?"omnibus":word);
    }
    foreach(Match m in TrailingPart.Matches(piece.Trim())){
     var word=Key(m.Value);
     if(word.Length>0)Parts.Add(word);
    }
   }
  }
  string full=Key(clean);
  if(full.Length>=2&&!pretty)MainTitles.Add(full);
  if(japanese&&full.Length>=2)Original=full;
  if(!japanese&&!pretty&&full.Length>=2){
   Primary=full;
   var heading=HeadingBreak.Split(clean,2);
   if(heading.Length==2){
    Heading=Key(heading[0]);
    static bool Cjk(string text)=>text.Any(c=>c>='\u3040'&&c<='\u9fff');
    bilingual=clean.Contains('|')&&Cjk(heading[0])!=Cjk(heading[1]);
   }
  }
  if(!pretty&&Alias.IsMatch(clean))Ambiguous=true;
  foreach(string piece in Alias.Split(clean)){
   string strict=Key(piece),loose=Key(Clean(piece,true));
   if(strict.Length>=2){Titles.Add(strict);if(!pretty)StrictTitles.Add(strict);}
   if(loose.Length>=2)Titles.Add(loose);
  }
  if(full.Length>=2)Titles.Add(full);
 }
 public bool PartConflict(EditionKey x){
  if(!Numbers.SetEquals(x.Numbers)||!Parts.SetEquals(x.Parts))return true;
  foreach(var (kind,values) in units)if(x.units.TryGetValue(kind,out var other)&&!values.SetEquals(other))return true;
  if(Heading.Length>=3&&Heading==x.Heading&&Primary!=x.Primary){
   // A long common title followed by translations in another script is
   // different from a shared heading with two different story subtitles.
   if(!(bilingual&&x.bilingual&&Heading.Length>=12&&SameOriginal(x)))return true;
  }
  return false;
 }
 public bool AuthorConflict(EditionKey x)=>Creators.Count>0&&x.Creators.Count>0&&!Creators.Overlaps(x.Creators);
 // Opposite named casts or source series are a reason to keep two
 // nominally identical books. Missing tags have no veto or positive value.
 public bool SubjectConflict(EditionKey x){
  bool Separate(string type){
   var a=Book.Tags.GetValueOrDefault(type,[]);var b=x.Book.Tags.GetValueOrDefault(type,[]);
   return a.Length>0&&b.Length>0&&!a.Intersect(b,StringComparer.OrdinalIgnoreCase).Any();
  }
  return Separate("parody")||Separate("character");
 }
 public bool AuthorMatch(EditionKey x)=>Creators.Overlaps(x.Creators);
 public bool CreditMatch(EditionKey x)=>AuthorMatch(x)||Bylines.Overlaps(x.Bylines)||Bylines.Overlaps(x.Creators)||Creators.Overlaps(x.Bylines);
 public int AliasLength(EditionKey x)=>Titles.Where(x.Titles.Contains).Select(t=>t.Length).DefaultIfEmpty().Max();
 public int MainLength(EditionKey x)=>MainTitles.Where(x.MainTitles.Contains).Select(t=>t.Length).DefaultIfEmpty().Max();
 public static bool Distinctive(string name){
  if(Generic.IsMatch(name))return false;
  int letters=0,cjk=0;
  foreach(var ch in name)if(char.IsLetter(ch)){letters++;if(ch>='\u3040'&&ch<='\u9fff')cjk++;}
  return letters>=8||letters>=4&&cjk>=3;
 }
 // For a bilingual title a component must be a complete title on the other
 // book. A shared series header on two different subtitles is inconclusive.
 public bool FullAlias(EditionKey x)=>MainTitles.Any(t=>Distinctive(t)&&x.StrictTitles.Contains(t))
   ||x.MainTitles.Any(t=>Distinctive(t)&&StrictTitles.Contains(t));
 public bool SameOriginal(EditionKey x)=>Distinctive(Original)&&Original==x.Original;
 public bool ConflictingOriginal(EditionKey x)=>Original!=""&&x.Original!=""&&Original!=x.Original
  &&!x.StrictTitles.Contains(Original)&&!StrictTitles.Contains(x.Original);
 public int Gap(EditionKey x)=>Math.Abs(Pages-x.Pages);
 public bool ComparableSize(EditionKey x,bool expanded=false){
  int n=Math.Min(Pages,x.Pages);
  if(n<1)return false;
  int tolerance=n<8?0:expanded?Math.Clamp(n/5,4,12):Math.Clamp(n/8,2,6);
  return Gap(x)<=tolerance;
 }
 // A collection may include the same name in two scripts. Never collapse
 // different subtitles on prefix similarity, including near-identical names.
 public bool CollectionAlias(EditionKey x){
  if(!Collection||!x.Collection)return false;
  foreach(var a in StrictTitles)foreach(var b in x.StrictTitles)
   if(Math.Min(a.Length,b.Length)>=7&&Math.Max(a.Length,b.Length)>=Math.Min(a.Length,b.Length)*1.35&&
      (a.Contains(b)||b.Contains(a)))return true;
  return false;
 }
}
