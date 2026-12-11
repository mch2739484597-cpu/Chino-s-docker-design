using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;

// The clear body transmits the live desktop. The curved rim refracts a narrow
// adjacent strip so the sampling surface never contains the Dock itself.
internal static class LiquidGlass {
    internal const double BodyOpacity=.115;
    internal static LinearGradientBrush BodyBrush(){
        var brush=new LinearGradientBrush{StartPoint=new System.Windows.Point(0,0),EndPoint=new System.Windows.Point(.12,1)};
        brush.GradientStops.Add(new GradientStop(System.Windows.Media.Color.FromArgb(35,233,239,253),0));
        brush.GradientStops.Add(new GradientStop(System.Windows.Media.Color.FromArgb(21,142,153,175),.2));
        brush.GradientStops.Add(new GradientStop(System.Windows.Media.Color.FromArgb(25,96,103,128),.78));
        brush.GradientStops.Add(new GradientStop(System.Windows.Media.Color.FromArgb(44,198,210,228),1));
        return brush;
    }
    internal static void TintBody(LinearGradientBrush brush,System.Windows.Media.Color tint){
        var stops=brush.GradientStops;
        stops[0].Color=WallpaperTint.Mix(tint,Colors.White,.40,stops[0].Color.A);
        stops[1].Color=WallpaperTint.Mix(tint,Colors.White,.20,stops[1].Color.A);
        stops[2].Color=WallpaperTint.Mix(tint,Colors.Black,.44,stops[2].Color.A);
        stops[3].Color=WallpaperTint.Mix(tint,Colors.White,.40,stops[3].Color.A);
    }
    internal static LinearGradientBrush RimBrush(){
        return new LinearGradientBrush(System.Windows.Media.Color.FromArgb(233,255,255,255),System.Windows.Media.Color.FromArgb(157,173,181,200),75);
    }
    internal sealed class RimBuffer {
        internal byte[] Strip=new byte[0],Pixels=new byte[0];
        internal int Width,Height;
    }
    internal static byte[] Sample(int left,int windowTop,int width,int height,RimBuffer buffer){
        int band=Math.Max(12,height/3);
        if(width<4||height<4||windowTop<band)return null;
        if(buffer.Strip.Length!=width*band*4)buffer.Strip=new byte[width*band*4];
        var source=buffer.Strip;
        using(var bitmap=new Bitmap(width,band,System.Drawing.Imaging.PixelFormat.Format32bppRgb)){
            using(var g=Graphics.FromImage(bitmap))
                g.CopyFromScreen(left,windowTop-band,0,0,bitmap.Size);
            var data=bitmap.LockBits(new Rectangle(0,0,width,band),ImageLockMode.ReadOnly,System.Drawing.Imaging.PixelFormat.Format32bppRgb);
            try{Marshal.Copy(data.Scan0,source,0,source.Length);}finally{bitmap.UnlockBits(data);}
        }
        if(buffer.Width!=width||buffer.Height!=height){
            buffer.Pixels=new byte[width*height*4];buffer.Width=width;buffer.Height=height;
        }
        var pixels=buffer.Pixels;
        double radius=height*.46,bevel=Math.Max(3,height*.12);
        for(int y=0;y<height;y++){
            // Along each straight section the entire row has the same normal and lighting.
            var middle=Surface(width/2,y,width,height,band,radius,bevel);
            for(int x=0;x<width;x++){
                var surface=x+.5>=radius&&x+.5<=width-radius?middle:Surface(x,y,width,height,band,radius,bevel);
                if(surface.Alpha<=0)continue;
                int u=(int)Math.Max(0,Math.Min(width-1,x+surface.Offset));
                int src=(surface.Row*width+u)*4,dst=(y*width+x)*4;
                for(int channel=0;channel<3;channel++)pixels[dst+channel]=(byte)Math.Min(255,source[src+channel]*surface.Transmit+surface.Highlight);
                pixels[dst+3]=(byte)(255*surface.Alpha);
            }
        }
        return pixels;
    }
    struct Refraction{internal double Alpha,Offset,Transmit,Highlight;internal int Row;}
    static Refraction Surface(int x,int y,int width,int height,int band,double radius,double bevel){
        // Signed distance and surface normal of a rounded rectangle.
        double dx=x+.5-Math.Max(radius,Math.Min(width-radius,x+.5));
        double dy=y+.5-Math.Max(radius,Math.Min(height-radius,y+.5));
        double length=Math.Sqrt(dx*dx+dy*dy);
        double depth=radius-length;
        if(depth<=-.5)return new Refraction();
        double nx=length>0?dx/length:0,ny=length>0?dy/length:0;
        double curve=Math.Max(0,1-Math.Max(0,depth)/bevel);
        double bend=Math.Sin(curve*Math.PI*.8);
        int v=(int)Math.Max(0,Math.Min(band-1,(1-(y+.5)/height)*(band-1)-ny*bend*band*.44));
        double light=Math.Max(0,-nx*.55-ny*.84);
        double glint=Math.Exp(-Math.Pow((depth-1.0)/1.25,2))*(.16+.77*light);
        double inner=Math.Exp(-Math.Pow((depth-bevel*.62)/(bevel*.31),2))*.19;
        double alpha=(BodyOpacity+.51*curve+.23*glint)*Math.Min(1,depth+.5);
        return new Refraction{Row=v,Offset=-nx*bend*height*.43,Alpha=alpha,
            Transmit=(1-inner)*(1-glint)*alpha,Highlight=255*glint*alpha};
    }
}
