using System;
using System.Diagnostics;
using System.Windows.Media;
using Drawing=System.Drawing;
using Forms=System.Windows.Forms;

internal sealed partial class Dock {
    int dockBottomPixels,nativeWorkBottom;
    Drawing.Rectangle nativeMonitor;
    double nativeScale;
    bool pointerAtTaskbar;
    readonly Stopwatch taskbarClock=new Stopwatch();
    double lastTaskbarFrame,watchTaskbarUntil,visualBottom,taskbarVelocity;

    void UpdateBottomBoundary(){
        var monitor=Forms.Screen.PrimaryScreen;
        var bounds=monitor.Bounds;
        int workBottom=monitor.WorkingArea.Bottom;
        bool native=!replacesTaskbar&&Enabled(DockFeature.ShowNativeTaskbar);
        int previous=dockBottomPixels;
        dockBottomPixels=native?ScreenEdge.NativeBottom(bounds,workBottom):replacesTaskbar?bounds.Bottom:workBottom;
        double scale=VisualTreeHelper.GetDpi(this).DpiScaleY;
        bool reset=nativeMonitor!=bounds||nativeScale!=scale;
        nativeMonitor=bounds;nativeWorkBottom=workBottom;nativeScale=scale;
        if(!Enabled(DockFeature.Dock)||!IsVisible||!native||reset){
            StopTaskbarFrames();visualBottom=dockBottomPixels;taskbarVelocity=0;pointerAtTaskbar=false;
            if(Enabled(DockFeature.Dock))PositionAboveTaskbar();
            return;
        }
        var p=Forms.Cursor.Position;
        if(HoldForShelfInput(p))return;
        if(!DockSettings.AnimationsEnabled){
            StopTaskbarFrames();visualBottom=dockBottomPixels;taskbarVelocity=0;PositionAboveTaskbar();return;
        }
        // Arm before Explorer starts sliding, including when the pointer leaves an open tray.
        bool near=bounds.Contains(p)&&p.Y>=dockBottomPixels-3;
        if(previous!=dockBottomPixels||near!=pointerAtTaskbar||!taskbarClock.IsRunning&&visualBottom!=dockBottomPixels)WatchTaskbar();
        pointerAtTaskbar=near;
    }
    bool HoldForShelfInput(Drawing.Point pointer){
        // Explorer may fold as soon as the pointer crosses into our row. Keep
        // the actual hit target in place until the user leaves or finishes a drag.
        if(dockHidden||dockBottomPixels<=visualBottom)return false;
        if(pressedTile==null&&(!RestingShelfBounds().Contains(pointer)||
            Desktop.GetAncestor(Desktop.WindowFromPoint(pointer),2)!=new System.Windows.Interop.WindowInteropHelper(this).Handle))return false;
        StopTaskbarFrames();taskbarVelocity=0;
        return true;
    }
    void WatchTaskbar(){
        if(!taskbarClock.IsRunning){
            taskbarClock.Restart();lastTaskbarFrame=0;
            CompositionTarget.Rendering+=OnNativeTaskbarFrame;
        }
        watchTaskbarUntil=taskbarClock.Elapsed.TotalSeconds+.40;
    }
    void StopTaskbarFrames(){
        if(!taskbarClock.IsRunning)return;
        CompositionTarget.Rendering-=OnNativeTaskbarFrame;taskbarClock.Stop();
    }
    void PositionAboveTaskbar(){
        double top=Math.Round(visualBottom)/nativeScale-Height-4;
        if(Top!=top)Top=top;
    }
    // Critically damped response in physical pixels. Use real frame time so a reversal
    // starts at the current position and velocity even on high refresh-rate displays.
    internal static double FollowTaskbar(double value,double target,ref double velocity,double seconds){
        const double rate=42;
        if(seconds<=0)return value;
        if(seconds>.25){velocity=0;return target;}
        double error=value-target,term=velocity+rate*error,decay=Math.Exp(-rate*seconds);
        double next=(error+term*seconds)*decay;
        velocity=(velocity-rate*term*seconds)*decay;
        if(next*error<=0||(Math.Abs(next)<.2&&Math.Abs(velocity)<8)){velocity=0;return target;}
        return target+next;
    }
    void OnNativeTaskbarFrame(object sender,EventArgs args){
        if(!taskbarClock.IsRunning)return;
        if(closing||!IsVisible){StopTaskbarFrames();return;}
        double now=taskbarClock.Elapsed.TotalSeconds;
        int bottom=ScreenEdge.NativeBottom(nativeMonitor,nativeWorkBottom);
        if(bottom!=dockBottomPixels)watchTaskbarUntil=now+.40;
        dockBottomPixels=bottom;
        if(HoldForShelfInput(Forms.Cursor.Position))return;
        visualBottom=FollowTaskbar(visualBottom,bottom,ref taskbarVelocity,now-lastTaskbarFrame);
        lastTaskbarFrame=now;
        PositionAboveTaskbar();
        if(now>=watchTaskbarUntil&&visualBottom==bottom)StopTaskbarFrames();
    }
}
