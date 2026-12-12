using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

// Recovery for windows marked by a previous Dock build.
internal static class WindowOrder {
    const string Owner="LumaDock.SelectedWindowOwner";
    const int Topmost=0x8;
    const uint OrderOnly=0x0613;


    internal static void RecoverAbandoned(){
        Desktop.EnumWindows(delegate(IntPtr h,IntPtr unused){
            long owner=Desktop.GetProp(h,Owner).ToInt64();
            if(owner<=0||owner>int.MaxValue)return true;
            try{
                using(var process=Process.GetProcessById((int)owner)){
                    if(!process.HasExited)return true;
                }
            }catch(ArgumentException){} // The Dock instance that wrote the tag has exited.
            catch(InvalidOperationException){return true;}
            catch(System.ComponentModel.Win32Exception){return true;}
            Release(h,(int)owner);
            return true;
        },IntPtr.Zero);
    }
    internal static void Release(IntPtr h,int pid){
        if(pid<=0 || h==IntPtr.Zero || Desktop.GetProp(h,Owner).ToInt64()!=pid)return;
        if((Desktop.GetWindowLong(h,-20)&Topmost)!=0){
            uint flags=Desktop.IsHungAppWindow(h)?OrderOnly|0x4000u:OrderOnly;
            if(!Desktop.SetWindowPos(h,new IntPtr(-2),0,0,0,0,flags) ||
                (Desktop.GetWindowLong(h,-20)&Topmost)!=0)return;
        }
        if(Desktop.GetProp(h,Owner).ToInt64()==pid)Desktop.RemoveProp(h,Owner);
    }
}
