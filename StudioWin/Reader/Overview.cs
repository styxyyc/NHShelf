using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.System;

namespace Shelf.Reading;

internal sealed partial class ReaderView
{
    Grid overview;
    ScrollViewer browser;
    Canvas pages;
    Button dismiss;
    int columns, cursor;
    bool relocating, restoreTools;
    const int Pitch=140, RowHeight=198;
    readonly SemaphoreSlim previews=new(3);
    sealed record Tile(Button Button,Image Image,CancellationTokenSource Lifetime);
    readonly Dictionary<int,Tile> tiles=new();

    Button OverviewButton(){
        var button=Btn("",OpenOverview);
        button.Content=new FontIcon{Glyph="\uECA5",FontSize=16};
        AutomationProperties.SetName(button,"内页总览");
        AutomationProperties.SetAcceleratorKey(button,"T");
        ToolTipService.SetToolTip(button,"内页总览  T");
        return button;
    }

    void OpenOverview(){
        if(disposed || overview!=null)return;
        StopMotion();
        restoreTools=top.Visibility==Visibility.Visible;
        Tools(false);
        cursor=Current;
        columns=0;
        overview=new Grid{Background=Brush(0x101115)};
        overview.PointerPressed+=(_,e)=>{
            if(e.GetCurrentPoint(overview).Properties.IsXButton1Pressed){e.Handled=true;CloseOverview();}
        };
        overview.RowDefinitions.Add(new(){Height=GridLength.Auto});
        overview.RowDefinitions.Add(new());
        var header=new Grid();
        dismiss=Btn("关闭  Esc",()=>CloseOverview());
        Bar(header,new TextBlock{Text="内页总览",FontSize=19,VerticalAlignment=VerticalAlignment.Center},
            dismiss,new TextBlock{Text=$"第 {Current} 页  /  {source.Count}",Opacity=.78,
                TextTrimming=TextTrimming.CharacterEllipsis,VerticalAlignment=VerticalAlignment.Center});
        pages=new Canvas();
        browser=new ScrollViewer{Content=pages,BringIntoViewOnFocusChange=false,HorizontalScrollMode=ScrollMode.Disabled,
            VerticalScrollBarVisibility=ScrollBarVisibility.Auto,IsTabStop=false};
        SetRow(browser,1);
        overview.Children.Add(header);
        overview.Children.Add(browser);
        browser.SizeChanged+=ResizeOverview;
        browser.ViewChanged+=ScrollOverview;
        Children.Add(overview);
    }

    void CloseOverview(int? jump=null){
        if(overview==null)return;
        browser.SizeChanged-=ResizeOverview;
        browser.ViewChanged-=ScrollOverview;
        foreach(var tile in tiles.Values)Release(tile);
        tiles.Clear();
        Children.Remove(overview);
        overview=null;browser=null;pages=null;dismiss=null;
        if(disposed)return;
        Tools(restoreTools);
        Focus(FocusState.Programmatic);
        if(jump.HasValue && jump.Value!=Current)Jump(jump.Value);
    }

    void Release(Tile tile){
        tile.Lifetime.Cancel();
        tile.Lifetime.Dispose();
        tile.Image.Source=null;
        pages.Children.Remove(tile.Button);
    }

