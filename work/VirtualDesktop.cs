using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Microsoft.Win32;

internal static class VirtualDesktop {
    [ComImport,Guid("AA509086-5CA9-4C25-8F95-589D3C07B48A")] class Manager {}
    [ComImport,Guid("A5CD92FF-29BE-454C-8D04-D82879FB3F1B"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IManager {
        [PreserveSig]int IsWindowOnCurrentVirtualDesktop(IntPtr hwnd,[MarshalAs(UnmanagedType.Bool)]out bool current);
        [PreserveSig]int GetWindowDesktopId(IntPtr hwnd,out Guid id);
        [PreserveSig]int MoveWindowToDesktop(IntPtr hwnd,ref Guid id);
    }
    static IManager manager;
    internal static void Follow(params Window[] windows){
        try{
            if(manager==null)manager=(IManager)new Manager();
            bool here;var dock=new WindowInteropHelper(windows[0]).Handle;
            if(manager.IsWindowOnCurrentVirtualDesktop(dock,out here)!=0||here)return;
            var bytes=Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\VirtualDesktops","CurrentVirtualDesktop",null) as byte[];
            Guid current;
            if(bytes!=null&&bytes.Length==16)current=new Guid(bytes);
            else if(manager.GetWindowDesktopId(Desktop.GetForegroundWindow(),out current)!=0||current==Guid.Empty)return;
            foreach(var w in windows)if(w!=null){var h=new WindowInteropHelper(w).Handle;if(h!=IntPtr.Zero)manager.MoveWindowToDesktop(h,ref current);}
        }catch(COMException){}
    }
}
