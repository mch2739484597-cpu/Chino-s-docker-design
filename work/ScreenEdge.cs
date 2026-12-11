using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;

internal sealed class ScreenEdge : IDisposable {
    [StructLayout(LayoutKind.Sequential)] struct Data {
        public uint Size; public IntPtr Handle; public uint Callback,Edge; public Desktop.Rect Rect; public IntPtr Param;
    }
    [DllImport("shell32.dll")] static extern UIntPtr SHAppBarMessage(uint message,ref Data data);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern IntPtr FindWindow(string cls,string title);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern IntPtr GetProp(IntPtr window,string name);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern uint RegisterWindowMessage(string message);
    [DllImport("user32.dll")]static extern bool SetWindowPos(IntPtr h,IntPtr after,int x,int y,int width,int height,uint flags);
    [DllImport("user32.dll")]static extern IntPtr WindowFromPoint(System.Drawing.Point point);
    [DllImport("user32.dll")]static extern IntPtr GetAncestor(IntPtr h,uint flags);
    [DllImport("user32.dll")]static extern bool ScreenToClient(IntPtr h,ref System.Drawing.Point point);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern bool PostMessage(IntPtr h,uint message,IntPtr wParam,IntPtr lParam);
    internal static bool ShouldReplaceTaskbar(DockFeature features){
        return (features&(DockFeature.Dock|DockFeature.ShowNativeTaskbar))==DockFeature.Dock;
    }
    static bool BottomTaskbar(System.Drawing.Rectangle screen,System.Drawing.Rectangle tray){
        return tray.Width>0&&tray.Height>0&&tray.Left<=screen.Left+2&&tray.Right>=screen.Right-2&&
            tray.Bottom>=screen.Bottom-2&&tray.Top>=screen.Top+screen.Height/2;
    }
    internal static int BottomWithTaskbar(System.Drawing.Rectangle screen,int workBottom,System.Drawing.Rectangle tray){
        return BottomTaskbar(screen,tray)?Math.Min(screen.Bottom,tray.Top):workBottom;
    }
    static bool ReadTaskbar(IntPtr h,out System.Drawing.Rectangle tray){
        tray=System.Drawing.Rectangle.Empty;
        Desktop.Rect rect; int cloak;
        if(h==IntPtr.Zero||!Desktop.IsWindowVisible(h)||GetProp(h,"LumaDock.ShellRegion")!=IntPtr.Zero||
            !Desktop.GetWindowRect(h,out rect)||(Desktop.DwmGetWindowAttribute(h,14,out cloak,4)==0&&cloak!=0))return false;
        tray=System.Drawing.Rectangle.FromLTRB(rect.Left,rect.Top,rect.Right,rect.Bottom);
        return true;
    }
    internal static bool TaskbarOwnsPoint(IntPtr tray,int x,int y){
        if(tray==IntPtr.Zero)return false;
        var hit=WindowFromPoint(new System.Drawing.Point(x,y));
        return hit==tray||hit!=IntPtr.Zero&&(GetAncestor(hit,2)==tray||GetAncestor(hit,3)==tray);
    }
    internal static int VisibleNativeBottom(IntPtr h,System.Drawing.Rectangle screen,int workBottom){
        System.Drawing.Rectangle tray;
        if(!ReadTaskbar(h,out tray))return screen.Bottom;
        if(!BottomTaskbar(screen,tray))return workBottom;
        int top=BottomWithTaskbar(screen,workBottom,tray);
        if(top>=screen.Bottom)return screen.Bottom;
        Desktop.Rect region;
        int kind=GetWindowRgnBox(h,out region);
        if(kind==1)return screen.Bottom; // An empty window region is still WS_VISIBLE.
        if(kind>1)top=Math.Min(screen.Bottom,Math.Max(top,tray.Top+region.Top));
        if(top>=screen.Bottom)return screen.Bottom;
        int y=top+(screen.Bottom-top)/2;
        // A maximized app can cover the Explorer HWND while its old work-area
        // reservation survives. Sample across the strip so a floating widget or
        // the Dock passing over its centre does not hide a genuinely exposed bar.
        return TaskbarOwnsPoint(h,screen.Left+screen.Width/8,y)||
            TaskbarOwnsPoint(h,screen.Right-1-screen.Width/8,y)||
            TaskbarOwnsPoint(h,screen.Left+screen.Width/2,y)?top:screen.Bottom;
    }
    internal static int NativeBottom(System.Drawing.Rectangle screen,int workBottom){
        return VisibleNativeBottom(PrimaryTaskbar(),screen,workBottom);
    }
    internal static void RevealNativeTaskbarAtEdge(IntPtr h,System.Drawing.Rectangle screen,System.Drawing.Point mouse){
        if(!DockShelfOverlap.AtBottomEdge(mouse,screen))return;
        System.Drawing.Rectangle tray;
        if(!ReadTaskbar(h,out tray)||!BottomTaskbar(screen,tray))return;
        if(!TaskbarOwnsPoint(h,mouse.X,mouse.Y)){
            // Stay in Explorer's existing z-order band, without taking focus,
            // showing a hidden window, or changing its auto-hide preference.
            var band=(Desktop.GetWindowLong(h,-20)&8)!=0?new IntPtr(-1):IntPtr.Zero;
            SetWindowPos(h,band,0,0,0,0,0x4213); // ASYNC | NOOWNERZORDER | NOACTIVATE | NOMOVE | NOSIZE
        }else if(tray.Top<screen.Bottom-2)return;
        var point=mouse;
        if(ScreenToClient(h,ref point))
            PostMessage(h,0x0200,IntPtr.Zero,new IntPtr(unchecked((point.X&65535)|(Math.Max(0,point.Y)<<16))));
    }
    internal static IntPtr PrimaryTaskbar(){return FindWindow("Shell_TrayWnd",null);}
    internal static bool NativeAutoHide(){
        var d=new Data{Size=(uint)Marshal.SizeOf(typeof(Data))};
        return (SHAppBarMessage(4,ref d).ToUInt64()&1)!=0;
    }
    internal static void SetNativeAutoHide(bool enabled){
        var d=new Data{Size=(uint)Marshal.SizeOf(typeof(Data)),Handle=FindWindow("Shell_TrayWnd",null)};
        if(d.Handle==IntPtr.Zero)return;
        long flags=(long)SHAppBarMessage(4,ref d).ToUInt64();
        d.Param=new IntPtr(enabled?flags|1:flags&~1L);SHAppBarMessage(10,ref d);
    }
    // Reserve just the part of the keyboard not already excluded by Windows.
    internal sealed class KeyboardSpace : IDisposable {
        readonly HwndSource host=new HwndSource(new HwndSourceParameters("Chino 平板键盘工作区"){
            WindowStyle=unchecked((int)0x80000000),ExtendedWindowStyle=0x08000080,Width=1,Height=1});
        bool registered;
        internal void Fit(System.Drawing.Rectangle monitor,int top){
            var d=new Data{Size=(uint)Marshal.SizeOf(typeof(Data)),Handle=host.Handle,Edge=3};
            if(!registered){registered=SHAppBarMessage(0,ref d)!=UIntPtr.Zero;if(!registered)return;}
            d.Rect=new Desktop.Rect{Left=monitor.Left,Top=top,Right=monitor.Right,Bottom=monitor.Bottom};
            SHAppBarMessage(2,ref d);
            d.Rect.Top=Math.Min(d.Rect.Bottom,top);
            SHAppBarMessage(3,ref d);
        }
        public void Dispose(){
            if(registered){var d=new Data{Size=(uint)Marshal.SizeOf(typeof(Data)),Handle=host.Handle};SHAppBarMessage(1,ref d);}
            host.Dispose();
        }
    }
    readonly HwndSource source;
    readonly bool top;
    readonly Window window;
    readonly uint restart=RegisterWindowMessage("TaskbarCreated");
    bool registered,pending,disposed;
    Desktop.Rect reserved;
    int thickness;
    delegate void MoveEvent(IntPtr hook,uint kind,IntPtr h,int obj,int child,uint thread,uint time);
    [DllImport("user32.dll")]static extern IntPtr SetWinEventHook(uint first,uint last,IntPtr module,MoveEvent cb,uint pid,uint thread,uint flags);
    [DllImport("user32.dll")]static extern bool UnhookWinEvent(IntPtr hook);
    [DllImport("user32.dll")]static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")]static extern bool IsZoomed(IntPtr h);
    [DllImport("user32.dll")]static extern int GetWindowRgnBox(IntPtr h,out Desktop.Rect bounds);
    readonly MoveEvent moveCallback;
    IntPtr moveHook,moving,lastFixed;
    System.Drawing.Rectangle startBounds,lastOverlap;
    static readonly int ownPid=System.Diagnostics.Process.GetCurrentProcess().Id;
    static bool ApplicationOnBarMonitor(IntPtr h){
        int pid;
        if(h==IntPtr.Zero||!Desktop.IsWindowVisible(h)||Desktop.IsIconic(h)||
           Desktop.GetWindowThreadProcessId(h,out pid)==0||pid==ownPid||!System.Windows.Forms.Screen.FromHandle(h).Primary)return false;
        var name=new System.Text.StringBuilder(80);Desktop.GetClassName(h,name,name.Capacity);
        string cls=name.ToString();
        return cls!="Progman"&&cls!="WorkerW"&&!cls.StartsWith("Shell_",StringComparison.Ordinal)&&
               (Desktop.GetWindowLong(h,-20)&(0x80|0x08000000))==0;
    }
    internal bool OverlapsBar(IntPtr h){
        return OverlapsUnreservedBar(h,source.Handle);
    }
    internal static bool OverlapsUnreservedBar(IntPtr h,IntPtr barWindow){
        Desktop.Rect bar;
        return ApplicationOnBarMonitor(h)&&Desktop.GetWindowRect(barWindow,out bar)&&Intersects(h,bar);
    }
    static bool Intersects(IntPtr h,Desktop.Rect bar){
        var frame=WindowFrame.DisplayBounds(h);
        return frame.Right>bar.Left&&frame.Left<bar.Right&&frame.Top<bar.Bottom&&frame.Bottom>bar.Top;
    }
    bool CaptionWindow(IntPtr h){
        if(!ApplicationOnBarMonitor(h)||FullscreenSession.NativePresentation(h)||DesktopIcons.Exclusive(h))return false;
        int style=Desktop.GetWindowLong(h,-16);
        bool caption=(style&0xc00000)==0xc00000;
        bool customFrame=(style&0x40000)!=0&&(Desktop.GetWindowLong(h,-20)&0x80)==0;
        return (style&0x40000000)==0&&(caption||customFrame)&&(IsZoomed(h)||!DesktopIcons.Fullscreen(h));
    }
    void MoveChanged(IntPtr hook,uint kind,IntPtr h,int obj,int child,uint thread,uint time){
        if(disposed)return;
        if(kind==10){moving=h;startBounds=WindowFrame.DisplayBounds(h);return;}
        if(moving!=h)return;
        moving=IntPtr.Zero;lastFixed=IntPtr.Zero;
        if(h!=Desktop.GetForegroundWindow()||!CaptionWindow(h)||!registered||IsZoomed(h))return;
        var p=System.Windows.Forms.Cursor.Position;
        var bounds=WindowFrame.DisplayBounds(h);
        if(bounds.Size==startBounds.Size&&bounds.Location!=startBounds.Location&&p.X>=reserved.Left&&p.X<reserved.Right&&
           p.Y>=reserved.Top&&p.Y<=reserved.Bottom+2&&(Desktop.GetWindowLong(h,-16)&0x10000)!=0){
            Desktop.ShowWindowAsync(h,3);return;
        }
        ProtectCaption(h);
    }
    int lastAttempt,modeChanged;
    bool retryUsed;
    bool modeSettling;
    void ProtectCaption(IntPtr h){
        if(modeSettling||moving!=IntPtr.Zero||GetAsyncKeyState(1)<0||!CaptionWindow(h))return;
        var frame=WindowFrame.DisplayBounds(h);
        if(frame.IsEmpty||frame.Top>=reserved.Bottom||frame.Bottom<=reserved.Top){lastFixed=IntPtr.Zero;return;}
        int now=Environment.TickCount;
        if(lastFixed==h&&frame==lastOverlap){
            if(retryUsed||unchecked((uint)(now-lastAttempt))<1200)return;
            retryUsed=true;
        }else retryUsed=false;
        Desktop.Rect r;if(!Desktop.GetWindowRect(h,out r))return;
        int delta=reserved.Bottom-frame.Top;
        lastFixed=h;lastOverlap=frame;lastAttempt=now;
        // Do not post a size sampled before the client finished its own layout.
        // Only maximized, resizable desktop windows need their bottom edge preserved.
        if(IsZoomed(h)){
            Desktop.Rect clip;
            if((Desktop.GetWindowLong(h,-16)&0x40000)==0||GetWindowRgnBox(h,out clip)!=0)return;
            if(frame.Height<=delta)return;
            SetWindowPos(h,IntPtr.Zero,r.Left,r.Top+delta,r.Right-r.Left,r.Bottom-r.Top-delta,0x4014);
        }else SetWindowPos(h,IntPtr.Zero,r.Left,r.Top+delta,0,0,0x4015);
    }
    internal void Align(){
        Desktop.Rect actual;
        if(disposed||!registered||Desktop.IsIconic(source.Handle)||
           !Desktop.GetWindowRect(source.Handle,out actual))return;
        if(modeSettling){
            var front=Desktop.GetForegroundWindow();
            if(FullscreenSession.NativePresentation(front)&&DesktopIcons.Fullscreen(front)){
                modeChanged=Environment.TickCount;return;
            }
            if(unchecked((uint)(Environment.TickCount-modeChanged))<600)return;
            modeSettling=false;Layout();return;
        }
        var scale=source.CompositionTarget.TransformToDevice;
        if(thickness!=(int)Math.Ceiling(window.Height*scale.M22)){Layout();return;}
        if(reserved.Bottom<=reserved.Top)return;
        if(top)ProtectCaption(Desktop.GetForegroundWindow());
        if(actual.Left!=reserved.Left||actual.Top!=reserved.Top||actual.Right!=reserved.Right||actual.Bottom!=reserved.Bottom)
            SetWindowPos(source.Handle,IntPtr.Zero,reserved.Left,reserved.Top,reserved.Right-reserved.Left,reserved.Bottom-reserved.Top,0x214);
    }
    const int Changed=0x812B;
    Data DataFor(){return new Data{Size=(uint)Marshal.SizeOf(typeof(Data)),Handle=source.Handle,Edge=top?1u:3u,Callback=Changed};}
    public ScreenEdge(Window w,bool top){
        window=w;this.top=top;
        source=HwndSource.FromHwnd(new WindowInteropHelper(w).EnsureHandle());source.AddHook(Message);Register();
        if(top){moveCallback=MoveChanged;moveHook=SetWinEventHook(10,11,IntPtr.Zero,moveCallback,0,0,2);}
    }
    void Register(){var d=DataFor();registered=SHAppBarMessage(0,ref d)!=UIntPtr.Zero;if(registered)Layout();}
    void Layout(){
        if(disposed||!registered||modeSettling)return;
        var front=Desktop.GetForegroundWindow();
        if(top&&FullscreenSession.NativePresentation(front)&&DesktopIcons.Fullscreen(front)){
            modeSettling=true;modeChanged=Environment.TickCount;return;
        }
        var bounds=System.Windows.Forms.Screen.PrimaryScreen.Bounds;
        var scale=source.CompositionTarget.TransformToDevice;
        thickness=(int)Math.Ceiling(window.Height*scale.M22);
        var d=DataFor();d.Rect=new Desktop.Rect{Left=bounds.Left,Right=bounds.Right,Top=top?bounds.Top:bounds.Bottom-thickness,Bottom=top?bounds.Top+thickness:bounds.Bottom};
        SHAppBarMessage(2,ref d);
        if(top)d.Rect.Bottom=d.Rect.Top+thickness;
        else d.Rect.Top=d.Rect.Bottom-thickness;
        SHAppBarMessage(3,ref d);
        reserved=d.Rect;
        if(!top){
            int width=Math.Min(reserved.Right-reserved.Left,(int)Math.Round(560*scale.M11));
            reserved.Left+=(reserved.Right-reserved.Left-width)/2;
            reserved.Right=reserved.Left+width;
        }
        window.Left=reserved.Left/scale.M11;window.Top=reserved.Top/scale.M22;
        window.Width=(reserved.Right-reserved.Left)/scale.M11;
        Align();
    }
    IntPtr Message(IntPtr h,int msg,IntPtr wp,IntPtr lp,ref bool handled){
        if((uint)msg==restart){registered=false;window.Dispatcher.BeginInvoke(new Action(()=>{if(!disposed)Register();}));}
        if(msg==126||msg==736){
            modeSettling=true;modeChanged=Environment.TickCount;lastFixed=IntPtr.Zero;
        }
        if(!pending && (msg==Changed&&wp.ToInt32()==1 || msg==126 || msg==736)){
            pending=true;window.Dispatcher.BeginInvoke(DispatcherPriority.Background,new Action(()=>{Layout();pending=false;}));
        }
        return IntPtr.Zero;
    }
    public void Dispose(){disposed=true;if(moveHook!=IntPtr.Zero)UnhookWinEvent(moveHook);source.RemoveHook(Message);if(registered){var d=DataFor();SHAppBarMessage(1,ref d);registered=false;}}
}
