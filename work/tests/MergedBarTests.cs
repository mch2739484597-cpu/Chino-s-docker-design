using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

internal static class MergedBarTests {
    const BindingFlags Members=BindingFlags.NonPublic|BindingFlags.Public|BindingFlags.Instance;
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern IntPtr FindWindow(string name,string title);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern IntPtr GetProp(IntPtr window,string property);
    [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
    [DllImport("user32.dll")] static extern bool GetCursorPos(out System.Drawing.Point point);
    [DllImport("user32.dll")] static extern bool SetCursorPos(int x,int y);
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(System.Drawing.Point point);
    [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr window,uint flags);
    static readonly string[] Devices={"Wi-Fi","蓝牙设备","声音输出"};
    static readonly string[] Labels=new[]{"HardwareBrand","所有托盘图标","日历和通知","控制中心","电池和电源","电源菜单"}.Concat(Devices).ToArray();
    static object Field(object o,string name){return o.GetType().GetField(name,Members).GetValue(o);}
    static void Check(bool ok,string message){if(!ok)throw new InvalidOperationException(message);}
    static void Wait(int ms=100){
        var frame=new DispatcherFrame();
        var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(ms)};
        timer.Tick+=(s,e)=>{timer.Stop();frame.Continue=false;};
        timer.Start();Dispatcher.PushFrame(frame);
    }
    static IEnumerable<FrameworkElement> Elements(DependencyObject root){
        var f=root as FrameworkElement;if(f!=null)yield return f;
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)
            foreach(var child in Elements(VisualTreeHelper.GetChild(root,i)))yield return child;
    }
    static FrameworkElement Named(Window w,string name){
        var c=Elements(w).FirstOrDefault(e=>e.IsVisible&&(AutomationProperties.GetName(e)==name||AutomationProperties.GetAutomationId(e)==name));
        Check(c!=null,"Missing visible control "+name+" under "+w.Title);
        return c;
    }
    static Rect Bounds(FrameworkElement f){
        return new Rect(f.PointToScreen(new Point()),f.PointToScreen(new Point(f.ActualWidth,f.ActualHeight)));
    }
    static double Middle(Rect r){return r.Top+r.Height/2;}
    static void VerifyMerged(Window dock,Window status){
        var shellHandle=new WindowInteropHelper(status).Handle;
        Check(!status.IsVisible&&(shellHandle==IntPtr.Zero||!IsWindowVisible(shellHandle)),"Second status window is visible");
        var glass=(FrameworkElement)Field(dock,"shelf");
        var region=Bounds(glass);
        region.Inflate(1,1);
        var names=Labels.Select(id=>Named(dock,id)).ToList();
        var appTiles=((IEnumerable<FrameworkElement>)Field(dock,"tiles")).Where(e=>e.IsVisible).ToList();
        Check(appTiles.Count>=4,"Missing Dock application tiles");
        var iconLine=Middle(Bounds(appTiles[0]));
        double scale=PresentationSource.FromVisual(dock).CompositionTarget.TransformToDevice.M22;
        foreach(var element in names.Concat(appTiles)){
            var rect=Bounds(element);
            Check(Window.GetWindow(element)==dock && rect.Width>0 && rect.Height>0 && region.Contains(rect),
                "Control outside glass: "+element.GetType().Name+" "+AutomationProperties.GetName(element)+" "+rect+" glass "+region);
            Check(Math.Abs(Middle(rect)-iconLine)<=2.1*scale,
                "Vertical misalignment of "+AutomationProperties.GetName(element)+": "+Middle(rect)+" vs icons "+iconLine);
        }
        var controls=names.Select(Bounds).ToArray();
        foreach(var icon in appTiles.Select(Bounds))
            Check(controls.All(c=>!Rect.Intersect(c,icon).HasArea()),"Status control overlaps app icon");
        Check(!Elements(dock).OfType<TextBlock>().Any(t=>t.IsVisible&&(t.Text=="应用"||t.Text=="文件")),
            "Top-only application/file labels are present inside the bottom Dock");
        AssertDeviceHitTargets(dock);
        var wifi=(TextBlock)Field(status,"bottomWifi");
        Check(wifi.IsVisible&&wifi.Inlines.OfType<System.Windows.Documents.InlineUIContainer>().Any(i=>i.Child is System.Windows.Shapes.Path),
            "The dedicated bottom Wi-Fi wave icon is missing");
        var clock=(TextBlock)Field(status,"time");
        var runs=clock.Inlines.OfType<System.Windows.Documents.Run>().ToArray();
        Check(runs.Length==2&&runs[0].FontSize>=15&&runs[1].FontSize>=11&&runs[1].FontSize<=12.5&&
            runs[0].Text.Length==5&&runs[1].Text.Length==10&&runs[1].Text[4]=='/'&&runs[1].Text[7]=='/',
            "Clock must keep a full date below a prominent time");
        Check(clock.Text.Replace("\r","")==runs[0].Text+"\n"+runs[1].Text,"Plain clock text does not match the displayed date");
        Check(clock.ActualWidth<=Named(dock,"日历和通知").ActualWidth-12&&clock.ActualHeight<=40,
            "Insufficient date inset or line spacing");
        Check(((TextBlock)Field(status,"audio")).FontSize>=20,"Merged status glyphs rendered at the old small sizes");
        var pack=(FrameworkElement)Field(status,"bottomTools");
        var packBounds=Bounds(pack);
        Check(packBounds.Height>=43.5*scale,"Full-width status row shrank inside its viewbox");
        double separatorGap=(packBounds.Left-appTiles.Max(t=>Bounds(t).Right))/scale;
        Check(separatorGap>=0&&separatorGap<=24,"Unexpected app-to-status gap: "+separatorGap+" DIP");
        Check((region.Right-packBounds.Right)/scale<=20,"Excess empty glass beyond the status controls");
        double budget=(double)Field(status,"dockStatusBudget");
        var measure=status.GetType().GetMethod("MeasureDockStatus",Members);
        try{
            foreach(double width in new[]{160d,200d,280d,365d,450d,560d}){
                double used=(double)measure.Invoke(status,new object[]{width});
                Check(used<=width&&pack.DesiredSize.Width<=width+.01,"Status row needs shrinking at "+width+" DIP (desired "+pack.DesiredSize.Width+")");
                foreach(string id in Devices)Named(dock,id);
            }
        }finally{measure.Invoke(status,new object[]{budget});dock.UpdateLayout();}
        Console.WriteLine("PASS full-size clock and device controls, "+separatorGap+" DIP app/status gap, six compact widths");
        Console.WriteLine("PASS single visible glass and host HWND, "+appTiles.Count+" app icons, all status controls within 2.1 DIP of icon center");
    }
    static bool HasArea(this Rect rect){return !rect.IsEmpty&&rect.Width>.5&&rect.Height>.5;}
    static void Coexistence(Window dock,Window settings){
        var native=(CheckBox)Named(settings,"保留 Windows 原生任务栏");
        var status=(CheckBox)Named(settings,"状态栏");
        var shell=FindWindow("Shell_TrayWnd",null);
        var mask=GetProp(shell,"LumaDock.ShellRegion");
        Action<CheckBox,bool> toggle=(check,on)=>{
            check.IsChecked=on;check.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent,check));Wait();
        };
        toggle(native,true);toggle(status,false);
        Check(dock.IsVisible&&Field(dock,"status")==null&&!(bool)Field(dock,"replacesTaskbar"),
            "Native taskbar setting should allow a Dock with no custom status bar");
        var shelf=Bounds((FrameworkElement)Field(dock,"shelf"));
        int bottom=(int)Field(dock,"dockBottomPixels");
        double scale=PresentationSource.FromVisual(dock).CompositionTarget.TransformToDevice.M22;
        Check(Math.Abs(bottom-shelf.Bottom-6*scale)<=2,"Shelf did not sit just above its bottom boundary");
        var trigger=dock.GetType().GetMethod("AtDockEdge",Members);
        var screen=new System.Drawing.Rectangle(0,0,(int)Math.Round(SystemParameters.PrimaryScreenWidth*scale),
            (int)Math.Round(SystemParameters.PrimaryScreenHeight*scale));
        Check((bool)trigger.Invoke(dock,new object[]{new System.Drawing.Point(screen.Width/2,bottom-1),screen}),
            "Taskbar top no longer reveals the Dock");
        Check(GetProp(shell,"LumaDock.ShellRegion")==mask,"Preview changed the live Explorer taskbar mask");
        toggle(status,true);toggle(native,false);
        Console.WriteLine("PASS independent Dock, status, and native taskbar settings; live shelf positioned at the taskbar boundary");
    }
    static void AssertDeviceHitTargets(Window w){
        var bounds=new List<Rect>();
        foreach(string label in Devices){
            var element=Named(w,label);
            var b=Bounds(element);
            Check(b.Width>0&&b.Height>0&&element.IsEnabled,"Unusable device button: "+label);
            var center=w.PointFromScreen(new Point(b.Left+b.Width/2,Middle(b)));
            var hit=w.InputHitTest(center) as DependencyObject;
            while(hit!=null&&hit!=element)hit=VisualTreeHelper.GetParent(hit);
            Check(hit==element,"Device button does not receive pointer hits: "+label);
            Check(bounds.All(other=>!Rect.Intersect(other,b).HasArea()),"Device buttons overlap: "+label);
            bounds.Add(b);
        }
    }
    static void Click(FrameworkElement f){
        if(f is Button)((Button)f).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        else f.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice,Environment.TickCount,MouseButton.Left){RoutedEvent=UIElement.MouseLeftButtonUpEvent});
    }
    static void Menus(Window dock,Window status){
        foreach(var pair in new[]{new[]{"日历和通知","日历"},new[]{"控制中心","控制中心"},new[]{"电池和电源","电源"},new[]{"电源菜单","电源菜单"}}.Concat(Devices.Select(d=>new[]{d,"控制中心"}))){
            Click(Named(dock,pair[0]));Wait();
            var popup=(Window)Field(status,"panel");
            Check(popup!=null&&popup.IsVisible&&popup.Owner==dock&&popup.Title==pair[1],"Missing merged menu: "+pair[1]);
            if(Devices.Contains(pair[0])){
                var detail=pair[0]=="蓝牙设备"?"蓝牙":pair[0];
                Check(Elements(popup).OfType<TextBlock>().Any(t=>t.IsVisible&&t.Text==detail&&t.FontSize>=18),"Missing device detail header: "+detail);
                if(detail=="声音输出"){
                    Check(Named(popup,"音量") is Slider,"Sound output has no volume slider");
                    Check(Elements(popup).OfType<Button>().Any(b=>b.IsVisible&&(AutomationProperties.GetName(b)=="静音"||AutomationProperties.GetName(b)=="取消静音")),
                        "Sound output has no mute button");
                }
                Click(Named(popup,"返回控制中心"));
                for(int i=0;i<3;i++)Wait();
                Check(Elements(popup).OfType<TextBlock>().Any(t=>t.IsVisible&&t.Text=="控制中心"&&t.FontSize>=18),"Failed to return from "+detail);
            }
            var panelBounds=Bounds(popup);
            var glassBounds=Bounds((FrameworkElement)Field(dock,"shelf"));
            Check(panelBounds.Bottom<=glassBounds.Top+2,"Popup covers shared glass: "+pair[1]+" panel="+panelBounds+" shelf="+glassBounds);
            popup.Close();Wait();
        }
        Console.WriteLine("PASS all three device icons, calendar, control center and both power panels accept routed clicks");
    }
    static double Zoom(FrameworkElement element){
        var presenter=Elements(element).OfType<ContentPresenter>().First();
        var scale=presenter.RenderTransform as ScaleTransform;
        return scale==null?1:scale.ScaleX;
    }
    static void RealHover(Window dock){
        var icon=Named(dock,"蓝牙设备");
        var b=Bounds(icon);
        var point=new System.Drawing.Point((int)(b.Left+b.Width/2),(int)Middle(b));
        Check(GetAncestor(WindowFromPoint(point),2)==new WindowInteropHelper(dock).Handle,"Preview covered at the real hover test point");
        System.Drawing.Point old;
        Check(GetCursorPos(out old),"Could not save original cursor");
        try{
            int away=(int)Bounds((FrameworkElement)Field(dock,"shelf")).Top-10;
            Check(SetCursorPos(point.X,away),"Could not move pointer out of the preview grid");
            Wait(500);
            Check(Math.Abs(Zoom(icon)-1)<.01,"Status face initially enlarged");
            Check(SetCursorPos(point.X,point.Y),"Could not move pointer into the preview");
            var deadline=Stopwatch.StartNew();
            while(Zoom(icon)<1.03&&deadline.ElapsedMilliseconds<1800)Wait(16);
            Check(icon.IsMouseOver&&Zoom(icon)>=1.03,"Real mouse entry failed to start the rendering loop");
            Wait(200);
            Check(SetCursorPos(point.X,away),"Could not move pointer away from the preview");
            deadline.Restart();
            while(Math.Abs(Zoom(icon)-1)>.005&&deadline.ElapsedMilliseconds<1800)Wait(16);
            Check(!icon.IsMouseOver&&Math.Abs(Zoom(icon)-1)<=.005,"Real mouse exit failed to restore the status icon");
            Console.WriteLine("PASS physical pointer started and stopped status hover animation without a click");
        }finally{SetCursorPos(old.X,old.Y);}
    }
    static void Hover(Window dock,Window status){
        var step=status.GetType().GetMethod("StepBottomMotion",Members);
        Check(step!=null,"Missing bottom status motion");
        var layout=(FrameworkElement)Field(status,"barLayout");
        Action<Point?> next=point=>step.Invoke(status,new object[]{point,1.0/60});
        for(int i=0;i<120;i++)next(null);
        foreach(var name in Labels){
            var cell=Named(dock,name);
            Check(cell is Button,"Status hit target is not a button: "+name);
            var rect=Bounds(cell);
            var center=cell.TranslatePoint(new Point(cell.ActualWidth/2,cell.ActualHeight/2),layout);
            double rest=Zoom(cell);
            var entering=new List<double>();
            for(int i=0;i<80;i++){next(center);entering.Add(Zoom(cell));}
            double peak=entering.Max();
            Check(Math.Abs(rest-1)<.005&&peak>1.025&&entering[0]<peak-.005&&
                entering.Select(v=>Math.Round(v,3)).Distinct().Count()>=4,"Missing gradual hover growth: "+name);
            Check(rect==Bounds(cell),"Hover moved the button hit target: "+name);
            if(name=="日历和通知"){
                var clock=(TextBlock)Field(status,"time");
                var face=Bounds(clock);
                var inset=(cell.ActualWidth-peak*clock.ActualWidth)/2;
                Check(inset>=4.5&&face.Left>=rect.Left&&face.Right<=rect.Right&&face.Top>=Bounds((FrameworkElement)Field(dock,"shelf")).Top,
                    "Date crossed calendar hit area or glass during hover");
                Console.WriteLine("PASS calendar peak scale {0:0.000}, minimum side inset {1:0.00} DIP",peak,inset);
            }
            if(name=="蓝牙设备"){
                double adjacent=Zoom(Named(dock,"Wi-Fi")),distant=Zoom(Named(dock,"HardwareBrand"));
                Check(adjacent>1.001&&adjacent<entering.Last()&&distant<adjacent,"Hover did not attenuate across adjacent status buttons");
            }
            var leaving=new List<double>();
            for(int i=0;i<120;i++){next(null);leaving.Add(Zoom(cell));}
            Check(leaving[0]>1.003&&leaving[0]<peak&&Math.Abs(leaving.Last()-1)<.005&&
                leaving.Select(v=>Math.Round(v,3)).Distinct().Count()>=4,"Missing gradual hover return: "+name);
        }
        Console.WriteLine("PASS all nine fixed-area status buttons magnify and settle over multiple simulated display frames");
    }
    static void Inspect(string script,string screenshot){
        string args="-NoProfile -ExecutionPolicy Bypass -File \""+script+"\" -InspectRunning -TargetProcessId "+Process.GetCurrentProcess().Id;
        if(!String.IsNullOrEmpty(screenshot))args+=" -ScreenshotPath \""+screenshot+"\"";
        var info=new ProcessStartInfo("powershell.exe",args){UseShellExecute=false,CreateNoWindow=true,
            RedirectStandardError=true,RedirectStandardOutput=true,
            StandardOutputEncoding=System.Text.Encoding.UTF8,StandardErrorEncoding=System.Text.Encoding.UTF8};
        using(var p=Process.Start(info)){
            var timeout=Stopwatch.StartNew();
            while(!p.HasExited){
                if(timeout.ElapsedMilliseconds>25000){p.Kill();throw new TimeoutException("Live automation read timed out");}
                Wait();
            }
            Console.WriteLine(p.StandardOutput.ReadToEnd());
            Check(p.ExitCode==0,"Live UIA failed: "+p.StandardError.ReadToEnd());
        }
    }
    static void CaptureStrip(Window dock,Window status,string file,string scene){
        if(String.IsNullOrEmpty(file))return;
        var strip=Bounds((FrameworkElement)Field(status,"bottomTools"));
        var glass=Bounds((FrameworkElement)Field(dock,"shelf"));
        int x=(int)strip.Left-8,y=(int)glass.Top-2;
        using(var frame=new System.Drawing.Bitmap((int)Math.Ceiling(glass.Right)-x+3,(int)Math.Ceiling(glass.Height)+5)){
            using(var g=System.Drawing.Graphics.FromImage(frame))
                g.CopyFromScreen(x,y,0,0,frame.Size);
            frame.Save(System.IO.Path.Combine(System.IO.Path.GetDirectoryName(file),
                System.IO.Path.GetFileNameWithoutExtension(file)+"-"+scene+".png"),System.Drawing.Imaging.ImageFormat.Png);
        }
    }
    // A controlled backdrop behind the actual WPF shelf keeps the same HWND and
    // focus while changing pixels. Exercise the production async sampler and bindings.
    static void TestContrast(Assembly asm,string screenshot){
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(app.Dispatcher));
        var dock=(Window)Activator.CreateInstance(asm.GetType("Dock"),new object[]{true});
        try{
            dock.Show();Wait();
            var features=Enum.Parse(asm.GetType("DockFeature"),"Dock, Bar, BottomBar");
            dock.GetType().GetMethod("ApplyFeatures",Members).Invoke(dock,new object[]{features,false});
            Wait(550);
            ((DispatcherTimer)Field(dock,"refresh")).Stop();
            dock.Top=Math.Max(0,dock.Top-155);
            var root=(Grid)dock.Content;
            var panel=new Grid{IsHitTestVisible=false};
            var paper=new TextBlock{Text="任务栏示例文字  12/31  文档与应用    95%  电源和网络    12/31  文档与应用",
                FontSize=15,FontWeight=FontWeights.Medium,HorizontalAlignment=HorizontalAlignment.Left,
                VerticalAlignment=VerticalAlignment.Top,Visibility=Visibility.Hidden};
            root.Children.Insert(0,panel);
            panel.Children.Add(paper);
            var status=(Window)Field(dock,"status");
            var clock=(Button)Named(dock,"日历和通知");
            var audio=(Button)Named(dock,"声音输出");
            var origin=clock.TranslatePoint(new Point(0,clock.ActualHeight/2-10),panel);
            paper.Margin=new Thickness(Math.Max(0,origin.X-45),origin.Y,0,0);
            var update=dock.GetType().GetMethod("UpdateBottomContrast",Members);
            var errors=new List<string>();
            var scenes=new[]{"paper","night","split","text","nightText","blue","amber","colorSplit","paperAgain"};
            foreach(var scene in scenes){
                bool dark=scene=="night"||scene=="nightText"||scene=="blue";
                bool split=scene=="split"||scene=="colorSplit";
                var light=scene=="amber"||scene=="colorSplit"?Color.FromRgb(255,192,99):Color.FromRgb(249,250,252);
                var deep=scene=="blue"||scene=="colorSplit"?Color.FromRgb(25,57,108):Color.FromRgb(20,24,35);
                if(split){
                    double boundary=(origin.X+clock.ActualWidth+6)/panel.ActualWidth;
                    var gradient=new LinearGradientBrush{StartPoint=new Point(0,0),EndPoint=new Point(1,0)};
                    gradient.GradientStops.Add(new GradientStop(deep,boundary));
                    gradient.GradientStops.Add(new GradientStop(light,boundary));
                    panel.Background=gradient;
                }else panel.Background=new SolidColorBrush(dark?deep:light);
                paper.Foreground=dark?Brushes.White:Brushes.Black;
                paper.Visibility=scene=="text"||scene=="nightText"?Visibility.Visible:Visibility.Hidden;
                dock.UpdateLayout();Wait(60);
                for(int i=0;i<5;i++){
                    update.Invoke(dock,new object[]{Field(dock,"lastApplication")});
                    Wait(105);
                }
                CaptureStrip(dock,status,screenshot,scene);
                Console.WriteLine("scene {0} clock {1} sound {2} width {3:0.0} height {4:0.0}",scene,clock.Foreground,audio.Foreground,
                    ((TextBlock)Field(status,"time")).ActualWidth,((TextBlock)Field(status,"time")).ActualHeight);
                foreach(var button in (IEnumerable<Button>)status.GetType().GetMethod("BottomInkButtons",Members).Invoke(status,null)){
                    bool onDark=dark||(split&&Bounds(button).Left<Bounds(clock).Right);
                    var color=((SolidColorBrush)button.Foreground).Color;
                    if(onDark?color.G<210:color.G>45)errors.Add(scene+" "+AutomationProperties.GetName(button)+" "+color);
                }
            }
            Check(errors.Count==0,"Incorrect merged contrast: "+String.Join(", ",errors));
            Console.WriteLine("PASS {0} live merged shelf backgrounds on the same window and all visible status buttons",scenes.Length);
        }finally{dock.Close();app.Shutdown();}
    }
    static void Test(Assembly asm,string script,string screenshot){
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(app.Dispatcher));
        var dock=(Window)Activator.CreateInstance(asm.GetType("Dock"),new object[]{true});
        try{
            dock.Show();Wait();
            dock.GetType().GetMethod("ShowSettings",Members).Invoke(dock,null);Wait();
            var settings=(Window)Field(dock,"settingsWindow");
            Coexistence(dock,settings);
            var edge=(ComboBox)Named(settings,"状态栏位置");
            Check(edge.SelectedIndex==0,"Private registry should begin at top");
            foreach(var index in new[]{1,0,1}){
                edge.SelectedIndex=index;
                for(int i=0;i<6;i++)Wait();
                dock.UpdateLayout();
                var status=(Window)Field(dock,"status");
                if(index==1)VerifyMerged(dock,status);
                else {
                    Check(status.IsVisible&&Bounds(status).Top<Bounds(dock).Top,"Standalone status did not return to top");
                    var topTime=(TextBlock)Field(status,"time");
                    Check(topTime.FontSize==13&&topTime.Text.Length==5&&Double.IsNaN(topTime.LineHeight)&&
                        Field(status,"mergedSurface")==null,"Merged date or backing leaked into the top bar");
                    var step=status.GetType().GetMethod("StepBottomMotion",Members);
                    Check(!(bool)step.Invoke(status,new object[]{new Point(40,15),1.0/60}),"Bottom motion remained active after returning to top");
                    foreach(string label in Labels.Where(l=>l!="控制中心"))Named(status,label);
                    var topWords=Elements(status).OfType<TextBlock>().Where(t=>t.IsVisible).ToList();
                    Check(topWords.Any(t=>t.Text=="文件"),"Missing restored top file menu");
                    var apps=topWords.Single(t=>t.Text=="应用");
                    Click((FrameworkElement)VisualTreeHelper.GetParent(apps));Wait();
                    var launcher=(Window)Field(dock,"launcher");Check(launcher!=null&&launcher.IsVisible,"Restored top application menu failed to open");
                    launcher.Close();Wait();
                    Check(!Elements(dock).Any(e=>AutomationProperties.GetAutomationId(e)=="HardwareBrand"),"Bottom brand remained in Dock after returning to top");
                }
            }
            settings.Close();Wait();
            Inspect(script,screenshot);
            Hover(dock,(Window)Field(dock,"status"));
            RealHover(dock);
            Menus(dock,(Window)Field(dock,"status"));
            Console.WriteLine("PASS settings selected bottom, top, bottom through its production change handler");
        }finally{dock.Close();app.Shutdown();}
    }
    [STAThread] static int Main(string[] args){
        try{
            SetThreadDpiAwarenessContext(new IntPtr(-4));
            var asm=Assembly.LoadFrom(args[0]);
            PanelSettingsTests.PrivateRegistry(args[1],()=>{
                if(args.Length>3&&args[3]=="--contrast")TestContrast(asm,args.Length>4?args[4]:null);
                else Test(asm,args[2],args.Length>3?args[3]:null);
            });
            return 0;
        }catch(Exception e){Console.Error.WriteLine(e);return 1;}
    }
}
