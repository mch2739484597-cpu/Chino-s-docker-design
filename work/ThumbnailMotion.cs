using System;
using System.Diagnostics;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Threading;

// Fallback for live windows whose client cannot be captured as a full bitmap.
// All coordinates are physical pixels relative to the transition surface.
internal static class ThumbnailMotion {
    const double DurationMs=360,MaxStepMs=40;
    static double Smooth(double t){
        t=Math.Max(0,Math.Min(1,t));
        return t*t*(3-2*t);
    }
    internal static Rectangle Placement(Rectangle target,Point icon,double progress,out byte alpha){
        // A single scale factor keeps the live surface in proportion. Round
        // only once at the DWM boundary, including on negative-origin displays.
        double scale=Smooth(progress);
        alpha=(byte)Math.Round(255*Smooth(progress/.22));
        return new Rectangle(
            (int)Math.Round(icon.X+(target.Left-icon.X)*scale),
            (int)Math.Round(icon.Y+(target.Top-icon.Y)*scale),
            Math.Max(1,(int)Math.Round(target.Width*scale)),
            Math.Max(1,(int)Math.Round(target.Height*scale)));
    }
    internal static async Task<bool> Play(Rectangle target,Point icon,Func<bool> current,Func<Rectangle,byte,bool> draw){
        if(target.Width<=0||target.Height<=0||!current())return false;
        var done=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var clock=new Stopwatch();
        // WPF can suspend Rendering for an occluded or hidden Dock.
        var fallback=new DispatcherTimer(DispatcherPriority.Render){Interval=TimeSpan.FromMilliseconds(12)};
        double previous=0,elapsed=0;
        EventHandler advance=(sender,args)=>{
            if(done.Task.IsCompleted)return;
            try{
                if(!current()){done.TrySetResult(false);return;}
                // Scheduling the first tick can take longer than the entire
                // expansion. Only start timing once DWM accepts the icon frame.
                if(clock.IsRunning){
                    double now=clock.Elapsed.TotalMilliseconds;
                    double step=now-previous;
                    if(step<4&&elapsed+step<DurationMs)return;
                    previous=now;
                    elapsed+=Math.Min(step,MaxStepMs);
                }
                double progress=elapsed/DurationMs;
                byte alpha;
                var bounds=Placement(target,icon,progress,out alpha);
                if(!draw(bounds,alpha))done.TrySetResult(false);
                else if(progress>=1)done.TrySetResult(true);
                else {if(!clock.IsRunning)clock.Start();fallback.Stop();fallback.Start();}
            }catch(Exception error){done.TrySetException(error);}
        };
        try{
            fallback.Tick+=advance;
            CompositionTarget.Rendering+=advance;
            fallback.Start();
            return await done.Task;
        }finally{
            CompositionTarget.Rendering-=advance;
            fallback.Stop();fallback.Tick-=advance;
        }
    }
}