    void ResizeOverview(object sender,SizeChangedEventArgs args){
        if(browser.ActualHeight<=0 || browser.ActualWidth<=0)return;
        columns=Math.Max(1,(int)(browser.ActualWidth-24)/Pitch);
        pages.Height=((source.Count+columns-1)/columns)*RowHeight+16;
        relocating=true;
        DispatcherQueue.TryEnqueue(()=>{
            if(!ReferenceEquals(browser,sender))return;
            relocating=false;
            Locate(cursor,true);
        });
    }
    void ScrollOverview(object sender,ScrollViewerViewChangedEventArgs args){
        if(relocating || columns==0)return;
        DrawRange(browser.VerticalOffset);
        if(!tiles.ContainsKey(cursor) && tiles.Count>0){
            cursor=tiles.Keys.Min();
        }
    }
    void Locate(int page,bool center=false){
        int destination=Math.Clamp(page,1,source.Count);
        double y=(destination-1)/columns*RowHeight+8;
        double h=browser.ActualHeight;
        double offset=center?y-(h-RowHeight)/2:Math.Clamp(browser.VerticalOffset,y+RowHeight-Math.Max(h,RowHeight),y);
        offset=Math.Clamp(offset,0,Math.Max(0,pages.Height-h));
        relocating=true;
        DrawRange(offset);
        browser.ChangeView(null,offset,null,true);
        relocating=false;
        cursor=destination;
        tiles[destination].Button.Focus(center?FocusState.Programmatic:FocusState.Keyboard);
    }
    void DrawRange(double offset){
        offset=Math.Clamp(offset,0,Math.Max(0,pages.Height-browser.ActualHeight));
        int first=Math.Max(0,(int)((offset-8)/RowHeight))*columns+1;
        int end=Math.Min(source.Count,Math.Max(1,(int)Math.Ceiling((offset+browser.ActualHeight-8)/RowHeight))*columns);
        if(tiles.Any(kv=>(kv.Key<first || kv.Key>end) && kv.Value.Button.FocusState!=FocusState.Unfocused))
            Focus(FocusState.Programmatic);
        foreach(int p in tiles.Keys.Where(p=>p<first || p>end).ToArray()){
            Release(tiles[p]);
            tiles.Remove(p);
        }
        double margin=Math.Max(0,(browser.ActualWidth-columns*Pitch)/2);
        for(int p=first;p<=end;p++){
            if(!tiles.TryGetValue(p,out var tile))tiles[p]=tile=CreateTile(p);
            Canvas.SetLeft(tile.Button,margin+(p-1)%columns*Pitch+5);
            Canvas.SetTop(tile.Button,8+(p-1)/columns*RowHeight);
        }
    }

    Tile CreateTile(int page){
        var image=new Image{Width=116,Height=150,Stretch=Stretch.Uniform};
        var label=new TextBlock{Text=page==Current?$"当前 · {page}":page.ToString(),HorizontalAlignment=HorizontalAlignment.Center};
        var body=new StackPanel{Spacing=4};
        body.Children.Add(image);body.Children.Add(label);
        var button=Btn("",()=>CloseOverview(page));
        button.Width=Pitch-10;button.Height=RowHeight-10;button.Padding=new(2);button.Content=body;
        button.BorderThickness=new(2);button.CornerRadius=new(8);
        if(page==Current)button.BorderBrush=Brush(0xF55367);
        AutomationProperties.SetName(button,$"第 {page} 页"+(page==Current?"，当前页":""));
        button.GotFocus+=(_,_)=>cursor=page;
        pages.Children.Add(button);
        var tile=new Tile(button,image,new());
        _=LoadThumb(page,image,label,tile.Lifetime.Token);
        return tile;
    }
    async Task LoadThumb(int page,Image image,TextBlock label,CancellationToken token){
        try{
            await previews.WaitAsync(token);
            try{
                var bytes=await source.PreviewAsync(page,token);
                token.ThrowIfCancellationRequested();
                if(bytes==null){label.Text=$"{page} · 打开原页";return;}
                using var stream=new MemoryStream(bytes);
                using var input=stream.AsRandomAccessStream();
                var bitmap=new BitmapImage{DecodePixelWidth=(int)Math.Clamp(116*XamlRoot.RasterizationScale,116,320)};
                await bitmap.SetSourceAsync(input);
                if(!token.IsCancellationRequested)image.Source=bitmap;
            }finally{previews.Release();}
        }catch(OperationCanceledException) when(token.IsCancellationRequested){}
        catch(Exception){if(!token.IsCancellationRequested)label.Text=$"{page} · 打开原页";}
    }
    bool OverviewKey(VirtualKey key){
        if(key is VirtualKey.Escape or VirtualKey.Back or VirtualKey.T){CloseOverview();return true;}
        if(columns==0 || relocating)return true;
        int step=Math.Max(1,(int)browser.ActualHeight/RowHeight)*columns;
        switch(key){
            case VirtualKey.Left: Locate(cursor-1);break;
            case VirtualKey.Right: Locate(cursor+1);break;
            case VirtualKey.Up: Locate(cursor-columns);break;
            case VirtualKey.Down: Locate(cursor+columns);break;
            case VirtualKey.Home: Locate(1);break;
            case VirtualKey.End: Locate(source.Count);break;
            case VirtualKey.PageUp: Locate(cursor-step);break;
            case VirtualKey.PageDown: Locate(cursor+step);break;
            case VirtualKey.Enter: case VirtualKey.Space:
                if(dismiss.FocusState!=FocusState.Unfocused)CloseOverview();
                else CloseOverview(cursor);
                break;
            case VirtualKey.Tab:
                if(dismiss.FocusState!=FocusState.Unfocused)Locate(cursor);
                else dismiss.Focus(FocusState.Keyboard);
                break;
            default:return false;
        }
        return true;
    }
}
