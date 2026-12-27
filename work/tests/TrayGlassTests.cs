using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Drawing=System.Drawing;
using Forms=System.Windows.Forms;

// Exercise the actual glass window on a private, non-interactive desktop.
// All native windows are owned by this test. Never invoke Explorer's chevron.
internal static class TrayGlassTests {
    const BindingFlags All=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Static|BindingFlags.Instance;
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern IntPtr CreateDesktop(string n,IntPtr device,IntPtr mode,uint flags,uint rights,IntPtr sa);
    [DllImport("user32.dll")] static extern bool CloseDesktop(IntPtr handle);
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)] struct Startup {
        public int Size;public string Reserved,Desktop,Title;public int X,Y,Width,Height,XCount,YCount,Fill,Flags;
        public short Show,ReservedSize;public IntPtr ReservedData,In,Out,Error;
    }
    [StructLayout(LayoutKind.Sequential)] struct Handles {public IntPtr Process,Thread;public int ProcessId,ThreadId;}
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]static extern bool CreateProcess(string exe,System.Text.StringBuilder args,IntPtr processSecurity,IntPtr threadSecurity,bool inherit,uint flags,IntPtr env,string cwd,ref Startup start,out Handles child);
    [DllImport("kernel32.dll")]static extern uint WaitForSingleObject(IntPtr h,uint timeout);
    [DllImport("kernel32.dll")]static extern bool GetExitCodeProcess(IntPtr h,out int code);
    [DllImport("kernel32.dll")]static extern bool CloseHandle(IntPtr h);
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h,int index);
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]struct WindowClass {
        public uint Style;public IntPtr Proc;public int ClassBytes,WindowBytes;
        public IntPtr Instance,Icon,Cursor,Background;public string Menu,Name;
    }
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern ushort RegisterClass(ref WindowClass cls);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]static extern IntPtr GetModuleHandle(string name);
    [DllImport("kernel32.dll",CharSet=CharSet.Ansi,ExactSpelling=true)]static extern IntPtr GetProcAddress(IntPtr module,string name);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern IntPtr CreateWindowEx(int ex,string cls,string title,uint style,int x,int y,int width,int height,IntPtr parent,IntPtr menu,IntPtr instance,IntPtr param);
    [DllImport("user32.dll")]static extern bool DestroyWindow(IntPtr h);
    [DllImport("user32.dll")]static extern bool ShowWindow(IntPtr h,int command);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h,out Edges edges);
    [StructLayout(LayoutKind.Sequential)] struct Edges{public int L,T,R,B;}
    static Type tray;
    static object Call(object instance,string name,params object[] values){
        var type=instance==null?tray:instance.GetType();
        return type.GetMethod(name,All).Invoke(instance,values);
    }
    static object Field(object o,string key){return (o==null?tray:o.GetType()).GetField(key,All).GetValue(o);}
    static void Put(object o,string key,object value){(o==null?tray:o.GetType()).GetField(key,All).SetValue(o,value);}
    static void Check(bool ok,string reason){
        if(!ok)throw new Exception(reason);
        Console.WriteLine("PASS "+reason);
    }
    static void Pump(int ms){
        var f=new DispatcherFrame();
        var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(ms)};
        timer.Tick+=(s,e)=>{timer.Stop();f.Continue=false;};
        timer.Start();Dispatcher.PushFrame(f);
    }
    static Drawing.Rectangle Rect(IntPtr h){
        Edges e;if(!GetWindowRect(h,out e))throw new Exception("No test HWND");
        return Drawing.Rectangle.FromLTRB(e.L,e.T,e.R,e.B);
    }
    static Window Host(double width,double height){
        var w=new Window{Width=width,Height=height,Left=100,Top=100,ShowInTaskbar=false,ShowActivated=false,
            ResizeMode=ResizeMode.NoResize,WindowStyle=WindowStyle.None};
        w.Show();return w;
    }
    static IDisposable Glass(Window owner){
        return (IDisposable)Activator.CreateInstance(tray,All,null,new object[]{owner,Colors.Gray},null);
    }
    static void Frames(){
        var kind=tray.GetNestedType("Frame",All);
        Func<string,int,object> frame=(id,height)=>{
            var item=Activator.CreateInstance(kind,true);
            Put(item,"Identity",id);Put(item,"Heights",new[]{height});
            Put(item,"Boxes",new List<Drawing.Rectangle>{new Drawing.Rectangle(4,4,24,24)});
            return item;
        };
        var first=frame("60 KiB/s",24);
        Check((bool)Call(first,"Agrees",frame("85 KiB/s",23)),"volatile labels do not stall initial capture");
        Check(!(bool)Call(first,"Agrees",frame("60 KiB/s",9)),"partially painted icons are not accepted");
        foreach(bool bottom in new[]{true,false}){
            var border=new Border{Width=270,Height=48};
            border.Measure(new Size(270,48));border.Arrange(new Rect(0,0,270,48));
            Call(null,"AnimateIn",border,0L,bottom);
            var transform=border.RenderTransform;
            var a=transform.TransformBounds(new Rect(-.85*270,bottom?-48:0,270,48));
            Check(border.RenderTransformOrigin.Y==(bottom?1:0)&&a.Top>=(bottom?-48:0)&&a.Bottom<=(bottom?0:48),
                "unclipped first frame "+(bottom?"bottom":"top"));
            Pump(240);
            Check(transform.Value.IsIdentity,"final frame settles at full scale");
        }
    }
    static void Lifecycle(){
        var owner=Host(380,30);
        var fake=new Forms.Form{StartPosition=Forms.FormStartPosition.Manual,FormBorderStyle=Forms.FormBorderStyle.None,
            ShowInTaskbar=false,Width=260,Height=86,Left=68,Top=132};
        fake.Show();var h=fake.Handle;
        var slot=(SemaphoreSlim)Field(null,"captureSlot");
        slot.Wait();
        try{
            var r=Rect(h);int style=GetWindowLong(h,-20);
            var saved=BitmapSource.Create(r.Width,r.Height,96,96,PixelFormats.Pbgra32,null,new byte[4*r.Width*r.Height],r.Width*4);
            saved.Freeze();Put(null,"stored",saved);Put(null,"storedKey",Call(null,"Key",h,r.Size));
            using(var g=Glass(owner)){
                Call(g,"Preview",h);
                var popup=(Window)Field(g,"window");
                Check(((Image)Field(g,"art")).Source==saved,"cached visual used for matching size");
                Check((bool)Call(null,"Suppress",h),"synthetic input surface masked");
                Call(g,"Start",h,r);Pump(290);
                Check(popup.IsVisible&&((Border)Field(g,"frame")).Opacity==1,"first paint visible");
                fake.Height+=60;fake.Width+=35;Pump(40);
                var grown=Rect(h);
                Check(!(bool)Call(null,"Matches",h,r)&&(bool)Call(null,"Matches",h,grown),"same-origin size change invalidates old read");
                var version=(int)Field(g,"layoutVersion");
                Call(g,"UpdateBounds",h,grown);
                Check(((Image)Field(g,"art")).Source==null,"old bitmap never stretched across new row");
                Call(g,"UpdateBounds",h,r);Call(g,"UpdateBounds",h,grown);Pump(45);
                Check((int)Field(g,"layoutVersion")==version+3&&Rect(new WindowInteropHelper(popup).Handle)==grown,
                    "grow, shrink and grow again track exact native bounds");
                Pump(850);
                Check(!popup.IsVisible&&GetWindowLong(h,-20)==style,"blocked worker restores Explorer input and original style");
            }
            fake.Width=260;fake.Height=86;Pump(30);
            using(var g=Glass(owner)){
                Call(g,"Preview",h);Call(null,"Suppress",h);Call(g,"Start",h,Rect(h));
                Check(((Image)Field(g,"art")).Source==saved,"same-sized preview restored from cache");
                Pump(1130);
                Check(!((Window)Field(g,"window")).IsVisible&&GetWindowLong(h,-20)==style,"cached preview cannot trap clicks on timeout");
            }
            for(int i=0;i<5;i++){
                using(var g=Glass(owner)){
                    Call(g,"Preview",h);Call(g,"Retract");Call(g,"FinishClosing");Pump(55);
                    Check(!((Window)Field(g,"window")).IsVisible,"rapid dismiss cannot reopen "+i);
                }
            }
        }finally{slot.Release();Call(null,"Restore",h);fake.Close();owner.Close();}
    }
    static IntPtr Fixture(string name,int width=86,IntPtr parent=default(IntPtr)){
        var module=GetModuleHandle(null);
        var cls=new WindowClass{Name=name,Instance=module,Proc=GetProcAddress(GetModuleHandle("user32.dll"),"DefWindowProcW")};
        if(RegisterClass(ref cls)==0)throw new Exception("Cannot register "+name);
        var h=CreateWindowEx(0,name,"Tray test",parent==IntPtr.Zero?0x90000000u:0x50000000u,0,0,width,64,parent,IntPtr.Zero,module,IntPtr.Zero);
        if(h==IntPtr.Zero)throw new Exception("Cannot create "+name);
        return h;
    }
    sealed class PaintedTray : Forms.NativeWindow {
        internal int prints;
        protected override void WndProc(ref Forms.Message m){
            if(m.Msg==0x2B){ // WM_DRAWITEM, DRAWITEMSTRUCT.hDC
                using(var g=Drawing.Graphics.FromHdc(Marshal.ReadIntPtr(m.LParam,IntPtr.Size==8?32:24))){
                    g.Clear(Drawing.Color.Black);
                    g.FillRectangle(Drawing.Brushes.White,12,12,16,16);
                }
                prints++;m.Result=new IntPtr(1);return;
            }
            base.WndProc(ref m);
        }
    }
    sealed class SyntheticTaskbar : Forms.NativeWindow {
        internal int clicks;
        internal IntPtr target;
        protected override void WndProc(ref Forms.Message m){
            if(m.Msg==0x111&&m.LParam!=IntPtr.Zero){ // WM_COMMAND
                clicks++;ShowWindow(target,8);m.Result=IntPtr.Zero;return;
            }
            base.WndProc(ref m);
        }
    }
    static void Open(Type shell,IntPtr bar,IntPtr h){
        ShowWindow(h,0);
        var content=shell.GetMethod("TrayContentHost",All);
        Check((IntPtr)content.Invoke(null,new object[]{bar})==bar,"classic taskbar keeps root query");
        var bridge=Fixture("Windows.UI.Composition.DesktopWindowContentBridge",86,bar);
        try{
            ShowWindow(bar,0);
            Check((IntPtr)content.Invoke(null,new object[]{bar})==bridge,"hidden Win11 taskbar uses its content bridge");
        }finally{DestroyWindow(bridge);ShowWindow(bar,8);}
        Check((IntPtr)content.Invoke(null,new object[]{bar})==bar,"discard destroyed taskbar content bridge");
        var notify=Fixture("TrayNotifyWnd",86,bar);
        var input=new SyntheticTaskbar{target=h};input.AssignHandle(notify);
        try{
            var button=CreateWindowEx(0,"Button","显示隐藏的图标",0x50000000,10,10,44,44,notify,IntPtr.Zero,GetModuleHandle(null),IntPtr.Zero);
            Check(button!=IntPtr.Zero,"taskbar chevron fixture");
            var invoke=shell.GetMethod("SetNativeTray",All);
            var result=Task.Run(()=>(bool)invoke.Invoke(null,new object[]{true}));
            for(int i=0;i<100&&(!result.IsCompleted||input.clicks==0);i++)Pump(25);
            Check(result.IsCompleted&&result.Result&&input.clicks==1,"taskbar-only query opens hidden tray exactly once");
            Check((bool)invoke.Invoke(null,new object[]{true})&&input.clicks==1,"visible tray is never toggled off by a late open");
            var stale=Fixture("TopLevelWindowForOverflowXamlIsland",2);
            try{
                Check((IntPtr)shell.GetMethod("TrayHandle",All).Invoke(null,null)==h,"valid replacement wins over an undersized XAML host");
            }finally{DestroyWindow(stale);}
        }finally{input.ReleaseHandle();}
    }
    static void Worker(string file){
        var shell=tray.Assembly.GetType("ShellBars",true);
        var identify=shell.GetMethod("ChevronIdentity",All);
        Func<string,string,string,bool> matches=(id,cls,name)=>(bool)identify.Invoke(null,new object[]{id,cls,name});
        Check(matches("SystemTray.ChevronButton","","")&&matches("SystemTrayIcon","SystemTray.ChevronIcon","")&&
            matches("","","显示隐藏的图标")&&matches("","","Show hidden icons")&&matches("","","顯示隱藏的圖示")&&
            !matches("NotifyItemIcon","SystemTray.NormalButton","隐藏窗口"),"localized chevrons and unrelated controls");
        var bar=Fixture("Shell_TrayWnd");var h=Fixture("NotifyIconOverflowWindow");
        var painted=new PaintedTray();painted.AssignHandle(h);
        try{
            var button=CreateWindowEx(0,"Button","Icon",0x5000000B,12,12,40,40,h,IntPtr.Zero,GetModuleHandle(null),IntPtr.Zero);
            Check(button!=IntPtr.Zero&&(IntPtr)shell.GetMethod("TrayHandle",All).Invoke(null,null)==h,"visible shell fixture selected");
            Open(shell,bar,h);
            var info=new ProcessStartInfo(file,"--tray-read"){UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true};
            using(var p=Process.Start(info)){
                var writer=new BinaryWriter(p.StandardInput.BaseStream);
                var rect=Rect(bar);
                writer.Write(bar.ToInt64());writer.Write(rect.X);writer.Write(rect.Y);writer.Write(rect.Width);writer.Write(rect.Height);writer.Flush();
                Check(p.WaitForExit(2500)&&p.ExitCode==2,"reader rejects non-overflow target");
            }
            using(var p=Process.Start(info)){
                Check(p.WaitForExit(7600)&&p.ExitCode==3,"reader self-terminates on abandoned pipe");
            }
            var slot=(SemaphoreSlim)Field(null,"readerSlot");
            if(!slot.Wait(0))throw new Exception("Reader slot busy");
            using(var reader=(IDisposable)Activator.CreateInstance(tray.GetNestedType("CaptureReader",All),true)){
                var bounds=Rect(h);
                for(int i=0;i<2;i++){
                    var capture=Task.Run(()=>Call(reader,"Capture",h,bounds));
                    for(int t=0;t<100&&!capture.IsCompleted;t++)Pump(30);
                    Check(capture.IsCompleted&&capture.Result!=null&&painted.prints>i,"WinExe pipe returned icon grid "+i);
                    var image=(BitmapSource)Field(capture.Result,"Image");
                    Check(image.IsFrozen&&image.PixelWidth==bounds.Width&&image.PixelHeight==bounds.Height,"isolated bitmap can cross dispatchers");
                }
            }
            Check(slot.CurrentCount==1,"reader releases slot on disposal");
            var owner=Host(380,30);var local=(SemaphoreSlim)Field(null,"captureSlot");
            Check(local.Wait(0),"simulate one stuck local capture");
            int style=GetWindowLong(h,-20);
            try{
                using(var g=Glass(owner)){
                    Call(g,"Preview",h);Call(null,"Suppress",h);Call(g,"Start",h,Rect(h));
                    for(int i=0;i<55&&(bool)Field(g,"first");i++)Pump(20);
                    Check(!(bool)Field(g,"first")&&slot.CurrentCount==0&&local.CurrentCount==0,
                        "second open paints live icons while previous capture is blocked");
                    var pid=((Process)Field(Field(g,"reader"),"child")).Id;
                    using(var child=Process.GetProcessById(pid)){
                        Call(g,"ReleaseNative");Call(g,"Retract");
                        Check(child.WaitForExit(1500)&&slot.CurrentCount==1&&GetWindowLong(h,-20)==style,
                            "closing glass terminates reader and restores native style");
                    }
                }
                using(var g=Glass(owner)){
                    Call(g,"Preview",h);Call(null,"Suppress",h);Call(g,"Start",h,Rect(h));
                    for(int i=0;i<40&&slot.CurrentCount!=0;i++)Pump(8);
                    Check(slot.CurrentCount==0,"reopen starts a fresh reader");
                }
                for(int i=0;i<60&&slot.CurrentCount==0;i++)Pump(20);
                Check(slot.CurrentCount==1&&GetWindowLong(h,-20)==style,"cancelled read releases mask and reader");
            }finally{local.Release();Call(null,"Restore",h);owner.Close();}
        }finally{painted.ReleaseHandle();DestroyWindow(h);DestroyWindow(bar);}
    }
    static void Run(string file){
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(app.Dispatcher));
        tray=Assembly.LoadFrom(file).GetType("TrayGlass",true);
        Put(null,"store",Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"fixture.png"));
        try{Frames();Lifecycle();Worker(file);}finally{app.Shutdown();}
    }
    [STAThread] static int Main(string[] args){
        try{
            if(args.Length==2&&args[1]=="--private"){Run(args[0]);return 0;}
            string name="ChinoTray"+Guid.NewGuid().ToString("N");
            var desk=CreateDesktop(name,IntPtr.Zero,IntPtr.Zero,0,0x1ff,IntPtr.Zero);
            Check(desk!=IntPtr.Zero,"private tray desktop");
            try{
                string exe=Assembly.GetExecutingAssembly().Location;
                var cmd=new System.Text.StringBuilder("\""+exe+"\" \""+args[0]+"\" --private");
                var start=new Startup{Size=Marshal.SizeOf(typeof(Startup)),Desktop=name};
                Handles child;
                Check(CreateProcess(exe,cmd,IntPtr.Zero,IntPtr.Zero,true,0,IntPtr.Zero,null,ref start,out child),"launch isolated tray probe");
                try{
                    if(WaitForSingleObject(child.Process,35000)!=0)throw new TimeoutException();
                    int status;if(!GetExitCodeProcess(child.Process,out status))return 1;
                    return status;
                }finally{CloseHandle(child.Thread);CloseHandle(child.Process);}
            }finally{CloseDesktop(desk);}
        }catch(Exception failure){Console.WriteLine(failure);return 1;}
    }
}
