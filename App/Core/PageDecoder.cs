using System.Buffers.Binary;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace NativeShelf.Core;

// The caller has already identified the input, bounded the pixel count and
// computed the reader's output dimensions. Keep complex formats on the
// original path, including animation, transparency and colour metadata.
internal static class PageDecoder
{
    internal enum Route : uint { Original, RgbPng, WebP, Windows }

    internal static Route Select(ReadOnlySpan<byte> data,int srcWidth,int srcHeight,int w,int h)
    {
        if(data.Length is < 33 or > 64*1024*1024 || w is < 1 or > 3600 || h is < 1 or > 6400
            || (long)w*h<1_000_000)return Route.Original;
        // WIC's scaled JPEG output differs visibly around high-contrast
        // edges. All resizing stays on the existing ImageSharp path.
        if(w!=srcWidth || h!=srcHeight)return Route.Original;
        if(data[0]==0xff && data[1]==0xd8)
            return PlainJpeg(data,srcWidth,srcHeight)?Route.Windows:Route.Original;
        if(data.StartsWith("RIFF"u8) && BinaryPrimitives.ReadUInt32LittleEndian(data[4..])==data.Length-8
            && data[8..12].SequenceEqual("WEBP"u8)
            && (data[12..16].SequenceEqual("VP8 "u8) || data[12..16].SequenceEqual("VP8L"u8)))
            return Route.WebP;

        ReadOnlySpan<byte> pngHeader=[137,80,78,71,13,10,26,10,0,0,0,13,73,72,68,82];
        if(!data.StartsWith(pngHeader)
           || BinaryPrimitives.ReadUInt32BigEndian(data[16..])!=w
           || BinaryPrimitives.ReadUInt32BigEndian(data[20..])!=h
           || data[26]!=0 || data[27]!=0 || data[28]!=0)return Route.Original;
        Route route=(data[24],data[25]) switch
        {
            (8,2)=>Route.RgbPng,
            (1 or 2 or 4 or 8,0 or 3)=>Route.Windows,
            _=>Route.Original
        };
        if(route==Route.Original)return route;
        // Only plain, non-interlaced PNG. In particular tRNS on RGB or
        // indexed input would be lost if treated as an opaque image.
        for(int pos=33;pos<=data.Length-12;)
        {
            uint count=BinaryPrimitives.ReadUInt32BigEndian(data[pos..]);
            if(count>data.Length-pos-12)break;
            var chunk=data.Slice(pos+4,4);
            if(chunk.SequenceEqual("IDAT"u8))return route;
            if(!chunk.SequenceEqual("PLTE"u8) && !chunk.SequenceEqual("pHYs"u8))break;
            pos+=12+(int)count;
        }
        return Route.Original;
    }

    static bool PlainJpeg(ReadOnlySpan<byte> data,int w,int h)
    {
        bool frame=false;
        for(int pos=2;pos<data.Length-3;)
        {
            if(data[pos++]!=0xff)return false;
            byte marker=data[pos++];
            int size=BinaryPrimitives.ReadUInt16BigEndian(data[pos..]);
            if(size<2 || size>data.Length-pos)return false;
            switch(marker)
            {
                case 0xc0: case 0xc2:
                    if(frame || size<8 || data[pos+2]!=8 || data[pos+7] is not (1 or 3)
                        || BinaryPrimitives.ReadUInt16BigEndian(data[(pos+3)..])!=h
                        || BinaryPrimitives.ReadUInt16BigEndian(data[(pos+5)..])!=w)return false;
                    frame=true;
                    break;
                case 0xda: return frame;
                case 0xe0: case 0xdb: case 0xc4: case 0xdd: case 0xfe: break;
                default: return false;
            }
            pos+=size;
        }
        return false;
    }

