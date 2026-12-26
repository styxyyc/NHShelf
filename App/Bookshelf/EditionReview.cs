#nullable disable
namespace NativeShelf.Bookshelf;

internal partial class Shelf{
 const int ReviewsPerPage=5;
 void KeepEdition(EditionSkip review){
  int id=review.Candidate.Id;
  if(!Picks.KeepSeparate.Remove(id))Picks.KeepSeparate.Add(id);
  db.SaveExplore(home);
  Note(Picks.KeepSeparate.Contains(id)?"已恢复候选资格，下轮仍会应用你的其他筛选。":"已撤销恢复，下轮将重新判断。");
 }
 void EditionReview(StackPanel items,int start,Action<int> change){
  var records=Picks.EditionLog.Values.OrderByDescending(x=>x.At).ThenByDescending(x=>x.Candidate.Id).ToArray();
  string explanation=Picks.FilterEditions?"仅自动跳过有多项证据的同作。恢复后，这本书可再次参与推荐。":"自动去重已关闭。这里仍可查看此前跳过的版本。";
  Txt(items,explanation,13,muted,false,new Thickness(0,0,0,12));
  if(records.Length==0){Txt(items,"尚无自动跳过的作品",14,ink,true,new Thickness(0,12,0,0));return;}
  start=Math.Clamp(start,0,(records.Length-1)/ReviewsPerPage*ReviewsPerPage);
  foreach(var review in records.Skip(start).Take(ReviewsPerPage)){
   var m=review.Candidate;
   bool restored=Picks.KeepSeparate.Contains(m.Id);
   var card=new StackPanel();
   Box(items,card,13);
   var heading=Add(card,new DockPanel());
   Right(heading,Txt(null,review.At.LocalDateTime.ToString("MM-dd HH:mm"),12,muted));
   SingleLine(Txt(heading,(restored?"已恢复":"已跳过")+"   ·   "+review.Reason,12,restored?muted:Highlight,true));
   SingleLine(Txt(card,$"#{m.Id}    {m.Name()}",14,ink,true,new Thickness(0,7,0,5)));
   SingleLine(Txt(card,$"{review.Source}    #{review.Reference}    {review.ReferenceTitle}",13,muted));
   var actions=Row(card);actions.Margin=new Thickness(0,10,0,0);
   Btn(actions,"对照两版",()=>CompareEdition(review,start));
   Btn(actions,restored?"撤销恢复":"恢复推荐",()=>{KeepEdition(review);change(start);},false,!Picks.OtherEditions.ContainsKey(m.Id))
    .ToolTip="只影响自动去重。已收藏、手动标记、近期看过和你排除的作品仍会跳过。";
   foreach(Button btn in actions.Children)btn.Padding=new Thickness(12,5,12,5);
  }
  Txt(items,"自动记录保留最近 100 条，手动恢复的记录另外保留。",12,muted);
  Btn(drawerActions,"上一页",()=>change(start-ReviewsPerPage),false,start>0);
  Txt(drawerActions,$"{start/ReviewsPerPage+1} / {(records.Length+ReviewsPerPage-1)/ReviewsPerPage}",13,muted,false,new Thickness(3,0,10,0));
  Btn(drawerActions,"下一页",()=>change(start+ReviewsPerPage),false,start+ReviewsPerPage<records.Length);
 }
 // Comparing records is offline. Only the explicit details action uses
 // normal gallery-loading behavior, with the same cache and cooldown.
 void CompareEdition(EditionSkip review,int start){
  Pane("版本对照");
  var token=detail.Token;
  int id=review.Candidate.Id;
  bool suggested=start<0;
  var candidate=db.Items.GetValueOrDefault(id)??review.Candidate;
  var original=db.Items.GetValueOrDefault(review.Reference)??new Manga{Id=review.Reference,Title=review.ReferenceTitle};
  var note=new StackPanel();
  Box(drawer,note);
  Txt(note,review.Reason,15,Highlight,true);
  Txt(note,"只显示本机缓存。点击「查看详情」可进一步核对内页。",12,muted,false,new Thickness(0,6,0,0));
  var pair=Add(drawer,new UniformGrid{Columns=2,Rows=1});
  async Task Column(Manga book,string label,int side){
   var card=Add(pair,new StackPanel{Margin=side==0?new Thickness(0,4,8,0):new Thickness(8,4,0,0)});
   Txt(card,$"{label}   ·   #{book.Id}",13,Highlight,true,new Thickness(0,0,0,10));
   var slot=Add(card,new Grid{Height=216,Background=ColorOf(soft)});
   var empty=Txt(slot,"本机暂无封面",13,muted);empty.TextAlignment=TextAlignment.Center;
   var cover=Add(slot,new Image{Stretch=Stretch.Uniform,Height=216});
   SingleLine(Txt(card,(book.Pages>0?$"{book.Pages} 页":"页数未知")+(book.Tag("language")!=""?"   ·   "+book.Tag("language"):""),13,muted,false,new Thickness(0,10,0,6)));
   var author=book.Tag("artist");
   SingleLine(Txt(card,"作者    "+(author!=""?author:"未标注"),13,ink,true));
   var action=Btn(card,"查看详情",()=>{
    if(!db.Items.ContainsKey(book.Id))db.Items[book.Id]=EditionSkip.Summary(book);
    ShowBook(db.Items[book.Id]);
    var back=Btn(null,"返回对照",()=>CompareEdition(review,start));
    back.Padding=new Thickness(9,7,9,7);drawerActions.Children.Insert(0,back);
   });
   action.HorizontalAlignment=HorizontalAlignment.Left;action.Margin=new Thickness(0,10,0,5);
   Txt(card,book.Name(),14,ink,true,new Thickness(0,7,0,0));
   if(book.JP!=""&&book.JP!=book.Name())Txt(card,book.JP,13,muted,false,new Thickness(0,7,0,0));
   if(book.Cover==""||!db.Covers||!Engine.Cached(home,book.Cover))return;
   try{
    var pic=await engine.Picture(home,book.Cover,265,token,true);
    if(token.IsCancellationRequested||pic==null)return;
    cover.Source=pic;empty.Visibility=Visibility.Collapsed;
   }catch(OperationCanceledException){}
    catch(Exception ex){if(!token.IsCancellationRequested)empty.ToolTip=ex.Message;}
  }
  reading=Task.WhenAll(Column(candidate,Picks.KeepSeparate.Contains(id)?"已恢复":"候选作品",0),Column(original,review.Source,1));
  if(suggested){
   Btn(drawerActions,"保留推荐",ClosePane,true);
   Btn(drawerActions,"已收藏其他版本",()=>{
    if(Journey?.Current!=id)return;
    ToggleEdition(id);ClosePane();
   },false,Journey?.Current==id&&!Picks.OtherEditions.ContainsKey(id)&&!IsSaved(id))
     .ToolTip="手动标记已藏同作，并联动多推这类。当前作品保留在原位。";
   return;
  }
  Btn(drawerActions,"返回记录",()=>ExploreHistory(4,start));
  Btn(drawerActions,Picks.KeepSeparate.Contains(id)?"撤销恢复":"不同作品，恢复推荐",()=>{KeepEdition(review);ExploreHistory(4,start);},true,!Picks.OtherEditions.ContainsKey(id));
 }
}
