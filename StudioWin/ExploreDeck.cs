namespace Shelf;

internal enum ExploreMode { Daily, Favorites, Similar }

internal sealed class ExploreDeck(ExploreMode mode,int page,int last)
{
    public ExploreMode Mode {get;}=mode;
    public int Page {get;private set;}=page;
    public bool More=>Page<last;
    public int Position {get;private set;}
    public int? CurrentId {get;private set;}
    public bool Finished {get;private set;}

    public void Appended(int total)
    {
        Page++;
        last=total;
    }

    public void Locate(List<Book> rows)
    {
        int index=rows.FindIndex(b=>b.Id==CurrentId);
        Position=index>=0?index:0;
        if(rows.Count>0){
            CurrentId=rows[Position].Id;
            if(index<0)Finished=false;
        }
    }

    public void Step(List<Book> rows,int delta)
    {
        if(rows.Count==0)return;
        var next=Finished?rows.Count+delta:Position+delta;
        if(next<0)return;
        Finished=next>=rows.Count;
        if(!Finished){
            Position=next;
            CurrentId=rows[next].Id;
        }
    }
}
