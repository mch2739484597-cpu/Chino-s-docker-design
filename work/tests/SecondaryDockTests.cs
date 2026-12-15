// Opt-in local display test. Build actual WPF shelves from a preview controller,
// with no shell replacement, global hooks, registry writes or external launches.
using System;
using System.Collections;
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

class SecondaryDockTests {
    const BindingFlags All=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance|BindingFlags.Static;
    [DllImport("user32.dll")]static extern IntPtr SetThreadDpiAwarenessContext(IntPtr id);
    [DllImport("user32.dll")]static extern bool GetWindowRect(IntPtr h,out Drawing.Rectangle r);
    [DllImport("user32.dll")]static extern bool IsWindow(IntPtr h);
    [DllImport("user32.dll")]static extern IntPtr MonitorFromPoint(Drawing.Point p,uint flags);
    [StructLayout(LayoutKind.Sequential)]struct Monitor{public int Size;public Drawing.Rectangle Bounds,Work;public int Flags;}
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern bool GetMonitorInfo(IntPtr h,ref Monitor info);
    static Drawing.Rectangle PhysicalMonitor(Drawing.Point point){
        var h=MonitorFromPoint(point,0);
        IntPtr ctx=SetThreadDpiAwarenessContext(new IntPtr(-4));
        try{
            var m=new Monitor{Size=Marshal.SizeOf(typeof(Monitor))};
            Check(h!=IntPtr.Zero&&GetMonitorInfo(h,ref m),"no physical monitor");
            var r=m.Bounds;
            return Drawing.Rectangle.FromLTRB(r.X,r.Y,r.Width,r.Height);
        }finally{SetThreadDpiAwarenessContext(ctx);}
    }
    [DllImport("user32.dll")]static extern IntPtr GetForegroundWindow();
    static object Get(object obj,string name){return obj.GetType().GetField(name,All).GetValue(obj);}
    static void Set(object obj,string name,object v){obj.GetType().GetField(name,All).SetValue(obj,v);}
    static object Call(object obj,string name,params object[] vals){return obj.GetType().GetMethod(name,All).Invoke(obj,vals);}
    static void Check(bool value,string label){if(!value)throw new Exception(label);}
    static void Pump(int ms){
        var frame=new DispatcherFrame();
        var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(ms)};
        timer.Tick+=(s,e)=>{timer.Stop();frame.Continue=false;};
        timer.Start();Dispatcher.PushFrame(frame);
    }
    static Drawing.Rectangle Physical(IntPtr h){
        IntPtr ctx=SetThreadDpiAwarenessContext(new IntPtr(-4));
        try{
            Drawing.Rectangle r;
            Check(GetWindowRect(h,out r),"missing shelf window");
            return Drawing.Rectangle.FromLTRB(r.X,r.Y,r.Width,r.Height);
        }finally{SetThreadDpiAwarenessContext(ctx);}
    }
    static void Run(Assembly assembly){
        var type=assembly.GetType("Dock",true);
        var feature=assembly.GetType("DockFeature");
        var entry=type.GetNestedType("Entry",All);
        var entries=(IList)Activator.CreateInstance(typeof(System.Collections.Generic.List<>).MakeGenericType(entry));
        int clicks=0;
        for(int n=0;n<11;n++){
            var v=Activator.CreateInstance(entry,All,null,new object[]{"Control "+n,"\uE713","#585C68","#313139",(Action)(()=>clicks++)},null);
            entries.Add(v);
        }
        var dock=(Window)Activator.CreateInstance(type,All,null,new object[]{true},null);
        var main=new WindowInteropHelper(dock).EnsureHandle();
        var original=Physical(main);
        var screens=Forms.Screen.AllScreens;
        try{
            Call(dock,"SyncDisplays");
            var shelves=(IDictionary)Get(dock,"secondaryShelves");
            Check(shelves.Count==screens.Length-1,"wrong number of displays");
            Console.WriteLine("Displays="+screens.Length+" shelves="+shelves.Count);
            foreach(DictionaryEntry pair in shelves){
                var other=(Window)pair.Value;
                var screen=Get(other,"display");
                var b=(Drawing.Rectangle)Get(screen,"Physical");
                Console.WriteLine("reported="+b+" physical="+Physical(new WindowInteropHelper(other).Handle));
                Check(!(bool)Get(screen,"Primary"),"duplicate primary");
                Call(other,"UpdateSecondary",entries);
                var edge=new Drawing.Point(b.Left+b.Width/2,b.Bottom-1);
                var away=new Drawing.Point(b.Left+30,b.Top+10);
                var focus=GetForegroundWindow();
                Call(other,"TrackSecondary",away,IntPtr.Zero);
                Check(!other.IsVisible,"auto shelf appeared before edge");
                Call(other,"TrackSecondary",edge,IntPtr.Zero);Pump(390);
                var h=new WindowInteropHelper(other).Handle;
                var actual=Physical(h);
                Console.WriteLine("shown="+actual+" tiles="+((IList)Get(other,"tiles")).Count);
                Check(other.IsVisible&&!(bool)Get(other,"dockHidden"),"edge missed");
                Check(focus==GetForegroundWindow(),"shelf stole focus");
                var physicalBounds=(Drawing.Rectangle)Call(other,"RestingShelfBounds");
                Check(physicalBounds.Height>0,"empty layout");
                var virtualBounds=(Drawing.Rectangle)Get(screen,"Bounds");
                var monitor=PhysicalMonitor(new Drawing.Point(virtualBounds.Left+virtualBounds.Width/2,virtualBounds.Top+virtualBounds.Height/2));
                Check(Math.Abs(actual.Left+actual.Width/2-monitor.Left-monitor.Width/2)<=4&&Math.Abs(monitor.Bottom-actual.Bottom)<=12,"wrong screen placement "+actual+" vs "+monitor);
                var tiles=(IList)Get(other,"tiles");
                var tile=(FrameworkElement)tiles[1];var slot=(FrameworkElement)tile.Parent;
                Call(other,"ActivateTile",slot,IntPtr.Zero,edge);
                Check(clicks==1,"item action not delivered exactly once");clicks=0;
                Call(other,"TrackSecondary",away,IntPtr.Zero);Pump(550);
                Call(other,"TrackSecondary",away,IntPtr.Zero);Pump(315);
                Check(!other.IsVisible,"shelf did not retract");
                Call(other,"TrackSecondary",edge,IntPtr.Zero);Pump(60);
                Call(other,"SlideSecondary",true);Pump(45);
                Call(other,"TrackSecondary",edge,IntPtr.Zero);Pump(330);
                Check(other.IsVisible&&!(bool)Get(other,"dockHidden"),"stale animation hid reopened shelf");
                Call(other,"SlideSecondary",true);Pump(320);
                Set(other,"features",Enum.Parse(feature,"Dock, SecondaryAlways"));
                Set(other,"keepDockUntil",DateTime.MinValue);
                Call(other,"TrackSecondary",away,IntPtr.Zero);Pump(370);
                Check(other.IsVisible,"pinned shelf missing");
                Check(Physical(main)==original,"primary moved");
                Call(dock,"SyncDisplays");
                Check(shelves[pair.Key]==other,"unnecessary re-creation");
                Console.WriteLine("PASS edge / focus / action / retract / reversal / pinned / primary unchanged");
            }
            var handles=shelves.Values.Cast<Window>().Select(w=>new WindowInteropHelper(w).Handle).ToArray();
            Call(dock,"CloseSecondaryShelves");Pump(100);
            Check(shelves.Count==0&&handles.All(h=>!IsWindow(h)),"extra window survived teardown");
            Set(dock,"features",Enum.Parse(feature,"Dock, PrimaryOnly"));
            Call(dock,"SyncDisplays");Check(shelves.Count==0,"primary only");
            Console.WriteLine("PASS primary only / cleanup");
        }finally{Call(dock,"CloseSecondaryShelves");dock.Close();}
    }
    [STAThread] static int Main(string[] args){
        try{new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};Run(Assembly.LoadFrom(args[0]));return 0;}
        catch(Exception e){Console.WriteLine(e.GetBaseException());return 1;}
    }
}
