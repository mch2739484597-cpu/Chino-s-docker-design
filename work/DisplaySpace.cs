using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

// The WPF process is system-DPI aware. Keep HWNDs, captures and WPF layout
// in that coordinate space. Only the compositor and physical pointer report
// unscaled pixels. Never multiply a virtual desktop origin by a monitor scale.
internal sealed class DisplaySpace {
    internal readonly string DeviceName;
    internal readonly Rectangle Bounds,WorkingArea,Physical;
    internal readonly bool Primary;
    internal DisplaySpace(string name,Rectangle bounds,Rectangle working,Rectangle physical,bool primary){
        DeviceName=name;Bounds=bounds;WorkingArea=working;Physical=physical;Primary=primary;
    }
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct Info {
        internal int Size;
        internal Desktop.Rect Monitor,Work;
        internal int Flags;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=32)]internal string Name;
    }
    delegate bool Visit(IntPtr monitor,IntPtr dc,IntPtr rect,IntPtr data);
    [DllImport("user32.dll")]static extern bool EnumDisplayMonitors(IntPtr dc,IntPtr clip,Visit callback,IntPtr data);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern bool GetMonitorInfo(IntPtr monitor,ref Info info);
    [DllImport("user32.dll")]static extern IntPtr SetThreadDpiAwarenessContext(IntPtr ctx);
    [DllImport("user32.dll")]static extern bool GetCursorPos(out Point point);
    [DllImport("user32.dll")]static extern bool GetPhysicalCursorPos(out Point point);
    static bool legacy;
    static IntPtr EnterPhysical(){
        if(legacy)return IntPtr.Zero;
        try{return SetThreadDpiAwarenessContext(new IntPtr(-3));}
        catch(EntryPointNotFoundException){legacy=true;return IntPtr.Zero;}
    }
    static Rectangle Rect(Desktop.Rect r){return Rectangle.FromLTRB(r.Left,r.Top,r.Right,r.Bottom);}
    internal static DisplaySpace[] Read(){
        var monitors=new List<DisplaySpace>();
        var infoSize=Marshal.SizeOf(typeof(Info));
        // Obtain both rectangles from the same HMONITOR. A second call to
        // Screen.AllScreens can otherwise observe a different hot-plug state.
        bool complete=EnumDisplayMonitors(IntPtr.Zero,IntPtr.Zero,(h,dc,rect,data)=>{
            var view=new Info{Size=infoSize};
            if(!GetMonitorInfo(h,ref view)||String.IsNullOrEmpty(view.Name))return false;
            var bounds=Rect(view.Monitor);
            if(bounds.Width<=0||bounds.Height<=0)return false;
            var physical=bounds;
            var old=EnterPhysical();
            if(old!=IntPtr.Zero){
                try{
                    var raw=new Info{Size=infoSize};
                    if(!GetMonitorInfo(h,ref raw)||raw.Name!=view.Name)return false;
                    physical=Rect(raw.Monitor);
                }finally{SetThreadDpiAwarenessContext(old);}
            }
            monitors.Add(new DisplaySpace(view.Name,bounds,Rect(view.Work),physical,(view.Flags&1)!=0));
            return true;
        },IntPtr.Zero);
        if(!complete||!monitors.Exists(m=>m.Primary)){
            monitors.Clear();
            foreach(var s in Screen.AllScreens)monitors.Add(new DisplaySpace(s.DeviceName,s.Bounds,s.WorkingArea,s.Bounds,s.Primary));
        }
        return monitors.ToArray();
    }
    internal bool SameLayout(DisplaySpace other){
        return other!=null&&other.DeviceName==DeviceName&&Primary==other.Primary&&Bounds==other.Bounds&&
            Physical==other.Physical&&WorkingArea==other.WorkingArea;
    }
    internal static Point Pointer(Point fallback){
        // On mixed-DPI desktops a system-aware caller can receive virtualized
        // coordinates even from GetPhysicalCursorPos. Query under the same
        // context used to read Physical, then return the thread to WPF.
        Point actual;
        var old=EnterPhysical();
        if(old==IntPtr.Zero)return fallback;
        try{return GetCursorPos(out actual)||GetPhysicalCursorPos(out actual)?actual:fallback;}
        finally{SetThreadDpiAwarenessContext(old);}
    }
    internal bool AtBottom(Point physical){
        int inset=Math.Max(2,(int)Math.Ceiling(2.0*Physical.Height/Math.Max(1,Bounds.Height)));
        return Physical.Contains(physical)&&physical.Y>=Physical.Bottom-inset;
    }
    internal static Rectangle Map(Rectangle rect,Rectangle source,Rectangle dest){
        if(source==dest||source.Width<=0||source.Height<=0||dest.Width<=0||dest.Height<=0)return rect;
        double x=(double)dest.Width/source.Width,y=(double)dest.Height/source.Height;
        return Rectangle.FromLTRB(
            dest.Left+(int)Math.Round((rect.Left-source.Left)*x),
            dest.Top+(int)Math.Round((rect.Top-source.Top)*y),
            dest.Right+(int)Math.Round((rect.Right-source.Right)*x),
            dest.Bottom+(int)Math.Round((rect.Bottom-source.Bottom)*y));
    }
    internal static Rectangle WindowBounds(IntPtr hwnd,Rectangle composed){
        // DWMWA_EXTENDED_FRAME_BOUNDS is physical, GetWindowRect is virtualized.
        // Map the four insets locally, including for windows straddling a seam.
        Desktop.Rect app,raw;
        if(!Desktop.GetWindowRect(hwnd,out app))return composed;
        var old=EnterPhysical();
        if(old==IntPtr.Zero)return composed;
        try{if(!Desktop.GetWindowRect(hwnd,out raw))return composed;}
        finally{SetThreadDpiAwarenessContext(old);}
        return Map(composed,Rect(raw),Rect(app));
    }
}
