namespace NativeShelf.Bookshelf;

internal sealed record SeriesCorrection(int Origin,bool Edition);

// Explicit preferences are keyed by gallery IDs, never fuzzy names. Apply a
// correction only when the same pair is present in the current verified family.
internal sealed class SeriesChoices
{
    public HashSet<int> Preferred {get;set;}=[];
    public Dictionary<int,SeriesCorrection> Corrections {get;set;}=[];
    internal SeriesChoices Capture()=>new(){Preferred=[..Preferred],Corrections=new(Corrections)};
    internal void Normalize()
    {
        Preferred??=[];Corrections??=[];
        Preferred.RemoveWhere(i=>i<1);
        foreach(var (id,c) in Corrections.ToArray())
            if(id<=0||c is not {Origin:>0}||id==c.Origin)Corrections.Remove(id);
    }
    internal void Prefer(IEnumerable<int> editions,int selected)
    {
        Preferred.ExceptWith(editions);
        if(selected>0)Preferred.Add(selected);
    }
}
