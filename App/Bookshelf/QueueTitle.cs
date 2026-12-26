using System.Globalization;
using System.Text;

namespace NativeShelf.Bookshelf;

// Parsing is local and lossless for the catalog. Only download labels use these forms.
internal enum TitleLanguage { Japanese, Chinese, English, Other }

internal sealed record Issue(string Label, decimal Number, bool Tentative = false, bool Extra = false)
{
    internal static readonly Issue First = new("01", 1);
}

internal sealed record TitleForm(string Text, TitleLanguage Language, string Heading, string Subtitle, Issue? Issue)
{
    internal string Key { get; } = QueueTitle.Fold(Heading);
}

internal static partial class QueueTitle
{
    const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    [GeneratedRegex(@"[\s\p{Cc}\p{Cf}]+", Options, 150)]
    private static partial Regex Space { get; }
    [GeneratedRegex(@"^[\(【\[]\s*(?:C\s*\d{1,4}|COMI(?:K|C)ET\s*\d+|COMITIA\s*\d+|COMIC1[^()\[\]【】]*|例大祭\s*\d*|サンクリ\s*\d*|SC\d+|コミティア\d+)\s*[\)】\]]\s*", Options, 150)]
    private static partial Regex Event { get; }
    [GeneratedRegex(@"^(?:\[(?<credit>[^\[\]]{1,160})\]|【(?<credit>[^【】]{1,160})】)\s*(?=\S)", Options, 150)]
    private static partial Regex Front { get; }
    [GeneratedRegex(@"^.+?\((?<name>[^()]+)\)$", Options, 150)]
    private static partial Regex Artist { get; }
    [GeneratedRegex(@"\s*(?:\[(?<s>[^\[\]]{1,160})\]|【(?<s>[^【】]{1,160})】|\((?<s>[^()]{1,160})\))$", Options, 150)]
    private static partial Regex Tail { get; }
    [GeneratedRegex(
        @"漢化|汉化|翻[訳譯译]|掃圖|扫图|嵌字|字幕组|譯組|译组|[簡简繁][体體]|[中英日]文版|[中日英][譯译訳]|" +
        @"^(?:original|digital|uncensored|decensored|censored|scanlation|translated|raw|fanbox|pixiv|dlsite|dl|web|patreon|full colou?r|カラー|無修正|デジタル|电子|電子|数码|數碼|配信|eng|jp|chs?|cht|chn|cn|kr|zh|es|en|de|fr|ja|ko|(?:日本|中国|中國|英|韓国|韓國|韩国)[語语]|[中日英韓韩]文|chinese|english|japanese|korean|french|russian|spanish|german|thai|italian|vietnamese|indonesian|portuguese)(?:[\s_-]*(?:版|ver\.?|edition|version|translation|translated|tl|digital|uncensored))*$|^(?:comic|magazine|コミック)\s", Options, 150)]
    private static partial Regex Decoration { get; }
    [GeneratedRegex(@"^(?:translated by|tl by|scanlated by|translator[ :])|\b(?:scans?|scanlations?|translations?)$", Options, 150)]
    private static partial Regex Translator { get; }
    [GeneratedRegex(@"\s*[|｜]\s*|\s+[/=]\s+", Options, 150)]
    private static partial Regex Alternative { get; }
    [GeneratedRegex(@"[\u3400-\u9fff\uf900-\ufaff]", Options, 150)]
    private static partial Regex Han { get; }
    [GeneratedRegex(@"[\u3041-\u309f\u30a1-\u30fa]", Options, 150)]
    private static partial Regex Kana { get; }
    [GeneratedRegex(@"^(?:x{0,3})(?:ix|iv|v?i{0,3})$", Options, 150)]
    private static partial Regex Roman { get; }
    [GeneratedRegex(@"\s*[:：―—–]\s*|\s+[-~·・]\s+|\s*(?=[「『])", Options, 150)]
    private static partial Regex Separator { get; }
    const string Arabic = @"[0-9]{1,5}(?:\.[0-9]{1,3})?";
    const string East = @"[零〇一二三四五六七八九十百千两兩壱弐参]{1,9}";
    const string Value = "(?:" + Arabic + "|" + East + ")";
    const string Range = @"(?:\s*[-~〜–—至]\s*(?<end>" + Arabic + "))?";
    [GeneratedRegex(
        @"(?:第\s*(?<n>" + Value + @")" + Range + @"\s*[話话章卷巻集部冊册編编篇回幕期弾弹]|" +
        @"(?<![0-9])(?<n>" + Arabic + @")" + Range + @"\s*[巻卷話话章集冊册]|" +
        @"(?:^|[\s【\[(])(?<n>" + East + @")\s*[巻卷話话章集冊册]|" +
        @"(?:(?<![a-z])(?:vol(?:ume)?|ch(?:ap(?:ter)?)?|episode|ep|part|pt|book|issue|season|act|no)\.?\s*[-.#:]?\s*|#\s*)(?<n>" + Arabic + @"|[ivx]{1,6})" + Range + @"(?![.0-9a-z])" +
        @"|(?<half>前[編篇编]|後[編篇编]|后[編篇编]|[上中下][巻卷編编篇冊册部]))", Options, 150)]
    private static partial Regex Numbered { get; }
    [GeneratedRegex(@"(?:番外(?:[編编篇])?|外[伝傳传]|後日談|后日谈|総集(?:編)?|总集(?:篇)?|總集(?:篇)?|合本|合集|おまけ|(?<![a-z])(?:side story|omnibus|collection|bonus|special|extra|omake|epilogue)(?![a-z]))", Options, 150)]
    private static partial Regex Special { get; }
    [GeneratedRegex(@"(?:\s+|\s*[-·・(【\[]\s*|(?<=\p{L})(?=[0-9]))(?<n>[0-9]{1,3}(?:\.[0-9]{1,3})?|[ivx]{1,5})[\])】]?(?=$|\s|[:：―—–「『])", Options, 150)]
    private static partial Regex Loose { get; }
    [GeneratedRegex(@"(?:(?<![a-z])(?:edition|ver(?:sion)?|revision|rev|build|reprint|update|patch)\.?|版次|版本|修订版|修訂版|改訂版)$", Options, 150)]
    private static partial Regex ReleaseMarker { get; }
    [GeneratedRegex(@"^(?:[0-9]{1,4}|[ivx]{1,5}|[上中下前後后])$", Options, 150)]
    private static partial Regex LabelOnly { get; }
    static readonly char[] Edges = [' ', '-', '―', '—', '–', ':', '·', '・', '~', '〜', '_'];

