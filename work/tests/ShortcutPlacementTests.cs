using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Reflection;
using System.Drawing;
using System.Diagnostics;
using System.Threading;
using System.Windows.Forms;

// Opt-in live desktop check. LayoutDesktop's callback always declines layout.
// No registry edits, icon moves, captured images or identifying paths are saved.
internal static class ShortcutPlacementTests {
    const BindingFlags F=BindingFlags.Instance|BindingFlags.Static|BindingFlags.NonPublic|BindingFlags.Public;
    const string Owner="Chino.ShortcutCorner.Owner";
    [DllImport("user32.dll")]static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern IntPtr GetProp(IntPtr window,string name);
    [DllImport("user32.dll")]static extern bool ClientToScreen(IntPtr h,ref Point p);
    [DllImport("user32.dll")]static extern bool GetWindowRect(IntPtr h,out Rectangle r);
    [DllImport("user32.dll")]static extern int GetWindowRgnBox(IntPtr h,out Rectangle r);
    [DllImport("user32.dll")]static extern bool IsWindow(IntPtr h);
    [DllImport("user32.dll")]static extern uint GetDpiForWindow(IntPtr h);
    [StructLayout(LayoutKind.Sequential)]struct Item{public IntPtr Name;public Point Position;}
    static readonly Dictionary<string,Point> items=new Dictionary<string,Point>(StringComparer.OrdinalIgnoreCase);
    static int Read(IntPtr buf,int count,uint flags,Point spacing){
        for(int i=0;i<count;i++){
            var item=(Item)Marshal.PtrToStructure(buf+i*Marshal.SizeOf(typeof(Item)),typeof(Item));
            var path=Marshal.PtrToStringUni(item.Name);
            if(path.EndsWith(".lnk",StringComparison.OrdinalIgnoreCase)||path.EndsWith(".url",StringComparison.OrdinalIgnoreCase))items[path]=item.Position;
        }
        return -1;
    }
    static void Check(bool ok,string message){if(!ok)throw new InvalidOperationException(message);}
    static object Field(object obj,string name){return obj.GetType().GetField(name,F).GetValue(obj);}
    static void Run(Assembly a){
        var tp=a.GetType("DesktopShortcutArrows",true);
        var h=(IntPtr)a.GetType("DesktopIcons").GetMethod("List",F).Invoke(null,null);
        Rectangle r;Point start=Point.Empty;
        Check(h!=IntPtr.Zero&&GetProp(h,Owner)==IntPtr.Zero&&GetWindowRgnBox(h,out r)==0&&ClientToScreen(h,ref start),"Desktop shape already in use or unavailable");
        var load=tp.GetMethod("LayoutDesktop",F);var cb=Delegate.CreateDelegate(load.GetParameters()[0].ParameterType,typeof(ShortcutPlacementTests).GetMethod("Read",F));
        load.Invoke(null,new object[]{cb});Check(items.Count>1,"At least two desktop shortcuts required");
        var dpi=GetDpiForWindow(h)/96.0;
        int inset=(int)Math.Round(3*dpi,MidpointRounding.AwayFromZero);
        var handles=new List<IntPtr>();
        var timer=Stopwatch.StartNew();
        using(var layer=(IDisposable)Activator.CreateInstance(tp,true)){
            var enable=tp.GetMethod("Enable",F);
            try{
                enable.Invoke(layer,new object[]{true});
                while(timer.ElapsedMilliseconds<11000&&!(bool)tp.GetField("HasHoles",F).GetValue(null))Thread.Sleep(60);
                var corners=(IDictionary)Field(layer,"corners");
                Console.WriteLine("Owner={0} expected={1} kind={2} region={3} published={4}",GetProp(h,Owner),Process.GetCurrentProcess().Id,GetWindowRgnBox(h,out r),Field(layer,"baseRegion"),tp.GetField("HasHoles",F).GetValue(null));
                Console.WriteLine("Desktop size={0} corners={1}/{2}, bounds origin={3} elapsed={4} ms",GetDpiForWindow(h),corners.Count,items.Count,start,timer.ElapsedMilliseconds);
                Check(GetProp(h,Owner).ToInt32()==Process.GetCurrentProcess().Id&&GetWindowRgnBox(h,out r)==3,"Missing desktop region");
                Check(corners.Count==items.Count,"Missing shortcuts");
                var offsets=new List<Point>();
                int matched=0;
                foreach(DictionaryEntry e in corners){
                    var p=items[(string)e.Key];var c=(NativeWindow)e.Value;
                    var b=(Rectangle)Field(c,"Bounds");
                    int size=(int)Field(c,"IconSize");
                    var delta=(Point?)Field(c,"ImageOffset");
                    var shift=new Point(b.Left-p.X,b.Top-p.Y-size+b.Height);
                    offsets.Add(shift);
                    if(delta.HasValue){matched++;Check(shift.X==delta.Value.X&&shift.Y==inset+delta.Value.Y,"Misalignment with measured bitmap");}
                    Check(b.Width==b.Height&&b.Width==(int)Math.Ceiling(size*.34),"Incorrect corner size");
                    foreach(var win in new[]{c,(NativeWindow)Field(c,"solid")}){
                        handles.Add(win.Handle);
                        Check(GetWindowRect(win.Handle,out r)&&r.X==start.X+b.Left&&r.Y==start.Y+b.Top&&r.Width-r.X==b.Width&&r.Height-r.Y==b.Height,"Layer not aligned with desktop bitmap");
                    }
                }
                Check(matched>0,"No measured reference icons");
                Console.WriteLine("Direct matches={0}, neighbour matches={1}, offsets={2}",matched,items.Count-matched,String.Join(" ",offsets.GroupBy(p=>p).Select(g=>g.Key+" x "+g.Count())));
                var saved=items.ToArray();items.Clear();load.Invoke(null,new object[]{cb});
                Check(items.Count==saved.Length&&saved.All(e=>items.ContainsKey(e.Key)&&items[e.Key]==e.Value),"Desktop item positions changed");
            }finally{
                enable.Invoke(layer,new object[]{false});
                for(int i=0;i<30&&GetProp(h,Owner)!=IntPtr.Zero;i++)Thread.Sleep(80);
            }
        }
        Check(GetProp(h,Owner)==IntPtr.Zero&&GetWindowRgnBox(h,out r)==0&&handles.All(w=>!IsWindow(w)),"Temporary desktop layers not removed");
        Console.WriteLine("PASS measured shortcut placement, both pixel layers, original positions and cleanup");
    }
    [STAThread]static int Main(string[] args){
        try{
            SetThreadDpiAwarenessContext(new IntPtr(-4));Run(Assembly.LoadFrom(args[0]));return 0;
        }catch(Exception e){Console.WriteLine(e.GetBaseException());return 1;}
    }
}
