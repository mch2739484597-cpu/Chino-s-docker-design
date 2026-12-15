// Production WPF layout with injected, deterministic monitor snapshots. These
// cases exercise topology and layout, not the physical link or display drivers.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using D=System.Drawing;

internal static class DisplayMatrixTests {
    const BindingFlags Flags=BindingFlags.Instance|BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic;
    [DllImport("user32.dll")]static extern bool IsWindow(IntPtr h);
    static Type display,dockType,feature,layout;
    static int count;
    static object Get(object o,string name){return o.GetType().GetField(name,Flags).GetValue(o);}
    static void Set(object o,string name,object value){o.GetType().GetField(name,Flags).SetValue(o,value);}
    static object Call(object o,string name,params object[] args){return o.GetType().GetMethod(name,Flags).Invoke(o,args);}
    static object Rule(string method,params object[] args){return layout.GetMethod(method,Flags).Invoke(null,args);}
    static void Check(bool ok,string reason){if(!ok)throw new Exception(reason);count++;}
    static void Pump(int ms){
        var frame=new DispatcherFrame();
        var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(ms)};
        timer.Tick+=(s,e)=>{timer.Stop();frame.Continue=false;};
        timer.Start();Dispatcher.PushFrame(frame);
    }
    static object Monitor(string id,bool primary,int left,int top,int w,int h,int percent){
        var raw=new D.Rectangle(left,top,w,h);
        var view=new D.Rectangle(left,top,(int)Math.Round(w*100.0/percent),(int)Math.Round(h*100.0/percent));
        var working=D.Rectangle.FromLTRB(view.Left,view.Top+(primary?34:0),view.Right,view.Bottom-28);
        return Activator.CreateInstance(display,Flags,null,new object[]{id,view,working,raw,primary},null);
    }
    static bool Inside(Rect area,Rect box){
        area.Inflate(.01,.01);
        return box.Width>0&&box.Height>0&&area.Contains(box);
    }
    static void Matrix(){
        int n=0;
        var dialog=new Window();
        var content=new System.Windows.Controls.Grid();
        dialog.Content=content;
        var normal=new Size(422,426);
        foreach(var size in new[]{new D.Size(800,600),new D.Size(1024,768),new D.Size(1280,720),new D.Size(1366,768),
            new D.Size(1920,1080),new D.Size(2560,1440),new D.Size(2560,1600),new D.Size(3440,1440),new D.Size(3840,2160),
            new D.Size(5120,1440),new D.Size(7680,4320),new D.Size(768,1366),new D.Size(1080,1920),new D.Size(2160,3840)})
        foreach(int percent in new[]{100,125,150,175,200,225,250,300}){
            if(size.Width*100/percent<300||size.Height*100/percent<300)continue;
            foreach(var origin in new[]{new D.Point(0,0),new D.Point(-size.Width,-379),new D.Point(1920,-size.Height),new D.Point(688,1080)}){
                var m=Monitor("sample",false,origin.X,origin.Y,size.Width,size.Height,percent);
                var b=(D.Rectangle)Get(m,"Bounds");var p=(D.Rectangle)Get(m,"Physical");
                var area=new Rect(b.Left,b.Top,b.Width,b.Height);
                Check((bool)Call(m,"AtBottom",new D.Point(p.Left,p.Bottom-1))&&(bool)Call(m,"AtBottom",new D.Point(p.Right-1,p.Bottom-1)),"Bottom corners missed");
                Check(!(bool)Call(m,"AtBottom",new D.Point(p.Right,p.Bottom-1))&&!(bool)Call(m,"AtBottom",new D.Point(p.Left,p.Bottom))&&
                    !(bool)Call(m,"AtBottom",new D.Point(p.Left,p.Top)),"Adjacent screen triggered a shelf");
                var client=D.Rectangle.Inflate(p,-17,-11);
                var map=display.GetMethod("Map",Flags);
                var mapped=(D.Rectangle)map.Invoke(null,new object[]{client,p,b});
                Check(b.Contains(mapped)&&Math.Abs(mapped.Left-b.Left-17.0*100/percent)<=1,"Wrong logical frame inset");
                Check(mapped.Width==b.Width-2*(mapped.Left-b.Left),"Scaled client clipped");
                Check(Inside(area,(Rect)Rule("Launcher",area,area.Bottom-4)),"Launcher outside its screen");
                foreach(double x in new[]{area.Left,area.Left+area.Width*.5,area.Right}){
                    var card=(Rect)Rule("Preview",area,new Point(x,area.Bottom-65),new Size(570,166));
                    Check(Inside(area,card),"Preview clipped");
                }
                double scale=(double)Rule("IslandScale",area.Width,area.Height);
                Check(scale>0&&scale<=1&&440*scale<=area.Width+.01&&394*scale<=area.Height-.01,"Island does not fit");
                Rule("FitDialogIn",dialog,content,normal,false,area,new Point(4920,-1550));
                Check(Inside(area,new Rect(dialog.Left,dialog.Top,dialog.Width,dialog.Height)),"Detached page left on removed screen");
                var t=content.LayoutTransform.Value;
                Check(t.M11<=1&&t.M11>0&&t.M11==t.M22&&t.M11*404<=dialog.Width-17.99&&
                    t.M22*384<=dialog.Height-41.99,"Detached page cropped");
                Rule("FitDialogIn",dialog,content,new Size(460,548),true,area,new Point(area.Left,area.Bottom));
                Check(Inside(area,new Rect(dialog.Left,dialog.Top,dialog.Width,dialog.Height))&&
                    (area.Width<468||content.LayoutTransform.Value.IsIdentity),"Settings positioned or scaled incorrectly");
                n++;
            }
        }
        dialog.Close();
        Console.WriteLine("PASS {0} display/scale/origin cases, {1} assertions",n,count);
    }
    static void Apply(Window dock,params object[] monitors){
        var array=Array.CreateInstance(display,monitors.Length);
        for(int i=0;i<monitors.Length;i++)array.SetValue(monitors[i],i);
        Call(dock,"ApplyDisplays",(object)array);
    }
    static IList Items(int n){
        var item=dockType.GetNestedType("Entry",Flags);
        var result=(IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(item));
        for(int i=0;i<n;i++)result.Add(Activator.CreateInstance(item,Flags,null,
            new object[]{i==n-1?"Dock 菜单":"Item "+i,"\uE713","#222222","#2c2c2c",(Action)(()=>{})},null));
        return result;
    }
    static void Shelves(){
        var dock=(Window)Activator.CreateInstance(dockType,Flags,null,new object[]{true},null);
        new WindowInteropHelper(dock).EnsureHandle();
        var shelves=(IDictionary)Get(dock,"secondaryShelves");
        var a=Monitor("main",true,0,0,1920,1080,100);
        var b=Monitor("left",false,-2560,-367,2560,1600,150);
        var c=Monitor("right",false,1920,-450,1080,1920,225);
        var d=Monitor("above",false,0,-2160,3840,2160,200);
        var entries=Items(17);
        try{
            Apply(dock,a);
            Check(shelves.Count==0,"single display regression");
            Apply(dock,b,a);
            var old=shelves["left"];
            Check(shelves.Count==1&&old!=null,"second absent");
            Apply(dock,c,a,b);Check(shelves.Count==2&&old==shelves["left"],"third display broke existing shelf");
            Apply(dock,d,c,b,a);Check(shelves.Count==3&&old==shelves["left"],"fourth display or duplicates");
            foreach(Window shelf in shelves.Values){
                Call(shelf,"UpdateSecondary",entries);
                var area=(Rect)Call(shelf,"SecondaryArea");
                Check(shelf.Width>0&&shelf.Width<=area.Width&&Math.Abs(shelf.Left+shelf.Width/2-area.Left-area.Width/2)<1.1,"misaligned shelf "+area);
                Check(shelf.Top>=area.Top&&shelf.Top+shelf.Height<=area.Bottom,"shelf below monitor");
                var overflow=(IList)Get(shelf,"overflowEntries");
                var tiles=(IList)Get(shelf,"tiles");
                Check(tiles.Count+overflow.Count==entries.Count&&tiles.Count>=2,"inaccessible tile");
                Check((double)Get(shelf,"unit")>=30,"unusable click target");
                if(area.Width<560){
                    Check(overflow.Count>0,"no narrow overflow");
                    Check(shelf.ContextMenu.Items.OfType<System.Windows.Controls.MenuItem>().Any(mi=>Convert.ToString(mi.Header)=="更多 Dock 项目"),"no menu to reach overflow");
                }
            }
            var handles=shelves.Values.Cast<Window>().Select(w=>new WindowInteropHelper(w).Handle).ToArray();
            Check(handles.Distinct().Count()==3,"secondary hosts not independent");
            foreach(Window active in shelves.Values){
                var physical=(D.Rectangle)Get(Get(active,"display"),"Physical");
                var edge=new D.Point(physical.Left+physical.Width/2,physical.Bottom-1);
                foreach(Window s in shelves.Values)Call(s,"TrackSecondary",edge,IntPtr.Zero);
                Check(shelves.Values.Cast<Window>().All(s=>(bool)Get(s,"dockHidden")!=(s==active)),"only target display should appear");
                Call(active,"SlideSecondary",true);Set(active,"keepDockUntil",DateTime.MinValue);
            }
            Pump(360);
            foreach(Window shelf in shelves.Values){
                Set(shelf,"features",Enum.Parse(feature,"Dock, SecondaryAlways"));
                Call(shelf,"TrackSecondary",new D.Point(300,500),IntPtr.Zero);
            }
            Pump(300);
            Check(shelves.Values.Cast<Window>().All(s=>s.IsVisible&&!(bool)Get(s,"dockHidden")),"always-visible on all displays");
            Apply(dock,a,c,Monitor("left",false,-1080,48,1080,1920,150));
            Check(shelves.Count==2&&old==shelves["left"]&&!shelves.Contains("above"),"hot remove or rotate");
            Call(old,"UpdateSecondary",entries);
            var rotated=(Rect)Call(old,"SecondaryArea");
            Check(rotated.Height>rotated.Width&&((Window)old).Width<=rotated.Width,"rotation not applied");
            var swap=Monitor("left",true,0,0,1080,1920,150);
            var moved=Monitor("main",false,1080,0,1920,1080,100);
            Apply(dock,swap,moved,c,d);Check(shelves.Count==3&&!shelves.Contains("left")&&shelves.Contains("main"),"primary swap");
            Apply(dock,a);Pump(50);
            Check(shelves.Count==0&&handles.All(h=>!IsWindow(h)),"leak after disconnect");
            Set(dock,"features",Enum.Parse(feature,"Dock, PrimaryOnly"));
            Apply(dock,d,c,a,b);Check(shelves.Count==0,"primary-only not honored");
            Console.WriteLine("PASS injected 1/2/3/4-screen WPF controls, independent edges, pinned, portrait overflow, rotation, disconnect and primary swap");
        }finally{Call(dock,"CloseSecondaryShelves");dock.Close();}
    }
    static void Status(Assembly a){
        var type=a.GetType("ShellBars",true);
        Action none=()=>{};
        var win=(Window)Activator.CreateInstance(type,Flags,null,new object[]{none,none,none,none},null);
        try{
            var left=(FrameworkElement)Get(win,"desktopLeft");
            var right=(FrameworkElement)Get(win,"row");
            foreach(double width in new double[]{1920,1366,1152,900,720,540,460,390,320,768,2560}){
                Call(win,"FitTopBar",width);
                left.Measure(new Size(Double.PositiveInfinity,Double.PositiveInfinity));
                right.Measure(new Size(Double.PositiveInfinity,Double.PositiveInfinity));
                double available=(width-206)/2-8;
                Check(left.DesiredSize.Width<=available+1&&right.DesiredSize.Width<=available+1,"Top controls overlap at "+width+" left="+left.DesiredSize.Width+" right="+right.DesiredSize.Width);
            }
            Console.WriteLine("PASS actual left/right status controls at eleven widths");
            var host=new Window{ShowActivated=false,ShowInTaskbar=false};
            try{
                var slot=new System.Windows.Controls.Grid();
                host.Content=slot;
                Call(win,"SetBarEdge",true);
                Call(win,"SetDockHost",slot,host);
                var tools=(FrameworkElement)Get(win,"bottomTools");
                var more=(FrameworkElement)Get(win,"moreButton");
                foreach(double budget in new double[]{560,410,320,256,180,150,136,135,110,72,360,560}){
                    double width=(double)Call(win,"MeasureDockStatus",budget);
                    Check(tools.DesiredSize.Width<=width+.5&&width<=budget+.5,"Merged status clips at "+budget+" requested="+tools.DesiredSize.Width+" reserved="+width);
                    if(budget<260)Check(more.Visibility==Visibility.Visible,"Missing compact actions");
                }
                Call(win,"SetDockHost",null,null);
                Call(win,"SetBarEdge",false);
                Console.WriteLine("PASS merged status at twelve budgets and restoration to top");
            }finally{host.Close();}
        }finally{win.Close();}
    }
    [STAThread]static int Main(string[] args){
        try{
            var assembly=Assembly.LoadFrom(args[0]);
            var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
            System.Threading.SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(app.Dispatcher));
            display=assembly.GetType("DisplaySpace",true);dockType=assembly.GetType("Dock",true);
            feature=assembly.GetType("DockFeature",true);layout=assembly.GetType("ShelfLayout",true);
            Matrix();Shelves();Status(assembly);Pump(200);
            Console.WriteLine("PASS total "+count+" assertions");return 0;
        }catch(Exception error){
            var e=error.GetBaseException();Console.Error.WriteLine(e.GetType().Name+" "+e.Message);return 1;
        }
    }
}
