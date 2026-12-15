using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;

// Match the unaffected part of Explorer's painting, excluding shortcut badges.
internal sealed class DesktopIconFrame {
    readonly byte[] pixels;
    readonly int width,height;
    Point origin;
    internal DesktopIconFrame(byte[] pixels,int width,int height){
        this.pixels=pixels;this.width=width;this.height=height;
    }
    internal static DesktopIconFrame Capture(IntPtr list,int width,int height){
        return CaptureArea(list,new Rectangle(0,0,width,height));
    }
    internal static DesktopIconFrame CaptureArea(IntPtr list,Rectangle area){
        int width=area.Width,height=area.Height;
        if(width<=0||height<=0||area.X<0||area.Y<0||(long)area.Right*area.Bottom>36000000)return null;
        // Explorer resets the DC viewport in WM_PRINT. Render from (0,0) in
        // list coordinates but copy only the requested icon neighbourhood.
        using(var image=new Bitmap(area.Right,area.Bottom,PixelFormat.Format32bppRgb)){
            using(var graphics=Graphics.FromImage(image)){
                var dc=graphics.GetHdc();
                try{if(!Desktop.PrintWindow(list,dc,3))return null;}finally{graphics.ReleaseHdc(dc);}
            }
            var bits=image.LockBits(area,ImageLockMode.ReadOnly,PixelFormat.Format32bppRgb);
            try{return new DesktopIconFrame(Rgb32.Rows(bits,0,height),width,height){origin=area.Location};}
            finally{image.UnlockBits(bits);}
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
            int left=expected.X+dx-this.origin.X,top=expected.Y+dy-this.origin.Y;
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
                best=error;distance=dist;origin=new Point(left+this.origin.X,top+this.origin.Y);
            }
        }
        return best<=samples.Count*18L;
    }
}
