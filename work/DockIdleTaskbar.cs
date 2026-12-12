using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Drawing=System.Drawing;

internal sealed partial class Dock {
    readonly Stopwatch idleTaskbarSince=new Stopwatch();
    static readonly Func<bool> readNativeAutoHide=ScreenEdge.NativeAutoHide;
    bool refreshedIdleTaskbar;
    IntPtr parkedTaskbar;

    void ReleaseIdleTaskbar(){
        idleTaskbarSince.Reset();
        if(parkedTaskbar==IntPtr.Zero)return;
        if(!ShellBars.RevealIdleTaskbar(parkedTaskbar))return;
        parkedTaskbar=IntPtr.Zero;
        RunLog.Event("taskbar.idle","returned to Explorer");
    }

    void CheckIdleTaskbar(IntPtr tray,IntPtr front,Drawing.Rectangle monitor,Drawing.Point p,Func<bool> autoHide){
        if(parkedTaskbar==IntPtr.Zero&&monitor.Bottom-dockBottomPixels<10){idleTaskbarSince.Reset();return;}
        if(tray==IntPtr.Zero||!monitor.Contains(p)||front==tray||
           DockShelfOverlap.AtBottomEdge(p,monitor)||menuOpen||launcher!=null||overview!=null||
           (status!=null&&(status.PanelOpen||status.TabletActive))||Desktop.GetAsyncKeyState(0x5b)<0||Desktop.GetAsyncKeyState(0x5c)<0||
           NativeTaskbarHover.ShellInteracting(tray,front,p)||ShellBars.NativeFlyoutVisible(monitor)){
            ReleaseIdleTaskbar();return;
        }
        if(parkedTaskbar!=IntPtr.Zero){if(parkedTaskbar!=tray)ReleaseIdleTaskbar();return;}
        // Explorer can leave its row exposed above a normal or maximized app
        // as well as above the desktop. Hit-test the actual shell surfaces
        // (above) so merely hovering a nearby app or the Dock doesn't pin it.
        if(!idleTaskbarSince.IsRunning){idleTaskbarSince.Start();refreshedIdleTaskbar=false;return;}
        long idle=idleTaskbarSince.ElapsedMilliseconds;
        if(idle<650)return;
        if(!refreshedIdleTaskbar){
            refreshedIdleTaskbar=true;
            PostMessage(tray,0x02a3,IntPtr.Zero,IntPtr.Zero); // Give Explorer its normal leave animation first.
        }else if(idle>=1500){
            idleTaskbarSince.Reset();
            if(autoHide()&&ShellBars.HideIdleTaskbar(tray)){
                parkedTaskbar=tray;
                RunLog.Event("taskbar.idle","parked exposed taskbar");
            }
        }
    }
}
