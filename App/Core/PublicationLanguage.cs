namespace NativeShelf.Core;

// /api/v2/tags/language, 2026-12-14. These are language *tag IDs* in the
// list DTO. A Japanese title or an English display title says nothing about
// the language of the pages. A locally resolved label always wins.
internal static class PublicationLanguage
{
    internal static string? Known(int id)=>id switch
    {
        6346 or 168289=>"japanese",29963=>"chinese",12227=>"english",
        17249=>"translated",165194=>"textless",165826=>"textless narrative",
        145695=>"ukrainian",160067=>"hebrew",141693=>"arabic",171739=>"sanskrit",
        163209=>"khmer",158626=>"romanian",156976=>"greek",145530=>"turkish",142066=>"czech",
        _=>null
    };
    internal static string Canonical(string? raw)
    {
        string s=raw?.Trim().ToLowerInvariant()??"";
        if(s.StartsWith("japanese ")&&s.Contains("definition revised"))return "japanese";
        return s switch
        {
            "translated" or "rewrite" or "unknown" or "n/a" or "original"=>"",
            "zh" or "zh-cn" or "中文" or "汉语" or "漢語"=>"chinese",
            "ja" or "jp" or "日文" or "日本語"=>"japanese",
            "en" or "英文"=>"english","ko" or "韩文"=>"korean",
            _=>s
        };
    }
    static string Localize(string code)=>code switch
    {
        "chinese"=>"中文","japanese"=>"日文","english"=>"英文","korean"=>"韩文",
        "textless"=>"无文字","textless narrative"=>"无字叙事","ukrainian"=>"乌克兰语",
        "hebrew"=>"希伯来语","arabic"=>"阿拉伯语","sanskrit"=>"梵文","khmer"=>"高棉语",
        "romanian"=>"罗马尼亚语","greek"=>"希腊语","turkish"=>"土耳其语","czech"=>"捷克语",
        "french"=>"法文","spanish"=>"西班牙语","portuguese"=>"葡萄牙语","russian"=>"俄文",
        "italian"=>"意大利语","german"=>"德文","thai"=>"泰文","vietnamese"=>"越南语",
        "indonesian"=>"印尼语","polish"=>"波兰语","dutch"=>"荷兰语",_=>code
    };
    internal static string[] Codes(IEnumerable<string?> names)=>names.Select(Canonical)
        .Where(s=>s.Length!=0).Distinct(StringComparer.Ordinal).ToArray();
    internal static string Describe(IEnumerable<string?> names)
    {
        var raw=names.ToArray();
        var actual=Codes(raw);
        if(actual.Length!=0)return string.Join(" / ",actual.Select(Localize));
        return raw.Any(s=>string.Equals(s?.Trim(),"translated",StringComparison.OrdinalIgnoreCase))
            ?"译本 · 语种未知":"语言未知";
    }
    internal static IEnumerable<string> Names(IEnumerable<Tag> labels)=>
        labels.Where(t=>t.Type=="language").Select(t=>t.Name);
}
