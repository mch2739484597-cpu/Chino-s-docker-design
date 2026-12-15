using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;

// The event listener matches only windows belonging to the requested launch.
internal sealed class LaunchTransition : IDisposable {

    const string Owner="LumaDock.LaunchAlpha.Owner";
    const int Layered=0x80000;
    [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr w,int index,int value);
    [DllImport("user32.dll")] static extern bool SetLayeredWindowAttributes(IntPtr w,uint key,byte alpha,uint flags);
    [DllImport("user32.dll")] static extern bool GetLayeredWindowAttributes(IntPtr w,out uint key,out byte alpha,out uint flags);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern bool SetProp(IntPtr w,string key,IntPtr value);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern IntPtr GetProp(IntPtr w,string key);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern IntPtr RemoveProp(IntPtr w,string key);
    [DllImport("user32.dll")] static extern bool IsHungAppWindow(IntPtr w);
    [DllImport("user32.dll")] static extern bool RedrawWindow(IntPtr w,IntPtr rect,IntPtr region,uint flags);
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr w,int attr,ref int value,int size);
    [DllImport("gdi32.dll")]static extern IntPtr CreateRectRgn(int left,int top,int right,int bottom);
    [DllImport("gdi32.dll")]static extern bool DeleteObject(IntPtr obj);
    [DllImport("user32.dll")]static extern int GetWindowRgn(IntPtr window,IntPtr region);
    [DllImport("user32.dll")]static extern int SetWindowRgn(IntPtr window,IntPtr region,bool redraw);
    static readonly int ownPid=Process.GetCurrentProcess().Id;
    readonly Point origin;
    internal Point Origin{get{return origin;}}
    readonly Dispatcher ui=Dispatcher.CurrentDispatcher;
    readonly Func<IntPtr,bool> matches;
    readonly HashSet<IntPtr> previouslyVisible;
    readonly object gate=new object();
    readonly ManualResetEventSlim listening=new ManualResetEventSlim();
    delegate void EventProc(IntPtr hook,uint evt,IntPtr w,int obj,int child,uint thread,uint time);
    [DllImport("user32.dll")]static extern IntPtr SetWinEventHook(uint first,uint last,IntPtr module,EventProc callback,uint pid,uint thread,uint flags);
    [DllImport("user32.dll")]static extern bool UnhookWinEvent(IntPtr hook);
    [DllImport("kernel32.dll")]static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")]static extern bool PostThreadMessage(uint thread,uint msg,IntPtr wp,IntPtr lp);
    [DllImport("user32.dll")]static extern bool PeekMessage(out System.Windows.Interop.MSG msg,IntPtr hwnd,uint min,uint max,uint remove);
    uint listenerThread;
    readonly TaskCompletionSource<IntPtr> found=new TaskCompletionSource<IntPtr>(TaskCreationOptions.RunContinuationsAsynchronously);
    internal readonly string Key;
    readonly bool mayStage,requireUnshown;
    IntPtr held;
    MinimizeEffect effect;
    volatile bool closed;
    volatile bool hasLaunchHooks;
    internal LaunchTransition(string key,Point origin,HashSet<IntPtr> visible,Func<IntPtr,bool> matches,bool mayStage=true,bool requireUnshown=false){
        Key=key;this.origin=origin;this.matches=matches;previouslyVisible=visible;this.mayStage=mayStage;this.requireUnshown=requireUnshown;
        var worker=new Thread(Listen){IsBackground=true,Name="Luma launch events"};
        worker.SetApartmentState(ApartmentState.STA);worker.Start();listening.Wait();
    }
    void Listen(){
        EventProc eventProc=(hook,evt,w,obj,child,thread,time)=>{
            if(evt!=0x8001&&obj==0&&child==0)Inspect(w,evt==0x8000);
        };
        System.Windows.Interop.MSG msg;PeekMessage(out msg,IntPtr.Zero,0,0,0);
        listenerThread=GetCurrentThreadId();
        var show=SetWinEventHook(0x8000,0x8002,IntPtr.Zero,eventProc,0,0,2);
        var focus=SetWinEventHook(3,3,IntPtr.Zero,eventProc,0,0,2);
        var revealed=SetWinEventHook(0x8018,0x8018,IntPtr.Zero,eventProc,0,0,2);
        hasLaunchHooks=show!=IntPtr.Zero&&focus!=IntPtr.Zero;
        listening.Set();
        try{System.Windows.Forms.Application.Run();}finally{
            if(show!=IntPtr.Zero)UnhookWinEvent(show);if(focus!=IntPtr.Zero)UnhookWinEvent(focus);
            if(revealed!=IntPtr.Zero)UnhookWinEvent(revealed);
            GC.KeepAlive(eventProc);
        }
    }
    internal static void Recover(IntPtr w,int owner){
        if(GetProp(w,Owner).ToInt64()!=owner)return;
        if(GetProp(w,Owner+"Region")!=IntPtr.Zero){
            RestoreRegion(w);
        }else if(GetProp(w,Owner+"Cloak")!=IntPtr.Zero){
            int off=0;DwmSetWindowAttribute(w,13,ref off,4);
        }
        if(GetProp(w,Owner+"Existing")!=IntPtr.Zero){
            uint key=unchecked((uint)GetProp(w,Owner+"Color").ToInt64());
            SetLayeredWindowAttributes(w,key,(byte)GetProp(w,Owner+"Alpha").ToInt32(),(uint)GetProp(w,Owner+"Flags").ToInt32());
        }else if(GetProp(w,Owner+"AlphaSet")!=IntPtr.Zero){
            SetLayeredWindowAttributes(w,0,255,2);
            SetWindowLong(w,-20,Desktop.GetWindowLong(w,-20)&~Layered);
            RedrawWindow(w,IntPtr.Zero,IntPtr.Zero,0x485);
        }
        if(GetProp(w,Owner+"Transitions")!=IntPtr.Zero){int off=0;DwmSetWindowAttribute(w,3,ref off,4);}
        foreach(var suffix in new[]{"Existing","Color","Alpha","Flags","Cloak","Region","L","T","R","B","AlphaSet","Transitions",""})RemoveProp(w,Owner+suffix);
    }
    static void RestoreRegion(IntPtr w){
        var current=CreateRectRgn(0,0,0,0);
        if(current!=IntPtr.Zero){
            try{if(GetWindowRgn(w,current)!=1)return;}finally{DeleteObject(current);}
        }
        var original=GetProp(w,Owner+"Region").ToInt32()==2?CreateRectRgn(GetProp(w,Owner+"L").ToInt32(),GetProp(w,Owner+"T").ToInt32(),GetProp(w,Owner+"R").ToInt32(),GetProp(w,Owner+"B").ToInt32()):IntPtr.Zero;
        if(SetWindowRgn(w,original,true)==0&&original!=IntPtr.Zero)DeleteObject(original);
    }
    void PrepareCapture(IntPtr w){
        if(GetProp(w,Owner+"Region")==IntPtr.Zero)return;
        int style=Desktop.GetWindowLong(w,-20);if((style&Layered)!=0)return;
        if(!SetProp(w,Owner+"AlphaSet",new IntPtr(1)))return;
        SetWindowLong(w,-20,style|Layered);
        if(!SetLayeredWindowAttributes(w,0,1,2)){SetWindowLong(w,-20,style);RemoveProp(w,Owner+"AlphaSet");return;}
        TransitionSurface.DwmFlush();
        RestoreRegion(w);
        foreach(var suffix in new[]{"Region","L","T","R","B"})RemoveProp(w,Owner+suffix);
    }
    static bool ClipUntilReady(IntPtr w){
        var region=CreateRectRgn(0,0,0,0);if(region==IntPtr.Zero)return false;
        try{
            // A launcher can rebuild its own region when the game releases the display.
            // A saved rectangle would clip the resized client on restoration.
            if(GetWindowRgn(w,region)!=0)return false;
            if(!SetProp(w,Owner,new IntPtr(ownPid)))return false;
            if(!SetProp(w,Owner+"Region",new IntPtr(1))){RemoveProp(w,Owner);return false;}
            var empty=CreateRectRgn(0,0,0,0);
            if(empty!=IntPtr.Zero){
                if(SetWindowRgn(w,empty,true)!=0)return true;
                DeleteObject(empty);
            }
            foreach(var suffix in new[]{"Region","L","T","R","B",""})RemoveProp(w,Owner+suffix);
            return false;
        }finally{DeleteObject(region);}
    }
    static bool Unshown(IntPtr w){
        int cloak;
        return !Desktop.IsWindowVisible(w)||Desktop.IsIconic(w)||
            (Desktop.DwmGetWindowAttribute(w,14,out cloak,4)==0&&cloak!=0);
    }
    bool StillMasked(IntPtr w){
        if(held!=w||GetProp(w,Owner).ToInt64()!=ownPid)return false;
        if(GetProp(w,Owner+"Cloak")!=IntPtr.Zero){
            int cloak;return Desktop.DwmGetWindowAttribute(w,14,out cloak,4)==0&&(cloak&1)!=0;
        }
        if(GetProp(w,Owner+"Region")!=IntPtr.Zero){
            var region=CreateRectRgn(0,0,0,0);if(region==IntPtr.Zero)return false;
            try{return GetWindowRgn(w,region)==1;}finally{DeleteObject(region);}
        }
        uint key,flags;byte alpha;
        return GetLayeredWindowAttributes(w,out key,out alpha,out flags)&&(flags&2)!=0&&alpha<=1;
    }
    bool Hold(IntPtr w){
        if(FullscreenSession.NativePresentation(w)||DesktopIcons.Fullscreen(w)||!WindowFrame.Allowed(w)||GetProp(w,Owner)!=IntPtr.Zero)return false;
        // WinEvent delivery is asynchronous. Even CREATE can arrive after ShowWindow.
        if(requireUnshown&&!Unshown(w))return false;
        // Cloaking preserves the application's rendering surface. A show or
        // first layout cannot overwrite it by resetting the window styles.
        int on=1,cloak;
        if(Desktop.DwmGetWindowAttribute(w,14,out cloak,4)==0&&cloak==0&&SetProp(w,Owner,new IntPtr(ownPid))){
            if(SetProp(w,Owner+"Cloak",new IntPtr(1))&&DwmSetWindowAttribute(w,13,ref on,4)==0){held=w;return true;}
            RemoveProp(w,Owner+"Cloak");RemoveProp(w,Owner);
        }
        if(ClipUntilReady(w)){
            if(DwmSetWindowAttribute(w,3,ref on,4)==0)SetProp(w,Owner+"Transitions",new IntPtr(1));
            held=w;return true;
        }
        int style=Desktop.GetWindowLong(w,-20);
        if((style&Layered)!=0){
            uint key,flags;byte alpha;
            if(!GetLayeredWindowAttributes(w,out key,out alpha,out flags))return false;
            if(!SetProp(w,Owner+"Existing",new IntPtr(1)))return false;
            SetProp(w,Owner+"Color",new IntPtr(key));SetProp(w,Owner+"Alpha",new IntPtr(alpha));SetProp(w,Owner+"Flags",new IntPtr(flags));
        }
        if(!SetProp(w,Owner,new IntPtr(ownPid)))return false;
        if(DwmSetWindowAttribute(w,3,ref on,4)==0)SetProp(w,Owner+"Transitions",new IntPtr(1));
        if(!SetProp(w,Owner+"AlphaSet",new IntPtr(1))){Recover(w,ownPid);return false;}
        if((style&Layered)==0)SetWindowLong(w,-20,style|Layered);
        if(SetLayeredWindowAttributes(w,0,1,2)){held=w;return true;}
        Recover(w,ownPid);return false;
    }
    internal static bool IsCloudMusicConsole(IntPtr w,int pid,string expected=null){
        // BetterNCM's console can share the player's PID. Ignore only that
        // class/process pair, since a terminal can itself be a pinned app.
        var cls=new System.Text.StringBuilder(32);
        if(Desktop.GetClassName(w,cls,cls.Capacity)==0||cls.ToString()!="ConsoleWindowClass")return false;
        // During creation the system may report conhost as owner before it
        // associates the console with cloudmusic. Only use the expected
        // executable in the context of a specific launch.
        return String.Equals(System.IO.Path.GetFileName(expected),"cloudmusic.exe",StringComparison.OrdinalIgnoreCase)||
            String.Equals(System.IO.Path.GetFileName(WindowIdentity.Executable(w,pid)),"cloudmusic.exe",StringComparison.OrdinalIgnoreCase);
    }
    internal static bool HiddenMain(IntPtr w,string executable){
        // Single-instance tray applications can show an existing form before their
        // second process returns from ShellExecute. Stage only an identifiable main window.
        int style=Desktop.GetWindowLong(w,-16),ex=Desktop.GetWindowLong(w,-20);
        if((style&0x40000000)!=0||(ex&(0x80|0x08000000))!=0||Desktop.GetWindow(w,4)!=IntPtr.Zero||
           (style&0x20000)==0&&(ex&0x40000)==0)return false;
        Desktop.Rect r;int pid,cloak;
        if(!Desktop.GetWindowRect(w,out r)||r.Right-r.Left<80||r.Bottom-r.Top<48||
           Desktop.DwmGetWindowAttribute(w,14,out cloak,4)==0&&cloak!=0||
           Desktop.GetWindowThreadProcessId(w,out pid)==0||pid==ownPid)return false;
        return String.Equals(executable,WindowIdentity.Executable(w,pid),StringComparison.OrdinalIgnoreCase)&&!IsCloudMusicConsole(w,pid);
    }
    internal void PrepareHidden(IntPtr w){
        if(!Desktop.IsWindowVisible(w))Inspect(w,true);
    }
    internal void WindowShown(IntPtr w){Inspect(w,false);}
    internal void FallbackWindowShown(IntPtr w){if(!hasLaunchHooks)WindowShown(w);}
    void Inspect(IntPtr w,bool creating){
        if(closed||found.Task.IsCompleted)return;
        lock(gate){
            if(closed||found.Task.IsCompleted||w==IntPtr.Zero)return;
            int pid;
            if(previouslyVisible.Contains(w)){
                if(!creating&&Desktop.GetForegroundWindow()==w&&matches(w)&&
                   Desktop.GetWindowThreadProcessId(w,out pid)!=0&&!IsCloudMusicConsole(w,pid))found.TrySetResult(w);
                return;
            }
            if(Desktop.GetWindowThreadProcessId(w,out pid)==0||pid==ownPid)return;
            if((Desktop.GetWindowLong(w,-16)&0x40000000)!=0||!creating&&!Desktop.IsWindowVisible(w))return;
            int style=Desktop.GetWindowLong(w,-20),cloak;
            if((style&(0x80|0x08000000))!=0||Desktop.GetWindow(w,4)!=IntPtr.Zero&&(style&0x40000)==0)return;
            bool shellCloaked=Desktop.DwmGetWindowAttribute(w,14,out cloak,4)==0&&cloak!=0&&GetProp(w,Owner+"Cloak")==IntPtr.Zero;
            var r=WindowFrame.DisplayBounds(w);
            bool initializing=creating&&(Desktop.GetWindowLong(w,-16)&0x20000)!=0;
            if((r.Width<80||r.Height<48)&&!initializing||!matches(w)||IsCloudMusicConsole(w,pid))return;
            if(mayStage&&held!=w){
                // Keep the first candidate covered while other hidden helper HWNDs initialize.
                if(held==IntPtr.Zero||(!creating&&Desktop.IsWindowVisible(w))){Release();Hold(w);}
            }
            if(!creating&&!shellCloaked){
                if(!requireUnshown&&held==w&&GetProp(w,Owner+"Cloak")==IntPtr.Zero&&GetProp(w,Owner+"Region")==IntPtr.Zero){
                    int ex=Desktop.GetWindowLong(w,-20);if((ex&Layered)==0)SetWindowLong(w,-20,ex|Layered);
                    SetLayeredWindowAttributes(w,0,1,2);
                }
                found.TrySetResult(w);
            }
        }
    }
    internal async Task<IntPtr> WaitForWindow(int timeoutMs=45000,IntPtr expected=default(IntPtr)){
        var clock=Stopwatch.StartNew();
        while(!found.Task.IsCompleted){
            if(clock.ElapsedMilliseconds>=timeoutMs)return IntPtr.Zero;
            await Task.WhenAny(found.Task,Task.Delay(clock.ElapsedMilliseconds<2000?80:300));
            if(!found.Task.IsCompleted&&expected!=IntPtr.Zero&&Desktop.IsWindowVisible(expected)&&!Desktop.IsIconic(expected))
                Inspect(expected,false);
            if(!found.Task.IsCompleted)Inspect(Desktop.GetForegroundWindow(),false);
        }
        return await found.Task;
    }
    TransitionSurface backdrop;
    Rectangle backdropBounds,backdropCoverage;
    IntPtr dockWindow;
    internal async void CoverLaunch(IntPtr expected,Rectangle prior,IntPtr dock){
        if(closed)return;
        if(!MinimizeEffect.Ready)MinimizeEffect.Warm();
        var bounds=System.Windows.Forms.Screen.FromPoint(origin).Bounds;
        Rectangle? waitingArea=null;
        var r=expected!=IntPtr.Zero&&!Desktop.IsIconic(expected)?WindowFrame.DisplayBounds(expected):prior;
        if(r.Width>0&&r.Height>0){
            // Do not build one bitmap from the clicked Dock through two or
            // three intervening displays. Select the actual target monitor.
            var dest=System.Windows.Forms.Screen.FromRectangle(r).Bounds;
            if(r.IntersectsWith(dest))bounds=dest;
            r.Inflate(20,20);
            if(r.IntersectsWith(bounds))waitingArea=Rectangle.Intersect(bounds,r);
        }
        backdropBounds=backdropCoverage=bounds;
        dockWindow=dock;
        try{backdrop=TransitionSurface.CaptureBehindDock(bounds,dock);}
        catch(ExternalException){return;}
        // A missing or slow broker must never leave a frozen monitor on screen.
        var initial=backdrop;
        if(initial==null)return;
        await Task.Delay(1400);
        if(backdrop!=initial||usingBackdrop)return;
        if(waitingArea.HasValue){
            var pending=waitingArea.Value;
            // The snapshot still spans the screen, but only its clipped
            // portion can hide a slow client during its first layout.
            backdropCoverage=pending;
            pending.Offset(-bounds.Left,-bounds.Top);
            using(var region=new Region(pending))initial.Clip(region);
            await Task.Delay(3350);
        }
        if(backdrop==initial&&!usingBackdrop)DropBackdrop();
    }
    bool usingBackdrop;
    bool Covered(IntPtr w){
        if(backdrop==null||previouslyVisible.Contains(w)||!WindowFrame.Allowed(w))return false;
        var visible=Rectangle.Intersect(WindowFrame.DisplayBounds(w),System.Windows.Forms.SystemInformation.VirtualScreen);
        return visible.Width>0&&visible.Height>0&&backdropCoverage.Contains(visible);
    }
    void DropBackdrop(){
        if(backdrop!=null){backdrop.Dispose();backdrop=null;}
    }
    internal IntPtr HeldWindow{get{lock(gate)return held;}}
    internal async Task Expand(IntPtr w,Func<bool> current,Action activate,int captureMs=5000,WindowFrame cached=null){
        if(closed||!current())return;
        if(FullscreenSession.NativePresentation(w)||DesktopIcons.Fullscreen(w)){
            DropBackdrop();Release();activate();return;
        }
        if(!Covered(w)&&HeldWindow==w&&StillMasked(w)){
            // A slow broker or a window opening on another monitor can outlive
            // the initial cover. The staged HWND is still invisible at this point.
            DropBackdrop();CoverLaunch(w,Rectangle.Empty,dockWindow);
        }
        usingBackdrop=Covered(w);
        if(usingBackdrop)captureMs=Math.Min(850,captureMs);
        else DropBackdrop();
        if(!usingBackdrop&&(held!=w||(requireUnshown&&!StillMasked(w)))){Release();activate();return;}
        if(Desktop.IsIconic(w)||!Desktop.IsWindowVisible(w))Desktop.ShowWindowAsync(w,9);
        PrepareCapture(w);
        var budget=Stopwatch.StartNew();
        WindowFrame frame=null;
        var lastRect=Rectangle.Empty;
        long stableSince=0;
        // Allow the app to complete its first layout. A bounded timeout keeps a
        // nonresponsive or capture-protected client available through Windows.
        while(!closed&&current()&&budget.ElapsedMilliseconds<captureMs){
            if(IsHungAppWindow(w)||!WindowFrame.Allowed(w))break;
            var rect=Desktop.IsIconic(w)||!Desktop.IsWindowVisible(w)?Rectangle.Empty:WindowFrame.DisplayBounds(w);
            if(lastRect!=rect){
                stableSince=budget.ElapsedMilliseconds;lastRect=rect;
                if(!rect.IsEmpty)WindowFrame.RequestRestorePaint(w);
            }
            if(rect.Width>=24&&rect.Height>=24&&budget.ElapsedMilliseconds-stableSince>=32){
                if(cached!=null&&cached.Valid(w)&&cached.Texture==cached.Bounds.Size&&
                   cached.HasCurrentBounds(w)&&cached.SameDisplayLayout(w)&&unchecked((uint)(Environment.TickCount-cached.CapturedAt))<650){
                    frame=cached;break;
                }
                var capture=Task.Run(()=>WindowFrame.Capture(w,null,true,true));
                if(await Task.WhenAny(capture,Task.Delay(Math.Max(1,Math.Min(350,captureMs-(int)budget.ElapsedMilliseconds))))!=capture)break;
                var candidate=await capture;
                if(candidate!=null&&candidate.Valid(w)&&candidate.HasCurrentBounds(w)&&rect==WindowFrame.DisplayBounds(w)&&
                   (MinimizeEffect.Ready||usingBackdrop)){
                    frame=candidate;break;
                }
            }
            await Task.Delay(budget.ElapsedMilliseconds<100?16:60);
        }
        if(closed||!current())return;

        // First layout can also resize the window while PrintWindow is busy.
        // Never replay an expansion over an already visible client.
        if(usingBackdrop&&!Covered(w)){Release();DropBackdrop();activate();return;}
        if(!usingBackdrop&&requireUnshown&&!StillMasked(w)){Release();activate();return;}
        var screen=System.Windows.Forms.Screen.FromHandle(w).Bounds;
        var anchor=screen.Contains(origin)?origin:new Point(screen.Left+screen.Width/2,screen.Bottom-4);
        if(frame!=null&&MinimizeEffect.Ready){
            if(usingBackdrop){
                var r=frame.Bounds;
                r.Inflate(20,20);
                r.Offset(-backdropBounds.Left,-backdropBounds.Top);
                using(var region=new Region(r))backdrop.Clip(region);
                backdropCoverage=Rectangle.Intersect(backdropCoverage,Rectangle.Inflate(frame.Bounds,20,20));
            }
            bool finished=false;
            try{
                effect=new MinimizeEffect(w,true);
                await effect.Play(frame,anchor,null,()=>ui.Invoke(new Action(()=>{
                    finished=true;Release();DropBackdrop();if(!closed&&current())activate();
                })));
            }catch(Exception e){Debug.WriteLine(e);}
            if(finished||closed||!current()){
                RunLog.Event("dock.launch","result="+(finished?"gpu":"cancelled")+" elapsedMs="+budget.ElapsedMilliseconds);
                return;
            }
        }
        // A broker can paint before DWM will register its thumbnail. Keep the
        // same cover until the first draw succeeds, then never replay that draw.
        bool played=usingBackdrop&&!IsHungAppWindow(w)&&await ExpandLive(w,current,anchor);
        if(closed||!current())return;
        RunLog.Event("dock.launch","result="+(played?"live":"native")+" elapsedMs="+budget.ElapsedMilliseconds);
        Release();DropBackdrop();activate();
    }
    async Task<bool> ExpandLive(IntPtr w,Func<bool> current,Point anchor){
        var clock=Stopwatch.StartNew();
        Func<bool> valid=()=>!closed&&current()&&Desktop.IsWindowVisible(w)&&!Desktop.IsIconic(w)&&Covered(w);
        while(valid()){
            bool last=clock.ElapsedMilliseconds>=350;
            if(await ExpandThumbnail(w,backdrop,backdropBounds,anchor,valid,Release,null,last))return true;
            if(last)break;
            await Task.Delay(16);
        }
        return false;
    }
    // Returns whether the compositor accepted a frame. Only a source that
    // never started may be retried, even if a later draw is interrupted.
    internal static async Task<bool> ExpandThumbnail(IntPtr w,TransitionSurface backdrop,Rectangle backdropBounds,Point origin,
        Func<bool> current,Action releaseSource=null,Action started=null,bool allowReveal=false){
        var placement=WindowFrame.DisplayBounds(w);
        if(placement.Width<=0||placement.Height<=0||!current())return false;
        var target=placement;
        target.Offset(-backdropBounds.Left,-backdropBounds.Top);
        var icon=new Point(origin.X-backdropBounds.Left,origin.Y-backdropBounds.Top);
        var clip=Rectangle.Union(target,new Rectangle(icon,new Size(1,1)));
        clip.Inflate(20,20);
        if(releaseSource!=null)releaseSource();
        // Keep a single complete, proportional surface. Sliced DWM rectangles
        // would be presented separately at slightly different scales.
        using(var preview=new WindowPreview(backdrop.Handle,w)){
            bool live=preview.Size.Width>0&&preview.Size.Height>0;
            if(!live&&!allowReveal)return false;
            bool submitted=false;
            bool finished=await ThumbnailMotion.Play(target,icon,current,(bounds,alpha)=>{
                if(!submitted&&WindowFrame.DisplayBounds(w)!=placement)return false;
                if(live)live=preview.Draw(bounds,null,alpha);
                if(!live&&!submitted&&!allowReveal)return false;
                if(!submitted){
                    using(var region=new Region(clip))backdrop.Clip(region);
                    if(started!=null)started();
                }
                if(!live)backdrop.Reveal(clip,target,bounds);
                submitted=true;
                return true;
            });
            if(finished)TransitionSurface.DwmFlush();
            return submitted;
        }
    }
    void Release(){lock(gate){if(held!=IntPtr.Zero){Recover(held,ownPid);held=IntPtr.Zero;}}}
    public void Dispose(){
        if(closed)return;closed=true;PostThreadMessage(listenerThread,0x12,IntPtr.Zero,IntPtr.Zero);found.TrySetResult(IntPtr.Zero);
        if(effect!=null)effect.Cancel();Release();DropBackdrop();
    }
}
