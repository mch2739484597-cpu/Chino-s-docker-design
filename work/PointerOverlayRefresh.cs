using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;

// Driver OSDs can temporarily cover the whole monitor even when the visible
// notification occupies only a corner. Leave these HWNDs entirely with the
// driver, then invalidate the underlying windows without erasing or activating.
internal sealed class PointerOverlayRefresh : IDisposable {
    delegate void EventProc(IntPtr hook,uint evt,IntPtr hwnd,int obj,int child,uint thread,uint time);
    [DllImport("user32.dll")] static extern IntPtr SetWinEventHook(uint first,uint last,IntPtr module,EventProc callback,uint pid,uint tid,uint flags);
    [DllImport("user32.dll")] static extern IntPtr GetDesktopWindow();
    const int Caption=0xc00000, Child=0x40000000, Tool=0x80, NoActivate=0x08000000, Topmost=8, Layered=0x80000;
    const uint Show=0x8002,Hide=0x8003,Destroy=0x8001,NameChanged=0x800c;
    const uint Invalidate=1,NoChildren=0x40,AllChildren=0x80,Frame=0x400;
    static readonly HashSet<string> drivers=new HashSet<string>(StringComparer.OrdinalIgnoreCase){
        "lghub","lghub_agent","lghub_system_tray","lcore","logioptionsplus_agent","logioptionsplus",
        "logioptionsmgr","logioverlay","logioptions","logioptionsui","rzsynapse","razer synapse",
        "steelseriesgg","steelseriesggclient","icue","corsair.service.cpuidremote"
    };
    static PointerOverlayRefresh instance;
    readonly HashSet<IntPtr> active=new HashSet<IntPtr>();
    readonly HwndSource source;
    readonly EventProc callback;
    readonly IntPtr events,names;
    readonly DispatcherTimer timer,batteryTimer;
    readonly HashSet<IntPtr> batteryCards=new HashSet<IntPtr>();
    bool trailingBatteryPaint;
    int last=unchecked(Environment.TickCount-500);
    bool disposed;
    internal PointerOverlayRefresh(HwndSource source){
        this.source=source;
        if(source==null)return;
        timer=new DispatcherTimer(DispatcherPriority.Background,source.Dispatcher);
        timer.Tick+=Paint;
        batteryTimer=new DispatcherTimer(DispatcherPriority.Background,source.Dispatcher);
        batteryTimer.Tick+=PaintBattery;
        source.AddHook(Message);
        callback=Event;
        events=SetWinEventHook(Destroy,Hide,IntPtr.Zero,callback,0,0,2);
        names=SetWinEventHook(NameChanged,NameChanged,IntPtr.Zero,callback,0,0,2);
        instance=this;
    }
    internal static bool Overlay(IntPtr h,string process=null){
        if(h==IntPtr.Zero)return false;
        int style=Desktop.GetWindowLong(h,-16),ex=Desktop.GetWindowLong(h,-20);
        if((style&Child)!=0||(style&Caption)==Caption||(ex&(Topmost|NoActivate|Layered|Tool))==0)return false;
        // Keep the full G HUB settings window eligible for ordinary animation.
        if((ex&(Tool|NoActivate|Topmost))==0&&(style&0x70000)!=0)return false;
        if(process==null){
            int pid;
            if(Desktop.GetWindowThreadProcessId(h,out pid)==0||pid<=0)return false;
            try{process=Path.GetFileNameWithoutExtension(WindowIdentity.Executable(IntPtr.Zero,pid));}
            catch(ArgumentException){return false;}
        }
        return process!=null&&drivers.Contains(process);
    }
    static bool Vendor(string text){
        if(String.IsNullOrWhiteSpace(text)||text.Length>240)return false;
        string name=text.ToLowerInvariant().Replace(" ","").Replace("_","").Replace("-","");
        return name.Contains("lghub")||name.Contains("logitechghub")||name.Contains("logighub")||
            name.Contains("罗技ghub")||name.Contains("logioptions")||name.Contains("logitechoptions")||
            name.Contains("logitechgaming")||name.Contains("razersynapse")||name.Contains("steelseriesgg")||
            name.Contains("corsairicue")||name=="ghub";
    }
    static bool Peripheral(string value){
        if(String.IsNullOrEmpty(value)||value.Length>512)return false;
        string s=value.ToLowerInvariant();
        return s.Contains("bluetooth")||s.Contains("蓝牙")||s.Contains("藍牙")||
            s.Contains("键盘")||s.Contains("鍵盤")||s.Contains("keyboard")||
            s.Contains("鼠标")||s.Contains("滑鼠")||s.Contains("mouse");
    }
    internal static bool BatteryNotice(string app,string appId,string[] lines){
        bool peripheral=Peripheral(app)||Peripheral(appId),low=false;
        foreach(var value in lines){
            if(String.IsNullOrWhiteSpace(value)||value.Length>512)continue;
            peripheral|=Peripheral(value);
            string s=value.ToLowerInvariant().Replace(" ","");
            low|=s.Contains("低电量")||s.Contains("低電量")||s.Contains("电量低")||s.Contains("電量低")||
                s.Contains("电量不足")||s.Contains("電量不足")||s.Contains("电量过低")||s.Contains("電量過低")||
                s.Contains("电池电量")||s.Contains("電池電量")||s.Contains("更换电池")||s.Contains("更換電池")||
                s.Contains("lowbattery")||s.Contains("batterylow")||s.Contains("batteryislow")||s.Contains("batteryisrunninglow");
        }
        return peripheral&&low;
    }
    // Bluetooth battery toasts belong to Windows. Keep their existing
    // placement, actions and privacy handling, and never retain their text.
    internal static void WatchBattery(IntPtr window){
        var current=instance;
        if(current==null||current.disposed||!current.source.Dispatcher.CheckAccess())return;
        if(window!=IntPtr.Zero)current.batteryCards.Add(window);
        current.ScheduleBattery();
    }
    void ScheduleBattery(){
        if(disposed||source.Dispatcher.HasShutdownStarted)return;
        trailingBatteryPaint=false;
        batteryTimer.Interval=TimeSpan.FromMilliseconds(75);
        batteryTimer.Start();
    }
    void PaintBattery(object sender,EventArgs args){
        batteryTimer.Stop();
        if(disposed||source.IsDisposed)return;
        // Coalesce UIA and notification-listener events. A second pass covers
        // the end of the shell's entrance/exit transition on slow displays.
        if(!trailingBatteryPaint){
            trailingBatteryPaint=true;
            batteryTimer.Interval=TimeSpan.FromMilliseconds(360);
            batteryTimer.Start();
        }
        var front=Desktop.GetForegroundWindow();
        int cloak;
        if(front==IntPtr.Zero||batteryCards.Contains(front)||!Desktop.IsWindowVisible(front)||
           Desktop.IsIconic(front)||DesktopIcons.Exclusive(front)||FullscreenSession.ForegroundGameCoversMonitor(front)||
           (FullscreenSession.NativePresentation(front)&&!Desktop.IsZoomed(front))||
           (Desktop.DwmGetWindowAttribute(front,14,out cloak,4)==0&&cloak!=0))return;
        // Only invalidate the foreground client and its child rendering surfaces.
        // Do not erase, move, activate, or synchronously paint another process.
        Desktop.RedrawWindow(front,IntPtr.Zero,IntPtr.Zero,Invalidate|Frame|AllChildren);
        var root=source.RootVisual as UIElement;if(root!=null)root.InvalidateVisual();
    }
    internal static bool DriverNotice(string app,string appId,string[] lines,IntPtr window){
        if(!Vendor(app)&&!Vendor(appId)&&!(window!=IntPtr.Zero&&lines.Length>0&&Vendor(lines[0])))return false;
        bool hint=false;
        foreach(var value in lines){
            if(String.IsNullOrEmpty(value)||value.Length>512)continue;
            string s=value.ToLowerInvariant().Replace(" ","");
            if(s.Contains("dpi")||s.Contains("capslock")||s.Contains("大小写")||s.Contains("大写锁定")||
               s.Contains("大寫鎖定")||s.Contains("鼠标灵敏度")||s.Contains("滑鼠靈敏度")){hint=true;break;}
        }
        if(!hint)return false;
        var current=instance;
        if(current!=null&&!current.disposed&&current.source.Dispatcher.CheckAccess()){
            if(window!=IntPtr.Zero)current.active.Add(window);
            current.Schedule();
        }
        return true;
    }
    void Event(IntPtr hook,uint evt,IntPtr h,int obj,int child,uint thread,uint time){
        if(disposed||obj!=0||child!=0||h==IntPtr.Zero)return;
        if(evt==Destroy||evt==Hide){
            if(batteryCards.Remove(h))ScheduleBattery();
            if(active.Remove(h))Schedule();
            return;
        }
        if(evt==NameChanged){if(active.Contains(h))Schedule();return;}
        if(evt==Show&&Overlay(h)){active.Add(h);Schedule();}
    }
    IntPtr Message(IntPtr h,int message,IntPtr wParam,IntPtr lParam,ref bool handled){
        // WM_SETTINGCHANGE carries a SystemParametersInfo action. Mouse drivers
        // need not change display scaling when they change sensor sensitivity.
        long action=wParam.ToInt64();
        if(message==0x1a&&(action==4||action==0x71||action==0x57||action==0x5d)||
           message==0x7e||message==0x2e0||message==0x31e)Schedule();
        return IntPtr.Zero;
    }
    void Schedule(){
        if(disposed||timer.IsEnabled||source.Dispatcher.HasShutdownStarted)return;
        uint elapsed=unchecked((uint)(Environment.TickCount-last));
        timer.Interval=TimeSpan.FromMilliseconds(elapsed<320?Math.Max(45,320-(int)elapsed):45);
        timer.Start();
    }
    void Paint(object sender,EventArgs args){
        timer.Stop();
        if(disposed||source.IsDisposed)return;
        last=Environment.TickCount;
        var front=Desktop.GetForegroundWindow();
        if(DesktopIcons.Exclusive(front)||FullscreenSession.ForegroundGameCoversMonitor(front)||
           FullscreenSession.NativePresentation(front)&&!Desktop.IsZoomed(front))return;
        Desktop.RedrawWindow(GetDesktopWindow(),IntPtr.Zero,IntPtr.Zero,Invalidate|NoChildren);
        Desktop.EnumWindows((h,p)=>{
            int cloak;
            if(!Desktop.IsWindowVisible(h)||Desktop.IsIconic(h)||active.Contains(h)||
               ((Desktop.GetWindowLong(h,-20)&(NoActivate|Tool))!=0&&!DesktopIcons.DesktopRoot(h))||
               (FullscreenSession.NativePresentation(h)&&!Desktop.IsZoomed(h)&&!DesktopIcons.DesktopRoot(h))||
               Desktop.DwmGetWindowAttribute(h,14,out cloak,4)==0&&cloak!=0)return true;
            Desktop.RedrawWindow(h,IntPtr.Zero,IntPtr.Zero,Invalidate|Frame|AllChildren);
            return true;
        },IntPtr.Zero);
        var root=source.RootVisual as UIElement;if(root!=null)root.InvalidateVisual();
    }
    public void Dispose(){
        if(disposed)return;
        disposed=true;
        if(instance==this)instance=null;
        if(source==null)return;
        timer.Stop();timer.Tick-=Paint;
        batteryTimer.Stop();batteryTimer.Tick-=PaintBattery;batteryCards.Clear();
        if(!source.IsDisposed)source.RemoveHook(Message);
        if(events!=IntPtr.Zero)Desktop.UnhookWinEvent(events);
        if(names!=IntPtr.Zero)Desktop.UnhookWinEvent(names);
        active.Clear();
    }
}
