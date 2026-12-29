using System.IO.Compression;
using System.Xml;
using System.Xml.Linq;
using System.Security.Cryptography;
using System.Buffers.Binary;
using System.Text;
using NativeShelf.Bookshelf;

namespace NativeShelf.Core;

internal sealed record OpenedArchive(Packages.ArchiveStamp Stamp,string Signature,int Pages,string Title,
    string Artist,string Language,int Hint,bool Conflicting,string[] Names,string Warning)
{
    internal string File=>Stamp.File;
}

internal static partial class Packages
{
    sealed record Embedded(string Title="",string Series="",string Volume="",string Artist="",string Language="",int Pages=0,int Site=0);
    static readonly Regex GalleryAddress=new(@"^https?://(?:www\.)?nhentai\.net/g/([1-9][0-9]{0,8})/?(?:[?#].*)?$",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    static readonly Regex CodeSuffix=new(@"\s*\[NH-([1-9][0-9]{0,8})\]$",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    static readonly Regex CreatorPrefix=new(@"^\[([^\[\]]{1,120})\]\s+(.+)$",RegexOptions.CultureInvariant);
    internal static string BookKey(string value)
    {
        var s=value.Normalize(NormalizationForm.FormKC);
        return string.Concat(s.Where(char.IsLetterOrDigit)).ToLowerInvariant();
    }
    static Embedded ReadComicInfo(ZipArchiveEntry entry,CancellationToken token)
    {
        if(entry.IsEncrypted || entry.Length is <=0 or >262144)throw new InvalidDataException();
        var bytes=Bytes(entry,token);
        var fields=RustCore.ComicInfo(bytes);
        var root=fields==null?ReadXml(bytes):null;
        static XElement ReadXml(byte[] xml)
        {
            using var source=new MemoryStream(xml,false);
            using var reader=XmlReader.Create(source,new XmlReaderSettings{XmlResolver=null,DtdProcessing=DtdProcessing.Prohibit,
                MaxCharactersInDocument=262144,MaxCharactersFromEntities=1024,IgnoreProcessingInstructions=true});
            var result=XDocument.Load(reader).Root;
            if(result==null || result.Name.LocalName!="ComicInfo")throw new InvalidDataException();
            return result;
        }
        string Read(string key)
        {
            string value;
            if(fields!=null)value=fields[key];
            else {
                var tag=root!.Elements().FirstOrDefault(t=>t.Name.LocalName.Equals(key,StringComparison.OrdinalIgnoreCase));
                if(tag==null||tag.HasElements||tag.Value.Length>512)return "";
                value=tag.Value;
            }
            return Regex.Replace(value,@"[\p{Cc}\p{Cf}\s]+"," ").Trim();
        }
        string author=Read("Penciller");
        if(author.Length==0)author=Read("Writer");
        string lang=Read("LanguageISO").ToLowerInvariant().Split('-','_')[0];
        lang=lang switch{
            "zh" or "zho" or "chi"=>"chinese","ja" or "jpn"=>"japanese","en" or "eng"=>"english","ko" or "kor"=>"korean",
            "fr"=>"french","es"=>"spanish","pt"=>"portuguese","it"=>"italian","de"=>"german","ru"=>"russian",
            "vi"=>"vietnamese","th"=>"thai","pl"=>"polish","id"=>"indonesian",_=>""};
        int.TryParse(Read("PageCount"),out int pages);
        int.TryParse(GalleryAddress.Match(Read("Web")).Groups[1].Value,out int site);
        return new(Read("Title"),Read("Series"),Read("Number"),author,lang,pages,site);
    }
    // Read the directory and first page, never extract. Remaining pages have
    // normal lazy CRC/size checks when decoded, plus explicit full verification.
    internal static OpenedArchive Probe(string path,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        string file=LocalBooks.Normalize(path,true);
        try
        {
            var stamp=ArchiveStamp.Check(file);
            if(stamp.Length is <=22 or >4_400_000_000L)throw new UserError("文件为空或超出阅读器的压缩包大小限制。");
            using var zip=ZipFile.OpenRead(file);
            if(zip.Entries.Count>21000 || zip.Entries.Any(e=>e.FullName.Length>512))
                throw new UserError("压缩包目录过大。",ErrorKind.Format);
            if(!zip.Entries.Any(e=>extensions.Contains(Path.GetExtension(e.Name))))
                throw new UserError("压缩包里没有可阅读的图片。",ErrorKind.Format);
            var pages=Entries(zip,0);
            var first=Bytes(pages[0],token);
            _=Size(first);
            _=Pictures.Decode(first,260);
            token.ThrowIfCancellationRequested();
            using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            hash.AppendData(first);
            Span<byte> part=stackalloc byte[12];
            foreach(var page in pages)
            {
                token.ThrowIfCancellationRequested();
                BinaryPrimitives.WriteInt64LittleEndian(part,page.Length);
                BinaryPrimitives.WriteUInt32LittleEndian(part[8..],page.Crc32);
                hash.AppendData(part);
            }
            string signature=Convert.ToHexString(hash.GetHashAndReset());
            var info=zip.Entries.Where(e=>e.Name.Equals("ComicInfo.xml",StringComparison.OrdinalIgnoreCase)
                && !e.FullName.StartsWith("__MACOSX/",StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
            var data=new Embedded();
            string warning=info.Length>1?"存在多份 ComicInfo，使用文件名":"";
            if(info.Length==1)
            {
                try{data=ReadComicInfo(info[0],token);}
                catch(Exception e)when(e is XmlException or IOException or InvalidDataException or UserError or NotSupportedException)
                {warning="内嵌资料不可用，使用文件名";}
            }
            string name=Path.GetFileNameWithoutExtension(file);
            int code=0;
            if(QueueFiles.Identify(Path.ChangeExtension(file,".cbz"),out int found,out string title)&&LocalBooks.ValidSiteId(found))
            {code=found;name=title;}
            if(CodeSuffix.Match(name) is {Success:true} suffix)
            {
                int.TryParse(suffix.Groups[1].Value,out int marked);
                if(code!=0&&code!=marked)code=-1;else code=marked;
                name=name[..suffix.Index].Trim();
            }
            bool conflict=code<0 || code>0 && data.Site>0 && code!=data.Site || data.Pages>0 && data.Pages!=pages.Length;
            int hint=conflict?0:Math.Max(code,data.Site);
            string author=data.Artist;
            string clean=name;
            if(CreatorPrefix.Match(name) is {Success:true} prefix)
            {
                clean=prefix.Groups[2].Value;
                string credit=prefix.Groups[1].Value.Trim();
                if(author.Length==0&&QueueTitle.IsCredit(credit))author=credit;
            }
            string series=data.Series;
            if(series.Length!=0&&data.Volume.Length!=0)series+=" "+data.Volume;
            string label=data.Title.Length>0?data.Title:series.Length>0?series:name;
            if(string.IsNullOrWhiteSpace(label))label=Path.GetFileNameWithoutExtension(file);
            // Explicit embedded names take precedence over a potentially
            // misleading filename. Volume-bearing metadata remains distinct.
            var evidence=data.Title.Length>0||series.Length>0
                ? new[]{label,series}:new[]{name,clean};
            var names=evidence.Where(s=>!string.IsNullOrWhiteSpace(s)).Distinct().ToArray();
            if(conflict)warning="编号或页数冲突，按独立作品收录";
            if(stamp!=ArchiveStamp.Check(file))throw new UserError("文件仍在变化，写入完成后请重新打开。");
            return new(stamp,signature,pages.Length,label,author,data.Language,hint,conflict,names,warning);
        }
        catch(Exception e)when(e is InvalidDataException or IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {throw new UserError("压缩包损坏、加密或暂时无法读取，请检查文件和权限。",ErrorKind.Format);}
    }
}
