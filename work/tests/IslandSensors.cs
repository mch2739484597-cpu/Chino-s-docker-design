using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using Forms=System.Windows.Forms;

// Read-only integration tests. No application entry point, UI actions, device
// writes, capture sessions, or inspection of other applications' windows.
internal class Sensors {
    const BindingFlags All=BindingFlags.Instance|BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic;
    static Assembly bin;
    static int pass,fail,skip,published,cleared;
    static bool enabled=true;
    static object signals,fixture;
    static Type TypeOf(string id){return bin.GetType(id,true);}
    static object New(string id,params object[] args){return Activator.CreateInstance(TypeOf(id),All&~BindingFlags.Static,null,args,null);}
    static object Field(object o,string name){return o.GetType().GetField(name,All).GetValue(o);}
    static void Put(object o,string name,object value){o.GetType().GetField(name,All).SetValue(o,value);}
    static object Invoke(object o,string name,params object[] args){
        Type type=o as Type??o.GetType();
        return type.GetMethod(name,All).Invoke(o is Type?null:o,args);
    }
    static void Check(bool valid,string label){
        if(valid){pass++;Console.WriteLine("PASS "+label);}
        else{fail++;Console.WriteLine("FAIL "+label);}
    }
    static void Skip(string label){skip++;Console.WriteLine("SKIP "+label);}
    static void Group(string name,Action test){
        try{test();}catch(Exception ex){
            var cause=ex.GetBaseException();var native=cause as System.ComponentModel.Win32Exception;
            Check(false,name+" / "+cause.GetType().Name+(native==null?"":" Win32="+native.NativeErrorCode));
        }
    }
    static void Pump(int ms){
        var frame=new DispatcherFrame();
        var timer=new DispatcherTimer(DispatcherPriority.ApplicationIdle){Interval=TimeSpan.FromMilliseconds(ms)};
        timer.Tick+=delegate{timer.Stop();frame.Continue=false;};
        timer.Start();Dispatcher.PushFrame(frame);
    }
    static object Worker(Func<object> read){
        var work=Task.Run(read);var elapsed=Stopwatch.StartNew();
        while(!work.IsCompleted&&elapsed.ElapsedMilliseconds<12000)Pump(20);
        if(!work.IsCompleted)throw new TimeoutException();
        return work.GetAwaiter().GetResult();
    }
    static IEnumerable<DependencyObject> Tree(DependencyObject root){
        yield return root;
        foreach(var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
            foreach(var node in Tree(child))yield return node;
    }
    static void BluetoothFixture(object control,Border page,Size bounds){
        const string name="Chino Studio · Bluetooth Headphones · 长名称测试";
        var d=New("IslandControl+Detail",control,0,"bluetooth");
        page.Child=(DockPanel)Field(d,"View");
        var kind=TypeOf("IslandControl+RadioPage").GetField("kind",All).FieldType;
        var radio=New("IslandControl+RadioPage",control,d,Enum.Parse(kind,"Bluetooth"));
        Invoke(radio,"Display",true,true);
        var devices=New("BluetoothStatus");
        Put(devices,"Enabled",true);Put(devices,"ConnectionsKnown",true);
        Put(devices,"Connected",new[]{name,"Keyboard"});Put(devices,"Paired",new[]{"Mouse"});
        Invoke(control,"ShowBluetooth",radio,devices);
        Func<Button> header=()=>Tree(page).OfType<Button>().First(b=>AutomationProperties.GetName(b).StartsWith(name));
        Action click=()=>header().RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(AutomationProperties.GetItemStatus(header())=="已收起","simulated Bluetooth device starts collapsed");
        click();
        Check((string)Field(radio,"Expanded")==name&&Tree(header()).OfType<TextBlock>().Any(
            t=>t.Text==name&&t.TextWrapping==TextWrapping.Wrap),"Bluetooth row expands in place with full name");
        Invoke(control,"ShowBluetooth",radio,devices);
        Check(AutomationProperties.GetItemStatus(header())=="已展开","Bluetooth expansion survives a list refresh");
        Tree(header()).OfType<TextBlock>().First(t=>AutomationProperties.GetName(t)=="设备电量").Text="78%";
        page.Measure(bounds);page.Arrange(new Rect(new Point(),page.DesiredSize));page.UpdateLayout();
        var bitmap=new RenderTargetBitmap(368,310,96,96,PixelFormats.Pbgra32);
        bitmap.Render(page);
        var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using(var f=File.Create("control-bluetooth-expanded-"+IntPtr.Size*8+".png"))encoder.Save(f);
        click();
        Check(Field(radio,"Expanded")==null&&AutomationProperties.GetItemStatus(header())=="已收起",
            "Bluetooth row collapses without launching a system panel");
    }
    static void DeviceFixtures(object control,Border page,Size bounds){
        Action<string> shot=section=>{
            page.Measure(bounds);page.Arrange(new Rect(new Point(),page.DesiredSize));page.UpdateLayout();
            var image=new RenderTargetBitmap(368,310,96,96,PixelFormats.Pbgra32);
            image.Render(page);
            var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(image));
            using(var f=File.Create("control-"+section+"-"+IntPtr.Size*8+".png"))png.Save(f);
        };
        var detail=New("IslandControl+Detail",control,0,"wifi");
        page.Child=(DockPanel)Field(detail,"View");
        var kind=TypeOf("IslandControl+RadioPage").GetField("kind",All).FieldType;
        var radio=New("IslandControl+RadioPage",control,detail,Enum.Parse(kind,"WiFi"));
        Invoke(radio,"Display",true,true);
        var choices=(IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(TypeOf("Wireless+Choice")));
        foreach(var name in new[]{"Studio 5G","Chino Wi-Fi","Guest","Café"}){
            var n=New("Wireless+Choice");
            Put(n,"Name",name);Put(n,"Connected",choices.Count==0);Put(n,"Secure",choices.Count!=3);
            Put(n,"Signal",(uint)(90-choices.Count*22));
            if(choices.Count<2)Put(n,"Profile",name);
            choices.Add(n);
        }
        Invoke(control,"ShowNetworks",radio,true,choices);
        var names=Tree(page).OfType<Button>().Select(b=>AutomationProperties.GetName(b)).ToArray();
        Check(names.Any(s=>s.StartsWith("Studio")&&s.EndsWith("断开连接"))&&
            names.Any(s=>s.StartsWith("Chino")&&s.EndsWith("，连接"))&&
            names.Any(s=>s.StartsWith("Guest")&&s.EndsWith("Windows 连接 ↗")),"distinct Wi-Fi actions by profile");
        shot("wifi-list");
        detail=New("IslandControl+Detail",control,0,"sound");
        page.Child=(DockPanel)Field(detail,"View");
        Invoke(control,"ShowOutputs",detail);
        var body=(StackPanel)Field(detail,"Body");
        var devices=(StackPanel)body.Children[2];
        var outputs=Array.CreateInstance(TypeOf("AudioStatus+Output"),3);
        int i=0;
        foreach(string name in new[]{"内置扬声器","耳机 (WH-1000XM5)","外接显示器"}){
            var output=New("AudioStatus+Output");
            Put(output,"FormFactor",new uint[]{1,3,9}[i]);
            Put(output,"Name",name);Put(output,"Current",i==1);outputs.SetValue(output,i++);
        }
        Invoke(control,"RenderOutputs",detail,body.Children[1],devices,outputs);
        Check(devices.Children.Count==3&&AutomationProperties.GetName(devices.Children[0]).StartsWith("耳机")
            &&AutomationProperties.GetItemStatus(devices.Children[0])=="当前输出","active sound device first");
        var bar=Tree(page).OfType<Slider>().Single();
        bar.IsEnabled=true;bar.Value=38;
        Tree(page).OfType<TextBlock>().First(t=>t.Text=="—").Text="38%";
        shot("sound-list");
        Invoke(control,"RenderOutputs",detail,body.Children[1],devices,Array.CreateInstance(TypeOf("AudioStatus+Output"),0));
        Check(devices.Children.Count==0,"disconnected audio endpoints removed");
    }
    static void Layout(){
        using(var control=(IDisposable)New("IslandControl")){
            var page=(Border)Invoke(control,"Page");
            var bounds=new Size(368,310);page.Measure(bounds);
            page.Arrange(new Rect(new Point(),page.DesiredSize));page.UpdateLayout();
            Check(page.ActualWidth==368&&page.ActualHeight<=310&&page.ActualHeight>=250,"layout  "+page.ActualWidth+" x "+page.ActualHeight);
            var all=Tree(page).ToArray();
            var btn=all.OfType<Button>().ToArray();
            Check(btn.Length==9&&btn.All(b=>!String.IsNullOrEmpty(AutomationProperties.GetName(b))&&b.ActualHeight>=40),"9 accessible touch buttons");
            Check(all.OfType<Slider>().Count(b=>b.Minimum==0&&b.Maximum==100&&b.ActualWidth>=160)==2,"brightness and audio sliders");
            Check((int)Field(control,"version")==0,"unloaded page has no active polling ticket");
            var bitmap=new RenderTargetBitmap(368,(int)page.ActualHeight,96,96,PixelFormats.Pbgra32);
            bitmap.Render(page);
            var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using(var f=File.Create("control-"+IntPtr.Size*8+".png"))encoder.Save(f);
            foreach(string section in new[]{"wifi","bluetooth","sound","flight","night","notifications","power"}){
                Invoke(control,"Jump",section);
                page.Measure(bounds);page.Arrange(new Rect(new Point(),page.DesiredSize));page.UpdateLayout();
                var nodes=Tree(page).ToArray();
                Check(nodes.OfType<Button>().Any(b=>AutomationProperties.GetName(b)=="返回控制中心")
                    &&nodes.OfType<ScrollViewer>().Any(s=>s.ViewportHeight>155&&s.ViewportHeight<=260)
                    &&(int)Field(control,"version")==0,"offline detail layout and return · "+section);
                var detail=new RenderTargetBitmap(368,310,96,96,PixelFormats.Pbgra32);
                detail.Render(page);
                var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(detail));
                using(var f=File.Create("control-"+section+"-"+IntPtr.Size*8+".png"))png.Save(f);
                Invoke(control,"Jump",new object[]{null});
                Check(Tree(page).OfType<Button>().Count()==9,"control home restored · "+section);
            }
            DeviceFixtures(control,page,bounds);
            BluetoothFixture(control,page,bounds);
            Put(control,"version",1);
            var level=New("IslandControl+Level",control,"音量","\uE767",Brushes.Blue,new Action(()=>{}));
            Invoke(TypeOf("IslandControl"),"PaintAudio",level,80,false);
            Check(((TextBlock)Field(level,"Value")).Text=="80%","simulated volume label");
            Invoke(TypeOf("IslandControl"),"PaintAudio",level,68,true);
            Check(((TextBlock)Field(level,"Value")).Text=="静音"&&AutomationProperties.GetName((Button)Field(level,"Toggle"))=="取消静音","simulated mute affordance");
            var tile=New("IslandControl+Connection",control,"Wi-Fi","\uE701","network-wifi");
            foreach(bool? state in new bool?[]{true,false,null}){
                Invoke(tile,"Display",state,null);
                string expected=state==true?"已开启":state==false?"已关闭":"查看设置";
                Check(((TextBlock)Field(tile,"status")).Text==expected,"simulated radio "+expected);
            }
            control.Dispose();Check(!(bool)Invoke(control,"Current",1),"dispose cancels panel");
        }
    }
    static Func<Task<T>> Reader<T>(){return ()=>Task.FromResult((T)fixture);}
    static void Lifecycle(){
        var sources=((IEnumerable)Field(signals,"sources")).Cast<object>().ToArray();
        var ids=sources.Select(s=>(string)Field(s,"Id")).OrderBy(i=>i).ToArray();
        Check(String.Join(",",ids)=="bluetooth,call,camera,clock,mic,power,record,screen","8 scheduled providers + event volume, brightness and caps");
        var sample=TypeOf("IslandSignals+Sample");
        var src=New("IslandSignals+Source");Put(src,"Id","volume");
        Put(src,"Read",typeof(Sensors).GetMethod("Reader",All).MakeGenericMethod(sample).Invoke(null,null));
        Action tick=()=>{Invoke(signals,"Poll",src);Pump(10);};
        var value=Invoke(TypeOf("IslandSignals"),"Notice","volume","Volume","Test","80%","v","#123456");
        fixture=New("IslandSignals+Sample","first",value);
        tick();Check(published==0,"no Volume HUD on first sample");
        fixture=New("IslandSignals+Sample","changed",value);tick();tick();
        Check(published==1,"publish only once per change");
        Put(src,"Initialized",false);Put(value,"Seconds",0);
        fixture=New("IslandSignals+Sample","active",value);tick();
        Check(published==2,"publish already-active persistent source");
        fixture=New("IslandSignals+Sample","",null);tick();tick();
        Check(cleared==1,"clear only once on end");
        fixture=New("IslandSignals+Sample","new",value);
        Invoke(signals,"Poll",src);enabled=false;Pump(20);enabled=true;
        Check(published==2,"disabled sources discard late results");
        Invoke(signals,"Poll",src);Put(src,"Generation",10);Pump(20);
        Check(published==2,"stale generation discarded");
        fixture=null;tick();
        Check(!(bool)Field(src,"Busy")&&!(bool)Field(src,"Initialized"),"provider failure resets baseline");
    }
    static void Hardware(){
        Group("read-only volume",()=>{
            var sample=Worker(()=>Invoke(TypeOf("IslandSignals"),"ReadVolume"));
            object[] args={false};int level=(int)Invoke(TypeOf("AudioStatus"),"ReadLevel",args);bool muted=(bool)args[0];
            var a=Field(sample,"Value");
            Check((string)Field(a,"Id")=="volume"&&Math.Abs((double)Field(a,"Progress")-(muted?0:level*.01))<.00001,"REAL volume readback "+level+"% mute="+muted);
        });
        Group("read-only power",()=>{
            var sample=Worker(()=>Invoke(TypeOf("IslandSignals"),"ReadPower"));
            var p=Forms.SystemInformation.PowerStatus;
            if(sample==null){Skip("no battery data");return;}
            var a=Field(sample,"Value");
            Check((string)Field(a,"Id")=="power"&&Math.Abs((double)Field(a,"Progress")-p.BatteryLifePercent)<.011,
                "REAL battery readback "+Math.Round(100*p.BatteryLifePercent)+"% "+p.PowerLineStatus);
        });
        Group("caps",()=>{
            Invoke(signals,"CheckCaps");
            Check((bool)Field(signals,"caps")==Forms.Control.IsKeyLocked(Forms.Keys.CapsLock),"REAL CapsLock readback");
        });
        Group("wireless",()=>{
            var wifi=Worker(()=>Invoke(TypeOf("Wireless"),"ReadRadio"));
            if(wifi==null)Skip("Wi-Fi radio unavailable");
            else Check(wifi is bool,"REAL Wi-Fi radio enabled="+wifi);
        });
        Group("Bluetooth",()=>{
            Func<object> read=()=>Worker(()=>{
                var task=(Task)Invoke(signals,"ReadBluetooth");
                task.GetAwaiter().GetResult();return task.GetType().GetProperty("Result").GetValue(task,null);
            });
            var sample=read();
            int count=((IDictionary)Field(signals,"bluetooth")).Count;
            Check(Field(sample,"Value")==null,"REAL Bluetooth "+count+" endpoint(s), no false initial connection");
            if(count==0)Skip("no connected device for battery");
            else{
                // Only the isolated in-memory history is changed. Windows and
                // the actual device connections are left untouched.
                ((IDictionary)Field(signals,"bluetooth")).Clear();
                var added=Field(read(),"Value");
                Check(added!=null&&(string)Field(added,"Id")=="bluetooth"&&(int)Field(added,"Seconds")==3,"simulated connection against REAL endpoint list");
                object battery=Field(added,"Progress");
                if(battery==null)Skip("Bluetooth profile did not expose a battery");
                else Check((double)battery>=0&&(double)battery<=1,"REAL paired battery metadata available");
            }
            ((IDictionary)Field(signals,"bluetooth")).Add("test-fixture-endpoint","Device");
            var lost=Field(read(),"Value");
            Check(lost!=null&&(string)Field(lost,"Compact")=="已断开","simulated Bluetooth disconnect");
            Check(Field(read(),"Value")==null,"stable Bluetooth state has no duplicate alert");
        });
        Group("brightness",()=>{
            int brightness=-1;
            try{
                using(var query=new ManagementObjectSearcher(@"root\wmi","SELECT CurrentBrightness FROM WmiMonitorBrightness WHERE Active=TRUE"))
                using(var rows=query.Get())foreach(ManagementObject row in rows)using(row){brightness=Convert.ToInt32(row["CurrentBrightness"]);break;}
            }catch(ManagementException){}catch(UnauthorizedAccessException){}
            using(var c=(IDisposable)New("IslandControl")){
                Put(c,"version",1);
                // No ValueChanged handlers on this test-only Level. A read
                // cannot enter QuickControls.QueueBrightness or WriteVolume.
                var level=New("IslandControl+Level",c,"测试","\uE706",Brushes.Gold,new Action(()=>{}));
                Invoke(c,"LoadDisplay",level,1,new Action<bool>(v=>{}));
                var vtext=(TextBlock)Field(level,"Value");
                var wait=Stopwatch.StartNew();
                while(vtext.Text=="—"&&wait.ElapsedMilliseconds<4000)Pump(50);
                var slider=(Slider)Field(level,"Bar");
                if(brightness<0)Check(!slider.IsEnabled&&vtext.Text=="设置","REAL unsupported display fallback");
                else Check(slider.IsEnabled&&Math.Abs(slider.Value-brightness)<.01,"REAL panel brightness readback "+brightness+"%");
                Invoke(signals,"CheckBrightness",0L);Pump(550);
                if(Field(signals,"brightness")==null)Skip("WMI brightness events unavailable");
                else Check(true,"REAL WMI brightness event subscription");
                Invoke(signals,"StopBrightness");Pump(350);
                Check(Field(signals,"brightness")==null,"brightness event cleanup");
            }
        });
        Group("audio outputs",()=>{
            var outputs=Worker(()=>Invoke(TypeOf("AudioStatus"),"Outputs"));
            int count=((IList)outputs).Count;
            using(var c=(IDisposable)New("IslandControl")){
                var owner=(Border)Invoke(c,"Page");
                Put(c,"bound",true);
                Invoke(c,"Jump","sound");
                var wait=Stopwatch.StartNew();
                while(Tree(owner).OfType<Button>().Count()<count+3&&wait.ElapsedMilliseconds<2500)Pump(50);
                Check(Tree(owner).OfType<Button>().Count()==count+3,"REAL output picker lists "+count+" endpoint(s)");
            }
        });
    }
    [DllImport("offreg.dll")]static extern int ORCreateHive(out IntPtr h);
    [DllImport("offreg.dll")]static extern int ORSetKeySecurity(IntPtr h,uint k,byte[] s);
    [DllImport("offreg.dll")]static extern int ORCloseHive(IntPtr h);
    [DllImport("offreg.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]static extern int ORSaveHive(IntPtr h,string path,int major,int minor);
    [DllImport("advapi32.dll",CharSet=CharSet.Unicode)]static extern int RegLoadAppKey(string path,out SafeRegistryHandle h,int access,int options,int reserved);
    static void Success(int code){if(code!=0)throw new System.ComponentModel.Win32Exception(code);}
    static void PrivacyFixtures(){
        // A disposable hive only. No change to HKCU or Windows privacy settings.
        IntPtr h;Success(ORCreateHive(out h));
        string path=Path.GetFullPath("privacy-"+Guid.NewGuid().ToString("N")+".hiv");
        try{
            string sid=WindowsIdentity.GetCurrent().User.Value;
            var acl=new RawSecurityDescriptor("O:"+sid+"G:"+sid+"D:(A;CI;KA;;;"+sid+")");
            var buf=new byte[acl.BinaryLength];acl.GetBinaryForm(buf,0);
            Success(ORSetKeySecurity(h,7,buf));Success(ORSaveHive(h,path,6,1));
        }finally{ORCloseHive(h);}
        SafeRegistryHandle raw;Success(RegLoadAppKey(path,out raw,0x2001f,1,0));
        using(raw)using(var root=RegistryKey.FromHandle(raw))using(var app=root.CreateSubKey("Microsoft.Sample_000")){
            Func<bool,object> read=c=>Field(Invoke(TypeOf("IslandSignals"),"ReadPrivacy",root,c),"Value");
            app.SetValue("LastUsedTimeStart",DateTime.UtcNow.AddSeconds(-2).ToFileTimeUtc(),RegistryValueKind.QWord);
            app.SetValue("LastUsedTimeStop",0L,RegistryValueKind.QWord);
            var camera=read(true);var microphone=read(false);
            Check((string)Field(camera,"Id")=="camera"&&(string)Field(camera,"Color")=="#30D158","simulated camera green");
            Check((string)Field(microphone,"Id")=="mic"&&(string)Field(microphone,"Color")=="#FF9F0A","simulated microphone amber");
            app.SetValue("LastUsedTimeStop",DateTime.UtcNow.ToFileTimeUtc(),RegistryValueKind.QWord);
            Check(read(true)==null&&read(false)==null,"ignore stopped capture");
            app.SetValue("LastUsedTimeStart",1L,RegistryValueKind.QWord);app.SetValue("LastUsedTimeStop",0L,RegistryValueKind.QWord);
            Check(read(true)==null,"ignore previous boot");
            app.SetValue("LastUsedTimeStart",DateTime.UtcNow.AddHours(1).ToFileTimeUtc(),RegistryValueKind.QWord);
            Check(read(false)==null,"ignore future timestamps");
            using(var watch=(IDisposable)New("IslandSignals+PrivacyWatch",true))
            using(var cameraKey=root.CreateSubKey("device"))
            using(var item=cameraKey.CreateSubKey("Microsoft.Fixture_000")){
                Put(watch,"key",cameraKey);
                var empty=Invoke(watch,"Read");
                Check((bool)Field(watch,"armed")&&Object.ReferenceEquals(empty,Invoke(watch,"Read")),"idle privacy flags use cached state");
                item.SetValue("LastUsedTimeStart",DateTime.UtcNow.AddSeconds(-1).ToFileTimeUtc(),RegistryValueKind.QWord);
                item.SetValue("LastUsedTimeStop",0L,RegistryValueKind.QWord);Pump(40);
                Check(Field(Invoke(watch,"Read"),"Value")!=null,"private-hive notification begins camera signal");
                item.SetValue("LastUsedTimeStop",DateTime.UtcNow.ToFileTimeUtc(),RegistryValueKind.QWord);Pump(40);
                Check(Field(Invoke(watch,"Read"),"Value")==null,"private-hive notification ends camera signal");
            }
        }
    }
    static void Surfaces(){
        // A WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW surface outside the virtual
        // screen. Only this process's fixture HWND is ever passed to UIA.
        var hp=new HwndSourceParameters("微信 - 语音通话",320,200);
        hp.PositionX=-30000;hp.PositionY=-30000;
        hp.WindowStyle=unchecked((int)0x90000000);hp.ExtendedWindowStyle=0x08000080;
        using(var host=new HwndSource(hp)){
            var panel=new StackPanel{Width=320,Height=200};
            host.RootVisual=panel;
            var list=(IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(TypeOf("IslandSignals+Surface")));
            var s=New("IslandSignals+Surface");Put(s,"Handle",host.Handle);Put(s,"Pid",Process.GetCurrentProcess().Id);
            Put(s,"Kind","call");Put(s,"App","微信");list.Add(s);
            Put(signals,"surfaces",list);Put(signals,"nextScan",long.MaxValue);
            Func<string,Button> button=name=>{
                var b=new Button{Content=name,Width=100,Height=35};
                AutomationProperties.SetName(b,name);panel.Children.Add(b);panel.UpdateLayout();return b;
            };
            Func<string,object> read=kind=>{
                Put(s,"Kind",kind);Pump(60);
                var sample=Worker(()=>kind=="clock"?Invoke(signals,"ReadClock"):kind=="call"?Invoke(signals,"ReadCall"):Invoke(signals,"ReadCapture",kind=="screen"));
                return Field(sample,"Value");
            };
            var accept=button("接听");
            var one=read("call");
            Check(one!=null&&Field(one,"Second")==null&&(string)Field(one,"ActionLabel")=="返回通话","simulated one-button call returns to call only");
            var reject=button("拒接");
            var incoming=read("call");
            Check(incoming!=null&&(string)Field(incoming,"SecondLabel")=="拒绝"&&(string)Field(incoming,"ActionLabel")=="接听","simulated paired incoming buttons (no invocation)");
            int accepts=0,rejects=0;
            accept.Click+=delegate{accepts++;};reject.Click+=delegate{rejects++;};
            // The only HWND used here belongs to this fixture process. Its
            // buttons increment local counters and perform no other operation.
            var key=Worker(()=>Invoke(signals,"CallButtons",s,null,null));
            Worker(()=>Invoke(signals,"CallButtons",s,true,"invalid"));Pump(30);
            Check(accepts==0&&rejects==0,"stale call action rejected");
            Worker(()=>Invoke(signals,"CallButtons",s,true,key));Pump(30);
            Check(accepts==1&&rejects==0,"simulated accept routes to the correct inert test button");
            Worker(()=>Invoke(signals,"CallButtons",s,false,key));Pump(30);
            Check(accepts==1&&rejects==1,"simulated decline routes to the correct inert test button");
            reject.IsEnabled=false;
            Check(Field(read("call"),"Second")==null,"disabled reject button suppresses actions");
            reject.IsEnabled=true;button("接听");
            Check(Field(read("call"),"Second")==null,"ambiguous accept buttons suppress actions");
            panel.Children.Clear();Put(s,"App","录音机");
            button("开始录音");Check(read("record")==null,"recorder idle has no activity");
            var genericStop=button("停止");
            Check(read("record")==null,"generic media stop does not create a false recording");
            AutomationProperties.SetAutomationId(genericStop,"StopRecording");
            Check(read("record")!=null,"recording-specific automation id is recognized");
            panel.Children.Remove(genericStop);
            button("停止录音");Check(read("record")!=null,"simulated audio recording");
            button("继续录音");var paused=read("record");
            Check(paused!=null&&(string)Field(paused,"Compact")=="已暂停","simulated paused recording");
            panel.Children.Clear();Put(s,"App","OBS Studio");button("Start Recording");
            Check(read("screen")==null,"idle screen recorder has no activity");
            button("Stop Recording");Check(read("screen")!=null,"simulated OBS recording");
            panel.Children.Clear();Put(s,"App","截图工具");button("停止录制 (Win+Shift+R)");
            Check(read("screen")!=null,"simulated Windows recording with accelerator");
            panel.Children.Clear();Put(s,"App","时钟");
            panel.Children.Add(new TextBlock{Text="00:12:34"});
            Check(read("clock")==null,"clock without pause ignored");
            button("暂停计时器");var clock=read("clock");
            Check(clock!=null&&(string)Field(clock,"Compact")=="00:12:34","simulated running timer");
            list.Clear();Check(read("call")==null&&read("screen")==null&&read("clock")==null,"closed fixture windows clear activities");
        }
    }
    [STAThread]static int Main(string[] args){
        Directory.SetCurrentDirectory(AppDomain.CurrentDomain.BaseDirectory);
        bin=Assembly.LoadFrom(args[0]);Dispatcher.CurrentDispatcher.VerifyAccess();
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        signals=New("IslandSignals",new Action<object>(a=>published++),new Action<string>(id=>cleared++),new Func<string,bool>(id=>enabled));
        ((DispatcherTimer)Field(signals,"timer")).Stop();
        Group("control layout",Layout);Group("signals",Lifecycle);Group("private fixtures",PrivacyFixtures);
        Group("offscreen UIA",Surfaces);
        if(args.Length>1&&args[1]=="all")Hardware();
        ((IDisposable)signals).Dispose();Pump(200);
        Check(!(bool)((DispatcherTimer)Field(signals,"timer")).IsEnabled&&(bool)Field(signals,"disposed"),"shutdown unsubscribes scheduler");
        Console.WriteLine("RESULT pass="+pass+" skip="+skip+" fail="+fail);
        return fail==0?0:1;
    }
}
