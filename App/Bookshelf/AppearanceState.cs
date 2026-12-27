using System.Text.Json.Nodes;
using NativeShelf.UI;

namespace NativeShelf.Bookshelf;

partial class Library
{
    // Older versions replace the general settings JSON and ignore unknown
    // fields. Row 550 survives that round trip. Keep the three public values
    // in library snapshots as well, so backup and restore are self-contained.
    sealed record AppearanceState(int Appearance,int Motion,bool CompactHome);
    int appearance,motion;
    public int Appearance { get=>appearance; set=>appearance=Design.Valid(value); }
    // Serialized exclusively for round trips to 5.5.0. Neither field controls 5.6 layouts.
    public int Motion { get=>motion; set=>motion=Design.ValidMotion(value); }
    public bool CompactHome { get; set; }

    void LoadAppearance(Catalog catalog)
    {
        var json=catalog.Exec("SELECT value FROM settings WHERE id=550").FirstOrDefault();
        if (json==null) return;
        try
        {
            if (JsonSerializer.Deserialize<AppearanceState>(json) is {} value)
                (Appearance,Motion,CompactHome)=(value.Appearance,value.Motion,value.CompactHome);
        }
        catch(JsonException) { /* A display preference must not prevent opening the library. */ }
    }

    void WriteAppearance(Catalog catalog) =>
        catalog.Exec("INSERT OR REPLACE INTO settings VALUES(550,?)",
            JsonSerializer.Serialize(new AppearanceState(Appearance,Motion,CompactHome)));

    void PatchSetting(Catalog catalog,string key,int value)
    {
        string json=catalog.Exec("SELECT value FROM settings WHERE id=1").Single();
        var settings=JsonNode.Parse(json)?.AsObject() ?? throw new InvalidDataException();
        settings[key]=value;
        catalog.Exec("UPDATE settings SET value=? WHERE id=1",settings.ToJsonString());
    }

    internal void SaveCoverWidth(string folder,int width)
    {
        using var catalog=new Catalog(folder);
        catalog.Exec("BEGIN IMMEDIATE");
        PatchSetting(catalog,nameof(CardWidth),width);
        catalog.Exec("COMMIT");
        CardWidth=width;
    }

    internal void SaveAppearance(string folder,bool brightnessChanged)
    {
        using var catalog=new Catalog(folder);
        catalog.Exec("BEGIN IMMEDIATE");
        // Brightness predates themes. Only update its existing property. Do not
        // flush unrelated form drafts, dirty books, tracking or transfer state.
        if(brightnessChanged) PatchSetting(catalog,nameof(Theme),Theme);
        WriteAppearance(catalog);
        catalog.Exec("COMMIT");
    }
}

internal partial class Shelf
{
    internal bool ChooseCoverSize(int level)
    {
        if(shutting || (uint)level>=CoverSizes.Widths.Length)return false;
        int width=CoverSizes.Widths[level];
        if(db.CardWidth==width)return true;
        try { db.SaveCoverWidth(home,width);return true; }
        catch(Exception ex)
        {
            host?.Notice("未能保存封面大小，已恢复原尺寸。"+UserError.Explain(ex));
            return false;
        }
    }
}
