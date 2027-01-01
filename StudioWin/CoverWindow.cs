using System.Diagnostics;

namespace Shelf;

// Owns only the prefetch decision. The image queue owns work and cancellation.
internal sealed class CoverWindow
{
    List<Book> source;
    int first,last;
    int[] ahead=[];
    long lastMove;
    bool fast;
    double lastFrame,budget=1000d/60;
    internal bool Limited {get;private set;}
    internal bool Reverse {get;private set;}
    internal bool LeadingEdge=>!Reverse && first>0;
    internal bool Outside(List<Book> items,int index)=>source==items && last>=0 && (index<first || index>last);
    internal bool Matches(List<Book> items)=>source==items;

    internal void Reset(){
        source=null;
        ahead=[];
        lastMove=0;
        lastFrame=0;
        Limited=Reverse=fast=false;
    }

    // Only a recovered budget can open another slot. No layout scan is needed.
    internal bool Track(bool moving){
        double now=Stopwatch.GetTimestamp()*1000d/Stopwatch.Frequency;
        double interval=now-lastFrame;
        bool wasLimited=Limited;
        Limited=false;
        if(moving && lastFrame>0 && interval<120){
            Limited=interval>budget*1.55;
            budget+=(Math.Clamp(interval,4,34)-budget)*(interval<budget?.4:.08);
        }
        lastFrame=moving?now:0;
        return wasLimited && !Limited;
    }

    internal bool Update(List<Book> items,(int first,int last) range,bool reverse,int columns,out bool more){
        more=false;
        if(source==items && range==(first,last) && Reverse==reverse)return false;
        if(source!=items || first!=range.first){
            long now=Environment.TickCount64;
            fast=source==items && last>=0 && range.last>=0 && now-lastMove<125 &&
                Math.Abs(first-range.first)>=Math.Max(1,columns);
            lastMove=now;
        }
        source=items;
        (first,last)=range;
        Reverse=reverse;
        ahead=[];
        if(last>=0 && last<items.Count)
            (ahead,more)=Core.WindowPlan(first,last,items.Count,reverse);
        return true;
    }

    // Rust decides when to append. Stream views also keep the trailing row
    // eligible so a quick reversal can reuse in-flight decodes.
    readonly int[] neighbors=new int[32+10];
    internal ReadOnlySpan<int> Neighbors(bool stream,int columns,int policy){
        if(last<0 || last>=source.Count)return [];
        if(!stream)return ahead.AsSpan(0,Math.Min(6,ahead.Length));
        int row=Math.Max(1,columns);
        bool quick=fast && Environment.TickCount64-lastMove<125;
        int depth=Math.Clamp(Math.Max(ahead.Length,row*(quick?4:2)),1,quick?32:24);
        depth=Math.Min(32,((depth+row-1)/row)*row);
        if(policy==1)depth=Math.Min(row,depth);
        if(policy==2)depth=Math.Min(32,depth+row);
        int step=Reverse?-1:1,edge=Reverse?first:last,tail=Reverse?last:first;
        int count=0;
        for(int n=1;n<=depth && (uint)(edge+step*n)<(uint)source.Count;n++)neighbors[count++]=edge+step*n;
        for(int n=1;n<=Math.Min(row,10) && (uint)(tail-step*n)<(uint)source.Count;n++)neighbors[count++]=tail-step*n;
        return neighbors.AsSpan(0,count);
    }
}
