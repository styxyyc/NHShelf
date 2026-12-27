using System.Windows.Automation;
using System.Windows.Controls.Primitives;
using static NativeShelf.UI.Elements;

namespace NativeShelf.UI;

public partial class Shell
{
    CoverTools? coverTools;
    internal CoverTools? CurrentCoverTools=>coverTools;

    // This strip belongs to the current page, not to the shell or reader.
    // Both catalogs and the optional settings control use the same size scale.
    internal sealed class CoverTools
    {
        readonly Shell window;
        readonly Action<int> preview;
        readonly Action<bool>? setList;
        readonly List<(Button Button,TextBlock Text,bool List)> modes=[];
        readonly TextBlock caption=Label("封面",12,Muted);
        readonly TextBlock current=Label("",12,Primary,true);
        readonly Button minus,plus,reset;
        readonly Slider scale;
        readonly Border panel;
        readonly bool wideModes;
        WheelGlide? glide;
        bool dragging, syncing;
        int level, saved, wheel;
        internal StackPanel Root {get;}=Row();
        internal int Width=>CoverSizes.Widths[level];
        internal int Level=>level;
        internal bool List {get;private set;}

        internal CoverTools(Shell window,Action<int> preview,Action<bool>? setList=null,bool wideModes=false,bool settings=false)
        {
            this.window=window;
            this.preview=preview;
            this.setList=setList;
            this.wideModes=wideModes;
            List=setList!=null && window.Pref.ListView;
            level=saved=CoverSizes.Level(window.Desk.Books.CardWidth);
            var line=Row();
            panel=Root.Put(Box(line,Pale,Design.Current.Radius,3));
            caption.Width=62;
            line.Put(caption.Gap(7,0,3,0));
            minus=line.Put(Tool("minus","缩小封面",()=>Step(-1),Muted,15));
            minus.ToolTip="缩小封面    Ctrl + −";
            scale=line.Put(new Slider
            {
                Minimum=0,Maximum=CoverSizes.Names.Length-1,Value=level,
                SmallChange=1,LargeChange=1,TickFrequency=1,IsSnapToTickEnabled=true,
                Width=settings?138:82,Height=29,Background=Paint(Line),
                VerticalAlignment=VerticalAlignment.Center
            });
            scale.Resources["ReaderAccent"]=Paint(Primary);
            AutomationProperties.SetName(scale,"封面大小");
            AutomationProperties.SetHelpText(scale,"拖动预览封面尺寸，按左右键微调，Ctrl + 0 还原标准。");
            scale.ValueChanged+=(_,_)=>{if(!syncing)SetLevel((int)Math.Round(scale.Value));};
            // Dragging anywhere on the track has the same behavior as dragging
            // the thumb. Never save intermediate positions to the catalog.
            scale.PreviewMouseLeftButtonDown+=(_,e)=>
            {
                if(!scale.CaptureMouse())return;
                scale.Focus(); BeginDrag(); MoveTo(e.GetPosition(scale).X); e.Handled=true;
            };
            scale.PreviewMouseMove+=(_,e)=>
            {
                if(!dragging || !scale.IsMouseCaptured)return;
                if(e.LeftButton==MouseButtonState.Pressed)MoveTo(e.GetPosition(scale).X);
                else scale.ReleaseMouseCapture();
                e.Handled=true;
            };
            scale.PreviewMouseLeftButtonUp+=(_,e)=>
            {
                if(!dragging)return;
                MoveTo(e.GetPosition(scale).X);scale.ReleaseMouseCapture();e.Handled=true;
            };
            scale.LostMouseCapture+=(_,_)=>EndDrag();
            plus=line.Put(Tool("plus","放大封面",()=>Step(1),Muted,15));
            plus.ToolTip="放大封面    Ctrl + +";
            minus.Width=plus.Width=27;minus.Height=plus.Height=29;
            reset=line.Put(Control(current,()=>SetLevel(CoverSizes.Default),"还原标准封面"));
            reset.Padding=new(0);reset.Width=40;reset.Height=27;reset.Background=Paint(Surface);
            reset.ToolTip="还原标准封面    Ctrl + 0";
            if(setList!=null)
            {
                var parts=Row();
                Root.Put(Box(parts,Pale,Design.Current.Radius,3).Gap(7));
                foreach(bool list in new[]{false,true})
                {
                    string name=list?"列表":"网格";
                    var content=Row();
                    var b=parts.Put(Control(content,()=>View(list),name+"视图"));
                    b.Padding=new(0);b.Height=29;
                    content.Put(Icon(list?"list":"grid",Muted,16));
                    var text=content.Put(Label(name,12,Muted,true).Gap(5));
                    modes.Add((b,text,list));
                }
            }
            if(settings)caption.Visible(false);
            Root.Loaded+=(_,_)=>{window.coverTools=this;Repaint();};
            Root.Unloaded+=(_,_)=>
            {
                EndDrag();
                if(window.coverTools==this)window.coverTools=null;
            };
            Repaint();
        }

