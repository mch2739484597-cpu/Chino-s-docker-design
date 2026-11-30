using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using Color=System.Windows.Media.Color;

// Pick by z-order on the bar's monitor, even when a smaller window has focus.
internal static class TopBarAppearance {
    [DllImport("user32.dll")]static extern bool IsZoomed(IntPtr h);
    [DllImport("user32.dll")]static extern IntPtr WindowFromPoint(Point p);
    [DllImport("user32.dll")]static extern IntPtr GetAncestor(IntPtr h,uint flags);
    [DllImport("user32.dll")]static extern IntPtr GetDC(IntPtr h);
    [DllImport("user32.dll")]static extern int ReleaseDC(IntPtr h,IntPtr dc);
    [DllImport("gdi32.dll")]static extern uint GetPixel(IntPtr dc,int x,int y);
    internal static IntPtr LargeWindow(int ownPid){
        var screen=Screen.PrimaryScreen.Bounds;var result=IntPtr.Zero;
        Desktop.EnumWindows((h,p)=>{
            if(!Desktop.IsWindowVisible(h)||Desktop.IsIconic(h))return true;
            var cls=new StringBuilder(80);Desktop.GetClassName(h,cls,cls.Capacity);
            if(cls.ToString()=="Progman"||cls.ToString()=="WorkerW"){
                // A visible desktop above the applications (Show desktop).
                return !WindowFrame.DisplayBounds(h).Contains(screen);
            }
            int pid,cloaked;Desktop.GetWindowThreadProcessId(h,out pid);
            if(pid==ownPid||(Desktop.GetWindowLong(h,-20)&0x80)!=0||!Screen.FromHandle(h).Primary)return true;
            if(Desktop.DwmGetWindowAttribute(h,14,out cloaked,4)==0&&cloaked!=0)return true;
            var rect=WindowFrame.DisplayBounds(h);
            if(!IsZoomed(h)&&!rect.Contains(screen))return true;
            if(cls.ToString().StartsWith("Shell_",StringComparison.Ordinal)||cls.ToString()=="Windows.UI.Core.CoreWindow")return true;
            result=h;return false;
        },IntPtr.Zero);
        return result;
    }
    static Color Rgb(uint value){return Color.FromRgb((byte)value,(byte)(value>>8),(byte)(value>>16));}
    internal static Color Caption(IntPtr window,Color? previous){
        int color;
        if(Desktop.DwmGetWindowAttribute(window,35,out color,4)==0&&color>=0&&color<=0xffffff)return Rgb((uint)color);
        // Custom title bars often do not publish a caption color. Only sample pixels
        // actually belonging to this window, never a dialog or our own overlay.
        var r=WindowFrame.DisplayBounds(window);var dc=GetDC(IntPtr.Zero);
        try{
            if(dc!=IntPtr.Zero&&WindowFrame.Allowed(window)){
                foreach(var fraction in new[]{0.63,0.76,0.44,0.88}){
                    var point=new Point(r.Left+(int)(r.Width*fraction),r.Top+7);
                    if(GetAncestor(WindowFromPoint(point),2)!=window)continue;
                    uint pixel=GetPixel(dc,point.X,point.Y);
                    if(pixel!=0xffffffff)return Rgb(pixel);
                }
            }
        }finally{if(dc!=IntPtr.Zero)ReleaseDC(IntPtr.Zero,dc);}
        if(previous.HasValue)return previous.Value;
        int dark;return Desktop.DwmGetWindowAttribute(window,20,out dark,4)==0&&dark!=0?
            Color.FromRgb(32,32,32):Color.FromRgb(243,243,243);
    }
}
