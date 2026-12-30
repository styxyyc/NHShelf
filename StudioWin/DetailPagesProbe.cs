using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Api=NativeShelf.Core;

namespace Shelf;
public sealed partial class Main{
    async Task CheckDetailPages(Action<bool,string> check,Func<Func<bool>,Task> until){
        void Click(Button b)=>((IInvokeProvider)new ButtonAutomationPeer(b).GetPattern(PatternInterface.Invoke)).Invoke();
        var pages=Enumerable.Range(1,64).Select(i=>new Api.PageImage(i,$"galleries/901/{i}.png",128,128,$"galleries/901/{i}t.png")).ToArray();
        var book=new Api.Book(901,new("远山与海 · 第三卷","","远山与海 · 第三卷"),new(pages[0].Path),new(pages[0].Thumbnail),[],64,0,pages);
        var card=online.Map(book.Summary);
        card.Data=book;
        ShowDetail(card,true,null,false,null,[]);
        await Shot("detail-actions",650);
        var actions=(StackPanel)PrimaryRead.Parent;
        check(actions.Children.Count==4 && actions.Children.Cast<Button>().All(b=>b.IsEnabled && b.ActualWidth>0)
            && actions.ActualWidth>=actions.Children.Sum(b=>b.ActualSize.X)+27 && actions.TransformToVisual(Meta).TransformPoint(default).Y>=Meta.Children[0].ActualSize.Y,"four actions below title");
        check(PreviewScroll.Visibility==Visibility.Visible && Pages.Children.Count==8 && ExpandPages.Content as string=="展开全部","initial eight pages");
        var heart=(Button)actions.Children[1];
        Click(heart);
        await until(()=>card.Favorite && !editingFavorites);
        await Shot("detail-favorite",200);
        Click(heart);
        await until(()=>!card.Favorite && !editingFavorites);
        check(((FontIcon)heart.Content).Glyph==card.Glyph,"favorite toggle and restore");
        Click(ExpandPages);
        await until(()=>AllPages.TryGetElement(9)!=null);
        await Shot("detail-expanded",1150);
        check(AllPages.ItemsSourceView.Count==64 && ExpandPages.Content as string=="收起","expand 64 pages");
        Click(ExpandPages);
        await until(()=>AllPages.Visibility==Visibility.Collapsed);
        await Shot("detail-collapsed",300);
        check(PreviewScroll.Visibility==Visibility.Visible && ExpandPages.Content as string=="展开全部","collapse restores strip");
        Click(ExpandPages);
        await until(()=>AllPages.Visibility==Visibility.Visible && Detail.ScrollableHeight>=860);
        Detail.ChangeView(null,860,null,true);
        await until(()=>Math.Abs(Detail.VerticalOffset-860)<1 && AllPages.TryGetElement(32)!=null);
        await until(()=>Enumerable.Range(27,36).All(i=>AllPages.TryGetElement(i) is Button b && ((Image)((Grid)b.Content).Children[0]).Source!=null));
        await Shot("detail-target",200);
        var offset=Detail.VerticalOffset;
        var tile=(Button)AllPages.TryGetElement(32);
        var y=tile.TransformToVisual(Detail).TransformPoint(default).Y;
        check(y>=0 && y<Detail.ActualHeight && ((Image)((Grid)tile.Content).Children[0]).Source!=null,"page 33 visible");
        Click(tile);
        await until(()=>readingView?.Current==33);
        await Shot("detail-reader",450);
        check(readingView.Current==33,"jump to page 33");
        for(int i=0;i<2 && readingView!=null;i++)readingView.Command(Windows.System.VirtualKey.Escape);
        await Shot("detail-return",450);
        check(readingView==null && current==card && ReadLabel.Text=="继续阅读","return to same work");
        check(AllPages.Visibility==Visibility.Visible && Math.Abs(Detail.VerticalOffset-offset)<1,$"return offset {offset} -> {Detail.VerticalOffset}");
        Detail.ChangeView(null,0,null,true);
        await until(()=>Detail.VerticalOffset==0);
        Click(PrimaryRead);
        await until(()=>readingView?.Current==33);
        check(card.LastPage==33,"primary action resumes page 33");
        CloseReader();
        AppWindow.ResizeClient(new((int)(420*Root.XamlRoot.RasterizationScale),(int)(720*Root.XamlRoot.RasterizationScale)));
        await Shot("detail-small",600);
        check(actions.Children.Cast<Button>().All(b=>b.TransformToVisual(Detail).TransformPoint(default).X+b.ActualWidth<=Detail.ActualWidth),"420 DIP actions fit");
    }
}
