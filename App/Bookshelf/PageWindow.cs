#nullable disable
namespace NativeShelf.Bookshelf;

// All indices are zero-based and end-exclusive. The same window calculation
// serves fixed desktop rows and the responsive English Pages tab.
readonly record struct PageWindow(int First,int End,int StartBuffer,int EndBuffer){
 public static PageWindow For(ScrollViewer scroll,FrameworkElement parent,Canvas strip,int count,int columns,double height){
  double top=scroll.VerticalOffset-strip.TranslatePoint(new Point(),parent).Y;
  int first=Math.Clamp((int)Math.Floor(top/height)*columns,0,count);
  int end=Math.Clamp((int)Math.Ceiling((top+scroll.ViewportHeight)/height)*columns,first,count);
  return new(first,end,Math.Max(0,first-columns),Math.Min(count,end+columns));
 }
}
