using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Windows.System;
using Windows.UI.Core;
using Windows.ApplicationModel.DataTransfer;
using Microsoft.UI.Xaml.Media;

namespace Shelf;

public sealed partial class Main : Window
{
    readonly List<Book> all;
    List<Book> results=[];
    readonly List<Book> history=[], queue=[];
    readonly HashSet<string> following=[];
    readonly HashSet<Book> selection=[];
    readonly Stack<State> trail=[];
    record State(string Page,string Query,int Filter,double Offset,Book Detail);
    string page="发现", query="";
    Book current,anchor;
    int columns, size=146, noticeVersion;
    bool changing=true;
    double prior;
    readonly Dictionary<UIElement,int> realized=[];
    State Snapshot()=>new(page,query,Language.SelectedIndex,Scroll.VerticalOffset,current);

    public Main()
    {
        InitializeComponent();
        ExtendsContentIntoTitleBar=true;
        SetTitleBar(Bar);
        var scale=GetDpiForWindow(WinRT.Interop.WindowNative.GetWindowHandle(this))/96d;
        AppWindow.ResizeClient(new((int)(1280*scale),(int)(800*scale)));
        var dir=new DirectoryInfo(AppContext.BaseDirectory);
        while(!Directory.Exists(Path.Combine(dir.FullName,"UI-Reference","Samples"))) dir=dir.Parent;
        Book.Folder=Path.Combine(dir.FullName,"UI-Reference","Samples");
        all=JsonSerializer.Deserialize<List<Book>>(File.ReadAllText(Path.Combine(Book.Folder,"books.json")),new JsonSerializerOptions{PropertyNameCaseInsensitive=true});
        Language.ItemsSource=Book.Names;
        Language.SelectedIndex=0;
        Books.ElementPrepared+=(_,e)=>realized[e.Element]=e.Index;
        Books.ElementClearing+=(_,e)=>realized.Remove(e.Element);
        Root.AddHandler(UIElement.PointerPressedEvent,new PointerEventHandler((_,e)=>{
            if(e.GetCurrentPoint(Root).Properties.IsXButton1Pressed){Back();e.Handled=true;}
        }),true);
        ShortcutKey(VirtualKey.F5,0,Refresh);
        ShortcutKey(VirtualKey.F,VirtualKeyModifiers.Control,()=>Search.Focus(FocusState.Keyboard));
        ShortcutKey(VirtualKey.Left,VirtualKeyModifiers.Menu,Back);
        ShortcutKey(VirtualKey.Escape,0,()=>{if(selection.Count>0)Clear();else Back();});
        Root.Loaded+=Loaded;
        Root.Loaded+=(_,_)=>DispatcherQueue.TryEnqueue(()=>Prefetch(false));
        Root.ActualThemeChanged+=(_,_)=>Caption();
        Caption();
        changing=false;
        ShowList();
    }
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern uint GetDpiForWindow(nint h);
    void ShortcutKey(VirtualKey key,VirtualKeyModifiers mods,Action action)
    {
        var k=new KeyboardAccelerator{Key=key,Modifiers=mods};
        k.Invoked+=(_,e)=>{action();e.Handled=true;};
        Root.KeyboardAccelerators.Add(k);
    }
    async void Tip(string text)
    {
        int token=++noticeVersion;
        Notice.Text=text;
        Toast.Visibility=Visibility.Visible;
        await Task.Delay(1450);
        if(token==noticeVersion)Toast.Visibility=Visibility.Collapsed;
    }
    void Caption()
    {
        var color=Root.ActualTheme==ElementTheme.Dark?Microsoft.UI.Colors.White:Microsoft.UI.Colors.Black;
        AppWindow.TitleBar.ButtonForegroundColor=color;
        AppWindow.TitleBar.ButtonBackgroundColor=Microsoft.UI.Colors.Transparent;
    }
    void Toggle(TitleBar sender,object args)=>Nav.IsPaneOpen=!Nav.IsPaneOpen;
    void GoBack(TitleBar sender,object args)=>Back();
    void Back()
    {
        if(!trail.TryPop(out var state))return;
        Clear();
        var same=page==state.Page && query==state.Query && Language.SelectedIndex==state.Filter;
        page=state.Page;
        query=Search.Text=state.Query;
        changing=true;
        Language.SelectedIndex=state.Filter;
        changing=false;
        var old=current;
        CloseDetail();
        if(!same || page=="收藏" || page=="下载" || page=="历史")ShowList(state.Offset);
        if(state.Detail!=null)Open(state.Detail,false);
        else if(old!=null && results.IndexOf(old) is var i && i>=0 && Books.TryGetElement(i) is Grid g)
            ((Button)g.Children[0]).Focus(FocusState.Programmatic);
        Bar.IsBackButtonEnabled=trail.Count>0;
    }
    void Move(string target,string term="")
    {
        trail.Push(Snapshot());
        CloseDetail();
        page=target;
        Search.Text=query=term;
        ShowList();
    }
    bool dialogOpen;
    async Task Present(ContentDialog dialog)
    {
        if(dialogOpen)return;
        dialogOpen=true;
        try { await dialog.ShowAsync(); }
        finally { dialogOpen=false; }
    }
    async void Navigate(NavigationView sender,NavigationViewItemInvokedEventArgs e)
    {
        var name=e.InvokedItem.ToString();
        if(name is "设置" or "账户"){
            SyncNav();
            var theme=new ComboBox{ItemsSource=new[]{"跟随系统","浅色","深色"},SelectedIndex=(int)Root.RequestedTheme};
            theme.SelectionChanged+=(_,_)=>Root.RequestedTheme=(ElementTheme)theme.SelectedIndex;
            var dialog=new ContentDialog{XamlRoot=Root.XamlRoot,Title=name=="设置"?"外观模式":"离线体验",Content=name=="设置"?theme:"使用 480 本公共样本，未连接个人账户。",CloseButtonText="完成",RequestedTheme=Root.RequestedTheme};
            await Present(dialog);
        }else if(page==name && current==null)Scroll.ChangeView(null,0,null);
        else Move(name);
    }
    void SyncNav()=>Nav.SelectedItem=Nav.MenuItems.OfType<NavigationViewItem>().FirstOrDefault(n=>n.Content.ToString()==(page is "今日热门" or "搜索结果" or "关注作者"?"发现":page));
    bool Matches(Book b,string q)=>b.Id.ToString()==q || (b.Title+" "+b.Author+" "+string.Join(" ",b.Tags)).Contains(q,StringComparison.OrdinalIgnoreCase);
    void Suggest(AutoSuggestBox box,AutoSuggestBoxTextChangedEventArgs e)
    {
        if(e.Reason==AutoSuggestionBoxTextChangeReason.UserInput)
            box.ItemsSource=box.Text.Length==0?null:all.Where(b=>Matches(b,box.Text)).Select(b=>b.Title).Distinct().Take(6).ToArray();
    }
    void Submit(AutoSuggestBox box,AutoSuggestBoxQuerySubmittedEventArgs e)
    {
        var q=(e.ChosenSuggestion?.ToString()??e.QueryText).Trim();
        if(int.TryParse(q,out int id)&&all.Find(b=>b.Id==id) is Book b)Open(b);
        else Move(q==""?"发现":"搜索结果",q);
    }
    void Filter(object sender,SelectionChangedEventArgs e){if(!changing)ShowList();}
    void Popular(object sender,RoutedEventArgs e)=>Move("今日热门");
    void Reload(object sender,RoutedEventArgs e)=>Refresh();
    void Refresh()
    {
        if(current==null)ShowList(Scroll.VerticalOffset);
        else Open(current,false);
        Tip("已刷新");
    }
    void ShowList(double offset=0)
    {
        Clear();
        SyncNav();
        Bar.IsBackButtonEnabled=trail.Count>0;
        IEnumerable<Book> source=page switch{
            "收藏"=>all.Where(b=>b.Favorite),"历史"=>history,"下载"=>queue,"书库"=>Array.Empty<Book>(),
            "关注作者"=>all.Where(b=>following.Contains(b.Author)),
            "今日热门"=>all.OrderByDescending(b=>b.Likes),
            "探索"=>all.OrderBy(b=>b.Id*137%481),
            "搜索结果"=>all.Where(b=>Matches(b,query)),_=>all};
        results=source.Where(b=>Language.SelectedIndex==0||b.Language==Book.Codes[Language.SelectedIndex]).ToList();
        Heading.Text=page=="发现"?page:$"{page}  ·  {results.Count}";
        Shortcuts.Visibility=Home.Visibility=page=="发现"&&results.Count>0?Visibility.Visible:Visibility.Collapsed;
        Empty.Visibility=results.Count>0?Visibility.Collapsed:Visibility.Visible;
        Empty.Text=page switch{"书库"=>"尚无本机副本","关注作者"=>"在作品详情中关注作者后，可在这里查看新作","下载"=>"下载队列为空",_=>"没有符合条件的作品"};
        Books.ItemsSource=results;
        ArrangeCards();
        DispatcherQueue.TryEnqueue(()=>{Scroll.UpdateLayout();Scroll.ChangeView(null,offset,null,true);Prefetch(false);});
    }
    void Density(object sender,RoutedEventArgs e){size=int.Parse((string)((MenuFlyoutItem)sender).Tag);ArrangeCards();}
    void Resize(object sender,SizeChangedEventArgs e)
    {
        if(all==null)return;
        Search.Width=Math.Clamp(Root.ActualWidth-500,120,460);
        bool compact=Scroll.ActualWidth<795;
        Grid.SetRow(Shortcuts,compact?1:0);
        Grid.SetColumn(Shortcuts,compact?0:1);
        Grid.SetColumnSpan(Shortcuts,compact?5:1);
        Shortcuts.Margin=compact?new Thickness(-8,6,0,0):new Thickness(16,0,0,0);
        ArrangeCards();
        bool wide=Scroll.ActualWidth>=790;
        Grid.SetColumn(Meta,wide?1:0);
        Grid.SetRow(Meta,wide?0:1);
        Poster.Width=wide?286:185;
    }
    void ArrangeCards()
    {
        double width=Math.Max(300,Scroll.ActualWidth-34);
        columns=Math.Max(1,(int)(width/size));
        Layout.MinItemWidth=size;
        TopLayout.MinItemWidth=292;
        var height=Math.Round((width/columns-22)*1.39);
        if(Book.CardHeight!=height){
            Book.CardHeight=height;
            foreach(var b in all)b.Update(nameof(Book.Height));
        }
        var hot=page=="发现"?results.OrderByDescending(b=>b.Likes).Take(Math.Max(1,(int)(width/292))).ToList():null;
        if(hot!=null)for(int i=0;i<hot.Count;i++)hot[i].Rank=i+1;
        Hot.ItemsSource=hot;
    }
    void Moved(object sender,ScrollViewerViewChangedEventArgs args)
    {
        // A distant jump can leave a focused recycled row as the repeater anchor.
        if(Scroll.VerticalOffset==0 && prior>Scroll.ViewportHeight && Books.TryGetElement(0)==null){
            Scroll.Focus(FocusState.Programmatic);
            Books.ItemsSource=null;
            Books.ItemsSource=results;
        }
        Prefetch(Scroll.VerticalOffset<prior);
        prior=Scroll.VerticalOffset;
    }
    (int first,int last) VisibleRange()
    {
        int first=int.MaxValue,last=-1;
        foreach(var (element,index) in realized){
            var y=element.TransformToVisual(Scroll).TransformPoint(default).Y;
            if(y<Scroll.ViewportHeight && y+element.ActualSize.Y>0){
                first=Math.Min(first,index);
                last=Math.Max(last,index);
            }
        }
        return(first,last);
    }
    void Prefetch(bool reverse)
    {
        var (first,last)=VisibleRange();
        if(last<0||last>=results.Count)return;
        foreach(int i in Core.Ahead(first,last,results.Count,reverse))_=results[i].Cover;
    }
    void Shortcut(object sender,RoutedEventArgs e)
    {
        var btn=(Button)sender;
        var label=((TextBlock)((StackPanel)btn.Content).Children[1]).Text;
        if(label=="关注作者")Move(label);
        else if(label=="随机一本")Open(results[Random.Shared.Next(results.Count)]);
        else {
            var menu=new MenuFlyout();
            foreach(var t in all.SelectMany(b=>b.Tags).Distinct()){
                var item=new MenuFlyoutItem{Text=t};
                item.Click+=(_,_)=>Move("搜索结果",t);
                menu.Items.Add(item);
            }
            menu.ShowAt(btn);
        }
    }
    static bool Down(VirtualKey key)=>InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(CoreVirtualKeyStates.Down);
    void Pick(object sender,RoutedEventArgs e)
    {
        var b=(Book)((Button)sender).DataContext;
        if(current!=null||(!Down(VirtualKey.Control)&&!Down(VirtualKey.Shift)&&selection.Count==0))Open(b);
        else Select(b,Down(VirtualKey.Shift),Down(VirtualKey.Control),((Button)sender).TransformToVisual(Books).TransformPoint(default).Y<0);
    }
    void Select(Book b,bool shift,bool ctrl,bool hot=false)
    {
        var list=hot?((IEnumerable<Book>)Hot.ItemsSource).ToList():results;
        if(shift && anchor!=null && list.Contains(anchor)){
            int a=list.IndexOf(anchor),z=list.IndexOf(b);
            if(!ctrl)Clear(false);
            foreach(var item in list.GetRange(Math.Min(a,z),Math.Abs(a-z)+1))Mark(item,true);
        }else {Mark(b,!selection.Contains(b));anchor=b;}
        Count.Text=$"已选 {selection.Count} 本";
        Batch.Visibility=selection.Count>0?Visibility.Visible:Visibility.Collapsed;
    }
    void Mark(Book b,bool value)
    {
        if(value)selection.Add(b);else selection.Remove(b);
        b.Selected=value;
        b.Update(nameof(Book.Check));
        b.Update(nameof(Book.Outline));
    }
    void Clear(bool reset=true)
    {
        foreach(var b in selection.ToArray())Mark(b,false);
        if(reset)anchor=null;
        Batch.Visibility=Visibility.Collapsed;
    }
    void Cancel(object sender,RoutedEventArgs e)=>Clear();
    void Love(object sender,RoutedEventArgs e)
    {
        var b=(Book)((Button)sender).DataContext;
        b.Favorite=!b.Favorite;
        b.Update(nameof(Book.Glyph));
        b.Update(nameof(Book.Ink));
        b.Update(nameof(Book.Hint));
        foreach(var repeater in new[]{Books,Hot,Related}){
            if(repeater.ItemsSource is List<Book> source && source.IndexOf(b) is int i && i>=0 && repeater.TryGetElement(i) is Grid tile)
                Reveal(tile,((Button)sender).Parent==tile || HasFocus(tile));
        }
        if(current==null && page=="收藏")ShowList(Scroll.VerticalOffset);
    }
    void Download(object sender,RoutedEventArgs e)=>Enqueue(current==null?selection:new[]{current});
    void Enqueue(IEnumerable<Book> items)
    {
        int before=queue.Count;
        foreach(var b in items)if(!queue.Contains(b))queue.Add(b);
        Clear();
        Tip(before==queue.Count?"已在下载队列中":$"已加入下载队列 · {queue.Count-before} 本");
        if(current!=null)Details();
    }
    void Context(object sender,RightTappedRoutedEventArgs e)
    {
        var card=(Grid)sender;
        var b=(Book)card.DataContext;
        var menu=new MenuFlyout();
        var favorite=new MenuFlyoutItem{Text=b.Hint};
        favorite.Click+=(_,_)=>Love(card.Children[1],null);
        menu.Items.Add(favorite);
        var add=new MenuFlyoutItem{Text="直接下载"};
        add.Click+=(_,_)=>Enqueue([b]);
        menu.Items.Add(add);
        menu.ShowAt(card,e.GetPosition(card));
        e.Handled=true;
    }
    void CloseDetail()
    {
        current=null;
        Detail.Visibility=Visibility.Collapsed;
        Scroll.IsEnabled=Language.IsEnabled=ViewButton.IsEnabled=true;
        Related.ItemsSource=null;
    }
    void Open(Book b,bool push=true)
    {
        if(push)trail.Push(Snapshot());
        Clear();
        current=b;
        Detail.DataContext=b;
        Detail.Visibility=Visibility.Visible;
        Scroll.IsEnabled=Language.IsEnabled=ViewButton.IsEnabled=false;
        Bar.IsBackButtonEnabled=true;
        Poster.Source=b.Cover;
        Number.Text=$"NHShelf    /    #{b.Id:D4}";
        Details();
        Tags.Children.Clear();
        foreach(var tag in b.Tags){
            var btn=new Button{Content="# "+tag,CornerRadius=new CornerRadius(16)};
            btn.Loaded+=PressReady;
            btn.Click+=(_,_)=>Move("搜索结果",tag);
            Tags.Children.Add(btn);
        }
        Related.ItemsSource=all.Where(x=>x!=b).OrderByDescending(x=>x.Tags.Intersect(b.Tags).Count()).ThenByDescending(x=>x.Author==b.Author).Take(Math.Max(3,columns)).ToList();
        Detail.ChangeView(null,0,null,true);
        Detail.Focus(FocusState.Programmatic);
    }
    void Details()
    {
        Stats.Text=$"{current.Lang}    ·    {current.PagesText}    ·    {current.Likes:N0} 人收藏"+(queue.Contains(current)?"    ·    已入队":"");
        Follow.Content=following.Contains(current.Author)?"已关注":"+ 关注";
    }
    void Subscribe(object sender,RoutedEventArgs e)
    {
        if(!following.Add(current.Author))following.Remove(current.Author);
        Details();
    }
    void Author(object sender,RoutedEventArgs e)=>Move("搜索结果",current.Author);
    void Copy(object sender,RoutedEventArgs e)
    {
        var data=new DataPackage();
        data.SetText(((MenuFlyoutItem)sender).Text switch{"复制标题"=>current.Title,"复制编号"=>current.Id.ToString(),_=>$"nhshelf://sample/{current.Id}"});
        Clipboard.SetContent(data);
        Tip("已复制");
    }
    async void Read(object sender,RoutedEventArgs e)
    {
        history.Remove(current);
        history.Insert(0,current);
        await Present(new ContentDialog{XamlRoot=Root.XamlRoot,Title=current.Title+" · 封面预览",Content=new Image{Source=current.Cover,MaxHeight=480},CloseButtonText="结束预览",RequestedTheme=Root.RequestedTheme});
    }
}
