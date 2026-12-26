using System.Security.Cryptography;
using System.Text;
using System.IO.Compression;

namespace NativeShelf.Mobile;

// The entire module graph shares a content-based address. A deployment with
// the same executable version but changed mobile code still gets a new URL.
internal sealed class WebAssets
{
    internal readonly record struct Asset(byte[] Bytes,string Type,string Tag,bool Immutable,byte[]? Gzip,byte[]? Brotli);
    readonly Dictionary<string,Asset> files=new(StringComparer.Ordinal);
    internal string Build { get; }
    internal bool TryGet(string path,out Asset value)=>files.TryGetValue(path,out value);
    internal WebAssets(Dictionary<string,(byte[] Bytes,string Type)> source)
    {
        using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach(var (path,item) in source.OrderBy(x=>x.Key,StringComparer.Ordinal))
        {
            hash.AppendData(Encoding.UTF8.GetBytes(path));
            hash.AppendData(SHA256.HashData(item.Bytes));
        }
        Build=Convert.ToHexString(hash.GetHashAndReset())[..20];
        string prefix="/static/"+Build;
        void Add(string path,byte[] data,string type)
        {
            var tag="\""+Convert.ToHexString(SHA256.HashData(data))[..24]+"\"";
            byte[]? gzip=null,brotli=null;
            // Only the fixed, non-personal program resources are compressed.
            if(data.Length>768&&type!="image/png")
            {
                using var buffer=new MemoryStream();
                using(var writer=new GZipStream(buffer,CompressionLevel.Optimal,true))writer.Write(data);
                if(buffer.Length<data.Length)gzip=buffer.ToArray();
                buffer.SetLength(0);
                using(var writer=new BrotliStream(buffer,CompressionLevel.Optimal,true))writer.Write(data);
                if(buffer.Length<data.Length)brotli=buffer.ToArray();
            }
            files[path]=new(data,type,tag,false,gzip,brotli);
        }
        foreach(var (path,(data,type)) in source)
        {
            if(path is "/" or "/index.html" or "/sw.js")continue;
            Add(path,data,type);
            if(path.EndsWith(".js")||path.EndsWith(".css"))files[prefix+path]=files[path] with {Immutable=true};
        }
        var template=source["/index.html"];
        string html=Encoding.UTF8.GetString(template.Bytes).Replace("__BUILD__",Build);
        foreach(string file in files.Keys.Where(k=>k.StartsWith(prefix+"/",StringComparison.Ordinal)))
        {
            string path=file[prefix.Length..];
            html=html.Replace("\""+path+"\"","\""+file+"\"");
        }
        Add("/",Encoding.UTF8.GetBytes(html),template.Type);
        files["/index.html"]=files["/"];
        var worker=source["/sw.js"];
        string[] precache=[..files.Where(x=>x.Value.Immutable||x.Key is "/" or "/apple-touch-icon.png" or "/mark-light.png" or "/mark-dark.png" or "/link.svg" or "/app.webmanifest")
            .Select(x=>x.Key).Order(StringComparer.Ordinal)];
        string script=Encoding.UTF8.GetString(worker.Bytes).Replace("__BUILD__",Build)
            .Replace("/*precached*/[]",JsonSerializer.Serialize(precache));
        Add("/sw.js",Encoding.UTF8.GetBytes(script),worker.Type);
    }
}
