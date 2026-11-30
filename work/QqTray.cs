using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Microsoft.Win32;

internal static class QqTray {
    const int ElectronTrayEvent = 0x8001;
    const int LeftButtonDown = 0x0201;
    const string HostClass = "Electron_NotifyIconHostWindow";

    [StructLayout(LayoutKind.Sequential)]
    struct IconId { public int Size; public IntPtr Window; public uint Id; public Guid Guid; }

    [DllImport("shell32.dll")]
    static extern int Shell_NotifyIconGetRect(ref IconId icon,out Desktop.Rect rect);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]
    static extern IntPtr FindWindowEx(IntPtr parent,IntPtr after,string cls,string name);
    [DllImport("user32.dll")]
    static extern bool PostMessage(IntPtr window,int message,UIntPtr id,IntPtr action);
    [DllImport("user32.dll")]
    static extern bool AllowSetForegroundWindow(int pid);

    static HashSet<uint> IconIds(){
        var ids=new HashSet<uint>();
        using(var root=Registry.CurrentUser.OpenSubKey(@"Control Panel\NotifyIconSettings")){
            if(root!=null)foreach(string name in root.GetSubKeyNames())using(var key=root.OpenSubKey(name)){
                if(key==null||!ChatActivation.IsQqTarget(key.GetValue("ExecutablePath") as string,null))continue;
                object uid=key.GetValue("UID");
                if(uid is int)ids.Add(unchecked((uint)(int)uid));
            }
        }
        return ids;
    }

    internal static bool Open(HashSet<int> owners){
        HashSet<uint> ids=null;
        foreach(var parent in new[]{IntPtr.Zero,new IntPtr(-3)}){
            var host=IntPtr.Zero;
            while((host=FindWindowEx(parent,host,HostClass,null))!=IntPtr.Zero){
                int pid;
                Desktop.GetWindowThreadProcessId(host,out pid);
                if(!owners.Contains(pid))continue;
                // Try the common QQNT icon before enumerating Explorer settings.
                if(Click(host,pid,3))return true;
                if(ids==null)ids=IconIds();
                foreach(uint id in ids)if(id!=3&&Click(host,pid,id))return true;
            }
        }
        return false;
    }
    static bool Click(IntPtr host,int pid,uint id){
        var icon=new IconId{Size=Marshal.SizeOf(typeof(IconId)),Window=host,Id=id};
        Desktop.Rect bounds;
        if(Shell_NotifyIconGetRect(ref icon,out bounds)!=0)return false;
        // Electron's NotifyIconHost dispatches the single-click event
        // to QQ itself even when Explorer's overflow is closed.
        AllowSetForegroundWindow(pid);
        return PostMessage(host,ElectronTrayEvent,new UIntPtr(id),new IntPtr(LeftButtonDown));
    }
}
