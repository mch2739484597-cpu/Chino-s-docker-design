param([string]$App = (Join-Path $PSScriptRoot '..\Chino Docker design.exe'))
$ErrorActionPreference = 'Stop'
$appPath = (Resolve-Path -LiteralPath $App).Path
Add-Type -ReferencedAssemblies System.Drawing,System.Windows.Forms -TypeDefinition @'
using System;
using System.Drawing;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;

public static class SplitShelfTest {
    [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
    [DllImport("user32.dll")] static extern bool SetLayeredWindowAttributes(IntPtr h,uint key,byte alpha,uint flags);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern IntPtr CreateWindowEx(uint ex,string cls,string title,
        uint style,int x,int y,int width,int height,IntPtr parent,IntPtr menu,IntPtr module,IntPtr create);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr window,int command);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern IntPtr GetProp(IntPtr window,string property);
    [DllImport("user32.dll")] static extern bool DestroyWindow(IntPtr window);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h,IntPtr after,int x,int y,int width,int height,uint flags);

    const BindingFlags Instance=BindingFlags.Instance|BindingFlags.NonPublic;
    static void Expect(string label,bool actual,bool expected) {
        if(actual!=expected)throw new Exception(label+" expected "+expected+" got "+actual);
    }
    public static void Run(string assembly) {
        var app=Assembly.LoadFrom(assembly);
        var native=app.GetType("ScreenEdge",true);
        var feature=app.GetType("DockFeature",true);
        var shouldReplace=native.GetMethod("ShouldReplaceTaskbar",BindingFlags.Static|BindingFlags.NonPublic);
        foreach(bool dock in new[]{false,true})foreach(bool custom in new[]{false,true})foreach(bool keep in new[]{false,true}){
            int flags=(dock?(int)Enum.Parse(feature,"Dock"):0)|(custom?(int)Enum.Parse(feature,"Bar"):0)|
                (keep?(int)Enum.Parse(feature,"ShowNativeTaskbar"):0);
            bool replacing=(bool)shouldReplace.Invoke(null,new[]{Enum.ToObject(feature,flags)});
            Expect("Taskbar policy for flags "+flags,replacing,dock&&!keep);
        }
        var boundary=native.GetMethod("BottomWithTaskbar",BindingFlags.Static|BindingFlags.NonPublic);
        var monitorBounds=new Rectangle(0,0,2560,1600);
        Action<int,Rectangle,int> bounds=(workBottom,taskbar,expected)=>{
            int bottom=(int)boundary.Invoke(null,new object[]{monitorBounds,workBottom,taskbar});
            if(bottom!=expected)throw new Exception("Dock boundary "+bottom+" expected "+expected+" for "+taskbar);
        };
        bounds(1528,new Rectangle(0,1528,2560,72),1528);
        bounds(1600,new Rectangle(0,1528,2560,72),1528);
        bounds(1600,new Rectangle(0,1570,2560,72),1570);
        bounds(1600,new Rectangle(0,1598,2560,72),1598);
        bounds(1528,new Rectangle(0,1598,2560,72),1598);
        bounds(1528,new Rectangle(0,1600,2560,72),1600);
        bounds(1600,new Rectangle(0,0,72,1600),1600);
        bounds(1600,new Rectangle(0,0,2560,72),1600);
        bounds(1600,new Rectangle(-2560,1528,2560,72),1600);
        var exposure=native.GetMethod("VisibleNativeBottom",BindingFlags.Static|BindingFlags.NonPublic);
        if((int)exposure.Invoke(null,new object[]{IntPtr.Zero,monitorBounds,1528})!=1600)
            throw new Exception("A stale work-area reservation should not lift the Dock after Explorer disappears");
        var step=app.GetType("Dock",true).GetMethod("FollowTaskbar",BindingFlags.Static|BindingFlags.NonPublic);
        foreach(int hz in new[]{30,60,120,240}){
            foreach(double factor in new[]{1d,1.5d,2d}){
                double hidden=1080,raised=hidden-48*factor,y=hidden,velocity=0;
                int distinct=0;
                for(int frame=0;frame<hz/2;frame++){
                    var args=new object[]{y,raised,velocity,1d/hz};
                    double next=(double)step.Invoke(null,args);
                    if(next>y||next<raised)throw new Exception("Dock rise reversed or overshot");
                    if(Math.Round(y)!=Math.Round(next))distinct++;
                    velocity=(double)args[2];y=next;
                }
                if(distinct<4||y!=raised||velocity!=0)throw new Exception("Dock rose in steps or did not settle at "+hz+" Hz");
                // Reverse a partly finished hide as Explorer is requested again.
                for(int frame=0;frame<hz;frame++){
                    double target=frame<hz/20?hidden:raised;
                    var args=new object[]{y,target,velocity,1d/hz};
                    y=(double)step.Invoke(null,args);velocity=(double)args[2];
                    if(y<raised||y>hidden)throw new Exception("Dock crossed the tray travel bounds after a reversal");
                }
                if(y!=raised)throw new Exception("Dock did not recover its open position after reversal");
            }
        }
        Console.WriteLine("PASS 30/60/120/240 Hz smooth motion, 100/150/200% scaling, mid-flight reversal");
        var type=app.GetType("DockShelfOverlap",true);
        var overlap=type.GetMethod("OverlapsShelf",BindingFlags.Static|BindingFlags.NonPublic);
        var work=new Rectangle(0,40,1920,1040);
        var shelf=new Rectangle(430,1008,1060,64);
        Action<string,Rectangle,bool> check=(label,window,expected)=>Expect(label,
            (bool)overlap.Invoke(null,new object[]{window,work,shelf}),expected);
        check("Left half",new Rectangle(0,40,960,1040),true);
        check("Right half",new Rectangle(960,40,960,1040),true);
        check("Bottom left quarter",new Rectangle(0,560,960,520),true);
        check("Bottom center third with zone gap",new Rectangle(648,568,624,504),true);
        check("Top right quarter",new Rectangle(960,40,960,520),false);
        check("Window clear of shelf",new Rectangle(0,40,400,1040),false);
        check("Floating window",new Rectangle(300,220,900,650),false);
        check("Second monitor",new Rectangle(-960,40,960,1040),false);
        check("Full work area already handled by foreground logic",work,false);
        check("Empty bounds",Rectangle.Empty,false);
        check("Floating window just touching from above",new Rectangle(500,708,650,300),false);
        check("Floating window overlapping by one pixel",new Rectangle(500,709,650,300),true);
        check("Floating window one pixel above",new Rectangle(500,707,650,300),false);
        check("Floating window just touching the side",new Rectangle(1490,1009,300,60),false);
        check("Floating window overlapping from the side",new Rectangle(1489,1009,300,60),true);
        var edge=type.GetMethod("AtBottomEdge",BindingFlags.Static|BindingFlags.NonPublic);
        var screen=new Rectangle(-1920,-120,1920,1200);
        Func<int,int,bool> atEdge=(x,y)=>(bool)edge.Invoke(null,new object[]{new Point(x,y),screen});
        Expect("Left corner reveals",atEdge(screen.Left,screen.Bottom-1),true);
        Expect("Right corner reveals",atEdge(screen.Right-1,screen.Bottom-1),true);
        Expect("Center reveals",atEdge(screen.Left+960,screen.Bottom-2),true);
        Expect("Above bottom edge",atEdge(screen.Left+960,screen.Bottom-3),false);
        Expect("Neighbouring monitor",atEdge(screen.Right,screen.Bottom-1),false);
        // Test only our fixture handles. Zero alpha and no-activate show commands keep the
        // foreground application and input untouched while Windows supplies real frame bounds.
        IntPtr prior=SetThreadDpiAwarenessContext(new IntPtr(-4));
        IntPtr owner=IntPtr.Zero,lower=IntPtr.Zero;
        var fixtures=new System.Collections.Generic.List<IntPtr>();
        try {
            var monitor=Screen.PrimaryScreen;
            var area=monitor.WorkingArea;
            int half=area.Height/2;
            var strip=new Rectangle(area.Left+area.Width/4,area.Bottom-64,area.Width/2,60);
            owner=CreateWindowEx(0x80,"STATIC","",0x80000000,0,0,1,1,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero);
            lower=CreateWindowEx(0x80000,"STATIC","Chino split fixture",0x80CF0000,area.Left,area.Top+half,
                area.Width/2,area.Height-half,owner,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero);
            if(owner==IntPtr.Zero||lower==IntPtr.Zero||!SetLayeredWindowAttributes(lower,0,0,2))
                throw new Exception("Cannot create transparent fixture window");
            ShowWindow(lower,4);
            var candidate=type.GetMethod("ObstructingWindow",BindingFlags.Static|BindingFlags.NonPublic);
            Func<IntPtr,int,bool> matches=(h,pid)=>(bool)candidate.Invoke(null,new object[]{h,pid,strip,area,"Static"});
            Expect("Visible bottom tile",matches(lower,-1),true);
            var scan=type.GetMethod("Occupied",Instance);
            Expect("Non-foreground tile in z-order",(bool)scan.Invoke(Activator.CreateInstance(type,true),
                new object[]{owner,-1,strip,monitor}),true);
            Expect("Ignore Dock process",matches(lower,System.Diagnostics.Process.GetCurrentProcess().Id),false);
            ShowWindow(lower,7);
            Expect("Ignore minimized tile",matches(lower,-1),false);
            ShowWindow(lower,0);
            Expect("Ignore hidden tile",matches(lower,-1),false);
            Func<uint,uint,IntPtr,IntPtr> fixture=(ex,style,parent)=>{
                var h=CreateWindowEx(ex|0x80000,"STATIC","Chino overlap fixture",style,strip.Left+12,strip.Top-54,
                    180,82,parent,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero);
                if(h==IntPtr.Zero)throw new Exception("Cannot create overlap fixture");
                fixtures.Add(h);
                if(!SetLayeredWindowAttributes(h,0,0,2))throw new Exception("Cannot hide fixture pixels");
                ShowWindow(h,4);
                return h;
            };
            Expect("Fixed-size captioned dialog",matches(fixture(0,0x80C80000,owner),-1),true);
            var flat=fixture(0,0x80000000,IntPtr.Zero);
            Expect("Frameless floating application",matches(flat,-1),true);
            var mask=app.GetType("ShellBars",true).GetMethod("MaskBar",BindingFlags.Static|BindingFlags.NonPublic);
            mask.Invoke(null,new object[]{flat,false});
            Expect("Replacement masks only the fixture",GetProp(flat,"LumaDock.ShellRegion")!=IntPtr.Zero,true);
            mask.Invoke(null,new object[]{flat,true});
            Expect("Re-enabling the native taskbar releases its region",GetProp(flat,"LumaDock.ShellRegion")!=IntPtr.Zero,false);
            mask.Invoke(null,new object[]{lower,true});
            Expect("Restoring a previously untouched window preserves hidden state",IsWindowVisible(lower),false);
            Expect("Shell taskbar class", (bool)candidate.Invoke(null,new object[]{flat,-1,strip,area,"Shell_TrayWnd"}),false);
            if(!SetWindowPos(flat,IntPtr.Zero,strip.Left+12,strip.Top-100,0,0,0x15))
                throw new Exception("Cannot move fixture");
            Expect("Floating application moved clear",matches(flat,-1),false);
            Expect("Owned popup",matches(fixture(0,0x80000000,owner),-1),false);
            Expect("Click-through overlay",matches(fixture(0x20,0x80000000,IntPtr.Zero),-1),false);
            Expect("Desktop pet overlay",matches(fixture(8,0x80000000,IntPtr.Zero),-1),false);
            Expect("Tool window",matches(fixture(0x80,0x80C80000,owner),-1),false);
            Expect("Non-activating overlay",matches(fixture(0x08000000,0x80C80000,owner),-1),false);
        } finally {
            foreach(var h in fixtures)DestroyWindow(h);
            if(lower!=IntPtr.Zero)DestroyWindow(lower);
            if(owner!=IntPtr.Zero)DestroyWindow(owner);
            if(prior!=IntPtr.Zero)SetThreadDpiAwarenessContext(prior);
        }
    }
}
'@
[SplitShelfTest]::Run($appPath)
'Passed 8 taskbar preferences, 9 placements, stale work-area fallback, 15 overlap geometries, 5 edge positions and 17 native window checks.'
