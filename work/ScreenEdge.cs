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
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern uint RegisterWindowMessage(string message);
    [DllImport("user32.dll")]static extern bool SetWindowPos(IntPtr h,IntPtr after,int x,int y,int width,int height,uint flags);
    internal static bool NativeAutoHide(){
        var d=new Data{Size=(uint)Marshal.SizeOf(typeof(Data))};
        return (SHAppBarMessage(4,ref d).ToUInt64()&1)!=0;
    }
    internal static void SetNativeAutoHide(bool enabled){
        var d=new Data{Size=(uint)Marshal.SizeOf(typeof(Data))};
        long flags=(long)SHAppBarMessage(4,ref d).ToUInt64();
        d.Param=new IntPtr(enabled?flags|1:flags&~1L);SHAppBarMessage(10,ref d);
    }
    readonly HwndSource source;
    readonly bool top;
    readonly Window window;
    readonly uint restart=RegisterWindowMessage("TaskbarCreated");
    bool registered,pending,disposed;
    Desktop.Rect reserved;
    delegate void MoveEvent(IntPtr hook,uint kind,IntPtr h,int obj,int child,uint thread,uint time);
    [DllImport("user32.dll")]static extern IntPtr SetWinEventHook(uint first,uint last,IntPtr module,MoveEvent cb,uint pid,uint thread,uint flags);
    [DllImport("user32.dll")]static extern bool UnhookWinEvent(IntPtr hook);
    [DllImport("user32.dll")]static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")]static extern bool IsZoomed(IntPtr h);
    readonly MoveEvent moveCallback;
    IntPtr moveHook,moving,lastFixed;
    System.Drawing.Rectangle startBounds,lastOverlap;
    bool CaptionWindow(IntPtr h){
        if(h==IntPtr.Zero||h!=Desktop.GetForegroundWindow()||!Desktop.IsWindowVisible(h)||Desktop.IsIconic(h))return false;
        int style=Desktop.GetWindowLong(h,-16);
        bool caption=(style&0xc00000)==0xc00000;
        bool customFrame=(style&0x40000)!=0&&(Desktop.GetWindowLong(h,-20)&0x80)==0;
        return (style&0x40000000)==0&&(caption||customFrame)&&System.Windows.Forms.Screen.FromHandle(h).Primary&&!DesktopIcons.Fullscreen(h);
    }
    void MoveChanged(IntPtr hook,uint kind,IntPtr h,int obj,int child,uint thread,uint time){
        if(disposed)return;
        if(kind==10){moving=h;startBounds=WindowFrame.DisplayBounds(h);return;}
        if(moving!=h)return;
        moving=IntPtr.Zero;lastFixed=IntPtr.Zero;
        if(!CaptionWindow(h)||!registered||IsZoomed(h))return;
        var p=System.Windows.Forms.Cursor.Position;
        var bounds=WindowFrame.DisplayBounds(h);
        if(bounds.Size==startBounds.Size&&bounds.Location!=startBounds.Location&&p.X>=reserved.Left&&p.X<reserved.Right&&
           p.Y>=reserved.Top&&p.Y<=reserved.Bottom+2&&(Desktop.GetWindowLong(h,-16)&0x10000)!=0){
            Desktop.ShowWindowAsync(h,3);return;
        }
        ProtectCaption(h);
    }
    void ProtectCaption(IntPtr h){
        if(moving!=IntPtr.Zero||GetAsyncKeyState(1)<0||!CaptionWindow(h))return;
        var frame=WindowFrame.DisplayBounds(h);
        if(frame.IsEmpty||frame.Top>=reserved.Bottom||frame.Bottom<=reserved.Top){lastFixed=IntPtr.Zero;return;}
        if(lastFixed==h&&frame==lastOverlap)return;
        Desktop.Rect r;if(!Desktop.GetWindowRect(h,out r))return;
        int delta=reserved.Bottom-frame.Top;
        lastFixed=h;lastOverlap=frame;
        int height=r.Bottom-r.Top;
        if(IsZoomed(h))height=Math.Max(1,height-delta);
        SetWindowPos(h,IntPtr.Zero,r.Left,r.Top+delta,r.Right-r.Left,height,0x4014);
    }
    internal void Align(){
        Desktop.Rect actual;
        if(!top||disposed||!registered||reserved.Bottom<=reserved.Top||Desktop.IsIconic(source.Handle)||
           !Desktop.GetWindowRect(source.Handle,out actual))return;
        ProtectCaption(Desktop.GetForegroundWindow());
        if(actual.Left!=reserved.Left||actual.Top!=reserved.Top||actual.Right!=reserved.Right||actual.Bottom!=reserved.Bottom)
            SetWindowPos(source.Handle,IntPtr.Zero,reserved.Left,reserved.Top,reserved.Right-reserved.Left,reserved.Bottom-reserved.Top,0x214);
    }
    const int Changed=0x812B;
    Data DataFor(){return new Data{Size=(uint)Marshal.SizeOf(typeof(Data)),Handle=source.Handle,Edge=top?1u:3u,Callback=Changed};}
    public ScreenEdge(Window w,bool top){
        window=w;this.top=top;source=HwndSource.FromHwnd(new WindowInteropHelper(w).EnsureHandle());source.AddHook(Message);Register();
        if(top){moveCallback=MoveChanged;moveHook=SetWinEventHook(10,11,IntPtr.Zero,moveCallback,0,0,2);}
    }
    void Register(){var d=DataFor();registered=SHAppBarMessage(0,ref d)!=UIntPtr.Zero;if(registered)Layout();}
    void Layout(){
        if(disposed||!registered)return;
        var bounds=System.Windows.Forms.Screen.PrimaryScreen.Bounds;
        var scale=source.CompositionTarget.TransformToDevice;
        int thickness=(int)Math.Ceiling((top?34:76)*scale.M22);
        var d=DataFor();d.Rect=new Desktop.Rect{Left=bounds.Left,Right=bounds.Right,Top=top?bounds.Top:bounds.Bottom-thickness,Bottom=top?bounds.Top+thickness:bounds.Bottom};
        SHAppBarMessage(2,ref d);
        if(top)d.Rect.Bottom=d.Rect.Top+thickness;
        else d.Rect.Top=d.Rect.Bottom-thickness;
        SHAppBarMessage(3,ref d);
        if(top){
            reserved=d.Rect;
            window.Left=d.Rect.Left/scale.M11;window.Top=d.Rect.Top/scale.M22;
            window.Width=(d.Rect.Right-d.Rect.Left)/scale.M11;window.Height=(d.Rect.Bottom-d.Rect.Top)/scale.M22;
            Align();
        }
    }
    IntPtr Message(IntPtr h,int msg,IntPtr wp,IntPtr lp,ref bool handled){
        if((uint)msg==restart){registered=false;window.Dispatcher.BeginInvoke(new Action(()=>{if(!disposed)Register();}));}
        if(!pending && (msg==Changed&&wp.ToInt32()==1 || msg==126 || msg==736)){
            pending=true;window.Dispatcher.BeginInvoke(DispatcherPriority.Background,new Action(()=>{Layout();pending=false;}));
        }
        return IntPtr.Zero;
    }
    public void Dispose(){disposed=true;if(moveHook!=IntPtr.Zero)UnhookWinEvent(moveHook);source.RemoveHook(Message);if(registered){var d=DataFor();SHAppBarMessage(1,ref d);registered=false;}}
}
