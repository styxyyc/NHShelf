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
    string page="发现", query="";
    Book current,anchor;
    int columns, size=146, noticeVersion;
    bool changing=true;
    double prior;
    readonly Dictionary<UIElement,int> realized=[];

    public Main()
    {
        InitializeComponent();
#if ISOLATED_PREVIEW
        Application.Current.UnhandledException+=(_,e)=>{
            // Record only code locations in the isolated build, never exception text or book data.
            try{
                var frames=new System.Diagnostics.StackTrace(e.Exception,false).GetFrames()
                    .Take(24).Select(f=>f.GetMethod()).Select(m=>$"{m?.DeclaringType?.Name}.{m?.Name}");
                File.WriteAllLines(Path.Combine(DataRoot,"last-fault.txt"),
                    new[]{$"{DateTime.UtcNow:O} {e.Exception.GetType().Name} {e.Exception.HResult:X8}"}.Concat(frames));
            }catch(Exception error) when(error is IOException or UnauthorizedAccessException){}
        };
#endif
        Root.AllowDrop=true;
        Root.DragOver+=ArchiveDragOver;
        Root.Drop+=ArchiveDrop;
        ExtendsContentIntoTitleBar=true;
        SetTitleBar(Bar);
        Root.ActualThemeChanged+=(_,_)=>{if(AppWindow!=null){ApplyBrand();Caption();}};
        ApplyBrand();
        var scale=GetDpiForWindow(WinRT.Interop.WindowNative.GetWindowHandle(this))/96d;
        AppWindow.ResizeClient(new((int)(1280*scale),(int)(800*scale)));
        all=[];
        online=new(http,all);
        InitializeDownloads();
        deviceClock.Tick+=(_,_)=>showPeers?.Invoke();

        Language.ItemsSource=Book.Names;
        Language.SelectedIndex=0;
        foreach(var list in new[]{Hot,Books,Related}){
            list.ItemTransitionProvider=null;
            list.ElementClearing+=ClearTile;
            list.ElementPrepared+=(_,e)=>{
                if(e.Element is Grid tile && Picture(tile) is Image image && list.ItemsSource is IList<Book> items)
                    image.Source=cache.ImageFor(items[e.Index]);
                PlanImages();
            };
        }
        Books.ElementPrepared+=(_,e)=>realized[e.Element]=e.Index;
        Books.ElementClearing+=(_,e)=>realized.Remove(e.Element);
        Activated+=(_,e)=>{
            hoverActive=e.WindowActivationState!=WindowActivationState.Deactivated;
            if(!hoverActive)ResetPreviews();
        };
        Root.AddHandler(UIElement.PointerPressedEvent,new PointerEventHandler((_,e)=>{
            DismissPreview(true);
            if(readingView==null && e.GetCurrentPoint(Root).Properties.IsXButton1Pressed){Back();e.Handled=true;}
        }),true);
        Loading.RegisterPropertyChangedCallback(UIElement.VisibilityProperty,LoadingChanged);
        WireFlow();
        WireSweep();
        ShortcutKey(VirtualKey.F5,0,Refresh);
        ShortcutKey(VirtualKey.F,VirtualKeyModifiers.Control,()=>(settingsSearch??Search).Focus(FocusState.Keyboard));
        ShortcutKey(VirtualKey.Left,VirtualKeyModifiers.Menu,Back);
        ShortcutKey(VirtualKey.Escape,0,()=>{if(DismissPreview(true))return;if(selecting)Clear();else Back();});
        AppWindow.Closing+=ClosingWindow;
        Closed+=(_,_)=>{ResetPreviews();deviceClock.Stop();_=StopDevices();downloadClock.Stop();manager?.Dispose();session.Cancel();ReleaseLibrary();request.Cancel();readingView?.Dispose();store?.Dispose();http.Dispose();};
        Root.Loaded+=Loaded;
        Root.KeyDown+=ExploreKey;
        Root.Loaded+=(_,_)=>{Root.XamlRoot.Changed+=(_,_)=>PlanImages();DispatcherQueue.TryEnqueue(()=>Prefetch(false));};
        Caption();
        changing=false;
        ShowList(prepared:[]);
        Empty.Text="正在加载最新作品…";
    }
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern uint GetDpiForWindow(nint h);
    async Task FinishReadingAsync(){
        if(readingView!=null)CloseReader();
        await historyChange;
        await store.Visits.FlushAsync();
    }
    bool flushingClose;
    async void ClosingWindow(AppWindow sender,AppWindowClosingEventArgs args){
        if(store==null)return;
        args.Cancel=true;
        if(flushingClose)return;
        flushingClose=true;
        Root.IsHitTestVisible=false;
        try{
            await Task.Yield();
            await FinishReadingAsync();
            sender.Closing-=ClosingWindow;
            Close();
        }catch(Exception e) when(e is IOException or UnauthorizedAccessException){
            flushingClose=false;
            Root.IsHitTestVisible=true;
            Tip("尚未完成保存，请检查磁盘和数据库后重新关闭");
        }
    }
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
        if(current!=null)PaintDetail();
        var color=Root.ActualTheme==ElementTheme.Dark?Microsoft.UI.Colors.White:Microsoft.UI.Colors.Black;
        AppWindow.TitleBar.ButtonForegroundColor=color;
        AppWindow.TitleBar.ButtonBackgroundColor=Microsoft.UI.Colors.Transparent;
    }
    void Toggle(TitleBar sender,object args)=>Nav.IsPaneOpen=!Nav.IsPaneOpen;

    void Back()
    {
        if(dialogOpen)return;
        if(Loading.Visibility==Visibility.Visible){
            if(current is {Data:null}){request.Cancel();Loading.Visibility=Visibility.Collapsed;}
            else{NextNavigation();SyncNav();return;}
        }
        RememberPage();
        if(!trail.TryPeek(out var state) || ReturnCover(state))return;
        NextNavigation();
        if(current==null && state.Detail==null)SwitchList(()=>CommitBack(state),0,-12);
        else CommitBack(state);
    }
    void CommitBack(State state,List<Book> prepared=null)
    {
        trail.Pop();
        Clear();
        var same=feed==state.Feed && page==state.Page && query==state.Query && Language.SelectedIndex==state.Filter;
        var old=current;
        feed=state.Feed;
        if(feed?.Deck!=null){
            priorExplore=state.Prior;
            reviewExplore=state.Reviewing;
            savedExplore=feed;
        }
        page=state.Page;
        query=Search.Text=state.Query;
        changing=true;
        Language.SelectedIndex=state.Filter;
        changing=false;
        if(state.Detail==null)PrepareList();
        if(same && page=="探索")ShowExplore();
        if(!same || (state.Detail==null && page is "收藏" or "下载" or "历史" or "关注作者"))ShowList(state.Offset,prepared);
        if(state.Detail!=null)Open(state.Detail,false,restore:state);
        else if(same && state.Columns==columns && state.Height==Book.CardHeight &&
                Math.Abs(state.Offset-Scroll.VerticalOffset)<.5 && page is not ("收藏" or "下载" or "历史" or "关注作者"))
            RevealList(Tile(state.Hot?Hot:Books,old),state.Keyboard);
        else Frame(()=>Restore(state,old));
        Bar.IsBackButtonEnabled=trail.Count>0;
    }
    void Move(string target,string term="",bool jumpToDownloads=false)
    {
        if(authenticating)return;
        if(target=="设置" && store==null){SyncNav();return;}
        if(target=="收藏"){
            if(account==null){SyncNav();_=Accounts();return;}
            _=Browse(new(NativeShelf.Core.Area.Favorites,term,Sort:desktopPrefs.SavedOrder==1?"popular":"favorited"),target,term);
            return;
        }
        if(target=="探索" && savedExplore!=null){ResumeExplore();return;}
        if(target is "发现" or "探索" or "搜索结果" or "今日热门"){
            _=Browse(target switch{"搜索结果"=>new(NativeShelf.Core.Area.Search,term),"今日热门"=>new(NativeShelf.Core.Area.Hot),_=>new()},target,term);
            return;
        }
        NextNavigation();
        var next=ResultsFor(target,term);
        bool primary=target is "发现" or "探索" or "收藏" or "历史" or "书库" or "下载";
        void Apply()=>SwitchList(()=>{
            CommitMove(target,term,next);
            if(jumpToDownloads)Frame(()=>{if(page=="设置")OpenSettingsGroup("下载");});
        },primary?0:14,primary?12:0);
        Apply();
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
        }else SelectPage(name);
    }
    void SelectPage(string name)
    {
        if(authenticating)return;
        if(page==name && current==null){
            if(Loading.Visibility==Visibility.Visible || Still.Source!=null)NextNavigation();
            SyncNav();
            return;
        }
        RememberPage();
        if(!ResumePage(name))Move(name);
    }
    void SyncNav(){
        Nav.SelectedItem=page is "设置" or "设备管理"?SettingsItem:Nav.MenuItems.OfType<NavigationViewItem>().FirstOrDefault(n=>n.Content.ToString()==(page is "今日热门" or "排行榜" or "搜索结果" or "关注作者"?"发现":page));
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
        if(q.Length>0){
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
            Apply();
        }
    }
    void SeeHot(object sender,RoutedEventArgs e)=>Move("今日热门");
    void Popular(object sender,RoutedEventArgs e)=>OpenChart();
    void Reload(object sender,RoutedEventArgs e)=>Refresh();
    void Refresh()
    {
        failedImages.Clear();
        if(current==null && page=="探索"){RenewExplore(null,null);return;}
        if(current==null && (feed!=null || page=="发现")){
            _=Browse(feed==null?new():feed.Route with{Page=1},page,query,true,feed?.Seed);
            return;
        }
        if(current==null)ShowList(Scroll.VerticalOffset);
        else Open(current,false);
        Tip("已刷新");
    }
    List<Book> ResultsFor(string page,string query,int? filter=null)
    {
        if(page is "设置" or "设备管理")return [];
        if(page=="书库")return Ordered(LocalBooks(query),desktopPrefs.LibraryOrder);
        IEnumerable<Book> source=page switch{
            "收藏"=>all.Where(b=>b.Favorite),"历史"=>history.Where(b=>b.LastPage>0),"下载"=>queue,
            _=>Array.Empty<Book>()};
        if(feed!=null && page==this.page && query==this.query)source=feed.Items;
        var index=filter??Language.SelectedIndex;
        var filtered=source.Where(b=>index==0||b.Language==Book.Codes[index]).ToList();
        return page=="收藏"?Ordered(filtered,desktopPrefs.SavedOrder):filtered;
    }
    void ShowList(double offset=0,List<Book> prepared=null)
    {
        Clear();
        SyncNav();
        Bar.IsBackButtonEnabled=trail.Count>0;
        var next=prepared??ResultsFor(page,query);
        if(offset==0 && Scroll.VerticalOffset>0)Scroll.ChangeView(null,0,null,true);
        if(!results.SequenceEqual(next))results=next;
        UpdateOrder();
        FitHeading();
        Heading.Text=page=="发现"?page:page=="搜索结果"?$"“{query}” · {results.Count}":$"{page}  ·  {results.Count}";
        LibraryTools.Visibility=page=="书库" && library!=null?Visibility.Visible:Visibility.Collapsed;
        if(page=="书库"){
            Search.ItemsSource=null;
            if(!scannedBooks && library!=null && results.Count>0)AutoMatchLibrary();
        }
        SearchHint();
        ShowDownloads();
        ShowPreferences();
        SyncSaved.Visibility=page=="收藏"?Visibility.Visible:Visibility.Collapsed;
        ShowAuthors();
        if(page=="关注作者")Heading.Text=$"关注作者 · {authors.Count}";
        HistoryTools.Visibility=page=="历史"?Visibility.Visible:Visibility.Collapsed;
        if(page=="历史")ShowReadingSummary();
        Shortcuts.Visibility=page=="发现"?Visibility.Visible:Visibility.Collapsed;
        Home.Visibility=page=="发现"?Visibility.Visible:Visibility.Collapsed;
        var hasHot=desktopPrefs.ShowHot && feed?.Hot.Any(b=>Language.SelectedIndex==0 || b.Language==Book.Codes[Language.SelectedIndex])==true;
        Hot.Visibility=HotAll.Visibility=HotTitle.Visibility=hasHot?Visibility.Visible:Visibility.Collapsed;
        Empty.Visibility=results.Count>0 || page=="关注作者" && authors.Count>0?Visibility.Collapsed:Visibility.Visible;
        UpdateMore();
        ChooseBooks.IsEnabled=results.Count>0 && page!="下载";
        Empty.Text=page switch{"历史" when readingStates.Count==0=>"开始阅读后，进度会显示在这里。","书库" when query.Length>0=>"没有匹配的作品，试试其他书名、作者或编号。","书库" when activeShelf.Id!="all"=>"此书架暂无匹配作品，可切回“全部作品”。","书库"=>"添加 CBZ、ZIP 文件或文件夹，开始阅读。下载完成的作品也会出现在这里。","关注作者"=>"在作品详情中关注作者后，可在这里查看新作","下载"=>"下载队列为空",_=>"没有符合条件的作品"};
        ShowExplore();
        var cards=page=="探索"?null:results;
        if(StreamPage){
            if(Books.ItemsSource is not System.Collections.ObjectModel.ObservableCollection<Book> rows || !rows.SequenceEqual(results))
                Books.ItemsSource=new System.Collections.ObjectModel.ObservableCollection<Book>(results);
        }else if(!ReferenceEquals(Books.ItemsSource,cards))Books.ItemsSource=cards;
        ArrangeCards();
        Frame(()=>{
            if(Math.Abs(Scroll.VerticalOffset-offset)>.5)Scroll.ChangeView(null,offset,null,true);
            Prefetch(false);
            PlanImages();
        });
    }
    void Density(object sender,RoutedEventArgs e){
        var state=Snapshot();
        SavePreference(desktopPrefs with{Cover=int.Parse((string)((MenuFlyoutItem)sender).Tag)});
        ArrangeCards();
        Frame(()=>Restore(state,null));
    }
    void FitHeading(){
        SortLabel.Visibility=Scroll.ActualWidth<640?Visibility.Collapsed:Visibility.Visible;
        Heading.MaxWidth=Math.Clamp(Scroll.ActualWidth-(page=="书库"?280:SortButton.Visibility==Visibility.Visible?430:346),48,320);
    }
    void SearchHint(){
        bool brief=Search.Width<285;
        Search.PlaceholderText=page switch{
            "书库"=>brief?"搜索书库":"搜索书库、作者或编号",
            "收藏"=>"搜索我的收藏",
            _=>brief?"搜索作品":"搜索作品、作者、标签或编号"
        };
    }
    void Resize(object sender,SizeChangedEventArgs e)
    {
        if(all==null)return;
        bool finishBack=flyingBack;
        EndFlight();
        if(finishBack && trail.TryPeek(out var previous)){
            NextNavigation();
            CommitBack(previous);
            if(current==null)RevealList();
        }
        DismissPreview(true);
        bool narrow=Root.ActualWidth<720;
        var slot=narrow?NarrowSearch:WideSearch;
        if(slot.Children.Count==0){
            (narrow?WideSearch:NarrowSearch).Children.Remove(Search);
            slot.Children.Add(Search);
        }
        Search.Margin=narrow?new Thickness(16,0,16,10):new Thickness(0);
        Search.Width=narrow?double.NaN:Math.Clamp(Root.ActualWidth-550,150,460);
        SearchHint();
        bool slim=Scroll.ActualWidth<565;
        ImportFiles.Visibility=ImportFolder.Visibility=slim?Visibility.Collapsed:Visibility.Visible;
        ImportMenu.Visibility=slim?Visibility.Visible:Visibility.Collapsed;
        ShelfPicker.MaxWidth=Math.Clamp(Scroll.ActualWidth-235,124,224);
        bool compact=Scroll.ActualWidth<880;
        Grid.SetRow(Shortcuts,compact?1:0);
        Grid.SetColumn(Shortcuts,compact?0:1);
        Grid.SetColumnSpan(Shortcuts,compact?6:1);
        Shortcuts.Margin=compact?new Thickness(-8,6,0,0):new Thickness(16,0,0,0);
        ArrangeCards();
        if(current==null && StreamPage)Frame(()=>Prefetch(scrollReverse));
        ArrangeOffer();
        SizeSettings();
        double detailWidth=Scroll.ActualWidth-2*Math.Max(0,(Scroll.ActualWidth-1360)*.055);
        DetailContent.MaxWidth=Math.Max(1,detailWidth);
        DetailTitle.FontSize=Math.Clamp(detailWidth*.020,26,42);
        bool wide=Scroll.ActualWidth>=620;
        Hero.ColumnDefinitions[0].Width=wide?GridLength.Auto:new GridLength(1,GridUnitType.Star);
        Hero.ColumnDefinitions[1].Width=wide?new GridLength(1,GridUnitType.Star):new GridLength(0);
        Hero.ColumnSpacing=wide?Math.Clamp(detailWidth*.029,24,80):0;
        Grid.SetColumn(Meta,wide?1:0);
        Grid.SetRow(Meta,wide?0:1);
        bool compactDetail=Surface.ActualHeight<760;
        Hero.Padding=new Thickness(wide?28:14,compactDetail?14:24,wide?28:14,12);
        Poster.Width=wide?Math.Clamp(Math.Min(detailWidth*.26,Surface.ActualHeight*.33),158,680):128;
        Poster.Height=Poster.Width*1.414;
        Meta.Spacing=compactDetail?5:Math.Clamp(Surface.ActualHeight*.012-2,7,19);
        FitHeading();
        PlanImages();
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
            foreach(var image in mounted)
                if(image.DataContext is Book b)b.Update(nameof(Book.Height));
        }
        IEnumerable<Book> popular=feed!=null?feed.Hot.Where(b=>Language.SelectedIndex==0||b.Language==Book.Codes[Language.SelectedIndex]):Enumerable.Empty<Book>();
        var hot=page=="发现" && desktopPrefs.ShowHot?popular.Take(Math.Max(1,(int)(width/292))).ToList():null;
        if(hot!=null)for(int i=0;i<hot.Count;i++)hot[i].Rank=i+1;
        if(hot==null || Hot.ItemsSource is not List<Book> previous || !hot.SequenceEqual(previous))Hot.ItemsSource=hot;
    }
    void Moved(object sender,ScrollViewerViewChangedEventArgs args)
    {
#if SHELF_CHECKS
        if(layerOnly)return;
#endif
        // A distant jump can leave a focused recycled row as the repeater anchor.
        if(page!="探索" && Scroll.VerticalOffset==0 && prior>Scroll.ViewportHeight && results.Count>0 && Books.TryGetElement(0)==null){
            Scroll.Focus(FocusState.Programmatic);
            Books.GetOrCreateElement(0).StartBringIntoView(new BringIntoViewOptions{AnimationDesired=false});
        }
        StopHover();
        scrollReverse=Scroll.VerticalOffset<prior;
        scrollMoving=args.IsIntermediate;
        if(!rangePending){
            rangePending=true;
            Frame(()=>{
                rangePending=false;
                if(current!=null)return;
                TrackScrollFrame(scrollMoving);
                Prefetch(scrollReverse);
            });
        }
        prior=Scroll.VerticalOffset;
        if(desktopPrefs.AutoPage && current==null && prior>0 && Scroll.ScrollableHeight-prior<Scroll.ViewportHeight*.7)_=Append();
    }
    bool rangePending,scrollReverse,scrollMoving;
    readonly System.Diagnostics.Stopwatch scrollClock=System.Diagnostics.Stopwatch.StartNew();
    double lastScrollFrame,frameBudget=1000d/60;
    bool reduceAhead;
    void TrackScrollFrame(bool moving){
        double now=scrollClock.Elapsed.TotalMilliseconds;
        double interval=now-lastScrollFrame;
        bool limited=false;
        if(moving && lastScrollFrame>0 && interval<120){
            // Infer the active cadence from rendering callbacks, including remote displays.
            limited=interval>frameBudget*1.55;
            frameBudget+=((Math.Clamp(interval,4,34)-frameBudget)*(interval<frameBudget?.4:.08));
        }
        lastScrollFrame=moving?now:0;
        if(limited!=reduceAhead){reduceAhead=limited;PlanImages();}
    }
    (int first,int last) VisibleRange()
    {
#if SHELF_CHECKS
        rangesMeasured++;transformsMeasured++;
#endif
        int first=int.MaxValue,last=-1;
        if(realized.Count==0)return(first,last);
        double origin=Top(Books,Scroll),height=Scroll.ViewportHeight;
        foreach(var (element,index) in realized){
            var y=origin+element.ActualOffset.Y;
            if(y<height && y+element.ActualSize.Y>0){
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
        ahead=[];
        if(last>=0 && last<results.Count){
            var window=Core.WindowPlan(first,last,results.Count,reverse);
            ahead=window.indices;
            if(desktopPrefs.AutoPage && StreamPage && !reverse && window.more && Loading.Visibility!=Visibility.Visible && !Failure.IsOpen)
                _=Append();
        }
        PlanImages();
    }
    void Shortcut(object sender,RoutedEventArgs e)
    {
        var btn=(Button)sender;
        var label=((TextBlock)((StackPanel)btn.Content).Children[1]).Text;
        if(label=="关注作者")Move(label);
        else if(label=="随机一本")_=OpenOnline(0);
        else {
            var menu=new MenuFlyout();
            foreach(var t in all.SelectMany(b=>b.Tags).Distinct().Take(80)){
                var item=new MenuFlyoutItem{Text=t};
                item.Click+=(_,_)=>SearchTag(all.SelectMany(b=>b.Labels).FirstOrDefault(label=>label.Name==t),t);
                menu.Items.Add(item);
            }
            if(menu.Items.Count==0){Tip("暂无可用标签，请刷新后重试");return;}
            menu.ShowAt(btn);
        }
    }
    static bool Down(VirtualKey key)=>InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(CoreVirtualKeyStates.Down);
    void Pick(object sender,RoutedEventArgs e)
    {
        if(swept)return;
        var b=(Book)((Button)sender).DataContext;
        var button=(Button)sender;
        if(b.LocalPath!=null){
            if(page=="书库" && (selecting || Down(VirtualKey.Control) || Down(VirtualKey.Shift)))
                Select(b,Down(VirtualKey.Shift),Down(VirtualKey.Control));
            else if(page=="书库")LocalDetail(b,(Grid)button.Parent);
            else _=OpenArchive(b.LocalPath);
            return;
        }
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
        foreach(var book in results.Concat(Hot.ItemsSource as List<Book> ?? []).Where(b=>page=="书库" || b.LocalPath==null).Distinct())Mark(book,true);
        UpdateSelection();
    }
    void UpdateSelection()
    {
        bool local=page=="书库";
        Count.Text=$"已选 {selection.Count} 项";
        GroupBatch.Visibility=local?Visibility.Visible:Visibility.Collapsed;
        GroupBatch.IsEnabled=selection.Count>=2;
        SubmitBatch.Visibility=SaveBatch.Visibility=UnsaveBatch.Visibility=local?Visibility.Collapsed:Visibility.Visible;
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
        sweepStart=null;sweepList=null;crossed.Clear();edgeScroll.Stop();
        batchEdits?.Cancel();
        foreach(var b in selection.ToArray())Mark(b,false);
        if(reset)anchor=null;
        BatchState(false);
    }
    void Cancel(object sender,RoutedEventArgs e)=>Clear();
    void Download(object sender,RoutedEventArgs e)=>Enqueue(current==null?selection:new[]{current});
    void Enqueue(IEnumerable<Book> items)
    {
        if(downloads==null){Tip("正在初始化下载队列");return;}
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
            var remove=new MenuFlyoutItem{Text="清除此书的阅读记录…"};
            remove.Click+=async (_,_)=>{
                var confirm=new ContentDialog{XamlRoot=Root.XamlRoot,RequestedTheme=Root.RequestedTheme,
                    Title="清除此书的阅读记录？",Content="将同时清除此版本的续读位置和单本阅读设置。漫画文件会保留。",
                    PrimaryButtonText="清除",CloseButtonText="取消",DefaultButton=ContentDialogButton.Close};
                bool accepted=false;
                confirm.PrimaryButtonClick+=(_,_)=>accepted=true;
                await Present(confirm);
                if(accepted){await DeleteVisit(b);ShowList(Scroll.VerticalOffset);}
            };
            menu.Items.Add(remove);
            if(b.LocalPath!=null){menu.ShowAt(card,e.GetPosition(card));return;}
        }
        if(page=="书库" && b.LocalPath!=null){
            var source=library;
            var entry=b.Versions.Single(v=>v.LocalKey==b.LocalKey);
            menu.Items.Add(MenuCommand("作品详情",()=>{if(source==library)LocalDetail(b,card,review:true);}));
            menu.Items.Add(MenuCommand("直接阅读",()=>{if(source==library)_=OpenArchive(b.LocalPath,local:b);}));
            menu.Items.Add(MenuCommand("按编号复核或更新",()=>{if(source==library)ReviewLocal(entry);}));
            if(b.Versions.Length>1){
                menu.Items.Add(MenuCommand("切换或管理版本",()=>{if(source==library)ManageEditions(b.Versions,false,b.LocalKey);}));
                menu.Items.Add(MenuCommand("解除版本组",()=>{if(source==library)UngroupEditions(b);}));
            }else menu.Items.Add(MenuCommand("移出书库",()=>{if(source==library)RemoveLocal(b);}));
            if(selection.Count>=2 && selection.Contains(b))
                menu.Items.Add(MenuCommand("归为多版本",()=>{if(source==library)GroupSelected(null,null);}));
            menu.ShowAt(card,e.GetPosition(card));
            e.Handled=true;
            return;
        }
        if(page=="探索")AddFeedback(menu,b);
        var favorite=new MenuFlyoutItem{Text=b.Hint};
        favorite.Click+=async (_,_)=>await ToggleFavorite(b);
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
        if(b.Data==null){_=OpenOnline(b.Id,origin,keyboard);return;}
        var related=(b.Data.Related??[]).Where(c=>!c.Blacklisted && c.Id!=b.Id).DistinctBy(c=>c.Id).Select(online.Map).Take(Math.Max(6,columns)).ToList();
        if(origin?.DataContext!=b)origin=null;
        if(push)Lift(origin);
        ShowDetail(b,push,origin,keyboard,restore,related);
    }
    void ShowDetail(Book b,bool push,Grid origin,bool keyboard,State restore,List<Book> related)
    {
        var filling=current==b && !push && restore==null && !DetailContent.IsHitTestVisible;
        DetailContent.IsHitTestVisible=b.Data!=null;
        var cover=(origin?.DataContext==b?OriginImage(origin)?.Source:null)??cache.ImageFor(b);
        if(push)trail.Push(Snapshot(b,origin?.Name=="Ranked",keyboard));
        Clear();
        current=b;
        Detail.DataContext=b;
        DetailHeart.Visibility=MiniHeart.Visibility=DetailDownload.Visibility=Mini.Children[3].Visibility=b.WebActions;
        if(b.LocalPath!=null)DownloadLabel.Text="本地";
        Poster.DataContext=b;
        Tools.IsHitTestVisible=false;
        Language.IsEnabled=ViewButton.IsEnabled=RefreshButton.IsEnabled=false;
        foreach(Button shortcut in Shortcuts.Children)shortcut.IsEnabled=false;
        Scroll.IsEnabled=false;
        Bar.IsBackButtonEnabled=true;
        if(!filling){
            Art.ImageSource=null;
            Poster.Source=cover;
            DetailTitle.MaxLines=2;
            Mini.DataContext=b;
            Mini.Visibility=Visibility.Collapsed;
            PaintDetail();
            if(cover!=null)Frame(()=>PosterReady(null,null));
        }
        PlanImages();
        Number.Text=$"作品编号   {b.Data?.Id??b.Id:D4}";
        if(b.Data?.UploadDate>0)Number.Text+=$"     ·     {DateTimeOffset.FromUnixTimeSeconds(b.Data.UploadDate):yyyy-MM-dd}";

        Details();
        Meta.IsHitTestVisible=b.Data!=null;
        DetailExplore.Visibility=b.WebActions;
        PrimaryRead.IsEnabled=b.Data!=null;
        RenderDetailTags(b.Labels.Where(t=>t.Type!="group" || t.Name!=b.Author || b.Labels.Any(a=>a.Type=="artist")).ToArray());
        DetailFlag.Visibility=b.Flag==null?Visibility.Collapsed:Visibility.Visible;
        stripCache.Clear();
        stripStart=restore?.StartPage??1;
        Pages.Tag=null;
        RenderPages();
        if(restore?.Expanded==true)ShowAllPages(true);
        PreviewScroll.ChangeView(0,null,null,true);
        if(Related.ItemsSource is not List<Book> previous || !previous.SequenceEqual(related))
            Related.ItemsSource=related;
        _=online.Enrich(related,request.Token);
        Detail.IsHitTestVisible=true;
        Detail.Visibility=Visibility.Visible;
        if(flightSource!=null && !filling){
            Poster.Opacity=0;
            if(relatedStart!=null)Layer(DetailContent).Opacity=0;
            else Layer(Detail).Opacity=0;
            Frame(()=>ExpandCover(false));
        }
        if(filling){PlanImages();return;}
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
        ReadLabel.Text=current.Finished?"重新阅读":resume?"继续阅读":"开始阅读";
        ReadingProgress.Visibility=current.LastPage>0 && current.Pages>0?Visibility.Visible:Visibility.Collapsed;
        if(ReadingProgress.Visibility==Visibility.Visible){
            var percent=Math.Clamp(current.Progress,0,100);
            ReadingProgressBar.Value=percent;
            ReadingProgressText.Text=$"第 {current.LastPage} / {current.Pages} 页 · {percent:0}%";
            ToolTipService.SetToolTip(ReadingProgress,$"最远第 {current.Furthest} 页"+(current.Visited==default?"":$" · {current.Visited.LocalDateTime:g}"));
        }
        UpdateStart();
        TaskState();
        HeartState();
        var artists=current.Labels.Where(t=>t.Type=="artist").ToList();
        Follow.Visibility=artists.Count==0?Visibility.Collapsed:Visibility.Visible;
        Follow.IsEnabled=artists.Count>0;
        Follow.Content=artists.Count>1?"管理关注":artists.Count==1 && authors.ContainsKey(artists[0].Id)?"已关注":"+ 关注";
    }
    void RenderDetailTags(NativeShelf.Core.Tag[] labels)
    {
        Tags.Children.Clear();
        var groups=new[]{("group","社团"),("parody","原作"),("character","角色"),("tag","题材"),("category","分类")};
        foreach(var (type,title) in groups){
            var items=labels.Where(t=>t.Type==type).DistinctBy(t=>t.Id).ToArray();
            if(items.Length==0)continue;
            var row=new Grid{ColumnDefinitions={new ColumnDefinition{Width=new GridLength(34)},new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)}},ColumnSpacing=10};
            row.Children.Add(new TextBlock{Text=title,FontSize=12,Opacity=.76,Margin=new Thickness(0,5,0,0),VerticalAlignment=VerticalAlignment.Top});
            var panel=new TagPanel();
            foreach(var label in items){
                var button=new Button{Tag=label,Content=label.Name,FontSize=13,Padding=new Thickness(10,3,10,3),CornerRadius=new CornerRadius(6),MinHeight=28,HorizontalContentAlignment=HorizontalAlignment.Center,VerticalContentAlignment=VerticalAlignment.Center,FocusVisualMargin=new Thickness(-1)};
                StyleTag(button,type,label.Name);
                button.Loaded+=PressReady; button.Click+=TagClicked; panel.Children.Add(button);
            }
            FoldTags(panel); Grid.SetColumn(panel,1); row.Children.Add(panel); Tags.Children.Add(row);
        }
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
        data.SetText(((MenuFlyoutItem)sender).Text switch{"复制标题"=>current.Title,"复制编号"=>current.Data.Id.ToString(),_=>$"https://nhentai.net/g/{current.Data.Id}/"});
        Clipboard.SetContent(data);
        Tip("已复制");
    }
    void TagClicked(object sender,RoutedEventArgs e){
        if(((Button)sender).Tag is NativeShelf.Core.Tag label)SearchTag(label,label.Name);
    }
    void ApplyBrand()
    {
        var name=Root.ActualTheme==ElementTheme.Dark?"NativeDark":"Native";
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory,name+".ico"));
        Brand.Source=new Microsoft.UI.Xaml.Media.Imaging.BitmapImage(new Uri(Path.Combine(AppContext.BaseDirectory,name+".png")));
    }
    void Similar(object sender,RoutedEventArgs e)=>Explore(current);
    void Read(object sender,RoutedEventArgs e){
        Reader(current.ReadingStart);
    }
}
