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
    [DllImport("user32")]static extern int GetWindowLong(IntPtr window,int index);
    [DllImport("user32")]static extern int SetWindowLong(IntPtr window,int index,int value);
    [DllImport("gdi32")]static extern IntPtr CreateRectRgn(int left,int top,int right,int bottom);
    [DllImport("gdi32")]static extern int GetRgnBox(IntPtr region,out Bounds rect);
    [DllImport("gdi32")]static extern bool DeleteObject(IntPtr region);
    [DllImport("user32")]static extern int SetWindowRgn(IntPtr h,IntPtr region,bool redraw);
    [DllImport("user32")]static extern int GetWindowRgn(IntPtr h,IntPtr region);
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
    // Model Explorer's hover lifetime at the message boundary. A shell that is
    // assisted by the Dock needs to observe the matching departure as well.
    sealed class TrayInput : Forms.NativeWindow {
        internal Drawing.Rectangle Open,Closed;
        internal bool Enabled,IgnoreLeave;
        internal int Moves,Leaves,IgnoreMoves;
        void Slide(Drawing.Rectangle rect){
            Native(SetWindowPos(Handle,IntPtr.Zero,rect.Left,rect.Top,rect.Width,rect.Height,0x14),"Cannot slide simulated Explorer");
        }
        protected override void WndProc(ref Forms.Message message){
            if(Enabled&&message.Msg==0x200){
                Moves++;
                if(Moves>IgnoreMoves)Slide(Open);
            }else if(Enabled&&message.Msg==0x2a3){
                Leaves++;
                if(!IgnoreLeave)Slide(Closed);
            }
            base.WndProc(ref message);
        }
    }
    // Explorer owns its own input queue. A second message-pumping thread ensures
    // that SWP_ASYNCWINDOWPOS and posted mouse messages cross that boundary.
    sealed class TrayThread : IDisposable {
        internal IntPtr Handle;
        readonly Thread thread;
        Dispatcher dispatcher;
        readonly TrayInput input=new TrayInput();
        internal void EnableHover(Drawing.Rectangle open,Drawing.Rectangle closed,int ignore,bool ignoreLeave=false){
            dispatcher.Invoke(new Action(()=>{
                input.Open=open;input.Closed=closed;input.IgnoreMoves=ignore;
                input.Moves=input.Leaves=0;input.Enabled=true;input.IgnoreLeave=ignoreLeave;
                Place(Handle,closed);
            }));
        }
        internal int Count(bool moves){return dispatcher.Invoke(new Func<int>(()=>moves?input.Moves:input.Leaves));}
        internal void EndHover(){dispatcher.Invoke(new Action(()=>input.Enabled=false));}
        internal TrayThread(Drawing.Rectangle rect){
            Exception failure=null;
            using(var ready=new ManualResetEventSlim()){
                thread=new Thread(()=>{
                    try{
                        SetThreadDpiAwarenessContext(new IntPtr(-4));
                        Handle=Fixture("Shell_TrayWnd",0x80000000,rect);
                        input.AssignHandle(Handle);
                        dispatcher=Dispatcher.CurrentDispatcher;
                    }
                    catch(Exception error){failure=error;}
                    finally{ready.Set();}
                    if(failure==null)try{Dispatcher.Run();}finally{input.ReleaseHandle();DestroyWindow(Handle);}
                });
                thread.SetApartmentState(ApartmentState.STA);thread.Start();ready.Wait();
            }
            if(failure!=null)throw failure;
        }
        public void Dispose(){dispatcher.BeginInvokeShutdown(DispatcherPriority.Send);thread.Join();}
    }
    static void HoverLifecycle(Assembly asm,TrayThread shell,IntPtr app,Drawing.Rectangle monitor,
        Drawing.Rectangle open,Drawing.Rectangle closed,int ignoreMoves){
        shell.EnableHover(open,closed,ignoreMoves);
        Place(app,monitor);
        var hoverType=asm.GetType("NativeTaskbarHover",true);
        var track=hoverType.GetMethod("Track",Members);
        var hover=(IDisposable)Activator.CreateInstance(hoverType,true);
        var cursor=new Drawing.Point(monitor.Left+monitor.Width/2,monitor.Bottom-1);
        var middle=new Drawing.Point(cursor.X,open.Top+open.Height/2);
        var away=new Drawing.Point(cursor.X,monitor.Top+monitor.Height/2);
        int now=2000,originalBand=GetWindowLong(shell.Handle,-20)&8;
        Action<Drawing.Point> tick=p=>{
            track.Invoke(hover,new object[]{shell.Handle,app,monitor,p,monitor.Contains(p)&&p.Y>=monitor.Bottom-2,now});
            Pump(50);now+=50;
        };
        try{
            for(int i=0;i<30&&(Top(shell.Handle)!=open.Top||GetAncestor(WindowFromPoint(middle),2)!=shell.Handle);i++)tick(cursor);
            Check(Top(shell.Handle)==open.Top&&GetAncestor(WindowFromPoint(middle),2)==shell.Handle,
                "Covered app did not hand the actual clickable row to Explorer (top="+Top(shell.Handle)+
                ", expected="+open.Top+", moves="+shell.Count(true)+", hit="+GetAncestor(WindowFromPoint(middle),2)+", tray="+shell.Handle+")");
            for(int i=0;i<3;i++)tick(middle);
            Check(Top(shell.Handle)==open.Top,"Leaving the bottom pixel for a taskbar button prematurely hid the row");
            for(int i=0;i<25&&Top(shell.Handle)!=closed.Top;i++)tick(away);
            Check(Top(shell.Handle)==closed.Top&&shell.Count(false)==1,"Assisted Explorer hover never received its matching leave");
            for(int i=0;i<3;i++)tick(away);
            Check(shell.Count(false)==1,"Repeated leave while pointer was stationary on desktop");
            Check((GetWindowLong(shell.Handle,-20)&8)==originalBand,"Explorer's previous z-order band was not restored");
            Console.WriteLine("PASS cross-thread native hover, "+shell.Count(true)+" move(s), one matching leave, clickable row retracts");
        }finally{hover.Dispose();shell.EndHover();}
    }
    static void SettingsPolicy(Assembly asm){
        var flags=asm.GetType("DockFeature",true);
        var setting=asm.GetType("DockSettings",true).GetMethod("NativeTaskbarAutoHide",Members);
        int dock=(int)Enum.Parse(flags,"Dock"),keep=(int)Enum.Parse(flags,"ShowNativeTaskbar"),
            follow=(int)Enum.Parse(flags,"FollowNativeTaskbarSetting");
        foreach(bool enabled in new[]{false,true})foreach(bool native in new[]{false,true})foreach(bool optOut in new[]{false,true}){
            var features=Enum.ToObject(flags,(enabled?dock:0)|(native?keep:0)|(optOut?follow:0));
            bool result=(bool)setting.Invoke(null,new[]{features});
            Check(result==(enabled&&(!native||!optOut)),"Incorrect native auto-hide policy for "+features);
        }
    }
    [DllImport("user32")]static extern bool ShowWindow(IntPtr window,int cmd);
    [DllImport("user32")]static extern bool IsIconic(IntPtr window);
    // No SendInput calls on the user's desktop. Check the exact native
    // records, gesture state and real launcher independently.
    static void StartKeys(Type icons){
        var gesture=icons.GetNestedType("WinPress",Members);
        var press=Activator.CreateInstance(gesture,true);
        Action<int,bool,bool> down=(key,native,modified)=>gesture.GetMethod("Down",Members).Invoke(press,new object[]{key,native,modified});
        Func<int,bool> up=key=>(bool)gesture.GetMethod("Up",Members).Invoke(press,new object[]{key});
        foreach(int key in new[]{0x5b,0x5c}){
            down(key,false,false);
            Check(up(key)&&!up(key),"Bare tap did not dispatch exactly once");
            down(key,false,false);down(key,true,false);
            Check(up(key),"Foreground change stole a held Win key");
            down(key,true,false);down(key,false,false);
            Check(!up(key),"Native Win key changed owner on repeat");
            down(key,true,false);gesture.GetMethod("Reset",Members).Invoke(press,null);
            down(key,false,false);Check(up(key),"Missing release left the next tap in native mode");
            down(key,false,true);Check(!up(key),"Preexisting modifier treated as Win alone");
            down(key,false,false);gesture.GetField("Chord",Members).SetValue(press,true);
            Check(!up(key),"Win chord treated as a tap");
            int other=key==0x5b?0x5c:0x5b;
            down(key,false,false);down(other,false,false);
            Check(!up(key)&&!up(other),"Two Windows keys triggered Start");
            var events=(Array)icons.GetMethod("TapRelease",Members).Invoke(null,new object[]{key,key});
            var input=events.GetType().GetElementType();
            bool wide=IntPtr.Size==8;
            int size=Marshal.SizeOf(input),offset=wide?8:4;
            Check(events.Length==3&&size==(wide?40:28),"Incorrect native INPUT size");
            var addr=Marshal.AllocHGlobal(size);
            try{
                for(int i=0;i<3;i++){
                    Marshal.StructureToPtr(events.GetValue(i),addr,false);
                    Check(Marshal.ReadInt32(addr)==1&&Marshal.ReadInt16(addr,offset)==(i==2?key:0xe8)&&
                          Marshal.ReadInt16(addr,offset+2)==(i==2?key:0)&&
                          Marshal.ReadInt32(addr,offset+4)==new[]{0,2,3}[i]&&
                          Marshal.ReadIntPtr(addr,offset+(wide?16:12)).ToInt64()==0x4c554d41L,
                          "Unexpected Win release sequence at "+i);
                }
            }finally{Marshal.FreeHGlobal(addr);}
        }
        Console.WriteLine("PASS left/right Win, repeat, native, chord, both keys and ordered "+(IntPtr.Size*8)+"-bit INPUT sequence");
    }
    static void StartWindow(Window dock){
        var type=dock.GetType();
        var start=type.GetMethod("OpenStartFromKey",Members);
        var launcher=type.GetField("launcher",Members);
        type.GetField("loadingCatalog",Members).SetValue(dock,true);
        try{
            start.Invoke(dock,null);
            var window=(Window)launcher.GetValue(dock);
            Check(window!=null&&window.IsVisible&&window.Title=="Chino Docker design 开始","Win did not show the custom Start menu");
            start.Invoke(dock,null);
            Check(!window.IsVisible||!window.IsHitTestVisible,"Second Win did not dismiss Start");
            Console.WriteLine("PASS custom Start window opens and toggles closed");
        }finally{
            type.GetMethod("CloseLauncher",Members).Invoke(dock,null);
            type.GetField("loadingCatalog",Members).SetValue(dock,false);
        }
    }
    static void CustomWindows(Assembly asm,TrayThread shell,Drawing.Rectangle monitor,Drawing.Rectangle visible,Drawing.Rectangle hidden){
        var icons=asm.GetType("DesktopIcons",true);
        StartKeys(icons);
        Func<IntPtr,bool> nativeKey=h=>(bool)icons.GetMethod("UseNativeWinKey",Members).Invoke(null,new object[]{h});
        var session=asm.GetType("FullscreenSession",true);
        Func<IntPtr,bool> canReveal=h=>{
            session.GetMethod("Observe",Members).Invoke(null,new object[]{h});
            return (bool)session.GetMethod("AllowsTaskbarReveal",Members).Invoke(null,new object[]{h});
        };
        var chat=Fixture("Chrome_WidgetWin_1",0x15070000,monitor);
        Check(!nativeKey(chat),"Maximized custom frame yielded Win before foreground polling");
        var qt=Fixture("Qt6QWindowIcon",0x90050000,monitor);
        try{
            Check((bool)icons.GetMethod("Fullscreen",Members).Invoke(null,new object[]{qt})&&!nativeKey(qt),
                "A screen-sized resizable chat window yielded Win to Explorer");
            Place(qt,new Drawing.Rectangle(monitor.Left+50,monitor.Top+50,500,360));
            Check(!nativeKey(qt),"Normal chat window yielded Win to Explorer");
        }finally{DestroyWindow(qt);}
        try{
            Check(IsZoomed(chat)&&canReveal(chat),"Maximized ChatGPT-style app mistaken for a presentation");
            Native(SetWindowPos(chat,new IntPtr(-1),0,0,0,0,0x13),"Put test app in topmost band");
            HoverLifecycle(asm,shell,chat,monitor,visible,hidden,1);
        }finally{DestroyWindow(chat);}
        var game=Fixture("ChinoTestPresentation",0x90000000,monitor);
        try{
            Check(nativeKey(game),"A real presentation lost native Win handling");
            Check(!canReveal(game),"Borderless presentation should retain its physical edge");
            // Leave presentation but keep monitor-sized custom client geometry.
            SetWindowLong(game,-16,GetWindowLong(game,-16)|0x40000|0x10000);
            Check(!nativeKey(game),"Old presentation state stole Win after leaving full screen");
            Check(canReveal(game),"Recent full-screen flag suppressed an ordinary resizable window");
            var native=session.GetMethod("UseNativeSwitch",Members);
            Check((bool)native.Invoke(null,new object[]{game}),"Changed non-minimized presentation policy");
            ShowWindow(game,6);
            Check(IsIconic(game)&&!(bool)native.Invoke(null,new object[]{game}),
                "Previous full-screen geometry disabled the custom maximize restore");
            SetWindowLong(game,-16,GetWindowLong(game,-16)&~(0x40000|0x10000));
            Check((bool)native.Invoke(null,new object[]{game}),"Borderless presentation lost native restore");
            Console.WriteLine("PASS minimized custom frame eligible for expansion; borderless presentation retains native restore");
        }
        finally{DestroyWindow(game);}
        var desktop=Fixture("Progman",0x90000000,monitor);
        try{
            Check(!nativeKey(desktop),"Desktop yielded Win to Explorer");
            Console.WriteLine("PASS Win routing on desktop, maximized and resizable chat frames, native presentation and transition");
            Check(canReveal(desktop),"Desktop must permit native taskbar reveal");
            HoverLifecycle(asm,shell,desktop,monitor,visible,hidden,0);
        }finally{DestroyWindow(desktop);}
        Console.WriteLine("PASS desktop, standard and ChatGPT-style maximized windows, topmost retry, borderless presentation, native auto-hide choices");
    }
    static bool OriginalRegion(IntPtr tray,Drawing.Rectangle expected){
        IntPtr region=CreateRectRgn(0,0,0,0);
        try{
            Bounds box;
            return GetWindowRgn(tray,region)==2&&GetRgnBox(region,out box)==2&&
                Drawing.Rectangle.FromLTRB(box.Left,box.Top,box.Right,box.Bottom)==expected;
        }finally{DeleteObject(region);}
    }
    static void StuckTaskbar(Window dock,IntPtr office,TrayThread shell,Drawing.Rectangle monitor,
        Drawing.Rectangle visible,Drawing.Rectangle hidden){
        var type=dock.GetType();
        var check=type.GetMethod("CheckIdleTaskbar",Members);
        var boundary=type.GetField("dockBottomPixels",Members);
        var parked=type.GetField("parkedTaskbar",Members);
        var nativeBottom=type.Assembly.GetType("ScreenEdge",true).GetMethod("VisibleNativeBottom",Members);
        var normal=Fixture("ChinoNormalTaskbarTest",0x10cf0000,
            new Drawing.Rectangle(monitor.Left+25,monitor.Top+25,monitor.Width/2,monitor.Height/2));
        var desktop=Fixture("WorkerW",0x90000000,monitor);
        var parkedBand=new Drawing.Rectangle(2,1,visible.Width-4,visible.Height-2);
        var away=new Drawing.Point(monitor.Left+monitor.Width/2,monitor.Top+monitor.Height/2);
        var edge=new Drawing.Point(away.X,monitor.Bottom-1);
        var row=new Drawing.Point(visible.Left+30,visible.Top+visible.Height/2);
        IntPtr tray=shell.Handle;
        shell.EnableHover(visible,hidden,0,true);
        try{
            Place(tray,visible);
            var region=CreateRectRgn(parkedBand.Left,parkedBand.Top,parkedBand.Right,parkedBand.Bottom);
            Native(SetWindowRgn(tray,region,true)!=0,"Install simulated Explorer's original clip");
            Func<bool> isParked=()=>(IntPtr)parked.GetValue(dock)==tray;
            Action<IntPtr,Drawing.Point,bool> track=(front,mouse,autoHide)=>{
                boundary.SetValue(dock,nativeBottom.Invoke(null,new object[]{tray,monitor,monitor.Bottom}));
                check.Invoke(dock,new object[]{tray,front,monitor,mouse,(Func<bool>)(()=>autoHide)});
            };
            Action expectOpen=()=>{
                Check(!isParked()&&OriginalRegion(tray,parkedBand),"Did not return Explorer's original window region");
                Check(GetAncestor(WindowFromPoint(row),2)==tray,"Restored native taskbar is not clickable");
            };
            Action expectParked=()=>{
                Check(isParked()&&!OriginalRegion(tray,parkedBand),"Exposed taskbar did not retract");
                Check(GetAncestor(WindowFromPoint(row),2)!=tray,"Hidden taskbar still receives clicks");
            };
            Action<IntPtr,Drawing.Point,bool> dwell=(front,mouse,autoHide)=>{
                int previous=shell.Count(false);
                var watch=Stopwatch.StartNew();
                while(watch.ElapsedMilliseconds<(autoHide?2200:1800)&&!isParked()){
                    track(front,mouse,autoHide);
                    Pump(45);
                }
                Check(shell.Count(false)==previous+1,"Explorer did not get one opportunity to retract naturally");
                if(autoHide)expectParked();else expectOpen();
            };
            dwell(desktop,away,false);
            track(desktop,edge,true);
            dwell(desktop,away,true);
            track(desktop,edge,true);expectOpen();
            dwell(desktop,away,true);
            // Switching the front window with the pointer still away must not bring
            // back Explorer's stuck row. Reaching the edge explicitly must still work.
            track(office,away,true);expectParked();
            track(office,edge,true);expectOpen();
            int leavesBefore=shell.Count(false);
            var onButton=Stopwatch.StartNew();
            while(onButton.ElapsedMilliseconds<1700){track(office,row,true);Pump(55);}
            expectOpen();
            Check(shell.Count(false)==leavesBefore,"Pointer still on a taskbar button generated a leave");
            // Same Y as the gap between Dock and tray, but outside either side of
            // the glass. Holding this part of an application should let Explorer fold.
            var nearLeft=new Drawing.Point(monitor.Left+8,visible.Top-4);
            var nearRight=new Drawing.Point(monitor.Right-9,visible.Top-4);
            Check(GetAncestor(WindowFromPoint(nearLeft),2)!=tray&&
                GetAncestor(WindowFromPoint(nearRight),2)!=tray,"Side probes hit Explorer");
            dwell(office,nearLeft,true);
            track(normal,away,true);expectParked();
            track(normal,edge,true);expectOpen();
            dwell(normal,nearRight,true);
            // Explorer can also open a flyout by keyboard while its row is parked.
            var popup=Fixture("ControlCenterWindow",0x90000000,new Drawing.Rectangle(
                monitor.Right-230,visible.Top-200,210,190));
            try{track(popup,away,true);expectOpen();}
            finally{DestroyWindow(popup);}
            dwell(normal,away,true);
            // guardReady enables the real option change path. The recovery guard
            // is never started in preview, so no appbar preference can be written.
            type.GetField("guardReady",Members).SetValue(dock,true);
            var featureType=type.Assembly.GetType("DockFeature",true);
            var apply=type.GetMethod("ApplyFeatures",Members);
            apply.Invoke(dock,new object[]{Enum.Parse(featureType,"Dock,ShowNativeTaskbar,FollowNativeTaskbarSetting"),false});
            expectOpen();
            apply.Invoke(dock,new object[]{Enum.Parse(featureType,"Dock,ShowNativeTaskbar"),false});
            dwell(office,away,true);
            dock.Close();
            expectOpen();
            Console.WriteLine("PASS stubborn taskbar retracts on desktop and over normal/maximized apps, stays hidden across switches, and restores Explorer's clickable region on edge, option disable and Dock exit");
        }finally{
            shell.EndHover();
            SetWindowRgn(tray,IntPtr.Zero,true);
            DestroyWindow(desktop);
            DestroyWindow(normal);
        }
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
            HoverLifecycle(asm,shell,office,monitor,visible,hidden,0);
            SettingsPolicy(asm);
            CustomWindows(asm,shell,monitor,visible,hidden);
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
                StartWindow(dock);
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
                var tile=((IEnumerable<FrameworkElement>)type.GetField("tiles",Members).GetValue(dock)).First();
                var tileCenter=tile.PointToScreen(new Point(tile.ActualWidth*.5,tile.ActualHeight*.5));
                var aim=new Drawing.Point((int)tileCenter.X,(int)tileCenter.Y);
                Check(GetAncestor(WindowFromPoint(aim),2)==hwnd,"Test pointer did not start over the actual Dock icon");
                int raised=Top(hwnd);
                // Hold the real tile from mouse-down to mouse-up while Explorer retracts.
                // The private desktop does not receive hardware input from the user's cursor.
                var pressed=type.GetField("pressedTile",Members);
                pressed.SetValue(dock,tile.Parent);
                try{
                    MotionSamples(dock,hwnd,tray,hidden);
                    Check(Top(hwnd)==raised&&GetAncestor(WindowFromPoint(aim),2)==hwnd,
                        "Explorer folded: the pressed icon moved "+(Top(hwnd)-raised)+" px and the fixed pointer now hits Dock="+
                        (GetAncestor(WindowFromPoint(aim),2)==hwnd));
                }finally{pressed.SetValue(dock,null);}
                var keepTarget=type.GetMethod("HoldForShelfInput",Members);
                Check((bool)keepTarget.Invoke(dock,new object[]{aim}),"The same target stopped holding on hover");
                Check(!(bool)keepTarget.Invoke(dock,new object[]{pointer}),"The native taskbar edge incorrectly holds the target");
                Console.WriteLine("PASS native tray closed while Dock retained the aimed/pressed icon at "+aim);
                CheckMotion(MotionSamples(dock,hwnd,tray,hidden),height-2);
                StuckTaskbar(dock,office,shell,monitor,visible,hidden);
            }finally{if(dock.IsLoaded)dock.Close();app.Shutdown();}
        }finally{DestroyWindow(office);}
        }
    }
    [STAThread] static int Main(string[] args){
        try{
            if(args.Contains("--app-window"))return DockSwitchTests.Fixture(args[1]);
            if(args.Contains("--private")){
                SetThreadDpiAwarenessContext(new IntPtr(-4));
                PanelSettingsTests.PrivateRegistry(args[1],()=>{
                    var asm=Assembly.LoadFrom(args[0]);
                    if(args.Contains("--switch"))DockSwitchTests.Run(asm);
                    else Test(asm);
                });
                return 0;
            }
            var name="Chino-NativeCoexistence-"+Guid.NewGuid().ToString("N");
            var desktop=CreateDesktop(name,IntPtr.Zero,IntPtr.Zero,0,0x01ff,IntPtr.Zero);
            Native(desktop!=IntPtr.Zero,"Cannot create isolated test desktop");
            try{
                var exe=Assembly.GetExecutingAssembly().Location;
                var command=new System.Text.StringBuilder("\""+exe+"\" \""+args[0]+"\" \""+args[1]+"\" --private");
                if(args.Contains("--switch"))command.Append(" --switch");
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
