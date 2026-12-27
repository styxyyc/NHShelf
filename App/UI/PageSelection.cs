using System.Windows.Documents;

namespace NativeShelf.UI;

// Selection is painted above the existing TextBlock. No hidden editor per
// card, no mutation of the displayed string, no extra layouts while dragging.
internal sealed class PageSelection
{
    readonly Action<string> copy;
    TextBlock? block;
    TextPointer? anchor, caret;
    string original="";
    Point start;
    bool tracking, dragging;
    AdornerLayer? layer;
    Highlight? highlight;
    internal static bool Selectable(DependencyObject? element)=>element is TextBlock {Cursor:var cursor} && cursor==Cursors.IBeam;
    internal bool Active=>block!=null && original==block.Text && anchor!=null && caret!=null && anchor.CompareTo(caret)!=0;
    internal string Selected=>Active ? new TextRange(anchor!,caret!).Text : "";
    internal PageSelection(Shell host,Action<string> send)
    {
        copy=send;
        host.PreviewMouseDown+=Down;
        host.PreviewMouseMove+=Move;
        host.PreviewMouseUp+=Up;
        host.Deactivated+=(_,_)=>StopDrag();
        host.Closed+=(_,_)=>Clear();
        host.CommandBindings.Add(new CommandBinding(ApplicationCommands.Copy,
            (_,e)=>{ if(Active){copy(Selected);e.Handled=true;} },
            (_,e)=>{ if(Active && !InEditor(e.OriginalSource)){e.CanExecute=true;e.Handled=true;} }));
    }
    static bool InEditor(object? source)=>source is TextBoxBase or PasswordBox or ComboBox;
    internal static TextBlock? Target(object? source)
    {
        if(source is TextElement inline)source=inline.Parent;
        return Selectable(source as DependencyObject)?(TextBlock?)source:null;
    }
    internal void Clear()
    {
        StopDrag();
        if(block!=null)block.Unloaded-=Unloaded;
        if(highlight!=null)layer?.Remove(highlight);
        layer=null;highlight=null;block=null;anchor=caret=null;original="";
    }
    void Unloaded(object sender,RoutedEventArgs e)=>Clear();
    void StopDrag()
    {
        tracking=dragging=false;
        if(block?.IsMouseCaptured==true)block.ReleaseMouseCapture();
    }
    internal void Begin(TextBlock target,Point position)
    {
        Clear();
        if(target.Text.Length==0 || !target.IsMeasureValid || !target.IsArrangeValid)return;
        var pointer=target.GetPositionFromPoint(position,true);
        if(pointer==null)return;
        block=target;original=target.Text;anchor=caret=pointer;start=position;
        block.Unloaded+=Unloaded;
        tracking=true;
    }
    void Down(object sender,MouseButtonEventArgs e)
    {
        var target=Target(e.OriginalSource);
        if(e.ChangedButton==MouseButton.Right && target==block && Active)return;
        Clear();
        if(e.ChangedButton!=MouseButton.Left || target==null || Keyboard.Modifiers!=ModifierKeys.None)return;
        Begin(target,e.GetPosition(target));
        // A normal click still belongs to its containing button. Capture is
        // transferred only when a drag really starts.
        if(block==null || Clickable(block))return;
        block.Focus();
        if(e.ClickCount>=2){SelectAll(block);e.Handled=true;return;}
        block.CaptureMouse();
    }
    static bool Clickable(DependencyObject target)
    {
        for(DependencyObject? node=target;node is Visual;node=VisualTreeHelper.GetParent(node))
            if(node is ButtonBase)return true;
        return false;
    }
    void Move(object sender,MouseEventArgs e)
    {
        if(!tracking||block==null)return;
        if(e.LeftButton!=MouseButtonState.Pressed){StopDrag();return;}
        if(Extend(e.GetPosition(block)))e.Handled=true;
    }
    internal bool Extend(Point point)
    {
        if(!tracking || block==null)return false;
        if(block.Text!=original){Clear();return false;}
        if(!dragging)
        {
            if(Math.Abs(point.X-start.X)<SystemParameters.MinimumHorizontalDragDistance &&
               Math.Abs(point.Y-start.Y)<SystemParameters.MinimumVerticalDragDistance)return false;
            dragging=true;
            if(Mouse.LeftButton==MouseButtonState.Pressed)block.CaptureMouse();
            block.Focus();
        }
        if(!block.IsMeasureValid||!block.IsArrangeValid)return true;
        var end=block.GetPositionFromPoint(point,true);
        if(end!=null && !end.Equals(caret)){caret=end;Draw();}
        return true;
    }
    internal bool Finish()
    {
        bool handled=dragging;
        StopDrag();
        if(!handled && !Active)Clear();
        return handled;
    }
    void Up(object sender,MouseButtonEventArgs e)
    {
        if(e.ChangedButton==MouseButton.Left && tracking)
        {
            if(block!=null)Extend(e.GetPosition(block));
            if(Finish())e.Handled=true;
            return;
        }
        if(e.ChangedButton!=MouseButton.Right || Target(e.OriginalSource) is not {} target)return;
        // The full card menu also offers both titles. Keep it available
        // whenever no text has been selected on a card.
        if(!Active && InCard(target))return;
        ShowMenu(target,false);e.Handled=true;
    }
    static bool InCard(DependencyObject target)
    {
        for(DependencyObject? node=target;node is Visual;node=VisualTreeHelper.GetParent(node))
            if(node is Button b && b.GetValue(CardSurfaceProperty) is true)return true;
        return false;
    }
    static readonly DependencyProperty CardSurfaceProperty=DependencyProperty.RegisterAttached(
        "CardSurface",typeof(bool),typeof(PageSelection),new PropertyMetadata(false));
    internal static void CardSurface(Button button)=>button.SetValue(CardSurfaceProperty,true);
    void ShowMenu(TextBlock target,bool keyboard)
    {
        var menu=new ContextMenu {PlacementTarget=target,Placement=keyboard?PlacementMode.Bottom:PlacementMode.MousePoint,Padding=new Thickness(4)};
        Elements.StyleMenu(menu,target);
        void Add(string name,Action action)
        {
            var item=new MenuItem{Header=name,Padding=new Thickness(10,6,10,6)};
            item.Click+=(_,_)=>action();menu.Items.Add(item);
        }
        if(Active && block==target)
        {
            string chosen=Selected;
            Add("复制选中文字    Ctrl+C",()=>copy(chosen));
        }
        Add("复制完整文本",()=>copy(target.Text));
        Add("全选此段    Ctrl+A",()=>SelectAll(target));
        menu.IsOpen=true;
    }
    internal void SelectAll(TextBlock target)
    {
        Clear();
        if(target.Text=="")return;
        block=target;original=target.Text;
        block.Unloaded+=Unloaded;
        anchor=target.ContentStart;caret=target.ContentEnd;
        target.Focus();Draw();
    }
    void Draw()
    {
        if(block==null)return;
        if(highlight==null)
        {
            layer=AdornerLayer.GetAdornerLayer(block);
            if(layer==null)return;
            highlight=new Highlight(block,this){IsHitTestVisible=false,IsClipEnabled=true};
            layer.Add(highlight);
        }
        highlight.InvalidateVisual();
    }
    internal bool KeyDown(Key key,ModifierKeys modifiers,IInputElement? focused)
    {
        if(InEditor(focused))return false;
        if(key==Key.Escape && Active){Clear();return true;}
        if(modifiers==ModifierKeys.Control && key is Key.C or Key.Insert && Active)
        {copy(Selected);return true;}
        var target=Target(focused)??(Active?block:null);
        if(target==null)return false;
        if(modifiers==ModifierKeys.Control && key==Key.A){SelectAll(target);return true;}
        if(key==Key.Apps || key==Key.F10 && modifiers==ModifierKeys.Shift){ShowMenu(target,true);return true;}
        return false;
    }
    sealed class Highlight(TextBlock target,PageSelection selection):Adorner(target)
    {
        static readonly Brush fill=new SolidColorBrush(Color.FromArgb(105,77,143,247));
        protected override void OnRender(DrawingContext dc)
        {
            if(!selection.Active || !target.IsMeasureValid || !target.IsArrangeValid)return;
            var a=selection.anchor!;var b=selection.caret!;
            if(a.CompareTo(b)>0)(a,b)=(b,a);
            dc.PushClip(new RectangleGeometry(new Rect(target.RenderSize)));
            // Highlight visual lines, including soft wraps, without reflowing
            // labels or copying the ellipsis displayed by the layout engine.
            for(var p=a;p.CompareTo(b)<0;)
            {
                var one=p.GetCharacterRect(LogicalDirection.Forward);
                if(one.IsEmpty||one.Top>=target.ActualHeight)break;
                var next=p.GetLineStartPosition(1,out int moved);
                var end=moved==1 && next!=null && next.CompareTo(p)>0 && next.CompareTo(b)<0 ? next:b;
                var two=end.GetCharacterRect(LogicalDirection.Backward);
                if(!two.IsEmpty)
                {
                    double left=Math.Min(one.Left,two.Left),right=Math.Max(one.Right,two.Right);
                    if(two.Top>one.Bottom-1)right=target.ActualWidth;
                    dc.DrawRoundedRectangle(fill,null,new Rect(left,one.Top,Math.Max(1,right-left),one.Height),2,2);
                }
                p=end;
            }
            dc.Pop();
        }
    }
}
