using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

internal static class BottomStatusContrast {
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]
    static extern bool SystemParametersInfo(uint action,uint size,StringBuilder path,uint flags);

    static string WindowClass(IntPtr h){
        var name=new StringBuilder(96);
        Desktop.GetClassName(h,name,name.Capacity);
        return name.ToString();
    }
    static bool DesktopClass(string name){return name=="Progman"||name=="WorkerW";}
    static readonly int processId=Process.GetCurrentProcess().Id;

    internal static bool UseWindowBackdrop(IntPtr foreground,Screen monitor){
        if(foreground==IntPtr.Zero||Desktop.IsIconic(foreground)||!Desktop.IsWindowVisible(foreground)||
            Screen.FromHandle(foreground).DeviceName!=monitor.DeviceName)return false;
        string name=WindowClass(foreground);
        if(DesktopClass(name)||name.StartsWith("Shell_",StringComparison.Ordinal)||
            name=="TopLevelWindowForOverflowXamlIsland")return false;
        if(Desktop.IsZoomed(foreground))return true;
        var frame=WindowFrame.DisplayBounds(foreground);
        var area=monitor.WorkingArea;
        int tolerance=(int)Math.Ceiling(8*Desktop.WindowDpi(foreground)/96.0);
        if(frame.Contains(area))return true;
        // Snap layouts can leave a small gutter on every side. An ordinary
        // restored window can cross the shelf without filling a snapped zone.
        if(Math.Abs(frame.Bottom-area.Bottom)>tolerance||frame.Width<area.Width/6)return false;
        if(Math.Abs(frame.Top-area.Top)<=tolerance)return true;
        bool halfHeight=Math.Abs(frame.Height-area.Height/2)<=2*tolerance;
        bool side=Math.Abs(frame.Left-area.Left)<=tolerance||Math.Abs(frame.Right-area.Right)<=tolerance;
        bool third=Math.Abs(frame.Width-area.Width/3)<=2*tolerance;
        return halfHeight&&(side||third);
    }

    static readonly double[] linear=Enumerable.Range(0,256).Select(Linear).ToArray();
    static double Linear(int value){
        double s=value/255.0;
        return s<=.04045?s/12.92:Math.Pow((s+.055)/1.055,2.4);
    }
    internal static double Luminance(Color c){return .2126*linear[c.R]+.7152*linear[c.G]+.0722*linear[c.B];}
    internal static bool DarkInk(double luminance,bool? previous){
        // Keep the current ink while both choices still reach 4.5:1 contrast.
        if(previous.HasValue&&luminance>=.175&&luminance<=1.05/4.5-.05)return previous.Value;
        return luminance>Math.Sqrt(.0525)-.05;
    }

    internal struct MergedTone {
        internal bool Dark;
        internal Color Surface;
    }

    // The merged shelf is a transparent layer over the *current* scene, even
    // over restored windows. Read only its status strip, never the wallpaper.
    internal static MergedTone[] SampleMerged(Rectangle[] cells,Rectangle shelf,Rectangle screen,bool[] previous){
        if(cells.Length==0)return new MergedTone[0];
        var strip=Rectangle.Intersect(screen,Rectangle.FromLTRB(cells.Min(c=>c.Left),shelf.Top,
            cells.Max(c=>c.Right),shelf.Bottom));
        if(strip.Width<=0||strip.Height<8)return null;
        using(var image=new Bitmap(strip.Width,strip.Height)){
            using(var g=Graphics.FromImage(image))
                g.CopyFromScreen(strip.Location,Point.Empty,image.Size,CopyPixelOperation.SourceCopy);
            var result=new MergedTone[cells.Length];
            // On a 64 DIP shelf the central 44 DIP are occupied. Stay inside
            // the two glass margins, away from the rounded rim and the text.
            const int columns=9;
            var colors=new Color[columns*4];
            var light=new double[colors.Length];
            for(int i=0;i<cells.Length;i++){
                var cell=cells[i];
                for(int row=0;row<4;row++){
                    int inset=(int)Math.Round(shelf.Height*((row%2==0)?6.5:8.5)/64);
                    int y=(row<2?shelf.Top+inset:shelf.Bottom-1-inset)-strip.Top;
                    y=Math.Min(strip.Height-1,Math.Max(0,y));
                    for(int j=0;j<columns;j++){
                        int x=cell.Left+(j+2)*cell.Width/(columns+3)-strip.Left;
                        int k=row*columns+j;
                        colors[k]=image.GetPixel(Math.Min(strip.Width-1,Math.Max(0,x)),y);
                        light[k]=Luminance(colors[k]);
                    }
                }
                // Discard isolated bright or dark strokes, retaining the local
                // hue so the backing blends into the rest of the glass.
                Array.Sort(light,colors);
                int r=0,green=0,b=0,count=colors.Length/2;
                for(int j=count/2;j<count/2+count;j++){
                    r+=colors[j].R;green+=colors[j].G;b+=colors[j].B;
                }
                result[i]=MergedPalette(Color.FromArgb(r/count,green/count,b/count),previous[i]);
            }
            return result;
        }
    }

    internal static MergedTone MergedPalette(Color sample,bool previous){
        double l=Luminance(sample);
        // A little hysteresis prevents rapid flips on a scrolling midtone.
        // With a translucent wash, check even the least favorable pixel that
        // can show through it (black for dark ink, white for light ink).
        bool dark=l>.21||l>=.15&&previous;
        const int alpha=234;
        int end=dark?255:0,under=dark?0:255-alpha;
        Color surface=sample;
        for(int i=0;i<=16;i++){
            surface=Color.FromArgb(alpha,(sample.R*(16-i)+end*i)/16,
                (sample.G*(16-i)+end*i)/16,(sample.B*(16-i)+end*i)/16);
            double worst=Luminance(Color.FromArgb(under+alpha*surface.R/255,
                under+alpha*surface.G/255,under+alpha*surface.B/255));
            if(dark?worst>=.20:worst<=.16)break;
        }
        return new MergedTone{Dark=dark,Surface=surface};
    }

    // Look through our own transparent window to determine what occupies each
    // control's position. This also works when another screen has foreground
    // focus, or a small floating dialog sits over an otherwise snapped layout.
    static bool[] ExposedBackdrop(Point[] points,Rectangle strip,Screen monitor){
        var exposed=Enumerable.Repeat(true,points.Length).ToArray();
        var resolved=new bool[points.Length];
        int remaining=points.Length;
        Desktop.EnumWindows((h,unused)=>{
            int pid,cloaked;
            Desktop.Rect bounds;
            if(!Desktop.IsWindowVisible(h)||Desktop.IsIconic(h)||Desktop.GetWindowThreadProcessId(h,out pid)==0||
                pid==processId||!Desktop.GetWindowRect(h,out bounds)||
                !strip.IntersectsWith(Rectangle.FromLTRB(bounds.Left,bounds.Top,bounds.Right,bounds.Bottom)))return true;
            // A desktop pet or HUD may use a full-screen layered, click-through
            // HWND even though almost the entire surface is transparent.
            const int layeredClickThrough=0x00080000|0x00000020;
            if((Desktop.GetWindowLong(h,-20)&layeredClickThrough)==layeredClickThrough)return true;
            var frame=WindowFrame.DisplayBounds(h);
            if(!frame.IntersectsWith(strip)||Desktop.DwmGetWindowAttribute(h,14,out cloaked,4)==0&&cloaked!=0)return true;
            bool desktopOrTile=DesktopClass(WindowClass(h))||UseWindowBackdrop(h,monitor);
            for(int i=0;i<points.Length;i++){
                if(resolved[i]||!frame.Contains(points[i]))continue;
                exposed[i]=desktopOrTile;resolved[i]=true;remaining--;
            }
            return remaining>0;
        },IntPtr.Zero);
        return exposed;
    }

    // Only the short strip under the status controls is read. Two rows in the
    // glass padding avoid glyphs, their hover transforms and the refracting rim.
    internal static double[] Sample(Point[] centers,Rectangle shelf,Screen monitor,bool windowBackdrop){
        if(centers.Length==0)return new double[0];
        Rectangle screen=monitor.Bounds;
        int radius=Math.Max(2,shelf.Height/10);
        var strip=Rectangle.Intersect(screen,Rectangle.FromLTRB(centers.Min(p=>p.X)-radius,shelf.Top,
            centers.Max(p=>p.X)+radius+1,shelf.Bottom));
        if(strip.Width<=0||strip.Height<=0)return null;
        var exposed=windowBackdrop?null:ExposedBackdrop(centers,strip,monitor);
        using(var image=new Bitmap(strip.Width,strip.Height)){
            using(var g=Graphics.FromImage(image))
                g.CopyFromScreen(strip.Location,Point.Empty,image.Size,CopyPixelOperation.SourceCopy);
            var result=new double[centers.Length];
            var samples=new double[6];
            Color background=SystemColors.Desktop;
            bool wallpaperReady=false;
            for(int i=0;i<centers.Length;i++){
                int x=centers[i].X;
                bool live=windowBackdrop||exposed[i];
                if(!live&&!wallpaperReady){RefreshWallpaper();wallpaperReady=true;}
                for(int n=0;n<samples.Length;n++){
                    int px=Math.Min(strip.Right-1,Math.Max(strip.Left,x+((n%3)-1)*radius));
                    int py=n<3?shelf.Top+shelf.Height/6:shelf.Bottom-1-shelf.Height/6;
                    py=Math.Min(strip.Bottom-1,Math.Max(strip.Top,py));
                    Color color;
                    if(live)color=image.GetPixel(px-strip.Left,py-strip.Top);
                    else color=WallpaperPixel(px,py,monitor.Bounds,background);
                    samples[n]=Luminance(color);
                }
                Array.Sort(samples);
                result[i]=(samples[2]+samples[3])*.5;
            }
            return result;
        }
    }

    // If an ordinary window covers the sampling point, use the wallpaper at
    // that location. Cache a small decoded image and preserve its native aspect.
    static DateTime nextWallpaperCheck,wallpaperStamp;
    static string wallpaperPath,style;
    static bool tile;
    static Size sourceSize;
    static Bitmap thumbnail;
    static void RefreshWallpaper(){
        var now=DateTime.UtcNow;
        if(now<nextWallpaperCheck)return;
        nextWallpaperCheck=now.AddSeconds(2);
        var path=new StringBuilder(32768);
        SystemParametersInfo(0x73,(uint)path.Capacity,path,0);
        try{LoadWallpaper(path.ToString());}
        catch(IOException){}catch(UnauthorizedAccessException){}catch(System.Security.SecurityException){}
        catch(ExternalException){}catch(ArgumentException){}catch(OutOfMemoryException){}
    }
    static void LoadWallpaper(string file){
        using(var key=Registry.CurrentUser.OpenSubKey(@"Control Panel\Desktop")){
            style=key==null?"10":Convert.ToString(key.GetValue("WallpaperStyle","10"));
            tile=key!=null&&Convert.ToString(key.GetValue("TileWallpaper","0"))=="1";
        }
        if(file.Length!=0&&!File.Exists(file))file=Path.Combine(Environment.GetFolderPath(
            Environment.SpecialFolder.ApplicationData),@"Microsoft\Windows\Themes\TranscodedWallpaper");
        DateTime stamp=file.Length==0?DateTime.MinValue:File.GetLastWriteTimeUtc(file);
        if(file==wallpaperPath&&stamp==wallpaperStamp)return;
        Bitmap updated=null;
        if(File.Exists(file)){
            using(var stream=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
            using(var source=Image.FromStream(stream)){
                double scale=Math.Min(1,640.0/Math.Max(source.Width,source.Height));
                updated=new Bitmap(source,Math.Max(1,(int)(source.Width*scale)),Math.Max(1,(int)(source.Height*scale)));
                sourceSize=source.Size;
            }
        }
        if(thumbnail!=null)thumbnail.Dispose();
        thumbnail=updated;wallpaperPath=file;wallpaperStamp=stamp;
    }
    static Color WallpaperPixel(int x,int y,Rectangle area,Color background){
        if(thumbnail==null)return background;
        if(style=="22")area=SystemInformation.VirtualScreen;
        double u,v;
        if(tile){
            u=((x-area.Left)%sourceSize.Width)/(double)sourceSize.Width;
            v=((y-area.Top)%sourceSize.Height)/(double)sourceSize.Height;
        }else{
            double sx=area.Width/(double)sourceSize.Width,sy=area.Height/(double)sourceSize.Height;
            double scale=style=="6"?Math.Min(sx,sy):style=="0"?1:Math.Max(sx,sy);
            double w=style=="2"?area.Width:sourceSize.Width*scale;
            double h=style=="2"?area.Height:sourceSize.Height*scale;
            u=(x-area.Left-(area.Width-w)/2)/w;
            v=(y-area.Top-(area.Height-h)/2)/h;
        }
        if(u<0||u>=1||v<0||v>=1)return background;
        return thumbnail.GetPixel((int)(u*thumbnail.Width),(int)(v*thumbnail.Height));
    }
}
