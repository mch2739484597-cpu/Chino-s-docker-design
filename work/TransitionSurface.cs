using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

// Publish a complete bitmap to DWM before making the window visible.
internal sealed class TransitionSurface : NativeWindow, IDisposable {
    [StructLayout(LayoutKind.Sequential,Pack=1)]struct Blend {public byte Op,Flags,Alpha,Format;}
    [DllImport("user32.dll",SetLastError=true)]static extern bool UpdateLayeredWindow(IntPtr w,IntPtr screen,ref Point at,ref Size size,IntPtr source,ref Point origin,uint key,ref Blend blend,uint flags);
    [DllImport("user32.dll",SetLastError=true)]static extern bool SetWindowPos(IntPtr w,IntPtr after,int x,int y,int width,int height,uint flags);
    [DllImport("gdi32.dll")]static extern IntPtr CreatePolygonRgn([In] Point[] points,int count,int fillMode);
    [DllImport("gdi32.dll")]static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll",SetLastError=true)]static extern IntPtr CreateCompatibleBitmap(IntPtr dc,int width,int height);
    [DllImport("gdi32.dll",SetLastError=true)]static extern bool BitBlt(IntPtr dest,int x,int y,int width,int height,IntPtr source,int left,int top,uint operation);
    [DllImport("gdi32.dll")]static extern IntPtr SelectObject(IntPtr dc,IntPtr obj);
    [DllImport("gdi32.dll")]static extern bool DeleteObject(IntPtr obj);
    [DllImport("gdi32.dll")]static extern bool DeleteDC(IntPtr dc);
    [DllImport("dwmapi.dll")]internal static extern int DwmFlush();
    [DllImport("dwmapi.dll")]static extern int DwmSetWindowAttribute(IntPtr window,int attribute,ref int value,int size);
    [DllImport("user32.dll")]static extern bool SetWindowDisplayAffinity(IntPtr window,uint affinity);
    readonly Rectangle bounds;
    IntPtr dc,bitmap,original;
    void Paint(byte alpha,IntPtr source){
        var pos=bounds.Location;var size=bounds.Size;var origin=Point.Empty;var blend=new Blend{Alpha=alpha};
        if(!UpdateLayeredWindow(Handle,IntPtr.Zero,ref pos,ref size,source,ref origin,0,ref blend,2))throw new System.ComponentModel.Win32Exception();
    }
    internal double Opacity{set{Paint((byte)Math.Round(255*Math.Max(0,Math.Min(1,value))),dc);}}
    internal void Hide(){
        if(Handle!=IntPtr.Zero)SetWindowPos(Handle,IntPtr.Zero,0,0,0,0,0x97);
    }
    internal bool ShowAfter(IntPtr window){
        return Handle!=IntPtr.Zero && SetWindowPos(Handle,window,0,0,0,0,0x253);
    }
    internal void Clip(Region region){
        using(var g=Graphics.FromHdc(dc)){
            var mask=region.GetHrgn(g);
            if(Desktop.SetWindowRgn(Handle,mask,true)==0)DeleteObject(mask);
        }
    }
    internal void Clip(Point[] polygon){
        var mask=CreatePolygonRgn(polygon,polygon.Length,1);
        if(mask!=IntPtr.Zero&&Desktop.SetWindowRgn(Handle,mask,false)==0)DeleteObject(mask);
    }
    internal void Replace(Bitmap pixels){
        IntPtr next=pixels.GetHbitmap(Color.Black);
        var old=SelectObject(dc,next);
        if(bitmap==IntPtr.Zero)original=old;else DeleteObject(bitmap);
        bitmap=next;Paint(255,dc);
    }
    internal TransitionSurface(Bitmap pixels,Rectangle rect,Region region,IntPtr after,IntPtr initialDC=default(IntPtr),bool topmost=false,bool desktopFade=false,bool show=true){
        bounds=rect;
        try{
            CreateHandle(new CreateParams{Caption="Luma transition",Style=unchecked((int)0x80000000),ExStyle=0x080800A0|(topmost?8:0),X=rect.X,Y=rect.Y,Width=rect.Width,Height=rect.Height});
            int disableSystemTransition=1;DwmSetWindowAttribute(Handle,3,ref disableSystemTransition,4);
            if(initialDC==IntPtr.Zero){
                dc=CreateCompatibleDC(IntPtr.Zero);
                if(dc==IntPtr.Zero)throw new System.ComponentModel.Win32Exception();
                if(pixels!=null)Replace(pixels);
                else{
                    var screen=Desktop.GetDC(IntPtr.Zero);
                    if(screen==IntPtr.Zero)throw new System.ComponentModel.Win32Exception();
                    try{
                        bitmap=CreateCompatibleBitmap(screen,rect.Width,rect.Height);
                        if(bitmap==IntPtr.Zero)throw new System.ComponentModel.Win32Exception();
                        original=SelectObject(dc,bitmap);
                        if(original==IntPtr.Zero||!BitBlt(dc,0,0,rect.Width,rect.Height,screen,rect.X,rect.Y,0x00CC0020))
                            throw new System.ComponentModel.Win32Exception();
                    }finally{Desktop.ReleaseDC(IntPtr.Zero,screen);}
                    Paint(255,dc);
                }
            }
            else Paint(255,initialDC);
            if(region!=null)using(var g=Graphics.FromHdc(initialDC!=IntPtr.Zero?initialDC:dc)){
                var mask=region.GetHrgn(g);if(Desktop.SetWindowRgn(Handle,mask,false)==0)DeleteObject(mask);
            }
            if(!show)return; // Keep the capture off screen until Windows completes activation.
            // A normal window inserted behind the last topmost window can stay
            // in the normal band and be overtaken by the newly activated app.
            if(topmost&&!SetWindowPos(Handle,new IntPtr(-1),0,0,0,0,0x13))throw new System.ComponentModel.Win32Exception();
            // During sign-in the HWND immediately above the desktop can belong to a
            // protected shell band. Select the nearest usable predecessor for this fade.
            for(int attempt=0;!SetWindowPos(Handle,after,rect.X,rect.Y,rect.Width,rect.Height,0x50);attempt++){
                int error=Marshal.GetLastWin32Error();
                if(!desktopFade||after==IntPtr.Zero||(error!=5&&error!=1400))throw new System.ComponentModel.Win32Exception(error);
                after=attempt<64?Desktop.GetWindow(after,3):IntPtr.Zero;
                if(after==Handle)after=Desktop.GetWindow(after,3);
            }
            Marshal.ThrowExceptionForHR(DwmFlush());
        }catch{Dispose();throw;}
    }
    // Last resort if DWM refuses a live thumbnail. Open the old scene
    // using the same smooth placement curve, with no bitmap upscaling.
    // The real window stays at its final size and is never moved or restyled.
    internal void Reveal(Rectangle clip,Rectangle target,Rectangle frame){
        var opening=Rectangle.Intersect(target,frame);
        if(opening.Width<=0||opening.Height<=0||Handle==IntPtr.Zero)return;
        using(var region=new Region(clip)){
            region.Exclude(opening);
            Clip(region);
            Paint(255,dc);
        }
    }
    internal static Bitmap Capture(Rectangle bounds){
        var img=new Bitmap(bounds.Width,bounds.Height,PixelFormat.Format32bppRgb);
        try{using(var g=Graphics.FromImage(img))g.CopyFromScreen(bounds.Location,Point.Empty,bounds.Size);return img;}
        catch{img.Dispose();throw;}
    }
    internal static TransitionSurface TakeSnapshot(Rectangle bounds,Region region,IntPtr after,bool topmost=false,bool desktopFade=false,bool show=true){
        using(region){
            try{return new TransitionSurface(null,bounds,region,after,IntPtr.Zero,topmost,desktopFade,show);}
            catch(System.ComponentModel.Win32Exception){
                using(var pixels=Capture(bounds))return new TransitionSurface(pixels,bounds,region,after,IntPtr.Zero,topmost,desktopFade,show);
            }
        }
    }
    internal static TransitionSurface CaptureBehindDock(Rectangle bounds,IntPtr dock){
        return CaptureDockScene(bounds,dock,true);
    }
    internal static TransitionSurface CaptureDockScene(Rectangle bounds,IntPtr dock,bool show){
        // Keep the real shelf in front of a *complete* background. Its transparent
        // margins must show the previous scene even if the new HWND is maximized.
        const uint excludeFromCapture=0x11;
        uint affinity;
        if(Environment.OSVersion.Version.Build>=19041&&Desktop.GetWindowDisplayAffinity(dock,out affinity)&&
           (affinity==excludeFromCapture||SetWindowDisplayAffinity(dock,excludeFromCapture))){
            try{
                Marshal.ThrowExceptionForHR(DwmFlush());
                return TakeSnapshot(bounds,null,dock,true,show:show);
            }finally{if(affinity!=excludeFromCapture)SetWindowDisplayAffinity(dock,affinity);}
        }
        // Some layered WPF windows do not support capture exclusion. Suppress
        // their composition only while acquiring the background, before launch.
        int cloak;
        Marshal.ThrowExceptionForHR(Desktop.DwmGetWindowAttribute(dock,14,out cloak,4));
        if(cloak!=0)return TakeSnapshot(bounds,null,dock,true,show:show);
        int on=1,off=0;
        Marshal.ThrowExceptionForHR(DwmSetWindowAttribute(dock,13,ref on,4));
        try{
            Marshal.ThrowExceptionForHR(DwmFlush());
            return TakeSnapshot(bounds,null,dock,true,show:show);
        }finally{DwmSetWindowAttribute(dock,13,ref off,4);}
    }
    internal static TransitionSurface FromFrame(WindowFrame frame,IntPtr after){
        var r=frame.Bounds;
        using(var image=new Bitmap(r.Width,r.Height,PixelFormat.Format32bppRgb)){
            using(var g=Graphics.FromImage(image))frame.Draw(g,new Rectangle(Point.Empty,r.Size));
            return new TransitionSurface(image,r,null,after);
        }
    }
    public void Dispose(){
        if(Handle!=IntPtr.Zero)DestroyHandle();
        if(dc!=IntPtr.Zero){SelectObject(dc,original);DeleteObject(bitmap);DeleteDC(dc);dc=IntPtr.Zero;}
    }
}
