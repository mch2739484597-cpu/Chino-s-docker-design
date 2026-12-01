using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Media;

internal static class WallpaperTint {
    [StructLayout(LayoutKind.Sequential)]struct XY{public int X,Y;}
    [DllImport("user32.dll")]static extern IntPtr WindowFromPoint(XY point);
    [DllImport("user32.dll")]static extern IntPtr GetAncestor(IntPtr w,int flags);
    [DllImport("user32.dll")]static extern IntPtr GetDC(IntPtr w);
    [DllImport("user32.dll")]static extern int ReleaseDC(IntPtr w,IntPtr dc);
    [DllImport("gdi32.dll")]static extern uint GetPixel(IntPtr dc,int x,int y);
    static string Class(IntPtr w){var s=new StringBuilder(80);Desktop.GetClassName(w,s,s.Capacity);return s.ToString();}
    static Color? lastVisible,fileTint;
    static DateTime fileStamp,visibleStamp;
    static readonly string wallpaperPath=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),@"Microsoft\Windows\Themes\TranscodedWallpaper");
    static DateTime WallpaperStamp(){
        try{return File.GetLastWriteTimeUtc(wallpaperPath);}
        catch(IOException){return DateTime.MinValue;}catch(UnauthorizedAccessException){return DateTime.MinValue;}catch(System.Security.SecurityException){return DateTime.MinValue;}
    }
    static Color Dominant(List<System.Drawing.Color> colors){
        var group=colors.GroupBy(c=>c.GetSaturation()<.14?-1:(int)(c.GetHue()/30)).OrderByDescending(g=>g.Count()).First();
        return Color.FromRgb((byte)group.Average(c=>(int)c.R),(byte)group.Average(c=>(int)c.G),(byte)group.Average(c=>(int)c.B));
    }
    static Color? BehindWindows(){
        var stamp=WallpaperStamp();
        if(lastVisible.HasValue && (stamp==visibleStamp||stamp==DateTime.MinValue))return lastVisible;
        try{
            if(stamp!=fileStamp){
                using(var stream=new FileStream(wallpaperPath,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
                using(var image=System.Drawing.Image.FromStream(stream))
                using(var thumb=new System.Drawing.Bitmap(image,16,10)){
                    var samples=new List<System.Drawing.Color>();
                    for(int y=0;y<thumb.Height;y++)for(int x=0;x<thumb.Width;x++)samples.Add(thumb.GetPixel(x,y));
                    fileTint=Dominant(samples);fileStamp=stamp;
                }
            }
        }catch(IOException){}catch(UnauthorizedAccessException){}catch(ArgumentException){}catch(OutOfMemoryException){}catch(ExternalException){}
        return stamp==fileStamp?fileTint??lastVisible:lastVisible??fileTint;
    }
    internal static Color? Sample(){
        var area=System.Windows.Forms.Screen.PrimaryScreen.Bounds;
        var colors=new List<System.Drawing.Color>();var dc=GetDC(IntPtr.Zero);if(dc==IntPtr.Zero)return BehindWindows();
        try{for(int y=1;y<=4;y++)for(int x=1;x<=8;x++){
            var p=new XY{X=area.Left+area.Width*x/9,Y=area.Top+area.Height*y/5};
            string cls=Class(GetAncestor(WindowFromPoint(p),2));
            if(cls!="Progman"&&cls!="WorkerW")continue;
            uint c=GetPixel(dc,p.X,p.Y);if(c==0xffffffff)continue;
            colors.Add(System.Drawing.Color.FromArgb((byte)c,(byte)(c>>8),(byte)(c>>16)));
        }}finally{ReleaseDC(IntPtr.Zero,dc);}
        if(colors.Count<4)return BehindWindows();
        visibleStamp=WallpaperStamp();return lastVisible=Dominant(colors);
    }
    internal static Color Mix(Color a,Color b,double t,byte alpha){return Color.FromArgb(alpha,(byte)(a.R+(b.R-a.R)*t),(byte)(a.G+(b.G-a.G)*t),(byte)(a.B+(b.B-a.B)*t));}
}
