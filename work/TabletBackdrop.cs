using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

// Keep the foreground application live behind the control center, including video and animation.
internal static class TabletBackdrop {
    [StructLayout(LayoutKind.Sequential)] struct Margins {public int Left,Right,Top,Bottom;}
    [StructLayout(LayoutKind.Sequential)] struct Accent {public int State,Flags,Color,Animation;}
    [StructLayout(LayoutKind.Sequential)] struct Attribute {public int Id;public IntPtr Data;public int Size;}
    [DllImport("dwmapi.dll")] static extern int DwmExtendFrameIntoClientArea(IntPtr hwnd,ref Margins margins);
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd,int attribute,ref int value,int size);
    [DllImport("user32.dll")] static extern bool SetWindowCompositionAttribute(IntPtr hwnd,ref Attribute data);
    internal static void Enable(Window window){
        var hwnd=new WindowInteropHelper(window).Handle;
        HwndSource.FromHwnd(hwnd).CompositionTarget.BackgroundColor=Colors.Transparent;
        var margins=new Margins{Left=-1,Right=-1,Top=-1,Bottom=-1};
        DwmExtendFrameIntoClientArea(hwnd,ref margins);
        int square=1;DwmSetWindowAttribute(hwnd,33,ref square,4);
        int transient=3;
        var accent=new Accent{State=4,Color=0x200E0C0A};
        var data=new Attribute{Id=19,Size=Marshal.SizeOf(accent)};
        data.Data=Marshal.AllocHGlobal(data.Size);
        try{Marshal.StructureToPtr(accent,data.Data,false);if(!SetWindowCompositionAttribute(hwnd,ref data))DwmSetWindowAttribute(hwnd,38,ref transient,4);}
        finally{Marshal.FreeHGlobal(data.Data);}
    }
}
