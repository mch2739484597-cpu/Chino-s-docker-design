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
    [DllImport("user32.dll")] static extern bool DestroyWindow(IntPtr window);

    const BindingFlags Instance=BindingFlags.Instance|BindingFlags.NonPublic;
    static void Expect(string label,bool actual,bool expected) {
        if(actual!=expected)throw new Exception(label+" expected "+expected+" got "+actual);
    }
    public static void Run(string assembly) {
        var type=Assembly.LoadFrom(assembly).GetType("DockShelfOverlap",true);
        var bottom=type.GetMethod("BottomTile",BindingFlags.Static|BindingFlags.NonPublic);
        var work=new Rectangle(0,40,1920,1040);
        var shelf=new Rectangle(430,1008,1060,64);
        Action<string,Rectangle,bool> check=(label,window,expected)=>Expect(label,
            (bool)bottom.Invoke(null,new object[]{window,work,shelf,12}),expected);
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
        // Test only our fixture handles. Zero alpha and no-activate show commands keep the
        // foreground application and input untouched while Windows supplies real frame bounds.
        IntPtr prior=SetThreadDpiAwarenessContext(new IntPtr(-4));
        IntPtr owner=IntPtr.Zero,lower=IntPtr.Zero;
        try {
            var monitor=Screen.PrimaryScreen;
            var area=monitor.WorkingArea;
            int half=area.Height/2;
            var strip=new Rectangle(area.Left+area.Width/4,area.Bottom-64,area.Width/2,60);
            owner=CreateWindowEx(0x80,"STATIC","",0x80000000,0,0,1,1,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero);
            lower=CreateWindowEx(0x80020,"STATIC","Chino split fixture",0x80CF0000,area.Left,area.Top+half,
                area.Width/2,area.Height-half,owner,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero);
            if(owner==IntPtr.Zero||lower==IntPtr.Zero||!SetLayeredWindowAttributes(lower,0,0,2))
                throw new Exception("Cannot create transparent fixture window");
            ShowWindow(lower,4);
            var tile=type.GetMethod("TiledWindow",BindingFlags.Static|BindingFlags.NonPublic);
            Func<int,bool> matches=pid=>(bool)tile.Invoke(null,new object[]{lower,pid,strip,area,monitor,16});
            Expect("Visible bottom tile",matches(-1),true);
            var scan=type.GetMethod("Occupied",Instance);
            Expect("Non-foreground tile in z-order",(bool)scan.Invoke(Activator.CreateInstance(type,true),
                new object[]{owner,-1,strip,monitor,16}),true);
            Expect("Ignore Dock process",matches(System.Diagnostics.Process.GetCurrentProcess().Id),false);
            ShowWindow(lower,7);
            Expect("Ignore minimized tile",matches(-1),false);
            ShowWindow(lower,0);
            Expect("Ignore hidden tile",matches(-1),false);
        } finally {
            if(lower!=IntPtr.Zero)DestroyWindow(lower);
            if(owner!=IntPtr.Zero)DestroyWindow(owner);
            if(prior!=IntPtr.Zero)SetThreadDpiAwarenessContext(prior);
        }
    }
}
'@
[SplitShelfTest]::Run($appPath)
'Passed 10 layout cases and 5 native split-window checks.'
