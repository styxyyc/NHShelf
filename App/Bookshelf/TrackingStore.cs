namespace NativeShelf.Bookshelf;

partial class Library
{
    // A large collection should not rewrite thousands of unchanged reports on
    // every artist update. Keep only preferences in row 4 and update individual
    // records transactionally. Full JSON backups still contain all records.
    readonly Dictionary<(int kind,int id),object> storedTracking=[];
    bool trackedRecordsLoaded;
    string? storedPreferences;
    List<((int kind,int id) Key,object? Value)>? pendingTracking;
    string? pendingPreferences;
    string? priorChoices,pendingChoices;
    internal bool WithoutChoices=>priorChoices==null;
    internal void LoadTracking(Catalog c)
    {
        var json=c.Exec("SELECT value FROM settings WHERE id=4").FirstOrDefault();
        WithoutTracking=json==null;
        Tracking=json==null?new():JsonSerializer.Deserialize<TrackingState>(json)??new();
        Tracking.Artists??=[];Tracking.Reports??=[];
        storedPreferences=json;
        trackedRecordsLoaded=json!=null&&c.Exec("SELECT name FROM sqlite_master WHERE type='table' AND name='tracking_entries'").Count!=0;
        if(trackedRecordsLoaded)
        {
            foreach(var row in c.Exec("SELECT value FROM tracking_entries WHERE kind=1"))
            {
                var value=JsonSerializer.Deserialize<ArtistWatch>(row);
                if(value?.Artist==null)continue;
                Tracking.Artists[value.Artist.Id]=value;
                storedTracking[(1,value.Artist.Id)]=value;
            }
            foreach(var row in c.Exec("SELECT value FROM tracking_entries WHERE kind=2"))
            {
                var value=JsonSerializer.Deserialize<SeriesReport>(row);
                if(value?.Source?.Info==null)continue;
                Tracking.Reports[value.Source.Id]=value;
                storedTracking[(2,value.Source.Id)]=value;
            }
        }
        // 5.1 rewrites row 4. Keep explicit user corrections separate so a
        // round trip through an older version will not erase them.
        priorChoices=c.Exec("SELECT value FROM settings WHERE id=52").FirstOrDefault();
        if(priorChoices!=null)
        {
            try{Tracking.Choices=JsonSerializer.Deserialize<SeriesChoices>(priorChoices)??new();}
            catch(JsonException){Tracking.Choices=new();}
        }
        Tracking.Normalize();
    }
    void WriteTracking(Catalog c)
    {
        if(!trackedRecordsLoaded)
        {
            c.Exec("CREATE TABLE IF NOT EXISTS tracking_entries(kind INTEGER NOT NULL,id INTEGER NOT NULL,value TEXT NOT NULL,PRIMARY KEY(kind,id))");
            // Fresh libraries and explicit snapshot restores replace the table.
            c.Exec("DELETE FROM tracking_entries");
        }
        var prefs=new TrackingState
        {
            Automatic=Tracking.Automatic,Hover=Tracking.Hover,Hidden=Tracking.Hidden,Muted=Tracking.Muted,
            PausedAuthors=Tracking.PausedAuthors,PausedSeries=Tracking.PausedSeries,ResumeArtists=Tracking.ResumeArtists,ResumeSeries=Tracking.ResumeSeries
        };
        pendingPreferences=JsonSerializer.Serialize(prefs);
        if(pendingPreferences!=storedPreferences)
            c.Exec("INSERT OR REPLACE INTO settings VALUES(4,?)",pendingPreferences);
        pendingChoices=JsonSerializer.Serialize(Tracking.Choices);
        if(priorChoices!=pendingChoices)c.Exec("INSERT OR REPLACE INTO settings VALUES(52,?)",pendingChoices);
        pendingTracking=[];
        foreach(var key in storedTracking.Keys)
        {
            if(key.kind==1?Tracking.Artists.ContainsKey(key.id):Tracking.Reports.ContainsKey(key.id))continue;
            c.Exec("DELETE FROM tracking_entries WHERE kind=? AND id=?",key.kind.ToString(),key.id.ToString());
            pendingTracking.Add((key,null));
        }
        void Write<T>(int kind,Dictionary<int,T> values) where T:class
        {
            foreach(var (id,value) in values)
            {
                if(ReferenceEquals(storedTracking.GetValueOrDefault((kind,id)),value))continue;
                c.Exec("INSERT OR REPLACE INTO tracking_entries VALUES(?,?,?)",kind.ToString(),id.ToString(),JsonSerializer.Serialize(value));
                pendingTracking.Add(((kind,id),value));
            }
        }
        Write(1,Tracking.Artists);Write(2,Tracking.Reports);
    }
    void TrackingCommitted()
    {
        // Only advance the in-memory checkpoint after SQLite has committed.
        foreach(var entry in pendingTracking!)
            if(entry.Value==null)storedTracking.Remove(entry.Key);
            else storedTracking[entry.Key]=entry.Value;
        pendingTracking=null;
        storedPreferences=pendingPreferences;
        priorChoices=pendingChoices;pendingChoices=null;
        trackedRecordsLoaded=true;WithoutTracking=false;
    }
    internal void SaveTracking(string home)
    {
        using var c=new Catalog(home);
        c.Exec("BEGIN IMMEDIATE");
        WriteTracking(c);
        c.Exec("COMMIT");
        TrackingCommitted();
    }
}
