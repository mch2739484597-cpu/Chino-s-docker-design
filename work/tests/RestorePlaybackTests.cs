using System;
using System.Drawing;
using System.Diagnostics;
using System.Reflection;
using System.Windows.Forms;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

// Interactive smoke test: use only this process's synthetic shelf and window.
// Do not manipulate the user's applications or persist any captured pixels.
internal static class RestorePlaybackTests {
    const BindingFlags Instance=BindingFlags.Instance|BindingFlags.NonPublic;
    const BindingFlags Static=BindingFlags.Static|BindingFlags.NonPublic;
    [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr dpi);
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
        internal int Painted;
        protected override void OnPaintBackground(PaintEventArgs e){
            if(ClientSize.Width<1||ClientSize.Height<1)return;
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
    static async Task Run(Assembly assembly,Form dock,TestClient client){
        var motion=assembly.GetType("WindowSwitchAnimation",true);
        var renderer=assembly.GetType("MinimizeEffect",true);
        renderer.GetMethod("Warm",Static).Invoke(null,null);
        var ready=renderer.GetProperty("Ready",Static);
        for(int i=0;i<100&&!(bool)ready.GetValue(null,null);i++)await Task.Delay(30);
        Check((bool)ready.GetValue(null,null),"Renderer unavailable");
        client.Show();
        client.WindowState=FormWindowState.Maximized;
        await Task.Delay(350);
        var h=client.Handle;
        var origin=new Point(dock.Left+dock.Width/2,dock.Top+dock.Height/2);
        foreach(int delay in new[]{0,100,740,0,320,0,5,545}){
            client.ForcePreview=delay==5||delay==545;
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
            int partialFrames=0,previewTicks=0;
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
            Console.WriteLine("preview samples="+previewTicks+" partial frames={0} force-preview={1}",partialFrames,client.ForcePreview);
            Check(!early&&partialFrames>=2,"Missing intermediate pixels or presented before the client painted");
            if(client.ForcePreview)Check(first<0&&previewTicks>0,"Live fallback was not exercised");
            else Check(first>=delay&&last-first>180,"Missed or truncated GPU animation");
            Check(!Visible(null,"Luma transition")&&!Visible("LumaGenieSurface","Luma 窗口展开"),"Leftover visual surface");
            Check(IsZoomed(h)&&GetForegroundWindow()==h,"Wrong final placement or foreground");
        }
        Console.WriteLine("PASS 8/8 live restores including 2 forced thumbnail fallbacks");
    }
    static async Task Restore(Form client,int delay){
        if(delay>0)await Task.Delay(delay);
        ShowWindow(client.Handle,9);
        client.Activate();
    }
    [STAThread] static int Main(string[] args){
        SetThreadDpiAwarenessContext(new IntPtr(-4));
        int code=1;
        using(var client=new TestClient{Text="Dock restore test",BackColor=Color.FromArgb(194,40,105),StartPosition=FormStartPosition.Manual})
        using(var dock=new Form{Text="Test shelf",TopMost=true,StartPosition=FormStartPosition.Manual,ShowInTaskbar=false}){
            var screen=Screen.PrimaryScreen.WorkingArea;
            client.Bounds=Rectangle.Inflate(screen,-80,-80);
            dock.SetBounds(screen.Left+screen.Width/2-110,screen.Bottom-96,220,70);
            dock.Shown+=async (s,e)=>{
                try{await Run(Assembly.LoadFrom(args[0]),dock,client);code=0;}
                catch(Exception error){Console.Error.WriteLine(error);}
                finally{dock.Close();}
            };
            Application.Run(dock);
        }
        return code;
    }
}