    internal static string Clean(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return "";
        string s = input.Length > 2048 ? input[..2048] : input;
        try { s = s.Normalize(NormalizationForm.FormKC); }
        catch (ArgumentException) { s = string.Concat(s.EnumerateRunes()); }
        return Space.Replace(s, " ").Trim();
    }

    // Keep meaningful symbols (e.g. A+ and A). Ignore Latin accents, punctuation,
    // spacing, case and width. Preserve the voicing marks of Japanese syllables.
    internal static string Fold(string? input)
    {
        string s = Clean(input).ToLowerInvariant();
        var b = new StringBuilder(s.Length);
        foreach (var c in s.EnumerateRunes())
        {
            if (c.Value is >= 0x00c0 and <= 0x024f)
                b.Append(c.ToString().Normalize(NormalizationForm.FormD)[0]);
            else if (c.Value is >= 0x30a1 and <= 0x30f6) b.Append((char)(c.Value - 0x60));
            else if (Rune.IsLetterOrDigit(c) || c.Value is '+' or '&' or '#')
            {
                if (c.IsBmp) b.Append((char)c.Value);
                else b.Append(c.ToString());
            }
        }
        return b.ToString();
    }
    internal static bool HasNativeText(string s) => Han.IsMatch(s) || Kana.IsMatch(s);
    internal static bool IsCredit(string s) => Fold(s) is not ("" or "unknown" or "unknownartist" or "various" or "variousartists" or "anonymous" or "multipleartists" or "無名" or "不明" or "佚名" or "合同誌");
    static bool IsNote(string s) => Decoration.IsMatch(s) || Translator.IsMatch(s);
    static string Trim(string s) => s.Trim(Edges);
    static string Unquote(string s) => s.Length >= 2 && (s[0], s[^1]) is ('「','」') or ('『','』') or ('《','》') or ('【','】') or ('[',']') ? s[1..^1].Trim() : s;

    internal static void Extract(string? raw, bool original, string[] parodies, List<string> credits, List<TitleForm> forms)
    {
        string text = Clean(raw);
        if (text.Length == 0) return;
        bool byline = false;
        for (int i = 0; i < 8; i++)
        {
            text = Event.Replace(text, "");
            var match = Front.Match(text);
            if (!match.Success) break;
            string tag = match.Groups["credit"].Value.Trim();
            if (!IsNote(tag))
            {
                if (byline || LabelOnly.IsMatch(tag) || Numbered.IsMatch(tag) || Special.IsMatch(tag)) break;
                var artist = Artist.Match(tag);
                string name = artist.Success ? artist.Groups["name"].Value.Trim() : tag;
                if (IsCredit(name) && !credits.Contains(name)) credits.Add(name);
                byline = true;
            }
            text = text[match.Length..];
        }
        // Strip only known annotations. Bracketed chapters and actual subtitles remain.
        for (int i = 0; i < 8; i++)
        {
            var mark = Tail.Match(text);
            if (!mark.Success) break;
            string label = mark.Groups["s"].Value.Trim();
            if (!IsNote(label) && !parodies.Any(p => Fold(p) == Fold(label))) break;
            text = text[..mark.Index].TrimEnd();
        }
        var parts = Alternative.Split(text);
        if (!text.Contains('|') && !parts.Any(HasNativeText)) parts = [text];
        foreach (var part in parts)
        {
            string s = part.Trim();
            if (s.Length == 0 || forms.Any(f => f.Text == s)) continue;
            if (parts.Length > 1)
            {
                Extract(s, original, parodies, credits, forms);
                continue;
            }
            var lang = Kana.IsMatch(s) || original && Han.IsMatch(s) ? TitleLanguage.Japanese :
                Han.IsMatch(s) ? TitleLanguage.Chinese : s.Any(char.IsAsciiLetter) ? TitleLanguage.English : TitleLanguage.Other;
            forms.Add(Parse(s, lang));
        }
    }