    internal static BitmapSource? TryDecode(Route route,byte[] bytes,int w,int h)
    {
        if(route==Route.Original)return null;
        try
        {
            if(route==Route.Windows)
            {
                // BitmapImage retains StreamSource. Detach its backing bytes
                // after OnLoad so the LRU doesn't also hold compressed pages.
                using var stream=new ImageStream(bytes);
                var bitmap=new BitmapImage();
                bitmap.BeginInit();
                bitmap.CacheOption=BitmapCacheOption.OnLoad;
                bitmap.CreateOptions=BitmapCreateOptions.IgnoreColorProfile;
                bitmap.DecodePixelWidth=w;
                bitmap.DecodePixelHeight=h;
                bitmap.StreamSource=stream;
                bitmap.EndInit();
                if(bitmap.PixelWidth!=w || bitmap.PixelHeight!=h || !bitmap.CanFreeze)return null;
                bitmap.Freeze();
                return bitmap;
            }
            return DecodeNative(route,bytes,w,h);
        }
        catch(Exception e) when(e is not (OutOfMemoryException or OperationCanceledException))
        {
            // A missing codec, an unsupported file or a failed fast path must
            // not invalidate a good cached download. Let the normal reader try.
            return null;
        }
    }

    sealed class ImageStream(byte[] bytes) : Stream
    {
        MemoryStream? data=new(bytes,writable:false);
        MemoryStream Source=>data??throw new ObjectDisposedException(nameof(ImageStream));
        public override bool CanRead=>data!=null;
        public override bool CanSeek=>data!=null;
        public override bool CanWrite=>false;
        public override long Length=>Source.Length;
        public override long Position {get=>Source.Position;set=>Source.Position=value;}
        public override int Read(byte[] buffer,int offset,int count)=>Source.Read(buffer,offset,count);
        public override int Read(Span<byte> buffer)=>Source.Read(buffer);
        public override long Seek(long offset,SeekOrigin origin)=>Source.Seek(offset,origin);
        public override void Flush() { }
        public override void SetLength(long value)=>throw new NotSupportedException();
        public override void Write(byte[] buffer,int offset,int count)=>throw new NotSupportedException();
        protected override void Dispose(bool disposing)
        {
            if(disposing){data?.Dispose();data=null;}
            base.Dispose(disposing);
        }
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    delegate int DecodeBgra(Route format,nint bytes,nuint length,uint w,uint h,nint dest,nuint capacity);
    static readonly Lazy<DecodeBgra?> native=new(LoadNative);
    internal static bool NativeAvailable=>native.Value!=null;

    static DecodeBgra? LoadNative()
    {
        if(Environment.GetEnvironmentVariable("NHSHELF_DISABLE_NATIVE")=="1")return null;
        Assembly app=typeof(PageDecoder).Assembly;
        string? expected=app.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(a=>a.Key=="NHShelfPixelsSha256")?.Value;
        if(string.IsNullOrEmpty(expected))return null;
        nint module=0;
        try
        {
            string file=Path.Combine(AppContext.BaseDirectory,"nhshelf_pixels.dll");
            using var locked=File.Open(file,FileMode.Open,FileAccess.Read,FileShare.Read);
            if(!string.Equals(Convert.ToHexString(SHA256.HashData(locked)),expected,StringComparison.OrdinalIgnoreCase)
               || !NativeLibrary.TryLoad(file,app,DllImportSearchPath.System32,out module)
               || !NativeLibrary.TryGetExport(module,"nhshelf_decode_bgra_v1",out nint entry))return null;
            var decode=Marshal.GetDelegateForFunctionPointer<DecodeBgra>(entry);
            module=0; // Keep the library loaded while the process can call the delegate.
            return decode;
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or BadImageFormatException
            or DllNotFoundException or EntryPointNotFoundException or System.Security.SecurityException)
        {return null;}
        finally {if(module!=0)NativeLibrary.Free(module);}
    }

    static BitmapSource? DecodeNative(Route route,byte[] bytes,int w,int h)
    {
        if(native.Value is not { } decode)return null;
        var result=new WriteableBitmap(w,h,96,96,PixelFormats.Bgra32,null);
        result.Lock();
        try
        {
            int stride=checked(w*4);
            if(result.BackBuffer==0 || result.BackBufferStride!=stride)return null;
            GCHandle pin=GCHandle.Alloc(bytes,GCHandleType.Pinned);
            try
            {
                if(decode(route,pin.AddrOfPinnedObject(),(nuint)bytes.Length,(uint)w,(uint)h,
                    result.BackBuffer,(nuint)checked(stride*h))!=1)return null;
            }
            finally {pin.Free();}
            result.AddDirtyRect(new Int32Rect(0,0,w,h));
        }
        finally {result.Unlock();}
        result.Freeze();
        return result;
    }
}
