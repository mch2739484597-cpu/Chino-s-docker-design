using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

internal sealed class DockShelfOverlap {
    const int ThickFrame=0x40000,Child=0x40000000,ToolWindow=0x80,NoActivate=0x08000000;
    int lastCheck;
    bool sampled,obstructed;
    IntPtr lastFocus;
    Rectangle lastShelf,lastWork;
    [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr window);

    internal static bool BottomTile(Rectangle frame,Rectangle work,Rectangle shelf,int tolerance) {
        return frame.Width>0 && frame.Height>0 && frame.IntersectsWith(shelf) && !frame.Contains(work) &&
            Math.Abs(frame.Bottom-work.Bottom)<=tolerance;
    }

    static bool TiledWindow(IntPtr h,int ownPid,Rectangle shelf,Rectangle work,Screen monitor,int tolerance) {
        int pid;
        if(!Desktop.IsWindowVisible(h)||Desktop.IsIconic(h)||
            Desktop.GetWindowThreadProcessId(h,out pid)==0||pid==ownPid)return false;
        int style=Desktop.GetWindowLong(h,-16);
        if((style&ThickFrame)==0||(style&Child)!=0||IsZoomed(h)||
            (Desktop.GetWindowLong(h,-20)&(ToolWindow|NoActivate))!=0)return false;
        var frame=WindowFrame.DisplayBounds(h);
        if(!BottomTile(frame,work,shelf,tolerance)||!Screen.FromHandle(h).Equals(monitor))return false;
        int cloaked;
        return Desktop.DwmGetWindowAttribute(h,14,out cloaked,4)!=0||cloaked==0;
    }

    internal bool Occupied(IntPtr foreground,int ownPid,Rectangle shelf,Screen monitor,int tolerance) {
        var work=monitor.WorkingArea;
        int now=Environment.TickCount;
        if(sampled && lastFocus==foreground && lastShelf==shelf && lastWork==work &&
            unchecked((uint)(now-lastCheck))<300)return obstructed;
        sampled=true;lastCheck=now;lastFocus=foreground;lastShelf=shelf;lastWork=work;
        obstructed=false;
        var name=new StringBuilder(96);
        Desktop.EnumWindows((h,unused)=>{
            if(!Desktop.IsWindowVisible(h))return true;
            name.Clear();
            Desktop.GetClassName(h,name,name.Capacity);
            string cls=name.ToString();
            if(cls=="Progman"||cls=="WorkerW")
                return !WindowFrame.DisplayBounds(h).Contains(monitor.Bounds);
            // Only a partial layout should trigger this path. A maximized window behind
            // another application still follows the existing foreground policy.
            obstructed=TiledWindow(h,ownPid,shelf,work,monitor,tolerance);
            return !obstructed;
        },IntPtr.Zero);
        return obstructed;
    }
}
