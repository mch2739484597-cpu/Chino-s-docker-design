// Opt-in interactive test. Only the running test build's own status glyphs
// are clicked. No clicks inside any panel, no radio or network changes.
using System;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Automation;
using System.Windows.Forms;
internal static class TrayPanelSwitchTests {
    const string App="Chino Docker design", Chevron="所有托盘图标", Wifi="Wi-Fi", Bluetooth="蓝牙设备";
    [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr c);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr root,IntPtr prev,string cls,string name);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern IntPtr GetProp(IntPtr h,string key);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr w,out int id);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr w);
    [DllImport("user32.dll")] static extern bool GetLayeredWindowAttributes(IntPtr w,out uint key,out byte alpha,out uint flags);
    [DllImport("user32.dll")] static extern int GetWindowRgnBox(IntPtr h,out Rectangle r);
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Point p);
    [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr w,int k);
    [DllImport("user32.dll")] static extern void mouse_event(uint flags,uint x,uint y,uint data,UIntPtr extra);
    static int pid;
    static Point placed,prior;
    static IntPtr bar;
    static volatile bool stop,watch;
    static volatile int exposed;
    static int seen,cycles;
    static IntPtr Find(string cls,string title,bool own){
        int id;
        for(IntPtr h=IntPtr.Zero;(h=FindWindowEx(IntPtr.Zero,h,cls,title))!=IntPtr.Zero;){
            if(IsWindowVisible(h)&&(!own||(GetWindowThreadProcessId(h,out id)!=0&&id==pid)))return h;
        }
        return IntPtr.Zero;
    }
    static IntPtr Native(){
        var h=Find("TopLevelWindowForOverflowXamlIsland",null,false);
        return h!=IntPtr.Zero?h:Find("NotifyIconOverflowWindow",null,false);
    }
    static bool Glass(){return Find(null,App+" 托盘",true)!=IntPtr.Zero;}
    static IntPtr Center(){return Find(null,"控制中心",true);}
    static void Check(bool ok,string msg){if(!ok)throw new Exception(msg);}
    static bool Wait(Func<bool> valid,int timeout){
        var sw=Stopwatch.StartNew();
        while(sw.ElapsedMilliseconds<timeout){if(valid())return true;Thread.Sleep(12);}
        return valid();
    }
    static bool Masked(IntPtr h){
        uint k,f;byte a;Rectangle r;
        return GetLayeredWindowAttributes(h,out k,out a,out f)&&(f&2)!=0&&a<=1||GetWindowRgnBox(h,out r)==1;
    }
    static void Sample(){
        while(!stop){
            if(watch){
                var h=Native();
                cycles++;
                if(h!=IntPtr.Zero){
                    seen++;
                    if(!Masked(h)&&IsWindowVisible(h)&&!Masked(h)){
                        if(exposed++==0)Console.WriteLine("Unmasked native overflow, glass={0}, control center={1}",Glass(),Center()!=IntPtr.Zero);
                    }
                }
            }
            Thread.Sleep(5);
        }
    }
    static Point Locate(string name){
        var root=AutomationElement.FromHandle(bar);
        var box=root.Current.BoundingRectangle;
        foreach(AutomationElement match in root.FindAll(TreeScope.Descendants,new PropertyCondition(AutomationElement.NameProperty,name))){
            var r=match.Current.BoundingRectangle;
            if(match.Current.ProcessId!=pid||r.IsEmpty||r.Width<=1||r.Width>=100||r.Height<=1||r.Height>=100||!box.Contains(r))continue;
            var point=new Point((int)(r.Left+r.Width/2),(int)(r.Top+r.Height/2));
            if(GetAncestor(WindowFromPoint(point),2)==bar)return point;
        }
        throw new Exception("Missing or covered status target "+name);
    }
    static void Click(string label){
        var target=Locate(label);
        Check(Cursor.Position==placed&&Control.MouseButtons==MouseButtons.None&&Control.ModifierKeys==Keys.None,"Pointer or keyboard in use");
        Cursor.Position=placed=target;Thread.Sleep(46);
        Check(Locate(label)==target&&Cursor.Position==target&&GetAncestor(WindowFromPoint(target),2)==bar,"Status item moved or covered "+label);
        mouse_event(2,0,0,0,UIntPtr.Zero);Thread.Sleep(26);mouse_event(4,0,0,0,UIntPtr.Zero);
    }
    static void ToggleAgain(){
        Check(Center()==IntPtr.Zero&&!Glass()&&Native()==IntPtr.Zero,"Unexpected tray before reopen");
        Click(Chevron);
        Check(Wait(()=>Glass()&&Native()!=IntPtr.Zero&&Masked(Native()),3200),"Arrow failed to reopen");
        Thread.Sleep(380);
        watch=true;
        Click(Chevron);
        Check(Wait(()=>!Glass()&&Native()==IntPtr.Zero,1800),"Arrow failed to close");
        Thread.Sleep(550);
        watch=false;
        Check(!Glass()&&Native()==IntPtr.Zero&&exposed==0,"Arrow close leaked native icons");
        Console.WriteLine("PASS arrow reopen and close");
    }
    static void Switch(bool viaBt,bool rapid){
        Check(Center()==IntPtr.Zero&&!Glass()&&Native()==IntPtr.Zero,"Tray or panel in use");
        int previous=exposed;
        Click(Chevron);
        if(!rapid){
            Check(Wait(()=>Glass()&&Native()!=IntPtr.Zero&&Masked(Native()),3200),"Opening failed");
            Thread.Sleep(470);
            Check(Glass()&&Native()!=IntPtr.Zero&&Masked(Native()),"Tray failed before switching");
        }
        watch=true;
        if(viaBt){
            Click(Bluetooth);
            Check(Wait(()=>Center()!=IntPtr.Zero,2000),"Bluetooth click lost");
            Thread.Sleep(rapid?80:380);
        }
        Click(Wifi);
        Thread.Sleep(1450);
        bool center=Center()!=IntPtr.Zero,glass=Glass(),native=Native()!=IntPtr.Zero;
        watch=false;
        Console.WriteLine("Tray -> {0}Wi-Fi, rapid={1}, center={2} glass={3} native={4} exposed={5}",viaBt?"Bluetooth -> ":"",rapid,center,glass,native,exposed-previous);
        if(center){Click(Wifi);Check(Wait(()=>Center()==IntPtr.Zero,1600),"Panel failed to dismiss");}
        Thread.Sleep(250);
        Check(center&&!native&&!glass&&Native()==IntPtr.Zero&&exposed==previous,"Unexpected panel or exposed overflow");
    }
    [STAThread] static int Main(string[] args){
        SetThreadDpiAwarenessContext(new IntPtr(-4));prior=placed=Cursor.Position;
        var t=new Thread(Sample){IsBackground=true};
        try{
            var p=Process.GetProcessById(pid=int.Parse(args[0]));
            Check(p.ProcessName==App&&p.MainModule.FileVersionInfo.ProductVersion.StartsWith("2.3.6-beta"),"Wrong build");
            bar=Find(null,App+" 状态栏",true);
            if(bar==IntPtr.Zero)bar=Find(null,App,true);
            Check(bar!=IntPtr.Zero,"Status bar not available");
            Console.WriteLine("{0} Tray={1}, Wifi={2}, BT={3}",p.MainModule.FileVersionInfo.ProductVersion,Locate(Chevron),Locate(Wifi),Locate(Bluetooth));
            Console.WriteLine("Initial center={0}, native={1}, glass={2}",Center()!=IntPtr.Zero,Native()!=IntPtr.Zero,Glass());
            t.Start();
            int count=int.Parse(args[1]);
            Check(count>=1&&count<=5,"Specify one to five rounds");
            for(int i=0;i<count;i++){
                Switch(false,false);Switch(true,false);
                if(args.Length>2){Switch(false,true);Switch(true,true);}
                ToggleAgain();
            }
            Console.WriteLine("PASS switch samples={0}, suppressed={1} exposed={2}",cycles,seen,exposed);
            return 0;
        }catch(Exception e){Console.WriteLine("FAIL "+e.Message);return 1;}
        finally{stop=true;if(t.IsAlive)t.Join(500);if(Cursor.Position==placed)Cursor.Position=prior;}
    }
}
