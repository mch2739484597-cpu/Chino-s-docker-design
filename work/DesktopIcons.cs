using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Interop;
using System.Windows.Threading;

internal sealed class DesktopIcons : IDisposable {
    [StructLayout(LayoutKind.Sequential)] struct XY { public int X,Y; }
    delegate IntPtr MouseCallback(int code,IntPtr message,IntPtr data);
    [StructLayout(LayoutKind.Sequential)] struct MouseEvent {public XY Position;public uint Data,Flags,Time;public UIntPtr Extra;}
    [DllImport("user32.dll")] static extern IntPtr SetWindowsHookEx(int kind,MouseCallback callback,IntPtr module,uint thread);
    [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr hook,int code,IntPtr msg,IntPtr data);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)] static extern IntPtr GetModuleHandle(string module);
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(XY point);
    [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr w,int flags);
    [DllImport("user32.dll")] static extern int GetMessageTime();
    [DllImport("user32.dll")] static extern uint GetDoubleClickTime();
    [DllImport("user32.dll")] static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr w,int cmd);
    const string Owner="LumaDock.HiddenIcons.Owner";
    internal static bool RecoverOwned(IntPtr list,int pid){
        if(Desktop.GetProp(list,Owner).ToInt64()!=pid)return false;
        Desktop.RemoveProp(list,Owner);
        return true;
    }
    readonly HwndSource source;
    readonly IntPtr dockHandle;
    readonly MouseCallback callback;
    IntPtr hook;
    Dispatcher mouseLoop;
    internal event Action<IntPtr> PointerDown;
    internal event Action<IntPtr> PressStarted;
    internal volatile Action LaunchInterrupted;
    internal volatile bool DockEnabled=true,EffectsEnabled=true,BarEnabled=true;
    void InterruptLaunch(){
        var action=LaunchInterrupted;
        if(action!=null)source.Dispatcher.BeginInvoke(DispatcherPriority.Send,action);
    }
    readonly Action toggleStart;
    readonly Action<int> volumeKey;
    bool muteHeld;
    readonly MouseCallback winKeyCallback;
    IntPtr keyHook;
    // Both Win keys share a gesture. Repeats and a change of foreground
    // between down and up must not change the owner or turn a chord into a tap.
    sealed class WinPress {
        int keys;
        internal bool Native,Chord;
        internal bool Active{get{return keys!=0;}}
        internal bool Held{get{return Active&&!Native;}}
        internal void Reset(){keys=0;}
        static int Bit(int key){return key==0x5b?1:2;}
        internal void Down(int key,bool native,bool modified){
            int bit=Bit(key);
            if(!Active){Native=native;Chord=modified;}
            else if((keys&bit)==0)Chord=true;
            keys|=bit;
        }
        internal bool Up(int key){
            int bit=Bit(key);
            if((keys&bit)==0)return false;
            keys&=~bit;
            return !Active&&!Native&&!Chord;
        }
    }
    readonly WinPress winPress=new WinPress();
    bool overviewTab;
    [DllImport("shell32.dll")] static extern int SHQueryUserNotificationState(out int state);
    static IntPtr exclusiveGame,queriedForeground;
    static long nextGameCheck;
    static int checkingGame;
    internal static void RefreshGameState(IntPtr foreground){
        long now=DateTime.UtcNow.Ticks;
        if(foreground==queriedForeground&&now<nextGameCheck)return;
        if(System.Threading.Interlocked.Exchange(ref checkingGame,1)!=0)return;
        queriedForeground=foreground;nextGameCheck=now+TimeSpan.TicksPerSecond;
        System.Threading.ThreadPool.QueueUserWorkItem(delegate{
            try{
                int state;
                bool exclusive=SHQueryUserNotificationState(out state)==0&&state==3&&Desktop.GetForegroundWindow()==foreground;
                System.Threading.Interlocked.Exchange(ref exclusiveGame,exclusive?foreground:IntPtr.Zero);
            }finally{System.Threading.Interlocked.Exchange(ref checkingGame,0);}
        });
    }
    internal static bool Exclusive(IntPtr h){
        return h!=IntPtr.Zero&&System.Threading.Interlocked.CompareExchange(ref exclusiveGame,IntPtr.Zero,IntPtr.Zero)==h&&h==Desktop.GetForegroundWindow();
    }
    internal static bool Fullscreen(IntPtr h){
        Desktop.Rect r;
        if(h==IntPtr.Zero||DesktopRoot(h)||Class(h)=="Shell_TrayWnd"||!Desktop.GetWindowRect(h,out r))return false;
        if(Exclusive(h)||FullscreenSession.ForegroundGameCoversMonitor(h))return true;
        var b=System.Windows.Forms.Screen.FromHandle(h).Bounds;
        return (Desktop.GetWindowLong(h,-16)&0xc00000)!=0xc00000&&
            r.Left<=b.Left+1&&r.Right>=b.Right-1&&r.Top<=b.Top+1&&r.Bottom>=b.Bottom-1;
    }
    // A maximized, custom-drawn desktop window can cover every monitor
    // pixel. Decide at key-down, before the next foreground poll can run.
    static bool UseNativeWinKey(IntPtr window){
        if(window==IntPtr.Zero)return false;
        if(Exclusive(window)||FullscreenSession.ForegroundGameCoversMonitor(window))return true;
        return !FullscreenSession.MaximizedFrame(window)&&Fullscreen(window);
    }
    static void MaskShellTap(){Desktop.keybd_event(MenuSignal,0,0,RemapTag);Desktop.keybd_event(MenuSignal,0,2,RemapTag);}
    const int StartHotkey=0x4c31;
    const byte MenuSignal=0xe8;
    [StructLayout(LayoutKind.Sequential)]struct KeyboardInput{
        public ushort Key,Scan;
        public uint Flags,Time;
        public UIntPtr Tag;
    }
    // INPUT includes the larger mouse union member on both x86 and x64.
    [StructLayout(LayoutKind.Explicit)]struct InputData{
        [FieldOffset(0)]public KeyboardInput Keyboard;
        [FieldOffset(0)]public MouseEvent Mouse;
    }
    [StructLayout(LayoutKind.Sequential)]struct Input{
        public uint Type;
        public InputData Data;
        public Input(int key,int scan,uint flags){
            Type=1;
            Data=new InputData{Keyboard=new KeyboardInput{Key=(ushort)key,Scan=(ushort)scan,Flags=flags,Tag=RemapTag}};
        }
    }
    [DllImport("user32.dll")]static extern uint SendInput(uint count,Input[] inputs,int size);
    static Input[] TapRelease(int key,int scan){
        const uint extended=1,up=2;
        return new[]{new Input(MenuSignal,0,0),new Input(MenuSignal,0,up),new Input(key,scan,extended|up)};
    }
    // Explorer has already received Win-down. Only replace a *bare* release
    // after the neutral key and the matching Win-up have been queued together.
    // A blocked or partial injection must let the real release through.
    static bool MaskRelease(int key,int scan){
        var inputs=TapRelease(key,scan);
        return SendInput((uint)inputs.Length,inputs,Marshal.SizeOf(typeof(Input)))==inputs.Length;
    }
    bool registeredSignal,startPending;
    int pendingTap,signalTap;
    bool CurrentTap(int tap){return DockEnabled&&tap==System.Threading.Volatile.Read(ref pendingTap);}
    void CancelTap(){System.Threading.Interlocked.Increment(ref pendingTap);}
    async void DispatchStart(int tap,bool masked){
        if(!CurrentTap(tap))return;
        // The focus hotkey must be sent outside the Win chord.
        for(int i=0;i<8&&(Desktop.GetAsyncKeyState(0x5b)<0||Desktop.GetAsyncKeyState(0x5c)<0);i++)
            await System.Threading.Tasks.Task.Delay(5);
        if(!masked){
            RunLog.Event("menu.win-release.fallback");
            for(int i=0;i<20&&CurrentTap(tap)&&!ShellBars.StartIsForeground();i++)
                await System.Threading.Tasks.Task.Delay(15);
        }
        if(!CurrentTap(tap))return;
        if(ShellBars.StartIsForeground()){
            ShellBars.DismissNativeStart();
            for(int i=0;i<18&&CurrentTap(tap)&&ShellBars.StartIsForeground();i++)
                await System.Threading.Tasks.Task.Delay(12);
        }
        if(!CurrentTap(tap))return;
        if(!registeredSignal){toggleStart();return;}
        signalTap=tap;startPending=true;
        MaskShellTap();
        await System.Threading.Tasks.Task.Delay(100);
        if(signalTap==tap&&startPending){startPending=false;if(CurrentTap(tap))toggleStart();}
    }
    IntPtr OnStartSignal(IntPtr h,int msg,IntPtr wp,IntPtr lp,ref bool handled){
        if(msg==0x312&&wp.ToInt32()==StartHotkey){
            handled=true;
            if(startPending){startPending=false;if(CurrentTap(signalTap))toggleStart();}
        }
        return IntPtr.Zero;
    }
    internal Action<int> OverviewRequested;
    static readonly UIntPtr RemapTag=new UIntPtr(0x4c554d41u);
    [StructLayout(LayoutKind.Sequential)]struct KeyEvent{public int Key,Scan,Flags,Time;public UIntPtr Tag;}
    static long shellShortcutAt;
    internal static bool RecentShellShortcut {get{return DateTime.UtcNow.Ticks-System.Threading.Interlocked.Read(ref shellShortcutAt)<TimeSpan.TicksPerSecond;}}
    IntPtr WinKey(int code,IntPtr msg,IntPtr data){
        if(code>=0){
            var key=(KeyEvent)Marshal.PtrToStructure(data,typeof(KeyEvent));
            if(key.Tag!=RemapTag){
                bool down=msg.ToInt32()==0x100||msg.ToInt32()==0x104;
                bool win=key.Key==0x5b||key.Key==0x5c;
                if(win||down&&(key.Key==0x1b&&Desktop.GetAsyncKeyState(0x11)<0||winPress.Active))
                    System.Threading.Interlocked.Exchange(ref shellShortcutAt,DateTime.UtcNow.Ticks);
                if(win){
                    if(down){
                        // A secure desktop switch may have consumed the last up.
                        // This hook sees the async state *before* the new down.
                        if(winPress.Active&&Desktop.GetAsyncKeyState(0x5b)>=0&&Desktop.GetAsyncKeyState(0x5c)>=0)
                            winPress.Reset();
                        bool firstDown=!winPress.Active;
                        if(firstDown)CancelTap();
                        bool native=firstDown&&(!DockEnabled||UseNativeWinKey(Desktop.GetForegroundWindow()));
                        bool modified=firstDown&&(Desktop.GetAsyncKeyState(0x10)<0||Desktop.GetAsyncKeyState(0x11)<0||Desktop.GetAsyncKeyState(0x12)<0);
                        winPress.Down(key.Key,native,modified);
                        if(firstDown&&!native)InterruptLaunch();
                    }else if(winPress.Up(key.Key)&&DockEnabled){
                        int tap=System.Threading.Volatile.Read(ref pendingTap);
                        bool masked=MaskRelease(key.Key,key.Scan);
                        source.Dispatcher.BeginInvoke(new Action(()=>DispatchStart(tap,masked)));
                        if(masked)return new IntPtr(1);
                    }
                    return CallNextHookEx(keyHook,code,msg,data);
                }
                if(down&&winPress.Held)winPress.Chord=true;
                if(key.Key==9&&!overviewTab&&(winPress.Active?winPress.Native:Fullscreen(Desktop.GetForegroundWindow())))
                    return CallNextHookEx(keyHook,code,msg,data);
                if(down)InterruptLaunch();
                if(down&&(key.Key==0x5d||(key.Key==0x79&&Desktop.GetAsyncKeyState(0x10)<0)))StartMenu(Desktop.GetForegroundWindow());
                if(watchingMenu&&!down&&(key.Key==13||key.Key==32||(key.Key>=0x30&&key.Key<=0x5a)))NotifyMenu(DesktopMenuSelected);
                if(key.Key==9 && !down && overviewTab){overviewTab=false;return new IntPtr(1);}
                if(DockEnabled && key.Key==9 && down && OverviewRequested!=null &&
                   Desktop.GetAsyncKeyState(0x11)>=0 && (winPress.Held || (key.Flags&0x20)!=0 || Desktop.GetAsyncKeyState(0x12)<0)){
                    if(!overviewTab){
                        int direction=winPress.Held?0:Desktop.GetAsyncKeyState(0x10)<0?-1:1;
                        overviewTab=true;MaskShellTap();
                        source.Dispatcher.BeginInvoke(new Action(()=>OverviewRequested(direction)));
                    }
                    return new IntPtr(1);
                }
                if(BarEnabled && volumeKey!=null && key.Key>=0xad && key.Key<=0xaf && !winPress.Held){
                    if(down && (key.Key!=0xad || !muteHeld)){
                        // The sink queues to the audio worker. Never wait on the Dock dispatcher.
                        try{volumeKey(key.Key);}
                        catch(Exception){return CallNextHookEx(keyHook,code,msg,data);}
                    }
                    if(key.Key==0xad)muteHeld=down;
                    return new IntPtr(1);
                }
            }
        }
        return CallNextHookEx(keyHook,code,msg,data);
    }
    internal static void NewDesktop(){
        Desktop.keybd_event(0x5b,0,0,RemapTag);Desktop.keybd_event(0x11,0,0,RemapTag);Desktop.keybd_event(0x44,0,0,RemapTag);
        Desktop.keybd_event(0x44,0,2,RemapTag);Desktop.keybd_event(0x11,0,2,RemapTag);Desktop.keybd_event(0x5b,0,2,RemapTag);
    }
    internal static void NativeVolumeKey(int key){
        Desktop.keybd_event((byte)key,0,0,RemapTag);Desktop.keybd_event((byte)key,0,2,RemapTag);
    }
    internal event Action DesktopMenuOpened,DesktopMenuSelected,DesktopMenuCancelled;
    bool watchingMenu;
    int menuOwner;
    XY menuPress;
    bool menuClick;
    internal Action DesktopDropped;
    bool desktopPress;
    XY dragStart;
    internal static bool DesktopRoot(IntPtr root){string cls=Class(root);return cls=="Progman"||cls=="WorkerW";}
    void NotifyMenu(Action action){if(action!=null)source.Dispatcher.BeginInvoke(action);}
    void StartMenu(IntPtr root){
        watchingMenu=DockEnabled&&DesktopRoot(root);
        if(watchingMenu)Desktop.GetWindowThreadProcessId(root,out menuOwner);
        NotifyMenu(watchingMenu?DesktopMenuOpened:DesktopMenuCancelled);
    }
    bool first,registered;
    XY last;
    int lastTime;
    readonly int pid=Process.GetCurrentProcess().Id;
    internal bool Registered {get{return registered;}}
    internal DesktopIcons(HwndSource source,Action toggleStart=null,Action<int> volumeKey=null){
        this.volumeKey=volumeKey;
        this.toggleStart=toggleStart;winKeyCallback=WinKey;
        fadeTimer.Tick+=FadeFrame;
        this.source=source;dockHandle=source.Handle;callback=ObserveClick;
        if(toggleStart!=null){
            registeredSignal=Desktop.RegisterHotKey(dockHandle,StartHotkey,0,MenuSignal);
            if(registeredSignal)source.AddHook(OnStartSignal);
        }
        using(var ready=new System.Threading.ManualResetEvent(false)){
            var thread=new System.Threading.Thread(delegate(){
                mouseLoop=Dispatcher.CurrentDispatcher;
                hook=SetWindowsHookEx(14,callback,GetModuleHandle(null),0);registered=hook!=IntPtr.Zero;
                if(toggleStart!=null)keyHook=SetWindowsHookEx(13,winKeyCallback,GetModuleHandle(null),0);
                ready.Set();
                if(registered||keyHook!=IntPtr.Zero){
                    Dispatcher.Run();
                    if(keyHook!=IntPtr.Zero)UnhookWindowsHookEx(keyHook);
                    if(registered)UnhookWindowsHookEx(hook);
                }
            });thread.IsBackground=true;thread.Start();ready.WaitOne();
        }
    }
    static string Class(IntPtr w){var b=new StringBuilder(96);Desktop.GetClassName(w,b,96);return b.ToString();}
    internal static IntPtr List(){
        IntPtr result=IntPtr.Zero;
        Desktop.EnumWindows(delegate(IntPtr w,IntPtr unused){
            string cls=Class(w);if(cls!="WorkerW"&&cls!="Progman")return true;
            var view=Desktop.FindWindowEx(w,IntPtr.Zero,"SHELLDLL_DefView",null);
            if(view!=IntPtr.Zero)result=Desktop.FindWindowEx(view,IntPtr.Zero,"SysListView32",null);
            return result==IntPtr.Zero;
        },IntPtr.Zero);return result;
    }
    internal event Action<IntPtr,bool> CaptionPressed;
    internal event Action<IntPtr> CaptionHovered,CaptionReleased;
    IntPtr pressedCaption;
    sealed class MinButton { internal IntPtr Window; internal Rect Bounds; }
    volatile MinButton hotButton;
    int probing,probeTime,lastHoverCheck;
    void ProbeButton(IntPtr root,XY p){
        Desktop.Rect r;
        if(root==IntPtr.Zero||!Desktop.GetWindowRect(root,out r)||p.Y>r.Top+105||p.X<r.Right-(r.Right-r.Left)/2)return;
        if(unchecked((uint)(Environment.TickCount-probeTime))<80||System.Threading.Interlocked.Exchange(ref probing,1)!=0)return;
        probeTime=Environment.TickCount;
        if(CaptionHovered!=null)CaptionHovered(root);
        System.Threading.Tasks.Task.Run(()=>{
            try{
                var element=AutomationElement.FromPoint(new Point(p.X,p.Y));
                for(int depth=0;depth<4&&element!=null;depth++){
                    var v=element.Current;var bounds=v.BoundingRectangle;
                    string name=(v.Name??"").Trim(), id=(v.AutomationId??"").ToLowerInvariant();
                    if(v.IsEnabled && bounds.Width>0 && bounds.Height>0 && bounds.Width<=150 && bounds.Height<=105 &&
                       (name=="最小化"||name=="最小化窗口"||name.Equals("Minimize",StringComparison.OrdinalIgnoreCase)||name.Equals("Minimize window",StringComparison.OrdinalIgnoreCase)||id=="minimizebutton"||id=="minimize")){
                        if(GetAncestor(WindowFromPoint(p),2)==root)hotButton=new MinButton{Window=root,Bounds=bounds};
                        break;
                    }
                    element=TreeWalker.ControlViewWalker.GetParent(element);
                }
            }catch(Exception){}finally{System.Threading.Interlocked.Exchange(ref probing,0);}
        });
    }
    bool IsMinimize(IntPtr root,XY point){
        if(!EffectsEnabled || !MinimizeEffect.Ready || CaptionPressed==null || root==IntPtr.Zero)return false;
        int owner;Desktop.GetWindowThreadProcessId(root,out owner);
        Desktop.Rect r;
        if(owner==pid||!Desktop.GetWindowRect(root,out r)||point.Y>r.Top+105)return false;
        var hot=hotButton;
        return hot!=null && hot.Window==root && hot.Bounds.Contains(point.X,point.Y);
    }
    internal Action<int,int> ShortcutPointer;
    IntPtr ObserveClick(int code,IntPtr message,IntPtr data){
        if(code>=0&&ShortcutPointer!=null&&DesktopShortcutArrows.HasHoles)
            ShortcutPointer(Marshal.ReadInt32(data),Marshal.ReadInt32(data,4));
        int msg=message.ToInt32();
        if(code>=0&&LaunchInterrupted!=null&&(msg==0x204||msg==0x207||msg==0x20a||msg==0x20b||msg==0x20e))InterruptLaunch();
        if(code>=0 && msg==0x200 && EffectsEnabled && CaptionPressed!=null){
            var point=((MouseEvent)Marshal.PtrToStructure(data,typeof(MouseEvent))).Position;
            var cached=hotButton;
            if(cached!=null&&!cached.Bounds.Contains(point.X,point.Y))hotButton=cached=null;
            if(unchecked((uint)(Environment.TickCount-lastHoverCheck))>=80){
                lastHoverCheck=Environment.TickCount;
                var root=GetAncestor(WindowFromPoint(point),2);
                if(cached==null||cached.Window!=root){hotButton=null;ProbeButton(root,point);}
            }
        }
        if(code>=0&&(msg==0x201||msg==0x204||msg==0x207)){
            CancelTap();
            if(winPress.Held)winPress.Chord=true;
        }
        if(code>=0&&msg==0x204){
            var p=((MouseEvent)Marshal.PtrToStructure(data,typeof(MouseEvent))).Position;
            StartMenu(GetAncestor(WindowFromPoint(p),2));
        }
        if(code>=0&&watchingMenu&&msg==0x201){
            menuPress=((MouseEvent)Marshal.PtrToStructure(data,typeof(MouseEvent))).Position;
            var root=GetAncestor(WindowFromPoint(menuPress),2);
            string cls=Class(root);
            int owner;Desktop.GetWindowThreadProcessId(root,out owner);
            menuClick=owner==menuOwner||cls=="#32768"||cls=="Xaml_WindowedPopupClass"||cls=="Microsoft.UI.Content.PopupWindowSiteBridge"||
                cls=="Windows.UI.Core.CoreWindow"||cls=="XamlExplorerHostIslandWindow"||DesktopRoot(root);
            if(!menuClick){watchingMenu=false;NotifyMenu(DesktopMenuCancelled);}
        }
        if(code>=0&&watchingMenu&&menuClick&&msg==0x202){
            menuClick=false;
            var p=((MouseEvent)Marshal.PtrToStructure(data,typeof(MouseEvent))).Position;
            if(Math.Abs(p.X-menuPress.X)>GetSystemMetrics(68)||Math.Abs(p.Y-menuPress.Y)>GetSystemMetrics(69)){
                watchingMenu=false;NotifyMenu(DesktopMenuCancelled);
            }else NotifyMenu(DesktopMenuSelected);
        }
        if(code>=0&&message.ToInt32()==0x201){
            var mouse=(MouseEvent)Marshal.PtrToStructure(data,typeof(MouseEvent));
            var p=mouse.Position;int time=unchecked((int)mouse.Time);
            var hit=WindowFromPoint(p);
            IntPtr root=GetAncestor(hit,2);
            desktopPress=DockEnabled&&DesktopRoot(root);dragStart=p;
            if(root!=dockHandle)InterruptLaunch();
            Desktop.Rect rect;
            if(EffectsEnabled && CaptionPressed!=null && Desktop.GetWindowRect(root,out rect)){
                double dpi=Math.Max(96u,Desktop.WindowDpi(root))/96.0;
                double right=(rect.Right-p.X)/dpi,top=(p.Y-rect.Top)/dpi;
                if(right>=30&&right<=200&&top>=0&&top<=47){
                    int owner;Desktop.GetWindowThreadProcessId(root,out owner);
                    if(owner!=pid){pressedCaption=root;CaptionPressed(root,IsMinimize(root,p));}
                }
            }
            if(PressStarted!=null)PressStarted(root);
            source.Dispatcher.BeginInvoke(new Action(()=>{if(PointerDown!=null)PointerDown(root);if(DockEnabled)Click(p,time);}));
        }
        if(code>=0 && msg==0x202 && desktopPress){
            desktopPress=false;
            var end=((MouseEvent)Marshal.PtrToStructure(data,typeof(MouseEvent))).Position;
            if(Math.Abs(end.X-dragStart.X)>=GetSystemMetrics(68)||Math.Abs(end.Y-dragStart.Y)>=GetSystemMetrics(69))NotifyMenu(DesktopDropped);
        }
        if(code>=0 && msg==0x202 && pressedCaption!=IntPtr.Zero){
            var window=pressedCaption;pressedCaption=IntPtr.Zero;
            if(CaptionReleased!=null)source.Dispatcher.BeginInvoke(new Action(()=>CaptionReleased(window)));
        }
        return CallNextHookEx(hook,code,message,data);
    }
    void Click(XY p,int now){
        var target=WindowFromPoint(p);var root=GetAncestor(target,2);string cls=Class(root);
        if(cls!="WorkerW" && cls!="Progman"){first=false;return;}
        bool pair=first && unchecked((uint)(now-lastTime))<=GetDoubleClickTime()
            && Math.Abs(p.X-last.X)<=Math.Max(1,GetSystemMetrics(36)/2) && Math.Abs(p.Y-last.Y)<=Math.Max(1,GetSystemMetrics(37)/2);
        first=!pair;last=p;lastTime=now;
        if(!pair)return;
        var icons=List();if(icons==IntPtr.Zero)return;
        if(!Desktop.IsWindowVisible(icons)||Blank(p,icons))Toggle();
    }
    static bool Blank(XY p,IntPtr icons){
        try{
            var at=new Point(p.X,p.Y);
            var cache=new CacheRequest();cache.Add(AutomationElement.BoundingRectangleProperty);
            AutomationElementCollection items;
            using(cache.Activate()){
                items=AutomationElement.FromHandle(icons).FindAll(TreeScope.Children,
                    new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.ListItem));
            }
            if(items.Count==0){
                var node=AutomationElement.FromPoint(at);return node!=null && node.Current.NativeWindowHandle==icons.ToInt32();
            }
            foreach(AutomationElement item in items)if(item.Cached.BoundingRectangle.Contains(at))return false;
            return true;
        }catch(ElementNotAvailableException){}catch(COMException){}catch(InvalidOperationException){}
        return false;
    }
    TransitionSurface fading;
    readonly DispatcherTimer fadeTimer=new DispatcherTimer(DispatcherPriority.Render){Interval=TimeSpan.FromMilliseconds(12)};
    readonly Stopwatch fadeClock=new Stopwatch();
    int revealLead;
    double fadeElapsed;
    internal bool FadeInProgress {get{return fading!=null;}}
    void StopFade(){
        fadeTimer.Stop();if(fading!=null){fading.Dispose();fading=null;}
    }
    void FadeFrame(object sender,EventArgs args){
        if(fading==null)return;
        // Login can keep the dispatcher busy beyond the entire nominal duration.
        // Advance by visible frames so the first tick cannot discard the transition.
        double frame=fadeClock.Elapsed.TotalMilliseconds;fadeClock.Restart();
        fadeElapsed+=Math.Min(frame,40);
        double elapsed=fadeElapsed-revealLead;
        if(elapsed<=0)return;
        double t=Math.Min(1,elapsed/420);
        if(t>=1){StopFade();return;}
        try{fading.Opacity=1-t*t*(3-2*t);}catch(System.ComponentModel.Win32Exception){StopFade();}
    }
    readonly System.Collections.Generic.List<System.Drawing.Rectangle> iconBounds=new System.Collections.Generic.List<System.Drawing.Rectangle>();
    void ReadIconBounds(IntPtr list){
            iconBounds.Clear();
            var cache=new CacheRequest();cache.Add(AutomationElement.BoundingRectangleProperty);
            AutomationElementCollection items;
            using(cache.Activate())items=AutomationElement.FromHandle(list).FindAll(TreeScope.Children,
                new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.ListItem));
            var screen=System.Windows.Forms.SystemInformation.VirtualScreen;
            foreach(AutomationElement item in items){
                var r=item.Cached.BoundingRectangle;
                if(r.IsEmpty||r.Width<1||r.Height<1)continue;
                var box=System.Drawing.Rectangle.Intersect(screen,System.Drawing.Rectangle.FromLTRB((int)Math.Floor(r.Left)-2,(int)Math.Floor(r.Top)-2,(int)Math.Ceiling(r.Right)+2,(int)Math.Ceiling(r.Bottom)+2));
                if(box.Width==0||box.Height==0)continue;
                iconBounds.Add(box);
            }
    }
    TransitionSurface CaptureIcons(IntPtr list,bool visible){
        if(visible){
            try{ReadIconBounds(list);}
            catch(ElementNotAvailableException){iconBounds.Clear();}
            catch(COMException){iconBounds.Clear();}
            catch(InvalidOperationException){iconBounds.Clear();}
        }
        var bounds=System.Drawing.Rectangle.Empty;
        foreach(var box in iconBounds)bounds=bounds.IsEmpty?box:System.Drawing.Rectangle.Union(bounds,box);
        var root=GetAncestor(list,2);
        var after=Desktop.GetWindow(root,3);
        if(bounds.IsEmpty){
            // Explorer may expose the list before its accessibility children at sign-in.
            Desktop.Rect rect;if(!Desktop.GetWindowRect(list,out rect))return null;
            bounds=System.Drawing.Rectangle.Intersect(System.Windows.Forms.SystemInformation.VirtualScreen,
                System.Drawing.Rectangle.FromLTRB(rect.Left,rect.Top,rect.Right,rect.Bottom));
            if(bounds.Width<=0||bounds.Height<=0)return null;
            return TransitionSurface.TakeSnapshot(bounds,null,after,false,true);
        }
        var region=new System.Drawing.Region();region.MakeEmpty();
        foreach(var box in iconBounds){var local=box;local.Offset(-bounds.Left,-bounds.Top);region.Union(local);}
        return TransitionSurface.TakeSnapshot(bounds,region,after,false,true);
    }
    internal void Toggle(){
        IntPtr list=List();
        if(list==IntPtr.Zero)return;
        bool visible=Desktop.IsWindowVisible(list);
        if(!visible && Desktop.GetProp(list,Owner)!=new IntPtr(pid))return;
        // Capture the current composited frame first, even when reversing a fade.
        var previous=fading;fading=null;fadeTimer.Stop();
        try{if(DockSettings.AnimationsEnabled)fading=CaptureIcons(list,visible);}catch(Exception){}
        if(previous!=null)previous.Dispose();
        if(visible){
            if(!Desktop.SetProp(list,Owner,new IntPtr(pid))){StopFade();return;}
            ShowWindow(list,0);
        }else{
            ShowWindow(list,8);RecoverOwned(list,pid);
            Desktop.RedrawWindow(list,IntPtr.Zero,IntPtr.Zero,0x0181);
        }
        // Explorer repaints the restored rows over several compositor frames.
        revealLead=visible?0:190;
        if(fading!=null){TransitionSurface.DwmFlush();fadeElapsed=0;fadeClock.Restart();fadeTimer.Start();}
    }
    internal void RestoreVisibility(){
        StopFade();
        IntPtr list=List();
        if(list!=IntPtr.Zero && RecoverOwned(list,pid))ShowWindow(list,8);
    }
    public void Dispose(){
        DockEnabled=false;CancelTap();startPending=false;
        if(registeredSignal){Desktop.UnregisterHotKey(dockHandle,StartHotkey);source.RemoveHook(OnStartSignal);registeredSignal=false;}
        RestoreVisibility();
        if(registered||keyHook!=IntPtr.Zero)mouseLoop.BeginInvokeShutdown(DispatcherPriority.Send);
    }
}
