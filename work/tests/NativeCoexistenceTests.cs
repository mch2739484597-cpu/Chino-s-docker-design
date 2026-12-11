using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Drawing=System.Drawing;
using Forms=System.Windows.Forms;

// Exercise the real Dock and the native HWND stacking order on a desktop that
// never becomes the user's input desktop. Do not modify Explorer's appbar state.
internal static class NativeCoexistenceTests {
    const BindingFlags Members=BindingFlags.NonPublic|BindingFlags.Instance|BindingFlags.Static;
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)] struct WindowClass {
        public uint Style;public IntPtr Proc;public int ClassBytes,WindowBytes;
        public IntPtr Instance,Icon,Cursor,Background;public string Menu,Name;
    }
    [DllImport("user32",CharSet=CharSet.Unicode,SetLastError=true)]static extern IntPtr CreateDesktop(string name,IntPtr device,IntPtr mode,int flags,int access,IntPtr security);
    [DllImport("user32")]static extern bool CloseDesktop(IntPtr desktop);
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)] struct Startup {
        public int Size; public string Reserved,Desktop,Title; public int X,Y,Width,Height,XCount,YCount,Fill,Flags;
        public short Show,ReservedSize;public IntPtr ReservedData,In,Out,Error;
    }
    [StructLayout(LayoutKind.Sequential)] struct Handles {public IntPtr Process,Thread;public int ProcessId,ThreadId;}
    [DllImport("kernel32",CharSet=CharSet.Unicode,SetLastError=true)]static extern bool CreateProcess(string exe,System.Text.StringBuilder args,IntPtr processSecurity,IntPtr threadSecurity,bool inherit,uint flags,IntPtr env,string cwd,ref Startup start,out Handles child);
    [DllImport("kernel32")]static extern uint WaitForSingleObject(IntPtr h,uint timeout);
    [DllImport("kernel32")]static extern bool GetExitCodeProcess(IntPtr h,out int code);
    [DllImport("kernel32")]static extern bool TerminateProcess(IntPtr h,uint code);
    [DllImport("kernel32")]static extern bool CloseHandle(IntPtr h);
    [DllImport("user32")]static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
    [DllImport("user32",CharSet=CharSet.Unicode,SetLastError=true)]static extern ushort RegisterClass(ref WindowClass cls);
    [DllImport("kernel32",CharSet=CharSet.Unicode)]static extern IntPtr GetModuleHandle(string name);
    [DllImport("kernel32",CharSet=CharSet.Ansi,ExactSpelling=true)]static extern IntPtr GetProcAddress(IntPtr module,string name);
    [DllImport("user32",CharSet=CharSet.Unicode,SetLastError=true)]static extern IntPtr CreateWindowEx(int ex,string cls,string name,uint style,int x,int y,int width,int height,IntPtr parent,IntPtr menu,IntPtr instance,IntPtr param);
    [DllImport("user32")]static extern bool DestroyWindow(IntPtr h);
    [DllImport("user32",CharSet=CharSet.Unicode)]static extern IntPtr FindWindow(string cls,string title);
    [DllImport("user32",SetLastError=true)]static extern bool SetWindowPos(IntPtr window,IntPtr after,int x,int y,int w,int h,uint flags);
    [DllImport("user32")]static extern IntPtr WindowFromPoint(Drawing.Point point);
    [DllImport("user32")]static extern IntPtr GetAncestor(IntPtr h,int mode);
    [DllImport("user32")]static extern bool IsZoomed(IntPtr window);
    [DllImport("user32")]static extern bool GetWindowRect(IntPtr h,out Bounds rect);
    [StructLayout(LayoutKind.Sequential)] struct Bounds{public int Left,Top,Right,Bottom;}
    static void Check(bool condition,string message){if(!condition)throw new Exception(message);}
    static void Native(bool ok,string message){if(!ok)throw new Win32Exception(Marshal.GetLastWin32Error(),message);}
    static void Pump(int ms){
        var frame=new DispatcherFrame();
        var timer=new DispatcherTimer(DispatcherPriority.Send){Interval=TimeSpan.FromMilliseconds(ms)};
        timer.Tick+=(s,e)=>{timer.Stop();frame.Continue=false;};
        timer.Start();Dispatcher.PushFrame(frame);
    }
    static int Top(IntPtr h){Bounds r;Native(GetWindowRect(h,out r),"Cannot read Dock HWND");return r.Top;}
    static List<int> MotionSamples(Window dock,IntPtr hwnd,IntPtr tray,Drawing.Rectangle rect){
        var observe=dock.GetType().GetMethod("UpdateBottomBoundary",Members);
        var tick=dock.GetType().GetMethod("OnNativeTaskbarFrame",Members);
        var samples=new List<int>{Top(hwnd)};
        Place(tray,rect);
        observe.Invoke(dock,null);
        samples.Add(Top(hwnd));
        var watch=Stopwatch.StartNew();
        while(watch.ElapsedMilliseconds<600){
            // An inactive desktop may be throttled by DWM. Exercise the production
            // frame callback against real HWND geometry without switching desktops.
            tick.Invoke(dock,new object[]{null,EventArgs.Empty});
            samples.Add(Top(hwnd));Pump(8);
        }
        return samples;
    }
    static void CheckMotion(List<int> samples,int delta){
        int start=samples[0],end=samples.Last(),distinct=samples.Distinct().Count();
        Check(Math.Abs(end-start-delta)<=3,"Unexpected Dock endpoints: "+start+" -> "+end);
        Check(distinct>=4,"Only "+distinct+" distinct HWND positions for a "+delta+" px transition");
        for(int i=1;i<samples.Count;i++)Check((samples[i]-samples[i-1])*Math.Sign(delta)>=-1,"Dock reversed mid-transition");
        Console.WriteLine("PASS Dock HWND travelled "+(end-start)+" px in "+distinct+" distinct positions");
    }
    static void Place(IntPtr h,Drawing.Rectangle rect){
        Native(SetWindowPos(h,IntPtr.Zero,rect.X,rect.Y,rect.Width,rect.Height,0x50),"Cannot place fixture");
    }
    static IntPtr Fixture(string name,uint style,Drawing.Rectangle bounds){
        IntPtr module=GetModuleHandle(null);
        var cls=new WindowClass{Name=name,Instance=module,Proc=GetProcAddress(GetModuleHandle("user32.dll"),"DefWindowProcW")};
        Native(RegisterClass(ref cls)!=0,"Register fixture");
        var h=CreateWindowEx(0,name,"Chino coexistence fixture",style,bounds.X,bounds.Y,bounds.Width,bounds.Height,
            IntPtr.Zero,IntPtr.Zero,module,IntPtr.Zero);
        Native(h!=IntPtr.Zero,"Create fixture");Place(h,bounds);return h;
    }
    // Explorer owns its own input queue. A second message-pumping thread ensures
    // that SWP_ASYNCWINDOWPOS and posted mouse messages cross that boundary.
    sealed class TrayThread : IDisposable {
        internal IntPtr Handle;
        readonly Thread thread;
        Dispatcher dispatcher;
        internal TrayThread(Drawing.Rectangle rect){
            Exception failure=null;
            using(var ready=new ManualResetEventSlim()){
                thread=new Thread(()=>{
                    try{
                        SetThreadDpiAwarenessContext(new IntPtr(-4));
                        Handle=Fixture("Shell_TrayWnd",0x80000000,rect);
                        dispatcher=Dispatcher.CurrentDispatcher;
                    }
                    catch(Exception error){failure=error;}
                    finally{ready.Set();}
                    if(failure==null)try{Dispatcher.Run();}finally{DestroyWindow(Handle);}
                });
                thread.SetApartmentState(ApartmentState.STA);thread.Start();ready.Wait();
            }
            if(failure!=null)throw failure;
        }
        public void Dispose(){dispatcher.BeginInvokeShutdown(DispatcherPriority.Send);thread.Join();}
    }
    static void Test(Assembly asm){
        Check(FindWindow("Shell_TrayWnd",null)==IntPtr.Zero,"This must run on a private desktop");
        var monitor=Forms.Screen.PrimaryScreen.Bounds;
        const int height=72;
        var visible=new Drawing.Rectangle(monitor.Left,monitor.Bottom-height,monitor.Width,height);
        var hidden=new Drawing.Rectangle(monitor.Left,monitor.Bottom-2,monitor.Width,height);
        using(var shell=new TrayThread(visible)){
        var tray=shell.Handle;
        var office=Fixture("ChinoMaximizedTestWindow",0x01cf0000,monitor);
        try{
            Check(IsZoomed(office),"Office window is not maximized");
            Check(FindWindow("Shell_TrayWnd",null)==tray,"Shell lookup escaped the private desktop");
            var pointer=new Drawing.Point(monitor.Left+monitor.Width/2,monitor.Bottom-1);
            Check(GetAncestor(WindowFromPoint(pointer),2)==office,"Maximized fixture did not cover the tray");
            var edge=asm.GetType("ScreenEdge",true);
            var native=edge.GetMethod("NativeBottom",Members);
            int boundary=(int)native.Invoke(null,new object[]{monitor,monitor.Bottom});
            Check(boundary>=monitor.Bottom-2,"Dock reserved "+(monitor.Bottom-boundary)+" px for a tray behind the maximized app");
            var reveal=edge.GetMethod("RevealNativeTaskbarAtEdge",Members);
            Check(reveal!=null,"Missing native reveal");
            reveal.Invoke(null,new object[]{tray,monitor,pointer});
            var wait=Stopwatch.StartNew();
            while(wait.ElapsedMilliseconds<600&&GetAncestor(WindowFromPoint(pointer),2)!=tray)Pump(8);
            Check(GetAncestor(WindowFromPoint(pointer),2)==tray,"Native taskbar does not own the bottom pixel after reveal");
            Console.WriteLine("PASS maximized HWND occludes tray, no phantom gap, bottom reach restores native hit ownership");

            Place(tray,hidden);
            var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(app.Dispatcher));
            var type=asm.GetType("Dock",true);
            var dock=(Window)Activator.CreateInstance(type,new object[]{true});
            // Preview avoids system hooks. Initialize with only the two requested features.
            var flags=Enum.Parse(asm.GetType("DockFeature",true),"Dock, ShowNativeTaskbar");
            type.GetField("features",Members).SetValue(dock,flags);
            try{
                dock.Show();Pump(250);
                var hwnd=new WindowInteropHelper(dock).Handle;
                CheckMotion(MotionSamples(dock,hwnd,tray,visible),-(height-2));
                var shelf=(Drawing.Rectangle)type.GetMethod("RestingShelfBounds",Members).Invoke(dock,null);
                var hold=type.GetMethod("PointerOnNativeTaskbar",Members);
                Func<int,int,bool> held=(x,y)=>(bool)hold.Invoke(dock,new object[]{new Drawing.Point(x,y),monitor,shelf});
                int center=shelf.Left+shelf.Width/2,mid=visible.Top+height/2;
                Check(shelf.Width>30&&GetAncestor(WindowFromPoint(new Drawing.Point(center,mid)),2)==tray,
                    "Taskbar sample must hit the actual tray HWND");
                var dwell=Stopwatch.StartNew();
                while(dwell.ElapsedMilliseconds<650){
                    Check(held(center,mid),"A stationary pointer on the actual taskbar ceased to hold the Dock");
                    Pump(25);
                }
                Check(visible.Top>=shelf.Bottom,"Dock overlaps the exposed tray");
                for(int y=shelf.Bottom;y<visible.Top;y++)Check(held(center,y),"Unreachable gap while crossing at y="+y);
                Check(!held(shelf.Left-15,shelf.Bottom)&&!held(center,visible.Top-300),
                    "Leaving the two bars still holds the Dock");
                Console.WriteLine("PASS taskbar hold for 650 ms, crossing "+(visible.Top-shelf.Bottom)+" physical pixels into the glass, exit clears hold");
                CheckMotion(MotionSamples(dock,hwnd,tray,hidden),height-2);
            }finally{dock.Close();app.Shutdown();}
        }finally{DestroyWindow(office);}
        }
    }
    [STAThread] static int Main(string[] args){
        try{
            if(args.Contains("--private")){
                SetThreadDpiAwarenessContext(new IntPtr(-4));
                PanelSettingsTests.PrivateRegistry(args[1],()=>Test(Assembly.LoadFrom(args[0])));
                return 0;
            }
            var name="Chino-NativeCoexistence-"+Guid.NewGuid().ToString("N");
            var desktop=CreateDesktop(name,IntPtr.Zero,IntPtr.Zero,0,0x01ff,IntPtr.Zero);
            Native(desktop!=IntPtr.Zero,"Cannot create isolated test desktop");
            try{
                var exe=Assembly.GetExecutingAssembly().Location;
                var command=new System.Text.StringBuilder("\""+exe+"\" \""+args[0]+"\" \""+args[1]+"\" --private");
                var start=new Startup{Size=Marshal.SizeOf(typeof(Startup)),Desktop=name};
                Handles child;
                Native(CreateProcess(exe,command,IntPtr.Zero,IntPtr.Zero,true,0,IntPtr.Zero,null,ref start,out child),"Start test on isolated desktop");
                try{
                    if(WaitForSingleObject(child.Process,30000)!=0){
                        TerminateProcess(child.Process,1);WaitForSingleObject(child.Process,2000);
                        throw new TimeoutException("Isolated desktop test did not exit");
                    }
                    int code;Native(GetExitCodeProcess(child.Process,out code),"Read test exit code");return code;
                }finally{CloseHandle(child.Thread);CloseHandle(child.Process);}
            }finally{CloseDesktop(desktop);}
        }catch(Exception error){Console.Error.WriteLine(error);return 1;}
    }
}
