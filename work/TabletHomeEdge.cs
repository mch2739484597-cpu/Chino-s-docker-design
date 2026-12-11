using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Runtime.InteropServices;

internal sealed class TabletHomeEdge : TabletEdgeWindow {
    [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr window,int index,int value);
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(System.Drawing.Point point);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hwnd,IntPtr after,int x,int y,int cx,int cy,uint flags);
    delegate void ForegroundEvent(IntPtr hook,uint evt,IntPtr window,int obj,int child,uint thread,uint time);
    [DllImport("user32.dll")] static extern IntPtr SetWinEventHook(uint first,uint last,IntPtr module,ForegroundEvent callback,uint process,uint thread,uint flags);
    [DllImport("user32.dll")] static extern bool UnhookWinEvent(IntPtr hook);
    readonly ForegroundEvent foregroundEvent;
    readonly Border center;
    readonly Grid gestureArea;
    readonly Action returnHome;
    DateTime guardUntil,lastDismissal;
    bool capturedGesture,completedGesture,homeAfterStart,nativeTaskbarExposed;
    [StructLayout(LayoutKind.Sequential)] struct CursorInfo {
        public int Size,Flags; public IntPtr Cursor; public System.Drawing.Point Position;
    }
    [DllImport("user32.dll")] static extern bool GetCursorInfo(ref CursorInfo cursor);
    internal override void SetAppVisible(bool showHandle){center.Visibility=showHandle?Visibility.Visible:Visibility.Collapsed;}
    // Explorer can open Start after release, or take a touch before WPF receives it.
    internal override void CheckStart(){
        var now=DateTime.UtcNow;
        if(!IsVisible)return;
        var cursor=new CursorInfo{Size=Marshal.SizeOf(typeof(CursorInfo))};
        bool guarded=now<guardUntil;
        if(!guarded&&!homeAfterStart){
            if(nativeTaskbarExposed||DesktopIcons.RecentShellShortcut)return;
            if(!GetCursorInfo(ref cursor)||(cursor.Flags&2)==0)return;
            // During shell-owned gestures Windows leaves the mouse coordinates at their old location.
        }
        var front=Desktop.GetForegroundWindow();
        if(!ShellBars.IsStartOrSearch(front)){
            if(homeAfterStart){homeAfterStart=false;returnHome();}
            return;
        }
        if(now<lastDismissal.AddMilliseconds(220)||Desktop.GetForegroundWindow()!=front)return;
        lastDismissal=now;
        if(!guarded||(!capturedGesture&&!completedGesture))homeAfterStart=true;
        ShellBars.MediaKey(0x1b);
    }
    internal TabletHomeEdge(Action reveal,Action home){
        WindowStyle=WindowStyle.None;ResizeMode=ResizeMode.NoResize;AllowsTransparency=true;
        ShowInTaskbar=false;ShowActivated=false;Focusable=false;Topmost=true;
        Background=Brushes.Transparent;returnHome=home;
        Width=SystemParameters.PrimaryScreenWidth;Height=24;WindowStartupLocation=WindowStartupLocation.Manual;
        var indicator=new Border{Width=96,Height=4,CornerRadius=new CornerRadius(2),
            Background=new SolidColorBrush(Color.FromArgb(220,255,255,255)),
            Effect=new System.Windows.Media.Effects.DropShadowEffect{BlurRadius=4,ShadowDepth=1}};
        var hit=new SolidColorBrush(Color.FromArgb(1,0,0,0));
        center=new Border{Width=200,Background=hit,HorizontalAlignment=HorizontalAlignment.Center,Child=indicator};
        var edgeStrip=new Border{Height=8,VerticalAlignment=VerticalAlignment.Bottom,Background=hit};
        gestureArea=new Grid{Children={edgeStrip,center}};Content=gestureArea;
        IntPtr hook=IntPtr.Zero;
        foregroundEvent=(h,evt,w,obj,child,thread,time)=>{
            if(IsVisible&&w==Desktop.GetForegroundWindow())Dispatcher.BeginInvoke(new Action(CheckStart));
        };
        Closed+=(s,e)=>{if(hook!=IntPtr.Zero)UnhookWinEvent(hook);};
        SourceInitialized+=(s,e)=>{
            hook=SetWinEventHook(3,3,IntPtr.Zero,foregroundEvent,0,0,2);
            var hwnd=new WindowInteropHelper(this).Handle;
            HwndSource.FromHwnd(hwnd).AddHook(ShellBars.NoActivateOnClick);
            SetWindowLong(hwnd,-20,Desktop.GetWindowLong(hwnd,-20)|0x08000000|0x80);
        };
        Align();
        Stylus.SetIsPressAndHoldEnabled(this,false);
        Point start=new Point();TouchDevice finger=null;int? lastTouch=null;
        Action begin=()=>{capturedGesture=true;completedGesture=false;guardUntil=DateTime.UtcNow.AddSeconds(2);};
        Action<Point> finish=p=>{
            capturedGesture=false;
            var delta=start-p;
            if(delta.Y<14||delta.Y<Math.Abs(delta.X))return;
            completedGesture=true;guardUntil=DateTime.UtcNow.AddMilliseconds(1000);
            CheckStart();
            if(delta.Y>=90)home();else reveal();
        };
        PreviewTouchDown+=(s,e)=>{
            e.Handled=true;lastTouch=e.Timestamp;
            if(finger!=null||!e.TouchDevice.Capture(this))return;
            finger=e.TouchDevice;begin();start=e.GetTouchPoint(this).Position;
        };
        PreviewTouchMove+=(s,e)=>e.Handled=true;
        PreviewTouchUp+=(s,e)=>{
            e.Handled=true;lastTouch=e.Timestamp;if(finger!=e.TouchDevice)return;
            Point end=e.GetTouchPoint(this).Position;finger=null;e.TouchDevice.Capture(null);finish(end);
        };
        LostTouchCapture+=(s,e)=>{if(e.TouchDevice==finger){finger=null;capturedGesture=false;}};
        PreviewMouseLeftButtonDown+=(s,e)=>{
            e.Handled=true;if(TabletDesktop.PromotedTouch(e,lastTouch))return;
            if(CaptureMouse()){begin();start=e.GetPosition(this);}
        };
        PreviewMouseLeftButtonUp+=(s,e)=>{
            e.Handled=true;if(!IsMouseCaptured)return;
            Point end=e.GetPosition(this);ReleaseMouseCapture();finish(end);
        };
    }
    internal override void LeaveStatusBarClear(ShellBars bar){
        // Both windows can be topmost. Cut the shared pixels out of the home gesture
        // surface so taps and upward swipes starting on the status bar reach its controls.
        var area=new Rect(0,0,Width,Height);
        var shared=bar.AtBottom?bar.VisibleBarBounds:Rect.Empty;
        if(!shared.IsEmpty){shared.Offset(-Left,-Top);shared.Intersect(area);}
        if(shared==lastShared&&area==lastArea)return;
        lastArea=area;lastShared=shared;
        gestureArea.Clip=shared.IsEmpty?null:new CombinedGeometry(GeometryCombineMode.Exclude,
            new RectangleGeometry(area),new RectangleGeometry(shared));
    }
    Rect lastShared=Rect.Empty,lastArea=Rect.Empty;
    internal override void Align(){
        Width=SystemParameters.PrimaryScreenWidth;Left=0;
        var screen=System.Windows.Forms.Screen.PrimaryScreen.Bounds;
        int bottom=ScreenEdge.NativeBottom(screen,screen.Bottom);
        nativeTaskbarExposed=bottom<screen.Bottom-2;
        Top=bottom/VisualTreeHelper.GetDpi(this).DpiScaleY-Height;
        if(!IsVisible)return;
        var hwnd=new WindowInteropHelper(this).Handle;
        var point=new System.Drawing.Point(screen.Left+screen.Width/2,bottom-2);
        if(WindowFromPoint(point)!=hwnd)SetWindowPos(hwnd,new IntPtr(-1),0,0,0,0,0x13);
    }
}
