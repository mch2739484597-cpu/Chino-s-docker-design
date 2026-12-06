using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Threading;

// Some composited edit fields draw their insertion bar without publishing an
// accessibility caret. Compare vertical strip averages only during a verified tap.
internal static class TabletInsertionBar {
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr w);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr w,IntPtr dc);
    [DllImport("gdi32.dll")] static extern int SetStretchBltMode(IntPtr dc,int mode);
    [DllImport("gdi32.dll")] static extern bool StretchBlt(IntPtr dst,int x,int y,int w,int h,IntPtr src,int sx,int sy,int sw,int sh,uint op);
    [DllImport("user32.dll")] static extern IntPtr WindowFromPhysicalPoint(Point point);
    [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr hwnd,int flags);
    [DllImport("user32.dll")] static extern uint GetCaretBlinkTime();
    static bool Owns(IntPtr hwnd,Point point){return GetAncestor(WindowFromPhysicalPoint(point),2)==hwnd;}

    static int[] Strips(Rectangle band,int rows){
        using(var bitmap=new Bitmap(band.Width,rows,PixelFormat.Format32bppRgb)){
            using(var g=Graphics.FromImage(bitmap)){
                var src=GetDC(IntPtr.Zero);if(src==IntPtr.Zero)return null;
                try{
                    var dst=g.GetHdc();
                    try{
                        SetStretchBltMode(dst,4);
                        if(!StretchBlt(dst,0,0,band.Width,rows,src,band.Left,band.Top,band.Width,band.Height,0xcc0020))return null;
                    }finally{g.ReleaseHdc(dst);}
                }finally{ReleaseDC(IntPtr.Zero,src);}
            }
            var values=new int[band.Width*rows];
            var data=bitmap.LockBits(new Rectangle(0,0,band.Width,rows),ImageLockMode.ReadOnly,PixelFormat.Format32bppRgb);
            try{Marshal.Copy(data.Scan0,values,0,values.Length);}finally{bitmap.UnlockBits(data);}
            for(int i=0;i<values.Length;i++){
                int v=values[i];values[i]=(((v>>16)&255)*3+((v>>8)&255)*6+(v&255))/10;
            }
            return values;
        }
    }
    static bool Connected(int[] plane,int width,Point tap,int x,int y){
        int background=plane[y*width+x];
        int steps=Math.Max(1,Math.Max(Math.Abs(x-tap.X),Math.Abs(y-tap.Y)));
        for(int i=0;i<=steps;i++){
            int xx=tap.X+(x-tap.X)*i/steps,yy=tap.Y+(y-tap.Y)*i/steps;
            if(Math.Abs(plane[yy*width+xx]-background)>20)return false;
        }
        return true;
    }
    // Placeholder text can interrupt the horizontal line between a tap and the
    // insertion bar. Check both margins of the same text line for a shared field.
    static bool SameTextLine(int[] plane,int width,int rows,Point tap,int x,int y,int height){
        if(tap.Y<y-1||tap.Y>y+height||y<1||y+height>=rows)return false;
        int background=plane[(y+height/2)*width+x];
        for(int column=Math.Min(tap.X,x);column<=Math.Max(tap.X,x);column++){
            if(Math.Abs(plane[(y-1)*width+column]-background)>20||
               Math.Abs(plane[(y+height)*width+column]-background)>20)return false;
        }
        return true;
    }
    static Rectangle ChangedBar(int[] a,int[] b,int width,int rows,int step,int maxWidth,Point tap){
        for(int y=1;y<rows-2;y++)for(int x=2;x<width-maxWidth-2;x++){
            int i=y*width+x,delta=a[i]-b[i];
            if(Math.Abs(delta)<45||Math.Abs(a[i-1]-b[i-1])>16)continue;
            int w=1;
            while(w<=maxWidth&&Math.Abs(a[i+w]-b[i+w])>28)w++;
            if(w>maxWidth)continue;
            int h=0;
            while(y+h<rows){
                int j=i+h*width;
                if(Math.Sign(delta)*(a[j]-b[j])<32||Math.Abs(a[j-1]-b[j-1])>16||Math.Abs(a[j+w]-b[j+w])>16)break;
                h++;
            }
            if(h<2||h>8)continue;
            int mid=i+(h/2)*width;
            var plain=Math.Abs(a[mid]-a[mid-1])<Math.Abs(b[mid]-b[mid-1])?a:b;
            if(Math.Abs(plain[mid]-plain[mid-1])<14&&Math.Abs(plain[mid]-plain[mid+w])<14&&
                (Connected(plain,width,tap,x,y+h/2)||SameTextLine(plain,width,rows,tap,x,y,h)))
                return new Rectangle(x,y*step,w,h*step);
        }
        return Rectangle.Empty;
    }
    internal static Rectangle Find(IntPtr hwnd,Point tap,Func<bool> current,Func<Rectangle> nativeCaret){
        Desktop.Rect r;if(!Desktop.GetWindowRect(hwnd,out r))return Rectangle.Empty;
        double scale=Desktop.WindowDpi(hwnd)/96.0;
        int step=Math.Max(4,(int)Math.Round(4*scale));
        var band=Rectangle.Intersect(Rectangle.FromLTRB(r.Left,r.Top,r.Right,r.Bottom),
            System.Windows.Forms.Screen.FromPoint(tap).Bounds);
        band=Rectangle.Intersect(band,Rectangle.FromLTRB(tap.X-(int)(1150*scale),tap.Y-step*27,tap.X+(int)(180*scale),tap.Y+step*12));
        int rows=band.Height/step;band.Height=rows*step;
        if(band.Width<12||rows<4||!band.Contains(tap))return Rectangle.Empty;
        var t=new Point(tap.X-band.X,(tap.Y-band.Y)/step);
        int[] previous=null;
        Rectangle candidate=Rectangle.Empty;
        int baseline=0;
        var clock=Stopwatch.StartNew();
        long changedAt=0;
        uint interval=GetCaretBlinkTime();
        int halfPeriod=interval==0||interval==uint.MaxValue?550:(int)Math.Max(200u,Math.Min(1500u,interval));
        while(clock.ElapsedMilliseconds<2*halfPeriod+1000){
            if(!current()||Desktop.GetForegroundWindow()!=hwnd||!Owns(hwnd,tap))return Rectangle.Empty;
            var native=nativeCaret();
            if(!native.IsEmpty)return native;
            var frame=Strips(band,rows);
            if(frame==null||Desktop.GetForegroundWindow()!=hwnd)return Rectangle.Empty;
            if(!candidate.IsEmpty){
                int mid=(candidate.Y+candidate.Height/2)/step*band.Width+candidate.X;
                if(Math.Abs(baseline-frame[mid])<12){
                    candidate.Offset(band.Location);
                    if(Owns(hwnd,candidate.Location))return candidate;
                    candidate=Rectangle.Empty;
                }
                if(clock.ElapsedMilliseconds-changedAt>halfPeriod+350)candidate=Rectangle.Empty;
            }
            if(candidate.IsEmpty&&previous!=null){
                candidate=ChangedBar(previous,frame,band.Width,rows,step,(int)Math.Ceiling(3*scale),t);
                if(!candidate.IsEmpty){
                    baseline=previous[(candidate.Y+candidate.Height/2)/step*band.Width+candidate.X];
                    changedAt=clock.ElapsedMilliseconds;
                }
            }
            previous=frame;Thread.Sleep(80);
        }
        return Rectangle.Empty;
    }
}
