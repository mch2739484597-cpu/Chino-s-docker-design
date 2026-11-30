using System;
using System.Runtime.InteropServices;

// Older versions tagged windows they temporarily promoted. During migration
// restore only a window tagged by the exiting Dock instance.
internal static class WindowOrder {
    const string Owner="LumaDock.SelectedWindowOwner";
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern IntPtr GetProp(IntPtr h,string key);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern IntPtr RemoveProp(IntPtr h,string key);
    [DllImport("user32.dll")]static extern bool SetWindowPos(IntPtr h,IntPtr after,int x,int y,int w,int ht,uint flags);
    internal static void Release(IntPtr h,int pid){
        if(h!=IntPtr.Zero&&GetProp(h,Owner).ToInt64()==pid && SetWindowPos(h,new IntPtr(-2),0,0,0,0,0x4213))RemoveProp(h,Owner);
    }
}
