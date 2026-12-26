using System.Windows.Controls.Primitives;
using static NativeShelf.UI.Elements;

namespace NativeShelf.UI;

internal sealed record OnlineRule(string Language="",int Min=0,int Max=0,int Likes=0,int? Ceiling=null,
    string Author="",string Include="",string Exclude="",int Status=0,int Progress=0,int Order=0)
{
    internal static readonly OnlineRule Any=new();
    internal bool UsesTags=>Author!=""||Include!=""||Exclude!="";
    internal static readonly string[] Languages=["全部语言","中文","日文","英文","韩文","无文字","其他","未知"];
    static string[] Terms(string value)=>value.Split([',','，','、','\n'],StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries);
    static bool Has(string value,string term)=>value.Contains(term,StringComparison.OrdinalIgnoreCase);
    internal bool Match(Card card,string language,OnlineLabels? data)
    {
        if(card.NumPages<Min||Max>0&&card.NumPages>Max||card.NumFavorites<Likes||card.NumFavorites>Ceiling)return false;
        if(data!=null&&!data.Language.Contains("未知"))language=data.Language;
        if(Language=="其他")
        {
            if(Languages.Skip(1).Where(x=>x!="其他").Any(x=>Has(language,x)))return false;
        }
        else if(Language!=""&&!Has(language,Language))return false;
        if(!UsesTags)return true;
        if(data==null||Author!=""&&!data.Authors.Any(a=>Has(a,Author)))return false;
        if(Include!=""&&!Terms(Include).All(term=>data.Tags.Any(tag=>Has(tag,term))))return false;
        return Exclude==""||data.Complete&&!Terms(Exclude).Any(term=>data.Tags.Any(tag=>Has(tag,term)));
    }
}

