using System.Globalization;
using System.Runtime.InteropServices;
using static NativeShelf.Bookshelf.QueueTitle;

namespace NativeShelf.Bookshelf;

// These transformations are specific to catalog identity. Never send them
// back to the server as edits or change a library title / download filename.
internal sealed partial class SeriesTitle
{
    static Regex Marker(string pattern)=>new(pattern,RegexOptions.Compiled|RegexOptions.CultureInvariant|RegexOptions.IgnoreCase,TimeSpan.FromMilliseconds(120));
    static readonly Regex Unsupported=Marker(@"^(?:unknown|untitled|original(?:work)?|[0-9]+|[ivx]+|book|sample|illustrations?|sketch(?:es)?|comics?|manga|images?|gallery|extra|bonus|oneshot|shortstory|anthology|variousartists|artbook|合集|原创|原創|同人誌|无题|無題|無題詰め|総集編|イラスト|[0-9]+年)$");
    static bool Distinctive(string key)=>key.Length is >=2 and <=180&&(key.Length>=3||HasNativeText(key))&&!Unsupported.IsMatch(key);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern int LCMapStringEx(string locale,uint flags,string source,int length,[Out] char[] dest,int count,nint version,nint reserved,nint sort);
    internal static string Name(string? text)
    {
        string folded=Fold(text);
        // Single characters often name distinct volumes or imprints. Keep
        // the exact code point when a phrase has no surrounding Han context.
        if(folded.Count(c=>c>='\u3400'&&c<='\u9fff')>=2)
        {
            const uint SimplifiedChinese=0x02000000;
            char[] chars=new char[folded.Length*2];
            int count=LCMapStringEx("zh-CN",SimplifiedChinese,folded,folded.Length,chars,chars.Length,0,0,0);
            if(count>0)return new string(chars,0,count);
        }
        return folded;
    }
    static readonly Regex Language=Marker(@"^(?:simplified |traditional )?(?:chinese|english|japanese|korean|thai|spanish|russian|vietnamese|portuguese|italian|german|french|indonesian|chs?|cht|cn|zh[-_ ]?(?:tw|cn|hans|hant)?|eng?|ja|jp|jpn|kr|ko|es|fr|us|[繁简簡][体體](?:中文)?|[中日英韓韩]文|(?:日本|中国|中國|英|韓国|韓國|韩国)[語语])(?:[ _-]*(?:translated|translation|tl|digital|版|訳|译|譯))*$");
    static readonly Regex Revision=Marker(@"(?:\s*[-_–—/]?\s*(?:(?<![a-z])(?:(?:ver(?:sion)?|rev(?:ision)?|release|edition|fix|build|patch|update|v)\.?\s*\d+(?:\.\d+){0,3}|(?:\d+(?:st|nd|rd|th)|remastered|expanded|revised|special|deluxe|digital|colou?r(?:ed)?|limited|updated|corrected|uncensored|full colou?r)\s+edition|revised|remastered|reprint|retouched|retranslated|alternate scan|colou?rized)|(?:第?\d+版|(?:加筆(?:修正)?|増補|增补|增補|再録|再录|修订|修訂|重制|重製|重置|新装|新裝|改訂|修正|新版|電子|电子|单行本|單行本|フルカラー|全彩|彩色|無修正|无修正)(?:版)?)))\s*$");
    static readonly Regex Annotation=Marker(@"^(?:alt(?:ernate)?\s*scan|hq|lq|full(?:[ -]?colou?r)?|(?:group|team) [a-z0-9 ._-]+|retail|raw|digital|uncensored|decensored|censored|recolored|[a-z ]*(?:scanlation|translation|translated|cleaned|remaster|rewrite|colou?rized)|reupload|digital release|re-?edit|web(?:rip)?|[a-z]+ scans?|unofficial|no text|textless|[a-z ]*color|dmm|fakku|dlsite|dl|pixiv|fanbox|patreon|artist cg|カラー|無字|デジタル|数码|數碼|配信|完[結结]|完|高清|高画質|[0-9]{3,4}(?:px|p)|[48]k)(?:版)?$|漢化|汉化|翻[訳譯译]|掃圖|扫图|嵌字|字幕组|譯組|译组|[中英日][譯译訳]|^(?:comic|comics|magazine|コミック)\s|^(?:translated|tl|scanlated) by\s");
    static readonly Regex TailToken=Marker(@"\s*(?:\[(?<t>[^\[\]]{1,160})\]|【(?<t>[^【】]{1,160})】|\((?<t>[^()]{1,160})\))$");
    static readonly Regex AnyNote=Marker(@"[\[【(](?<t>[^\[\]【】()]{1,160})[\]】)]");
    static readonly Regex PartialCopy=Marker(@"^(?:preview|sample|teaser|demo|trial(?: version)?|incomplete|sample pages|試し読み|試読|试读|样本|樣本|预览|預覽|体験版|體驗版|体験|サンプル|抜粋|节选|部分|未完|不完[整全])$");
    static readonly Regex SampleTail=Marker(@"(?:\s+[-:–—]?\s*|(?<=[巻卷话話章集]))(?:preview|sample(?: pages)?|teaser|trial version|incomplete|試し読み|試読|试读|预览|預覽|体験版|體驗版|サンプル|抜粋|节选)$");
    static readonly Regex MultipleParts=Marker(@"(?:^|\s)(?:ch(?:ap(?:ter)?)?|ep(?:isode)?|part)\.?\s*\d+(?:\.\d+)?\s*[-~至〜–—+&、]\s*(?:(?:ch|ep|part)\.?\s*)?\d|第?\d+\s*[-~至〜–—+&、]\s*\d+\s*[话話章回]");
    static readonly Regex ContentWord=Marker(@"^[a-z]{2,}(?![a-z])");
    static readonly Regex NumberInTitle=Marker(@"^(?<base>.{2,120}?\s\d{1,3})\s+(?<n>\d{1,3})$");
    static readonly Regex Dates=Marker(@"(?:^|\s)(?:19|20)\d\d[-./]\d{1,2}(?:[-./]\d{1,2})?$");
    static readonly Regex VariantSplit=Marker(@"\s*[|｜]\s*|\s+[/=]\s+");
    static readonly Regex FollowPrefix=Marker(@"^(?:続編|続|續篇|续篇|续编|續編|续|續)(?:\s*[・·:–—-]\s*|\s+)(?=\S)");
    static readonly Regex Special=Marker(@"続編|続き|续编|續編|续章|續章|后续|後續|续集|續集|续篇|續篇|完結編|完结篇|前传|前傳|番外[編篇编]?|後日譚|後日談|后日谈|外傳|外传|外伝|おまけ|アフターストーリー|(?<![a-z])(?:prequel|sequel|after[ -]?story|side[ -]?story|spin[ -]?off|epilogue|prologue|bonus|extra|special|omake)(?![a-z])");
    static readonly Regex ExtraNumber=Marker(@"^(?:篇|編|编|章|话|話)?[\s.:#・·_-]*(?:第|vol\.?|part|no\.?)?\s*(?<n>[0-9]{1,3}|[ivx]+|[一二三四五六七八九十百]+)(?=$|[\s.:#・·_話话章篇編编-])");
    static readonly Regex Bundle=Marker(@"総集(?:編)?|總集(?:篇|編)?|总集(?:篇|编)?|合本|合集|合订|合訂|全[巻卷]|上下[巻卷篇]|(?<![a-z])(?:omnibus|compilation|anthology|box set|collected works|(?:complete )?collection|complete edition|complete set)(?![a-z])");
    static readonly Regex TotalRange=Marker(@"全\s*(\d{1,3})\s*([話话章卷巻集册冊])");
    static readonly Regex NamedRange=Marker(@"(?<![a-z])(?<u>vol(?:ume)?s?|ch(?:ap(?:ter)?)?s?|ep(?:isode)?s?|part|pt|book|act|#)\.?\s*(\d{1,4})\s*[-~至〜–—]\s*\k<u>\.?\s*(\d{1,4})(?![\d.])");
    static readonly Regex AsianRange=Marker(@"第?\s*(\d{1,4})\s*([話话章卷巻集冊册])\s*[-~至〜–—]\s*第?\s*(\d{1,4})\s*[話话章卷巻集冊册]");
    static readonly Regex PlainRange=Marker(@"^(?<base>.{1,180}?)\s+(?<a>\d{1,3})\s*[-~至〜–—]\s*(?<b>\d{1,3})$");
    static readonly Regex PlusSet=Marker(@"\d\s*(?:\+|&|、)\s*(?:(?:ch|vol)\.?\s*)?\d");
    static readonly Regex CompactNumber=Marker(@"(?<![a-z0-9])(?<v>v|s)(?<n>\d{1,3})\s*[-. ]?\s*(?:ch?|ep?)(?<m>\d{1,4}(?:\.\d+)?)\b");
    static readonly Regex Western=Marker(@"(?<![a-z])(?:chapters?|chs|c|tome|volumes?|vols|eps|episodes)\.?\s*#?\s*(?=\d)");
    static readonly Regex Korean=Marker(@"(\d+)([권화회])");
    static readonly Regex SplitPart=Marker(@"(?:[\s·・_-]*[\[(【](?<p>[前後后上中下])[\])】]|[\s·・_-]+(?<p>[前後后上中下])|[\s·・_-]*[\[(【]?(?<p>[前後后上中下])(?:[巻卷編编篇冊册部])[\])】]?|(?<=\d)\s*[-_.]?\s*(?<p>[a-d]))$");
    static readonly Regex Segment=Marker(@"^(?:(?:ch(?:ap(?:ter)?)?|ep(?:isode)?|part)\.?\s*#?\s*(?<n>\d+(?:\.\d+)?)(?!\d)|第?(?<n>[一二三四五六七八九十百零〇\d.]+)[话話章回])");
    static readonly Regex Volume=Marker(@"(?<![a-z])(?:vol(?:ume)?|book)\.?\s*[-#:]?\s*(?:\d|[ivx])|(?:\d|[一二三四五六七八九十])[巻卷冊册]");
    static readonly Regex Chapter=Marker(@"(?<![a-z])(?:ch(?:ap(?:ter)?)?|ep(?:isode)?)\.?\s*[-#:]?\s*(?:\d|[ivx])|(?:\d|[一二三四五六七八九十])[話话章回]");
    static readonly Regex Season=Marker(@"(?<![a-z])season\s*\d|(?:\d|[一二三四五六七八九十])季");
    static readonly Regex DecimalToken=Marker(@"(?<!\d)(\d{1,5}\.\d{1,3})(?!\d)");
    static readonly char[] TrimMarks=[' ','-','·','~','・','–','—',':','_','+','(','[','【'];
    static string ExtraType(string name)=>Name(name) switch
    {
        "bonus" or "extra" or "番外" or "番外编" or "番外篇" or "おまけ" or "omake"=>"extra",
        "続編" or "続编" or "続き" or "续编" or "续章" or "续篇" or "续集" or "后续" or "sequel"=>"sequel",
        "后日谭" or "后日谈" or "afterstory" or "あふたーすとーりー"=>"after",
        "外传" or "外伝" or "sidestory" or "spinoff"=>"side",
        "前传" or "prequel"=>"prequel",
        var key=>key
    };
    static string DecimalLabel(string token,decimal value)
    {
        int point=token.IndexOf('.');
        return point<0?Format(value):decimal.Truncate(value).ToString("00",CultureInfo.InvariantCulture)+token[point..];
    }

