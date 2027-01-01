using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using System.Text.Json;
using Shelf.Library;

namespace Shelf;

public sealed partial class Main
{
    async Task CheckLayout(Action<bool,string> check){
        check(NativeShelf.Core.RustCore.Available,"trusted DLL");
        check(Core.Ahead(8,15,24,false).SequenceEqual(Enumerable.Range(16,8)) &&
            Core.Ahead(3,8,24,true).SequenceEqual(new[]{2,1,0}),"forward and reverse prefetch");
        var initialWindow=Core.WindowPlan(0,7,25,false);
        var nearEnd=Core.WindowPlan(8,15,25,false);
        check(!initialWindow.more && initialWindow.indices.SequenceEqual(Enumerable.Range(8,12)) &&
            nearEnd.more && nearEnd.indices.SequenceEqual(Enumerable.Range(16,9)),"discovery prefetch and page threshold");
        // Copy Core/samples/smart/{request,cases}.json alongside the check executable.
        JsonElement Read(string name)=>JsonSerializer.Deserialize<JsonElement>(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,name+".json")));
        var sample=Read("request");
        var options=new JsonSerializerOptions{PropertyNameCaseInsensitive=true};
        foreach(var test in Read("cases").EnumerateArray()){
            JsonElement Field(string name)=>test.TryGetProperty(name,out var field)?field:sample.GetProperty(name);
            string[] ids;
            try{ids=SmartRules.Filter(Field("items").Deserialize<SmartItem[]>(options),Field("rule").Deserialize<SmartRule>(options));}
            catch(JsonException) when(test.GetProperty("expected").ValueKind==JsonValueKind.Null){ids=null;}
            var expected=test.GetProperty("expected").Deserialize<string[]>();
            check(expected==null?ids==null:ids!=null && ids.SequenceEqual(expected),"smart "+test.GetProperty("name"));
        }
        await Shot("library-wide",500);
        void Size(int width)=>AppWindow.ResizeClient(new((int)(width*Root.XamlRoot.RasterizationScale),(int)(690*Root.XamlRoot.RasterizationScale)));
        Size(550);
        await Shot("library-compact",520);
        check(Search.ActualWidth>400 && ImportMenu.Visibility==Visibility.Visible && ShelfLabel.Text=="智能书架","compact search, import and shelf entry");
        Size(420);
        await Shot("library-small",520);
        var shelf=new SmartShelf("test","本月想读的长篇漫画与多语言特别收藏",new());
        ChooseShelf(shelf,[shelf]);
        await Shot("library-rule",420);
        check(!Heading.IsTextTrimmed && Search.ActualWidth>300 && LibraryTools.ActualHeight<40,"420 DIP title and single tool row");
        Size(1280);
        await Task.Delay(450);
        check(WideSearch.Children.Contains(Search) && ImportFiles.Visibility==Visibility.Visible,"restored desktop controls");
        Size(420);
        await Task.Delay(380);
        Move("设置");
        await Task.Delay(400);
        await Shot("dav-link",350);
        var link=((StackPanel)settingSections["账户与身份"].Content).Children.OfType<HyperlinkButton>().Single(b=>b.Content.ToString().StartsWith("WebDAV"));
        ((IInvokeProvider)new HyperlinkButtonAutomationPeer(link).GetPattern(PatternInterface.Invoke)).Invoke();
        await Shot("dav-settings",620);
        var controls=((StackPanel)settingSections["备份与同步"].Content).Children.OfType<Grid>().SelectMany(g=>g.Children.OfType<Button>())
            .Where(b=>b.Content as string is "手动连接" or "手动同步").ToArray();
        check(controls.Length==2 && controls.All(b=>b.IsEnabled && Top(b,Scroll)>=0 && Top(b,Scroll)+b.ActualHeight<Scroll.ActualHeight),"WebDAV shortcut reveals both actions");
    }
}
