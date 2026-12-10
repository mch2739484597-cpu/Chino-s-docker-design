using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

internal sealed class DockShelfOverlap {
    const int Child=0x40000000,Caption=0x00c00000,ThickFrame=0x40000;
    const int AppWindow=0x40000,Layered=0x80000,Topmost=8,Transparent=0x20,ToolWindow=0x80,NoActivate=0x08000000;
    int lastCheck;
    bool sampled,obstructed;
    IntPtr lastFocus;
    Rectangle lastShelf,lastWork;
    [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr window);

    internal static bool OverlapsShelf(Rectangle frame,Rectangle work,Rectangle shelf) {
        return frame.Width>0 && frame.Height>0 && shelf.Width>0 && shelf.Height>0 &&
            frame.IntersectsWith(shelf) && !frame.Contains(work);
    }

    internal static bool AtBottomEdge(Point pointer,Rectangle screen) {
        return screen.Contains(pointer)&&pointer.Y>=screen.Bottom-2;
    }

    static bool ObstructingWindow(IntPtr h,int ownPid,Rectangle shelf,Rectangle work,string cls) {
        int pid;
        if(!Desktop.IsWindowVisible(h)||Desktop.IsIconic(h)||
            Desktop.GetWindowThreadProcessId(h,out pid)==0||pid==ownPid)return false;
        if(cls=="Progman"||cls=="WorkerW"||cls.StartsWith("Shell_",StringComparison.Ordinal)||
            cls=="TopLevelWindowForOverflowXamlIsland"||cls=="tooltips_class32"||cls=="#32768")return false;
        int style=Desktop.GetWindowLong(h,-16);
        int ex=Desktop.GetWindowLong(h,-20);
        if((style&Child)!=0||(ex&(ToolWindow|NoActivate|Transparent))!=0||IsZoomed(h)||
            !OverlapsShelf(WindowFrame.DisplayBounds(h),work,shelf))return false;
        // Frameless apps can be real task windows. Exclude owned transient popups and
        // layered always-on-top widgets unless they explicitly appear on the taskbar.
        if((style&(Caption|ThickFrame))==0&&(ex&AppWindow)==0){
            if((ex&(Topmost|Layered))==(Topmost|Layered)||Desktop.GetWindow(h,4)!=IntPtr.Zero)return false;
            var title=new StringBuilder(2);
            if(Desktop.GetWindowText(h,title,title.Capacity)==0)return false;
        }
        int cloaked;
        return Desktop.DwmGetWindowAttribute(h,14,out cloaked,4)!=0||cloaked==0;
    }

    internal bool Occupied(IntPtr foreground,int ownPid,Rectangle shelf,Screen monitor) {
        var work=monitor.WorkingArea;
        int now=Environment.TickCount;
        if(sampled && lastFocus==foreground && lastShelf==shelf && lastWork==work &&
            unchecked((uint)(now-lastCheck))<150)return obstructed;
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
            obstructed=ObstructingWindow(h,ownPid,shelf,work,cls);
            return !obstructed;
        },IntPtr.Zero);
        return obstructed;
    }
}
