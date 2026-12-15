using System;
using System.Reflection;
using System.Runtime.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Collections.Generic;
using R=System.Drawing.Rectangle;
using P=System.Drawing.Point;
using C=System.Drawing.Color;

class StatusProbe {
    const BindingFlags F=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Static|BindingFlags.Instance;
    static Assembly dll;
    static int n,fail;
    static Type T(string t){return dll.GetType(t,true);}
    static object Call(object target,string name,params object[] args){
        var type=target as Type??target.GetType();
        return type.GetMethod(name,F).Invoke(target is Type?null:target,args);
    }
    static void Check(bool ok,string msg){n++;if(!ok)throw new Exception(msg);}
    static void Group(string name,Action test){
        int k=n;
        try{test();Console.WriteLine("PASS "+name+" "+(n-k));}
        catch(Exception e){Console.WriteLine("FAIL "+name+" "+e.GetBaseException());fail++;}
    }
    static double L(C c){return (double)Call(T("BottomStatusContrast"),"Luminance",c);}
    static bool Dark(double l,bool? previous){return (bool)Call(T("BottomStatusContrast"),"DarkInk",l,previous);}
    static void Contrast(){
        Check(Math.Abs(L(C.Black))<1e-10,"black");
        Check(Math.Abs(L(C.White)-1)<1e-10,"white");
        Check(Math.Abs(L(C.Lime)-.7152)<1e-10,"green coefficient");
        Check(Math.Abs(L(C.Red)-.2126)<1e-10,"red coefficient");
        Check(Math.Abs(L(C.Blue)-.0722)<1e-10,"blue coefficient");
        Check(Dark(.18,true)&&!Dark(.18,false),"hysteresis");
        Check(Dark(.19,false)&&!Dark(.17,true),"cross threshold");
        double lowest=21;
        for(int i=0;i<256;i++){
            double l=L(C.FromArgb(i,i,i));
            foreach(var old in new bool?[]{true,false,null}){
                double contrast=Dark(l,old)?(l+.05)/.05:1.05/(l+.05);
                lowest=Math.Min(lowest,contrast);
            }
        }
        Check(lowest>=4.5,"grayscale contrast <4.5");
        Console.WriteLine("  Minimum foreground ratio on 256 synthetic grays x 3 states: "+lowest.ToString("F3"));
    }
    static void Avoid(){
        var work=new R(0,0,1920,1080);var shelf=new R(300,990,1320,80);
        Func<R,bool> occupied=rect=>(bool)Call(T("DockShelfOverlap"),"OverlapsShelf",rect,work,shelf);
        Check(!occupied(new R(100,20,500,970)),"flush");
        Check(occupied(new R(100,20,500,971)),"one pixel of overlap");
        Check(occupied(new R(0,0,960,1080)),"left split");
        Check(occupied(new R(960,0,960,1080)),"right split");
        Check(!occupied(new R(0,850,300,230)),"unobstructed side");
        Check(!occupied(work),"maximized handled separately");
        Check(!occupied(new R(350,1020,0,40)),"empty");
        Check(!occupied(new R(-1000,850,980,200)),"other monitor");
        var screen=new R(-1920,-200,1920,1080);
        Func<int,int,bool> edge=(x,y)=>(bool)Call(T("DockShelfOverlap"),"AtBottomEdge",new P(x,y),screen);
        Check(edge(-1920,879)&&edge(-1,879),"edge corners");
        Check(edge(-1200,878),"edge inner pixel");
        Check(!edge(-1200,877),"too high");
        Check(!edge(0,879)&&!edge(-1,880),"other monitor edge");
    }
    static void Motion(){
        var d=T("Dock");
        foreach(int hz in new[]{60,120,144}){
            foreach(var direction in new[]{1,-1}){
                double current=1000,target=current+direction*72,velocity=0;
                bool monotone=true;
                for(int i=0;i<hz;i++){
                    object[] args={current,target,velocity,1.0/hz};
                    double next=(double)Call(d,"FollowTaskbar",args);velocity=(double)args[2];
                    monotone&=(target-next)*direction>=0&&(next-current)*direction>=0;
                    current=next;
                }
                Check(monotone&&current==target&&velocity==0,"taskbar drift "+hz);
            }
        }
        Func<double,double> hover=x=>(double)Call(d,"HoverMagnification",x);
        Check(hover(0)>hover(1)&&hover(1)>hover(2)&&hover(-1)==hover(1),"hover attenuation");
        var paused=new object[]{1030d,1080d,60d,.35d};
        Check((double)Call(d,"FollowTaskbar",paused)==1080&&(double)paused[2]==0,"after stall");
    }
    static void Layout(){
        // Skip the ShellBars constructor entirely: it owns desktop hooks, timers and settings.
        var type=T("ShellBars");
        var bar=FormatterServices.GetUninitializedObject(type);
        Action<string,object> set=(name,value)=>type.GetField(name,F).SetValue(bar,value);
        set("<AtBottom>k__BackingField",true);set("dockHost",new Grid());
        set("bottomMotion",Activator.CreateInstance(type.GetField("bottomMotion",F).FieldType));
        var style=(ControlTemplate)Call(type,"StatusCellTemplate");
        Func<double,Button> cell=w=>new Button{Width=w,Height=44,Template=style,Content=new TextBlock{Text="A"}};
        var panels=new Dictionary<string,StackPanel>();
        foreach(string key in new[]{"desktopLeft","appIcons","bottomTools","row"}){
            panels[key]=new StackPanel{Orientation=Orientation.Horizontal};set(key,panels[key]);
        }
        var tools=panels["bottomTools"];var row=panels["row"];var icons=panels["appIcons"];
        tools.Children.Add(panels["desktopLeft"]);tools.Children.Add(row);
        var brand=cell(84);panels["desktopLeft"].Children.Add(brand);
        var tray=cell(34);var more=cell(34);var menu=cell(34);
        var divider=new Border{Width=1,Height=24,Margin=new Thickness(3,0,3,0)};
        set("trayButton",tray);set("moreButton",more);set("powerMenuButton",menu);set("bottomDivider",divider);
        var clock=new TextBlock();var quick=new TextBlock();var power=new TextBlock();
        set("time",clock);set("quickButton",quick);set("power",power);
        var labels=new Dictionary<TextBlock,Button>{{clock,cell(86)},{quick,cell(34)},{power,cell(66)}};
        set("bottomLabels",labels);labels[clock].Content=clock;clock.FontSize=13;
        icons.Children.Add(cell(34));icons.Children.Add(cell(34));
        var wifi=cell(34);var bt=cell(34);var sound=cell(34);
        var network=new TextBlock();var bluetooth=new TextBlock();var audio=new TextBlock();
        set("net",network);set("bluetooth",bluetooth);set("audio",audio);
        labels.Add(network,wifi);labels.Add(bluetooth,bt);labels.Add(audio,sound);
        foreach(var e in new FrameworkElement[]{labels[quick],labels[clock],divider,tray,icons,wifi,bt,sound,labels[power],menu,more})row.Children.Add(e);
        Action<double> apply=budget=>{
            double measured=(double)Call(bar,"MeasureDockStatus",budget);
            tools.Arrange(new Rect(0,0,budget,44));tools.UpdateLayout();
            Check(measured<=budget&&tools.DesiredSize.Width<=budget&&tools.DesiredSize.Height==44,"layout overflow "+budget);
            if(budget>=136)Check(wifi.ActualWidth==34&&bt.ActualWidth==34&&sound.ActualWidth==34,"device width");
            else Check(wifi.Visibility==Visibility.Collapsed&&bt.Visibility==Visibility.Collapsed&&
                sound.Visibility==Visibility.Collapsed&&more.ActualWidth==34,"compact control center");
        };
        apply(620);
        Check(more.Visibility==Visibility.Collapsed&&icons.Visibility==Visibility.Visible,"wide icons");
        Check(clock.Text.Split('\n').Length==2&&clock.ActualWidth<=86,"two-line clock");
        apply(425);
        Check(brand.Visibility==Visibility.Collapsed&&more.Visibility==Visibility.Visible&&menu.Visibility==Visibility.Visible,"compact");
        apply(265);
        Check(labels[clock].Visibility==Visibility.Visible&&labels[quick].Visibility==Visibility.Collapsed,"clock priority");
        apply(136);Check(tray.Visibility==Visibility.Collapsed&&more.Visibility==Visibility.Visible,"narrow");
        apply(135);apply(72);
        apply(620);Check(brand.Visibility==Visibility.Visible&&more.Visibility==Visibility.Collapsed,"restore");
        Call(bar,"ApplyBottomInk",wifi,true);Call(bar,"ApplyBottomInk",bt,false);
        Check(wifi.Foreground==Brushes.Black&&bt.Foreground==Brushes.White,"independent ink");
        Check(((DropShadowEffect)wifi.Effect).Color==Colors.White&&((DropShadowEffect)bt.Effect).Color==Colors.Black,"halos");
    }
    [STAThread] static int Main(string[] args){
        dll=Assembly.LoadFrom(args[0]);
        Group("contrast",Contrast);Group("overlap and edge",Avoid);Group("motion",Motion);Group("layout",Layout);
        Console.WriteLine(n+" checks, "+fail+" failed groups");return fail;
    }
}
