namespace NativeShelf.Mobile;

internal static partial class PairingQr
{
    internal static BitmapSource Draw(string text)
    {
        var cells=Modules(text);
        const int scale=8;
        int size=cells.GetLength(0),n=(size+8)*scale;
        byte[] pixels=new byte[n*n];
        for(int y=0;y<n;y++)for(int x=0;x<n;x++)
        {
            int col=x/scale-4,row=y/scale-4;
            pixels[y*n+x]=(byte)(col>=0&&row>=0&&col<size&&row<size&&cells[col,row]?0:255);
        }
        var image=BitmapSource.Create(n,n,96,96,PixelFormats.Gray8,null,pixels,n);
        image.Freeze();
        return image;
    }
}
