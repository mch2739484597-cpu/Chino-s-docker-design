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
    delegate bool WindowVisitor(IntPtr h,IntPtr unused);
    [DllImport("user32.dll")] static extern bool EnumThreadWindows(uint thread,WindowVisitor visit,IntPtr unused);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr window,System.Text.StringBuilder title,int count);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr window,int message,IntPtr wParam,IntPtr lParam);
    [DllImport("offreg.dll")] static extern int ORCreateHive(out IntPtr hive);
    [DllImport("offreg.dll")] static extern int ORCloseHive(IntPtr hive);
    [DllImport("offreg.dll")] static extern int ORSetKeySecurity(IntPtr hive,uint info,byte[] descriptor);
    [DllImport("offreg.dll",CharSet=CharSet.Unicode,ExactSpelling=true)] static extern int ORSaveHive(IntPtr hive,string file,int major,int minor);
    [DllImport("advapi32.dll",CharSet=CharSet.Unicode)] static extern int RegLoadAppKey(string file,out SafeRegistryHandle key,int access,int options,int reserved);
    [DllImport("advapi32.dll")] static extern int RegOverridePredefKey(IntPtr root,IntPtr key);
    static void Check(bool pass,string label){if(!pass)throw new Exception(label);}
    static void Success(int status){if(status!=0)throw new Win32Exception(status);}
    internal static void PrivateRegistry(string path,Action test){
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
    static void TabletPreferences(Assembly app){
        var ui=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        System.Threading.SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(ui.Dispatcher));
        var component=app.GetType("TabletComponent",true);
        Func<int> assemblies=()=>AppDomain.CurrentDomain.GetAssemblies().Count(a=>a.GetName().Name=="Chino.Tablet");
        Func<bool?> choice=()=>(bool?)component.GetProperty("Choice",Members).GetValue(null,null);
        Check(!choice().HasValue&&assemblies()==0&&app.GetType("TabletDesktop")==null,"new profile must not load the optional assembly");
        Action noop=()=>{};
        var barType=app.GetType("ShellBars",true);
        var bar=(Window)Activator.CreateInstance(barType,Members,null,new object[]{noop,noop,noop,noop},null);
        var settings=Settings(app);
        try{
            var toggle=Named<CheckBox>(settings,"启用平板模式组件");
            Check(toggle.IsChecked==false&&assemblies()==0,"opening the desktop bar and settings loaded tablet code");
            var owner=new Window{Width=64,Height=64,ShowActivated=false,ShowInTaskbar=false};
            try{
                owner.Show();
                uint thread=GetCurrentThreadId();
                var dismiss=System.Threading.Tasks.Task.Run(()=>{
                    var timeout=System.Diagnostics.Stopwatch.StartNew();
                    while(timeout.ElapsedMilliseconds<6000){
                        bool found=false;
                        EnumThreadWindows(thread,(popup,unused)=>{
                            var title=new System.Text.StringBuilder(96);
                            if(GetWindowText(popup,title,title.Capacity)>0&&title.ToString()=="平板模式组件")
                                found=PostMessage(popup,0x111,new IntPtr(7),IntPtr.Zero); // IDNO
                            return !found;
                        },IntPtr.Zero);
                        if(found)return true;
                        System.Threading.Thread.Sleep(20);
                    }
                    Environment.Exit(3);return false;
                });
                component.GetMethod("FirstRun",Members).Invoke(null,new object[]{owner});
                Check(dismiss.Result,"first launch did not ask whether to load the tablet component");
            }finally{owner.Close();}
            Check(choice()==false&&assemblies()==0,"opting out loaded the assembly or lost preference");
            toggle.IsChecked=true;toggle.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent,toggle));
            Check(choice()==true&&assemblies()==1,"explicit enable did not load one offline component");
            var plugin=AppDomain.CurrentDomain.GetAssemblies().Single(a=>a.GetName().Name=="Chino.Tablet");
            try{Check(plugin.GetTypes().Any(t=>t.Name=="TabletKeyboard"),"missing keyboard");}
            catch(ReflectionTypeLoadException e){throw new Exception(String.Join("\n",e.LoaderExceptions.Select(error=>error.Message).Distinct()));}
            Console.WriteLine("PASS optional assembly and settings state");
            var host=new System.Windows.Interop.WindowInteropHelper(settings).EnsureHandle();
            var surface=Activator.CreateInstance(plugin.GetType("TabletDesktop",true),Members,null,
                new object[]{host,(Action<string>)(path=>{}),(Action<bool>)(controls=>{})},null);
            barType.GetField("tablet",Members).SetValue(bar,surface);
            barType.GetMethod("RequestTablet",Members).Invoke(bar,new object[]{true});
            toggle.IsChecked=false;toggle.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent,toggle));
            Check(choice()==false&&!(bool)barType.GetProperty("TabletActive",Members).GetValue(bar,null),"disable did not exit the active tablet session");
            Check(barType.GetField("homeBrand",Members).GetValue(bar)==null,"disable retained the tablet header");
            Check(!(bool)surface.GetType().GetProperty("Alive",Members).GetValue(surface,null),"disable retained the native tablet surface");
            settings.Close();settings=Settings(app);
            toggle=Named<CheckBox>(settings,"启用平板模式组件");Check(toggle.IsChecked==false,"disabled preference did not persist");
            toggle.IsChecked=true;toggle.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent,toggle));
            Check(choice()==true&&assemblies()==1,"reenabling mapped a second copy of the component");
        }finally{settings.Close();bar.Close();ui.Shutdown();}
    }
    static void Preferences(Assembly a){
        var apply=a.GetType("ShellBars").GetMethod("ApplyAutoHidePreference",Members);
        using(var restore=new System.Threading.EventWaitHandle(false,System.Threading.EventResetMode.ManualReset)){
            bool current=true,fail=false;
            int writes=0;
            Func<bool> read=()=>current;
            Func<bool,bool> write=on=>{
                Check(restore.WaitOne(0),"restore obligation must be recorded before changing Windows");
                writes++;
                if(fail)return false;
                current=on;return true;
            };
            Action<bool> prefer=on=>apply.Invoke(null,new object[]{on,restore,read,write});
            prefer(true);prefer(false);
            Check(writes==0&&!restore.WaitOne(0),"preserve an already auto-hidden Windows taskbar");
            current=false;prefer(true);prefer(true);
            Check(current&&writes==1&&restore.WaitOne(0),"enable once on an originally fixed taskbar");
            fail=true;prefer(false);
            Check(restore.WaitOne(0),"failed restore must retain the recovery obligation");
            fail=false;prefer(false);
            Check(!current&&!restore.WaitOne(0),"restore the original fixed preference");
        }
        var win=Settings(a);
        var native=Named<CheckBox>(win,"保留 Windows 原生任务栏");
        Check(native.IsChecked==false,"legacy default should replace the native taskbar");
        var auto=Named<CheckBox>(win,"共存时自动隐藏 Windows 任务栏");
        Check(auto.IsChecked==true&&!auto.IsEnabled,"automatic hiding should default on for coexistence only");
        native.IsChecked=true;native.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent,native));
        Check(auto.IsEnabled,"coexistence must enable the automatic hiding choice");
        auto.IsChecked=false;auto.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent,auto));
        var custom=Named<CheckBox>(win,"状态栏");
        custom.IsChecked=false;custom.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent,custom));
        win.Close();win=Settings(a);
        Check(Named<CheckBox>(win,"Dock 栏").IsChecked==true&&Named<CheckBox>(win,"状态栏").IsChecked==false&&
              Named<CheckBox>(win,"保留 Windows 原生任务栏").IsChecked==true,"Dock and native taskbar coexist without custom bar after reopening");
        auto=Named<CheckBox>(win,"共存时自动隐藏 Windows 任务栏");
        Check(auto.IsEnabled&&auto.IsChecked==false,"following Windows preference should persist");
        auto.IsChecked=true;auto.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent,auto));
        custom=Named<CheckBox>(win,"状态栏");
        custom.IsChecked=true;custom.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent,custom));
        var edge=Named<ComboBox>(win,"状态栏位置");
        Check(edge.SelectedIndex==0,"legacy status bar stays at top");
        edge.SelectedIndex=1;
        var location=Named<ComboBox>(win,"通知显示位置");
        Check(location.SelectedIndex==0,"legacy notification default");
        location.SelectedIndex=1;win.Close();win=Settings(a);
        location=Named<ComboBox>(win,"通知显示位置");
        Check(location.SelectedIndex==1,"island preference persisted");location.SelectedIndex=0;
        edge=Named<ComboBox>(win,"状态栏位置");
        Check(edge.SelectedIndex==1,"bottom edge survived reopening and notification edits");
        edge.SelectedIndex=0;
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
        Check(Named<ComboBox>(win,"状态栏位置").SelectedIndex==0,"return to top persisted");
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
    static void Pump(int ms){
        var frame=new DispatcherFrame();
        var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(ms)};
        timer.Tick+=(s,e)=>{timer.Stop();frame.Continue=false;};
        timer.Start();Dispatcher.PushFrame(frame);
    }
    static void AwaitTransition(Func<bool> complete){
        // On an inactive desktop Windows may throttle WPF frames.
        var watch=System.Diagnostics.Stopwatch.StartNew();
        do{Pump(25);}while(!complete()&&watch.ElapsedMilliseconds<1500);
    }
    static void Navigation(Assembly a){
        var type=a.GetType("AppShelf");var item=a.GetType("CatalogApp");
        var shelf=(Grid)Activator.CreateInstance(type,Members,null,new object[]{true,(Func<string,ImageSource>)(p=>null),new System.Threading.SemaphoreSlim(3),null,null,null},null);
        var host=new Window{Content=shelf,Width=640,Height=380,ShowActivated=false,ShowInTaskbar=false};
        var scroll=(ScrollViewer)type.GetField("scroll",Members).GetValue(shelf);
        var index=(Panel)type.GetField("letters",Members).GetValue(shelf);
        var canvas=(Canvas)scroll.Content;
        int revision=0;
        Action refresh=()=>{
            var list=(System.Collections.IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(item));
            revision++;
            foreach(var key in "#ABCDEFGHIJKLMNOPQRSTUVWXYZ"){
                foreach(var suffix in key=='A'&&revision%2==0?new[]{" one"," two"," extra"}:new[]{" one"," two"}){
                    var entry=Activator.CreateInstance(item,true);
                    item.GetField("Name").SetValue(entry,key+suffix);item.GetField("Target").SetValue(entry,key+suffix);list.Add(entry);
                }
            }
            type.GetMethod("SetApps",Members).Invoke(shelf,new object[]{list});host.UpdateLayout();
        };
        Action<Button> click=b=>b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,b));
        try{
            host.Show();refresh();
            foreach(var key in "#ABCDEFGHIJKLMNOPQRSTUVWXYZ"){
                click(canvas.Children.OfType<StackPanel>().SelectMany(s=>s.Children.OfType<Button>()).First());
                refresh();AwaitTransition(()=>index.IsVisible);Check(index.IsVisible,"index survived refresh before opening "+key);
                refresh();Check(index.IsVisible,"index survived visible refresh");
                var button=index.Children.Cast<Panel>().SelectMany(p=>p.Children.Cast<Button>()).Single(b=>Equals(b.Tag,key));
                click(button);refresh();
                var sections=(Dictionary<char,int>)type.GetField("sections",Members).GetValue(shelf);
                AwaitTransition(()=>!index.IsVisible&&Math.Abs(scroll.VerticalOffset-sections[key]*39)<1);
                Check(!index.IsVisible&&Math.Abs(scroll.VerticalOffset-sections[key]*39)<1,"jump after refresh "+key+" offset="+scroll.VerticalOffset+" expected="+sections[key]*39+" index visible="+index.IsVisible+" scrollable="+scroll.ScrollableHeight);
                refresh();Pump(30);Check(Math.Abs(scroll.VerticalOffset-sections[key]*39)<1,"keep selected group "+key);
            }
            var offsets=(Dictionary<char,int>)type.GetField("sections",Members).GetValue(shelf);
            scroll.ScrollToVerticalOffset((offsets['J']+1)*39+13);host.UpdateLayout();
            var rows=(System.Collections.IList)type.GetField("rows",Members).GetValue(shelf);
            int before=(int)(scroll.VerticalOffset/39);var anchor=rows[before];
            refresh();Pump(40);int after=(int)(scroll.VerticalOffset/39);
            Check(Math.Abs(scroll.VerticalOffset%39-13)<1&&(anchor==null?before==after:Equals(item.GetField("Target").GetValue(anchor),item.GetField("Target").GetValue(rows[after]))),"manual scroll anchor");
            type.GetMethod("Filter",Members).Invoke(shelf,new object[]{"Z one"});refresh();Pump(40);
            Check(scroll.VerticalOffset==0&&canvas.Children.OfType<StackPanel>().Any(c=>Equals(c.ToolTip,"Z one")),"search after refresh");
            type.GetMethod("Filter",Members).Invoke(shelf,new object[]{"no such application"});refresh();Pump(40);
            Check(canvas.Children.OfType<TextBlock>().Any(t=>t.Text=="没有匹配的应用"),"empty search survives refresh");
            type.GetMethod("Filter",Members).Invoke(shelf,new object[]{""});Pump(40);
            Check(((Dictionary<char,int>)type.GetField("sections",Members).GetValue(shelf)).Count==27,"clear search");
        }finally{host.Close();}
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
            var trayType=a.GetType("TrayGlass");
            var tray=Activator.CreateInstance(trayType,Members,null,new object[]{anchor,Colors.Black},null);
            try{
                trayType.GetMethod("Preview",Members).Invoke(tray,new object[]{IntPtr.Zero});
                var trayFrame=(Border)trayType.GetField("frame",Members).GetValue(tray);
                var window=(Window)trayType.GetField("window",Members).GetValue(tray);
                bool started=false;
                window.ContentRendered+=(s,e)=>{
                    var group=trayFrame.RenderTransform as TransformGroup;
                    started=group!=null&&((TranslateTransform)group.Children[1]).HasAnimatedProperties;
                };
                System.Threading.Thread.Sleep(220);
                Pump(450);
                bool motion=(bool)a.GetType("DockSettings").GetProperty("AnimationsEnabled",Members).GetValue(null,null);
                Check(window.IsVisible&&trayFrame.Opacity==1&&(!motion||started),"cold tray starts animation after first render");
            }finally{((IDisposable)tray).Dispose();}
            var count=a.GetType("ChatUnread").GetMethod("Count",Members);
            var parse=a.GetType("ChatUnread").GetMethod("TrayPreview",Members);
            foreach(var label in new[]{"微信（2）\n小寒：收到，请看 A-12 😊","微信\n小寒\n收到，请看 A-12 😊","小寒：收到，请看 A-12 😊"}){
                var row=parse.Invoke(null,new object[]{"微信",label});
                Check(row!=null&&(string)row.GetType().GetField("Sender",Members).GetValue(row)=="小寒"&&
                    (string)row.GetType().GetField("Body",Members).GetValue(row)=="收到，请看 A-12 😊","tray sender/body boundaries");
            }
            Check(parse.Invoke(null,new object[]{"QQ","QQ：2 条未读消息"})==null,"unread count does not invent a sender");
            Check(parse.Invoke(null,new object[]{"QQ","QQ\n视频通话 00:12"})==null,"call duration does not become a message");
            var clockType=a.GetType("PlaybackClock");
            var clock=Activator.CreateInstance(clockType,true);
            var update=clockType.GetMethod("Update",Members);
            var position=clockType.GetProperty("Position",Members);
            clockType.GetMethod("Align",Members).Invoke(clock,new object[]{44d});
            update.Invoke(clock,new object[]{true,1d});System.Threading.Thread.Sleep(140);
            update.Invoke(clock,new object[]{false,1d});double paused=(double)position.GetValue(clock,null);
            System.Threading.Thread.Sleep(120);
            Check(paused>=44.1&&paused==(double)position.GetValue(clock,null),"background advances then freezes on pause");
            clockType.GetMethod("Reset",Members).Invoke(clock,null);
            Check((double)position.GetValue(clock,null)==0,"track switch discards previous position");
            var wx=a.GetType("WeChatVisualPreview");
            // A uniform surface must never be treated as a chat list.
            using(var sample=new Bitmap(400,340,System.Drawing.Imaging.PixelFormat.Format32bppRgb)){
                var edge=wx.GetMethod("ListEdge",Members);var badge=wx.GetMethod("BadgeLine",Members);
                for(int pass=0;pass<2;pass++){
                    if(pass==1)using(var g=System.Drawing.Graphics.FromImage(sample)){
                        g.FillRectangle(System.Drawing.Brushes.White,315,0,2,340);
                        using(var red=new System.Drawing.SolidBrush(System.Drawing.Color.FromArgb(248,83,82)))
                            g.FillRectangle(red,149,118,17,18);
                    }
                    var data=sample.LockBits(new System.Drawing.Rectangle(0,0,400,340),System.Drawing.Imaging.ImageLockMode.ReadOnly,sample.PixelFormat);
                    try{
                        Check((int)edge.Invoke(null,new object[]{data,87,1.5d})==pass*315,"preview list divider");
                        Check((bool)badge.Invoke(null,new object[]{data,120,1.5d})==(pass>0),"unread badge at 150% DPI");
                    }finally{sample.UnlockBits(data);}
                }
            }
            var pixels=Enumerable.Repeat((byte)255,80*36*4).ToArray();
            foreach(int y in Enumerable.Range(3,9).Concat(Enumerable.Range(22,10))){
                int width=y<15?14:42;
                for(int x=4;x<4+width;x++)for(int c=0;c<3;c++)pixels[(80*y+x)*4+c]=0;
            }
            int split=(int)wx.GetMethod("RowSplit",Members).Invoke(null,new object[]{pixels,320,0,0,80,36,1d});
            var glyph=wx.GetMethod("Glyphs",Members);
            var sender=(BitmapSource)glyph.Invoke(null,new object[]{pixels,320,0,0,80,split,1d});
            var content=(BitmapSource)glyph.Invoke(null,new object[]{pixels,320,0,split,80,36,1d});
            Check(sender.PixelWidth==14&&sender.PixelHeight==9&&content.PixelWidth==42&&content.PixelHeight==10,"visual sender and body retain distinct glyph rows");
            foreach(string label in new[]{"微信（12）","[12] QQ","QQ：12 条新消息","微信\n有12条未读消息","WeChat: 12 unread messages"})
                Check((int)count.Invoke(null,new object[]{label})==12,"unread count "+label);
            foreach(string label in new[]{"语音通话 00:12","QQ音乐","微信","视频通话 (12)","联系人 (12)"})
                Check((int)count.Invoke(null,new object[]{label})==0,"non-message counter "+label);
            var chatItem=type.GetMethod("ChatItem",Members);
            var detail=type.GetMethod("Detail",Members);
            var source=message.GetField("Sources",Members);
            // A Windows record carries a stable creation time even when its text arrives later.
            var created=DateTimeOffset.Now.AddMinutes(-1);
            Action<uint,string[]> record=(id,lines)=>{
                var item=chatItem.Invoke(null,new object[]{"微信",lines});
                message.GetField("Id",Members).SetValue(item,id);
                message.GetField("Created",Members).SetValue(item,created.AddMilliseconds(id));
                source.SetValue(item,Enum.Parse(source.FieldType,"Windows"));
                detail.Invoke(service,new[]{item});
            };
            Func<string,string[],object> popup=(app,lines)=>{
                var item=chatItem.Invoke(null,new object[]{app,lines});
                source.SetValue(item,Enum.Parse(source.FieldType,"Popup"));detail.Invoke(service,new[]{item});return item;
            };
            record(40,new[]{"微信","静音联系人","未读消息"});
            record(41,new[]{"微信","测试联系人","稍后才出现的正文"});
            Check(!notice.IsVisible,"silent records alone never present a banner");
            popup("微信",new[]{"微信","测试联系人","稍后才出现的正文"});
            var heading=(TextBlock)layout.FindName("NoticeHeading");
            Check(heading.Text=="微信  ·  测试联系人"&&preview.Text=="稍后才出现的正文"&&
                !heading.Inlines.OfType<System.Windows.Documents.InlineUIContainer>().Any(),"WeChat uses the shared text layout");
            var ticket=type.GetField("presentation",Members).GetValue(service);
            record(41,new[]{"微信","测试联系人","稍后才出现的正文（完整）"});
            Check(preview.Text=="稍后才出现的正文（完整）"&&ticket.Equals(type.GetField("presentation",Members).GetValue(service)),"late details update in place");
            var dismiss=type.GetMethod("Dismiss",Members);
            dismiss.Invoke(service,null);
            record(42,new[]{"微信","测试联系人","稍后才出现的正文"});
            Check(!notice.IsVisible,"rereading history does not repeat an unread banner");
            popup("微信",new[]{"微信","测试联系人","稍后才出现的正文"});
            Check(notice.IsVisible&&preview.Text=="稍后才出现的正文","distinct arrivals with identical text");
            dismiss.Invoke(service,null);
            Check(!notice.IsVisible,"one presentation per arrival");
            var receipts=(System.Collections.IList)type.GetField("recentChats",Members).GetValue(service);
            receipts.Clear();
            Action tone=()=>{
                var item=chatItem.Invoke(null,new object[]{"微信",new string[0]});
                source.SetValue(item,Enum.Parse(source.FieldType,"Tone"));
                message.GetField("Observed",Members).SetValue(item,DateTime.UtcNow);
                detail.Invoke(service,new[]{item});
            };
            tone();
            Check(notice.IsVisible&&preview.Text=="有新的提醒","sound without a native window presents the preset");
            var toneTicket=type.GetField("presentation",Members).GetValue(service);
            popup("微信",new[]{"微信","普通联系人","晚到的正文"});
            Check(preview.Text=="晚到的正文"&&toneTicket.Equals(type.GetField("presentation",Members).GetValue(service)),"late native preview enriches the same sound banner");
            dismiss.Invoke(service,null);
            popup("微信",new[]{"微信","普通联系人","晚到的正文"});tone();
            dismiss.Invoke(service,null);
            Check(!notice.IsVisible&&receipts.Count==2,"two arrivals pair in either order, once each");
            var rowType=a.GetType("ChatActivation+Preview");
            var rows=(System.Collections.IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(rowType));
            Func<string,bool,bool,object> chatRow=(who,muted,numbered)=>{
                var row=Activator.CreateInstance(rowType,true);
                rowType.GetField("Sender",Members).SetValue(row,who);rowType.GetField("Body",Members).SetValue(row,"摘要");
                rowType.GetField("ThisMinute",Members).SetValue(row,true);rowType.GetField("NumberedBadge",Members).SetValue(row,numbered);
                rowType.GetField("Muted",Members).SetValue(row,muted);rows.Add(row);return row;
            };
            chatRow("免打扰群",true,true);chatRow("红点群",false,false);
            var eligible=chatRow("普通联系人",false,true);
            var select=type.GetMethod("TonePreview",Members);
            var seenKeys=new HashSet<string>();
            Check(Object.ReferenceEquals(eligible,select.Invoke(null,new object[]{rows,seenKeys})),"muted or dot-only rows cannot supply a sender");
            seenKeys.Add((string)rowType.GetProperty("Key",Members).GetValue(eligible,null));
            Check(select.Invoke(null,new object[]{rows,seenKeys})==null,"old unread details are never recycled");
            Check(select.Invoke(null,new object[]{rows,null})==null,"startup has no evidence tying old rows to the tone");
            rows.Clear();receipts.Clear();
            var traySummary=chatRow("托盘联系人",false,false);
            rowType.GetField("FromTray",Members).SetValue(traySummary,true);
            rowType.GetField("ThisMinute",Members).SetValue(traySummary,false);
            Check(Object.ReferenceEquals(traySummary,select.Invoke(null,new object[]{rows,seenKeys})),"tray tooltip survives a hidden main window");
            rows.Clear();
            var imageRow=chatRow("联系人",false,false);
            rowType.GetField("ThisMinute",Members).SetValue(imageRow,false);
            rowType.GetField("Body",Members).SetValue(imageRow,"消息预览");
            rowType.GetField("SenderGlyphs",Members).SetValue(imageRow,sender);
            rowType.GetField("BodyGlyphs",Members).SetValue(imageRow,content);
            Check(select.Invoke(null,new object[]{rows,new HashSet<string>()})==null,"ambiguous badge alone stays silent");
            var fromArrival=type.GetMethod("ArrivalPreview",Members);
            Check(Object.ReferenceEquals(imageRow,fromArrival.Invoke(null,new object[]{rows,new HashSet<string>()})),"confirmed arrival identifies one changed glyph-only row");
            var secondRow=chatRow("另一会话",true,false);
            Check(fromArrival.Invoke(null,new object[]{rows,new HashSet<string>()})==null,"two changed rows cannot be attributed from sound");
            rows.Remove(secondRow);
            foreach(bool corner in new[]{false,true}){
                type.GetMethod("SetIsland",Members).Invoke(service,new object[]{corner?null:island});
                type.GetField("toneBaseline",Members).SetValue(service,new HashSet<string>());
                var completion=Activator.CreateInstance(typeof(System.Threading.Tasks.TaskCompletionSource<>).MakeGenericType(rows.GetType()));
                type.GetField("weChatScan",Members).SetValue(service,completion.GetType().GetProperty("Task").GetValue(completion,null));
                type.GetMethod("WeChatTone",Members).Invoke(service,new object[]{DateTime.UtcNow});
                Pump(720);
                completion.GetType().GetMethod("SetResult").Invoke(completion,new object[]{rows});
                bool rendered=false;
                for(int attempt=0;attempt<25&&!rendered;attempt++){
                    Pump(80);
                    var window=type.GetField("visible",Members).GetValue(service) as Window;
                    var blocks=corner?(window==null?Enumerable.Empty<TextBlock>():Children(window).OfType<TextBlock>()):new[]{heading,preview};
                    rendered=blocks.Count(b=>b.Inlines.OfType<System.Windows.Documents.InlineUIContainer>().Any())==2;
                }
                Check(rendered,"late visual-only preview preserves separate sender/body on "+(corner?"corner":"island"));
                dismiss.Invoke(service,null);receipts.Clear();
            }
            type.GetMethod("SetIsland",Members).Invoke(service,new object[]{island});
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
            record(43,new[]{"微信","静音联系人","私人内容"});
            Check(!notice.IsVisible,"private mode respects silent messages");
            popup("QQ",new[]{"QQ","测试联系人","测试正文"});
            Check(notice.IsVisible&&preview.Text=="有新的提醒","private popup redacts details");
            type.GetMethod("Dismiss",Members).Invoke(service,null);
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
            if(args.Length==3&&args[2]=="tablet-component")PrivateRegistry(args[1],()=>TabletPreferences(app));
            else if(args.Length==3&&args[2]=="navigation")Navigation(app);
            else if(args.Length==3&&args[2]=="notifications")Notifications(app);
            else if(args.Length==3)LogonWait(app,args[2]);
            else PrivateRegistry(args[1],()=>{Preferences(app);Material(app);});
            Console.WriteLine("PASS "+(args.Length==3?args[2]:"preferences, notification selector, panel material and blur")+" ("+IntPtr.Size*8+" bit)");
            return 0;
        }catch(Exception error){Console.Error.WriteLine(error);return 1;}
    }
}
