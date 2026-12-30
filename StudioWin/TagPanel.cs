using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;
using System;

namespace Shelf;

public sealed class TagPanel : Panel
{
    protected override Size MeasureOverride(Size available)
    {
        foreach(var tag in Children)tag.Measure(available);
        return Wrap(available.Width,false);
    }
    protected override Size ArrangeOverride(Size finalSize)
    {
        Wrap(finalSize.Width,true);
        return finalSize;
    }
    Size Wrap(double width,bool arrange)
    {
        double x=0,y=0,height=0,used=0;
        foreach(var tag in Children){
            var size=tag.DesiredSize;
            if(x>0 && x+size.Width>width){
                y+=height+6;
                x=height=0;
            }
            if(arrange)tag.Arrange(new Rect(x,y,size.Width,size.Height));
            height=Math.Max(height,size.Height);
            used=Math.Max(used,x+size.Width);
            x+=size.Width+6;
        }
        return new Size(used,y+height);
    }
}