    string Strip(string text,string[] parodies)
    {
        bool language=false;
        foreach(Match token in AnyNote.Matches(text))
        {
            string t=token.Groups["t"].Value.Trim();
            if(Language.IsMatch(t))language=true;
            if(PartialCopy.IsMatch(t))IsSample=true;
        }
        for(int i=0;i<14;i++)
        {
            var tag=TailToken.Match(text);
            if(tag.Success)
            {
                var t=tag.Groups["t"].Value.Trim();
                bool rev=Revision.Match(t) is {Success:true,Index:0};
                // An otherwise unknown group after a language marker is a
                // release credit. Keep plausible chapter, part and story names.
                bool team=language&&tag.Value.TrimStart().StartsWith('[')&&t.Length>=2&&
                    AnyNote.Matches(text[..tag.Index]).Any(m=>Language.IsMatch(m.Groups["t"].Value.Trim()))&&
                    !Special.IsMatch(t)&&!Bundle.IsMatch(t)&&!Volume.IsMatch(t)&&!Chapter.IsMatch(t)&&
                    !SplitPart.IsMatch(t)&&!char.IsDigit(t[0])&&ManualIssue(t)==null;
                if(rev||team||Annotation.IsMatch(t)||Language.IsMatch(t)||PartialCopy.IsMatch(t)||parodies.Any(p=>Name(p)==Name(t)))
                {
                    Remember(t,rev);text=text[..tag.Index].TrimEnd();continue;
                }
            }
            var sample=SampleTail.Match(text);
            if(sample.Success&&sample.Index>0){IsSample=true;text=text[..sample.Index].TrimEnd();continue;}
            var edition=Revision.Match(text);
            if(!edition.Success||edition.Index==0)break;
            Remember(edition.Value,true);text=text[..edition.Index].TrimEnd();
        }
        return text;
    }
    void Remember(string value,bool revision)
    {
        string key=Name(value);
        if(key.Contains("color")||key.Contains("colour")||key.Contains("彩")||key.Contains("からー"))Traits.Add("彩色");
        else if(key.Contains("uncensor")||key.Contains("decensor")||key.Contains("无修正"))Traits.Add("无修正");
        else if(key is "dl版" or "dl" or "digital" or "电子版" or "web" or "dlsite" or "digitaledition")Traits.Add("电子版");
        else if(revision)Traits.Add("修订版");
    }
    static string CanonicalNumbers(string value)
    {
        string clean=CompactNumber.Replace(value,m=>
            (m.Groups["v"].Value.ToLowerInvariant()=="v"?"Vol ":"Season ")+m.Groups["n"].Value+" Ch "+m.Groups["m"].Value);
        clean=Western.Replace(clean,m=>char.ToLowerInvariant(m.Value[0]) is 't' or 'v'?"Vol ":"Ch ");
        clean=Korean.Replace(clean,m=>m.Groups[1].Value+(m.Groups[2].Value=="권"?"卷":"话"));
        clean=TotalRange.Replace(clean,"1-$1$2");
        clean=NamedRange.Replace(clean,m=>m.Groups["u"].Value+" "+m.Groups[1].Value+"-"+m.Groups[2].Value);
        return AsianRange.Replace(clean," $1-$3$2");
    }
}