        // Reserve actual space for the heading / search input. Small windows
        // retain the minus, reset and plus actions instead of hiding a command.
        internal void Adapt(Grid row,StackPanel actions,double reserve)
        {
            int applied=-1;
            void Fit()
            {
                if(row.ActualWidth<=0 || actions.ActualWidth<=0)return;
                double room=row.ActualWidth-(actions.ActualWidth-Root.ActualWidth)-reserve;
                int mode=room>=357?3:room>=282?2:room>=248?1:0;
                if(mode==applied)return;
                applied=mode;
                caption.Visible(mode>=2);
                scale.Visible(mode>=1);
                scale.Width=mode>=3 ? 82 : 62;
                bool names=mode==3 && wideModes;
                foreach(var (button,text,_) in modes)
                {
                    text.Visible(names);button.Width=names?61:32;
                }
            }
            actions.SizeChanged+=(_,_)=>Fit();
            row.SizeChanged+=(_,_)=>Fit();
            Root.Loaded+=(_,_)=>Fit();
        }

        internal void Connect(Tiles tiles)
        {
            void Update(int n)
            {
                caption.Text=List?"封面":$"封面 · {n} 列";
                caption.ToolTip=List?"列表缩略图大小":$"每行 {n} 本，随窗口宽度自动调整";
            }
            tiles.ColumnsChanged+=Update;
            Update(tiles.Columns);
        }
        internal void Attach(UIElement viewer)
        {
            if(viewer is ScrollViewer scroller)glide=new WheelGlide(scroller);
            viewer.PreviewMouseWheel+=(_,e)=>
            {
                if(!Root.IsVisible || Mouse.LeftButton==MouseButtonState.Pressed)return;
                if(Keyboard.Modifiers==ModifierKeys.None)
                {
                    if(glide?.Scroll(e.Delta)==true)e.Handled=true;
                    return;
                }
                CancelScroll();
                if(Keyboard.Modifiers!=ModifierKeys.Control)return;
                // A wheel gesture belongs to resizing, not automatic pagination.
                e.Handled=true;
                Wheel(e.Delta);
            };
        }
        internal void CancelScroll()=>glide?.Stop();
        internal void Wheel(int delta)
        {
            if(Math.Sign(wheel)!=Math.Sign(delta))wheel=0;
            wheel+=delta;
            int steps=wheel/120;
            wheel%=120;
            if(steps!=0)Step(steps);
        }
        internal bool Shortcut(Key key,ModifierKeys modifiers)
        {
            if(!Root.IsVisible || dragging || modifiers!=ModifierKeys.Control &&
                !(key==Key.OemPlus && modifiers==(ModifierKeys.Control|ModifierKeys.Shift)))return false;
            switch(key)
            {
                case Key.Add:case Key.OemPlus:Step(1);break;
                case Key.Subtract:case Key.OemMinus:Step(-1);break;
                case Key.D0:case Key.NumPad0:SetLevel(CoverSizes.Default);break;
                default:return false;
            }
            return true;
        }
        internal void BeginDrag()=>dragging=true;
        internal void MoveTo(double x)
        {
            double range=Math.Max(1,scale.ActualWidth-14);
            SetLevel((int)Math.Round(Math.Clamp((x-7)/range,0,1)*scale.Maximum));
        }
        internal void EndDrag()
        {
            if(!dragging)return;
            dragging=false;
            Commit();
        }
        void Step(int step)=>SetLevel(Math.Clamp(level+step,0,CoverSizes.Names.Length-1));
        internal void SetLevel(int value)
        {
            if((uint)value>=CoverSizes.Names.Length || value==level)return;
            CancelScroll();
            level=value;
            UpdateLevel();
            window.Hover?.Dismiss();
            preview(Width);
            if(!dragging)Commit();
        }
        void Commit()
        {
            if(saved==level)return;
            if(window.Desk.ChooseCoverSize(level))saved=level;
            else
            {
                level=saved;
                UpdateLevel();preview(Width);
            }
        }
        void View(bool list)
        {
            if(list==List || setList==null)return;
            CancelScroll();
            window.Hover?.Dismiss();
            List=window.Pref.ListView=list;
            window.SavePreferences();
            Repaint();
            setList(list);
        }
        void UpdateLevel()
        {
            syncing=true;scale.Value=level;syncing=false;
            minus.IsEnabled=level>0;plus.IsEnabled=level<CoverSizes.Names.Length-1;
            minus.Opacity=minus.IsEnabled?1:.38;plus.Opacity=plus.IsEnabled?1:.38;
            current.Text=CoverSizes.Names[level];
            AutomationProperties.SetItemStatus(scale,current.Text);
            scale.ToolTip="封面大小 · "+current.Text+"    Ctrl + 滚轮";
        }
        internal void Repaint()
        {
            UpdateLevel();
            scale.Resources["ReaderAccent"]=Paint(Primary);
            scale.Background=Paint(Line);panel.Background=Paint(Pale);
            reset.Background=Paint(Surface);current.Foreground=Paint(Primary);
            minus.Content=Icon("minus",Ink,16);plus.Content=Icon("plus",Ink,16);
            foreach(var (b,text,list) in modes)
            {
                string color=list==List?Ink:Muted;
                b.Background=list==List?Paint(Surface):Brushes.Transparent;
                text.Foreground=Paint(color);
                var stack=(StackPanel)b.Content;
                stack.Children.RemoveAt(0);stack.Children.Insert(0,Icon(list?"list":"grid",color,16));
                AutomationProperties.SetItemStatus(b,list==List?"当前视图":"可切换");
            }
        }
    }

