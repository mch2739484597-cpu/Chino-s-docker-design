using System;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using System.ComponentModel;
using Drawing=System.Drawing;
using Forms=System.Windows.Forms;

internal static class DockEdgeRevealTests {
    const BindingFlags Members=BindingFlags.NonPublic|BindingFlags.Public|BindingFlags.Instance;
    [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr ctx);
    [DllImport("user32.dll")] static extern bool GetCursorPos(out Drawing.Point p);
    [DllImport("user32.dll")] static extern bool SetCursorPos(int x,int y);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h,IntPtr after,int x,int y,int w,int height,int flags);
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Drawing.Point p);
    [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr h,uint flags);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd,out int pid);
    [DllImport("user32.dll")] static extern void mouse_event(uint flags,uint x,uint y,uint data,UIntPtr extra);
    [DllImport("user32.dll")] static extern bool SetLayeredWindowAttributes(IntPtr hwnd,uint key,byte alpha,uint flags);

    const int PaintTestWindow=0x8002;
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr hwnd,int message,IntPtr wp,IntPtr lp);
    sealed class Page : Forms.Form {
        protected override void WndProc(ref Forms.Message m){
            if(m.Msg==PaintTestWindow){
                BackColor=m.WParam==IntPtr.Zero?Drawing.Color.White:Drawing.Color.Black;
                Refresh();return;
            }
            base.WndProc(ref m);
        }
    }

    // Present the same desktop boundary used by Explorer to the real z-order scan.
    // This transparent window sits behind our fixture and does not intercept input.
    // Without it, an unrelated user's restored window can correctly keep the test Dock hidden.
    sealed class DesktopBoundary : IDisposable {
        const int NoActivate=0x08000000,Layered=0x80000,ToolWindow=0x80,Transparent=0x20,Topmost=8;
        [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
        struct WindowClass {
            internal uint style;
            internal IntPtr proc;
            internal int classBytes,windowBytes;
            internal IntPtr instance,icon,cursor,background;
            internal string menu,name;
        }
        [DllImport("user32.dll",CharSet=CharSet.Unicode,SetLastError=true)] static extern ushort RegisterClass(ref WindowClass cls);
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode)] static extern IntPtr GetModuleHandle(string module);
        [DllImport("kernel32.dll",CharSet=CharSet.Ansi,ExactSpelling=true)] static extern IntPtr GetProcAddress(IntPtr module,string name);
        [DllImport("user32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
        static extern IntPtr CreateWindowEx(int ex,string name,string title,uint style,int x,int y,int width,int height,
            IntPtr parent,IntPtr menu,IntPtr instance,IntPtr parameter);
        [DllImport("user32.dll")] static extern bool DestroyWindow(IntPtr window);
        readonly IntPtr desktopWindow;
        internal DesktopBoundary(){
            var module=GetModuleHandle(null);
            var cls=new WindowClass{instance=module,proc=GetProcAddress(GetModuleHandle("user32.dll"),"DefWindowProcW"),name="WorkerW"};
            if(RegisterClass(ref cls)==0)throw new Win32Exception(Marshal.GetLastWin32Error());
            var screen=Forms.Screen.PrimaryScreen.Bounds;
            desktopWindow=CreateWindowEx(NoActivate|Layered|ToolWindow|Transparent|Topmost,cls.name,"Chino edge test background",
                0x80000000,screen.Left,screen.Top,screen.Width,screen.Height,IntPtr.Zero,IntPtr.Zero,module,IntPtr.Zero);
            if(desktopWindow==IntPtr.Zero)throw new Win32Exception(Marshal.GetLastWin32Error());
            Check(SetLayeredWindowAttributes(desktopWindow,0,0,2),"Could not make the desktop fixture transparent");
            Check(SetWindowPos(desktopWindow,new IntPtr(-1),screen.Left,screen.Top,screen.Width,screen.Height,0x50),"Could not show the isolated test area");
        }
        public void Dispose(){DestroyWindow(desktopWindow);}
    }

    static void Check(bool condition,string message){if(!condition)throw new InvalidOperationException(message);}
    static object Field(object owner,string field){return owner.GetType().GetField(field,Members).GetValue(owner);}
    static void MovePointer(Drawing.Point point){Check(SetCursorPos(point.X,point.Y),"Could not position test pointer");}
    static void Pump(int ms){
        var frame=new DispatcherFrame();
        var timer=new DispatcherTimer(DispatcherPriority.Send){Interval=TimeSpan.FromMilliseconds(ms)};
        timer.Tick+=(s,e)=>{timer.Stop();frame.Continue=false;};
        timer.Start();Dispatcher.PushFrame(frame);
    }
    static void Until(Func<bool> condition,string failure){
        var clock=Stopwatch.StartNew();
        while(clock.ElapsedMilliseconds<5000){if(condition())return;Pump(40);}
        throw new InvalidOperationException(failure);
    }

    static void Test(Assembly asm){
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(app.Dispatcher));
        var type=asm.GetType("Dock",true);
        var window=(Window)Activator.CreateInstance(type,new object[]{true});
        var screen=Forms.Screen.PrimaryScreen.Bounds;
        var area=Forms.Screen.PrimaryScreen.WorkingArea;
        var away=new Drawing.Point(area.Left+area.Width/2,area.Top+area.Height/3);
        Drawing.Point original;
        Check(GetCursorPos(out original),"Cannot read current cursor position");
        var previousForeground=GetForegroundWindow();
        var start=new ProcessStartInfo(Assembly.GetExecutingAssembly().Location,"--fixture"){
            UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true
        };
        using(var fixture=Process.Start(start)){
            try{
                var ready=fixture.StandardOutput.ReadLineAsync();
                Check(ready.Wait(8000)&&!String.IsNullOrWhiteSpace(ready.Result),"Test fixture failed to open");
                var other=new IntPtr(Int64.Parse(ready.Result));
                int w=Math.Min(440,area.Width/2),h=Math.Min(220,area.Height/4);
                int x=area.Left+(area.Width-w)/2,clearY=away.Y-h/2;
                Action<int> move=y=>Check(SetWindowPos(other,IntPtr.Zero,x,y,w,h,0x10),"Cannot move test window");
                move(clearY);Pump(100);
                if(GetForegroundWindow()!=other){
                    MovePointer(away);Pump(40);
                    Check(GetAncestor(WindowFromPoint(away),2)==other,"Fixture covered; cannot safely activate it");
                    mouse_event(2,0,0,0,UIntPtr.Zero);mouse_event(4,0,0,0,UIntPtr.Zero);
                    Until(()=>GetForegroundWindow()==other,"Test fixture never received foreground");
                }
                MovePointer(away);
                window.Show();Pump(200);
                var flags=Enum.Parse(asm.GetType("DockFeature",true),"Dock, Bar, BottomBar");
                type.GetMethod("ApplyFeatures",Members).Invoke(window,new object[]{flags,false});
                var status=Field(window,"status");
                Check((bool)status.GetType().GetProperty("IsEmbedded",Members).GetValue(status,null),"Preview status did not merge into Dock");
                // Preview omits system-wide hooks and its edge timer. Enable the same timer
                // and callback used in the installed Dock, leaving the real shell intact.
                ((DispatcherTimer)Field(window,"edgeTimer")).Start();
                var resting=type.GetMethod("RestingShelfBounds",Members);
                Drawing.Rectangle shelf=Drawing.Rectangle.Empty;
                Until(()=>{shelf=(Drawing.Rectangle)resting.Invoke(window,null);return shelf.Width>100;},
                    "Dock shelf never acquired screen coordinates");
                // Freeze the fixture's list of running applications for the duration of the
                // pointer sequence. Its normal edge polling and WPF rendering stay active.
                ((DispatcherTimer)Field(window,"refresh")).Stop();
                Pump(700); // Let the in-flight app list finish sizing the shelf before positioning it.
                shelf=(Drawing.Rectangle)resting.Invoke(window,null);
                // An installed Dock also reacts to the real edge. Keep the test
                // control to its right without closing or changing the running app.
                window.Left+=(area.Right-shelf.Right-12)/VisualTreeHelper.GetDpi(window).DpiScaleX;
                window.UpdateLayout();Pump(100);
                shelf=(Drawing.Rectangle)resting.Invoke(window,null);
                var label=(System.Windows.Controls.TextBlock)Field(status,"audio");
                var p=label.PointToScreen(new Point(label.ActualWidth/2,label.ActualHeight/2));
                var center=new Drawing.Point((int)p.X,shelf.Top+shelf.Height/2);
                x=Math.Max(area.Left,Math.Min(area.Right-w,center.X-w/2));
                var handle=new WindowInteropHelper(window).Handle;
                var slide=(TranslateTransform)Field(window,"edgeSlide");
                Func<bool> shown=()=>!(bool)Field(window,"dockHidden")&&slide.Y<.5;
                Func<bool> hidden=()=>(bool)Field(window,"dockHidden")&&slide.Y>=window.Height;
                Console.WriteLine("Preview shelf {0}, sample point {1}",shelf,center);
                Until(shown,"Another real window already obstructs the test shelf, or the preview never appeared");
                move(Math.Max(area.Top,shelf.Bottom-h+16));
                Until(hidden,"A restored app overlapping the shelf did not hide the Dock");
                Check(!(bool)Field(window,"maximized"),"Foreground unexpectedly maximized; floating overlap was not exercised");
                foreach(int edgeX in new[]{screen.Left+1,screen.Right-2}){
                    MovePointer(new Drawing.Point(edgeX,screen.Bottom-1));
                    Until(shown,"Screen-bottom edge at x="+edgeX+" did not reveal the Dock");
                    Console.WriteLine("Reached screen edge x="+edgeX+"; shelf visible");
                    MovePointer(center);
                    int hitPid;GetWindowThreadProcessId(GetAncestor(WindowFromPoint(center),2),out hitPid);
                    Until(()=>GetAncestor(WindowFromPoint(center),2)==handle,"Revealed shelf is not above the fixture at "+center+"; hit="+hitPid+", preview="+Process.GetCurrentProcess().Id+", fixture="+fixture.Id);
                    foreach(var dark in new[]{false,true,false}){
                        Check(PostMessage(other,PaintTestWindow,new IntPtr(dark?1:0),IntPtr.Zero),"Fixture repaint failed");
                        var response=Stopwatch.StartNew();
                        Until(()=>((SolidColorBrush)label.Foreground).Color==(dark?Colors.White:Colors.Black),
                            "Wrong status color after reveal over an ordinary window");
                        Check(response.ElapsedMilliseconds<550,"Slow background update on the same window");
                        Pump(160);
                        Check(((SolidColorBrush)label.Foreground).Color==(dark?Colors.White:Colors.Black),"Unstable ink on hover");
                        Console.WriteLine("PASS revealed status over {0} page, response in {1} ms",dark?"dark":"light",response.ElapsedMilliseconds-160);
                    }
                    var hold=Stopwatch.StartNew();
                    while(hold.ElapsedMilliseconds<950){
                        Pump(40);
                        if(!shown()){
                            Drawing.Point actual;GetCursorPos(out actual);
                            int owner;GetWindowThreadProcessId(GetAncestor(WindowFromPoint(actual),2),out owner);
                            throw new InvalidOperationException("Dock retracted after "+hold.ElapsedMilliseconds+" ms; target="+center+
                                " cursor="+actual+" hit PID="+owner+" preview PID="+Process.GetCurrentProcess().Id+
                                " IsMouseOver="+window.IsMouseOver+" hidden="+Field(window,"dockHidden")+" slide="+slide.Y);
                        }
                    }
                    MovePointer(away);
                    Until(hidden,"Dock did not retract after the pointer left the shelf");
                    Console.WriteLine("PASS bottom edge x="+edgeX+" revealed merged Dock, held on hover, retracted on exit");
                }
                move(clearY);
                Until(shown,"Moving the overlapping window clear did not restore the Dock");
                Console.WriteLine("PASS normal-window overlap and recovery through the production edge timer");
            }finally{
                window.Close();app.Shutdown();
                if(!fixture.HasExited){fixture.CloseMainWindow();if(!fixture.WaitForExit(1500)){fixture.Kill();fixture.WaitForExit();}}
                SetCursorPos(original.X,original.Y);
                if(previousForeground!=IntPtr.Zero)SetForegroundWindow(previousForeground);
            }
        }
    }
    [STAThread] static int Main(string[] args){
        try{
            SetThreadDpiAwarenessContext(new IntPtr(-4));
            if(args[0]=="--fixture"){
                using(var background=new DesktopBoundary())
                using(var form=new Page{Text="Chino Dock edge test",BackColor=Drawing.Color.White,TopMost=true,StartPosition=Forms.FormStartPosition.CenterScreen}){
                    form.Shown+=(s,e)=>{form.Activate();Console.WriteLine(form.Handle.ToInt64());Console.Out.Flush();};
                    Forms.Application.Run(form);
                }
            }else PanelSettingsTests.PrivateRegistry(args[1],()=>Test(Assembly.LoadFrom(args[0])));
            return 0;
        }catch(Exception error){Console.Error.WriteLine(error);return 1;}
    }
}
