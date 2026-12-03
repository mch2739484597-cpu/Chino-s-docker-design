using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using Bitmap=System.Drawing.Bitmap;

internal static class PanelSettingsTests {
    const BindingFlags Members=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance|BindingFlags.Static;
    const string PanelKey=@"Software\LumaDock\PanelGlass";
    [DllImport("offreg.dll")] static extern int ORCreateHive(out IntPtr hive);
    [DllImport("offreg.dll")] static extern int ORCloseHive(IntPtr hive);
    [DllImport("offreg.dll")] static extern int ORSetKeySecurity(IntPtr hive,uint info,byte[] descriptor);
    [DllImport("offreg.dll",CharSet=CharSet.Unicode,ExactSpelling=true)] static extern int ORSaveHive(IntPtr hive,string file,int major,int minor);
    [DllImport("advapi32.dll",CharSet=CharSet.Unicode)] static extern int RegLoadAppKey(string file,out SafeRegistryHandle key,int access,int options,int reserved);
    [DllImport("advapi32.dll")] static extern int RegOverridePredefKey(IntPtr root,IntPtr key);
    static void Check(bool pass,string label){if(!pass)throw new Exception(label);}
    static void Success(int status){if(status!=0)throw new Win32Exception(status);}
    static void PrivateRegistry(string path,Action test){
        IntPtr raw;Success(ORCreateHive(out raw));
        try{
            string sid=WindowsIdentity.GetCurrent().User.Value;
            var acl=new RawSecurityDescriptor("O:"+sid+"G:"+sid+"D:(A;CI;KA;;;"+sid+")");
            var bytes=new byte[acl.BinaryLength];acl.GetBinaryForm(bytes,0);Success(ORSetKeySecurity(raw,7,bytes));
            Success(ORSaveHive(raw,path,6,1));
        }finally{ORCloseHive(raw);}
        SafeRegistryHandle hive;Success(RegLoadAppKey(path,out hive,0x2001f,1,0));
        var hkcu=new IntPtr(unchecked((int)0x80000001));
        using(hive){
            Success(RegOverridePredefKey(hkcu,hive.DangerousGetHandle()));
            try{test();}finally{Success(RegOverridePredefKey(hkcu,IntPtr.Zero));}
        }
    }
    static IEnumerable<DependencyObject> Children(DependencyObject root){
        yield return root;
        foreach(var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
            foreach(var element in Children(child))yield return element;
    }
    static T Named<T>(Window root,string name) where T:FrameworkElement{
        return Children(root).OfType<T>().Single(e=>AutomationProperties.GetName(e)==name);
    }
    static Window Settings(Assembly a){
        var startup=a.GetType("DockStartup").GetField("Current",Members).GetValue(null);
        var features=a.GetType("DockFeature");
        var settings=a.GetType("DockSettings");
        var save=Delegate.CreateDelegate(typeof(Action<>).MakeGenericType(features),settings.GetMethod("Save",Members));
        return (Window)Activator.CreateInstance(a.GetType("DockSettings"),Members,null,
            new object[]{settings.GetMethod("Read",Members).Invoke(null,null),save,startup,null},null);
    }
    static void Preferences(Assembly a){
        var win=Settings(a);
        var location=Named<ComboBox>(win,"通知显示位置");
        Check(location.SelectedIndex==0,"legacy notification default");
        location.SelectedIndex=1;win.Close();win=Settings(a);
        location=Named<ComboBox>(win,"通知显示位置");
        Check(location.SelectedIndex==1,"island preference persisted");location.SelectedIndex=0;
        var panels=Named<ComboBox>(win,"选择面板");
        var alpha=Named<Slider>(win,"透明度");var frost=Named<Slider>(win,"磨砂强度");
        var fields=new[]{"StartMenu","Applications","Tray","ControlCenter"};
        Check(panels.Items.Count==4,"panel selector");
        for(int i=0;i<fields.Length;i++){
            panels.SelectedIndex=i;
            Check(alpha.Value==50&&frost.Value==60,"default "+fields[i]);
            alpha.Value=i*30;frost.Value=100-i*20;
        }
        using(var key=Registry.CurrentUser.OpenSubKey(PanelKey)){
            foreach(var item in fields.Select((name,i)=>new{name,i}))
                Check(((byte[])key.GetValue(item.name)).SequenceEqual(new byte[]{(byte)(item.i*30),(byte)(100-item.i*20)}),"stored "+item.name);
        }
        var mode=Named<ComboBox>(win,"开机自启动");
        Check(mode.Items.Cast<string>().SequenceEqual(new[]{"关闭","普通启动","优先启动"}),"startup choices");
        mode.SelectedIndex=1;win.Close();
        win=Settings(a);panels=Named<ComboBox>(win,"选择面板");
        alpha=Named<Slider>(win,"透明度");frost=Named<Slider>(win,"磨砂强度");
        Check(Named<ComboBox>(win,"开机自启动").SelectedIndex==1,"normal persisted");
        for(int i=0;i<4;i++){panels.SelectedIndex=i;Check(alpha.Value==i*30&&frost.Value==100-i*20,"reopen "+fields[i]);}
        panels.SelectedIndex=2;
        var reset=Children(win).OfType<Button>().Single(b=>Equals(b.Content,"恢复此面板默认值"));
        reset.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,reset));
        Check(alpha.Value==50&&frost.Value==60,"reset selected tray");
        panels.SelectedIndex=0;Check(alpha.Value==0&&frost.Value==100,"reset kept start");
        panels.SelectedIndex=3;Check(alpha.Value==90&&frost.Value==40,"reset kept control center");
        using(var key=Registry.CurrentUser.OpenSubKey(PanelKey,true))key.SetValue("Applications",new byte[]{255,20});
        panels.SelectedIndex=1;Check(alpha.Value==50&&frost.Value==60,"invalid settings fallback");
        Check(Children(win).OfType<ScrollViewer>().Any(),"settings remain scrollable");win.Close();
    }
    static void Material(Assembly a){
        Type glass=a.GetType("PanelGlass"),appearance=a.GetType("PanelAppearance"),dock=a.GetType("LiquidGlass");
        var tint=Color.FromRgb(24,99,117);
        Func<int,bool,DrawingGroup> surface=(percent,dockMaterial)=>{
            object settings=percent==-1?null:Activator.CreateInstance(appearance,Members,null,new object[]{percent,60},null);
            var brush=(DrawingBrush)glass.GetMethod("Render",Members).Invoke(null,new object[]{new Border(),System.Drawing.Rectangle.Empty,96,80,tint,true,false,18.0,dockMaterial,settings});
            return (DrawingGroup)brush.Drawing;
        };
        Func<DrawingGroup,byte[]> pixels=drawing=>{
            var bitmap=(BitmapSource)drawing.Children.OfType<ImageDrawing>().Single().ImageSource;
            var data=new byte[bitmap.PixelWidth*bitmap.PixelHeight*4];bitmap.CopyPixels(data,bitmap.PixelWidth*4,0);return data;
        };
        int middle=(40*96+48)*4+3;
        var expected=(LinearGradientBrush)dock.GetMethod("BodyBrush",Members).Invoke(null,null);
        dock.GetMethod("TintBody",Members).Invoke(null,new object[]{expected,tint});
        var rim=(LinearGradientBrush)dock.GetMethod("RimBrush",Members).Invoke(null,null);
        foreach(bool themed in new[]{true,false}){
            Check(pixels(surface(50,themed)).SequenceEqual(pixels(surface(-1,themed))),"legacy material");
            int previous=256;
            foreach(int p in new[]{0,25,50,75,100}){
                var actual=pixels(surface(p,themed))[middle];
                Check(actual<=previous,"transparency direction");previous=actual;
                if(p==0)Check(actual==255,"solid endpoint");
            }
            var clear=surface(100,themed);
            Check(pixels(clear)[middle]==(byte)(255*(double)dock.GetField("BodyOpacity",Members).GetRawConstantValue()),"Dock lens alpha");
            var baseBrush=(LinearGradientBrush)clear.Children.OfType<GeometryDrawing>().First().Brush;
            var pen=clear.Children.OfType<GeometryDrawing>().Last().Pen;
            Check(baseBrush.Opacity==1&&baseBrush.GradientStops.Select(s=>s.Color).SequenceEqual(expected.GradientStops.Select(s=>s.Color)),"actual Dock gradient");
            Check(pen.Thickness==1.2&&((LinearGradientBrush)pen.Brush).GradientStops.Select(s=>s.Color).SequenceEqual(rim.GradientStops.Select(s=>s.Color)),"actual Dock rim");
        }
        using(var stripes=new Bitmap(192,64)){
            for(int x=0;x<192;x++)for(int y=0;y<64;y++)
                stripes.SetPixel(x,y,(x/16)%2==0?System.Drawing.Color.White:System.Drawing.Color.Black);
            double previous=256;
            foreach(int diffusion in new[]{1,6,21}){
                var data=(byte[])glass.GetMethod("BackdropPixels",Members).Invoke(null,new object[]{stripes,192,64,diffusion});
                var region=Enumerable.Range(32,128).Select(x=>(double)data[4*(32*192+x)]).ToArray();
                double spread=region.Max()-region.Min();Check(spread<previous,"increasing frost softens detail");previous=spread;
                if(diffusion==1)Check(spread==255,"zero frosting keeps the background sharp");
            }
        }
    }
    static void Notifications(Assembly a){
        var application=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        System.Threading.SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(application.Dispatcher));
        var island=(Window)Activator.CreateInstance(a.GetType("Island"),true);
        var anchor=new Window{Width=380,Height=30,ShowActivated=false,ShowInTaskbar=false};
        anchor.Show();island.Show();
        var type=a.GetType("MessageBanners");
        var message=type.GetNestedType("Message",Members);
        var service=Activator.CreateInstance(type,Members,null,new object[]{anchor,true,island},null);
        Action<string,string> deliver=(title,body)=>{
            var msg=Activator.CreateInstance(message,true);
            message.GetField("App",Members).SetValue(msg,"测试应用");
            message.GetField("Title",Members).SetValue(msg,title);
            message.GetField("Body",Members).SetValue(msg,body);
            type.GetMethod("Detail",Members).Invoke(service,new[]{msg});
        };
        var layout=(Grid)island.Content;
        var notice=(Button)layout.FindName("Notice");
        var compact=(Grid)layout.FindName("Compact");
        var preview=(TextBlock)layout.FindName("NoticePreview");
        try{
            deliver("第一条","测试正文一");deliver("第二条","测试正文二");
            Check(notice.IsVisible&&preview.Text=="测试正文一"&&!compact.IsVisible,"first island notice");
            notice.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,notice));
            Check(preview.Text=="测试正文二","click advances queue");
            type.GetMethod("SetIsland",Members).Invoke(service,new object[]{null});
            Check(compact.IsVisible&&((Window)type.GetField("visible",Members).GetValue(service)).IsVisible,"reroute to corner");
            type.GetMethod("SetIsland",Members).Invoke(service,new object[]{island});
            Check(notice.IsVisible&&preview.Text=="测试正文二"&&type.GetField("visible",Members).GetValue(service)==null,"reroute to island");
            type.GetMethod("SetDetails",Members).Invoke(service,new object[]{false});
            Check(!notice.IsVisible&&preview.Text=="","clear old preview");
            deliver("保密标题","保密正文");
            Check(preview.Text=="有新的提醒"&&((TextBlock)layout.FindName("NoticeHeading")).Text=="测试应用","private preview");
            var frame=new DispatcherFrame();var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(100)};
            var elapsed=System.Diagnostics.Stopwatch.StartNew();
            timer.Tick+=(s,e)=>{if(!notice.IsVisible||elapsed.ElapsedMilliseconds>7000){timer.Stop();frame.Continue=false;}};
            timer.Start();Dispatcher.PushFrame(frame);
            Check(elapsed.ElapsedMilliseconds>=3200,"notice minimum reading time");
            Check(!notice.IsVisible&&compact.IsVisible&&preview.Text=="","expiry restores compact island (notice="+notice.IsVisible+", compact="+compact.IsVisible+", current test item="+(preview.Text=="有新的提醒")+", ticket="+type.GetField("presentation",Members).GetValue(service)+")");
        }finally{((IDisposable)service).Dispose();island.Close();anchor.Close();application.Shutdown();}
    }
    static void LogonWait(Assembly a,string mode){
        var app=new Application{ShutdownMode=ShutdownMode.OnMainWindowClose};
        var window=new Window{Width=1,Height=1,Left=-2000,Top=-2000,Opacity=0,ShowInTaskbar=false,ShowActivated=false};
        app.MainWindow=window;int probes=0,shown=0;
        window.Loaded+=(s,e)=>{shown++;window.Dispatcher.BeginInvoke(new Action(window.Close));};
        if(mode=="stop")window.Dispatcher.BeginInvoke(new Action(window.Close));
        var timeout=new DispatcherTimer{Interval=TimeSpan.FromSeconds(5)};
        timeout.Tick+=(s,e)=>app.Shutdown(3);timeout.Start();
        Func<bool> ready=()=>{probes++;return mode=="ready"||(mode=="late"&&probes==3);};
        var status=(int)a.GetType("Dock").GetMethod("RunAtLogon",Members).Invoke(null,new object[]{app,window,ready});
        timeout.Stop();
        Check(status==0&&shown==(mode=="stop"?0:1)&&probes==(mode=="late"?3:1),"logon readiness "+mode);
    }
    [STAThread] static int Main(string[] args){
        try{
            var app=Assembly.LoadFrom(Path.GetFullPath(args[0]));
            if(args.Length==3&&args[2]=="notifications")Notifications(app);
            else if(args.Length==3)LogonWait(app,args[2]);
            else PrivateRegistry(args[1],()=>{Preferences(app);Material(app);});
            Console.WriteLine("PASS "+(args.Length==3?args[2]:"preferences, notification selector, panel material and blur")+" ("+IntPtr.Size*8+" bit)");
            return 0;
        }catch(Exception error){Console.Error.WriteLine(error);return 1;}
    }
}
