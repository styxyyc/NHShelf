#nullable disable
namespace NativeShelf.Bookshelf;

using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Formats.Png;

// Synthetic fixtures only. No account, external requests or real gallery files.
internal partial class Shelf{
 static Manga Story(int id,string title,string jp="",int pages=32,string artist="白露"){
  var b=new Manga{Id=id,Title=title,JP=jp,Pages=pages,Likes=540,Cover=$"galleries/{id}/thumb.webp"};
  b.Tags=new(){["tag"]=["夏日","旅行","城市"],["group"]=["星空社"],["parody"]=["星海漫游"],["character"]=["小树"],["language"]=["chinese"]};
  if(artist!="")b.Tags["artist"]=[artist];
  return b;
 }
 static void CheckIdentity(){
  var lib=new Library();
  var index=lib.Editions;
  bool Same(Manga a,Manga b){
   var x=index.Explain(index.Key(a),index.Key(b));var y=index.Explain(index.Key(b),index.Key(a));
   Assert((x==null)==(y==null),"comparison must be symmetric");
   return x!=null;
  }
  string original="星空の下の手紙";
  var main=Story(1,"(C104) [白露] Letters from the Stars [English] [Digital]",original);
  var other=Story(2,"【汉化】[白露] 星の信件 [DL版]",original+" [中国翻訳]",34);
  Assert(Same(main,other),"different scripts, common original");
  foreach(var mark in new[]{"英訳","日本語","中国語","韓国語","英文版","English","French","Digital","DL版"}){
   Assert(Same(main,Story(2,"海辺からの手紙",original+" ["+mark+"]")),"explicit locale suffix "+mark);
  }
  Assert(!Same(Story(1,"An Evening in Town [English Garden]"),Story(2,"An Evening in Town [English River]")),"descriptive suffix not a language marker");
  Assert(Same(Story(1,"A Letter From The Sea | 大海の手紙",original),Story(2,"A Letter From The Sea | 來自海洋的信",original)),"same long heading and original, translated alias");
  Assert(!Same(Story(1,"North Passage | Wind",original),Story(2,"North Passage | Rain",original)),"different named story in the same series");
  Assert(Same(Story(1,"[白露] ＳＴＡＲＳ　ａｎｄ　ＬＥＴＴＥＲＳ [English]"),Story(2,"Stars And Letters [中文]")),"width case and punctuation");
  Assert(Same(Story(1,"(COMITIA 123) [白露] 星海の旅日記 | The Travel Journal"),Story(2,"[白露] The Travel Journal [Digital]")),"full alias to single name");
  Assert(Same(Story(1,"[White Sky] First Light Over The Hill [Chinese]","",20,""),Story(2,"[White Sky] First Light Over The Hill","",21,"")),"matching byline, no tags");
  Assert(!Same(Story(1,"The Journey Home"),Story(2,"The Journey Hope")),"one letter different");
  Assert(!Same(Story(1,"The Journey Home"),Story(2,"The Journey Home",artist:"另一作者")),"different creator");
  foreach(var type in new[]{"character","parody"}){
   var changed=Story(4,"Letters from the Stars",original);
   changed.Tags[type]=["另一组"];
   Assert(!Same(main,changed),"different series or cast stays eligible "+type);
   changed.Tags.Remove(type);
   Assert(Same(main,changed),"missing tags give no negative evidence "+type);
  }
  Assert(!Same(Story(1,"The Journey Home",artist:""),Story(2,"The Journey Home",artist:"")),"no credit");
  Assert(!Same(Story(1,"The Journey Home",pages:0),Story(2,"The Journey Home")),"unknown length");
  Assert(!Same(Story(1,"星空"),Story(2,"星空")),"short and ambiguous");
  Assert(!Same(Story(1,"The Journey Home",pages:8),Story(2,"The Journey Home",pages:86)),"anthology size difference");
  Assert(!Same(Story(1,"The Journey Home","星空の下の手紙"),Story(2,"The Journey Home","星空の下の時計")),"translation title reused");
  Assert(!Same(Story(1,"The Journey Home | North"),Story(2,"The Journey Home | South")),"shared heading");
  Assert(!Same(Story(1,"[白露] [The West] Star Tours"),Story(2,"[白露] [The East] Star Tours")),"different bracketed subtitles");
  Assert(!Same(Story(1,"Sky Routes - Winter","星空の旅物語"),Story(2,"Sky Routes - Summer","星空の旅物語")),"same series field, named subtitle");
  Assert(!Same(Story(1,"[A Team] Star Tours"),Story(2,"[B Team] Star Tours")),"ambiguous credits");
  Assert(!Same(Story(1,"Untitled Collection"),Story(2,"Untitled Collection")),"generic label");
  Assert(!Same(Story(1,"North wind","",32,"Various Artists"),Story(2,"North wind","",32,"Various Artists")),"generic credit ignored");
  var a=Story(1,"冬日的遠方來信");var b=Story(2,"夏日的遠方來信");
  b.Pretty=a.Pretty="遠方來信";
  Assert(!Same(a,b),"pretty title is a hint, not proof");
  var v1=Story(41,"The Winter Garden",original);var v2=Story(42,"The Winter Garden",original);
  v1.Pretty="The Winter Garden Vol.1";v2.Pretty="The Winter Garden Vol.2";
  Assert(!Same(v1,v2),"distinct issue visible only in shortened titles");
  a.Cover="galleries/9001/cover.webp";b.Cover="galleries/9001/thumb.webp";
  Assert(!Same(a,b),"same cover path alone");
  b.Title=a.Title;b.Pages=0;
  Assert(Same(a,b),"same gallery folder supported by full title");
  var cases=new (string first,string second)[]{
   (" Vol. 1"," Vol. 2"),(" Ch 17"," Ch 18"),(" 第十話"," 第十一話"),(" 第一部"," 第二部"),
   (" 上巻"," 下巻"),(" 上"," 中"),(" 前編"," 後編"),(" [上]"," [下]"),(" 前篇"," 後篇"),
   (" part ii"," part iii"),(" Ⅰ"," Ⅱ"),(" A"," B"),(" Part A"," Part B"),(" Part 1",""),
   (""," シーズン 2"),(""," 番外編"),(""," 外伝"),(""," (Side Story)"),(""," [Bonus]"),
   (""," [English - Bonus]"),(""," 総集編"),(""," 合集"),(""," [Complete Collection]"),
   (""," 完全版"),(""," 後日談"),(""," +"),(" 1"," 1.5"),(" 1-2"," 1-3"),
   (" Vol.1 Ch.2"," Vol.2 Ch.1"),(" [Chapter 1]"," [Chapter 2]"),(" Episode Zero"," Episode One"),
  };
  var shared=MakePrint(4);
  foreach(var (first,second) in cases){
   var left=Story(10,"The Journey Home"+first,original);
   var right=Story(11,"The Journey Home"+second,original);
   index.Images.Set(left.Cover,shared);index.Images.Set(right.Cover,shared);
   Assert(!Same(left,right),"part conflict retained "+first+" vs "+second);
  }
  for(int i=0;i<150;i++){
   var one=Story(100+i,"晨曦之旅 第"+i+"話",original);
   var two=Story(500+i,"晨曦之旅 第"+(i+1)+"話",original);
   Assert(!Same(one,two),"numbered episodes stay available");
  }
  var form=JsonSerializer.SerializeToElement(new{id=633,english_title="A New Horizon",pretty_title="Horizon",japanese_title=original});
  var meta=Manga.Read(form);
  Manga.Read(JsonSerializer.SerializeToElement(new{id=633,tag_ids=new[]{8}}),meta);
  Assert(meta.Pretty=="Horizon"&&meta.Title=="A New Horizon"&&meta.JP==original,"legacy sparse list preserves names");
  lib.Items[main.Id]=main;lib.Favorites.Add(1);index.Refresh();
  Assert(index.Reject(other)&&lib.Explore.EditionLog[2].Reference==1&&lib.Explore.Votes.Count==0&&!lib.Items.ContainsKey(2),"auditable, no library or taste side effects");
  lib.Explore.FilterEditions=false;Assert(!index.Reject(other),"opt out");lib.Explore.FilterEditions=true;
  lib.Explore.KeepSeparate.Add(2);Assert(!index.Reject(other),"manual exception");
  lib.Explore.OtherEditions[2]=new(DateTimeOffset.UtcNow,false);
  Assert(lib.Explore.Blocked(lib,[],DateOnly.FromDateTime(DateTime.Today),0).Contains(2),"exception never defeats manual block");
  lib.Explore.KeepSeparate.Clear();lib.Explore.OtherEditions.Clear();
  main.Tags["artist"]=["另一作者"];index.Refresh();Assert(!index.Reject(other),"resolved creator disagreement invalidates index");
  main.Tags["artist"]=["白露"];index.Refresh();Assert(index.Reject(other),"changed credits re-checked");
  var temp=new Library();temp.Items[main.Id]=main;temp.Editions.Refresh();
  Assert(!temp.Editions.Reject(other)&&temp.Editions.Reject(other,main.Id),"reading seed aliases");
  temp.Explore.OtherEditions[1]=new(DateTimeOffset.Now,true);temp.Editions.Refresh();
  Assert(temp.Editions.Reject(other),"manual marks anchor further editions");
  temp.Explore.OtherEditions.Clear();temp.Editions.Refresh();
  Assert(!temp.Editions.Reject(other),"automatic decisions never become anchors");
  var unknown=new Library();unknown.Explore.Collected.Add(10);
  var untagged=unknown.Items[10]=Story(10,"The Book of Waves",original,artist:"");
  untagged.TagIds=[13];unknown.Editions.Refresh();
  Assert(!unknown.Editions.Reject(other),"title with unavailable credit");
  unknown.Labels[13]=new("artist","白露");unknown.Editions.Refresh();
  Assert(unknown.Editions.Reject(other),"newly resolved references participate");
  var corrected=Story(3,"Names From Far Away",original);
  Assert(index.Reject(corrected),"record before capacity");
  lib.Explore.KeepSeparate.Add(3);
  for(int i=0;i<125;i++)Assert(index.Reject(Story(800+i,"Alternate name",original)),"duplicate for log");
  Assert(lib.Explore.EditionLog.Count==101&&lib.Explore.EditionLog.ContainsKey(3),"bounded log preserves explicit corrections");
  Assert(!lib.Explore.Seen.ContainsKey(3)&&!lib.Explore.Collected.Contains(3)&&!lib.Explore.Votes.ContainsKey(3),"no unintended feedback");
 }
 static byte[] Pixels(int seed){
  byte[] data=new byte[272];new Random(seed).NextBytes(data);
  return data;
 }
 static PagePrint MakePrint(int seed)=>PagePrint.FromPixels(Pixels(seed));
 static void CheckEditionPhotos(string root){
  string loc=Path.Combine(root,"testprints45");Directory.CreateDirectory(Path.Combine(loc,"thumbs"));
  var lib=new Library();var index=lib.Editions;var pictures=index.Images;
  var left=Story(201,"A Journey to the North");var right=Story(202,"北方星辰的故事");
  var front=MakePrint(1);var changed=Pixels(1);
  for(int i=0;i<changed.Length;i+=23)changed[i]=(byte)Math.Min(255,changed[i]+8);
  Assert(front.Matches(PagePrint.FromPixels(changed))&&!front.Matches(MakePrint(8)),"minor image changes vs unrelated");
  Assert(PagePrint.FromPixels(new byte[272])==null&&PagePrint.FromPixels(new byte[40])==null,"blank and invalid excluded");
  pictures.Set(left.Cover,front);pictures.Set(right.Cover,front);
  bool Same()=>index.Explain(index.Key(left),index.Key(right))!=null;
  Assert(!Same(),"same creator, tags, length and cover alone");
  left.Thumbs=["front","p1","p2"];right.Thumbs=["front2","extra","q1","q2"];
  pictures.Set("front",front);pictures.Set("front2",front);
  pictures.Set("p1",MakePrint(2));pictures.Set("q1",MakePrint(2));
  Assert(!Same(),"one non-cover page insufficient");
  pictures.Set("p2",MakePrint(2));pictures.Set("q2",MakePrint(2));
  Assert(!Same(),"duplicated scan cannot count twice");
  pictures.Set("p2",MakePrint(3));pictures.Set("q2",MakePrint(3));Assert(Same(),"two aligned pages shifted by one credit");
  pictures.Set("q2",MakePrint(5));right.Title=left.Title;
  Assert(!Same(),"conflicting interior overrides equal title and cover");
  pictures.Set("q2",MakePrint(3));right.Title=left.Title+" Vol 2";
  Assert(!Same(),"different volumes protected with identical pictures");
  right.Title="Another long full name";
  void Write(string key,int seed){
   using var im=new SixLabors.ImageSharp.Image<L8>(170,160);
   var cells=Pixels(seed);
   for(int y=0;y<160;y++)for(int x=0;x<170;x++)im[x,y]=new L8(cells[(y/10)*17+x/10]);
   using var stream=File.Create(Engine.CachePath(loc,key));im.Save(stream,new PngEncoder());
  }
  string[] Photos(int id)=>Enumerable.Range(1,3).Select(n=>$"galleries/{id}/{n}t.png").ToArray();
  left.Thumbs=Photos(201);right.Thumbs=Photos(202);
  Write(left.Cover,1);Write(right.Cover,1);
  foreach(var b in new[]{left,right})for(int i=0;i<3;i++)Write(b.Thumbs[i],i+1);
  lib.Items[201]=left;lib.Favorites.Add(201);
  var load=index.Prepare(loc,[right],0,default);Pump(()=>load.IsCompleted);load.GetAwaiter().GetResult();
  Assert(index.Reject(right)&&lib.Explore.EditionLog[202].Reason.Contains("内页"),"local thumbnail pipeline");
  string bad=Path.Combine(loc,"bad.webp");File.WriteAllText(bad,"unavailable");
  Assert(PagePrint.Load(bad)==null,"corrupt image is not evidence");
  var cancel=new CancellationTokenSource();cancel.Cancel();var job=index.Prepare(loc,[left],0,cancel.Token);Pump(()=>job.IsCompleted);Assert(job.IsCanceled,"cancellation");
 }
}
