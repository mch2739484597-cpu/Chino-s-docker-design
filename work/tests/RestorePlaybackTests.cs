using System;
using System.Drawing;
using System.Diagnostics;
using System.Collections.Generic;
using System.Reflection;
using System.Windows.Forms;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

// Interactive smoke test: use only this process's synthetic shelf and window.
// Do not manipulate the user's applications or persist any captured pixels.
internal static class RestorePlaybackTests {
    const BindingFlags Instance=BindingFlags.Instance|BindingFlags.NonPublic;
    const BindingFlags Static=BindingFlags.Static|BindingFlags.NonPublic;
    [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr window,out Rectangle rect);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr w,int command);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr w);
    [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr w);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr w);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern IntPtr FindWindow(string cls,string title);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr w,out int process);
    static readonly int pid=Process.GetCurrentProcess().Id;
    static bool Visible(string cls,string name){
        int process;
        var w=FindWindow(cls,name);
        return w!=IntPtr.Zero&&GetWindowThreadProcessId(w,out process)!=0&&process==pid&&IsWindowVisible(w);
    }
    sealed class TestClient : Form {
        internal bool ForcePreview;
        internal bool Loading;
        internal int Painted;
        protected override void OnPaintBackground(PaintEventArgs e){
            if(ClientSize.Width<1||ClientSize.Height<1)return;
            if(Loading){e.Graphics.Clear(Color.White);return;}
            using(var fill=new System.Drawing.Drawing2D.LinearGradientBrush(ClientRectangle,Color.FromArgb(194,40,105),Color.FromArgb(194,192,105),25f))
                e.Graphics.FillRectangle(fill,ClientRectangle);
            e.Graphics.DrawString("Chino Dock   /   Restore test",SystemFonts.CaptionFont,Brushes.White,60,60);
            Painted++;
        }
    }
    // During a true partial expansion only the central sample is inside.
    static bool InGradient(Color c){return Math.Abs(c.R-194)<10&&Math.Abs(c.B-105)<10;}
    static bool Partial(Rectangle screen){
        using(var row=new Bitmap(screen.Width/2,1))
        using(var g=Graphics.FromImage(row)){
            g.CopyFromScreen(screen.Left,screen.Top+screen.Height*7/10,0,0,row.Size);
            int count=0;
            for(int i=0;i<40;i++)if(InGradient(row.GetPixel(i*row.Width/40,0)))count++;
            return count>=3&&count<=33;
        }
    }
    static void Check(bool ok,string message){if(!ok)throw new Exception(message);}
    static async Task FirstOpen(Assembly assembly,Form dock,Form backdrop,Screen monitor,Screen source){
        var type=assembly.GetType("LaunchTransition",true);
        var screen=monitor.WorkingArea;
        backdrop.Bounds=screen;
        backdrop.Activate();
        dock.SetBounds(source.Bounds.Left+source.Bounds.Width/2-110,source.Bounds.Bottom-96,220,70);
        dock.Activate();
        await Task.Delay(340);
        var origin=new Point(dock.Left+dock.Width/2,dock.Top+dock.Height/2);
        using(var client=new TestClient{StartPosition=FormStartPosition.Manual,Text="Chino startup fixture",ShowInTaskbar=false,Loading=true})
        using(var stage=(IDisposable)Activator.CreateInstance(type,Instance,null,new object[]{
            "fixture",origin,new HashSet<IntPtr>(),(Func<IntPtr,bool>)(w=>false),false,true},null)){
            client.Bounds=Rectangle.Inflate(screen,-screen.Width/20,-screen.Height/20);
            type.GetMethod("CoverLaunch",Instance).Invoke(stage,new object[]{IntPtr.Zero,client.Bounds,dock.Handle});
            var cover=(Rectangle)type.GetField("backdropBounds",Instance).GetValue(stage);
            Check(cover==monitor.Bounds,"Backdrop spans other monitors: "+cover);
            client.Show();client.Activate();client.Refresh();
            Check(Screen.FromHandle(client.Handle).DeviceName==monitor.DeviceName,"Test window was created on a different screen");
            int calls=0,flashes=0,frames=0;
            var watch=Stopwatch.StartNew();
            var play=(Task)type.GetMethod("Expand",Instance).Invoke(stage,new object[]{client.Handle,
                (Func<bool>)(()=>true),(Action)(()=>{calls++;client.Activate();}),850,null});
            long first=-1,last=-1;
            while(!play.IsCompleted&&watch.ElapsedMilliseconds<5500){
                if(client.Loading&&watch.ElapsedMilliseconds>=300){
                    client.Loading=false;client.Refresh();
                }
                if(client.Loading&&WhiteFrame(screen))flashes++;
                if(Visible("LumaGenieSurface","Luma 窗口展开")){
                    if(first<0){
                        first=watch.ElapsedMilliseconds;
                        var surface=FindWindow("LumaGenieSurface","Luma 窗口展开");
                        Rectangle r;
                        Check(GetWindowRect(surface,out r)&&r.Width-r.X<=screen.Width+16&&
                            Screen.FromHandle(surface).DeviceName==monitor.DeviceName,"Wrong animation monitor or giant texture");
                        Check(!client.Loading&&client.Painted>0,"Blank startup frame");
                    }
                    last=watch.ElapsedMilliseconds;frames++;
                }
                await Task.Delay(8);
            }
            Check(play.IsCompleted,"Stuck first launch");
            await play;
            Console.WriteLine("Launch {0} -> {1}, first={2}, held={3}, samples={4}, blank={5}, calls={6}",
                source.DeviceName,monitor.DeviceName,first,last-first,frames,flashes,calls);
            Check(first>=300&&last-first>180&&flashes==0&&calls==1,"Startup handoff failed");
            Check(!Visible(null,"Luma transition")&&!Visible("LumaGenieSurface","Luma 窗口展开"),"Stray startup surface");
            Check(GetForegroundWindow()==client.Handle,"Startup focus lost");
        }
    }
    static async Task Run(Assembly assembly,Form dock,TestClient client,Form backdrop,string mode){
        var motion=assembly.GetType("WindowSwitchAnimation",true);
        var renderer=assembly.GetType("MinimizeEffect",true);
        renderer.GetMethod("Warm",Static).Invoke(null,null);
        var ready=renderer.GetProperty("Ready",Static);
        for(int i=0;i<100&&!(bool)ready.GetValue(null,null);i++)await Task.Delay(30);
        Check((bool)ready.GetValue(null,null),"Renderer unavailable");
        if(mode=="launch"){
            foreach(var target in Screen.AllScreens)await FirstOpen(assembly,dock,backdrop,target,Screen.PrimaryScreen);
            foreach(var source in Screen.AllScreens)if(!source.Primary)await FirstOpen(assembly,dock,backdrop,Screen.PrimaryScreen,source);
            Console.WriteLine("PASS delayed startup on all present displays, cross-monitor anchor, activation and cleanup");
            return;
        }
        bool coldOnly=mode=="cold";
        client.Show();
        client.WindowState=FormWindowState.Maximized;
        await Task.Delay(350);
        var h=client.Handle;
        var origin=new Point(dock.Left+dock.Width/2,dock.Top+dock.Height/2);
        foreach(int delay in coldOnly?new[]{-380,-260}:new[]{0,100,740,0,320,0,5,545,-380,-260}){
            client.ForcePreview=delay==5||delay==545;
            client.Loading=delay<0;
            if(client.Loading)client.Refresh();
            renderer.GetField("warming",Static).SetValue(null,client.ForcePreview?1:0);
            renderer.GetField("ready",Static).SetValue(null,!client.ForcePreview);
            dock.Activate();
            ShowWindow(h,7);
            await Task.Delay(300);
            Console.WriteLine("Before restore, iconic={0} shelf-front={1} client-front={2}",IsIconic(h),GetForegroundWindow()==dock.Handle,GetForegroundWindow()==h);
            Check(IsIconic(h),"Test window did not minimize");
            int initialPaints=client.Painted;
            int calls=0;
            var watch=Stopwatch.StartNew();
            long first=-1,last=-1;
            int partialFrames=0,previewTicks=0,flashes=0;
            bool early=false;
            Task activate=null;
            Action request=()=>{
                calls++;
                activate=Restore(client,delay);
            };
            using(var effect=(IDisposable)Activator.CreateInstance(motion,Instance,null,new object[]{h,(Func<bool>)(()=>true)},null)){
                var play=(Task)motion.GetMethod("Play",Instance).Invoke(effect,new object[]{origin,dock.Handle,null,request,null});
                while(!play.IsCompleted&&watch.ElapsedMilliseconds<5000){
                    if(Visible(null,"Luma transition"))previewTicks++;
                    if(client.Loading&&!IsIconic(h)&&WhiteFrame(Screen.PrimaryScreen.WorkingArea))flashes++;
                    if(!IsIconic(h)&&Partial(Screen.PrimaryScreen.WorkingArea)){
                        partialFrames++;
                        if(!IsZoomed(h)||client.Painted<=initialPaints)early=true;
                    }
                    if(Visible("LumaGenieSurface","Luma 窗口展开")){
                        if(first<0)first=watch.ElapsedMilliseconds;
                        last=watch.ElapsedMilliseconds;
                        if(!IsZoomed(h)||IsIconic(h))early=true;
                    }
                    await Task.Delay(7);
                }
                Check(play.IsCompleted,"stuck restore");
                await play;
                Check(calls==1,"duplicate activation");
                await activate;
            }
            Console.WriteLine("{0} bit, delay={1}, first={2}, visible={3}, total={4}, zoom={5}, front={6}, early={7}",
                IntPtr.Size*8,delay,first,last-first,watch.ElapsedMilliseconds,IsZoomed(h),GetForegroundWindow()==h,early);
            Console.WriteLine("preview samples="+previewTicks+" partial frames={0} force-preview={1} blank frames={2}",partialFrames,client.ForcePreview,flashes);
            Check(flashes==0,"Blank client visible before its first paint");
            Check(!early&&partialFrames>=2,"Missing intermediate pixels or presented before the client painted");
            if(delay<0)Check(first>=-delay,"Stale expansion frame used before the first content paint");
            if(client.ForcePreview)Check(first<0&&previewTicks>0,"Live fallback was not exercised");
            else Check(first>=delay&&last-first>180,"Missed or truncated GPU animation");
            Check(!Visible(null,"Luma transition")&&!Visible("LumaGenieSurface","Luma 窗口展开"),"Leftover visual surface");
            Check(IsZoomed(h)&&GetForegroundWindow()==h,"Wrong final placement or foreground");
        }
        Console.WriteLine(coldOnly?"PASS two cold paints":"PASS 10/10 live restores including two forced thumbnail fallbacks and two delayed paints");
    }
    static async Task Restore(TestClient client,int delay){
        if(delay>0)await Task.Delay(delay);
        ShowWindow(client.Handle,9);
        client.Activate();
        if(delay<0){client.Refresh();await Task.Delay(-delay);client.Loading=false;client.Refresh();}
    }
    static bool WhiteFrame(Rectangle screen){
        using(var row=new Bitmap(5,1))using(var g=Graphics.FromImage(row)){
            for(int i=0;i<5;i++){
                g.CopyFromScreen(screen.Left+screen.Width*(i+1)/6,screen.Top+screen.Height/2,i,0,new Size(1,1));
                var c=row.GetPixel(i,0);
                if(c.R<253||c.G<253||c.B<253)return false;
            }
            return true;
        }
    }
    [STAThread] static int Main(string[] args){
        SetProcessDPIAware();
        int code=1;
        using(var backdrop=new Form{FormBorderStyle=FormBorderStyle.None,BackColor=Color.FromArgb(33,42,69),ShowInTaskbar=false,StartPosition=FormStartPosition.Manual})
        using(var client=new TestClient{Text="Dock restore test",BackColor=Color.FromArgb(194,40,105),StartPosition=FormStartPosition.Manual})
        using(var dock=new Form{Text="Test shelf",TopMost=true,StartPosition=FormStartPosition.Manual,ShowInTaskbar=false}){
            var screen=Screen.PrimaryScreen.WorkingArea;
            backdrop.Bounds=screen;
            backdrop.Show();
            client.Bounds=Rectangle.Inflate(screen,-80,-80);
            dock.SetBounds(screen.Left+screen.Width/2-110,screen.Bottom-96,220,70);
            dock.Shown+=async (s,e)=>{
                try{await Run(Assembly.LoadFrom(args[0]),dock,client,backdrop,args.Length>1?args[1]:"all");code=0;}
                catch(Exception error){Console.Error.WriteLine(error);}
                finally{dock.Close();}
            };
            Application.Run(dock);
        }
        return code;
    }
}
