namespace NativeShelf.Mobile;

// Byte mode, error correction level L, mask 0. Encode locally. No pairing
// credential or private hostname is sent to an external QR service.
internal static partial class PairingQr
{
    static int Multiply(int a,int b)
    {
        int result=0;
        while(b>0)
        {
            if((b&1)!=0)result^=a;
            a=(a<<1)^((a&128)==0?0:0x11D);b>>=1;
        }
        return result;
    }
    static int[] Words(string text,int version)
    {
        var (capacity,parity,blocks)=version switch {3=>(55,15,1),5=>(108,26,1),_=>(274,18,4)};
        int start=version==10?2:1;
        int[] data=new int[capacity];
        data[0]=0x40;
        data[start-1]|=text.Length>>4;
        data[start]=text.Length<<4&255;
        for(int i=0;i<text.Length;i++)
        {
            data[i+start]|=text[i]>>4;
            data[i+start+1]=text[i]<<4&255;
        }
        int pad=text.Length+start+1;
        for(int i=pad;i<capacity;i++)data[i]=(i-pad)%2==0?0xEC:0x11;
        int[] divisor=[1];
        for(int i=0,root=1;i<parity;i++,root=Multiply(root,2))
        {
            int[] next=new int[divisor.Length+1];
            for(int j=0;j<divisor.Length;j++)
            {
                next[j]^=divisor[j];
                next[j+1]^=Multiply(root,divisor[j]);
            }
            divisor=next;
        }
        // V10-L has two 68-byte and two 69-byte data blocks. Interleave
        // shorter/longer data blocks first, followed by the parity blocks.
        var words=new int[capacity+blocks*parity];
        int offset=0;
        for(int block=0;block<blocks;block++)
        {
            int common=capacity/blocks,extra=blocks-capacity%blocks;
            int length=common+(block>=extra?1:0);
            int[] work=new int[length+parity];
            Array.Copy(data,offset,work,0,length);
            for(int i=0;i<length;i++)
            {
                words[i*blocks+block-(i>=common?extra:0)]=data[offset+i];
                int scale=work[i];
                for(int j=0;j<divisor.Length;j++)work[i+j]^=Multiply(divisor[j],scale);
            }
            for(int j=0;j<parity;j++)words[capacity+j*blocks+block]=work[length+j];
            offset+=length;
        }
        return words;
    }
    internal static string[] Rows(string url)
    {
        var cells=Modules(url);
        int size=cells.GetLength(0);
        var rows=new string[size];
        char[] row=new char[size];
        for(int y=0;y<size;y++)
        {
            for(int x=0;x<size;x++)row[x]=cells[x,y]?'1':'0';
            rows[y]=new string(row);
        }
        return rows;
    }
    internal static bool[,] Modules(string text)
    {
        if(text.Length>271||text.Any(c=>c>127))throw new ArgumentException(nameof(text));
        int version=text.Length<=53?3:text.Length<=106?5:10;
        int size=version*4+17;
        var data=Words(text,version);
        bool[,] grid=new bool[size,size],reserved=new bool[size,size];
        void Draw(int x,int y,bool dark)
        {
            if(x<0||x>=size||y<0||y>=size)return;
            grid[x,y]=dark;reserved[x,y]=true;
        }
        void Square(int cx,int cy,int radius)
        {
            for(int x=-radius;x<=radius;x++)for(int y=-radius;y<=radius;y++)
            {
                int d=Math.Max(Math.Abs(x),Math.Abs(y));
                Draw(cx+x,cy+y,radius==4?d is not (2 or 4):d!=1);
            }
        }
        for(int i=0;i<size;i++){Draw(6,i,i%2==0);Draw(i,6,i%2==0);}
        Square(3,3,4);Square(3,size-4,4);Square(size-4,3,4);Square(size-7,size-7,2);
        if(version==10)
        {
            Square(6,28,2);Square(28,6,2);Square(28,28,2);Square(28,50,2);Square(50,28,2);
            int remainder=version;
            for(int i=0;i<12;i++)remainder=(remainder<<1)^((remainder>>11)*0x1F25);
            int bits=(version<<12)|remainder;
            for(int i=0;i<18;i++)
            {
                bool dark=((bits>>i)&1)!=0;
                int a=size-11+i%3,b=i/3;
                Draw(a,b,dark);Draw(b,a,dark);
            }
        }
        // Level L, mask 0, including BCH and the XOR mask.
        bool Bit(int i)=>(0x77c4&(1<<i))!=0;
        for(int i=0;i<=5;i++)Draw(8,i,Bit(i));
        Draw(8,7,Bit(6));Draw(8,8,Bit(7));Draw(7,8,Bit(8));
        for(int i=9;i<15;i++)Draw(14-i,8,Bit(i));
        for(int i=0;i<8;i++)Draw(size-1-i,8,Bit(i));
        for(int i=8;i<15;i++)Draw(8,size-15+i,Bit(i));
        Draw(8,size-8,true);
        int index=0;bool up=true;
        for(int right=size-1;right>0;right-=2)
        {
            if(right==6)right--;
            for(int row=0;row<size;row++)for(int dx=0;dx<2;dx++)
            {
                int x=right-dx,y=up?size-1-row:row;
                if(reserved[x,y])continue;
                bool dark=index<data.Length*8 && ((data[index/8]>>(7-index%8))&1)!=0;
                grid[x,y]=dark^((x+y)%2==0);
                index++;
            }
            up=!up;
        }
        return grid;
    }
}
