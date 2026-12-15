using System;
using System.Diagnostics;
using System.Drawing;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Windows.Threading;

// The selected HWND owns input throughout. Only the two visual layers belong to the Dock.
internal sealed class WindowSwitchAnimation : IDisposable {
    // This is a fail-open limit for a stuck restore, not the animation duration.
    internal const int RestoreBudgetMs=2200;
    const int SwitchBudgetMs=1100;
    static readonly HashSet<IntPtr> captures=new HashSet<IntPtr>();
    readonly uint targetThread;
    readonly int targetProcess;
    readonly Dispatcher ui=Dispatcher.CurrentDispatcher;
    readonly IntPtr target,original;
    readonly Func<bool> selected;
    readonly TaskCompletionSource<bool> foreground=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
    TransitionSurface background;
    MinimizeEffect effect;
    bool stopped,sawTarget,waitingForRestore,requestedPaint;

    internal WindowSwitchAnimation(IntPtr target,Func<bool> selected){
        this.target=target;this.selected=selected;original=Desktop.GetForegroundWindow();
        targetThread=Desktop.GetWindowThreadProcessId(target,out targetProcess);
    }
    bool Selected(){
        int pid;
        return !stopped&&selected()&&targetThread!=0&&Desktop.GetWindowThreadProcessId(target,out pid)==targetThread&&pid==targetProcess;
    }
    bool Current(){
        return Selected()&&Desktop.GetForegroundWindow()==target&&
            Desktop.IsWindowVisible(target)&&!Desktop.IsIconic(target)&&WindowFrame.Allowed(target);
    }
    internal void ForegroundChanged(){
        var front=Desktop.GetForegroundWindow();
        if(front==target){sawTarget=true;foreground.TrySetResult(true);}
        else if(front==IntPtr.Zero&&waitingForRestore)return;
        else if(sawTarget||(front!=original&&front!=IntPtr.Zero))Dispose();
    }
    internal static bool HasExposedArea(IntPtr window){
        if(!Desktop.IsWindowVisible(window)||Desktop.IsIconic(window))return false;
        var bounds=WindowFrame.DisplayBounds(window);
        bounds.Intersect(Screen.FromHandle(window).Bounds);
        if(bounds.IsEmpty||bounds.Width<=0||bounds.Height<=0)return false;
        // The centre can be covered by a small pinned utility. Sample the
        // window itself, not the pointer (which is still over the Dock).
        for(int y=1;y<=5;y+=2){
            for(int x=1;x<=5;x+=2){
                var point=new Point(bounds.Left+bounds.Width*x/6,bounds.Top+bounds.Height*y/6);
                if(WindowFrame.VisibleRootAt(point)==window)return true;
            }
        }
        return false;
    }
    bool Exposed(){
        int cloaked;
        return Current()&&(Desktop.DwmGetWindowAttribute(target,14,out cloaked,4)!=0||cloaked==0)&&HasExposedArea(target);
    }
    async Task<Rectangle> WaitForVisibleSelection(Stopwatch clock,bool restoring,bool expectMaximized){
        var previous=Rectangle.Empty;
        long stableSince=0;
        while(Selected()){
            ForegroundChanged();
            if(stopped)break;
            var bounds=Exposed()?WindowFrame.DisplayBounds(target):Rectangle.Empty;
            if(bounds.Width>0&&bounds.Height>0){
                // Some clients expose an intermediate restored rect before
                // committing their maximized placement. Do not clip to that rect.
                if(restoring&&!requestedPaint){WindowFrame.RequestRestorePaint(target);requestedPaint=true;}
                if(previous!=bounds)stableSince=clock.ElapsedMilliseconds;
                long stable=clock.ElapsedMilliseconds-stableSince;
                bool maximizing=expectMaximized&&(Desktop.GetWindowLong(target,-16)&0x1000000)==0;
                if(stable>=(maximizing?160:restoring?32:12))return bounds;
            }
            previous=bounds;
            int remaining=(restoring?RestoreBudgetMs:SwitchBudgetMs)-(int)clock.ElapsedMilliseconds;
            if(remaining<=0)break;
            var poll=Task.Delay(Math.Min(restoring?16:12,remaining));
            if(sawTarget)await poll;
            else await Task.WhenAny(foreground.Task,poll);
        }
        return Rectangle.Empty;
    }
    static bool FullFrame(WindowFrame frame,IntPtr h){
        return frame!=null&&frame.Texture==frame.Bounds.Size&&frame.Valid(h)&&frame.HasCurrentBounds(h)&&frame.SameDisplayLayout(h);
    }
    async Task<WindowFrame> CurrentFrame(WindowFrame cached,int budgetMs,bool restoring){
        if(FullFrame(cached,target)&&unchecked((uint)(Environment.TickCount-cached.CapturedAt))<650)return cached;
        var clock=Stopwatch.StartNew();
        // A client repaint can be slow or blank immediately after SW_RESTORE.
        // Never queue repeated PrintWindow calls behind a hung window.
        for(int i=0;i<(restoring?8:5)&&Current();i++){
            if(i!=0)await Task.Delay(Math.Min(105,20*i));
            int left=budgetMs-(int)clock.ElapsedMilliseconds;
            if(left<=0||!Current())break;
            lock(captures){
                if(captures.Count>=2||!captures.Add(target))continue;
            }
            var h=target;
            var capture=Task.Run(()=>{
                try{return WindowFrame.Capture(h,null,true,true);}
                catch(Exception e){Debug.WriteLine(e);return null;}
                finally{lock(captures)captures.Remove(h);}
            });
            if(await Task.WhenAny(capture,Task.Delay(Math.Min(225,left)))!=capture)break;
            var result=await capture;
            if(FullFrame(result,h))return result;
        }
        return null;
    }
    void Clip(Rectangle bounds,Rectangle screen,Point origin){
        var clip=Rectangle.Union(bounds,new Rectangle(origin,new Size(1,1)));
        clip.Inflate(12,12);clip.Offset(-screen.Left,-screen.Top);
        using(var region=new Region(clip))background.Clip(region);
    }
    internal async Task Play(Point origin,IntPtr dock,WindowFrame cached,Action activate,Action suppressNativeRestore=null){
        Rectangle screen=Rectangle.Empty;
        bool restoring=Desktop.IsIconic(target)||!Desktop.IsWindowVisible(target);
        waitingForRestore=true;
        int budgetMs=restoring?RestoreBudgetMs:SwitchBudgetMs;
        bool coveredEarly=restoring;
        bool expectMaximized=false;
        var clock=new Stopwatch();
        string outcome="native";
        try{
            try{
                if(Selected()&&DockSettings.AnimationsEnabled&&!FullscreenSession.UseNativeSwitch(target)&&
                    WindowFrame.Allowed(target)&&(original==IntPtr.Zero||WindowFrame.Allowed(original))){
                    expectMaximized=restoring&&WindowFrame.RestoresMaximized(target);
                    screen=Screen.FromHandle(target).Bounds;
                    if(!screen.Contains(origin))origin=new Point(screen.Left+screen.Width/2,screen.Bottom-4);
                    // Cover before activation also when an opaque front window
                    // hides the entire target. Keep exposed windows interactive.
                    if(!restoring&&original!=IntPtr.Zero&&original!=target)
                        coveredEarly=HasExposedArea(original)&&!HasExposedArea(target);
                    background=TransitionSurface.CaptureDockScene(screen,dock,coveredEarly);
                    if(restoring&&MinimizeEffect.Ready&&suppressNativeRestore!=null)suppressNativeRestore();
                }
            }finally{clock.Start();activate();} // Once, synchronously, even if capture fails.
            if(background==null)return;
            if(!MinimizeEffect.Ready)MinimizeEffect.Warm();
            bool triedGpu=false;
            long nextCaptureMs=0,firstPreviewMs=-1;
            int previewAttempts=0;
            var placement=Rectangle.Empty;
            outcome="waiting";
            do{
                if(placement.IsEmpty||!Exposed()||WindowFrame.DisplayBounds(target)!=placement)
                    placement=await WaitForVisibleSelection(clock,restoring,expectMaximized);
                if(placement.IsEmpty||!Selected())return;
                if(!coveredEarly){
                    if(!background.ShowAfter(dock))return;
                    coveredEarly=true;
                }
                var bounds=Rectangle.Intersect(placement,screen);
                if(bounds.Width<=0||bounds.Height<=0||Screen.FromHandle(target).Bounds!=screen){outcome="display-changed";return;}
                int remaining=budgetMs-(int)clock.ElapsedMilliseconds;
                WindowFrame frame=null;
                // Even the live fallback needs a painted client. Request a
                // client frame while the renderer is still warming up.
                if(!triedGpu&&clock.ElapsedMilliseconds>=nextCaptureMs&&
                   (firstPreviewMs<0||remaining>170&&clock.ElapsedMilliseconds-firstPreviewMs<350)){
                    int captureLimit=firstPreviewMs<0?(restoring?620:400):90;
                    frame=await CurrentFrame(cached,Math.Min(captureLimit,remaining),restoring);
                    nextCaptureMs=clock.ElapsedMilliseconds+300;
                }
                if(!Selected())return;
                if(!Exposed()||WindowFrame.DisplayBounds(target)!=placement){placement=Rectangle.Empty;nextCaptureMs=0;continue;}
                if(frame!=null&&MinimizeEffect.Ready){
                    triedGpu=true;
                    Clip(bounds,screen,origin);
                    BeginMotion(restoring);
                    try{
                        effect=new MinimizeEffect(target,true);
                        await effect.Play(frame,origin,null,()=>{
                            if(!ui.HasShutdownStarted)ui.Invoke(DispatcherPriority.Send,new Action(DropBackground));
                        });
                    }catch(Exception e){Debug.WriteLine(e);}
                    if(background==null){outcome=stopped?"cancelled":"gpu";return;}
                    if(!Current())return;
                }
                // Only a submitted frame starts the motion watchdog. A missing
                // thumbnail or a rejected initial draw can still be retried.
                outcome="no-source";
                if(firstPreviewMs<0)firstPreviewMs=clock.ElapsedMilliseconds;
                // If DWM never registers a thumbnail, progressively uncover
                // the already restored client. Never replay a submitted frame.
                bool allowReveal=(previewAttempts>=8&&clock.ElapsedMilliseconds-firstPreviewMs>=350)||
                    clock.ElapsedMilliseconds>=budgetMs-60;
                previewAttempts++;
                bool started=await LaunchTransition.ExpandThumbnail(target,background,screen,origin,Current,null,
                    ()=>BeginMotion(restoring),allowReveal);
                if(started){outcome="live";return;}
                if(!Selected())return;
                await Task.Delay(16);
            }while(clock.ElapsedMilliseconds<budgetMs);
        }catch(Exception e){outcome=e.GetType().Name;Debug.WriteLine(e);}
        finally{
            RunLog.Event(restoring?"dock.restore":"dock.switch","result="+(stopped||!selected()?"cancelled":outcome)+" elapsedMs="+clock.ElapsedMilliseconds);
            Dispose();
        }
    }
    bool monitoring;
    void BeginMotion(bool restoring){
        waitingForRestore=false;
        if(monitoring)return;
        monitoring=true;
        MonitorSelection(restoring?2100:1400);
    }
    async void MonitorSelection(int timeoutMs){
        var clock=Stopwatch.StartNew();
        while(!stopped&&background!=null){
            await Task.Delay(24);
            if(!stopped&&background!=null&&(!Current()||clock.ElapsedMilliseconds>timeoutMs)){Dispose();return;}
        }
    }
    void DropBackground(){
        if(background!=null){background.Dispose();background=null;}
    }
    public void Dispose(){
        stopped=true;
        if(effect!=null){effect.Cancel();effect=null;}
        DropBackground();
    }
}
