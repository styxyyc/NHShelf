using System.Windows.Automation;
using static NativeShelf.UI.Elements;

namespace NativeShelf.UI;

public partial class Shell
{
    TextBox? settingsSearch;
    sealed class SettingsIndex
    {
        readonly WrapPanel menu=new();
        readonly Grid layout=new();
        readonly Border divider=Rule();
        readonly StackPanel top;
        readonly Dictionary<string,FrameworkElement> sections = new();
        readonly List<(FrameworkElement Heading, Button Tab, TextBlock Label)> tabs=[];
        Button? activeTab;
        readonly StackPanel results=new(){MaxWidth=890,Margin=new(30,12,30,20)};
        readonly List<(string Title,string Group,string Terms,FrameworkElement Target)> index=[];
        readonly TextBox query=new(){Height=34,MaxLength=80,Padding=new(10,0,30,0),ToolTip="查找设置  Ctrl+F"};
        readonly ScrollViewer viewer,found;
        readonly StackPanel page;
        string category="";
        Border? selected;
        FrameworkElement? network;
        internal Action? Expand;
        internal void Network(FrameworkElement items,Action expand){network=items;Expand=expand;}
        internal SettingsIndex(Shell shell,ScrollViewer viewer,StackPanel page)
        {
            this.viewer=viewer;this.page=page;
            var root=new DockPanel();
            top=root.Docked(new StackPanel{Margin=new(30,16,30,0),MaxWidth=890},Dock.Top);
            var heading=top.Put(Columns(0,-1,0));
            heading.Put(Label("设置",24,Ink,true).Gap(right:12)).SetResourceReference(TextBlock.FontFamilyProperty,"HeadingFace");
            var search=heading.Put(FilterBox(query,"查找设置").Gap(12,0,12),1);
            AutomationProperties.SetName(query,"查找设置");
            var clear=search.Put(Tool("close","清空设置搜索",query.Clear,size:13).Gap(right:3));
            clear.Width=26;clear.Height=28;clear.HorizontalAlignment=HorizontalAlignment.Right;clear.Visible(false);
            menu.HorizontalAlignment=HorizontalAlignment.Left;
            heading.Put(ActionButton("书库与下载",()=>shell.LibraryPage(6),"gear",outline:true),2).ToolTip="文件命名、备份与下载设置";
            root.Put(layout);
            layout.Margin=new(0,0,0,9);
            layout.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
            layout.ColumnDefinitions.Add(new(){Width=new(1,GridUnitType.Star)});
            layout.RowDefinitions.Add(new(){Height=GridLength.Auto});
            layout.RowDefinitions.Add(new(){Height=new(1,GridUnitType.Star)});
            layout.Put(menu);
            var stack=layout.Put(new Grid(),1,1);
            stack.Put(divider).VerticalAlignment=VerticalAlignment.Top;
            stack.Put(viewer);found=stack.Put(Scroll(results));found.Visible(false);
            layout.SizeChanged+=(_,_)=>Restyle();
            Restyle();
            shell.settingsSearch=query;
            shell.Body.Content=root;
            viewer.ScrollChanged+=(_,_)=>MarkSection();
            viewer.Loaded+=(_,_)=>MarkSection();
            query.TextChanged+=(_,_)=>{clear.Visible(query.Text.Length>0);Search();};
            query.PreviewKeyDown+=(_,e)=>
            {
                if(e.Key==Key.Escape){query.Clear();e.Handled=true;}
                else if(e.Key==Key.Enter&&matches.Count>0){Jump(matches[0]);e.Handled=true;}
            };
        }
        internal void Restyle()
        {
            int id=Design.StyleId;
            bool aside=layout.ActualWidth>=950 && layout.ActualHeight>=430 &&
                id is Design.Night or Design.Inkline or Design.Aurora;
            top.MaxWidth=aside?1040:890;
            top.Margin=new(30,id==Design.Inkline?9:16,30,aside?13:0);
            menu.Orientation=aside?Orientation.Vertical:Orientation.Horizontal;
            menu.HorizontalAlignment=HorizontalAlignment.Center;
            menu.VerticalAlignment=VerticalAlignment.Top;
            menu.Margin=aside?new(20,17,0,0):new(8,10,8,12);
            menu.MaxWidth=aside?164:890;
            Grid.SetRow(menu,aside?1:0);
            Grid.SetColumn(menu,aside?0:1);
            divider.Height=id==Design.Paper?2:1;
            divider.Background=id==Design.Paper?Paint(Ink):Paint(Line);
            divider.Margin=new(25,0,25,0);
            foreach(var (_,button,_) in tabs)
            {
                button.Margin=aside?new(0,0,0,8):new(0,0,5,1);
                button.Width=aside?129:double.NaN;
                button.Padding=aside?new(10,10,10,10):new(10,5,10,5);
            }
            activeTab=null;
            MarkSection();
        }
        readonly List<FrameworkElement> matches=[];
        internal void Section(string name,FrameworkElement line)
        {
            category=name;
            sections[name]=line;
            var tab=menu.Put(ActionButton(name,()=>{if(name=="联网控制"){query.Clear();Expand?.Invoke();}else Jump(line);}).Gap(right:6));
            tab.Padding=new(10,5,10,5);
            tab.Background=Paint(Pale);
            tab.ToolTip="跳到"+name;
            if (tab.Content is StackPanel row && row.Children[0] is TextBlock text) tabs.Add((line,tab,text));
        }
        void MarkSection()
        {
            if (!viewer.IsVisible || tabs.Count==0) return;
            var target=tabs[0].Tab;
            foreach (var (heading,button,_) in tabs)
                if (heading.TranslatePoint(new Point(),viewer).Y<=36) target=button;
            if (viewer.ScrollableHeight>0 && viewer.VerticalOffset>=viewer.ScrollableHeight-1) target=tabs[^1].Tab;
            if (activeTab==target) return;
            activeTab=target;
            foreach (var (_,button,text) in tabs)
            {
                bool on=button==target;
                button.Background=Paint(on?Tint:Pale);
                text.Foreground=Paint(on?Primary:Ink);
                text.FontWeight=on?FontWeights.SemiBold:FontWeights.Normal;
                AutomationProperties.SetItemStatus(button,on?"当前分区":"");
            }
        }
        internal void Index(string title,string note,FrameworkElement item)=>index.Add((title,category,title+" "+category+" "+note,item));
        internal bool JumpTo(string name)
        {
            if (!sections.TryGetValue(name,out var heading)) return false;
            Jump(heading);
            return true;
        }
        void Jump(FrameworkElement item)
        {
            query.Clear();
            if(network!=null&&network.IsAncestorOf(item))Expand?.Invoke();
            viewer.UpdateLayout();
            var anchor=item;
            if(item is Grid { Parent: StackPanel group } && group.Children.IndexOf(item)==0 &&
                group.Parent is Border boxAtTop && page.Children.IndexOf(boxAtTop) is int position && position>0 &&
                page.Children[position-1] is FrameworkElement heading)
                anchor=heading;
            double offset=anchor.TranslatePoint(new Point(),page).Y;
            viewer.ScrollToVerticalOffset(Math.Max(0,offset+page.Margin.Top-20));
            if(selected!=null)selected.BorderBrush=Paint(Line);
            FrameworkElement? ancestor=item;
            selected=null;
            while(ancestor!=null&&ancestor!=page)
            {
                if(ancestor is Border box&&box.Parent==page){selected=box;break;}
                ancestor=ancestor.Parent as FrameworkElement;
            }
            if(selected!=null)selected.BorderBrush=Paint(Primary);
            if(item.Tag is Button toggle && toggle.IsEnabled && item.IsAncestorOf(toggle)) toggle.Focus();
            else if(item is Button control)control.Focus();
            else if(item is Grid row&&row.Children.OfType<Button>().FirstOrDefault(b=>b.IsEnabled) is {} first)
                first.Focus();
        }
        void Search()
        {
            string text=query.Text.Trim();
            found.Visible(text!="");viewer.Visible(text=="");
            matches.Clear();results.Children.Clear();
            if(text=="")return;
            var words=text.Split(' ',StringSplitOptions.RemoveEmptyEntries);
            var list=index.Where(e=>words.All(w=>e.Terms.Contains(w,StringComparison.OrdinalIgnoreCase)))
                .OrderByDescending(e=>e.Title.Contains(text,StringComparison.OrdinalIgnoreCase)).ToArray();
            results.Put(Label(list.Length==0?"未找到设置，可试试「预览」「收藏」「缓存」":$"找到 {list.Length} 项，选择后定位到原设置",13,Muted).Gap(bottom:10));
            foreach(var entry in list)
            {
                matches.Add(entry.Target);
                var line=Columns(-1,0,0);
                line.Put(Label(entry.Title,14,Ink,true));
                line.Put(Label(entry.Group,12,Muted).Gap(8,0,12),1);
                line.Put(Icon("right",Muted,15),2);
                var button=results.Put(Control(line,()=>Jump(entry.Target),"定位到 "+entry.Title).Gap(bottom:7));
                button.Background=Paint(Pale);button.Padding=new(14,12,14,12);
                button.HorizontalContentAlignment=HorizontalAlignment.Stretch;
            }
            found.ScrollToTop();
        }
    }
}
