using System;
using System.Reflection;
using System.Windows;
using System.Windows.Interop;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using Pixel=System.Drawing.Point;

class TabletChecks {
    const BindingFlags F=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Static|BindingFlags.Instance;
    static Assembly app,tablet;
    static int pass;
    static object Call(object target,string method,params object[] args){
        return (target as Type??target.GetType()).GetMethod(method,F).Invoke(target is Type?null:target,args);
    }
    static void Check(bool ok,string text){
        if(!ok)throw new Exception(text);
        Console.WriteLine("PASS "+text);pass++;
    }
    static void Game(string path,string args,bool expected){
        bool result=(bool)Call(app.GetType("Dock",true),"GameLaunch",path,args);
        Check(result==expected,(expected?"block ":"allow ")+path+" "+args);
    }
    static void Games(){
        foreach(string game in new[]{"CS2.exe","r5apex.exe","r5apex_dx12.exe","VALORANT.exe","Valorant-Win64-Shipping.exe","Endfield.exe"})
            Game(@"X:\test\"+game,null,true);
        Game("RiotClientServices.exe","--launch-product=valorant",true);
        Game("Launcher.exe","--game=Endfield",true);
        Game("Steam.exe","-applaunch 730",true);
        Game("Steam.exe","-applaunch 1172470",true);
        Game("steam://run/730/",null,true);
        Game("steam://rungameid/1172470",null,true);
        Game(@"shell:AppsFolder\Valve.Steam.App.730",null,true);
        Game("steam://run/7301",null,false);
        Game("Steam.exe","-applaunch 7300",false);
        Game("RiotClientServices.exe","--launch-product=valorant-extra",false);
        Game("cs2.exe","-windowed",false);
        Game("Endfield.exe","-WINDOW",false);
        Game("Steam.exe","-applaunch 730 -sw",false);
        Game("wps.exe",null,false);Game("Weixin.exe",null,false);Game("msedge.exe","--start-fullscreen",false);
        Game("",null,false);
    }
    static object Box(int l,int t,int r,int b){
        var rect=app.GetType("Desktop+Rect",true);var o=Activator.CreateInstance(rect);
        rect.GetField("Left",F).SetValue(o,l);rect.GetField("Top",F).SetValue(o,t);
        rect.GetField("Right",F).SetValue(o,r);rect.GetField("Bottom",F).SetValue(o,b);return o;
    }
    static void Gestures(){
        var type=tablet.GetType("TabletTouchTaps",true);
        var sensor=Box(0,0,100,100);var screen=Box(-100,40,1,141);
        Action<double,double,int,int,int> map=(x,y,m,px,py)=>{
            Pixel p=(Pixel)Call(type,"Map",x,y,sensor,screen,m);
            Check(p.X==px&&p.Y==py,"touch map mode "+m+" at "+x+","+y+" to "+p);
        };
        map(0,0,0,-100,40);map(1,1,0,0,140);map(-.1,1.1,0,-100,140);
        map(.2,.3,0,-80,70);map(.2,.3,2,-30,60);map(.2,.3,4,-20,110);map(.2,.3,6,-70,120);
        sensor=Box(0,0,200,100);map(.5,.25,1,-50,40);map(.5,.75,1,-50,140);
        sensor=Box(0,0,100,200);map(.25,.5,1,-100,90);map(.75,.5,1,0,90);
        var device=type.GetNestedType("Device",F);var d=Activator.CreateInstance(device,true);
        device.GetField("Start",F).SetValue(d,new Pixel(-10,30));device.GetField("Slop",F).SetValue(d,6);
        Check(!(bool)Call(type,"Moved",d,new Pixel(-16,36)),"slop boundary");
        Check((bool)Call(type,"Moved",d,new Pixel(-17,30)),"horizontal slop crossed");
        Check((bool)Call(type,"Moved",d,new Pixel(-10,37)),"vertical slop crossed");
    }
    [DllImport("advapi32.dll")]static extern int RegOverridePredefKey(IntPtr key,IntPtr other);
    static void Keyboard(){
        string branch=@"Software\ChinoTabletFixture-"+Guid.NewGuid().ToString("N");
        var hkcu=new IntPtr(unchecked((int)0x80000001));
        var perm=RegistryKeyPermissionCheck.ReadWriteSubTree;
        var mode=RegistryOptions.Volatile;
        using(var isolated=Registry.CurrentUser.CreateSubKey(branch,perm,mode)){
            using(var software=isolated.CreateSubKey("Software",perm,mode))
            using(var dock=software.CreateSubKey("LumaDock",perm,mode))
            using(var key=dock.CreateSubKey("Tablet",perm,mode)){
                key.SetValue("qa",branch);
                if(RegOverridePredefKey(hkcu,isolated.Handle.DangerousGetHandle())!=0)throw new Exception("isolation failed");
                try{
                    Check((string)Registry.GetValue(@"HKEY_CURRENT_USER\Software\LumaDock\Tablet","qa",null)==branch,"isolated HKCU");
                    int taps=0;
                    var t=tablet.GetType("TabletKeyboardButton",true);
                    Func<Window> create=()=>(Window)Activator.CreateInstance(t,F&~BindingFlags.Static,null,new object[]{new Action(()=>taps++)},null);
                    var w=create();
                    Check(new WindowInteropHelper(w).Handle==IntPtr.Zero&&!w.IsVisible&&!w.ShowActivated&&!w.ShowInTaskbar,"no host window or focus");
                    var r=(Rect)Call(w,"Limits");
                    var middle=new Point(r.Left+r.Width/2,r.Top+r.Height/2);
                    Action<double,double,string> drag=(x,y,edge)=>{
                        w.Left=middle.X;w.Top=middle.Y;
                        Call(w,"Begin",middle);Call(w,"Move",new Point(x,y));Call(w,"Finish",true);Call(w,"StopSnap");
                        var actual=t.GetField("edge",F).GetValue(w).ToString();
                        var anchor=(Point)Call(w,"Anchor");
                        Check(actual==edge&&r.Contains(anchor)&&(edge=="Top"?anchor.Y==r.Top:edge=="Left"?anchor.X==r.Left:anchor.X==r.Right),
                            "drag to "+edge+" anchor "+actual);
                    };
                    drag(r.Left-10,middle.Y,"Left");drag(r.Right+10,middle.Y,"Right");drag(middle.X,r.Top-50,"Top");
                    drag(middle.X-35,r.Bottom+90,"Left");drag(middle.X+35,r.Bottom+90,"Right");
                    Check(taps==0,"no keyboard tap on drag");
                    Call(w,"Begin",middle);Call(w,"Move",new Point(middle.X+5,middle.Y));Call(w,"Finish",true);Call(w,"StopSnap");
                    Check(taps==1,"tap below threshold");
                    Call(w,"Begin",middle);Call(w,"Move",new Point(middle.X+6,middle.Y));Call(w,"Finish",true);Call(w,"StopSnap");
                    Check(taps==1,"drag at threshold");
                    Call(w,"Begin",middle);Call(w,"Finish",false);Call(w,"StopSnap");
                    Check(taps==1,"cancel does not toggle");
                    foreach(int x in new[]{2500,5000,7500}){
                        key.SetValue("KeyboardAnchor",30003+x);
                        var old=create();
                        Check(t.GetField("edge",F).GetValue(old).ToString()==(x<5000?"Left":"Right")&&(int)key.GetValue("KeyboardAnchor")<30003,
                            "legacy bottom migration "+x);
                        old.Close();
                    }
                    Check(new WindowInteropHelper(w).Handle==IntPtr.Zero,"hidden fixture never shown");
                    w.Close();
                }finally{if(RegOverridePredefKey(hkcu,IntPtr.Zero)!=0)throw new Exception("restore failed");}
            }
            isolated.DeleteSubKey(@"Software\LumaDock\Tablet");isolated.DeleteSubKey(@"Software\LumaDock");isolated.DeleteSubKey("Software");
        }
        Registry.CurrentUser.DeleteSubKey(branch);
    }
    [STAThread]static int Main(string[] args){
        try{
            app=Assembly.LoadFrom(args[0]);var component=app.GetType("TabletComponent",true);
            Check(component.GetField("loaded",F).GetValue(null)==null,"optional module initially unloaded");
            tablet=(Assembly)Call(component,"LoadPayload");
            Check(tablet.GetName().Name=="Chino.Tablet"&&ReferenceEquals(tablet,Call(component,"LoadPayload")),"cached embedded tablet assembly");
            Games();Gestures();Keyboard();
            Console.WriteLine("TOTAL "+pass+" PASS");return 0;
        }catch(Exception e){Console.WriteLine(e.GetBaseException().ToString());return 1;}
    }
}
