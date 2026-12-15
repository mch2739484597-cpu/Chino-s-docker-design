using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;

// Copy BGRX rows without assuming a locked crop fills its native scan line.
internal static class Rgb32 {
    internal static byte[] Read(Bitmap image){
        var bits=image.LockBits(new Rectangle(Point.Empty,image.Size),ImageLockMode.ReadOnly,System.Drawing.Imaging.PixelFormat.Format32bppRgb);
        try{return Rows(bits,0,bits.Height);}finally{image.UnlockBits(bits);}
    }
    internal static byte[] Rows(BitmapData bits,int first,int count){
        if(first<0||count<0||first>bits.Height-count)throw new ArgumentOutOfRangeException();
        int pitch=checked(bits.Width*4);
        var pixels=new byte[checked(pitch*count)];
        var start=IntPtr.Add(bits.Scan0,checked(first*bits.Stride));
        if(bits.Stride==pitch)Marshal.Copy(start,pixels,0,pixels.Length);
        else for(int y=0;y<count;y++)Marshal.Copy(IntPtr.Add(start,y*bits.Stride),pixels,y*pitch,pitch);
        return pixels;
    }
}

internal sealed class WindowFrame {
    [DllImport("gdi32.dll")]static extern int SetStretchBltMode(IntPtr dc,int mode);
    [DllImport("gdi32.dll")]static extern bool StretchBlt(IntPtr dest,int dx,int dy,int dw,int dh,IntPtr source,int sx,int sy,int sw,int sh,uint rop);
    [DllImport("dwmapi.dll",EntryPoint="DwmGetWindowAttribute")]
    static extern int VisibleBounds(IntPtr h,int attribute,out Desktop.Rect bounds,int bytes);
    internal static IntPtr VisibleRootAt(Point point){return Desktop.GetAncestor(Desktop.WindowFromPoint(point),2);}
    readonly byte[] storage;
    readonly bool compressed;
    internal int StoredBytes {get{return storage.Length;}}
    internal byte[] Pixels {
        get{
            if(!compressed)return storage;
            var pixels=new byte[Texture.Width*Texture.Height*4];
            using(var source=new MemoryStream(storage,false))
            using(var deflate=new DeflateStream(source,CompressionMode.Decompress)){
                int read=0;
                while(read<pixels.Length){
                    int count=deflate.Read(pixels,read,pixels.Length-read);
                    if(count==0)throw new InvalidDataException("Incomplete window snapshot.");
                    read+=count;
                }
            }
            return pixels;
        }
    }
    internal readonly Rectangle Bounds;
    internal readonly Size Texture;
    readonly Rectangle displayAtCapture;
    internal readonly int CapturedAt=Environment.TickCount;
    internal readonly int ProcessId;
    internal readonly uint ThreadId;
    WindowFrame(byte[] pixels, Rectangle bounds,Size texture,int pid,uint tid,Rectangle? display=null,bool compressed=false) {
        displayAtCapture=display??System.Windows.Forms.Screen.FromRectangle(bounds).Bounds;
        storage=pixels;this.compressed=compressed;Bounds=bounds;Texture=texture; ProcessId=pid; ThreadId=tid;
    }
    internal WindowFrame Pack(){
        if(compressed||storage.Length<512*1024)return this;
        using(var output=new MemoryStream()){
            // Stop on noisy photos/video frames before a second full-size buffer
            // accumulates. Keep the original if compression cannot halve its size.
            using(var codec=new DeflateStream(output,CompressionLevel.Fastest,true)){
                for(int i=0;i<storage.Length;i+=65536){
                    codec.Write(storage,i,Math.Min(65536,storage.Length-i));
                    if(output.Length>=storage.Length/2)return this;
                }
            }
            if(output.Length>=storage.Length/2)return this;
            return new WindowFrame(output.ToArray(),Bounds,Texture,ProcessId,ThreadId,displayAtCapture,true);
        }
    }
    internal bool Valid(IntPtr h) {return SameWindow(h)&&Allowed(h);}
    internal bool SameWindow(IntPtr h) {
        int pid;uint tid=Desktop.GetWindowThreadProcessId(h,out pid);
        return tid==ThreadId && pid==ProcessId;
    }
    internal static bool Allowed(IntPtr h) {
        uint affinity;return !Desktop.GetWindowDisplayAffinity(h,out affinity)||affinity==0;
    }
    internal bool SameDisplayLayout(IntPtr h){
        return System.Windows.Forms.Screen.FromHandle(h).Bounds==displayAtCapture;
    }
    internal bool HasCurrentBounds(IntPtr h){
        var rect=DisplayBounds(h);
        return Bounds==Rectangle.Intersect(rect,System.Windows.Forms.Screen.FromHandle(h).Bounds);
    }
    internal BitmapSource Preview() {
        var source=BitmapSource.Create(Texture.Width,Texture.Height,96,96,PixelFormats.Bgr32,null,Pixels,Texture.Width*4);
        source.Freeze();return source;
    }
    internal WindowFrame Compact(){
        var source=Pixels;
        int width=Math.Min(360,Texture.Width),height=Math.Max(1,Texture.Height*width/Texture.Width);
        if(height>260){width=Math.Max(1,width*260/height);height=260;}
        var pixels=new byte[width*height*4];
        for(int y=0;y<height;y++)for(int x=0;x<width;x++){
            int from=((y*Texture.Height/height)*Texture.Width+x*Texture.Width/width)*4,to=(y*width+x)*4;
            pixels[to]=source[from];pixels[to+1]=source[from+1];pixels[to+2]=source[from+2];
        }
        return new WindowFrame(pixels,Bounds,new Size(width,height),ProcessId,ThreadId,displayAtCapture);
    }
    [StructLayout(LayoutKind.Sequential)]struct Placement{
        public int Size,Flags,Show;public System.Drawing.Point Min,Max;public Desktop.Rect Normal;
    }
    [DllImport("user32.dll")]static extern bool GetWindowPlacement(IntPtr h,ref Placement placement);
    internal static void RequestRestorePaint(IntPtr h){
        // Invalidate asynchronously. Never send a blocking paint or resize
        // another process while the restored client is behind the old scene.
        Desktop.RedrawWindow(h,IntPtr.Zero,IntPtr.Zero,0x0001|0x0080); // RDW_INVALIDATE | RDW_ALLCHILDREN
    }
    internal static bool RestoresMaximized(IntPtr h){
        var p=new Placement{Size=Marshal.SizeOf(typeof(Placement))};
        return GetWindowPlacement(h,ref p)&&(p.Flags&2)!=0;
    }
    internal static Rectangle DisplayBounds(IntPtr h) {
        if(!Desktop.IsIconic(h)){
            Desktop.Rect r;
            if(VisibleBounds(h,9,out r,16)==0&&r.Right>r.Left&&r.Bottom>r.Top)
                return DisplaySpace.WindowBounds(h,Rectangle.FromLTRB(r.Left,r.Top,r.Right,r.Bottom));
            if(!Desktop.GetWindowRect(h,out r))return Rectangle.Empty;
            return Rectangle.FromLTRB(r.Left,r.Top,r.Right,r.Bottom);
        }
        var p=new Placement{Size=Marshal.SizeOf(typeof(Placement))};
        if(!GetWindowPlacement(h,ref p))return Rectangle.Empty;
        var monitor=System.Windows.Forms.Screen.FromHandle(h);
        if((p.Flags&2)!=0)return monitor.WorkingArea;
        var bounds=Rectangle.FromLTRB(p.Normal.Left,p.Normal.Top,p.Normal.Right,p.Normal.Bottom);
        bounds.Offset(monitor.WorkingArea.Left-monitor.Bounds.Left,monitor.WorkingArea.Top-monitor.Bounds.Top);
        return bounds;
    }
    // GPU-backed apps often draw a caption and a few controls on a blank
    // surface before the first document frame. Sample well inside the client.
    // Test only expansion captures so a blank editor can still be minimized.
    static bool WaitingForContent(BitmapData bits){
        int different=0;
        int first=Marshal.ReadInt32(bits.Scan0,bits.Height/2*bits.Stride+bits.Width/2*4)&0xffffff;
        int r=first>>16,g=(first>>8)&255,b=first&255;
        if(Math.Max(r,Math.Max(g,b))-Math.Min(r,Math.Min(g,b))>14)return false;
        for(int y=4;y<=14;y++){
            int row=bits.Height*y/18*bits.Stride;
            for(int x=3;x<=21;x++){
                int p=Marshal.ReadInt32(bits.Scan0,row+bits.Width*x/24*4);
                if(Math.Abs((p&255)-b)+Math.Abs(((p>>8)&255)-g)+Math.Abs(((p>>16)&255)-r)>30&&++different>=3)
                    return false;
            }
        }
        return true;
    }
    internal static WindowFrame Capture(IntPtr h,WindowFrame previous=null,bool clientOnly=false,bool fullSize=false) {
        if(!Allowed(h)||Desktop.IsIconic(h)||!Desktop.IsWindowVisible(h)||Desktop.IsHungAppWindow(h))return null;
        int pid;uint tid=Desktop.GetWindowThreadProcessId(h,out pid);
        Desktop.Rect outer;
        if(!Desktop.GetWindowRect(h,out outer))return null;
        var window=Rectangle.FromLTRB(outer.Left,outer.Top,outer.Right,outer.Bottom);
        if(window.Width<24||window.Height<24||(long)window.Width*window.Height>18000000)return null;
        Rectangle crop=window;
        crop.Intersect(DisplayBounds(h));
        var display=System.Windows.Forms.Screen.FromHandle(h).Bounds;
        crop.Intersect(display);
        if(crop.Width<24||crop.Height<24)return null;
        using(var bitmap=new Bitmap(window.Width,window.Height,System.Drawing.Imaging.PixelFormat.Format32bppRgb)) {
            using(var graphics=Graphics.FromImage(bitmap)) {
                if(!clientOnly&&Desktop.GetForegroundWindow()==h){
                    // Read the already composed pixels. Asking a GPU-backed client to
                    // repaint into a printer DC can produce an empty white client area.
                    var localCrop=new Rectangle(crop.Left-window.Left,crop.Top-window.Top,crop.Width,crop.Height);
                    using(var region=new Region(localCrop)){
                        bool covered=false;
                        for(var above=Desktop.GetWindow(h,3);above!=IntPtr.Zero;above=Desktop.GetWindow(above,3)){
                            int cloak;Desktop.Rect r;
                            if(!Desktop.IsWindowVisible(above)||Desktop.IsIconic(above)||
                               (Desktop.DwmGetWindowAttribute(above,14,out cloak,4)==0 && cloak!=0)||
                               !Desktop.GetWindowRect(above,out r))continue;
                            var occlusion=Rectangle.Intersect(crop,Rectangle.FromLTRB(r.Left,r.Top,r.Right,r.Bottom));
                            if(occlusion.IsEmpty||occlusion.Width<=0||occlusion.Height<=0)continue;
                            occlusion.Offset(-window.Left,-window.Top);region.Exclude(occlusion);covered=true;
                        }
                        if(covered){
                            if(previous!=null&&previous.Bounds==crop&&previous.SameWindow(h)&&(!fullSize||previous.Texture==crop.Size)){
                                previous.Draw(graphics,localCrop);
                            }else {var dc=graphics.GetHdc();try{Desktop.PrintWindow(h,dc,2);}finally{graphics.ReleaseHdc(dc);}}
                        }
                        using(var matrix=new System.Drawing.Drawing2D.Matrix()){
                            foreach(var rect in region.GetRegionScans(matrix)){
                                var dest=Rectangle.Round(rect);graphics.CopyFromScreen(window.Left+dest.Left,window.Top+dest.Top,dest.Left,dest.Top,dest.Size);
                            }
                        }
                        if(Desktop.GetForegroundWindow()!=h||Desktop.IsIconic(h))return null;
                    }
                }else{
                    var dc=graphics.GetHdc();
                    try{if(!Desktop.PrintWindow(h,dc,2))return null;}finally{graphics.ReleaseHdc(dc);}
                }
            }
            if(!Allowed(h))return null;
            Desktop.Rect end;
            if(Desktop.IsIconic(h)||!Desktop.GetWindowRect(h,out end)||end.Left!=outer.Left||end.Top!=outer.Top||end.Right!=outer.Right||end.Bottom!=outer.Bottom)return null;
            var local=new Rectangle(crop.Left-window.Left,crop.Top-window.Top,crop.Width,crop.Height);
            double scale=fullSize?1:Math.Min(1,Math.Sqrt(800000.0/((long)crop.Width*crop.Height)));
            var texture=new Size(Math.Max(1,(int)(crop.Width*scale)),Math.Max(1,(int)(crop.Height*scale)));
            using(var reduced=scale<1?new Bitmap(texture.Width,texture.Height,System.Drawing.Imaging.PixelFormat.Format32bppRgb):null){
            var source=reduced??bitmap;
            if(reduced!=null){using(var g=Graphics.FromImage(reduced))g.DrawImage(bitmap,new Rectangle(Point.Empty,texture),local,GraphicsUnit.Pixel);local=new Rectangle(Point.Empty,texture);}
            var bits=source.LockBits(local,ImageLockMode.ReadOnly,System.Drawing.Imaging.PixelFormat.Format32bppRgb);
            try {
                if(clientOnly&&fullSize&&WaitingForContent(bits))return null;
                // Ignore blank capture buffers from minimized, protected or unpainted surfaces.
                // A blank client often has a fully drawn caption and shadow.
                // Validate the inside of the frame rather than its decorations.
                int changed=0, first=-1;
                for(int y=texture.Height/6;y<texture.Height*9/10&&changed<5;y+=Math.Max(1,texture.Height/48)){
                    for(int x=texture.Width/12;x<texture.Width*11/12;x+=Math.Max(1,texture.Width/64)){
                        int value=Marshal.ReadInt32(bits.Scan0,y*bits.Stride+x*4)&0xffffff;
                        if(first==-1)first=value;
                        if(Math.Abs((first&255)-(value&255))+Math.Abs(((first>>8)&255)-((value>>8)&255))+Math.Abs((first>>16)-(value>>16))>30)changed++;
                    }
                }
                if(changed<5){
                    int r=first>>16,g=(first>>8)&255,b=first&255;
                    if(Math.Max(r,Math.Max(g,b))<25||Math.Min(r,Math.Min(g,b))>232)return null;
                }
                return new WindowFrame(Rgb32.Rows(bits,0,texture.Height),crop,texture,pid,tid,display);
            } finally{source.UnlockBits(bits);}
            }
        }
    }
    // Read the foreground compositor surface directly when another process
    // cannot service WM_PRINT or a caption click has no cached frame.
    internal static WindowFrame CaptureVisible(IntPtr h,bool fullSize=false){
        if(!Allowed(h)||Desktop.IsIconic(h)||!Desktop.IsWindowVisible(h))return null;
        int pid;uint tid=Desktop.GetWindowThreadProcessId(h,out pid);
        var bounds=DisplayBounds(h);bounds.Intersect(System.Windows.Forms.Screen.FromHandle(h).Bounds);
        if(tid==0||bounds.Width<24||bounds.Height<24)return null;
        var middle=new Point(bounds.Left+bounds.Width/2,bounds.Top+bounds.Height/2);
        if(VisibleRootAt(middle)!=h)return null;
        long area=(long)bounds.Width*bounds.Height;
        if(area>18000000)return null;
        double ratio=fullSize?1:Math.Min(1,Math.Sqrt(420000.0/area));
        var size=new Size(Math.Max(1,(int)(bounds.Width*ratio)),Math.Max(1,(int)(bounds.Height*ratio)));
        using(var bitmap=new Bitmap(size.Width,size.Height,System.Drawing.Imaging.PixelFormat.Format32bppRgb)){
            using(var graphics=Graphics.FromImage(bitmap)){
                var dc=Desktop.GetDC(IntPtr.Zero);if(dc==IntPtr.Zero)return null;
                var dest=graphics.GetHdc();
                try{
                    SetStretchBltMode(dest,3);
                    if(!StretchBlt(dest,0,0,size.Width,size.Height,dc,bounds.X,bounds.Y,bounds.Width,bounds.Height,0xcc0020))return null;
                }finally{graphics.ReleaseHdc(dest);Desktop.ReleaseDC(IntPtr.Zero,dc);}
            }
            if(Desktop.IsIconic(h)||!Allowed(h)||VisibleRootAt(middle)!=h)return null;
            return new WindowFrame(Rgb32.Read(bitmap),bounds,size,pid,tid,System.Windows.Forms.Screen.FromHandle(h).Bounds);
        }
    }
    internal void Draw(Graphics graphics,Rectangle target){
        var data=GCHandle.Alloc(Pixels,GCHandleType.Pinned);
        try{using(var img=new Bitmap(Texture.Width,Texture.Height,Texture.Width*4,System.Drawing.Imaging.PixelFormat.Format32bppRgb,data.AddrOfPinnedObject()))
            graphics.DrawImage(img,target,0,0,Texture.Width,Texture.Height,GraphicsUnit.Pixel);}
        finally{data.Free();}
    }
}
