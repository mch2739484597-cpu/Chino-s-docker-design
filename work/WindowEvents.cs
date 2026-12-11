using System;
using System.Collections.Generic;
using System.Linq;
using System.Drawing;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;

internal sealed class WindowEvents : IDisposable {
    delegate void EventProc(IntPtr hook,uint evt,IntPtr hwnd,int obj,int child,uint thread,uint time);
    [DllImport("user32.dll")] static extern IntPtr SetWinEventHook(uint first,uint last,IntPtr module,EventProc cb,uint pid,uint tid,uint flags);
    [DllImport("user32.dll")] static extern bool UnhookWinEvent(IntPtr hook);
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr window,int attribute,ref int value,int size);
    readonly Dispatcher ui;
    readonly Func<IntPtr,bool,System.Drawing.Point> destination;
    internal Action<IntPtr> LaunchWindowShown;
    internal Action<IntPtr> WindowMinimized;
    readonly EventProc callback;
    readonly IntPtr minHook,frontHook,destroyHook,showHook;
    readonly Dictionary<IntPtr,WindowFrame> frames=new Dictionary<IntPtr,WindowFrame>();
    readonly LinkedList<IntPtr> age=new LinkedList<IntPtr>();
    readonly HashSet<IntPtr> pendingCompression=new HashSet<IntPtr>();
    bool compressing;
    readonly Dictionary<IntPtr,Task<WindowFrame>> capturing=new Dictionary<IntPtr,Task<WindowFrame>>();
    readonly Dictionary<IntPtr,int> suppressed=new Dictionary<IntPtr,int>();
    readonly HashSet<IntPtr> observedMinimized=new HashSet<IntPtr>(),observing=new HashSet<IntPtr>();
    readonly System.Collections.Concurrent.ConcurrentDictionary<IntPtr,int> captionTimes=new System.Collections.Concurrent.ConcurrentDictionary<IntPtr,int>();
    IntPtr trackedForeground,protectedWindow;
    int protectedPid;
    long bytes;
    int token;
    MinimizeEffect effect;
    IntPtr foregroundAtStart;
    Action after,whenVisible;
    bool disposed;
    internal WindowEvents(Dispatcher dispatcher,Func<IntPtr,bool,System.Drawing.Point> destination){
        this.ui=dispatcher;this.destination=destination;callback=OnEvent;
        minHook=SetWinEventHook(0x16,0x17,IntPtr.Zero,callback,0,0,2);
        frontHook=SetWinEventHook(3,3,IntPtr.Zero,callback,0,0,2);
        destroyHook=SetWinEventHook(0x8001,0x8001,IntPtr.Zero,callback,0,0,2);
        showHook=SetWinEventHook(0x8002,0x8003,IntPtr.Zero,callback,0,0,2);
        if(DockSettings.AnimationsEnabled)MinimizeEffect.Warm();
        Remember(Desktop.GetForegroundWindow());
    }
    void Store(IntPtr h,WindowFrame frame){
        Drop(h);
        const long cacheLimit=64L*1024*1024;
        if(frame.StoredBytes>cacheLimit)frame=frame.Compact();
        while(bytes+frame.StoredBytes>cacheLimit && age.First!=null){
            var large=age.FirstOrDefault(w=>frames[w].StoredBytes>400000);
            if(large==IntPtr.Zero){Drop(age.First.Value);continue;}
            var old=frames[large];var compact=old.Compact();frames[large]=compact;
            bytes-=old.StoredBytes-compact.StoredBytes;
        }
        frames[h]=frame;age.AddLast(h);bytes+=frame.StoredBytes;
        if(frame.StoredBytes>=512*1024){pendingCompression.Add(h);CompressCachedFrames();}
    }
    async void CompressCachedFrames(){
        if(compressing)return;
        compressing=true;
        try{
            while(!disposed&&pendingCompression.Count!=0){
                var h=pendingCompression.First();
                pendingCompression.Remove(h);
                WindowFrame original;
                if(!frames.TryGetValue(h,out original))continue;
                WindowFrame packed;
                try{packed=await Task.Run(()=>original.Pack());}
                catch(OutOfMemoryException){continue;} // Keep the existing frame when compression has no headroom.
                WindowFrame current;
                if(!disposed&&packed!=original&&frames.TryGetValue(h,out current)&&current==original){
                    frames[h]=packed;
                    bytes-=original.StoredBytes-packed.StoredBytes;
                }
            }
        }finally{compressing=false;}
    }
    void Drop(IntPtr h){
        WindowFrame f;if(!frames.TryGetValue(h,out f))return;
        bytes-=f.StoredBytes;frames.Remove(h);age.Remove(h);pendingCompression.Remove(h);
    }
    internal WindowFrame Frame(IntPtr h){
        WindowFrame f;if(!frames.TryGetValue(h,out f))return null;
        if(f.Valid(h))return f;
        Drop(h);return null;
    }
    static bool Collapsed(IntPtr w){return Desktop.IsIconic(w)||!Desktop.IsWindowVisible(w);}
    internal void CheckProtectedWindow(){
        if(disposed||!DockSettings.AnimationsEnabled)return;
        if(protectedWindow!=IntPtr.Zero){
            int pid;
            if(Desktop.GetWindowThreadProcessId(protectedWindow,out pid)==0||pid!=protectedPid)protectedWindow=IntPtr.Zero;
            else if(Collapsed(protectedWindow)){
                var h=protectedWindow;protectedWindow=IntPtr.Zero;
                ObserveNativeMinimize(h);
            }
        }
        var front=Desktop.GetForegroundWindow();
        if(front==trackedForeground)return;
        trackedForeground=front;
        int owner;
        if(front==IntPtr.Zero||Desktop.GetWindowThreadProcessId(front,out owner)==0||owner==ownPid||
            (Desktop.GetWindowLong(front,-20)&0x80)!=0||Collapsed(front)||WindowIdentity.AcceptsWindowCommands(front))return;
        protectedWindow=front;protectedPid=owner;observedMinimized.Remove(front);
        Remember(front,true,true,true);
    }
    internal async void Remember(IntPtr h,bool refresh=false,bool pressedWindow=false,bool preferVisible=false){
        if(disposed||h==IntPtr.Zero||FullscreenSession.NativePresentation(h)||(effect!=null&&effect.Window==h)||!DockSettings.AnimationsEnabled||
           Desktop.IsIconic(h)||capturing.ContainsKey(h)||(!pressedWindow&&capturing.Count>=2))return;
        int pid;if(Desktop.GetWindowThreadProcessId(h,out pid)==0||pid==ownPid||(Desktop.GetWindowLong(h,-20)&0x80)!=0)return;
        var name=new StringBuilder(80);Desktop.GetWindowText(h,name,80);
        if(name.Length==0||name.ToString()=="Program Manager")return;
        var prior=Frame(h);
        if(!refresh && prior!=null && prior.HasCurrentBounds(h))return;
        bool inSequence=playingMinimize!=null||waiting.Count!=0;
        if(inSequence&&prior!=null&&prior.HasCurrentBounds(h))return;
        var capture=Task.Run(()=>{
            if(preferVisible){
                var visible=WindowFrame.CaptureVisible(h,true);
                if(visible!=null)return visible;
            }
            return WindowFrame.Capture(h,prior,inSequence,true)??(inSequence||preferVisible?null:WindowFrame.CaptureVisible(h,true));
        });
        capturing.Add(h,capture);
        try{
            var f=await capture;
            if(disposed||f==null||!f.Valid(h)||(effect!=null&&effect.Window==h)||Desktop.IsIconic(h))return;
            Store(h,f);
        }catch(Exception ex){Debug.WriteLine(ex);}finally{capturing.Remove(h);}
    }
    async void RetryAfterFocus(IntPtr h){
        // A newly launched window may report its initial rectangle before the first paint.
        await Task.Delay(280);
        if(!disposed && Desktop.GetForegroundWindow()==h)Remember(h,true);
    }
    readonly int ownPid=Process.GetCurrentProcess().Id;
    [DllImport("user32.dll")]static extern IntPtr GetAncestor(IntPtr h,uint flag);
    sealed class MinimizeCommand {
        internal readonly IntPtr Window;
        readonly int pid;
        readonly uint thread;
        internal WindowFrame Frame;
        internal bool Prepared,ClientHandled;
        internal MinimizeCommand(IntPtr h){Window=h;thread=Desktop.GetWindowThreadProcessId(h,out pid);}
        internal bool Current(){
            int owner;return thread!=0&&Desktop.GetWindowThreadProcessId(Window,out owner)==thread&&pid==owner;
        }
    }
    readonly List<MinimizeCommand> waiting=new List<MinimizeCommand>();
    MinimizeCommand playingMinimize;
    void DropWaiting(IntPtr h,bool clientOnly=false){
        var command=waiting.Find(c=>c.Window==h&&(!clientOnly||c.ClientHandled));
        if(command==null)return;
        waiting.Remove(command);
    }
    // Observe title-bar gestures without changing how the application receives them.
    readonly System.Collections.Concurrent.ConcurrentDictionary<IntPtr,int> hiddenMinimizeTimes=new System.Collections.Concurrent.ConcurrentDictionary<IntPtr,int>();
    internal void CaptionInput(IntPtr h,bool confirmedButton){
        captionTimes[h]=Environment.TickCount;
        if(confirmedButton)hiddenMinimizeTimes[h]=Environment.TickCount;
        else {int unused;hiddenMinimizeTimes.TryRemove(h,out unused);}
    }
    bool ConfirmedHidden(IntPtr h){
        int time;
        return !Desktop.IsWindowVisible(h)&&hiddenMinimizeTimes.TryGetValue(h,out time)&&unchecked((uint)(Environment.TickCount-time))<1200;
    }
    internal void OnPress(IntPtr h){
        if(effect!=null && h!=effect.Window && effect.Restoring){
            int pid;Desktop.GetWindowThreadProcessId(h,out pid);
            if(pid!=ownPid)Cancel();
        }
        int owner;Desktop.GetWindowThreadProcessId(h,out owner);
        if(owner==ownPid||!Desktop.IsWindowVisible(h))return;
        Desktop.Rect r;
        if(Desktop.GetWindowRect(h,out r)&&System.Windows.Forms.Cursor.Position.Y<r.Top+80){
            Remember(h,true);
        }
    }
    bool SuppressNative(IntPtr h,WindowFrame frame){
        if(!MinimizeEffect.Ready){MinimizeEffect.Warm();return false;}
        if(frame==null||!frame.Valid(h))return false;
        // DWMWA_TRANSITIONS_FORCEDISABLED is write-only. Reading it always returns E_INVALIDARG.
        int off=1;
        if(DwmSetWindowAttribute(h,3,ref off,4)!=0)return false;
        int id=++token;suppressed[h]=id;ExpireSuppression(h,id);return true;
    }
    async void ExpireSuppression(IntPtr h,int id){
        await Task.Delay(850);
        int current;if(suppressed.TryGetValue(h,out current)&&current==id){
            ResetTransitions(h);
        }
    }
    void ResetTransitions(IntPtr h){
        suppressed.Remove(h);int normal=0;DwmSetWindowAttribute(h,3,ref normal,4);
    }
    TransitionSurface backdrop;
    void ReleaseBackdrop(){
        if(backdrop!=null){backdrop.Dispose();backdrop=null;}
    }
    void RestoreBehindFinalFrame(WindowFrame frame,Action activate){
        // Windows can animate from the native taskbar, outside the app's final
        // bounds. Keep the completed Dock composition visible across that handoff.
        var screen=System.Windows.Forms.Screen.FromRectangle(frame.Bounds).Bounds;
        try{
            TransitionSurface.DwmFlush();
            backdrop=TransitionSurface.TakeSnapshot(screen,null,new IntPtr(-1),true);
        }catch(System.ComponentModel.Win32Exception){}catch(ExternalException){}
        activate();
    }
    void StopEffect(bool finishCommand){
        if(effect==null)return;
        if(finishCommand&&!effect.Restoring&&playingMinimize!=null)Handoff(effect,playingMinimize.Frame,false);
        effect.Cancel();
        playingMinimize=null;effect=null;after=null;whenVisible=null;ReleaseBackdrop();
    }
    internal void Cancel(){
        openRequest++;
        if(effect!=null&&effect.Restoring){StopEffect(false);RunMinimizes();}
    }
    internal async Task Opened(IntPtr h,Func<bool> current,Action activate,System.Drawing.Point? origin=null){
        DropWaiting(h);
        if(playingMinimize!=null&&playingMinimize.Window==h)StopEffect(false);
        Cancel();
        RunMinimizes();
        if(!DockSettings.AnimationsEnabled||!MinimizeEffect.Ready){activate();return;}
        int request=openRequest;
        var frame=Frame(h);
        try{
            var capture=Task.Run(()=>WindowFrame.Capture(h,frame,false,true));
            if(await Task.WhenAny(capture,Task.Delay(450))==capture)frame=(await capture)??frame;
        }catch(Exception ex){Debug.WriteLine(ex);}
        if(disposed||!current()||request!=openRequest||!Desktop.IsWindowVisible(h)||Desktop.IsIconic(h))return;
        if(frame==null||frame.Texture!=frame.Bounds.Size||!frame.Valid(h)||!frame.HasCurrentBounds(h)){activate();return;}
        Store(h,frame);StopEffect(true);
        if(Desktop.GetForegroundWindow()==h){activate();return;}
        if(!Start(h,frame,true,null,()=>{if(current())activate();},origin)){
            activate();RunMinimizes();
        }
    }
    int openRequest;
    internal async void Minimize(IntPtr h){
        if(disposed||Desktop.IsIconic(h)||waiting.Any(c=>c.Window==h)||effect!=null&&effect.Window==h&&!effect.Restoring)return;
        Cancel();
        var command=new MinimizeCommand(h);waiting.Add(command);
        var frame=Frame(h);
        // A quick first click can arrive before the focus-time thumbnail is ready.
        // Keep the real window visible while collecting its current frame.
        try{
            var capture=Task.Run(()=>WindowFrame.Capture(h,frame,false,true));
            if(await Task.WhenAny(capture,Task.Delay(frame==null?450:100))==capture){
                var fresh=await capture;
                if(!disposed&&command.Current()&&fresh!=null&&fresh.Valid(h)){
                    frame=fresh;Store(h,fresh);
                }
            }
        }catch(Exception ex){Debug.WriteLine(ex);}
        command.Frame=frame??Frame(h);command.Prepared=true;RunMinimizes();
    }
    // Keep completed client minimizations in order with Dock requests.
    void RunMinimizes(){
        while(!disposed&&effect==null&&waiting.Count>0){
            var command=waiting[0];
            if(!command.Prepared)return;
            waiting.RemoveAt(0);
            var h=command.Window;
            if(!command.Current()||Collapsed(h)!=command.ClientHandled){
                continue;
            }
            Action handoff=()=>{
                if(command.ClientHandled){
                    if(command.Current()&&suppressed.ContainsKey(h))ResetTransitions(h);
                }else if(command.Current()&&!Desktop.IsIconic(h))Desktop.ShowWindowAsync(h,6);
            };
            var frame=command.Frame;
            if(frame!=null&&(command.ClientHandled||frame.HasCurrentBounds(h))&&(command.ClientHandled||SuppressNative(h,frame))){
                playingMinimize=command;
                if(Start(h,frame,false,handoff,null))return;
                playingMinimize=null;
            }
            handoff();
        }
    }
    internal void PrepareCallRestore(IntPtr h){
        DropWaiting(h);
        if(playingMinimize!=null&&playingMinimize.Window==h)StopEffect(false);
        Cancel();RunMinimizes();
    }
    internal void Restore(IntPtr h,Action activate){
        DropWaiting(h);
        if(effect!=null && effect.Window==h && Desktop.IsIconic(h)){
            var activeFrame=Frame(h);
            after=activeFrame!=null&&!WindowIdentity.AcceptsWindowCommands(h)?
                (Action)(()=>RestoreBehindFinalFrame(activeFrame,activate)):activate;
            effect.Reverse();return;
        }
        Cancel();
        if(disposed)return;
        // Only animate from a frame captured while the client was on screen.
        // Minimized GPU windows can return a plausible caption over an empty client.
        var frame=Frame(h);
        bool minimized=Collapsed(h);
        if(minimized&&frame!=null&&frame.Texture==frame.Bounds.Size&&frame.SameDisplayLayout(h)){
            if(!WindowIdentity.AcceptsWindowCommands(h)){
                if(Start(h,frame,true,null,()=>RestoreBehindFinalFrame(frame,activate)))return;
            }else if(SuppressNative(h,frame)){
                if(Start(h,frame,true,null,activate))return;
            }
        }
        activate();RunMinimizes();
    }
    bool Start(IntPtr h,WindowFrame frame,bool reverse,Action visibleAction,Action expandedAction,System.Drawing.Point? origin=null){
        if(!DockSettings.AnimationsEnabled||frame==null||!frame.SameDisplayLayout(h)||FullscreenSession.NativePresentation(h))return false;
        if(!MinimizeEffect.Ready){MinimizeEffect.Warm();return false;}
        var screen=System.Windows.Forms.Screen.FromRectangle(frame.Bounds).Bounds;
        var dock=origin??destination(h,true);
        if(!screen.Contains(dock))dock=new System.Drawing.Point(screen.Left+screen.Width/2,screen.Bottom-4);
        if(effect!=null)StopEffect(true);
        foregroundAtStart=Desktop.GetForegroundWindow();
        effect=new MinimizeEffect(h,reverse);after=expandedAction;whenVisible=visibleAction;
        Play(effect,frame,dock,visibleAction!=null);
        return true;
    }
    void Handoff(MinimizeEffect instance,WindowFrame frame,bool expanded){
        if(disposed||effect!=instance)return;
        Action action;
        if(expanded){action=after;after=null;}else{action=whenVisible;whenVisible=null;}
        if(action==null||!frame.SameWindow(instance.Window))return;
        if(!expanded||Desktop.IsIconic(instance.Window))SuppressNative(instance.Window,frame);
        action();
    }
    async void Play(MinimizeEffect instance,WindowFrame frame,System.Drawing.Point dock,bool deferMinimize){
        MinimizeEffect.Notify expanded=()=>{
            if(!ui.HasShutdownStarted)ui.Invoke(DispatcherPriority.Input,new Action(()=>Handoff(instance,frame,true)));
        };
        MinimizeEffect.Notify prepared=()=>{
            if(!ui.HasShutdownStarted)ui.Invoke(DispatcherPriority.Send,new Action(()=>Handoff(instance,frame,false)));
        };
        try{await instance.Play(frame,dock,deferMinimize?prepared:null,expanded);}catch(Exception ex){Debug.WriteLine(ex);}
        if(disposed||effect!=instance)return;
        // The command must still complete if the GPU could not create a surface.
        try{Handoff(instance,frame,false);Handoff(instance,frame,true);}
        finally{
            // The fallback restore can itself create a final-frame backdrop.
            // Release it after both handoffs, including a failed GPU presentation.
            ReleaseBackdrop();playingMinimize=null;effect=null;RunMinimizes();
        }
    }
    internal async void ObserveNativeMinimize(IntPtr h){
        int pressTime;
        bool clicked=captionTimes.TryGetValue(h,out pressTime)&&unchecked((uint)(Environment.TickCount-pressTime))<1200;
        if(FullscreenSession.NativePresentation(h)||(!clicked&&WindowIdentity.AcceptsWindowCommands(h))||observedMinimized.Contains(h)||playingMinimize!=null&&playingMinimize.Window==h||waiting.Any(c=>c.Window==h)||!observing.Add(h))return;
        try{
            var frame=Frame(h);
            for(int i=0;i<28&&!Collapsed(h);i++)await Task.Delay(12);
            if(disposed||(!Desktop.IsIconic(h)&&!ConfirmedHidden(h)))return;
            observedMinimized.Add(h);
            if(WindowMinimized!=null)WindowMinimized(h);
            if(frame==null||!frame.Valid(h)||playingMinimize!=null&&playingMinimize.Window==h)return;
            waiting.Add(new MinimizeCommand(h){Frame=frame,Prepared=true,ClientHandled=true});
            RunMinimizes();
        }finally{observing.Remove(h);}
    }
    void OnEvent(IntPtr hook,uint evt,IntPtr h,int obj,int child,uint thread,uint time){
        if(disposed||h==IntPtr.Zero||obj!=0||child!=0)return;
        if((evt==0x8002||evt==0x8003) && (Desktop.GetWindowLong(h,-16)&0x40000000)!=0)return;
        var launch=LaunchWindowShown;
        if(launch!=null&&(evt==3||evt==0x8002)){
            if(ui.CheckAccess())launch(h);
            else ui.BeginInvoke(DispatcherPriority.Send,new Action(()=>launch(h)));
        }
        if(evt==0x8002){
            ui.BeginInvoke(DispatcherPriority.Input,new Action(()=>{
                if(!disposed&&Desktop.IsWindowVisible(h)&&!Desktop.IsIconic(h))observedMinimized.Remove(h);
            }));
            return;
        }
        if(evt==0x8001 && ui.CheckAccess()&&!frames.ContainsKey(h)&&!capturing.ContainsKey(h)&&!captionTimes.ContainsKey(h)&&!observedMinimized.Contains(h)&&
           (effect==null||effect.Window!=h)&&!waiting.Any(c=>c.Window==h))return;
        ui.BeginInvoke(DispatcherPriority.Input,new Action(()=>{
            if(disposed)return;
            if(evt==0x8003){if(ConfirmedHidden(h))ObserveNativeMinimize(h);return;}
            if(evt==0x8001){
                Drop(h);suppressed.Remove(h);observedMinimized.Remove(h);int unused;captionTimes.TryRemove(h,out unused);
                hiddenMinimizeTimes.TryRemove(h,out unused);
                DropWaiting(h);
                if(effect!=null&&effect.Window==h)StopEffect(false);
                RunMinimizes();return;
            }
            if(evt==3 && Desktop.GetForegroundWindow()==h){
                if(effect!=null && effect.Restoring && h!=effect.Window && h!=foregroundAtStart &&
                   GetAncestor(h,3)!=effect.Window)Cancel();
                if(LaunchWindowShown==null)RetryAfterFocus(h);
                return;
            }
            // Native notifications complete caption clicks and higher-integrity minimizations.
            if(evt==0x16){
                ObserveNativeMinimize(h);
            }else if(evt==0x17 && !Desktop.IsIconic(h)){
                observedMinimized.Remove(h);
                DropWaiting(h,true);
                if(effect!=null&&effect.Window==h&&!effect.Restoring)StopEffect(false);
                RunMinimizes();
            }
            // The paired restore may already be in flight when this queued event
            // arrives. Its suppression lease expires independently of event order.
        }));
    }
    public void Dispose(){
        disposed=true;UnhookWinEvent(minHook);UnhookWinEvent(frontHook);UnhookWinEvent(destroyHook);UnhookWinEvent(showHook);
        StopEffect(false);
        waiting.Clear();foreach(var h in suppressed.Keys.ToArray())ResetTransitions(h);
        frames.Clear();age.Clear();pendingCompression.Clear();bytes=0;
    }
}