public partial class Shell
{
    internal Popup? OnlinePopup {get;private set;}
    IEnumerable<Card> FilterOnline(IEnumerable<Card> cards,Place at)
    {
        var rule=at.Refine;
        if(rule==OnlineRule.Any)return cards;
        bool Matches(Card card)
        {
            int id=card.Id;
            if(!rule.Match(card,LanguageFor(card),at.Labels.GetValueOrDefault(id)))return false;
            var entry=Store.Find(id);
            int read=entry?.Page??0;
            if(rule.Progress!=0&&rule.Progress!=(read==0?1:read>=card.NumPages?3:2))return false;
            return rule.Status switch
            {
                1=>Desk.HasFavorite(id),2=>!Desk.HasFavorite(id),3=>entry?.Saved>0,
                4=>entry?.File!=null,5=>entry?.File==null,6=>Desk.InQueue(id),7=>Desk.IsSelected(id),_=>true
            };
        }
        var visible=cards.Where(Matches);
        return rule.Order switch
        {
            1=>visible.OrderByDescending(c=>c.NumPages),2=>visible.OrderBy(c=>c.NumPages),
            3=>visible.OrderByDescending(c=>c.NumFavorites),4=>visible.OrderBy(c=>c.Title,StringComparer.CurrentCultureIgnoreCase),
            _=>visible
        };
    }
    async Task LoadLabels(Place at,IEnumerable<Card> cards,CancellationToken ct)
    {
        var todo=cards.Where(c=>!at.Labels.ContainsKey(c.Id)).ToArray();
        if(todo.Length==0)return;
        var results=await OnlineLabels.Resolve(Api,todo,Desk.LocalTags,ct);
        ct.ThrowIfCancellationRequested();
        if(at.Labels.Count>400)at.Labels.Clear();
        foreach(var labels in results)at.Labels[labels.Id]=labels;
        if(results.Any(x=>!x.Complete))Note("部分作品标签不完整，排除标签时将跳过这些作品。");
    }
    void RefinePopup(FrameworkElement owner,Place at,Action<OnlineRule> change,CancellationToken ct)
    {
        var (popup,form)=PopupList(owner,"详细筛选");
        if(OnlinePopup!=null)OnlinePopup.IsOpen=false;
        OnlinePopup=popup;
        var current=at.Refine;
        var content=new StackPanel();
        form.Put(Scroll(content)).MaxHeight=Math.Clamp(ActualHeight-240,195,435);
        content.Put(Label("只筛选已加载作品，翻页沿用。标签按需批量补全。",12,Muted).Gap(bottom:8));
        ComboBox Choice(string label,string[] values,int index)
        {
            var row=content.Put(Columns(84,-1).Gap(bottom:6));
            row.Put(Label(label,13,Muted));
            var box=row.Put(new ComboBox{ItemsSource=values,SelectedIndex=Math.Max(0,index),Height=33,Padding=new(7,4,7,4),ToolTip=label},1);
            System.Windows.Automation.AutomationProperties.SetName(box,label);
            return box;
        }
        static TextBox Input(string label,string value,int max=200)
        {
            var box=new TextBox{Text=value,MaxLength=max,Height=33,ToolTip=label};
            System.Windows.Automation.AutomationProperties.SetName(box,label);return box;
        }
        TextBox Field(string label,string value)
        {
            var row=content.Put(Columns(84,-1).Gap(bottom:6));
            row.Put(Label(label,13,Muted));return row.Put(Input(label,value),1);
        }
        (TextBox,TextBox) Range(string label,string units,int lower,int? upper)
        {
            var row=content.Put(Columns(84,-1,32,-1).Gap(bottom:6));
            row.Put(Label(label,13,Muted));
            var first=row.Put(Input("最少"+units,lower>0?lower.ToString():"",10),1);
            row.Put(Label("至",13,Muted),2).HorizontalAlignment=HorizontalAlignment.Center;
            var last=row.Put(Input("最多"+units,upper?.ToString()??"",10),3);return(first,last);
        }
        var lang=Choice("作品语言",OnlineRule.Languages,Array.IndexOf(OnlineRule.Languages,current.Language));
        var order=Choice("结果排序",["原始顺序","页数从多到少","页数从少到多","收藏数从多到少","按标题"],current.Order);
        var (min,max)=Range("页数范围","页数",current.Min,current.Max==0?null:current.Max);
        var (low,high)=Range("收藏数","收藏",current.Likes,current.Ceiling);
        var state=Choice("书库状态",["不限状态","已收藏","未收藏","稍后阅读","电脑已有","电脑未下载","已排队","已选择"],current.Status);
        var progress=Choice("阅读状态",["不限进度","未读","阅读中","已读完"],current.Progress);
        var author=Field("作者",current.Author);
        var include=Field("包含标签",current.Include);
        var exclude=Field("排除标签",current.Exclude);
        content.Put(Label("标签用逗号分隔，包含项需全部匹配，排除项任一命中即隐藏。",11,Muted));
        var warning=form.Put(Label("",12,Primary).Gap(top:4));warning.TextWrapping=TextWrapping.Wrap;
        var controls=form.Put(Row().Gap(top:8));controls.HorizontalAlignment=HorizontalAlignment.Right;
        controls.Put(ActionButton("取消",()=>popup.IsOpen=false).Gap(right:7));
        controls.Put(ActionButton("重置",()=>{popup.IsOpen=false;change(OnlineRule.Any);},outline:true).Gap(right:7));
        var submit=controls.Put(ActionButton("应用筛选",null,"filter",true));
        static int Value(TextBox box,int min,int max,int fallback)=>
            string.IsNullOrWhiteSpace(box.Text)?fallback:int.TryParse(box.Text.Trim(),out int n)&&n>=min&&n<=max?n:-1;
        var close=CancellationTokenSource.CreateLinkedTokenSource(ct);
        var token=close.Token;
        async Task Apply()
        {
            if(!submit.IsEnabled||!popup.IsOpen)return;
            int a=Value(min,1,20000,0),b=Value(max,1,20000,0),c=Value(low,0,int.MaxValue,0),d=Value(high,0,int.MaxValue,int.MaxValue);
            if(a<0||b<0||b>0&&b<a||c<0||d<c){warning.Text="请检查范围。最大值不能小于最小值，页数限 1 至 20000。";return;}
            var rule=new OnlineRule(lang.SelectedIndex>0?OnlineRule.Languages[lang.SelectedIndex]:"",a,b,c,d==int.MaxValue?null:d,
                author.Text.Trim(),include.Text.Trim(),exclude.Text.Trim(),state.SelectedIndex,progress.SelectedIndex,order.SelectedIndex);
            try
            {
                form.IsEnabled=submit.IsEnabled=false;
                if(rule.UsesTags)
                {
                    warning.Text="正在补全作品标签…";
                    await LoadLabels(at,at.Pages.Values.SelectMany(p=>p.Result),token);
                }
                if(!token.IsCancellationRequested&&popup.IsOpen){popup.IsOpen=false;change(rule);}
            }
            catch(Exception e){if(!token.IsCancellationRequested)warning.Text=UserError.Explain(e);}
            finally{form.IsEnabled=submit.IsEnabled=true;}
        }
        submit.Click+=(_,_)=>_=Apply();
        form.PreviewKeyDown+=(_,e)=>{if(e.Key==Key.Enter){_=Apply();e.Handled=true;}};
        popup.Closed+=(_,_)=>{owner.Unloaded-=Hide;close.Cancel();close.Dispose();if(OnlinePopup==popup)OnlinePopup=null;};
        owner.Unloaded+=Hide;
        void Hide(object sender,RoutedEventArgs args){owner.Unloaded-=Hide;popup.IsOpen=false;}
        popup.IsOpen=true;
    }
}
