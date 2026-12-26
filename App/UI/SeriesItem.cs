using NativeShelf.Bookshelf;
using static NativeShelf.UI.Elements;

namespace NativeShelf.UI;

public partial class Shell
{
    FrameworkElement SeriesItem(SeriesRow item,SeriesPage page,Place at,bool loading,CancellationToken ct,Action repaint)
    {
        var hit=item.Hit;
        var book=hit.Book;
        var card=book.Info;
        var row=Columns(-1,0);
        var left=Columns(65,-1);
        PhotoSlot(left,Photo(TrackingImage(card),true,168,ct),60,84);
        var text=left.Put(new StackPanel().Gap(12),1);
        text.VerticalAlignment=VerticalAlignment.Center;
        string kind=hit.Kind switch
        {
            Relation.Source=>"当前作品", Relation.Collection=>"合集", Relation.Extra=>"续篇 / 番外",
            Relation.Possible=>"待核对",Relation.Edition=>"其他版本",_=>"分集"
        };
        var badges=text.Put(Row());
        string part=hit.Title.PartName;
        if(part!="无卷号"&&part.Length>0)
        {
            var label=badges.Put(Label(part,14,Ink,true).Gap(right:10));
            label.MaxWidth=compact?104:175;label.ToolTip=part;
        }
        if(hit.Suggest)badges.Put(Badge("待补",Primary,Tint).Gap(right:5));
        if(hit.Kind is Relation.Possible)
            badges.Put(Badge(kind,"#95631D","#FFF2D6").Gap(right:5));
        else if(hit.Kind is Relation.Source or Relation.Edition||part=="无卷号")badges.Put(Badge(kind).Gap(right:5));
        if(hit.Saved)badges.Put(Badge("已收藏","#137858","#E4F7EE").Gap(right:5));
        if(hit.Local)badges.Put(Badge("已下载").Gap(right:5));
        else if(Desk.InQueue(hit.Id))badges.Put(Badge("队列中").Gap(right:5));
        if(hit.Preferred)badges.Put(Badge("首选",Primary,Tint).Gap(right:5));
        if(hit.Corrected&&!compact)badges.Put(Badge("已修正").Gap(right:5));
        string language=LanguageFor(card,book.Labels);
        text.Put(SelectableLabel(card.Title,14,Ink,true).Gap(top:4)).ToolTip=card.Title;
        string why=string.Join("  ·  ",new[]{"#"+hit.Id,language,hit.Title.EditionText,card.NumPages>0?card.NumPages+" 页":"",hit.Reason}.Where(s=>s!=""));
        text.Put(SelectableLabel(why,12,Muted).Gap(top:2)).ToolTip=why;
        var open=row.Put(NavigationRow(left,()=>Open(card),card.Title));
        open.PreviewMouseDown+=(_,e)=>{if(e.ChangedButton==MouseButton.Middle){e.Handled=true;Open(card,background:true);}};
        var tools=row.Put(new StackPanel{VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Right}.Gap(5,0,4),1);
        var actions=tools.Put(Row());actions.HorizontalAlignment=HorizontalAlignment.Right;
        var secondary=tools.Put(Row().Gap(top:4));secondary.HorizontalAlignment=HorizontalAlignment.Right;
        SeriesOptions(secondary,item,page,at,ct,repaint,loading);
        if(hit.Saved&&hit.Local)
            actions.Put(ActionButton("阅读",()=>Open(card,true),"book",outline:true));
        if(!hit.Saved&&!hit.Hidden)
        {
            var heart=actions.Put(ActionButton("收藏",null,"heart",outline:true).Gap(right:7));
            heart.ToolTip="收藏到官网";heart.Padding=new(10,6,10,6);
            heart.IsEnabled=Desk.FavoriteUnavailable==null;
            if (Desk.FavoriteUnavailable is string reason)
            {
                heart.ToolTip=reason;
                ToolTipService.SetShowOnDisabled(heart,true);
            }
            heart.Click+=async (_,_)=>{
                if(!Api.Authorized){Go(new(Area.Settings));Note("在设置里连接账号后即可收藏");return;}
                if(changing.Contains(hit.Id)||Desk.EditingFavorite(hit.Id)){Note("正在确认这本作品的收藏状态");return;}
                if(Desk.HasFavorite(hit.Id)){if(refreshSeriesMarks!=null)await refreshSeriesMarks();return;}
                heart.IsEnabled=false;
                changing.Add(hit.Id);
                try
                {
                    Desk.ObserveSeries(book);
                    await Desk.ChangeFavorite(hit.Id,true,fromReader:true,verifyExisting:true);
                    if(!ct.IsCancellationRequested)Note("已确认官网收藏");
                }
                catch(Exception e){if(!ct.IsCancellationRequested){heart.IsEnabled=true;Note(UserError.Explain(e));}}
                finally{changing.Remove(hit.Id);}
            };
        }
        if(Desk.Eligible(hit.Id)&&!hit.Hidden)
        {
            bool chosen=Picked(hit.Id);
            var pick=actions.Put(ActionButton(chosen?"已选":"加入已选",()=>
            {
                if(Picked(hit.Id))TogglePick(card);
                else {Desk.SelectSeries([book]);UpdateSelected();Note("已加入选择 · 共 "+Desk.SelectedCount+" 本");}
                repaint();
            },chosen?"check":"plus",active:chosen,outline:!chosen));
            pick.ToolTip=chosen?"移出已选":"加入已选清单";
        }
        if(hit.Kind!=Relation.Source&&!hit.Saved)
        {
            var mute=secondary.Put(ActionButton(hit.Hidden?"恢复":"忽略",()=>
            {
                if(hit.Hidden)Track.Hidden.Remove(hit.Id);else Track.Hidden.Add(hit.Id);
                Desk.SaveTracking();revision++;
                RefreshSeriesChoices();
                Note(hit.Hidden?"已恢复这本作品":"已忽略，在「已忽略」中可以恢复");
            }).Gap(left:5));
            mute.ToolTip=hit.Hidden?"恢复这本作品":"忽略这本作品";
            mute.Padding=new(8,4,8,4);
            mute.IsEnabled=!loading;
        }
        if(secondary.Children.Count==0)secondary.Visible(false);
        var shell=Box(row,item.Child?"#F8F9FB":Surface,10,6,Line);
        if(item.Child)
        {
            shell.Margin=new(22,0,0,0);
            shell.BorderThickness=new(3,1,1,1);
            // Tiles sets an explicit width. Apply the inset inside that width.
            return new Border{Child=shell};
        }
        return shell;
    }
}
