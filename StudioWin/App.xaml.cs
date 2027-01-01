using System;
using System.IO;
using System.ComponentModel;
using System.Text.Json;
using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace Shelf;

public partial class App : Application
{
    Main window;
    internal static readonly bool StartupCheck=Environment.GetCommandLineArgs() is [_, "--startup-check"];
    public App()
    {
        InitializeComponent();
    }
    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        window = new Main();
        bool hidden=StartupCheck;
#if SHELF_CHECKS
        hidden|=Main.ProbeMode;
#endif
        if(hidden){
            window.AppWindow.IsShownInSwitchers=false;
            window.AppWindow.Move(new(-24000,-24000));
            window.AppWindow.Show(false);
            return;
        }
        window.Activate();
    }
}

public class Book : INotifyPropertyChanged
{
    internal NativeShelf.Core.Book Data;
    internal int[] TagIds=[];
    internal NativeShelf.Core.Tag[] Labels=[];
    public int Id {get;set;}
    public string Title {get;set;}
    public string Author {get;set;}
    public string Language {get;set;}
    public int Pages {get;set;}
    public int Likes {get;set;}
    public string[] Tags {get;set;}
    internal bool WebConfirmed;
    public bool Favorite {get;set;}
    [System.Text.Json.Serialization.JsonPropertyName("cover")]
    public string FileName {get;set;}
    public static readonly string[] Codes=["","zh","ja","en","ko","multi","und"];
    public static readonly string[] Names=["全部语言","中文","日文","英文","韩文","多语言","未知"];
    public string Lang=>Names[Array.IndexOf(Codes,Language)];
    public string Mark=>Language=="multi"?" 多语 ":Language=="und"?" ? ":"";
    static readonly Uri Chinese=Icon("cn"),Japanese=Icon("jp"),English=Icon("gb"),Korean=Icon("kr");
    public Uri Flag=>Language switch {
        "zh"=>Chinese,"ja"=>Japanese,"en"=>English,"ko"=>Korean,_=>null};
    static Uri Icon(string code)=>new(Path.Combine(AppContext.BaseDirectory,"Flags","flag_"+code+".png"));
    public int Rank;
    public int ChartNumber {get;set;}
    public Visibility ChartVisibility=>ChartNumber>0?Visibility.Visible:Visibility.Collapsed;
    public string RankText=>$"{Rank:00}";
    public string Popularity=>$"{Likes:N0}    ·    {PagesText}";
    public SolidColorBrush Tint=>new(Rank switch {
        1=>Windows.UI.Color.FromArgb(43,64,160,190),
        2=>Windows.UI.Color.FromArgb(42,140,115,208),
        _=>Windows.UI.Color.FromArgb(38,237,112,79)});
    public int LastPage,Furthest;
    internal string LocalPath,LocalKey;
    internal Shelf.Library.LibraryEntry[] Versions=[];
    public string VersionLabel=>$"{Versions.Length} 个版本";
    public bool HasVersions=>Versions.Length>1;
    internal DateTimeOffset Visited;
    // Same identity as 5.8 ShelfFiles.SiteEdition, plus the site ID.
    internal string Edition {
        get {
            if(LocalKey!=null)return LocalKey;
            return WebEdition(Id,Data?.Cover.Path??FileName,Pages);
        }
    }
    internal static string WebEdition(int id,string cover,int pages)=>
        $"web-{id}-{Backup.Envelope.SiteEdition(cover,pages)??$"pages-{pages}"}";
    public bool Finished=>Pages>0 && LastPage==Pages;
    internal int? ReadingStart=>Finished?1:LastPage>0?LastPage:null;
    public string Caption=>LastPage==0?Author:
        $"{(Finished?"已读完":"继续阅读")} · 第 {LastPage} 页 · 最远 {Furthest} 页";
    public Visibility WebActions=>LocalPath==null?Visibility.Visible:Visibility.Collapsed;
    public double Progress=>Pages>0?LastPage*100d/Pages:0;
    public Visibility Reading=>LastPage>0?Visibility.Visible:Visibility.Collapsed;
    public string PagesText=>$"{Pages} 页";
    public Visibility Saved=>Favorite?Visibility.Visible:Visibility.Collapsed;
    public string Hint=>Favorite?"取消收藏":"加入收藏";
    public string Glyph=>Favorite?"\uEB52":"\uEB51";
    public SolidColorBrush Ink=>new(Favorite?Windows.UI.Color.FromArgb(255,220,39,74):Microsoft.UI.Colors.Black);
    public bool Selected;
    public SolidColorBrush Outline=>new(Selected?Windows.UI.Color.FromArgb(255,220,39,74):Microsoft.UI.Colors.Transparent);
    public Visibility Check=>Selected?Visibility.Visible:Visibility.Collapsed;
    public static double CardHeight=195;
    public double Height=>CardHeight;
    public event PropertyChangedEventHandler PropertyChanged;
    public void Update(string property)=>PropertyChanged?.Invoke(this,new(property));
    public static int Requests, Opened, Hits;
}

static class Core
{
    [DllImport("nhshelf_core.dll")] static extern nint nh_discovery(byte[] data,nuint length);
    [DllImport("nhshelf_core.dll")] static extern void nh_text_free(nint text);
    public static int Calls;
    public static int[] Ahead(int first,int last,int total,bool reverse)=>WindowPlan(first,last,total,reverse).indices;
    public static (int[] indices,bool more) WindowPlan(int first,int last,int total,bool reverse)
    {
        var data=JsonSerializer.SerializeToUtf8Bytes(new {op="prefetch",first,last,total,reverse,explore=false});
        var ptr=nh_discovery(data,(nuint)data.Length);
        try {
            Calls++;
            using var doc=JsonDocument.Parse(Marshal.PtrToStringUTF8(ptr));
            return (doc.RootElement.GetProperty("indices").Deserialize<int[]>(),doc.RootElement.GetProperty("more").GetBoolean());
        } finally { nh_text_free(ptr); }
    }
}
