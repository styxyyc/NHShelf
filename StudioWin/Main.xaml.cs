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
    List<Book> all;
    List<Book> results=[];
    readonly List<Book> history=[], queue=[];
    readonly HashSet<Book> selection=[];
    readonly Stack<State> trail=[];
    string page="发现", query="";
    Book current,anchor;
    int columns, size=146, noticeVersion;
    bool changing=true;
    double prior;
    readonly Dictionary<UIElement,int> realized=[];

    public Main()
    {
        InitializeComponent();
        ExtendsContentIntoTitleBar=true;
        SetTitleBar(Bar);
        Root.ActualThemeChanged+=(_,_)=>ApplyBrand();
        ApplyBrand();
        var scale=GetDpiForWindow(WinRT.Interop.WindowNative.GetWindowHandle(this))/96d;
        AppWindow.ResizeClient(new((int)(1280*scale),(int)(800*scale)));
        all=[];
        if(Demo){
            var dir=new DirectoryInfo(AppContext.BaseDirectory);
            while(!Directory.Exists(Path.Combine(dir.FullName,"UI-Reference","Samples")))dir=dir.Parent;
            Book.Folder=Path.Combine(dir.FullName,"UI-Reference","Samples");
            all=JsonSerializer.Deserialize<List<Book>>(File.ReadAllText(Path.Combine(Book.Folder,"books.json")),new JsonSerializerOptions{PropertyNameCaseInsensitive=true});
        }
        online=new(http,all);
        downloads=new DownloadInbox(null);
        InitializeDownloads();

        Language.ItemsSource=Book.Names;
        Language.SelectedIndex=0;
        foreach(var list in new[]{Hot,Books,Related}){
            list.ItemTransitionProvider=null;
            list.ElementClearing+=ClearTile;
            list.ElementPrepared+=(_,e)=>{
                if(e.Element is Grid tile && Picture(tile) is Image image && list.ItemsSource is List<Book> items)
                    image.Source=cache.GetValueOrDefault(items[e.Index])?.Image;
                PlanImages();
            };
        }
        Books.ElementPrepared+=(_,e)=>realized[e.Element]=e.Index;
        Books.ElementClearing+=(_,e)=>realized.Remove(e.Element);
        Root.AddHandler(UIElement.PointerPressedEvent,new PointerEventHandler((_,e)=>{
            if(readingView==null && e.GetCurrentPoint(Root).Properties.IsXButton1Pressed){Back();e.Handled=true;}
        }),true);
        ShortcutKey(VirtualKey.F5,0,Refresh);
        ShortcutKey(VirtualKey.F,VirtualKeyModifiers.Control,()=>Search.Focus(FocusState.Keyboard));
        ShortcutKey(VirtualKey.Left,VirtualKeyModifiers.Menu,Back);
        ShortcutKey(VirtualKey.Escape,0,()=>{if(selecting)Clear();else Back();});
        Closed+=(_,_)=>{downloadClock.Stop();manager?.Dispose();session.Cancel();ReleaseLibrary();request.Cancel();readingView?.Dispose();store?.Dispose();http.Dispose();};
        Root.Loaded+=Loaded;
        Root.Loaded+=(_,_)=>{Root.XamlRoot.Changed+=(_,_)=>PlanImages();DispatcherQueue.TryEnqueue(()=>Prefetch(false));};
        Root.ActualThemeChanged+=(_,_)=>Caption();
        Caption();
        changing=false;
        ShowList(prepared:Demo?null:[]);
        if(!Demo)Empty.Text="正在加载最新作品…";
    }
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern uint GetDpiForWindow(nint h);
    void ShortcutKey(VirtualKey key,VirtualKeyModifiers mods,Action action)
    {
        var k=new KeyboardAccelerator{Key=key,Modifiers=mods};
        k.Invoked+=(_,e)=>{if(dialogOpen)return;action();e.Handled=true;};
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
        var shade=Root.ActualTheme==ElementTheme.Dark?(byte)32:(byte)243;
        StartShade.Color=Windows.UI.Color.FromArgb(255,shade,shade,shade);
        EndShade.Color=Windows.UI.Color.FromArgb(20,shade,shade,shade);
        var color=Root.ActualTheme==ElementTheme.Dark?Microsoft.UI.Colors.White:Microsoft.UI.Colors.Black;
        AppWindow.TitleBar.ButtonForegroundColor=color;
        AppWindow.TitleBar.ButtonBackgroundColor=Microsoft.UI.Colors.Transparent;
    }
    void Toggle(TitleBar sender,object args)=>Nav.IsPaneOpen=!Nav.IsPaneOpen;

    void Back()
    {
        if(Loading.Visibility==Visibility.Visible){NextNavigation();SyncNav();return;}
        if(waitingFor.Count>0 && !returning){NextNavigation();SyncNav();return;}
        if(!trail.TryPeek(out var state))return;
        NextNavigation();
        if(state.Detail!=null && StageCovers([state.Detail],Back))return;
        if(!Demo && current==null && state.Detail==null){SwitchList(()=>CommitBack(state),0,-12);return;}
        if(current==null && state.Detail==null){
            var next=ResultsFor(state.Page,state.Query,state.Filter);
            void Apply()=>SwitchList(()=>CommitBack(state,next),0,-12);
            if(!StageCovers(ViewportBooks(state.Page,next,state.Anchor),Apply))Apply();
        }else CommitBack(state);
    }
    void CommitBack(State state,List<Book> prepared=null)
    {
        trail.Pop();
        Clear();
        var same=feed==state.Feed && page==state.Page && query==state.Query && Language.SelectedIndex==state.Filter;
        var old=current;
        feed=state.Feed;
        page=state.Page;
        query=Search.Text=state.Query;
        changing=true;
        Language.SelectedIndex=state.Filter;
        changing=false;
        if(state.Detail==null)PrepareList();
        if(!same || (state.Detail==null && page is "收藏" or "下载" or "历史" or "关注作者"))ShowList(state.Offset,prepared);
        if(state.Detail!=null)Open(state.Detail,false,restore:state);
        else if(same && state.Columns==columns && state.Height==Book.CardHeight &&
                Math.Abs(state.Offset-Scroll.VerticalOffset)<.5 && page is not ("收藏" or "下载" or "历史" or "关注作者"))
            RevealList(Tile(state.Hot?Hot:Books,old),state.Keyboard);
        else Frame(()=>Restore(state,old));
        Bar.IsBackButtonEnabled=trail.Count>0;
    }
    IEnumerable<Book> ViewportBooks(string target,List<Book> next,Book anchor=null)
    {
        var rows=1+(int)Math.Ceiling(Scroll.ViewportHeight/(Book.CardHeight+48));
        var start=Math.Max(0,next.IndexOf(anchor)/columns-1)*columns;
        var visible=next.Skip(start).Take((rows+1)*columns);
        if(target=="发现" && start==0)visible=next.OrderByDescending(b=>b.Likes).Take(columns).Concat(visible);
        return visible;
    }
    void Move(string target,string term="")
    {
        if(authenticating)return;
        if(target=="收藏"){
            if(account==null){SyncNav();_=Accounts();return;}
            _=Browse(new(NativeShelf.Core.Area.Favorites,term),target,term);
            return;
        }
        if(!Demo && target is "发现" or "探索" or "搜索结果" or "今日热门"){
            _=Browse(target switch{"搜索结果"=>new(NativeShelf.Core.Area.Search,term),"今日热门"=>new(NativeShelf.Core.Area.Hot),_=>new()},target,term);
            return;
        }
        NextNavigation();
        var next=ResultsFor(target,term);
        bool primary=target is "发现" or "探索" or "收藏" or "历史" or "书库" or "下载";
        void Apply()=>SwitchList(()=>CommitMove(target,term,next),primary?0:14,primary?12:0);
        if(!StageCovers(ViewportBooks(target,next),Apply))Apply();
    }
    void CommitMove(string target,string term,List<Book> next)
    {
        trail.Push(Snapshot());
        PrepareList();
        feed=null;
        page=target;
        Search.Text=query=term;
        ShowList(prepared:next);
        if(returning)Frame(()=>Frame(()=>RevealList(direction:1)));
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
        if(e.InvokedItemContainer==AccountItem){
            SyncNav();
            await Accounts();
        }else if(name=="设置"){
            SyncNav();
            var theme=new ComboBox{Header="外观",ItemsSource=new[]{"跟随系统","浅色","深色"},SelectedIndex=(int)Root.RequestedTheme};
            theme.SelectionChanged+=(_,_)=>Root.RequestedTheme=(ElementTheme)theme.SelectedIndex;
            var dialog=new ContentDialog{XamlRoot=Root.XamlRoot,Title="设置",Content=theme,
                PrimaryButtonText=account==null?"登录账户":"管理账户 · "+account.Username,CloseButtonText="完成",RequestedTheme=Root.RequestedTheme};
            bool manage=false;
            dialog.PrimaryButtonClick+=(_,_)=>manage=true;
            await Present(dialog);
            if(manage)await Accounts();
        }else SelectPage(name);
    }
    void SelectPage(string name)
    {
        if(page==name && current==null){
            NextNavigation();
            SyncNav();
            Scroll.ChangeView(null,0,null);
        }
        else Move(name);
    }
    void SyncNav(){
        Nav.SelectedItem=Nav.MenuItems.OfType<NavigationViewItem>().FirstOrDefault(n=>n.Content.ToString()==(page is "今日热门" or "搜索结果" or "关注作者"?"发现":page));
        foreach(var item in Nav.MenuItems.OfType<NavigationViewItem>()){
            if(ReferenceEquals(item,Nav.SelectedItem)){
                item.Icon.Foreground=(SolidColorBrush)Application.Current.Resources["Ruby"];
            }
            else item.Icon.ClearValue(IconElement.ForegroundProperty);
        }
    }
    bool Matches(Book b,string q)=>b.Id.ToString()==q || (b.Title+" "+b.Author+" "+string.Join(" ",b.Tags)).Contains(q,StringComparison.OrdinalIgnoreCase);
    void Suggest(AutoSuggestBox box,AutoSuggestBoxTextChangedEventArgs e)
    {
        if(e.Reason==AutoSuggestionBoxTextChangeReason.UserInput && page is not ("收藏" or "书库"))
            box.ItemsSource=box.Text.Length==0?null:all.Where(b=>Matches(b,box.Text)).Select(b=>b.Title).Distinct().Take(6).ToArray();
    }
    void Submit(AutoSuggestBox box,AutoSuggestBoxQuerySubmittedEventArgs e)
    {
        if(authenticating)return;
        var q=(e.ChosenSuggestion?.ToString()??e.QueryText).Trim();
        if(current==null && page is "收藏" or "书库"){Move(page,q);return;}
        if(!Demo && q.Length>0){
            try{
                var route=NativeShelf.Core.Route.FromInput(q);
                if(route.Id>0)_=OpenOnline(route.Id);
                else _=Browse(route,"搜索结果",q);
            }catch(Exception ex){Tip(ex.Message);}
        }else if(int.TryParse(q,out int id)&&all.Find(b=>b.Id==id) is Book b)Open(b);
        else Move(q==""?"发现":"搜索结果",q);
    }
    void Filter(object sender,SelectionChangedEventArgs e)
    {
        if(!changing){
            NextNavigation();
            var next=ResultsFor(page,query);
            void Apply()=>SwitchList(()=>ShowList(prepared:next),0,8);
            if(!StageCovers(ViewportBooks(page,next),Apply))Apply();
        }
    }
    void Popular(object sender,RoutedEventArgs e)=>Move("今日热门");
    void Reload(object sender,RoutedEventArgs e)=>Refresh();
    void Refresh()
    {
        failedImages.Clear();
        if(!Demo && current==null && (feed!=null || page=="发现")){
            _=Browse(feed==null?new():feed.Route with{Page=1},page,query,true,feed?.Seed);
            return;
        }
        if(current==null)ShowList(Scroll.VerticalOffset);
        else Open(current,false);
        Tip("已刷新");
    }
    List<Book> ResultsFor(string page,string query,int? filter=null)
    {
        if(page=="书库")return LocalBooks(query);
        IEnumerable<Book> source=page switch{
            "收藏"=>all.Where(b=>b.Favorite),"历史"=>history.Where(b=>b.LastPage>0),"下载"=>queue,
            "关注作者"=>Array.Empty<Book>(),
            "今日热门"=>all.OrderByDescending(b=>b.Likes),
            "探索"=>all.OrderBy(b=>b.Id*137%481),
            "搜索结果"=>all.Where(b=>Matches(b,query)),_=>all};
        if(feed!=null && page==this.page && query==this.query)source=feed.Items;
        var index=filter??Language.SelectedIndex;
        return source.Where(b=>index==0||b.Language==Book.Codes[index]).ToList();
    }
    void ShowList(double offset=0,List<Book> prepared=null)
    {
        Clear();
        SyncNav();
        Bar.IsBackButtonEnabled=trail.Count>0;
        var next=prepared??ResultsFor(page,query);
        if(offset==0 && Scroll.VerticalOffset>0)Scroll.ChangeView(null,0,null,true);
        if(!results.SequenceEqual(next))results=next;
        Heading.Text=page=="发现"?page:page=="搜索结果"?$"“{query}” · {results.Count}":$"{page}  ·  {results.Count}";
        LibraryTools.Visibility=page=="书库" && library!=null?Visibility.Visible:Visibility.Collapsed;
        if(page=="书库")Search.ItemsSource=null;
        Search.PlaceholderText=page=="书库"?"搜索书库、作者或编号":page=="收藏"?"搜索我的收藏":"搜索作品、作者、标签或编号";
        ShowDownloads();
        SyncSaved.Visibility=page=="收藏"?Visibility.Visible:Visibility.Collapsed;
        ShowAuthors();
        if(page=="关注作者")Heading.Text=$"关注作者 · {authors.Count}";
        HistoryTools.Visibility=page=="历史" && history.Count>0?Visibility.Visible:Visibility.Collapsed;
        if(page=="探索" && feed?.Seed==null && account!=null)Heading.Text="为你探索";
        if(page=="探索" && feed?.Seed!=null)Heading.Text=$"探索 · #{feed.Seed.Id}";
        Shortcuts.Visibility=page=="发现"?Visibility.Visible:Visibility.Collapsed;
        Home.Visibility=page=="发现"&&results.Count>0?Visibility.Visible:Visibility.Collapsed;
        Empty.Visibility=results.Count>0 || page=="关注作者" && authors.Count>0?Visibility.Collapsed:Visibility.Visible;
        UpdateMore();
        ChooseBooks.IsEnabled=results.Count>0 && page!="下载";
        Empty.Text=page switch{"书库"=>"尚无本机副本","关注作者"=>"在作品详情中关注作者后，可在这里查看新作","下载"=>"下载队列为空",_=>"没有符合条件的作品"};
        if(!ReferenceEquals(Books.ItemsSource,results))Books.ItemsSource=results;
        ArrangeCards();
        Frame(()=>{
            if(Math.Abs(Scroll.VerticalOffset-offset)>.5)Scroll.ChangeView(null,offset,null,true);
            Prefetch(false);
            PlanImages();
        });
    }
    void Density(object sender,RoutedEventArgs e){
        var state=Snapshot();
        size=int.Parse((string)((MenuFlyoutItem)sender).Tag);
        ArrangeCards();
        Frame(()=>Restore(state,null));
    }
    void Resize(object sender,SizeChangedEventArgs e)
    {
        if(all==null)return;
        Search.Width=Math.Clamp(Root.ActualWidth-500,108,460);
        Search.PlaceholderText=Search.Width<285?"搜索作品":"搜索作品、作者、标签或编号";
        if(page=="收藏")Search.PlaceholderText="搜索我的收藏";
        bool compact=Scroll.ActualWidth<880;
        Grid.SetRow(Shortcuts,compact?1:0);
        Grid.SetColumn(Shortcuts,compact?0:1);
        Grid.SetColumnSpan(Shortcuts,compact?6:1);
        Shortcuts.Margin=compact?new Thickness(-8,6,0,0):new Thickness(16,0,0,0);
        ArrangeCards();
        bool wide=Scroll.ActualWidth>=620;
        Hero.ColumnDefinitions[0].Width=wide?GridLength.Auto:new GridLength(1,GridUnitType.Star);
        Hero.ColumnDefinitions[1].Width=wide?new GridLength(1,GridUnitType.Star):new GridLength(0);
        Hero.ColumnSpacing=wide?30:0;
        Grid.SetColumn(Meta,wide?1:0);
        Grid.SetRow(Meta,wide?0:1);
        Poster.Width=Scroll.ActualWidth<540?128:184;
        Poster.Height=Poster.Width*600/420;
        PlanImages();
        Landscape.Visibility=Scroll.ActualWidth>=865?Visibility.Visible:Visibility.Collapsed;
        Landscape.Width=Math.Min(640,Scroll.ActualWidth*.48);
        Heading.MaxWidth=Math.Clamp(Scroll.ActualWidth-346,92,320);
        Meta.Margin=Landscape.Visibility==Visibility.Visible?new Thickness(0,0,Scroll.ActualWidth*.17,0):new Thickness(0);
        if(current!=null)RenderPages();
        DownloadLabel.Visibility=Scroll.ActualWidth<510?Visibility.Collapsed:Visibility.Visible;
    }
    void ArrangeCards()
    {
        double width=Math.Max(300,Scroll.ActualWidth-34);
        columns=Math.Max(1,(int)(width/size));
        Layout.MinItemWidth=SimilarLayout.MinItemWidth=size;
        TopLayout.MinItemWidth=292;
        var height=Math.Round((width/columns-22)*1.39);
        if(Book.CardHeight!=height){
            Book.CardHeight=height;
            foreach(var b in all)b.Update(nameof(Book.Height));
        }
        IEnumerable<Book> popular=feed!=null?feed.Hot.Where(b=>Language.SelectedIndex==0||b.Language==Book.Codes[Language.SelectedIndex]):results.OrderByDescending(b=>b.Likes);
        var hot=page=="发现"?popular.Take(Math.Max(1,(int)(width/292))).ToList():null;
        if(hot!=null)for(int i=0;i<hot.Count;i++)hot[i].Rank=i+1;
        if(hot==null || Hot.ItemsSource is not List<Book> previous || !hot.SequenceEqual(previous))Hot.ItemsSource=hot;
    }
    void Moved(object sender,ScrollViewerViewChangedEventArgs args)
    {
        // A distant jump can leave a focused recycled row as the repeater anchor.
        if(Scroll.VerticalOffset==0 && prior>Scroll.ViewportHeight && results.Count>0 && Books.TryGetElement(0)==null){
            Scroll.Focus(FocusState.Programmatic);
            Books.GetOrCreateElement(0).StartBringIntoView(new BringIntoViewOptions{AnimationDesired=false});
        }
        Prefetch(Scroll.VerticalOffset<prior);
        prior=Scroll.VerticalOffset;
        if(!Demo && current==null && prior>0 && Scroll.ScrollableHeight-prior<Scroll.ViewportHeight*.7)_=Append();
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
        if(current!=null)return;
        var (first,last)=VisibleRange();
        if(plan==(results,first,last,reverse))return;
        plan=(results,first,last,reverse);
        ahead=last>=0 && last<results.Count?Core.Ahead(first,last,results.Count,reverse):[];
        PlanImages();
    }
    void Shortcut(object sender,RoutedEventArgs e)
    {
        var btn=(Button)sender;
        var label=((TextBlock)((StackPanel)btn.Content).Children[1]).Text;
        if(label=="关注作者")Move(label);
        else if(label=="随机一本"){if(!Demo)_=OpenOnline(0);else if(results.Count>0)Open(results[Random.Shared.Next(results.Count)]);}
        else {
            var menu=new MenuFlyout();
            foreach(var t in all.SelectMany(b=>b.Tags).Distinct().Take(80)){
                var item=new MenuFlyoutItem{Text=t};
                item.Click+=(_,_)=>SearchTag(all.SelectMany(b=>b.Labels).FirstOrDefault(label=>label.Name==t),t);
                menu.Items.Add(item);
            }
            menu.ShowAt(btn);
        }
    }
    static bool Down(VirtualKey key)=>!ProbeMode && InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(CoreVirtualKeyStates.Down);
    void Pick(object sender,RoutedEventArgs e)
    {
        var b=(Book)((Button)sender).DataContext;
        var button=(Button)sender;
        if(b.LocalPath!=null){_=OpenArchive(b.LocalPath);return;}
        if(current!=null||(!Down(VirtualKey.Control)&&!Down(VirtualKey.Shift)&&!selecting))Open(b,origin:(Grid)button.Parent,keyboard:button.FocusState==FocusState.Keyboard);
        else Select(b,Down(VirtualKey.Shift),Down(VirtualKey.Control),((Grid)button.Parent).Name=="Ranked");
    }
    void Select(Book b,bool shift,bool ctrl,bool hot=false)
    {
        var list=hot?(List<Book>)Hot.ItemsSource:results;
        if(shift && anchor!=null && list.Contains(anchor) && list.Contains(b)){
            int a=list.IndexOf(anchor),z=list.IndexOf(b);
            if(!ctrl)Clear(false);
            foreach(var item in list.GetRange(Math.Min(a,z),Math.Abs(a-z)+1))Mark(item,true);
        }else {Mark(b,!selection.Contains(b));anchor=b;}
        UpdateSelection();
    }
    void StartSelect(object sender,RoutedEventArgs e)
    {
        if(selecting)Clear();else UpdateSelection();
    }
    void SelectLoaded(object sender,RoutedEventArgs e)
    {
        foreach(var book in results.Concat(Hot.ItemsSource as List<Book> ?? []).Where(b=>b.LocalPath==null).Distinct())Mark(book,true);
        UpdateSelection();
    }
    void UpdateSelection()
    {
        Count.Text=$"已选 {selection.Count} 本";
        SubmitBatch.IsEnabled=SaveBatch.IsEnabled=UnsaveBatch.IsEnabled=selection.Count>0;
        BatchState(true);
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
        batchEdits?.Cancel();
        foreach(var b in selection.ToArray())Mark(b,false);
        if(reset)anchor=null;
        BatchState(false);
    }
    void Cancel(object sender,RoutedEventArgs e)=>Clear();
    void Download(object sender,RoutedEventArgs e)=>Enqueue(current==null?selection:new[]{current});
    void Enqueue(IEnumerable<Book> items)
    {
        var books=items.DistinctBy(b=>b.Id).Where(b=>!queue.Contains(b)).ToArray();
        int before=queue.Count;
        try{downloads.Submit(books.Select(b=>new DownloadRequest(b.Id,b.Title,b.FileName,b.Pages,true,b.Author)).ToArray());}
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){Tip("无法保存下载请求，请检查目录权限和磁盘空间");return;}
        queue.AddRange(books);
        Clear();
        Tip(before==queue.Count?"已在下载队列中":$"已加入 {queue.Count-before} 个下载任务");
        if(current!=null){Details();Appear(DownloadLabel,.45f,110);}
    }
    void Context(object sender,RightTappedRoutedEventArgs e)
    {
        var card=(Grid)sender;
        var b=(Book)card.DataContext;
        var menu=new MenuFlyout();
        if(page=="历史" && current==null){
            var remove=new MenuFlyoutItem{Text="删除阅读记录"};
            remove.Click+=(_,_)=>{DeleteVisit(b);ShowList(Scroll.VerticalOffset);};
            menu.Items.Add(remove);
            if(b.LocalPath!=null){menu.ShowAt(card,e.GetPosition(card));return;}
        }
        if(page=="书库" && b.LocalPath!=null){
            var source=library;
            menu.Items.Add(MenuCommand("移出书库",()=>{if(source==library)RemoveLocal(b);}));
            menu.ShowAt(card,e.GetPosition(card));
            e.Handled=true;
            return;
        }
        if(!Demo && page=="探索")AddFeedback(menu,b);
        var favorite=new MenuFlyoutItem{Text=b.Hint};
        favorite.Click+=(_,_)=>Love(card.Children[1],null);
        menu.Items.Add(favorite);
        var add=new MenuFlyoutItem{Text=selection.Contains(b)?"下载所选":"直接下载"};
        add.Click+=(_,_)=>Enqueue(selection.Contains(b)?selection:[b]);
        menu.Items.Add(add);
        menu.ShowAt(card,e.GetPosition(card));
        e.Handled=true;
    }
    void Open(Book b,bool push=true,Grid origin=null,bool keyboard=false,State restore=null)
    {
        NextNavigation();
        if(!Demo && b.Data==null){_=OpenOnline(b.Id,origin,keyboard);return;}
        var related=!Demo?(b.Data.Related??[]).Where(c=>!c.Blacklisted).Select(online.Map).Take(Math.Max(6,columns)).ToList():all.Where(x=>x!=b).OrderByDescending(x=>x.Tags.Count(t=>b.Tags.Contains(t)))
            .ThenByDescending(x=>x.Author==b.Author).Take(Math.Max(6,columns)).ToList();
        if(origin?.DataContext!=b)origin=null;
        var cover=Picture(origin)?.Source??cache.GetValueOrDefault(b)?.Image;
        if((push || cover==null) && StageCovers(related.Prepend(b),()=>ShowDetail(b,push,origin,keyboard,restore,related)))return;
        ShowDetail(b,push,origin,keyboard,restore,related);
    }
    void ShowDetail(Book b,bool push,Grid origin,bool keyboard,State restore,List<Book> related)
    {
        var cover=(origin?.DataContext==b?Picture(origin)?.Source:null)??cache.GetValueOrDefault(b)?.Image;
        if(push)trail.Push(Snapshot(b,origin?.Name=="Ranked",keyboard));
        Clear();
        current=b;
        Detail.DataContext=b;
        Tools.IsHitTestVisible=false;
        Language.IsEnabled=ViewButton.IsEnabled=RefreshButton.IsEnabled=false;
        foreach(Button shortcut in Shortcuts.Children)shortcut.IsEnabled=false;
        Scroll.IsEnabled=false;
        Bar.IsBackButtonEnabled=true;
        Art.ImageSource=Poster.Source=cover;
        PlanImages();
        Number.Text=$"作品编号   {b.Id:D4}";
        if(b.Data?.UploadDate>0)Number.Text+=$"     ·     {DateTimeOffset.FromUnixTimeSeconds(b.Data.UploadDate):yyyy-MM-dd}";

        Details();
        Tags.Children.Clear();
        foreach(var tag in b.Tags){
            var button=new Button{Content=tag,FontSize=13,Padding=new Thickness(11,4,11,4),
                CornerRadius=new CornerRadius(6),MinHeight=30,HorizontalContentAlignment=HorizontalAlignment.Center,
                VerticalContentAlignment=VerticalAlignment.Center,FocusVisualMargin=new Thickness(-1)};
            button.Loaded+=PressReady;
            button.Click+=TagClicked;
            Tags.Children.Add(button);
        }
        DetailFlag.Visibility=b.Flag==null?Visibility.Collapsed:Visibility.Visible;
        RenderPages();
        PreviewScroll.ChangeView(0,null,null,true);
        if(Related.ItemsSource is not List<Book> previous || !previous.SequenceEqual(related))
            Related.ItemsSource=related;
        if(!Demo)_=online.Enrich(related,request.Token);
        Detail.IsHitTestVisible=true;
        Detail.Visibility=Visibility.Visible;
        if(push || restore!=null)Slide(DetailContent,restore!=null?-14:16,0,165);
        Detail.ChangeView(null,restore?.DetailOffset??0,null,true);
        if(keyboard)PrimaryRead.Focus(FocusState.Keyboard);
        Frame(()=>{
            PlanImages();
            double offset=restore?.DetailOffset??0;
            if(Math.Abs(Detail.VerticalOffset-offset)>.5)Detail.ChangeView(null,offset,null,true);
            if(restore?.Keyboard==true && Tile(Related,restore.RelatedOrigin) is Grid tile)
                ((Button)tile.Children[0]).Focus(FocusState.Keyboard);
        });
    }
    void Details()
    {
        Stats.Text=$"{current.Lang}     ·     {current.PagesText}     ·     {current.Likes:N0} 人收藏";
        bool resume=current.LastPage>0 || File.Exists(ProgressPath(current.Edition));
        ReadLabel.Text=Demo?"打开本地漫画":resume?"继续阅读":"开始阅读";
        DownloadLabel.Text=queue.Contains(current)?"已入队":"下载";
        var artists=current.Labels.Where(t=>t.Type=="artist").ToList();
        Follow.IsEnabled=artists.Count>0;
        Follow.Content=artists.Count>1?"管理关注":artists.Count==1 && authors.ContainsKey(artists[0].Id)?"已关注":"+ 关注";
    }
    void Author(object sender,RoutedEventArgs e)
    {
        var authors=current.Labels.Where(t=>t.Type=="artist").ToList();
        if(authors.Count<=1){
            SearchTag(authors.FirstOrDefault()??current.Labels.FirstOrDefault(t=>t.Type=="group"),current.Author);
            return;
        }
        var menu=new MenuFlyout();
        foreach(var author in authors){
            var item=new MenuFlyoutItem{Text=author.Name};
            item.Click+=(_,_)=>SearchTag(author,author.Name);
            menu.Items.Add(item);
        }
        menu.ShowAt((FrameworkElement)sender);
    }
    void Copy(object sender,RoutedEventArgs e)
    {
        var data=new DataPackage();
        data.SetText(((MenuFlyoutItem)sender).Text switch{"复制标题"=>current.Title,"复制编号"=>current.Id.ToString(),_=>Demo?$"nhshelf://sample/{current.Id}":$"https://nhentai.net/g/{current.Id}/"});
        Clipboard.SetContent(data);
        Tip("已复制");
    }
    void TagClicked(object sender,RoutedEventArgs e){
        var text=(string)((Button)sender).Content;
        SearchTag(current.Labels.FirstOrDefault(t=>t.Name==text),text);
    }
    void ApplyBrand()
    {
        var name=Root.ActualTheme==ElementTheme.Dark?"NativeDark":"Native";
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory,name+".ico"));
        Brand.Source=new Microsoft.UI.Xaml.Media.Imaging.BitmapImage(new Uri(Path.Combine(AppContext.BaseDirectory,name+".png")));
    }
    void Similar(object sender,RoutedEventArgs e)=>Explore(current);
    void Read(object sender,RoutedEventArgs e)=>Reader(Math.Max(1,current.LastPage),true);
}
