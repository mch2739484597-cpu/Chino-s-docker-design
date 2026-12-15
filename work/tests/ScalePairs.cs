// Supplemental geometry checks on the compiled program. Supply the system
// and target monitor scales independently, without changing Windows settings.
// No WPF windows or display drivers are involved in this part of the test.
using System;
using System.Reflection;
using System.Windows;
using D=System.Drawing;
class ScalePairs {
    const BindingFlags flags=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance|BindingFlags.Static;
    static Type layout,display;
    static object Layout(string n,params object[] args){return layout.GetMethod(n,flags).Invoke(null,args);}
    static void Require(bool ok,string name){if(!ok)throw new Exception(name);}
    static void Contained(Rect a,Rect b){
        a.Inflate(.001,.001);
        Require(a.Contains(b)&&b.Width>0&&b.Height>0,"invalid layout "+a+" <- "+b);
    }
    static int Main(string[] args){
        var asm=Assembly.LoadFrom(args[0]);layout=asm.GetType("ShelfLayout",true);display=asm.GetType("DisplaySpace",true);
        int n=0;
        var scales=new[]{100,125,150,175,200,225,250,300};
        var dims=new[]{new D.Size(1366,768),new D.Size(1920,1080),new D.Size(2560,1600),new D.Size(3440,1440),new D.Size(3840,2160),new D.Size(5120,1440),new D.Size(7680,4320),new D.Size(1080,1920),new D.Size(2160,3840)};
        var edge=display.GetMethod("AtBottom",flags);
        var map=display.GetMethod("Map",flags);
        foreach(var dpi in scales)foreach(var monitor in scales)foreach(var size in dims){
            // HWND coordinates use the system scale, WPF uses 96-DPI units.
            double ratio=dpi/(double)monitor, sys=dpi/100.0;
            foreach(var p in new[]{new D.Point(-size.Width,-367),new D.Point(0,-size.Height),new D.Point(3840,39),new D.Point(-97,2160)}){
                var raw=new D.Rectangle(p,size);
                int w=(int)Math.Round(size.Width*ratio),h=(int)Math.Round(size.Height*ratio);
                var v=new D.Rectangle(p.X,p.Y,w,h);
                var displayInfo=Activator.CreateInstance(display,flags,null,new object[]{"qa",v,v,raw,false},null);
                foreach(int x in new[]{raw.Left,raw.Left+raw.Width/2,raw.Right-1}){
                    foreach(int y in new[]{raw.Top,raw.Bottom-1,raw.Bottom,raw.Bottom+1}){
                        bool hit=(bool)edge.Invoke(displayInfo,new object[]{new D.Point(x,y)});
                        Require(hit==(y==raw.Bottom-1),"physical bottom miss, sys "+dpi+" mon "+monitor);
                    }
                }
                foreach(var client in new[]{raw,D.Rectangle.Inflate(raw,-9,-13),D.Rectangle.FromLTRB(raw.Left+8,raw.Top+27,raw.Right-11,raw.Bottom-7)}){
                    var m=(D.Rectangle)map.Invoke(null,new object[]{client,raw,v});
                    Require(v.Contains(m)&&m.Width>0&&m.Height>0,"out of bounds mapping");
                    Require(Math.Abs(m.Left-v.Left-(client.Left-raw.Left)*ratio)<=1&&Math.Abs(m.Top-v.Top-(client.Top-raw.Top)*ratio)<=1,"inset not scaled");
                    Require(Math.Abs(v.Right-m.Right-(raw.Right-client.Right)*ratio)<=1&&Math.Abs(v.Bottom-m.Bottom-(raw.Bottom-client.Bottom)*ratio)<=1,"edge not scaled");
                    var back=(D.Rectangle)map.Invoke(null,new object[]{m,v,raw});
                    Require(Math.Abs(back.Top-client.Top)<=2&&Math.Abs(back.Bottom-client.Bottom)<=2&&Math.Abs(back.Left-client.Left)<=2&&Math.Abs(back.Right-client.Right)<=2,"unstable round trip");
                }
                // Reserve space at the top and bottom in the logical work area.
                var area=new Rect(v.X/sys,v.Y/sys+34,v.Width/sys,v.Height/sys-74);
                var launch=(Rect)Layout("Launcher",area,area.Bottom-4);
                Contained(area,launch);
                foreach(double x in new[]{area.Left-20,area.Left+area.Width/2,area.Right+20})Contained(area,(Rect)Layout("Preview",area,new Point(x,area.Bottom-65),new Size(570,166)));
                var scale=(double)Layout("IslandScale",area.Width,area.Height);
                Require(scale<=1&&scale>0&&scale*440<=area.Width+.01&&scale*394<=area.Height+.01,"oversize island");
                ++n;
            }
        }
        Console.WriteLine("PASS "+(IntPtr.Size*8)+" bit, "+n+" mixed primary/target geometry cases");
        return n==2304?0:1;
    }
}