    // Only full wheel notches are eased. Use the real scroll offset for
    // virtualization and hit testing. No timer remains registered when idle.
    sealed class WheelGlide
    {
        readonly ScrollViewer view;
        readonly TranslateTransform position=new();
        double goal,last;
        int revision;
        bool moving;
        internal WheelGlide(ScrollViewer view)
        {
            this.view=view;
            position.Changed+=(_,_)=>{if(moving)Move(position.Y);};
            view.PreviewMouseDown+=(_,_)=>Stop();
            view.PreviewKeyDown+=(_,_)=>Stop();
            view.Unloaded+=(_,_)=>Stop();
            view.ScrollChanged+=(_,e)=>
            {
                if(!moving || e.OriginalSource!=view)return;
                if(e.ExtentHeightChange!=0 || e.ViewportHeightChange!=0 ||
                    (e.VerticalChange!=0 && Math.Abs(e.VerticalOffset-last)>1))Stop();
            };
        }
        void Move(double y)
        {
            y=Math.Round(y);
            if(y==last)return;
            view.ScrollToVerticalOffset(last=y);
        }
        internal void Stop()
        {
            if(!moving)return;
            moving=false;
            revision++;
            position.BeginAnimation(TranslateTransform.YProperty,null);
        }
        internal bool Scroll(int delta)
        {
            int lines=SystemParameters.WheelScrollLines;
            if(Design.Strength<2 || lines<=0 || delta==0 || delta%120!=0 || view.ScrollableHeight<=0)
            {
                Stop();
                return false;
            }
            double start=view.VerticalOffset;
            double distance=-(delta/120.0)*Math.Min(lines*16.0,view.ViewportHeight);
            // A reversal starts at the displayed position, without finishing
            // a previous movement in the opposite direction.
            bool same=moving && (goal-start)*distance>0;
            double next=Math.Clamp((same?goal:start)+distance,0,view.ScrollableHeight);
            Stop();
            if(Math.Abs(next-start)<.5)return false; // let edge paging handle the wheel
            goal=next;
            last=start;
            position.Y=start;
            int ticket=++revision;
            var tween=Motion.Tween(start,next,Design.Strength==3?125:100);
            tween.FillBehavior=System.Windows.Media.Animation.FillBehavior.HoldEnd;
            tween.Completed+=(_,_)=>
            {
                if(revision!=ticket)return;
                Move(goal);
                Stop();
            };
            moving=true;
            position.BeginAnimation(TranslateTransform.YProperty,tween);
            return true;
        }
    }
}
