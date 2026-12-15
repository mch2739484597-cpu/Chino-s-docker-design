using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Automation;
using System.Windows.Forms;

// Run against the specified test process only, with the default multi-screen
// configuration. No clicks or keystrokes: invoke only the Dock overflow button.
internal static class LiveShell236Tests {
    [DllImport("user32.dll")]static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern IntPtr FindWindowEx(IntPtr parent,IntPtr prior,string cls,string name);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern IntPtr GetProp(IntPtr w,string name);
    [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr w,out int pid);
    [DllImport("user32.dll")]static extern int GetWindowRgnBox(IntPtr w,out Rectangle r);
    [DllImport("user32.dll")]static extern bool GetWindowRect(IntPtr w,out Rectangle r);
    [DllImport("user32.dll")]static extern bool IsWindowVisible(IntPtr w);
    [DllImport("user32.dll")]static extern IntPtr GetForegroundWindow();
    [DllImport("dwmapi.dll")]static extern int DwmGetWindowAttribute(IntPtr w,int a,out int state,int n);
    static int pid;
    static volatile bool stop;
    static int samples,cloaked,leaks,empty,brackets,hidden;
    const string Title="Chino Docker design";
    static void Check(bool ok,string detail){if(!ok)throw new InvalidOperationException(detail);}
    static IEnumerable<IntPtr> Windows(string cls=null,string title=null,bool app=false){
        int id;
        for(IntPtr w=IntPtr.Zero;(w=FindWindowEx(IntPtr.Zero,w,cls,title))!=IntPtr.Zero;)
            if(!app||GetWindowThreadProcessId(w,out id)!=0&&id==pid)yield return w;
    }
    static bool IsOpen(string title){return Windows(null,title,true).Any(IsWindowVisible);}
    static bool Overflow(){return Windows("TopLevelWindowForOverflowXamlIsland").Any(IsWindowVisible)||Windows("NotifyIconOverflowWindow").Any(IsWindowVisible);}
    static Rectangle Bounds(IntPtr w){
        Rectangle raw;
        if(!GetWindowRect(w,out raw))return Rectangle.Empty;
        return Rectangle.FromLTRB(raw.Left,raw.Top,raw.Width,raw.Height);
    }
    static bool Wait(Func<bool> test,int ms){
        var sw=Stopwatch.StartNew();
        do{if(test())return true;Thread.Sleep(40);}while(sw.ElapsedMilliseconds<ms);
        return test();
    }
    static IntPtr[] Bars(){return Windows("Shell_TrayWnd").Concat(Windows("Shell_SecondaryTrayWnd")).ToArray();}
    static void Observe(){
        SetThreadDpiAwarenessContext(new IntPtr(-4));
        while(!stop){
            foreach(var w in Bars()){
                int c;Rectangle r;
                int k=GetWindowRgnBox(w,out r);
                bool cloak=DwmGetWindowAttribute(w,14,out c,4)==0&&c!=0;
                if(k==1)empty++;
                if(cloak)cloaked++;
                if(!IsWindowVisible(w))hidden++;
                else if(k!=1&&!cloak){leaks++;if(leaks==1)Console.WriteLine("Visible native bar "+Bounds(w)+" region="+k);}
                samples++;
            }
            brackets++;Thread.Sleep(5);
        }
    }
    static InvokePattern Button(){
        var query=new AndCondition(new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Button),
            new PropertyCondition(AutomationElement.NameProperty,"所有托盘图标"));
        foreach(var w in Windows(null,null,true)){
            try{
                if(!IsWindowVisible(w))continue;
                var match=AutomationElement.FromHandle(w).FindFirst(TreeScope.Descendants,query);
                object action;
                if(match!=null&&match.Current.IsEnabled&&match.TryGetCurrentPattern(InvokePattern.Pattern,out action))return (InvokePattern)action;
            }catch(ElementNotAvailableException){}
        }
        return null;
    }
    static void Tray(){
        Check(!Overflow()&&!IsOpen(Title+" 托盘"),"Overflow already in use");
        InvokePattern button=null;
        Check(Wait(()=>{button=Button();return button!=null;},2700),"Missing overflow button");
        bool opened=false;
        try{
            button.Invoke();
            opened=Wait(()=>Overflow()&&IsOpen(Title+" 托盘"),4200);
            Thread.Sleep(550);
            Console.WriteLine("Tray ready={0} nativeHost={1} DockGlass={2}",opened,Overflow(),IsOpen(Title+" 托盘"));
            Check(opened&&Overflow()&&IsOpen(Title+" 托盘"),"Tray did not open fully");
        }finally{
            if(IsOpen(Title+" 托盘")||opened&&Overflow())button.Invoke();
            Check(Wait(()=>!Overflow()&&!IsOpen(Title+" 托盘"),3900),"Tray did not retract");
        }
        Console.WriteLine("PASS native overflow and Dock tray opened and closed");
    }
    static void Run(){
        var process=Process.GetProcessById(pid);
        Check(process.ProcessName==Title&&process.MainModule.FileVersionInfo.ProductVersion.StartsWith("2.3.6-beta"),"Test build must be running");
        var screens=Screen.AllScreens;
        Check(screens.Length>=2,"Two or more displays required");
        Check(Wait(()=>IsOpen(Title)&&Bars().Any()&&Bars().All(w=>GetProp(w,"LumaDock.ShellRegion")!=IntPtr.Zero),7500),"Shell replacement did not start");
        Thread.Sleep(800);
        var primary=Windows(null,Title,true).First(IsWindowVisible);
        string label=Title+" 副屏 Dock";
        Point original=Cursor.Position,placed=original;
        Action<Point> place=p=>{Cursor.Position=p;placed=Cursor.Position;Check(placed==p,"Pointer did not reach test location");};
        var monitor=new Thread(Observe){IsBackground=true};
        monitor.Start();
        try{
            var main=Screen.PrimaryScreen.Bounds;
            place(new Point(main.Left+main.Width/2,main.Bottom-1));
            Thread.Sleep(600);
            var b=Bounds(primary);
            Console.WriteLine("Displays={0} bars={1} primary={2}",screens.Length,Bars().Length,b);
            Check(main.Contains(new Point(b.Left+b.Width/2,b.Bottom-5)),"Title shelf outside primary");
            foreach(var display in screens.Where(s=>!s.Primary)){
                var d=display.Bounds;
                Func<IntPtr> shelf=()=>Windows(null,label,true).FirstOrDefault(w=>IsWindowVisible(w)&&d.Contains(new Point(Bounds(w).Left+Bounds(w).Width/2,Bounds(w).Bottom-5)));
                var focus=GetForegroundWindow();
                place(new Point(d.Left+d.Width/2,d.Bottom-1));
                int edgeSamples=0,departed=0;
                bool visible=Wait(()=>{
                    edgeSamples++;
                    var p=Cursor.Position;
                    if(!d.Contains(p)||p.Y<d.Bottom-3)departed++;
                    return shelf()!=IntPtr.Zero;
                },1900);
                Thread.Sleep(350);
                var r=Bounds(shelf());
                Console.WriteLine("Edge reached={0} display={1} shelf={2} detected={3} windows={4} position={5} departed={6}/{7} focusMoved={8}",placed,d,r,visible,
                    String.Join(" ",Windows(null,label,true).Select(w=>Bounds(w)+" visible="+IsWindowVisible(w))),Cursor.Position,departed,edgeSamples,GetForegroundWindow()!=focus);
                Check(departed==0,"Pointer left the edge during the probe");
                Check(visible&&r.Width>=200&&Math.Abs(d.Bottom-r.Bottom)<=12&&Math.Abs(d.Left+d.Width/2-r.Left-r.Width/2)<=5,"Secondary shelf missing or misplaced");
                Check(GetForegroundWindow()==focus,"Revealing shelf took focus");
                place(new Point(r.Left+r.Width/2,r.Bottom-27));
                Thread.Sleep(680);
                Check(shelf()!=IntPtr.Zero,"Secondary shelf disappeared on hover");
                place(new Point(d.Left+d.Width/2,d.Top+d.Height/2));
                Check(Wait(()=>shelf()==IntPtr.Zero,1700),"Secondary shelf stuck open");
                Check(Math.Abs(Bounds(primary).Top-b.Top)<=2,"Secondary shelf moved primary");
                Console.WriteLine("PASS actual bottom edge, enter shelf, hover, leave, focus and main placement");
            }
            place(new Point(main.Left+main.Width/2,main.Bottom-1));
            Thread.Sleep(520);
            place(new Point(main.Right-15,main.Bottom-1));Thread.Sleep(410);
            place(new Point(main.Left+main.Width/2,main.Top+main.Height/2));
            Tray();
            Check(!process.HasExited,"Dock stopped");
        }finally{
            if(Cursor.Position==placed)Cursor.Position=original;
            stop=true;monitor.Join(1800);
            Console.WriteLine("Sampling passes={0}, shell surfaces={1} emptyRegion={2} cloaked={3} exposed={4} hidden={5}",brackets,samples,empty,cloaked,leaks,hidden);
        }
        Check(samples>100&&leaks==0,"Native taskbar exposed");
        Console.WriteLine("PASS hidden Windows taskbars");
    }
    [STAThread]static int Main(string[] argv){
        try{
            SetThreadDpiAwarenessContext(new IntPtr(-4));pid=Int32.Parse(argv[0]);Run();return 0;
        }catch(Exception e){Console.Error.WriteLine(e);return 1;}
    }
}
