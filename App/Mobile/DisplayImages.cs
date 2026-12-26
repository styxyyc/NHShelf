using SixLabors.ImageSharp.Formats;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.Processing;
using Picture = SixLabors.ImageSharp.Image;
using Pixel = SixLabors.ImageSharp.PixelFormats.Rgba32;

namespace NativeShelf.Mobile;

// Display representations only. Download, export and the device store always
// take the original-byte path, even when the reader is in data-saving mode.
internal static class DisplayImages
{
    static readonly SemaphoreSlim encoders=new(2);
    internal static async Task<(byte[] Bytes,string Type)> ForScreen(
        (byte[] Bytes,string Type) source,string? mode,bool preview,CancellationToken ct)
    {
        bool fast=mode=="fast";
        int threshold=preview?48:fast?90:300;
        if(!preview&&mode is not ("auto" or "fast")||source.Bytes.Length<=threshold*1024||
            source.Type is not ("image/jpeg" or "image/png" or "image/webp"))return source;
        await encoders.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var options=new DecoderOptions{MaxFrames=2};
            var info=Picture.Identify(options,source.Bytes);
            long pixels=(long)info.Width*info.Height;
            // Do not downscale a very long strip into an unreadable thumbnail,
            // nor allocate an unbounded decoded bitmap for an external file.
            if(pixels>24_000_000||info.Width<=0||info.Height<=0||
                !preview&&Math.Max(info.Height,info.Width)>3L*Math.Min(info.Width,info.Height))return source;
            int edge=preview?520:fast?1480:2200;
            // Avoid a full decode and JPEG re-encode for an already screen-sized page.
            if(!preview&&!fast&&Math.Max(info.Height,info.Width)<=edge&&Math.Min(info.Height,info.Width)<=1360)
                return source;
            options=new DecoderOptions{MaxFrames=2,TargetSize=new(edge,edge)};
            ct.ThrowIfCancellationRequested();
            using var image=Picture.Load<Pixel>(options,source.Bytes);
            if(image.Frames.Count!=1)return source;
            image.Mutate(x=>x.AutoOrient());
            int width=preview?400:fast?960:1360;
            var bounds=image.Width>image.Height?new SixLabors.ImageSharp.Size(edge,width):new(width,edge);
            if(image.Width>bounds.Width||image.Height>bounds.Height)
                image.Mutate(x=>x.Resize(new ResizeOptions{Mode=SixLabors.ImageSharp.Processing.ResizeMode.Max,Size=bounds,Sampler=KnownResamplers.Bicubic}));
            ct.ThrowIfCancellationRequested();
            if(source.Type!="image/jpeg")image.Mutate(x=>x.BackgroundColor(SixLabors.ImageSharp.Color.White));
            using var buffer=new MemoryStream();
            image.Save(buffer,new JpegEncoder{Quality=preview?78:fast?76:86,SkipMetadata=true});
            ct.ThrowIfCancellationRequested();
            return buffer.Length*10L<source.Bytes.Length*9L?(buffer.ToArray(),"image/jpeg"):source;
        }
        catch(Exception ex)when(ex is NotSupportedException or SixLabors.ImageSharp.InvalidImageContentException or
            SixLabors.ImageSharp.UnknownImageFormatException or ArgumentException or OverflowException)
        {
            // Let the browser handle formats and variants the converter can't read.
            return source;
        }
        finally{encoders.Release();}
    }
}