    static (string Head, string Sub) Split(string text)
    {
        var split = Separator.Match(text);
        if (split.Success && split.Index > 0 && split.Index + split.Length < text.Length)
            return (Unquote(Trim(text[..split.Index])), Unquote(Trim(text[(split.Index + split.Length)..])));
        return (Unquote(text), "");
    }

    internal static TitleForm Parse(string text, TitleLanguage lang, bool specialMarkers=true)
    {
        Match mark = Numbered.Match(text);
        bool loose = false;
        if (!mark.Success) { mark = Loose.Match(text); loose = true; }
        if (mark.Success)
        {
            string n = mark.Groups["n"].Value, half = mark.Groups["half"].Value;
            if (half.Length > 0) n = half[0] switch { '上' or '前' => "1", '中' => "2", _ => "3" };
            if (TryNumber(n, out var number))
            {
                var left = Trim(text[..mark.Index].TrimEnd('(', '[', '【', ' '));
                var right = Trim(text[(mark.Index + mark.Length)..].TrimStart(')', ']', '】', ' '));
                var (head, sub) = left.Length > 0 ? (Unquote(left), Unquote(right)) : Split(right);
                // Edition and release codes in alternate titles are metadata,
                // even when more than one book uses the same publication name.
                if (head.Length > 0 && (!specialMarkers || !Special.IsMatch(head)) && !ReleaseMarker.IsMatch(left))
                {
                    string label = half.Length == 0 ? Format(number) : half;
                    if (TryNumber(mark.Groups["end"].Value, out var end)) label += "-" + Format(end);
                    return new(text, lang, head, sub, new(label, number, loose));
                }
            }
        }
        var special = specialMarkers ? Special.Match(text) : Match.Empty;
        if (special.Success && special.Index > 0 && Trim(text[..special.Index]) is { Length: > 0 } series)
            return new(text, lang, Unquote(series), Trim(text[(special.Index + special.Length)..]), new(special.Value, decimal.MaxValue, Extra: true));
        var (heading, subtitle) = Split(text);
        return new(text, lang, heading, subtitle, null);
    }

    internal static string Format(decimal number) => number.ToString("00.###", CultureInfo.InvariantCulture);

    internal static Issue? ManualIssue(string label)
    {
        if (label.Length is 0 or > 24) return null;
        if (TryNumber(label, out var value)) return new(Format(value), value);
        if (label.Split('-') is [var first, var last] && TryNumber(first, out var start) && TryNumber(last, out var end) && start <= end)
            return new(Format(start) + "-" + Format(end), start);
        var parsed = Parse("Title " + label, TitleLanguage.Other);
        return parsed is { Heading: "Title", Subtitle.Length: 0 } ? parsed.Issue : null;
    }

    internal static bool TryNumber(string s, out decimal number)
    {
        number = 0;
        if (s.Length == 0 || s.Length > 10) return false;
        if (decimal.TryParse(s, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out number))
            return number <= 99999 && number == decimal.Round(number, 3) && !s.EndsWith('.');
        if (Roman.IsMatch(s))
        {
            int last = 0;
            foreach (char ch in s.ToUpperInvariant().Reverse())
            {
                int value = ch switch { 'I' => 1, 'V' => 5, _ => 10 };
                number += value < last ? -value : value;
                last = value;
            }
            return true;
        }
        int current = 0, previous = 10000;
        foreach (char c in s)
        {
            int unit = c switch { '十' => 10, '百' => 100, '千' => 1000, _ => 0 };
            if (unit > 0)
            {
                if (unit >= previous) return false;
                previous = unit;
                number += Math.Max(1, current) * unit;
                current = 0;
            }
            else
            {
                int digit = "零一二三四五六七八九".IndexOf(c switch { '〇' => '零', '壱' => '一', '两' or '兩' or '弐' => '二', '参' => '三', _ => c });
                if (digit < 0) return false;
                current = current * 10 + digit;
                if (current > 99999) return false;
            }
        }
        number += current;
        return number <= 99999;
    }
}
