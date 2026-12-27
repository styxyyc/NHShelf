using NativeShelf.Core;
using NativeShelf.UI;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.Formats.Png;
using SixLabors.ImageSharp.Formats.Webp;
using SixLabors.ImageSharp.PixelFormats;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Route = NativeShelf.Core.PageDecoder.Route;

namespace NativeChecks;

internal static partial class Program
{
    static void PixelChecks(bool native)
    {
        Check(PageDecoder.NativeAvailable==native,"native module matches the host or falls back as requested");
        const int w=1024,h=1024;
        using var source=new Image<Rgb24>(w,h,new Rgb24(200,90,20));
        source[0,0]=new Rgb24(9,67,207);
        source[w-1,h-1]=new Rgb24(70,101,90);
        byte[] Encode(IImageEncoder encoder)
        {
            using var output=new MemoryStream();
            source.Save(output,encoder);
            return output.ToArray();
        }
        static byte[] Read(BitmapSource map)
        {
            if(map.Format!=PixelFormats.Bgra32)map=new FormatConvertedBitmap(map,PixelFormats.Bgra32,null,0);
            var pixels=new byte[map.PixelWidth*map.PixelHeight*4];
            map.CopyPixels(pixels,map.PixelWidth*4,0);
            return pixels;
        }
        BitmapSource Decode(byte[] bytes,Route route)
        {
            var selected=PageDecoder.Select(bytes,w,h,w,h);
            Check(selected==route,$"identified {route} (got {selected})");
            var page=Task.Run(()=>Pictures.Decode(bytes,2800)).GetAwaiter().GetResult();
            GC.Collect(); GC.WaitForPendingFinalizers();
            Check(page.IsFrozen && page.PixelWidth==w && page.PixelHeight==h,"frozen page can cross threads after GC");
            Check(route switch
            {
                Route.Windows=>page is BitmapImage,
                Route.WebP or Route.RgbPng=>native==(page is WriteableBitmap),
                _=>page is not (BitmapImage or WriteableBitmap)
            },$"expected bitmap implementation for {route} ({page.GetType().Name})");
            return page;
        }
        var png=Encode(new PngEncoder{ColorType=PngColorType.Rgb,BitDepth=PngBitDepth.Bit8,SkipMetadata=true});
        var actual=Read(Decode(png,Route.RgbPng));
        var expected=new byte[w*h*4];
        using(var reference=Image.Load<Bgra32>(png))reference.CopyPixelDataTo(expected);
        Check(actual.SequenceEqual(expected),"all opaque PNG pixels and alpha agree with ImageSharp");
        Check(PageDecoder.TryDecode(Route.RgbPng,png,w-1,h)==null,"mismatched dimensions cannot escape a partial bitmap");
        Check(PageDecoder.TryDecode(Route.RgbPng,png[..(png.Length/2)],w,h)==null,"truncated PNG rejected before display");
        Check(PageDecoder.Select(png,w,h,720,720)==Route.Original,"small previews stay on the existing reader path");
        var complex=(byte[])png.Clone();
        foreach(var marker in new[]{"tRNS","iCCP","acTL","eXIf","gAMA"})
        {
            System.Text.Encoding.ASCII.GetBytes(marker).CopyTo(complex,37);
            Check(PageDecoder.Select(complex,w,h,w,h)==Route.Original,$"preserve {marker} behaviour");
        }
        var webp=Encode(new WebpEncoder{Quality=91,SkipMetadata=true});
        var colors=Read(Decode(webp,Route.WebP));
        int middle=colors.Length/2+256;
        Check(Math.Abs(colors[middle]-20)<6 && Math.Abs(colors[middle+1]-90)<6 &&
              Math.Abs(colors[middle+2]-200)<6 && colors[middle+3]==255,"opaque WebP channels");
        Check(PageDecoder.TryDecode(Route.WebP,webp[..(webp.Length/2)],w,h)==null,"truncated WebP rejected");
        var jpeg=Encode(new JpegEncoder{Quality=92,SkipMetadata=true});
        Check(PageDecoder.Select(jpeg,w,h,1000,1000)==Route.Original,
              "scaled JPEG uses the existing resampler even above the page threshold");
        colors=Read(Decode(jpeg,Route.Windows));
        Check(Math.Abs(colors[middle]-20)<6 && Math.Abs(colors[middle+2]-200)<6,"JPEG channel order");
        var tagged=new byte[]{255,216,255,225,0,2}.Concat(jpeg.Skip(2)).ToArray();
        Check(PageDecoder.Select(tagged,w,h,w,h)==Route.Original,"JPEG APP1 goes to the original reader");
        var gray=Encode(new PngEncoder{ColorType=PngColorType.Grayscale,BitDepth=PngBitDepth.Bit8,SkipMetadata=true});
        colors=Read(Decode(gray,Route.Windows));
        Check(colors[middle]==colors[middle+1] && colors[middle+1]==colors[middle+2],"grayscale remains neutral");
        using var alpha=new Image<Rgba32>(w,h,new Rgba32(8,23,17,49));
        using var stream=new MemoryStream();
        alpha.Save(stream,new PngEncoder{ColorType=PngColorType.RgbWithAlpha});
        colors=Read(Decode(stream.ToArray(),Route.Original));
        Check(colors[middle+3]==49,"transparent PNG preserves alpha");
        var deep=Encode(new PngEncoder{ColorType=PngColorType.Rgb,BitDepth=PngBitDepth.Bit16});
        Decode(deep,Route.Original);
        var interlaced=Encode(new PngEncoder{ColorType=PngColorType.Rgb,InterlaceMethod=PngInterlaceMode.Adam7});
        Decode(interlaced,Route.Original);
        var indexed=Encode(new PngEncoder{ColorType=PngColorType.Palette,BitDepth=PngBitDepth.Bit8,SkipMetadata=true});
        var palette=Read(Decode(indexed,Route.Windows));
        using(var reference=Image.Load<Bgra32>(indexed))reference.CopyPixelDataTo(expected);
        Check(palette.SequenceEqual(expected),"opaque palette pixels agree with the original decoder");
        var animated=(byte[])webp.Clone();
        "VP8X"u8.CopyTo(animated.AsSpan(12));
        Check(PageDecoder.Select(animated,w,h,w,h)==Route.Original,"extended WebP keeps the original animation path");
        Check(PageDecoder.Select(png,w,h,3601,6400)==Route.Original &&
              PageDecoder.Select(png,w,h,2800,6401)==Route.Original &&
              PageDecoder.Select(png.AsSpan(0,16),w,h,w,h)==Route.Original,
              "decoder rejects oversized destinations and short input");
        var loads=Enumerable.Range(0,3).Select(_=>Task.Run(()=>Pictures.Decode(png,2800))).ToArray();
        Task.WaitAll(loads);
        Check(loads.All(t=>t.Result.IsFrozen && Read(t.Result).SequenceEqual(actual)),
              "three independent decoders preserve every pixel without sharing a mutable bitmap");
        using var second=new Image<Rgb24>(w,h,new Rgb24(4,2,240));
        source.Frames.AddFrame(second.Frames.RootFrame);
        var gif=Encode(new SixLabors.ImageSharp.Formats.Gif.GifEncoder());
        colors=Read(Decode(gif,Route.Original));
        Check(colors[middle+2]>170 && colors[middle]<60,"animated GIF retains first-frame behaviour");
        Check(Shell.ReaderView.WarmDistances(2,true,false)==(1,2) &&
              Shell.ReaderView.WarmDistances(3,true,true)==(3,1) &&
              Shell.ReaderView.WarmDistances(3,false,false)==(3,3) &&
              Shell.ReaderView.WarmDistances(3,false,true)==(3,3) &&
              Shell.ReaderView.WarmDistances(0,true,true)==(0,0),
              "archive preloading follows direction, preserves off and leaves online limits symmetric");
    }
}
