using System;
using System.Runtime.InteropServices;
using System.Text;

// Explorer rebuilds the taskbar region while sliding it in and while opening
// a tray flyout. Keep a second, compositor-level cover across those rebuilds.
// Never cloak the overflow, Start menu, or any bar in native coexistence mode.
internal sealed partial class ShellBars {
    const string CloakMarker=Mask+"Cloak";
    delegate void BarEvent(IntPtr hook,uint evt,IntPtr window,int obj,int child,uint thread,uint time);
    [DllImport("user32.dll")] static extern IntPtr SetWinEventHook(uint first,uint last,IntPtr module,BarEvent callback,uint pid,uint tid,uint flags);
    [DllImport("user32.dll")] static extern int GetWindowRgnBox(IntPtr w,out Desktop.Rect rect);
    static readonly BarEvent barEvent=OnBarChanged;
    static readonly uint[] barChanges={3,0x8002,0x800a,0x800b,0x8018}; // foreground, show, state, location, uncloak
    static readonly IntPtr[] barHooks=new IntPtr[barChanges.Length];
    static int shellPid;
    static bool changingMask;
    static readonly System.Collections.Generic.HashSet<IntPtr> regionOnly=new System.Collections.Generic.HashSet<IntPtr>();
    internal static void CheckEdgeMask(){
        if(shellPid!=0&&!changingMask)Native(false);
    }
    static void WatchBars(bool replace){
        int pid=0;
        if(replace)Desktop.GetWindowThreadProcessId(ScreenEdge.PrimaryTaskbar(),out pid);
        if(pid==shellPid)return;
        shellPid=0;
        regionOnly.Clear();
        for(int i=0;i<barHooks.Length;i++){
            if(barHooks[i]!=IntPtr.Zero)Desktop.UnhookWinEvent(barHooks[i]);
            barHooks[i]=IntPtr.Zero;
        }
        if(pid<=0)return;
        shellPid=pid;
        for(int i=0;i<barChanges.Length;i++)
            barHooks[i]=SetWinEventHook(barChanges[i],barChanges[i],IntPtr.Zero,barEvent,(uint)pid,0,2);
    }
    static void OnBarChanged(IntPtr hook,uint evt,IntPtr w,int obj,int child,uint thread,uint time){
        if(shellPid==0||changingMask||obj!=0||child!=0||w==IntPtr.Zero||Array.IndexOf(barHooks,hook)<0)return;
        int pid;
        if(Desktop.GetWindowThreadProcessId(w,out pid)==0||pid!=shellPid)return;
        var name=new StringBuilder(48);
        if(Desktop.GetClassName(w,name,name.Capacity)==0)return;
        string cls=name.ToString();
        if(cls!="Shell_TrayWnd"&&cls!="Shell_SecondaryTrayWnd")return;
        CoverBar(w,false);
    }
    static void CoverBar(IntPtr w,bool restore){
        if(w==IntPtr.Zero)return;
        changingMask=true;
        try{
            bool ours=Desktop.GetProp(w,CloakMarker)!=IntPtr.Zero;
            int state;
            if(restore){
                regionOnly.Remove(w);
                // Re-establish hit testing before returning the surface to DWM.
                MaskBar(w,true);
                if(ours){
                    int off=0;
                    if(DwmSetWindowAttribute(w,13,ref off,4)==0)Desktop.RemoveProp(w,CloakMarker);
                }
                return;
            }
            // A pre-existing application/shell cloak is not ours to release.
            // The recovery helper can undo our cloak even on abnormal exit.
            if(!regionOnly.Contains(w)&&Desktop.DwmGetWindowAttribute(w,14,out state,4)==0&&state==0&&
               (ours||Desktop.SetProp(w,CloakMarker,new IntPtr(1)))){
                int on=1;
                if(DwmSetWindowAttribute(w,13,ref on,4)!=0){
                    if(!ours)Desktop.RemoveProp(w,CloakMarker);
                    // Not all Windows builds permit a foreign taskbar cloak.
                    // Avoid repeatedly setting a property Explorer rejected.
                    if(regionOnly.Count>=64)regionOnly.Clear();
                    regionOnly.Add(w);
                }
            }
            Desktop.Rect box;
            if(Desktop.GetProp(w,Mask)==IntPtr.Zero||GetWindowRgnBox(w,out box)!=1)MaskBar(w,false);
            // Explorer may replace its region *before* posting a location or
            // show event. If DWM rejected the cloak, also hide the bar while
            // replacement is active. Reuse MaskBar's crash-safe restore flag.
            if(shellPid!=0&&regionOnly.Contains(w)&&Desktop.GetProp(w,Mask)!=IntPtr.Zero&&Desktop.IsWindowVisible(w)){
                bool marked=Desktop.GetProp(w,Mask+"Hidden")!=IntPtr.Zero;
                if((marked||Desktop.SetProp(w,Mask+"Hidden",new IntPtr(1)))&&!Desktop.ShowWindowAsync(w,0)&&!marked)
                    Desktop.RemoveProp(w,Mask+"Hidden");
            }
        }finally{changingMask=false;}
    }
}
