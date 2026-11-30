using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

// The classic desktop view can inset the image within the shell item differently
// from Windows 11. Match the unaffected part of the actual Explorer painting.
internal sealed class DesktopIconFrame {
    [DllImport("user32.dll")]static extern bool PrintWindow(IntPtr window,IntPtr dc,uint flags);
    readonly byte[] pixels;
    readonly int width,height;
    internal DesktopIconFrame(byte[] pixels,int width,int height){
        this.pixels=pixels;this.width=width;this.height=height;
    }
    internal static DesktopIconFrame Capture(IntPtr list,int width,int height){
        if(width<=0||height<=0||(long)width*height>24000000)return null;
        using(var image=new Bitmap(width,height,PixelFormat.Format32bppRgb)){
            using(var graphics=Graphics.FromImage(image)){
                var dc=graphics.GetHdc();
                try{if(!PrintWindow(list,dc,3))return null;}finally{graphics.ReleaseHdc(dc);}
            }
            var bits=image.LockBits(new Rectangle(0,0,width,height),ImageLockMode.ReadOnly,PixelFormat.Format32bppRgb);
            try{
                var data=new byte[width*height*4];
                Marshal.Copy(bits.Scan0,data,0,data.Length);
                return new DesktopIconFrame(data,width,height);
            }finally{image.UnlockBits(bits);}
        }
    }
    internal bool Locate(byte[] icon,int size,int badge,Point expected,int radius,out Point origin){
        origin=expected;
        var samples=new List<int>();
        int stride=Math.Max(1,size/36);
        for(int y=0;y<size;y+=stride)for(int x=0;x<size;x+=stride){
            if(y>=size-badge&&(x<badge||x>=size-badge))continue;
            int i=(y*size+x)*4;
            if(icon[i+3]==255)samples.Add(i);
        }
        if(samples.Count<12)return false;
        long best=long.MaxValue;int distance=int.MaxValue;
        for(int dy=-radius;dy<=radius;dy++)for(int dx=-radius;dx<=radius;dx++){
            int left=expected.X+dx,top=expected.Y+dy;
            if(left<0||top<0||left+size>width||top+size>height)continue;
            int dist=dx*dx+dy*dy;
            long error=0;
            foreach(int i in samples){
                int j=((top+i/4/size)*width+left+i/4%size)*4;
                int delta=Math.Abs(pixels[j]-icon[i])+Math.Abs(pixels[j+1]-icon[i+1])+Math.Abs(pixels[j+2]-icon[i+2]);
                error+=Math.Min(180,delta);
                if(error>best)break;
            }
            if(error<best||(error==best&&dist<distance)){
                best=error;distance=dist;origin=new Point(left,top);
            }
        }
        return best<=samples.Count*18L;
    }
}
