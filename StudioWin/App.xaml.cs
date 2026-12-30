using System;
using System.IO;
using Windows.Graphics.Imaging;
using System.Diagnostics;
using System.ComponentModel;
using System.Text.Json;
using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace Shelf;

public partial class App : Application
{
    Main window;
    public App()
    {
        InitializeComponent();
        UnhandledException += (_,e)=>File.WriteAllText(Path.Combine(Path.GetTempPath(),"nh-win-error.txt"),e.Exception.ToString());
    }
    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        window = new Main();
        if(Array.Exists(Environment.GetCommandLineArgs(), a=>a is "--visual" or "--probe" or "--press-probe")){
            window.AppWindow.IsShownInSwitchers=false;
            window.AppWindow.Move(new(-24000,-24000));
            window.AppWindow.Show(false);
        }else window.Activate();
    }
}

public class Book : INotifyPropertyChanged
{
    public int Id {get;set;}
    public string Title {get;set;}
    public string Author {get;set;}
    public string Language {get;set;}
    public int Pages {get;set;}
    public int Likes {get;set;}
    public string[] Tags {get;set;}
    public bool Favorite {get;set;}
    [System.Text.Json.Serialization.JsonPropertyName("cover")]
    public string FileName {get;set;}
    public static readonly string[] Codes=["","zh","ja","en","ko","multi","und"];
    public static readonly string[] Names=["全部语言","中文","日文","英文","韩文","多语言","未知"];
    public string Lang=>Names[Array.IndexOf(Codes,Language)];
    public string Mark=>Language=="multi"?" 多语 ":Language=="und"?" ? ":"";
    public Uri Flag=>Language switch {
        "zh"=>Icon("cn"),"ja"=>Icon("jp"),"en"=>Icon("gb"),"ko"=>Icon("kr"),_=>null};
    static Uri Icon(string code)=>new(Path.Combine(AppContext.BaseDirectory,"Flags","flag_"+code+".png"));
    public int Rank;
    public string RankText=>$"{Rank:00}";
    public string Popularity=>$"{Likes:N0}    ·    {PagesText}";
    public SolidColorBrush Tint=>new(Rank switch {
        1=>Windows.UI.Color.FromArgb(43,64,160,190),
        2=>Windows.UI.Color.FromArgb(42,140,115,208),
        _=>Windows.UI.Color.FromArgb(38,237,112,79)});
    public int LastPage;
    public double Progress=>LastPage*100d/Pages;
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
    public static string Folder;
    public static int Requests, Opened, Hits;
    BitmapImage image;
    async void Decode()
    {
        var path=Path.Combine(Folder,FileName);
        using var file=new MemoryStream(await File.ReadAllBytesAsync(path));
        using var stream=file.AsRandomAccessStream();
        image.DecodePixelWidth=272;
        await image.SetSourceAsync(stream);
        Opened++;
    }
    [System.Text.Json.Serialization.JsonIgnore]
    public BitmapImage Cover {
        get {
            if(image!=null){Hits++;return image;}
            Requests++;
            image=new BitmapImage();
            Decode();
            return image;
        }
    }
}

static class Core
{
    [DllImport("nhshelf_core.dll")] static extern nint nh_discovery(byte[] data,nuint length);
    [DllImport("nhshelf_core.dll")] static extern void nh_text_free(nint text);
    public static int Calls;
    public static int[] Ahead(int first,int last,int total,bool reverse)
    {
        var data=JsonSerializer.SerializeToUtf8Bytes(new {op="prefetch",first,last,total,reverse,explore=false});
        var ptr=nh_discovery(data,(nuint)data.Length);
        try {
            Calls++;
            using var doc=JsonDocument.Parse(Marshal.PtrToStringUTF8(ptr));
            return doc.RootElement.GetProperty("indices").Deserialize<int[]>();
        } finally { nh_text_free(ptr); }
    }
}
