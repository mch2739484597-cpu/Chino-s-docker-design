using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;

// Keep the window identity across a minimize: an iconic window's rectangle
// cannot tell us which display mode it will restore into.
internal static class FullscreenSession {
    sealed class Entry {
        internal uint Thread;
        internal int Process;
        internal int WindowedSince;
        internal bool Game;
    }
    static readonly Dictionary<IntPtr,Entry> sessions=new Dictionary<IntPtr,Entry>();
    static readonly object gate=new object();
    static IntPtr lastWindow;
    static int lastPid;
    static IntPtr foregroundGame;
    static bool repaintAfterGame;
    static int frontSince;
    static readonly int ownPid=System.Diagnostics.Process.GetCurrentProcess().Id;
    internal static bool NativePresentation(IntPtr window){
        lock(gate){
            Entry entry;
            if(window==IntPtr.Zero||!sessions.TryGetValue(window,out entry))return false;
            int pid;
            if(Desktop.GetWindowThreadProcessId(window,out pid)==entry.Thread&&pid==entry.Process)return true;
            sessions.Remove(window);return false;
        }
    }
    // A custom, resizable maximized frame can have been classified as a
    // presentation immediately before minimization. Keep the game/exclusive
    // decision even though the minimized HWND no longer owns the foreground.
    internal static bool UseNativeSwitch(IntPtr window){
        if(!NativePresentation(window))return false;
        if(!Desktop.IsIconic(window))return true;
        lock(gate){
            Entry entry;
            if(!sessions.TryGetValue(window,out entry)||entry.Game)return true;
        }
        const int resizeAndMaximize=0x40000|0x10000;
        return (Desktop.GetWindowLong(window,-16)&resizeAndMaximize)!=resizeAndMaximize &&
               !WindowFrame.RestoresMaximized(window);
    }
    internal static bool MaximizedFrame(IntPtr window){
        const int resizeAndMaximize=0x40000|0x10000;
        return Desktop.IsZoomed(window)||(Desktop.GetWindowLong(window,-16)&resizeAndMaximize)==resizeAndMaximize;
    }
    internal static bool AllowsTaskbarReveal(IntPtr window){
        if(DesktopIcons.Exclusive(window)||ForegroundGameCoversMonitor(window))return false;
        if(!NativePresentation(window))return true;
        // A maximized custom frame can cover every monitor pixel. The historical
        // presentation flag may also survive briefly after leaving real full screen.
        return MaximizedFrame(window);
    }
    internal static bool ForegroundGameCoversMonitor(IntPtr window){
        if(window==IntPtr.Zero||System.Threading.Interlocked.CompareExchange(ref foregroundGame,IntPtr.Zero,IntPtr.Zero)!=window)return false;
        Desktop.Rect rect;
        if(!Desktop.GetWindowRect(window,out rect)||Desktop.IsIconic(window))return false;
        var monitor=System.Windows.Forms.Screen.FromHandle(window).Bounds;
        return rect.Left<=monitor.Left+1&&rect.Top<=monitor.Top+1&&rect.Right>=monitor.Right-1&&rect.Bottom>=monitor.Bottom-1;
    }
    internal static void Observe(IntPtr window){
        int pid;
        uint thread=Desktop.GetWindowThreadProcessId(window,out pid);
        if(thread==0||Desktop.IsIconic(window))return;
        if(window!=lastWindow||pid!=lastPid){
            lastWindow=window;lastPid=pid;frontSince=Environment.TickCount;
            var exe=Path.GetFileName(WindowIdentity.Executable(IntPtr.Zero,pid))??"";
            bool gameProcess=exe.Equals("cs2.exe",StringComparison.OrdinalIgnoreCase)||
                exe.Equals("r5apex.exe",StringComparison.OrdinalIgnoreCase)||
                exe.Equals("r5apex_dx12.exe",StringComparison.OrdinalIgnoreCase);
            System.Threading.Interlocked.Exchange(ref foregroundGame,gameProcess?window:IntPtr.Zero);
            lock(gate){
                foreach(var key in new List<IntPtr>(sessions.Keys)){
                    Entry old=sessions[key];int owner;
                    if(Desktop.GetWindowThreadProcessId(key,out owner)!=old.Thread||owner!=old.Process)sessions.Remove(key);
                    else if(key!=window)old.WindowedSince=0;
                }
            }
        }
        bool exclusive=DesktopIcons.Exclusive(window);
        bool game=ForegroundGameCoversMonitor(window)||exclusive;
        bool full=game||(!Desktop.IsZoomed(window)&&DesktopIcons.Fullscreen(window));
        if(game){
            repaintAfterGame=true;frontSince=Environment.TickCount;
        }else if(repaintAfterGame&&!full&&pid!=ownPid&&Desktop.IsWindowVisible(window)&&
                 unchecked((uint)(Environment.TickCount-frontSince))>=300){
            var cls=new System.Text.StringBuilder(80);Desktop.GetClassName(window,cls,cls.Capacity);
            string windowClass=cls.ToString();
            if(windowClass!="Progman"&&windowClass!="WorkerW"&&!windowClass.StartsWith("Shell_",StringComparison.Ordinal)&&
               (Desktop.GetWindowLong(window,-20)&(0x80|0x08000000))==0){
                // The launcher can retain invalid child surfaces after the display mode changes.
                // Let its UI repaint asynchronously using its own current layout and DPI.
                repaintAfterGame=false;
                Desktop.RedrawWindow(window,IntPtr.Zero,IntPtr.Zero,0x481);
            }
        }
        lock(gate){
            Entry entry;sessions.TryGetValue(window,out entry);
            if(entry!=null&&(entry.Thread!=thread||entry.Process!=pid)){sessions.Remove(window);entry=null;}
            if(full){
                if(entry==null)sessions[window]=entry=new Entry{Thread=thread,Process=pid};
                entry.Game=game;
                entry.WindowedSince=0;
            }else if(entry!=null){
                int now=Environment.TickCount;
                if(entry.WindowedSince==0)entry.WindowedSince=now;
                else if(unchecked((uint)(now-entry.WindowedSince))>=1000)sessions.Remove(window);
            }
        }
    }
}
