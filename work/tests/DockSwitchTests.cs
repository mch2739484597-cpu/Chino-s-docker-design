using System;
using System.Collections;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using Forms=System.Windows.Forms;

internal static class DockSwitchTests {
    const BindingFlags Members=BindingFlags.NonPublic|BindingFlags.Instance;
    [DllImport("user32")]static extern bool IsZoomed(IntPtr h);
    [DllImport("user32")]static extern bool IsIconic(IntPtr h);
    [DllImport("user32")]static extern bool IsWindow(IntPtr h);
    [DllImport("user32")]static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32")]static extern IntPtr GetForegroundWindow();
    [DllImport("user32")]static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32")]static extern IntPtr GetWindow(IntPtr h,uint direction);
    [DllImport("user32")]static extern bool GetWindowRect(IntPtr h,out Rectangle r);
    [DllImport("user32")]static extern bool SetWindowPos(IntPtr h,IntPtr after,int x,int y,int w,int height,uint flags);
    [DllImport("user32")]static extern int GetWindowLong(IntPtr h,int index);
    [DllImport("user32")]static extern IntPtr GetAncestor(IntPtr h,int flag);
    [DllImport("user32")]static extern IntPtr WindowFromPoint(System.Drawing.Point point);
    [DllImport("user32")]static extern bool ShowWindowAsync(IntPtr h,int command);
    [DllImport("user32")]static extern bool PostMessage(IntPtr h,uint message,IntPtr wParam,IntPtr lParam);
    [DllImport("user32",CharSet=CharSet.Unicode)]static extern bool SetProp(IntPtr h,string name,IntPtr value);
    [DllImport("user32",CharSet=CharSet.Unicode)]static extern IntPtr GetProp(IntPtr h,string name);
    [DllImport("user32",CharSet=CharSet.Unicode)]static extern IntPtr FindWindow(string cls,string title);
    const string ChangedPlacement="TestDockSwitch.UnexpectedPlacement";
    [StructLayout(LayoutKind.Sequential)]
    struct Rectangle {public int Left,Top,Right,Bottom;}
    static void Check(bool ok,string message){if(!ok)throw new Exception(message);}
    static void Pump(int ms){
        var frame=new DispatcherFrame();
        var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(ms)};
        timer.Tick+=(s,e)=>{timer.Stop();frame.Continue=false;};
        timer.Start();Dispatcher.PushFrame(frame);
    }
    const uint OpenViewer=0x8001,OpenIndependentViewer=0x8002;
    sealed class FixtureForm : Forms.Form {
        protected override void WndProc(ref Forms.Message message){
            if(message.Msg==OpenViewer||message.Msg==OpenIndependentViewer){
                bool owned=message.Msg==OpenViewer;
                var viewer=new Forms.Form{Text=Text+(owned?" Owned":" Independent")+" Viewer",Size=new System.Drawing.Size(500,320),
                    StartPosition=Forms.FormStartPosition.CenterParent};
                if(owned)viewer.Show(this);else viewer.Show();
                return;
            }
            base.WndProc(ref message);
        }
    }
    public static int Fixture(string title){
        using(var form=new FixtureForm{Text=title,WindowState=Forms.FormWindowState.Maximized,
            BackColor=title.EndsWith("A")?System.Drawing.Color.Indigo:System.Drawing.Color.DarkCyan}){
            form.Paint+=(s,e)=>e.Graphics.FillRectangle(System.Drawing.Brushes.Goldenrod,45,45,form.ClientSize.Width/3,form.ClientSize.Height/2);
            form.Shown+=(s,e)=>form.Resize+=(sender,args)=>{
                if(form.WindowState!=Forms.FormWindowState.Maximized)
                    SetProp(form.Handle,ChangedPlacement,new IntPtr(GetProp(form.Handle,ChangedPlacement).ToInt64()+1));
            };
            Forms.Application.Run(form);
        }
        return 0;
    }
    sealed class AppWindow : IDisposable {
        readonly Process process;
        internal readonly IntPtr Handle;
        internal int ProcessId {get{return process.Id;}}
        internal AppWindow(string name){
            string source=Assembly.GetExecutingAssembly().Location;
            string exe=Path.Combine(Path.GetDirectoryName(source),name+".exe");
            File.Copy(source,exe);
            process=Process.Start(new ProcessStartInfo(exe,"--app-window "+name){UseShellExecute=false,CreateNoWindow=true});
            for(int i=0;i<250;i++){
                Handle=FindWindow(null,name);
                if(Handle!=IntPtr.Zero&&IsZoomed(Handle))return;
                Thread.Sleep(12);
            }
            Dispose();throw new Exception("Fixture did not maximize: "+name);
        }
        internal Action PreservePlacement(){
            bool maximized=IsZoomed(Handle),iconic=IsIconic(Handle);
            IntPtr resize=GetProp(Handle,ChangedPlacement);
            Rectangle before;
            Check(GetWindowRect(Handle,out before),"Test window has no bounds");
            return delegate{
                Rectangle now;
                Check(IsZoomed(Handle)==maximized&&IsIconic(Handle)==iconic&&GetProp(Handle,ChangedPlacement)==resize
                    &&GetWindowRect(Handle,out now)&&before.Equals(now),"Switch unexpectedly resized or changed placement of "+Handle);
            };
        }
        public void Dispose(){
            if(!process.HasExited&&!process.CloseMainWindow())process.Kill();
            if(!process.WaitForExit(1500)){process.Kill();process.WaitForExit();}
            process.Dispose();
        }
    }
    static void ClickAndCheck(Window dock,AppWindow target,AppWindow other,bool restoring=false,Action onRelease=null,IntPtr? pressedFront=null){
        var targetPlacement=target.PreservePlacement();
        var otherPlacement=other.PreservePlacement();
        var type=dock.GetType();
        var map=(IDictionary)type.GetField("windowTiles",Members).GetValue(dock);
        var slot=map[target.Handle] as UIElement;
        Check(slot!=null,"No Dock tile for maximized app");
        slot.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice,Environment.TickCount,MouseButton.Left){
            RoutedEvent=UIElement.MouseLeftButtonDownEvent
        });
        var selected=type.GetField("pressedTile",Members);
        Check(selected.GetValue(dock)==slot,"Production Dock did not capture the pressed tile");
        type.GetField("pressedApp",Members).SetValue(dock,pressedFront??other.Handle);
        dock.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice,Environment.TickCount,MouseButton.Left){
            RoutedEvent=UIElement.PreviewMouseLeftButtonUpEvent
        });
        Check(selected.GetValue(dock)==null,"Production Dock did not consume mouse release");
        if(onRelease!=null)onRelease();
        Pump(200);
        if(!restoring)targetPlacement();
        otherPlacement();
    }
    static bool OnTop(IntPtr window){return (GetWindowLong(window,-20)&8)!=0;}
    static void ExerciseAbandonedRecovery(Assembly asm){
        const string key="LumaDock.SelectedWindowOwner";
        using(var abandoned=new AppWindow("ChinoDockRecoveryAbandoned"))
        using(var live=new AppWindow("ChinoDockRecoveryLive"))
        using(var unmarked=new AppWindow("ChinoDockRecoveryUserPinned")){
            foreach(var window in new[]{abandoned,live,unmarked})
                Check(SetWindowPos(window.Handle,new IntPtr(-1),0,0,0,0,0x13)&&OnTop(window.Handle),"Could not prepare topmost recovery fixture");
            using(var retiring=new AppWindow("ChinoDockRecoveryRetiredOwner")){
                Check(SetProp(abandoned.Handle,key,new IntPtr(retiring.ProcessId)),"Could not record soon-to-exit window owner");
            }
            var liveOwner=new IntPtr(live.ProcessId);
            Check(SetProp(live.Handle,key,liveOwner)&&GetProp(unmarked.Handle,key)==IntPtr.Zero,"Could not prepare live and unmarked fixtures");
            var recovery=asm.GetType("WindowOrder",true).GetMethod("RecoverAbandoned",BindingFlags.Static|BindingFlags.NonPublic);
            recovery.Invoke(null,null);
            Check(!OnTop(abandoned.Handle)&&GetProp(abandoned.Handle,key)==IntPtr.Zero,"Abandoned topmost and owner mark were not both cleared");
            Check(OnTop(live.Handle)&&GetProp(live.Handle,key)==liveOwner,"Recovery touched a live owner's window");
            Check(OnTop(unmarked.Handle)&&GetProp(unmarked.Handle,key)==IntPtr.Zero,"Recovery changed a native unmarked topmost window");
        }
        Console.WriteLine("PASS abandoned window recovery: dead PID cleaned, active PID and unmarked third-party pin preserved.");
    }
    static void ExpectNativeExpansion(string operation,Action start){
        const string cls="LumaGenieSurface",title="Luma 窗口展开";
        var elapsed=Stopwatch.StartNew();
        while(FindWindow(cls,null)!=IntPtr.Zero&&elapsed.ElapsedMilliseconds<3000)Pump(10);
        Check(FindWindow(cls,null)==IntPtr.Zero,"Previous animation surface is still open");
        long first=-1,last=-1;
        int style=0;
        IntPtr handle=IntPtr.Zero;
        using(var watching=new ManualResetEventSlim()){
            var monitor=new Thread(delegate(){
                var clock=Stopwatch.StartNew();
                watching.Set();
                do{
                    if(handle==IntPtr.Zero){
                        var found=FindWindow(cls,title);
                        if(found!=IntPtr.Zero&&IsWindowVisible(found)){
                            handle=found;first=clock.ElapsedMilliseconds;style=GetWindowLong(handle,-20);
                        }
                    }
                    if(handle!=IntPtr.Zero){
                        if(!IsWindow(handle))break;
                        if(IsWindowVisible(handle))last=clock.ElapsedMilliseconds;
                    }
                    Thread.Sleep(5);
                }while(clock.ElapsedMilliseconds<4000);
            }){IsBackground=true};
            monitor.Start();watching.Wait();
            start();
            while(monitor.IsAlive)Pump(10);
            monitor.Join();
        }
        Check(handle!=IntPtr.Zero,operation+" did not present a native Genie expansion");
        Check(last-first>=100,"Native Genie surface did not stay visible across the transition");
        Check((style&0x08000020)==0x08000020,"Animation window takes focus or mouse input");
        Check(!IsWindow(handle),"Native animation surface was not destroyed");
        Console.WriteLine("PASS "+operation+" presented a native Genie expansion for "+(last-first)+" ms and destroyed it");
    }
    static bool CanCaptureScene(Window dock){
        var surface=dock.GetType().Assembly.GetType("TransitionSurface",true);
        var capture=surface.GetMethod("CaptureDockScene",BindingFlags.Static|BindingFlags.NonPublic);
        var shelf=new WindowInteropHelper(dock).Handle;
        try{
            using(var scene=(IDisposable)capture.Invoke(null,new object[]{Forms.Screen.PrimaryScreen.Bounds,shelf,false})){
                var handle=(IntPtr)surface.GetProperty("Handle").GetValue(scene,null);
                Check(handle!=IntPtr.Zero&&!IsWindowVisible(handle),"Pending scene covered the desktop before activation was granted");
                Check((bool)surface.GetMethod("ShowAfter",Members).Invoke(scene,new object[]{shelf})&&IsWindowVisible(handle),
                    "Confirmed scene could not be shown");
            }
            return true;
        }catch(TargetInvocationException e){
            var error=e.GetBaseException() as Win32Exception;
            if(error==null||error.NativeErrorCode!=6)throw;
            Console.WriteLine("Private desktop does not expose the composed screen DC. Testing routed activation and native animation separately.");
            return false;
        }
    }
    static void ExerciseRenderer(Window dock,AppWindow previous,AppWindow selected){
        // Some inactive desktops expose live application windows and D3D/DComp
        // but have no composed screen DC. Use a real window for the prior scene.
        var asm=dock.GetType().Assembly;
        const BindingFlags shared=BindingFlags.NonPublic|BindingFlags.Static;
        var capture=asm.GetType("WindowFrame",true).GetMethod("Capture",shared);
        var scene=capture.Invoke(null,new object[]{previous.Handle,null,true,true});
        var frame=capture.Invoke(null,new object[]{selected.Handle,null,true,true});
        Check(scene!=null&&frame!=null,"Actual test app snapshots are missing");
        var backdrop=asm.GetType("TransitionSurface",true).GetMethod("FromFrame",shared);
        using((IDisposable)backdrop.Invoke(null,new object[]{scene,new WindowInteropHelper(dock).Handle})){
            var renderer=asm.GetType("MinimizeEffect",true);
            var effect=Activator.CreateInstance(renderer,Members,null,new object[]{selected.Handle,true},null);
            var origin=new System.Drawing.Point(Forms.Screen.PrimaryScreen.Bounds.Width/2,Forms.Screen.PrimaryScreen.Bounds.Bottom-8);
            Task playback=null;
            ExpectNativeExpansion("Native renderer with actual window snapshots",()=>{
                playback=(Task)renderer.GetMethod("Play",Members).Invoke(effect,new object[]{frame,origin,null,null});
            });
            playback.GetAwaiter().GetResult();
        }
    }
    static void ExpectNoSwitchVisual(string reason,Action start){
        // Run the observer off the dispatcher, so even an overlay that is
        // shown and removed inside a single input dispatch is sampled.
        bool flashed=false;
        using(var ready=new ManualResetEventSlim())
        using(var stop=new ManualResetEventSlim()){
            var monitor=new Thread(delegate(){
                ready.Set();
                do{
                    if(IsWindowVisible(FindWindow("LumaGenieSurface",null))||IsWindowVisible(FindWindow(null,"Luma transition")))flashed=true;
                }while(!stop.Wait(3));
            }){IsBackground=true};
            monitor.Start();ready.Wait();
            try{start();Pump(380);}
            finally{stop.Set();monitor.Join();}
        }
        Check(!flashed,reason+" showed an animation over another application");
    }
    static void ExerciseRejectedActivation(Window dock,AppWindow selected){
        var events=dock.GetType().GetField("windowEvents",Members).GetValue(dock);
        var visible=events.GetType().GetMethod("SwitchVisible",Members);
        Check(visible!=null,"Missing visible-window animation entry point");
        int activations=0;
        Check(GetForegroundWindow()!=selected.Handle,"Rejected-activation fixture already has foreground");
        ExpectNoSwitchVisual("Rejected foreground handoff",()=>{
            // Count the handoff but leave the original foreground unchanged,
            // exactly the observable result when Windows refuses activation.
            visible.Invoke(events,new object[]{selected.Handle,new System.Drawing.Point(50,50),new WindowInteropHelper(dock).Handle,
                (Func<bool>)(()=>true),(Action)(()=>activations++)});
            Check(activations==1,"SwitchVisible deferred the activation callback");
        });
        Check(activations==1,"A late animation callback retried the foreground request");
    }
    static void ExpectSurface(IntPtr window,System.Drawing.Point point,string operation){
        var timeout=Stopwatch.StartNew();
        do{
            if(GetAncestor(WindowFromPoint(point),2)==window&&!IsIconic(window))return;
            Pump(20);
        }while(timeout.ElapsedMilliseconds<2400);
        throw new Exception(operation+": actual client hit "+GetAncestor(WindowFromPoint(point),2)+" expected "+window);
    }
    static void ExerciseNativeWindowOrder(Window dock,AppWindow a,AppWindow b){
        var bounds=Forms.Screen.PrimaryScreen.Bounds;
        var point=new System.Drawing.Point(bounds.Left+bounds.Width/2,bounds.Top+bounds.Height/2);
        Check(SetWindowPos(a.Handle,new IntPtr(-1),0,0,0,0,0x13)&&OnTop(a.Handle)&&!OnTop(b.Handle),"Could not set up a single topmost maximized app");
        ExpectSurface(a.Handle,point,"Topmost source before switch");
        var visible=dock.GetType().Assembly.GetType("WindowSwitchAnimation",true).GetMethod("HasExposedArea",BindingFlags.Static|BindingFlags.NonPublic);
        Check(!(bool)visible.Invoke(null,new object[]{b.Handle}),"Fully occluded target counted as exposed");
        Action preserveBands=()=>{
            Check(OnTop(a.Handle),"Dock demoted an application's own topmost window");
            Check(!OnTop(b.Handle)&&GetProp(b.Handle,"LumaDock.SelectedWindowOwner")==IntPtr.Zero,"Dock promoted or marked a normal application window");
        };
        // A target may own the keyboard focus despite a pinned window above
        // it. Selecting its Dock icon must not minimize the hidden client.
        Action selectB=()=>ClickAndCheck(dock,b,a,false,preserveBands,b.Handle);
        ExpectNoSwitchVisual("Pinned application covers selected window",selectB);
        Pump(650);preserveBands();
        ExpectSurface(a.Handle,point,"User-pinned app remains above the normal band");
        ShowWindowAsync(b.Handle,6);
        for(int i=0;i<60&&!IsIconic(b.Handle);i++)Pump(15);
        Check(IsIconic(b.Handle),"Test window did not minimize");
        ClickAndCheck(dock,b,a,true,()=>{
            // Only the fixture's native UI thread runs here. A restore queued
            // for the Dock dispatcher's animation completion cannot pass.
            var timeout=Stopwatch.StartNew();
            while(IsIconic(b.Handle)&&timeout.ElapsedMilliseconds<400)Thread.Sleep(4);
            Check(!IsIconic(b.Handle),"Minimized app was left waiting for the animation to restore it");
        });
        for(int i=0;i<140&&IsIconic(b.Handle);i++)Pump(15);
        Check(IsZoomed(b.Handle),"Target lost its maximized placement after restore");
        preserveBands();
        ShowWindowAsync(a.Handle,6);
        for(int i=0;i<60&&!IsIconic(a.Handle);i++)Pump(15);
        Check(IsIconic(a.Handle),"Could not put away the test's pinned app");
        // Neither of these windows is launched from or activated by the Dock.
        // On an inactive desktop the foreground API is unavailable. Check the
        // native HWND actually receiving input after each external open.
        using(var folder=new AppWindow("ChinoDockExternalFolder")){
            Pump(700);preserveBands();
            Check(!OnTop(folder.Handle),"New external folder became topmost");
            ExpectSurface(folder.Handle,point,"New external folder covers the application selected in the Dock");
        }
        foreach(bool owned in new[]{true,false}){
            string name=owned?"Owned":"Independent";
            Check(PostMessage(b.Handle,owned?OpenViewer:OpenIndependentViewer,IntPtr.Zero,IntPtr.Zero),"Could not request the app's image window");
            IntPtr viewer=IntPtr.Zero;
            for(int i=0;i<120&&viewer==IntPtr.Zero;i++){Pump(15);viewer=FindWindow(null,"ChinoDockSwitchB "+name+" Viewer");}
            Check(viewer!=IntPtr.Zero&&GetWindow(viewer,4)==(owned?b.Handle:IntPtr.Zero),"Unexpected image window owner");
            Rectangle r;Check(GetWindowRect(viewer,out r),"Image viewer has no bounds");
            var viewerPoint=new System.Drawing.Point((r.Left+r.Right)/2,(r.Top+r.Bottom)/2);
            Pump(700);preserveBands();
            Check(!OnTop(viewer),"Image viewer inherited an unwanted topmost style");
            ExpectSurface(viewer,viewerPoint,name+" image window remains in front of the main window");
            PostMessage(viewer,0x10,IntPtr.Zero,IntPtr.Zero);
            for(int i=0;i<80&&IsWindow(viewer);i++)Pump(12);
            Check(!IsWindow(viewer),"Fixture viewer did not close");
        }
    }
    internal static void Run(Assembly asm){
        Check(FindWindow("Shell_TrayWnd",null)==IntPtr.Zero,"Desktop is not isolated");
        ExerciseAbandonedRecovery(asm);
        using(var a=new AppWindow("ChinoDockSwitchA"))
        using(var b=new AppWindow("ChinoDockSwitchB")){
            var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(app.Dispatcher));
            var type=asm.GetType("Dock",true);
            var dock=(Window)Activator.CreateInstance(type,new object[]{true});
            var flags=Enum.Parse(asm.GetType("DockFeature",true),"Dock,ShowNativeTaskbar,Motion");
            type.GetField("features",Members).SetValue(dock,flags);
            var guard=type.GetField("guardReady",Members);
            try{
                dock.Show();
                var map=(IDictionary)type.GetField("windowTiles",Members).GetValue(dock);
                for(int i=0;i<150&&(!map.Contains(a.Handle)||!map.Contains(b.Handle));i++)Pump(20);
                Check(map.Contains(a.Handle)&&map.Contains(b.Handle),"Dock did not enumerate both independent applications");
                var eventsType=asm.GetType("WindowEvents",true);
                Func<IntPtr,bool,System.Drawing.Point> position=(h,restoring)=>new System.Drawing.Point(50,50);
                var effects=Activator.CreateInstance(eventsType,Members,null,new object[]{dock.Dispatcher,position},null);
                type.GetField("windowEvents",Members).SetValue(dock,effects);
                var renderer=asm.GetType("MinimizeEffect",true);
                renderer.GetMethod("Warm",BindingFlags.NonPublic|BindingFlags.Static).Invoke(null,null);
                var ready=renderer.GetProperty("Ready",BindingFlags.NonPublic|BindingFlags.Static);
                var timeout=Stopwatch.StartNew();
                while(!(bool)ready.GetValue(null,null)&&timeout.ElapsedMilliseconds<4000)Pump(20);
                Check((bool)ready.GetValue(null,null),"Real native animation renderer did not warm");
                var remember=eventsType.GetMethod("Remember",Members);
                var frame=eventsType.GetMethod("Frame",Members);
                foreach(var fixture in new[]{a,b}){
                    remember.Invoke(effects,new object[]{fixture.Handle,true,true,false});
                    timeout.Restart();
                    while(frame.Invoke(effects,new object[]{fixture.Handle})==null&&timeout.ElapsedMilliseconds<2000)Pump(10);
                    Check(frame.Invoke(effects,new object[]{fixture.Handle})!=null,"Real test window snapshot was not captured");
                }
                guard.SetValue(dock,true);
                // Cover both maximized apps at the point used by the animation
                // decision, including on machines that throttle private desktops.
                var center=Forms.Screen.PrimaryScreen.Bounds;
                Check(SetWindowPos(b.Handle,IntPtr.Zero,0,0,0,0,0x13),"Could not stage the normal window behind the center overlay");
                using(var overlay=new Forms.Form{FormBorderStyle=Forms.FormBorderStyle.FixedToolWindow,TopMost=true,
                    ShowInTaskbar=false,StartPosition=Forms.FormStartPosition.Manual,Bounds=new System.Drawing.Rectangle(center.Width/2-64,center.Height/2-64,128,128)}){
                    overlay.Show();Pump(150);
                    var covered=type.GetMethod("IsCovered",BindingFlags.Static|BindingFlags.NonPublic);
                    Check((bool)covered.Invoke(null,new object[]{a.Handle})&&!(bool)covered.Invoke(null,new object[]{b.Handle}),
                        "A centered floating tool was mistaken for a fully obscured ordinary window");
                    var exposed=asm.GetType("WindowSwitchAnimation",true).GetMethod("HasExposedArea",BindingFlags.NonPublic|BindingFlags.Static);
                    Check((bool)exposed.Invoke(null,new object[]{b.Handle}),"A small center overlay hid the entire maximized application");
                    ClickAndCheck(dock,b,a);
                    ClickAndCheck(dock,a,b);
                    Check(!OnTop(a.Handle)&&!OnTop(b.Handle),"A small tool overlay changed ordinary app z-order bands");
                }
                Console.WriteLine("PASS occupied maximized windows A/B: both Dock clicks preserved native maximized placement.");
                bool composed=CanCaptureScene(dock);
                if(composed&&SetForegroundWindow(a.Handle)&&GetForegroundWindow()==a.Handle)
                    ExpectNativeExpansion("Routed click between ordinary maximized windows",()=>ClickAndCheck(dock,b,a));
                else ExerciseRenderer(dock,a,b);
                ExerciseRejectedActivation(dock,GetForegroundWindow()==a.Handle?b:a);
                ExerciseNativeWindowOrder(dock,a,b);
                // Keep the isolated test out of the real shell's taskbar restoration path.
                guard.SetValue(dock,false);
                dock.Close();Pump(160);
                Check(OnTop(a.Handle)&&!OnTop(b.Handle),"Closing Dock did not restore both original z-order bands");
                Console.WriteLine("PASS native window order: no false expansion on rejected or fully covered selections; immediate restore; original z-order bands preserved; new folder-style windows and both owned and independent image viewers stayed visible.");
            }finally{guard.SetValue(dock,false);if(dock.IsLoaded)dock.Close();app.Shutdown();}
        }
    }
}
