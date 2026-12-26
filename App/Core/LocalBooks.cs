namespace NativeShelf.Core;

internal static class LocalBooks
{
    // Site URLs and the old import grammar accept at most nine digits.
    // Keep local-only IDs positive for 4.5's SQLite and history schema.
    internal const int First=1_500_000_000;
    internal const int Range=500_000_000;
    internal static bool Independent(int id)=>id is >=First and <First+Range;
    internal static bool ValidSiteId(int id)=>id is >0 and <=999_999_999;
    internal static bool Supported(string path)=>Path.GetExtension(path).Equals(".cbz",StringComparison.OrdinalIgnoreCase)
        ||Path.GetExtension(path).Equals(".zip",StringComparison.OrdinalIgnoreCase);
    internal static bool SitePath(Uri url)
    {
        const string prefix="/api/v2/galleries/";
        if(!url.AbsolutePath.StartsWith(prefix,StringComparison.OrdinalIgnoreCase))return true;
        var id=url.AbsolutePath.AsSpan(prefix.Length);
        int end=id.IndexOf('/');
        return !int.TryParse(end<0?id:id[..end],out int number)||!Independent(number);
    }
    internal const int MaxFiles=16;
    internal static string Normalize(string path,bool absolute=false)
    {
        if(string.IsNullOrWhiteSpace(path)||path.Length>32760||path.IndexOfAny(Path.GetInvalidPathChars())>=0||
            path.StartsWith(@"\\")||path.StartsWith("//")||absolute&&!Path.IsPathFullyQualified(path)||
            path.Contains('*')||path.Contains('?')||path.StartsWith('-'))
            throw new UserError("请选择本机的 CBZ 或图片 ZIP 文件。");
        string full;
        try{full=Path.GetFullPath(path);}
        catch(Exception ex)when(ex is ArgumentException or IOException or NotSupportedException)
        {throw new UserError("文件路径无效或过长。");}
        if(full.Length<4||!char.IsAsciiLetter(full[0])||full[1]!=':'||full[2]!='\\'||full.AsSpan(2).Contains(':')||
            full.Split('\\').Skip(1).Any(s=>s.EndsWith(' ')||s.EndsWith('.')||Device.IsMatch(s)))
            throw new UserError("仅支持本机磁盘上的普通文件。");
        if(!Supported(full))throw new UserError("本地阅读器支持 CBZ 和包含图片的 ZIP。");
        return full;
    }
    static readonly Regex Device=new(@"^(?:CON|PRN|AUX|NUL|COM[0-9¹²³]|LPT[0-9¹²³]) *(?:\.|$)",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    internal static string[] Paths(string[] input,bool absolute=false)
    {
        if(input.Length is 0 or >MaxFiles)throw new UserError($"每次可打开 1 至 {MaxFiles} 个文件。");
        return input.Select(path=>Normalize(path,absolute)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }
    internal static bool IndexedFile(string? path)
    {
        if(string.IsNullOrWhiteSpace(path))return false;
        try { return File.Exists(Normalize(path,true)); }
        catch(UserError){return false;}
    }
}
