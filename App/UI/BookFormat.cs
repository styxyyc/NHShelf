namespace NativeShelf.UI;

// Store the long-standing CardWidth values. This makes existing small, standard
// and large choices usable on both sides of a 5.6.0 round trip.
internal static class CoverSizes
{
    internal const int Default=2;
    internal static readonly int[] Widths=[125,150,180,230,265];
    internal static readonly string[] Names=["迷你","较小","标准","较大","特大"];
    internal static int Level(int width) => width switch
    {
        <100 or >400=>Default, <138=>0, <165=>1, <205=>2, <248=>3, _=>4
    };
}

// Each theme owns its proportions. Size changes are relative to that theme
// and the available width, so compact screens retain usable hit targets.
internal readonly record struct BookFormat(int Style,bool List,int Level,double Normal,double Gap)
{
    internal static BookFormat For(bool list, int width, double preferred=160, double gap=18) =>
        new(Design.StyleId,list,CoverSizes.Level(width),preferred,gap);
    double StandardWidth => Style switch
    {
        Design.Paper => Math.Clamp(2*Normal+26,312,420),
        Design.Night => Normal+14,
        Design.Sea => Normal+2,
        Design.Aurora => Math.Max(157,Normal+4),
        Design.Inkline => Math.Clamp(Normal-32,125,198),
        _ => Normal
    };
    double BaseGap => List ? Style switch
    {
        Design.Inkline => 0, Design.Paper => 5, Design.Sea => 10, Design.Night => 8, _ => Gap
    } : Style switch
    {
        Design.Paper => 22, Design.Night => 15, Design.Sea => 15, Design.Aurora => 14,
        Design.Inkline => 0, _ => Gap
    };
    internal double Space => BaseGap==0 ? 0 : Math.Max(3, BaseGap+(Level-2)*(List ? 2 : 3));
    internal int Slots(double available)
    {
        if(List)return 1;
        int standard=Math.Clamp((int)((available+BaseGap)/(StandardWidth+BaseGap)),1,10);
        int desired=Level switch
        {
            0=>standard+Math.Max(2,(int)Math.Round(standard*.42)),
            1=>standard+Math.Max(1,(int)Math.Round(standard*.18)),
            3=>standard-Math.Max(1,(int)Math.Round(standard*.20)),
            4=>standard-Math.Max(2,(int)Math.Round(standard*.39)),
            _=>standard
        };
        double min=Style switch { Design.Paper=>235,Design.Inkline=>96,Design.Sea=>113,Design.Aurora=>106,_=>104 };
        double max=Style==Design.Paper?840:460;
        int most=Math.Max(1,(int)((available+Space)/(min+Space)));
        int least=Math.Min(standard,Math.Max(1,(int)Math.Ceiling(available/max)));
        if(Style!=Design.Paper && standard==2 && Level>=3)return 1;
        int n=Math.Clamp(desired,Math.Min(least,most),most);
        if(Level==1 && Style!=Design.Paper && n==(this with {Level=0}).Slots(available))
            return standard;
        return n;
    }
    static double Full(double room,int columns,double gap)=>Math.Floor((room+gap)/columns-gap);
    internal double ColumnWidth(double available,int count)
    {
        var full=Full(available,count,Space);
        if(!List && count==1 && Style!=Design.Paper && Level==4)return Math.Min(full,460);
        if(List||Style==Design.Paper||Level is not (1 or 3))return full;
        // Near a column breakpoint two presets can share the same count.
        // Center an intermediate size rather than enlarging only the gutter.
        var edge=this with {Level=Level==1?0:4};
        var regular=this with {Level=2};
        int outside=edge.Slots(available),middle=regular.Slots(available);
        if(count!=(Level==1?middle:outside))return full;
        double mean=(Full(available,outside,edge.Space)+Full(available,middle,regular.Space))*.5;
        return Math.Min(full,Math.Floor(mean));
    }
    internal double Height(double w)
    {
        if(List)
        {
            double regular=Style switch {Design.Inkline=>107,Design.Paper=>132,Design.Sea=>126,_=>122};
            return Level switch {0=>90,1=>Math.Max(98,regular-15),3=>regular+33,4=>regular+77,_=>regular};
        }
        if(Style==Design.Paper)
            return Level switch
            {
                0=>127,1=>146,3=>229,4=>280,_=>Math.Clamp(Math.Round(w*.44),166,193)
            };
        return Style switch
        {
            Design.Night=>Math.Round(w*1.49),
            Design.Sea=>Math.Round((w-18)*1.31)+78,
            Design.Aurora=>Math.Round(w*1.25)+63,
            Design.Inkline=>Math.Round((w-19)*1.27)+76,
            _=>Math.Round(w*1.365)+77
        };
    }
}

// Visible controls keep their image, selection, focus and preview subscriptions
// during a reflow. Only a different type of card needs a new visual tree.
internal sealed class BookCell(bool list) : Grid
{
    internal bool List {get;}=list;
    internal Action<double,double>? Fit;
}
