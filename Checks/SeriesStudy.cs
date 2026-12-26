using NativeShelf.Bookshelf;
using NativeShelf.Core;
using static NativeShelf.Bookshelf.Relation;

namespace NativeChecks;

internal static partial class Program
{
    // A fixed, labeled challenge set. No network, private titles or saved
    // catalog. The same checks run on the 5.1 and candidate implementations.
    sealed record Pair(string A,string B,Relation? Expected,string JpA="",string JpB="",
        int OtherArtist=77,int Pages=24,string Pretty="",string OtherPretty="");
    static readonly Pair[] Challenges=[
        new("Glass Harbour","Glass Harbour [English] [Moon Team] [Digital]",Edition),
        new("Glass Harbour","Glass Harbour [Chinese] [Colorized] [v2.0]",Edition),
        new("Glass Harbour","Glass Harbour [ENG] [Group Alpha] [Decensored] [DL]",Edition),
        new("Glass Harbour","Glass Harbour [Revised Edition] (English)",Edition),
        new("Glass Harbour","Glass Harbour - Remastered [US]",Edition),
        new("Glass Harbour","Glass Harbour ver 2.1 [Digital] [Team 9]",Edition),
        new("Glass Harbour","Glass Harbour [Full Color] [Uncensored] [Korean]",Edition),
        new("Glass Harbour","Glass Harbour (Comic Iris 2024-08) [Chinese] [Team]",Edition),
        new("Glass Harbour","Glass Harbour [English] [Fix 2] [Translated]",Edition),
        new("北方航线","北方航線 [無修正] [中文] [全彩版]",Edition),
        new("落日公园","落日公園 第2版 [漢化]",Edition),
        new("落日公园","落日公园 [加筆修正版] [電子版]",Edition),
        new("北の光","北の光 新装版 [DL版]",Edition),
        new("北の光","北の光 [フルカラー版] [English]",Edition),
        new("Horizon 01","Horizon 01 (2nd Edition) [Digital]",Edition),
        new("Horizon Vol. 1","Horizon Vol. 1 - ver. 2 (Revised) [Translation]",Edition),
        new("Never Summer","Never Summer (Alternate Scan)",Edition),
        new("Late Ferry Ch. 01","Late Ferry c001 [Digital]",Edition),
        new("Late Ferry Ch. 13.5","Late Ferry 第13.5話",Edition),
        new("Late Ferry 2A","Late Ferry 2a [English]",Edition),
        new("落日公园 前篇","落日公園 前編 [中國翻訳]",Edition),
        new("春の道 後編","春の道 下篇 [English]",Edition),
        new("湖上的星 3 上","湖上的星 3（上）[简体中文]",Edition),
        new("Dust Garden Vol. 2 Ch. 3","Dust Garden v02c003 [web]",Edition),
        new("Quiet Lanterns 1","静かな灯り 第1巻",Edition,"静かな灯り 第1巻"),
        new("Quiet Lanterns","A Quiet Light [English]",Edition,"静かな灯り","静かな灯り [英訳]"),
        new("Quiet Lanterns","Quiet Lanterns 第2卷",Episode),
        new("Quiet Lanterns","Quiet Lanterns II [English] [Paper Fox]",Episode),
        new("Quiet Lanterns 第1卷","Quiet Lanterns 第２卷 [Digital]",Episode),
        new("Quiet Lanterns 01","Quiet Lanterns #02 [Decensored]",Episode),
        new("Quiet Lanterns 1","Quiet Lanterns 02 [English] [Team 12] [Colorized]",Episode),
        new("Quiet Lanterns Vol 1","Quiet Lanterns Vol. 2: The Winter Moon",Episode),
        new("Quiet Lanterns Ch. 9","Quiet Lanterns Ch. 10.5",Episode),
        new("Quiet Lanterns Ch. 1.1","Quiet Lanterns Ch. 1.10",Episode),
        new("Quiet Lanterns Ch. 2A","Quiet Lanterns Ch. 2B",Episode),
        new("Quiet Lanterns 03a","Quiet Lanterns 03b [English]",Episode),
        new("Quiet Lanterns #1-A","Quiet Lanterns #1-B [JP]",Episode),
        new("Quiet Lanterns 第3话（前篇）","Quiet Lanterns 第3话（后篇）",Episode),
        new("Quiet Lanterns 第3话","Quiet Lanterns 第3话 上篇",Possible),
        new("湖上的星（上）","湖上的星（下）[DL]",Episode),
        new("湖上的星 第一部","湖上的星 第二部",Episode),
        new("湖上的星 第一卷","湖上的星 第二卷",Episode),
        new("湖上的星 第1話","湖上的星 第2话",Episode),
        new("夏の灯り 上巻","夏の灯り 下巻",Episode),
        new("夏の灯り 上巻","夏の灯り 第1卷",Possible),
        new("春風小鎮 1","春风小镇 2",Episode),
        new("春風小鎮 第一話","春风小镇 第2話",Episode),
        new("Far Compass - 01","Far Compass - 02 [English] [Rover]",Episode),
        new("Far Compass 1","Far Compass 2 — Higher Ground",Episode),
        new("Far Compass s01e01","Far Compass S01E02",Episode),
        new("Far Compass Season 1 Ep 1","Far Compass Season 1 Ep 2",Episode),
        new("Far Compass 1권","Far Compass 2권",Episode),
        new("Far Compass 1화","Far Compass 2화",Episode),
        new("Far Compass Tome 01","Far Compass Tome 02",Episode),
        new("Far Compass Act 2","Far Compass Act 3",Episode),
        new("Far Compass Vol 1 Ch. 1","Far Compass Vol 1 Ch. 2",Episode),
        new("Far Compass Vol.1 Ch. 2","Far Compass Vol 2 Ch 2",Episode),
        new("Far Compass Vol. 1","Far Compass Ch 2",Possible),
        new("Far Compass Season 1","Far Compass Vol 2",Possible),
        new("Far Compass Ch. 1","Far Compass Ch. 2 | Far Compass 第4话",Possible),
        new("Far Compass Vol. 2","Far Compass Vol. 2 | Far Compass 第2话",Possible),
        new("Far Compass Vol 1","Far Compass Vol 2 (Preview)",Possible),
        new("Far Compass Vol 2","Far Compass 第2卷 [Sample]",Possible),
        new("Far Compass Vol 3","Far Compass Vol 3 [Digital]",Possible,Pages:162),
        new("Far Compass Ch. 1 : Morning","Far Compass Ch. 1 : Midnight",Possible),
        new("Far Compass 2","Far Compass [English]",Possible),
        new("Far Compass 1","Far Compass 2",Possible,OtherArtist:0),
        new("Far Compass 1","Far Compass 2",null,OtherArtist:88),
        new("Far Compass 1","Far Compass 2",null,"青空の町 第一巻","夜の散歩 第二巻"),
        new("Far Compass 1","Far Compass Festival 2",null),
        new("Far Compass 1","Northern Compass 2",null),
        new("Far Compass 1","Far Compass 2 [Digital]",null,OtherArtist:99),
        new("Hotel Rose 1","Hotel Roses 2",Possible),
        new("Evening Postcards 1","Evening Postcrads 2",Possible),
        new("Evening Postcards 1","Evening Postcards Summer 2",null),
        new("Autumn Road 1","Autumn Roadster 2",null),
        new("Station Guide 2023","Station Guide 2024",null),
        new("Station Guide 2023-04","Station Guide 2023-07",null),
        new("Ocean 2020","Ocean 2021 [Digital]",null),
        new("Signal","Signal [English] [Digital]",Edition),
        new("Original 01","Original 02",null),
        new("Untitled 1","Untitled 2",null),
        new("Various Artists 1","Various Artists 2",null),
        new("One Shot 1","One Shot 2",null),
        new("Blue Canal 1","Red Canopy 2",null,Pretty:"Blue Canal",OtherPretty:"Blue Canal"),
        new("Blue Canal 1","Red Canopy 2",null,"Weekly Journal / Edition 1","Weekly Journal / Edition 2"),
        new("Horizon Vol. 1","Horizon Vol. 1-3",Collection),
        new("Horizon Vol. 1","Horizon Vol. 1 - Vol. 3",Collection),
        new("Horizon Ch. 1","Horizon Ch 1 ~ Ch 5 [Digital]",Collection),
        new("Horizon Ch. 1","Horizon Chapters 01-06 [English]",Collection),
        new("Horizon Ch. 1","Horizon Ch. 1 + 2 + 3",Collection),
        new("Horizon Vol. 1","Horizon Complete Collection",Collection),
        new("Horizon","Horizon Complete Edition",Collection),
        new("Horizon","Horizon Omnibus [Digital]",Collection),
        new("夏の灯り 第1巻","夏の灯り 総集編 1-4",Collection),
        new("夏の灯り 第1巻","夏の灯り 第1巻～第4巻",Collection),
        new("夏の灯り 第1巻","夏の灯り 1～4巻",Collection),
        new("夏の灯り 第1巻","夏の灯り 全3巻 [完結]",Collection),
        new("夏の灯り 第1巻","夏の灯り 上下巻 合本",Collection),
        new("夏の灯り 第1巻","夏の灯り 第1～4巻",Collection),
        new("夏の灯り 第1巻","夏の灯り 合本版",Collection),
        new("Horizon Vol. 1-3","Horizon Vol 2",Collection),
        new("Horizon Ch. 1-3","Horizon Vol 2",Possible),
        new("Horizon Vol 1-3","Horizon Vol 4",Episode),
        new("Horizon","Horizon Extra 1",Extra),
        new("Horizon","Horizon Side Story 2",Extra),
        new("Horizon","Horizon - After Story [English]",Extra),
        new("Horizon","Horizon Omake [DL]",Extra),
        new("Horizon","Horizon Prologue",Extra),
        new("Horizon Bonus 1","Horizon Extra 01 [DL]",Edition),
        new("夏の灯り","続・夏の灯り",Extra),
        new("夏の灯り","続 夏の灯り",Extra),
        new("夏の灯り","夏の灯り 番外編",Extra),
        new("夏の灯り","夏の灯り アフターストーリー",Extra),
        new("夏の灯り","夏の灯り 後日談",Extra),
        new("夏の灯り 番外編 1","夏の灯り 番外編 2",Extra),
        new("夏の灯り 番外編 1","夏の灯り おまけ 1 [English]",Edition)
    ];
    static bool SeriesStudy(bool baseline)
    {
        var rules=SeriesRules.Capture(new());
        int n=0,hits=0,tp=0,fp=0,fn=0,exact=0;
        Dictionary<string,int> actual=[],expected=[],correct=[];
        static bool Suggest(Relation? value)=>value is Episode or Extra;
        foreach(var p in Challenges)
        {
            n++;
            var seed=new SeriesTitle(Chapter(11,p.A,jp:p.JpA) with{Pretty=p.Pretty},rules);
            var b=Chapter(12,p.B,p.OtherArtist==0?"":"Mori",p.JpB,p.OtherArtist);
            var next=new SeriesTitle(b with{Pretty=p.OtherPretty,Info=b.Info with{NumPages=p.Pages}},rules);
            var result=seed.Compare(next);
            string kind=p.Expected?.ToString()??"Excluded",got=result?.ToString()??"Excluded";
            expected[kind]=expected.GetValueOrDefault(kind)+1;
            actual[got]=actual.GetValueOrDefault(got)+1;
            if(result==p.Expected)
            {
                hits++;
                correct[kind]=correct.GetValueOrDefault(kind)+1;
            }
            else Console.WriteLine($"MISS {n:000} {kind} => {got} | {seed.Title} {seed.EpisodeKey} / {next.Title} {next.EpisodeKey}");
            if(Suggest(result)){if(Suggest(p.Expected))tp++;else fp++;}
            else if(Suggest(p.Expected))fn++;
            if(result!=null&&p.Expected!=null)exact++;
        }
        double Ratio(int num,int den)=>den==0?0:num*100d/den;
        Console.WriteLine($"pairs={n} exact={hits} ({Ratio(hits,n):F1}%) retrieved={exact} TP={tp} FP={fp} FN={fn} precision={Ratio(tp,tp+fp):F1}% recall={Ratio(tp,tp+fn):F1}%");
        foreach(var k in expected.Keys)Console.WriteLine($"{k}: {correct.GetValueOrDefault(k)}/{expected[k]} predicted={actual.GetValueOrDefault(k)}");
        return baseline||fp==0&&Ratio(tp,tp+fn)>=95&&Ratio(hits,n)>=94;
    }
}
