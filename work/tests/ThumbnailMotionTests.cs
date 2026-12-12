using System;
using System.Diagnostics;
using System.Drawing;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;

// No windows, captures or input. The drawing callback takes the same
// destination and opacity as the one live DWM thumbnail in production.
internal static class ThumbnailMotionTests {
    static void Check(bool pass,string message){if(!pass)throw new Exception(message);}
    static void Geometry(Rectangle target,Point icon){
        byte previous=0;
        var before=Size.Empty;
        for(int i=-1;i<=361;i++){
            byte alpha;
            var rect=ThumbnailMotion.Placement(target,icon,i/360.0,out alpha);
            Check(rect.Width>0&&rect.Height>0,"non-positive surface");
            Check(alpha>=previous&&rect.Width>=before.Width&&rect.Height>=before.Height,"reversed animation");
            double sx=(double)rect.Width/target.Width,sy=(double)rect.Height/target.Height;
            Check(Math.Abs(sx-sy)<=1.0/target.Width+1.0/target.Height,"distorted aspect ratio");
            if(i<=0)Check(rect.Location==icon&&alpha==0,"incorrect start");
            if(i>=360)Check(rect==target&&alpha==255,"wrong final placement");
            before=rect.Size;previous=alpha;
        }
    }
    static async Task DelayedFrames(Rectangle target,Point icon){
        int frames=0,middle=0;
        bool complete=false;
        int previousWidth=0;
        var run=ThumbnailMotion.Play(target,icon,()=>true,(bounds,opacity)=>{
            if(frames==0)Check(bounds.Location==icon&&opacity==0,"late first callback skipped the Dock origin");
            Check(bounds.Width>=previousWidth&&bounds.Width-previousWidth<=target.Width*.18+1,
                "a dispatcher stall skipped the expansion");
            if(bounds.Width>target.Width*.2&&bounds.Width<target.Width*.8&&opacity>0)middle++;
            complete=bounds==target&&opacity==255;
            previousWidth=bounds.Width;
            // A busy client can also stall a later composition tick.
            if(++frames==3)Thread.Sleep(400);
            return true;
        });
        // Delay the first Rendering and fallback ticks past the nominal duration.
        Thread.Sleep(400);
        Check(await run&&middle>=3&&complete,"missing visible frames or incomplete expansion");
        Console.WriteLine("PASS delayed first tick and mid-animation stall, {0} intermediate frames",middle);
    }
    static async Task Exercise(){
        var target=new Rectangle(-101,17,2559,1600);
        var icon=new Point(1850,1560);
        Geometry(target,icon);
        Geometry(new Rectangle(0,0,3840,2160),new Point(20,2155));
        Geometry(new Rectangle(-3820,-1080,1080,1920),new Point(-2093,943));
        Geometry(new Rectangle(179,104,320,221),new Point(-1024,1079));
        int frames=0;byte alpha=0;
        var final=Rectangle.Empty;
        var elapsed=Stopwatch.StartNew();
        Func<Rectangle,byte,bool> paint=(r,a)=>{frames++;final=r;alpha=a;return true;};
        Check(await ThumbnailMotion.Play(target,icon,()=>true,paint),"incomplete animation");
        Check(frames>1&&final==target&&alpha==255,"missed final frame");
        Console.WriteLine("PASS {0}-bit, four geometries, {1} frame callbacks in {2} ms",IntPtr.Size*8,frames,elapsed.ElapsedMilliseconds);
        frames=0;
        Check(!await ThumbnailMotion.Play(target,icon,()=>frames<2,paint)&&frames==2,"cancellation");
        Check(!await ThumbnailMotion.Play(Rectangle.Empty,icon,()=>true,paint)&&frames==2,"empty rectangle");
        Check(!await ThumbnailMotion.Play(target,icon,()=>false,paint)&&frames==2,"stale selection");
        Check(!await ThumbnailMotion.Play(target,icon,()=>true,(r,a)=>{frames++;return false;}),"DWM rejection");
        bool caught=false;
        try{await ThumbnailMotion.Play(target,icon,()=>true,(r,a)=>{frames++;throw new InvalidOperationException();});}
        catch(InvalidOperationException){caught=true;}
        await Task.Delay(100);
        Check(caught&&frames==4,"lingering callbacks");
        Console.WriteLine("PASS cancellation, invalid target, rejected draw and listener cleanup");
        await DelayedFrames(target,icon);
    }
    [STAThread] static int Main(){
        try{
            var ui=Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(ui));
            var test=Exercise();
            var deadline=new DispatcherTimer{Interval=TimeSpan.FromSeconds(5)};
            deadline.Tick+=delegate{ui.BeginInvokeShutdown(DispatcherPriority.Normal);};
            deadline.Start();
            test.ContinueWith(t=>ui.BeginInvokeShutdown(DispatcherPriority.Normal));
            Dispatcher.Run();
            Check(test.IsCompleted,"timeout");
            test.GetAwaiter().GetResult();
            return 0;
        }catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
    }
}
