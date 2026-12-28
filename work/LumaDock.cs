using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using System.Windows.Media.Animation;

[assembly:System.Reflection.AssemblyVersion("2.4.0.0")]
[assembly:System.Reflection.AssemblyFileVersion("2.4.0.0")]
[assembly:System.Reflection.AssemblyInformationalVersion("2.4.0")]
[assembly:System.Reflection.AssemblyTitle("Chino Docker design")]
[assembly:System.Reflection.AssemblyProduct("Chino Docker design")]

internal static class Desktop {
    [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr hwnd);
    static bool legacyDpi;
    internal static uint WindowDpi(IntPtr hwnd){
        if(!legacyDpi)try{return Math.Max(96u,GetDpiForWindow(hwnd));}catch(EntryPointNotFoundException){legacyDpi=true;}
        using(var g=System.Drawing.Graphics.FromHwnd(IntPtr.Zero))return (uint)Math.Max(96,g.DpiX);
    }
    internal static async System.Threading.Tasks.Task<T> Result<T>(Windows.Foundation.IAsyncOperation<T> operation,int limit=60){
        try{
            for(int i=0;i<limit && operation.Status==Windows.Foundation.AsyncStatus.Started;i++)
                await System.Threading.Tasks.Task.Delay(50);
            if(operation.Status==Windows.Foundation.AsyncStatus.Started)throw new TimeoutException();
            return operation.GetResults();
        }finally{
            if(operation.Status==Windows.Foundation.AsyncStatus.Started)operation.Cancel();else operation.Close();
        }
    }
    internal delegate bool Callback(IntPtr hwnd, IntPtr parameter);
    [DllImport("user32.dll")] internal static extern bool EnumWindows(Callback callback, IntPtr parameter);
    [DllImport("user32.dll")] internal static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] internal static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")] internal static extern bool ShowWindowAsync(IntPtr hwnd, int command);
    [DllImport("user32.dll")] internal static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll")] internal static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] internal static extern IntPtr GetWindow(IntPtr hwnd, int command);
    [DllImport("user32.dll")] internal static extern int GetWindowLong(IntPtr hwnd, int index);
    [DllImport("user32.dll")] internal static extern uint GetWindowThreadProcessId(IntPtr hwnd, out int pid);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] internal static extern int GetWindowText(IntPtr hwnd, StringBuilder text,int length);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] internal static extern int GetClassName(IntPtr hwnd,StringBuilder text,int length);
    [DllImport("user32.dll")] internal static extern bool EnumChildWindows(IntPtr parent,Desktop.Callback visitor,IntPtr data);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] internal static extern IntPtr FindWindow(string name,string title);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] internal static extern IntPtr FindWindowEx(IntPtr parent,IntPtr after,string cls,string title);
    [DllImport("user32.dll")] internal static extern IntPtr GetAncestor(IntPtr hwnd,uint flags);
    [DllImport("user32.dll")] internal static extern IntPtr WindowFromPoint(System.Drawing.Point point);
    [DllImport("user32.dll")] internal static extern bool IsWindowEnabled(IntPtr hwnd);
    [DllImport("user32.dll")] internal static extern bool IsZoomed(IntPtr h);
    [DllImport("user32.dll")] internal static extern bool IsHungAppWindow(IntPtr h);
    [DllImport("user32.dll")] internal static extern bool GetWindowDisplayAffinity(IntPtr window,out uint affinity);
    [DllImport("user32.dll")] internal static extern bool AllowSetForegroundWindow(int pid);
    [DllImport("user32.dll")] internal static extern int SetWindowLong(IntPtr h,int index,int value);
    [DllImport("user32.dll")] internal static extern bool SetWindowPos(IntPtr h,IntPtr after,int x,int y,int w,int height,uint flags);
    [DllImport("user32.dll")] internal static extern bool SetLayeredWindowAttributes(IntPtr h,uint key,byte alpha,uint flags);
    [DllImport("user32.dll")] internal static extern int SetWindowRgn(IntPtr h,IntPtr region,bool redraw);
    [DllImport("user32.dll")] internal static extern bool RedrawWindow(IntPtr w,IntPtr rect,IntPtr region,uint flags);
    [DllImport("user32.dll")] internal static extern IntPtr GetDC(IntPtr h);
    [DllImport("user32.dll")] internal static extern int ReleaseDC(IntPtr h,IntPtr dc);
    [DllImport("user32.dll")] internal static extern bool PrintWindow(IntPtr window,IntPtr dc,uint flags);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] internal static extern IntPtr GetProp(IntPtr w,string name);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] internal static extern bool SetProp(IntPtr w,string name,IntPtr value);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] internal static extern IntPtr RemoveProp(IntPtr w,string name);
    [DllImport("user32.dll")] internal static extern bool RegisterHotKey(IntPtr h,int id,uint modifiers,uint key);
    [DllImport("user32.dll")] internal static extern bool UnregisterHotKey(IntPtr h,int id);
    [DllImport("user32.dll")] internal static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] internal static extern void keybd_event(byte key,byte scan,uint flags,UIntPtr tag);
    [DllImport("user32.dll")] internal static extern bool UnhookWinEvent(IntPtr hook);
    [DllImport("user32.dll")] internal static extern int GetMenuItemCount(IntPtr menu);
    [DllImport("user32.dll")] internal static extern uint GetClipboardSequenceNumber();
    [DllImport("dwmapi.dll")] internal static extern int DwmGetWindowAttribute(IntPtr hwnd,int key,out int result,int size);
    [StructLayout(LayoutKind.Sequential)] internal struct Rect { public int Left,Top,Right,Bottom; }
    [DllImport("user32.dll")] internal static extern bool GetWindowRect(IntPtr hwnd,out Rect bounds);
}

internal sealed partial class Dock : Window {
    sealed class Entry {
        public string AppId, Title, Path, PreviewPath, Glyph, Upper, Lower,AppPath,Builtin,LaunchPath;
        public IntPtr Handle;
        public int ProcessId;
        public Action Open;
        public bool Pinned;
        public string FixedId,OrderKey;
        public string GroupKey;
        public DockPreview.Item[] Members=DockPreview.NoItems;
        public Entry Copy(){return (Entry)MemberwiseClone();}
        public Entry(string title,string glyph,string upper,string lower,Action open) {
            Title=title; Glyph=glyph; Upper=upper; Lower=lower; Open=open;
        }
    }
    readonly StackPanel row=new StackPanel {Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Bottom};
    readonly Grid dockFace=new Grid{HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Bottom};
    readonly Grid appSlot=new Grid();
    readonly Grid statusSlot=new Grid{Height=44,VerticalAlignment=VerticalAlignment.Center,Background=Brushes.Transparent,Visibility=Visibility.Collapsed};
    readonly Border statusDivider=new Border{Width=1,Height=30,Margin=new Thickness(5,0,6,0),VerticalAlignment=VerticalAlignment.Center,
        Background=Brush("#80FFFFFF"),Visibility=Visibility.Collapsed};
    readonly List<Entry> overflowEntries=new List<Entry>();
    bool dockStatusVisible,resetShelfWidth;
    double appZoomRoom;
    readonly Border shelf=new Border();
    internal FrameworkElement StatusBarBackdrop {get{return shelf;}}
    readonly ScaleTransform shelfScale=new ScaleTransform();
    double baseWidth;
    readonly List<FrameworkElement> tiles=new List<FrameworkElement>();
    readonly List<string> pins=new List<string>();
    readonly Dictionary<string,Entry> launchedPins=new Dictionary<string,Entry>(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string,System.Drawing.Rectangle> lastPinBounds=new Dictionary<string,System.Drawing.Rectangle>(StringComparer.OrdinalIgnoreCase);
    readonly HashSet<string> hiddenDefaults=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string,string> pinNames=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string,ImageSource> icons=new Dictionary<string,ImageSource>(StringComparer.OrdinalIgnoreCase);
    readonly string folder=System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"LumaDock");
    readonly DispatcherTimer refresh=new DispatcherTimer {Interval=TimeSpan.FromSeconds(1)};
    bool animating,refreshing,closing,launchedAtLogon;
    readonly Stopwatch animationClock=new Stopwatch();
    string signature=null,tileLayout;
    ContextMenu activeDockMenu;
    bool changingTaskbarPin;
    string pendingPinNotice;
    bool menuOpen {get{return Controller.activeDockMenu!=null&&Controller.activeDockMenu.IsOpen;}}
    double unit=44;
    readonly bool preview;
    DesktopIcons desktopIcons;
    readonly DesktopShortcutArrows shortcutArrows=new DesktopShortcutArrows();
    DesktopLayout desktopLayout;
    DockPreview hoverPreview;
    Island island;
    VolumeHud volumeHud;
    readonly AudioStatus.VolumeFeed volumeKeys;
    ShellBars status;
    bool replacesTaskbar,guardReady,initialized;
    IntPtr configuredTaskbar;
    DockFeature features;
    DockSettings settingsWindow;
    static readonly Lazy<System.Drawing.Icon> appIcon=new Lazy<System.Drawing.Icon>(()=>System.Drawing.Icon.ExtractAssociatedIcon(System.Reflection.Assembly.GetExecutingAssembly().Location));
    System.Windows.Forms.NotifyIcon recoveryIcon;
    bool Enabled(DockFeature feature){return (features&feature)!=0;}
    ScreenEdge upperEdge;
    readonly DispatcherTimer edgeTimer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(100)};
    readonly TranslateTransform edgeSlide=new TranslateTransform();
    readonly int ownPid=Process.GetCurrentProcess().Id;
    IntPtr lastApplication,pressedApp;
    TileSlot pressedTile;
    System.Drawing.Point pressedAt,pressedOrigin;
    readonly List<IntPtr> recentApplications=new List<IntPtr>();
    WindowOverview overview;
    WindowEvents windowEvents;
    LaunchTransition opening;
    int selection;
    MessageBanners banners;
    readonly Dictionary<IntPtr,FrameworkElement> windowTiles=new Dictionary<IntPtr,FrameworkElement>();
    readonly Dictionary<IntPtr,Entry> hiddenMinimized=new Dictionary<IntPtr,Entry>();
    bool maximized,dockHidden;
    DateTime keepDockUntil;
    int tintTicks;
    Color? lastTint;
    static SolidColorBrush Brush(string hex) { return new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)); }
    void EndLaunch(LaunchTransition stage){
        if(stage==null)return;
        if(opening==stage){
            opening=null;
            if(desktopIcons!=null)desktopIcons.LaunchInterrupted=null;
            if(windowEvents!=null)windowEvents.LaunchWindowShown=null;
        }
        stage.Dispose();
    }
    void TrackLaunch(LaunchTransition stage,IntPtr expected=default(IntPtr)){
        opening=stage;
        windowEvents.LaunchWindowShown=stage.FallbackWindowShown;
        desktopIcons.LaunchInterrupted=()=>{if(opening==stage){selection++;EndLaunch(stage);}};
        System.Drawing.Rectangle prior;
        lastPinBounds.TryGetValue(stage.Key??"",out prior);
        stage.CoverLaunch(expected,prior,new WindowInteropHelper(ShelfAt(stage.Origin)).Handle);
    }
    static readonly string taskManagerPath=System.IO.Path.Combine(Environment.SystemDirectory,"Taskmgr.exe");
    static readonly Lazy<string> taskManagerId=new Lazy<string>(()=>TaskbarList.Identify(IntPtr.Zero,taskManagerPath,null).Id);
    static IntPtr TaskManagerWindow(){
        var w=Desktop.FindWindow("TaskManagerWindow",null);
        int pid;
        return Desktop.GetWindowThreadProcessId(w,out pid)!=0&&Same(taskManagerPath,WindowIdentity.Executable(w,pid))?w:IntPtr.Zero;
    }
    bool startingTaskManager,openingQq,openingWeChat;
    IntPtr lastQqChat;
    int lastQqPid;
    System.Threading.Tasks.Task<IntPtr> qqIdentification;
    async System.Threading.Tasks.Task<bool> ReopenQq(string key,System.Drawing.Point origin){
        var owners=ChatActivation.Processes("QQ");
        if(owners.Count==0){lastQqChat=IntPtr.Zero;return false;}
        int request=++selection;
        EndLaunch(opening);
        var visible=ChatActivation.VisibleQq(owners);
        IntPtr chat=IntPtr.Zero;
        int pid;
        bool known=lastQqChat!=IntPtr.Zero&&Desktop.GetWindowThreadProcessId(lastQqChat,out pid)!=0&&
            pid==lastQqPid&&ChatActivation.QqWindow(lastQqChat,owners);
        if(known&&visible.Contains(lastQqChat))chat=lastQqChat;
        else if(!known&&visible.Count!=0){
            // Inspect accessibility only on first contact with an existing session.
            // A busy Electron renderer must never block the Dock or accumulate scans.
            if(qqIdentification==null||qqIdentification.IsCompleted)
                qqIdentification=System.Threading.Tasks.Task.Run(()=>visible.FirstOrDefault(ChatActivation.ChatList));
            var scan=qqIdentification;
            if(await System.Threading.Tasks.Task.WhenAny(scan,System.Threading.Tasks.Task.Delay(220))==scan){
                var candidate=await scan;
                if(visible.Contains(candidate)&&Desktop.IsWindowVisible(candidate)&&ChatActivation.QqWindow(candidate,owners))chat=candidate;
            }
        }
        if(request!=selection||closing)return true;
        if(chat!=IntPtr.Zero){
            lastQqChat=chat;Desktop.GetWindowThreadProcessId(chat,out lastQqPid);
            FocusWindow(chat,origin);
            return true;
        }
        bool animate=windowEvents!=null&&DockSettings.AnimationsEnabled;
        var before=new HashSet<IntPtr>(visible.Where(w=>!Desktop.IsIconic(w)));
        LaunchTransition stage=null;
        try{
            if(animate){
                windowEvents.Cancel();
                stage=new LaunchTransition(key,origin,before,w=>!before.Contains(w)&&(Desktop.IsWindowVisible(w)||known&&w==lastQqChat)&&ChatActivation.QqWindow(w,owners),guardReady);
                if(known)stage.PrepareHidden(lastQqChat);
                TrackLaunch(stage,known?lastQqChat:IntPtr.Zero);
            }
            if(!await System.Threading.Tasks.Task.Run(()=>QqTray.Open(owners))){
                var login=visible.FirstOrDefault(w=>Desktop.IsWindowVisible(w)&&ChatActivation.QqWindow(w,owners));
                if(login!=IntPtr.Zero&&request==selection)FocusWindow(login);
                return true;
            }
            if(request!=selection||closing)return true;
            if(stage==null)return true;
            chat=await stage.WaitForWindow(4500,known?lastQqChat:IntPtr.Zero);
            if(chat==IntPtr.Zero||request!=selection||closing)return true;
            lastQqChat=chat;Desktop.GetWindowThreadProcessId(chat,out lastQqPid);
            Func<bool> current=()=>request==selection&&!closing;
            Action raise=()=>{if(Desktop.IsWindowVisible(chat))RestoreAndRaise(chat,request);};
            await stage.Expand(chat,current,raise,300,windowEvents.Frame(chat));
        }finally{EndLaunch(stage);}
        return true;
    }
    async System.Threading.Tasks.Task<bool> WakeWeChat(string key,IntPtr chat,System.Drawing.Point origin){
        var owners=ChatActivation.Processes("微信");
        if(owners.Count==0)return false;
        int targetPid=0;
        if(chat!=IntPtr.Zero)Desktop.GetWindowThreadProcessId(chat,out targetPid);
        string handler=AssociatedExecutable("weixin");
        bool useProtocol=ChatActivation.IsWeChatTarget(handler,null)&&owners.Any(pid=>
            (targetPid==0||pid==targetPid)&&Same(handler,WindowIdentity.Executable(IntPtr.Zero,pid)));
        int request=++selection;
        EndLaunch(opening);
        LaunchTransition stage=null;
        try{
            if(windowEvents!=null&&DockSettings.AnimationsEnabled){
                windowEvents.Cancel();
                var before=new HashSet<IntPtr>();
                Desktop.EnumWindows((w,p)=>{if(Desktop.IsWindowVisible(w)&&!Desktop.IsIconic(w))before.Add(w);return true;},IntPtr.Zero);
                stage=new LaunchTransition(key,origin,before,w=>{
                    int pid;Desktop.GetWindowThreadProcessId(w,out pid);
                    return owners.Contains(pid)&&WeChatVisualPreview.ClientWindow(w);
                },mayStage:false,requireUnshown:true);
                TrackLaunch(stage,chat);
            }
            // Give the logged-in client its own activation event. Showing a hidden Qt
            // HWND directly can leave the chat painted but unable to handle clicks.
            var wake=System.Threading.Tasks.Task.Run(()=>ChatActivation.WakeWeChat(useProtocol?handler:null));
            if(stage!=null){
                var shown=stage.WaitForWindow(4500,chat);
                if(await System.Threading.Tasks.Task.WhenAny(wake,shown)==wake&&!await wake)return request!=selection||closing;
                var h=await shown;
                if(h==IntPtr.Zero||request!=selection||closing)return true;
                if(Desktop.IsWindowVisible(h)){
                    Func<bool> current=()=>request==selection&&!closing&&Desktop.IsWindowVisible(h);
                    await stage.Expand(h,current,()=>{if(current())ActivateWindow(h);},220,windowEvents.Frame(h));
                }
                return true;
            }
            if(await System.Threading.Tasks.Task.WhenAny(wake,System.Threading.Tasks.Task.Delay(1250))!=wake)return true;
            return await wake||request!=selection||closing;
        }finally{EndLaunch(stage);}
    }
    async void Launch(string path,string args="",System.Drawing.Point? origin=null,bool accountLogin=false){
        if(BlockTabletLaunch(path,args))return;
        RunLog.Event("application.launch-request");
        string key=path;
        if(!origin.HasValue&&pins.Contains(key,StringComparer.OrdinalIgnoreCase))origin=PinOrigin("pin/"+key);
        if(TaskbarList.ShellId(path)!=null){args=path;path="explorer.exe";}
        string shellId=TaskbarList.ShellId(args);
        bool qq=(String.IsNullOrEmpty(args)||shellId!=null)&&ChatActivation.IsQqTarget(PinExecutable(path),shellId);
        bool wx=(String.IsNullOrEmpty(args)||shellId!=null)&&ChatActivation.IsWeChatTarget(PinExecutable(shellId==null?path:args),shellId);
        if(!accountLogin&&(wx||qq)&&ReturnToCall(wx?"微信":"QQ"))return;
        if(wx&&!accountLogin){
            if(openingWeChat)return;
            var chat=ChatActivation.WeChatMain();
            if(chat==IntPtr.Zero||!Desktop.IsWindowVisible(chat)){
                openingWeChat=true;
                try{
                    if(await WakeWeChat(key,chat,origin??MinimizeTarget(chat,false)))return;
                    if(chat!=IntPtr.Zero){
                        if(!closing)MessageBox.Show("请从小托盘点击微信图标，打开已登录的聊天窗口。","微信唤回");
                        return;
                    }
                }finally{openingWeChat=false;}
            }
            if(chat!=IntPtr.Zero){
                var point=origin??MinimizeTarget(chat,false);
                EndLaunch(opening);
                FocusWindow(chat,point);
                return;
            }
        }
        bool qqLogin=(qq||wx)&&accountLogin;
        if(qq&&!qqLogin){
            if(openingQq)return;openingQq=true;
            try{if(await ReopenQq(key,origin??MinimizeTarget(IntPtr.Zero,false)))return;}
            catch(System.ComponentModel.Win32Exception){return;}
            catch(InvalidOperationException){return;}
            catch(COMException){return;}
            finally{openingQq=false;}
        }
        bool taskManager=String.IsNullOrEmpty(args)&&Same(PinExecutable(path),taskManagerPath)||
            Same(System.IO.Path.GetFileName(path),"explorer.exe")&&shellId!=null&&Same(shellId,taskManagerId.Value);
        if(taskManager&&startingTaskManager)return;
        if(opening!=null&&Same(opening.Key,key))return;
        EndLaunch(opening);
        if(taskManager){
            var existing=TaskManagerWindow();
            if(existing!=IntPtr.Zero){FocusWindow(existing);return;}
            path=taskManagerPath;args="";
        }
        int request=++selection;
        if(windowEvents!=null)windowEvents.Cancel();
        LaunchTransition stage=null;
        if(taskManager)startingTaskManager=true;
        try{
            var info=new ProcessStartInfo(path,args){UseShellExecute=true};
            if(status!=null&&status.TabletActive)info.WindowStyle=ProcessWindowStyle.Maximized;
            if(windowEvents==null||!DockSettings.AnimationsEnabled){
                using(await System.Threading.Tasks.Task.Run(()=>Process.Start(info))){}return;
            }
            if(!origin.HasValue)origin=MinimizeTarget(IntPtr.Zero,false);
            const string appsFolder="shell:AppsFolder\\";
            string appId=args.StartsWith(appsFolder,StringComparison.OrdinalIgnoreCase)?args.Substring(appsFolder.Length):null;
            if(path.StartsWith("ms-settings:",StringComparison.OrdinalIgnoreCase))appId=SettingsId;
            string expected=PinExecutable(path);
            if(path.EndsWith(".lnk",StringComparison.OrdinalIgnoreCase)){
                var shortcut=ShortcutFor(path);
                expected=shortcut.File??expected;
                appId=TaskbarList.ShellId((shortcut.Args??"").Trim().Trim('"'))??TaskbarList.Identify(IntPtr.Zero,path,null).Id;
            }
            if(path.EndsWith(".url",StringComparison.OrdinalIgnoreCase))expected=ShortcutFor(path).File;
            Uri address;
            if(Uri.TryCreate(expected,UriKind.Absolute,out address)&&!address.IsFile){
                appId=appId??AssociatedValue(address.Scheme,21);
                expected=Same(address.Scheme,"https")||Same(address.Scheme,"http")?BrowserExecutable():AssociatedExecutable(address.Scheme);
            }
            if(Same(appId,SettingsId))expected=System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),@"ImmersiveControlPanel\SystemSettings.exe");
            bool explorer=Same(System.IO.Path.GetFileName(expected),"explorer.exe")||Directory.Exists(expected);
            if(explorer&&shellId!=null&&!Same(PinExecutable(args),args))expected=PinExecutable(args);
            else if(explorer)expected=appId==null?System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe"):WindowIdentity.KnownExecutable(appId);
            else if(expected!=null&&System.IO.Path.IsPathRooted(expected)&&!String.Equals(System.IO.Path.GetExtension(expected),".exe",StringComparison.OrdinalIgnoreCase))
                expected=AssociatedExecutable(System.IO.Path.GetExtension(expected));
            if(!System.IO.Path.IsPathRooted(expected??"")||!String.Equals(System.IO.Path.GetExtension(expected),".exe",StringComparison.OrdinalIgnoreCase))expected=null;
            bool cloudMusic=Same(System.IO.Path.GetFileName(expected),"cloudmusic.exe");
            int launcherPid=0;
            var before=new HashSet<IntPtr>();
            var alreadyMinimized=new HashSet<IntPtr>();
            IntPtr hiddenMain=IntPtr.Zero;
            bool severalHidden=false;
            Desktop.EnumWindows((w,p)=>{
                int cloak;
                if(Desktop.IsWindowVisible(w)){
                    if(Desktop.IsIconic(w))alreadyMinimized.Add(w);
                    else if(Desktop.DwmGetWindowAttribute(w,14,out cloak,4)!=0||cloak==0)before.Add(w);
                }else if(!explorer&&expected!=null&&!severalHidden&&LaunchTransition.HiddenMain(w,expected)){
                    severalHidden=hiddenMain!=IntPtr.Zero;hiddenMain=w;
                }
                return true;
            },IntPtr.Zero);
            stage=new LaunchTransition(key,origin.Value,before,w=>{
                // A broker can return before its new window is created. An old
                // minimized sibling is a candidate only after the app restores it.
                if(alreadyMinimized.Contains(w)&&Desktop.IsIconic(w))return false;
                int pid;Desktop.GetWindowThreadProcessId(w,out pid);
                if(cloudMusic&&LaunchTransition.IsCloudMusicConsole(w,pid,expected))return false;
                int started=System.Threading.Volatile.Read(ref launcherPid);
                if(started!=0&&!explorer&&pid==started)return true;
                string target=WindowIdentity.Executable(w,pid);
                if(Same(expected,target))return true;
                if(started!=0&&!explorer&&WindowIdentity.LaunchedBy(w,started))return true;
                if(appId!=null&&(Same(appId,WindowIdentity.PackageId(w))||Same(appId,WindowIdentity.AppId(w))||
                    !appId.Contains("!")&&Same(appId,TaskbarList.WindowId(w))))return true;
                return false;
            },guardReady,requireUnshown:true);
            Entry last;
            int lastPid;
            if(!qqLogin&&launchedPins.TryGetValue(key,out last)&&!Desktop.IsWindowVisible(last.Handle)&&
                Desktop.GetWindowThreadProcessId(last.Handle,out lastPid)!=0&&lastPid==last.ProcessId)
                stage.PrepareHidden(last.Handle);
            else if(!qqLogin&&!severalHidden&&hiddenMain!=IntPtr.Zero)stage.PrepareHidden(hiddenMain);
            TrackLaunch(stage,stage.HeldWindow);
            Desktop.SetForegroundWindow(new WindowInteropHelper(this).Handle);
            // BetterNCM creates a console before OrpheusBrowserHost. Do not
            // override the player's first ShowWindow(SW_HIDE) with SW_MINIMIZE.
            if(info.WindowStyle!=ProcessWindowStyle.Maximized&&!qqLogin&&guardReady&&!explorer&&expected!=null&&!Same(expected,taskManagerPath)&&
                !cloudMusic&&!System.IO.Path.GetExtension(path).Equals(".url",StringComparison.OrdinalIgnoreCase))
                info.WindowStyle=ProcessWindowStyle.Minimized;
            using(var process=await System.Threading.Tasks.Task.Run(()=>{
                var launched=Process.Start(info);
                if(launched!=null)System.Threading.Volatile.Write(ref launcherPid,launched.Id);
                return launched;
            })){
                if(request!=selection||closing)return;
                if(process!=null)Desktop.AllowSetForegroundWindow(launcherPid);
                // A broker can hand off to a child before ShellExecute returns.
                await System.Threading.Tasks.Task.Run(()=>Desktop.EnumWindows((w,p)=>{
                    stage.WindowShown(w);return true;
                },IntPtr.Zero));
                if(request!=selection||closing)return;
                var h=await stage.WaitForWindow();
                if(h==IntPtr.Zero||request!=selection||closing)return;
                int pid;Desktop.GetWindowThreadProcessId(h,out pid);
                if(pins.Contains(key,StringComparer.OrdinalIgnoreCase))
                    launchedPins[key]=new Entry("","","","",null){Handle=h,ProcessId=pid};
                Func<bool> current=()=>request==selection&&!closing;
                Action activate=()=>RestoreAndRaise(h,request);
                await stage.Expand(h,current,activate,qq?300:5000);
            }
        }catch(Exception ex){RunLog.Error("launch.failed",ex);if(!closing)MessageBox.Show(ex.Message,"Chino Docker design");}
        finally{EndLaunch(stage);if(taskManager)startingTaskManager=false;}
    }
    [DllImport("user32.dll",EntryPoint="GetShellWindow")] static extern IntPtr DesktopShell();
    void BuildShelf() {
        Title="Chino Docker design"; WindowStyle=WindowStyle.None; AllowsTransparency=true; Background=null;
        ShowInTaskbar=false; ShowActivated=false; Topmost=true; ResizeMode=ResizeMode.NoResize;
        WindowStartupLocation=WindowStartupLocation.Manual; Height=130;
        var grid=new Grid();
        shelf.Background=LiquidGlass.BodyBrush();shelf.CornerRadius=new CornerRadius(31); shelf.Height=64; shelf.VerticalAlignment=VerticalAlignment.Bottom;
        shelf.BorderBrush=LiquidGlass.RimBrush();shelf.BorderThickness=new Thickness(1.2);
        var rimLight=new Border{CornerRadius=new CornerRadius(30),IsHitTestVisible=false};
        rimLight.SizeChanged+=(s,e)=>rimLight.Background=LiquidGlass.RimLightBrush(e.NewSize.Width,e.NewSize.Height);
        shelf.Child=rimLight;shelf.HorizontalAlignment=HorizontalAlignment.Center;
        shelf.RenderTransformOrigin=new Point(.5,1);shelf.RenderTransform=shelfScale;
        shelf.Margin=new Thickness(0,0,0,2); grid.Children.Add(shelf);
        for(int i=0;i<3;i++)dockFace.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
        row.HorizontalAlignment=HorizontalAlignment.Center;row.Margin=new Thickness(10,0,10,5);
        appSlot.Children.Add(row);dockFace.Children.Add(appSlot);
        Grid.SetColumn(statusDivider,1);dockFace.Children.Add(statusDivider);
        Grid.SetColumn(statusSlot,2);dockFace.Children.Add(statusSlot);grid.Children.Add(dockFace);
        appSlot.SizeChanged+=(s,e)=>ClipAppSlot();
        grid.RenderTransform=edgeSlide;Content=grid; AllowDrop=true;
        PreviewMouseLeftButtonUp+=ReleaseTile;
        PreviewMouseMove+=MovePressedTile;
        LostMouseCapture+=(s,e)=>{if(e.OriginalSource==this&&Mouse.Captured!=this){FinishReorder(false);pressedTile=null;}};
        DragOver+=(s,e)=>{e.Effects=e.Data.GetDataPresent(DataFormats.FileDrop)?DragDropEffects.Link:DragDropEffects.None;e.Handled=true;};
        Drop+=(s,e)=>{var paths=e.Data.GetData(DataFormats.FileDrop) as string[];if(paths!=null) Controller.AddPins(paths);};
        MouseMove+=(s,e)=>StartAnimation(); MouseLeave+=(s,e)=>StartAnimation();
        SourceInitialized+=(s,e)=>{
            IntPtr h=new WindowInteropHelper(this).Handle;
            Desktop.SetWindowLong(h,-20,Desktop.GetWindowLong(h,-20)|0x80|0x08000000);
            HwndSource.FromHwnd(h).AddHook(ShellBars.NoActivateOnClick);
            if(primaryHost==null&&!preview)HwndSource.FromHwnd(h).AddHook(DisplayChanged);
        };
    }
    public Dock(bool preview) {
        volumeKeys=new AudioStatus.VolumeFeed(ShowHardwareVolume,true);
        Closed+=(s,e)=>volumeKeys.Dispose();
        this.preview=preview;features=preview?DockFeature.All:DockSettings.Read();
        BuildShelf();
        if(!preview)LoadTileOrder();
        if(!preview && File.Exists(PinFile)){
            var saved=File.ReadAllLines(PinFile);
            pins.AddRange(saved.Where(ValidPath).Distinct(StringComparer.OrdinalIgnoreCase).Take(100));
            foreach(string line in saved.Where(p=>p.StartsWith("!builtin/")))hiddenDefaults.Add(line.Substring(9));
        }
        SourceInitialized+=(s,e)=>{
            IntPtr h=new WindowInteropHelper(this).Handle;
            if(!preview){
                var pointerOverlay=new PointerOverlayRefresh(HwndSource.FromHwnd(h));
                Closed+=(sender,args)=>pointerOverlay.Dispose();
                desktopIcons=new DesktopIcons(HwndSource.FromHwnd(h),OpenStartFromKey,volumeKeys.Send);
                desktopIcons.ShortcutPointer=shortcutArrows.Pointer;
                desktopIcons.OverviewRequested=direction=>{if(Enabled(DockFeature.Dock))ShowOverview(direction);};
                desktopLayout=new DesktopLayout(folder);
                desktopIcons.DesktopDropped=()=>{desktopLayout.Dropped();shortcutArrows.LayoutChanged();};
                desktopIcons.DesktopMenuOpened+=desktopLayout.BeginMenu;
                desktopIcons.DesktopMenuSelected+=desktopLayout.MenuSelected;
                desktopIcons.DesktopMenuCancelled+=desktopLayout.CancelMenu;

                hoverPreview=new DockPreview(this,w=>windowEvents==null?null:windowEvents.Frame(w),w=>FocusWindow(w),CloseAppWindow);
                desktopIcons.PressStarted+=root=>{var bar=status;if(bar!=null)bar.RecordPress(root);};
                desktopIcons.CaptionPressed+=(root,confirmed)=>{var events=windowEvents;if(events!=null)events.CaptionInput(root,confirmed);};
                desktopIcons.CaptionHovered+=root=>Dispatcher.BeginInvoke(new Action(()=>{if(!closing&&windowEvents!=null)windowEvents.Remember(root);}));
                desktopIcons.CaptionReleased+=root=>{if(windowEvents!=null)windowEvents.ObserveNativeMinimize(root);};
                desktopIcons.PointerDown+=root=>{
                    if(menuOpen){int owner;Desktop.GetWindowThreadProcessId(root,out owner);
                        if(owner!=ownPid)activeDockMenu.IsOpen=false;}
                    bool onShelf=SecondaryPress(root)||root==h;
                    if(!hoverPreview.Owns(root)){hoverPreview.Dismiss();if(!onShelf)selection++;}
                    if(windowEvents!=null)windowEvents.OnPress(root);
                    if(status!=null)status.PointerDown(root);
                    if(launcher!=null && (activeShelf==null||!activeShelf.InMenu(root)) && root!=new WindowInteropHelper(launcher).Handle && !onShelf &&
                        (status==null||root!=new WindowInteropHelper(status).Handle))Frost.Retract(launcher);
                };
            }
        };
        Loaded+=(s,e)=>{
            if(initialized)return;
            initialized=true;
            if(!preview){
                Action endSession=()=>Dispatcher.BeginInvoke(new Action(()=>{if(!closing)Close();}));
                guardReady=ShellBars.Guard(endSession);
                RunLog.Event("recovery.attached",guardReady?"ready":"failed");
                if(!guardReady){endSession();return;}
            }
            ApplyFeatures(features,true);if(!preview)DockUpdates.Startup();
        };
        edgeTimer.Tick+=(s,e)=>TrackEdge();
        refresh.Tick+=(s,e)=>{
            if(closing)return;
            if(desktopLayout!=null&&Enabled(DockFeature.Dock))desktopLayout.Refresh();
            UpdateDock();
        };
        Closing+=(s,e)=>{
            // Shell COM calls can pump messages. Stop layout writers before
            // dropping the appbar or asking Explorer to restore its work area.
            closing=true;refresh.Stop();edgeTimer.Stop();
            if(desktopLayout!=null)desktopLayout.StopTracking();
            if(desktopIcons!=null)desktopIcons.DockEnabled=false;
            CloseSecondaryShelves();
            shortcutArrows.Dispose();selection++;EndLaunch(opening);
            if(hoverPreview!=null)hoverPreview.Dismiss();
            if(overview!=null)overview.Close();
            if(banners!=null)banners.Dispose();
            if(windowEvents!=null)windowEvents.Dispose();
            if(volumeHud!=null)volumeHud.Close();
            ReleaseIdleTaskbar();
            if(upperEdge!=null)upperEdge.Dispose();
            if(guardReady)ShellBars.SetTaskbarMode(false,false);
            if(recoveryIcon!=null)recoveryIcon.Dispose();
            if(desktopIcons!=null){desktopIcons.Dispose();desktopIcons=null;}
            if(desktopLayout!=null)desktopLayout.Suspend(guardReady);
            if(settingsWindow!=null)settingsWindow.Close();
            if(island!=null)island.Close();
            if(status!=null)status.Close();
        };
        Closed+=(s,e)=>{nativeTaskbarHover.Dispose();refresh.Stop();StopAnimation();StopTaskbarFrames();};
    }
    void ApplyFeatures(DockFeature next,bool first=false){
        if(RunLog.Enabled)RunLog.Event("features.applied","flags="+(int)next);
        var prior=features;
        if(!first&&prior==next)return;
        if(!first&&!preview&&!guardReady&&((next&~prior)&DockFeature.HideShortcutArrows)!=0)
            throw new InvalidOperationException("桌面恢复进程尚未就绪，请重启 Dock 后再启用此选项。");
        if(!first)DockSettings.Save(next);
        features=next;
        // Capture Explorer before overlays, appbars or taskbar changes can
        // cause a work-area reflow.
        if(Enabled(DockFeature.Dock)&&desktopLayout!=null&&(first||(prior&DockFeature.Dock)==0))
            desktopLayout.CaptureBeforeDock(first&&launchedAtLogon);
        if(!preview&&guardReady)shortcutArrows.Enable(Enabled(DockFeature.HideShortcutArrows));
        DockSettings.FollowWindowsMotion=Enabled(DockFeature.FollowWindowsMotion);
        if(status!=null&&((prior^next)&DockFeature.FollowWindowsMotion)!=0)status.RefreshBottomMotion();
        bool dock=Enabled(DockFeature.Dock),motion=Enabled(DockFeature.Motion),top=Enabled(DockFeature.Bar);
        if(!dock||Enabled(DockFeature.PrimaryOnly))CloseSecondaryShelves();
        else foreach(var other in secondaryShelves.Values){other.features=features;other.signature=null;}
        if(!dock||!Enabled(DockFeature.ShowNativeTaskbar))nativeTaskbarHover.Dispose();
        if(desktopIcons!=null){desktopIcons.DockEnabled=dock;desktopIcons.EffectsEnabled=motion;desktopIcons.BarEnabled=top;}
        if(!motion||!dock)EndLaunch(opening);
        if(!motion&&windowEvents!=null){windowEvents.Dispose();windowEvents=null;}
        if(motion&&!preview&&windowEvents==null){
            windowEvents=new WindowEvents(Dispatcher,MinimizeTarget);
            windowEvents.WindowMinimized=RememberMinimized;
        }
        bool merged=dock&&top&&Enabled(DockFeature.BottomBar);
        bool barAreaChange=first||((prior^next)&(DockFeature.Bar|DockFeature.AutoHideBar|DockFeature.BottomBar))!=0||
            (top&&Enabled(DockFeature.BottomBar)&&((prior^next)&DockFeature.Dock)!=0);
        bool replace=guardReady&&ScreenEdge.ShouldReplaceTaskbar(next);
        bool taskbarChange=guardReady&&(replacesTaskbar!=replace||DockSettings.NativeTaskbarAutoHide(prior)!=DockSettings.NativeTaskbarAutoHide(next));
        if(!first&&(barAreaChange||taskbarChange)&&dock&&desktopLayout!=null)desktopLayout.BeforeBarChange();
        if(guardReady&&(first||taskbarChange)){
            // An interrupted previous session may have left its region on Explorer.
            ReleaseIdleTaskbar();
            configuredTaskbar=ScreenEdge.PrimaryTaskbar();
            ShellBars.SetTaskbarMode(replace,DockSettings.NativeTaskbarAutoHide(next));
            replacesTaskbar=replace;
        }
        if(first||((prior^next)&(DockFeature.ShowNativeTaskbar|DockFeature.Dock|DockFeature.FollowNativeTaskbarSetting))!=0){
            nativeMonitor=System.Drawing.Rectangle.Empty;
            idleTaskbarSince.Reset();
        }
        UpdateBottomBoundary();
        bool islandNotices=Enabled(DockFeature.IslandNotifications)&&Enabled(DockFeature.Island);
        if(banners!=null&&((top&&status==null)||(!top&&(status!=null||!islandNotices)))){
            banners.Dispose();banners=null;
        }
        if(banners!=null&&!islandNotices)banners.SetIsland(null);
        if(!top&&status!=null){
            if(island!=null)island.Owner=null;
            if(banners!=null){banners.Dispose();banners=null;}
            if(upperEdge!=null){upperEdge.Dispose();upperEdge=null;}
            if(status.IsEmbedded)status.SetDockHost(null,null);
            status.Dismiss();status.Close();status=null;
            if(volumeHud!=null)volumeHud.Close();
        }
        if(top&&status==null){
            barHidden=false;status=new ShellBars(OpenLauncher,CloseLauncher,()=>Launch(taskManagerPath),()=>Launch("ms-settings:taskbar"));
            status.TabletCorners=shortcutArrows;
            status.TabletLaunch=p=>{
                var origin=status.TabletLaunchOrigin;
                if(p.StartsWith("shell:",StringComparison.OrdinalIgnoreCase))Launch("explorer.exe",p,origin);else Launch(p,"",origin);
            };
            status.RevealTabletDock=()=>{
                keepDockUntil=DateTime.UtcNow.AddSeconds(3);TrackEdge();RaiseOverlay(this);
            };
            status.TabletMessages=()=>banners;
            // Notifications also use this service handle when all controls are hosted by the Dock.
            new WindowInteropHelper(status).EnsureHandle();
        }
        if(banners!=null)banners.SetDetails(!Enabled(DockFeature.HideNotificationDetails));
        if(barAreaChange)SetDockStatusVisible(merged);
        if(top&&barAreaChange){
            if(upperEdge!=null){upperEdge.Dispose();upperEdge=null;}
            status.BeginAnimation(Window.TopProperty,null);
            if(island!=null){island.BeginAnimation(Window.TopProperty,null);island.Top=3;}
            barHidden=false;
            if(!merged&&status.IsEmbedded)status.SetDockHost(null,null);
            status.SetBarEdge(Enabled(DockFeature.BottomBar));
            if(merged){
                status.SetDockHost(statusSlot,this);
            }else{
                status.Opacity=1;status.IsHitTestVisible=true;
                PlaceUnreservedBar(false,false);
                if(!status.IsVisible)status.Show();
                if(!preview&&!Enabled(DockFeature.AutoHideBar))upperEdge=new ScreenEdge(status,!status.AtBottom);
            }
            nextBarCheck=DateTime.MinValue;
        }
        if(Enabled(DockFeature.Island)){
            if(island==null){island=new Island();island.Show();}
            island.Owner=status!=null&&!status.AtBottom?status:null;if(lastTint.HasValue)island.Tint(lastTint.Value);
        }else if(island!=null){island.Close();island=null;}
        if(!preview&&(top||islandNotices)){
            if(banners==null)banners=new MessageBanners((Window)status??island,!Enabled(DockFeature.HideNotificationDetails),islandNotices?island:null);
            else banners.SetIsland(islandNotices?island:null);
            banners.ActivityTarget=island;
        }
        if(dock){
            if(!IsVisible)Show();
            if(desktopLayout!=null&&(first||(prior&DockFeature.Dock)==0))desktopLayout.Refresh(true);
            if((barAreaChange||taskbarChange)&&desktopLayout!=null)desktopLayout.AfterBarChange();
            if(recoveryIcon!=null){recoveryIcon.Dispose();recoveryIcon=null;}
        }else{
            CloseLauncher();if(overview!=null)overview.Close();if(hoverPreview!=null)hoverPreview.Dismiss();
            if(desktopIcons!=null)desktopIcons.RestoreVisibility();
            if(desktopLayout!=null&&(first||(prior&DockFeature.Dock)!=0))desktopLayout.Suspend();
            StopAnimation();Hide();
            if(recoveryIcon==null){
                var menu=new System.Windows.Forms.ContextMenuStrip();menu.Items.Add("设置",null,(s,e)=>ShowSettings());menu.Items.Add("退出 Chino Docker design",null,(s,e)=>Close());
                recoveryIcon=new System.Windows.Forms.NotifyIcon{Text="Chino Docker design 设置",Icon=appIcon.Value,ContextMenuStrip=menu,Visible=true};
                recoveryIcon.DoubleClick+=(s,e)=>ShowSettings();
            }
        }
        edgeTimer.IsEnabled=!preview&&(dock||top||motion||island!=null);
        refresh.IsEnabled=dock||top||island!=null;
        signature=null;UpdateDock();
    }
    void SetDockStatusVisible(bool visible){
        if(dockStatusVisible==visible)return;
        dockStatusVisible=visible;
        resetShelfWidth=true;
        statusSlot.Visibility=statusDivider.Visibility=visible?Visibility.Visible:Visibility.Collapsed;
        dockFace.Height=visible?shelf.Height:Double.NaN;
        dockFace.Margin=visible?new Thickness(0,0,0,shelf.Margin.Bottom):new Thickness(0);
        // Running dots sit below the icon. Their seven DIPs should not shift the icon's visual centre.
        row.VerticalAlignment=visible?VerticalAlignment.Center:VerticalAlignment.Bottom;
        row.HorizontalAlignment=visible?HorizontalAlignment.Right:HorizontalAlignment.Center;
        shelf.RenderTransformOrigin=visible?new Point(1,1):new Point(.5,1);
        row.Margin=visible?new Thickness(0,7,0,0):new Thickness(10,0,10,5);
        if(!visible){appSlot.Width=Double.NaN;appSlot.Margin=new Thickness(0);}
        ClipAppSlot();
        signature=null;
    }
    void ClipAppSlot(){
        // Keep reorder and zoom transforms within the application side while allowing icons to rise above the glass.
        appSlot.Clip=dockStatusVisible?new RectangleGeometry(new Rect(0,-Height,appSlot.ActualWidth,Height*3)):null;
    }
    void ShowSettings(){
        if(closing)return;
        if(settingsWindow==null){
            settingsWindow=new DockSettings(features,f=>ApplyFeatures(f),DockStartup.Current,Close);
            settingsWindow.ShowIslandOptions=()=>{if(island!=null)island.Navigate("prefs");};
            settingsWindow.Closed+=(s,e)=>settingsWindow=null;
        }
        settingsWindow.Show();settingsWindow.WindowState=WindowState.Normal;settingsWindow.Activate();
        Desktop.SetForegroundWindow(new WindowInteropHelper(settingsWindow).Handle);
    }
    void ShowHardwareVolume(int level,bool muted,bool announce){
        if(closing||island!=null&&island.IslandVolume&&island.Top>=0)return;
        if(volumeHud==null){
            volumeHud=new VolumeHud(this,PanelGlass.DockTint);
            volumeHud.Closed+=(s,e)=>volumeHud=null;
        }
        volumeHud.Display(level,muted);
    }
    string PinFile {get{return System.IO.Path.Combine(folder,"pins.txt");}}
    static bool ValidPath(string p) {return TaskbarList.ShellId(p)!=null||!String.IsNullOrWhiteSpace(p) && System.IO.Path.IsPathRooted(p) && (Directory.Exists(p)||File.Exists(p));}
    string PinName(string path){
        if(TaskbarList.ShellId(path)==null)return System.IO.Path.GetFileNameWithoutExtension(path);
        string name;
        if(!pinNames.TryGetValue(path,out name))pinNames[path]=name=TaskbarList.Identify(IntPtr.Zero,path,null).Name;
        return name;
    }
    void SavePins() {
        foreach(string key in lastPinBounds.Keys.Where(k=>!pins.Contains(k,StringComparer.OrdinalIgnoreCase)&&k!="explorer.exe"&&k!="ms-settings:"&&k!="https://www.bing.com/").ToArray())
            lastPinBounds.Remove(key);
        try {
            Directory.CreateDirectory(folder);
            string tmp=PinFile+".tmp";File.WriteAllLines(tmp,pins.Concat(hiddenDefaults.Select(k=>"!builtin/"+k)));
            if(File.Exists(PinFile)) File.Replace(tmp,PinFile,null);else File.Move(tmp,PinFile);
        } catch(Exception e){MessageBox.Show(e.Message,"无法保存固定项目");}
        signature=null;UpdateDock();
    }
    void AddPins(IEnumerable<string> paths) {
        foreach(string p in paths.Where(ValidPath)) if(!pins.Contains(p,StringComparer.OrdinalIgnoreCase)&&pins.Count<100) pins.Add(p);
        SavePins();
    }
    sealed class Shortcut { internal string File,Args; internal DateTime Modified; }
    readonly Dictionary<string,Shortcut> shortcutTargets=new Dictionary<string,Shortcut>(StringComparer.OrdinalIgnoreCase);
    Shortcut ShortcutFor(string path){
        var changed=File.GetLastWriteTimeUtc(path);
        Shortcut target;if(shortcutTargets.TryGetValue(path,out target)&&target.Modified==changed)return target;
        target=new Shortcut{Modified=changed};
        object shell=null,link=null;
        try{
            shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
            link=((dynamic)shell).CreateShortcut(path);
            target.File=(string)((dynamic)link).TargetPath;
            if(path.EndsWith(".lnk",StringComparison.OrdinalIgnoreCase))target.Args=(string)((dynamic)link).Arguments;
        }catch(COMException){}catch(Microsoft.CSharp.RuntimeBinder.RuntimeBinderException){}finally{
            if(link!=null)Marshal.ReleaseComObject(link);if(shell!=null)Marshal.ReleaseComObject(shell);
        }
        return shortcutTargets[path]=target;
    }
    readonly Dictionary<string,string> shellTargets=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
    string PinExecutable(string path){
        var id=TaskbarList.ShellId(path);
        if(id!=null&&id.StartsWith("Microsoft.AutoGenerated.",StringComparison.OrdinalIgnoreCase)){
            string target;
            if(shellTargets.TryGetValue(id,out target))return target;
            object shell=null,folder=null,item=null;
            try{
                shell=Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application"));
                folder=((dynamic)shell).NameSpace("shell:AppsFolder");item=((dynamic)folder).ParseName(id);
                target=item==null?null:((dynamic)item).ExtendedProperty("System.Link.TargetParsingPath") as string;
                return shellTargets[id]=String.IsNullOrEmpty(target)?path:target;
            }catch(COMException){return path;}catch(Microsoft.CSharp.RuntimeBinder.RuntimeBinderException){return path;}
            finally{if(item!=null)Marshal.ReleaseComObject(item);if(folder!=null)Marshal.ReleaseComObject(folder);if(shell!=null)Marshal.ReleaseComObject(shell);}
        }
        if(!path.EndsWith(".lnk",StringComparison.OrdinalIgnoreCase))return path;
        var shortcut=ShortcutFor(path);
        return String.IsNullOrWhiteSpace(shortcut.Args)&&!String.IsNullOrWhiteSpace(shortcut.File)?shortcut.File:path;
    }
    [DllImport("shlwapi.dll",CharSet=CharSet.Unicode)]
    static extern int AssocQueryString(uint flags,int type,string scheme,string verb,StringBuilder buffer,ref uint length);
    internal static string AssociatedExecutable(string association){return AssociatedValue(association,2);}
    static string AssociatedValue(string association,int kind){
        if(String.IsNullOrWhiteSpace(association))return null;
        uint length=2048;var buf=new StringBuilder((int)length);
        return AssocQueryString(association.StartsWith(".")?0u:0x1000u,kind,association,kind==2?"open":null,buf,ref length)==0?buf.ToString():null;
    }
    string browserExe;DateTime nextBrowserCheck;
    string BrowserExecutable(){
        if(DateTime.UtcNow>=nextBrowserCheck){
            browserExe=AssociatedExecutable("https");
            nextBrowserCheck=DateTime.UtcNow.AddSeconds(30);
        }
        return browserExe;
    }
    const string SettingsId="windows.immersivecontrolpanel_cw5n1h2txyewy!microsoft.windows.immersivecontrolpanel";
    static void BindWindow(Entry item,List<Entry> windows,string exe,string appId=null){
        item.AppPath=exe;item.AppId=appId;item.FixedId=item.Title;
        if(String.IsNullOrEmpty(exe)&&String.IsNullOrEmpty(appId))return;
        var match=windows.FirstOrDefault(w=>Same(w.GroupKey,appId))??windows.FirstOrDefault(w=>Same(w.Path,exe));
        if(match==null)return;
        item.Handle=match.Handle;item.ProcessId=match.ProcessId;item.Open=match.Open;item.PreviewPath=match.Path;item.AppId=match.AppId??appId;item.Members=match.Members;windows.Remove(match);
    }
    [DllImport("user32.dll")] static extern IntPtr GetLastActivePopup(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr h,uint flags);
    readonly HashSet<IntPtr> pendingWindowActions=new HashSet<IntPtr>();
    void CloseAppWindow(IntPtr handle,int expectedPid){
        int pid;
        if(Desktop.GetWindowThreadProcessId(handle,out pid)==0||pid!=expectedPid)return;
        if(!PostMessage(handle,0x10,IntPtr.Zero,IntPtr.Zero)&&Marshal.GetLastWin32Error()==5)
            RequestWindowAction(handle,"close",pid);
    }
    async void RequestWindowAction(IntPtr h,string operation,int pid){
        int owner;if(Desktop.GetWindowThreadProcessId(h,out owner)==0||owner!=pid||!pendingWindowActions.Add(h))return;
        try{
            long stamp=WindowIdentity.CreationTime(pid);if(stamp==0)return;
            string tool=System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"LumaWindowAction.exe");
            var info=new ProcessStartInfo(tool,String.Format("{0} {1} {2} {3}",operation,h.ToInt64(),pid,stamp)){
                UseShellExecute=true,Verb="runas",WorkingDirectory=AppDomain.CurrentDomain.BaseDirectory};
            int code=await System.Threading.Tasks.Task.Run(()=>{using(var proc=Process.Start(info)){proc.WaitForExit();return proc.ExitCode;}});
            if(code!=0)MessageBox.Show("窗口状态已经改变，或运行它的账户与当前账户不同。","Chino Docker design");
        }catch(System.ComponentModel.Win32Exception ex){if(ex.NativeErrorCode!=1223)MessageBox.Show(ex.Message,"Chino Docker design");}
        finally{pendingWindowActions.Remove(h);}
    }
    async void MinimizeFromDock(IntPtr h){
        if(WindowIdentity.AcceptsWindowCommands(h)){
            if(windowEvents!=null&&!FullscreenSession.NativePresentation(h))windowEvents.Minimize(h);else Desktop.ShowWindowAsync(h,6);
            return;
        }
        if(windowEvents!=null)windowEvents.CaptionInput(h,true);
        RememberMinimized(h);
        int pid;Desktop.GetWindowThreadProcessId(h,out pid);
        bool denied=!PostMessage(h,0x112,new IntPtr(0xf020),IntPtr.Zero)&&Marshal.GetLastWin32Error()==5;
        if(denied)Desktop.ShowWindowAsync(h,6);
        for(int i=0;i<15&&Desktop.IsWindowVisible(h)&&!Desktop.IsIconic(h);i++)
            await System.Threading.Tasks.Task.Delay(50);
        if(denied&&Desktop.IsWindowVisible(h)&&!Desktop.IsIconic(h))RequestWindowAction(h,"minimize",pid);
    }
    static bool CanActivatePopup(IntPtr h){
        return h!=IntPtr.Zero&&Desktop.IsWindowEnabled(h)&&Desktop.IsWindowVisible(h)&&!Desktop.IsIconic(h)&&
            (Desktop.GetWindowLong(h,-20)&0x08000000)==0;
    }
    static IntPtr ActivationTarget(IntPtr selected){
        if(Desktop.IsWindowEnabled(selected))return selected;
        var popup=GetLastActivePopup(selected);
        if(CanActivatePopup(popup))return popup;
        popup=Desktop.GetWindow(selected,6); // GW_ENABLEDPOPUP
        return CanActivatePopup(popup)?popup:IntPtr.Zero;
    }
    static void ActivateWindow(IntPtr h) {
        if(!Desktop.IsWindowVisible(h)||Desktop.IsIconic(h))return;
        var target=ActivationTarget(h);
        if(target!=IntPtr.Zero)Desktop.SetForegroundWindow(target);
    }
    bool ReturnToCall(string app){
        var hidden=hiddenMinimized.Values.FirstOrDefault(w=>!Desktop.IsWindowVisible(w.Handle)&&IsLive(w)&&
            (app=="QQ"?ChatActivation.IsQqTarget(w.Path,w.AppId):ChatActivation.IsWeChatTarget(w.Path,w.AppId))&&ChatActivation.CallSurface(w.Handle));
        var call=hidden!=null?hidden.Handle:ChatActivation.CallWindow(app);
        if(call==IntPtr.Zero)return false;
        EndLaunch(opening);
        if(hoverPreview!=null)hoverPreview.Dismiss();
        if(windowEvents!=null)windowEvents.PrepareActivation(call);
        RestoreAndRaise(call,++selection);
        return true;
    }
    void FocusWindow(IntPtr h,System.Drawing.Point? origin=null) {
        int request=++selection;
        if(Desktop.IsWindowVisible(h)&&!Desktop.IsIconic(h)){
            h=ActivationTarget(h);
            if(h==IntPtr.Zero)return;
        }
        Action activate=()=>{if(request==selection&&!closing)RestoreAndRaise(h,request);};
        if(windowEvents==null||FullscreenSession.UseNativeSwitch(h)){activate();return;}
        if(Desktop.IsWindowVisible(h)&&!Desktop.IsIconic(h)&&Desktop.GetForegroundWindow()==h&&!IsCovered(h)){
            windowEvents.PrepareActivation(h);activate();return;
        }
        windowEvents.SwitchVisible(h,origin??MinimizeTarget(h,false),new WindowInteropHelper(ShelfForWindow(h)).Handle,
            ()=>request==selection&&!closing,activate);
    }
    static bool IsCovered(IntPtr h){
        return !WindowSwitchAnimation.HasExposedArea(h);
    }
    async void RestoreAndRaise(IntPtr h,int request){
        if(closing||request!=selection)return;
        int pid;uint thread=Desktop.GetWindowThreadProcessId(h,out pid);
        if(thread==0||LaunchTransition.IsCloudMusicConsole(h,pid))return;
        if(Desktop.IsIconic(h)||!Desktop.IsWindowVisible(h)){
            var previousForeground=Desktop.GetForegroundWindow();
            // SW_RESTORE honors the minimized window's saved placement. A hidden
            // window can be shown in its current placement without restoring it.
            Desktop.ShowWindowAsync(h,Desktop.IsIconic(h)?9:5);
            // A busy GUI thread may not process SW_RESTORE for hundreds of ms.
            // Keep the same request alive as the animation without posting a
            // second restore or stealing focus back after a different selection.
            var restoreClock=Stopwatch.StartNew();
            int current;
            int waitMs=WindowIdentity.AcceptsWindowCommands(h)?WindowSwitchAnimation.RestoreBudgetMs:216;
            while(Desktop.IsIconic(h)||!Desktop.IsWindowVisible(h)){
                var front=Desktop.GetForegroundWindow();
                if(closing||request!=selection||Desktop.GetWindowThreadProcessId(h,out current)!=thread||current!=pid||
                   (front!=IntPtr.Zero&&front!=previousForeground&&front!=h))return;
                if(restoreClock.ElapsedMilliseconds>=waitMs)break;
                await System.Threading.Tasks.Task.Delay(12);
            }
            if(selection!=request||closing||Desktop.GetWindowThreadProcessId(h,out current)!=thread||current!=pid)return;
            var foreground=Desktop.GetForegroundWindow();
            if(foreground!=IntPtr.Zero&&foreground!=previousForeground&&foreground!=h)return;
            if(Desktop.IsIconic(h)||!Desktop.IsWindowVisible(h)){
                if(!WindowIdentity.AcceptsWindowCommands(h)&&!PostMessage(h,0x112,new IntPtr(0xf120),IntPtr.Zero)&&Marshal.GetLastWin32Error()==5)
                    RequestWindowAction(h,"restore",pid);
                return;
            }
        }
        if(status!=null&&status.TabletActive&&!Desktop.IsZoomed(h)&&(Desktop.GetWindowLong(h,-16)&0x10000)!=0
            &&Desktop.GetAncestor(h,3)==h&&WindowIdentity.AcceptsWindowCommands(h)&&!FullscreenSession.NativePresentation(h))
            Desktop.ShowWindowAsync(h,3);
        ActivateWindow(h);
    }
    List<Entry> Windows(bool zOrder=false,bool launchCandidates=false) {
        var result=new List<Entry>();
        var front=launchCandidates?Desktop.GetForegroundWindow():IntPtr.Zero;
        Desktop.EnumWindows(delegate(IntPtr h,IntPtr unused){
            int pid,cloaked; Desktop.GetWindowThreadProcessId(h,out pid);
            if(pid==ownPid||!Desktop.IsWindowVisible(h)&&!Desktop.IsIconic(h)||launchCandidates&&!Desktop.IsIconic(h)&&MonitorFromWindow(h,0)==IntPtr.Zero)return true;
            int style=Desktop.GetWindowLong(h,-20);
            bool owned=Desktop.GetWindow(h,4)!=IntPtr.Zero;
            if((style&0x80)!=0||owned&&(style&0x40000)==0&&(!launchCandidates||h!=front))return true;
            if(Desktop.DwmGetWindowAttribute(h,14,out cloaked,4)==0 && cloaked!=0)return true;
            var title=new StringBuilder(300);Desktop.GetWindowText(h,title,title.Capacity);
            if(title.Length==0){
                if(!launchCandidates||h!=front&&(style&0x40000)==0||(style&0x08000000)!=0)return true;
                var bounds=WindowFrame.DisplayBounds(h);
                if(bounds.Width<80||bounds.Height<48)return true;
                var cls=new StringBuilder(80);Desktop.GetClassName(h,cls,cls.Capacity);
                if(cls.ToString()=="WorkerW"||cls.ToString()=="Progman"||cls.ToString().StartsWith("Shell_",StringComparison.Ordinal))return true;
            }
            string caption=title.ToString();
            if(caption=="Program Manager"||IsDwmNotification(h,caption)||LaunchTransition.IsCloudMusicConsole(h,pid))return true;
            var item=new Entry(caption,"\uE737","#7F91AB","#48536A",()=>FocusWindow(h)); item.Handle=h;item.ProcessId=pid;
            item.Path=WindowIdentity.Executable(h,pid);
            string name=System.IO.Path.GetFileNameWithoutExtension(item.Path);
            if(Same(name,"SearchHost")||Same(name,"StartMenuExperienceHost")||Same(name,"ShellHost")||Same(name,"ShellExperienceHost"))return true;
            if(zOrder||item.Path!=null&&item.Path.IndexOf(@"\WindowsApps\",StringComparison.OrdinalIgnoreCase)>=0)
                item.AppId=WindowIdentity.AppId(h)??WindowIdentity.PackageId(h);
            result.Add(item);return true;
        },IntPtr.Zero);
        return zOrder?result:result.OrderBy(x=>x.Handle.ToInt64()).ToList();
    }
    static void RaiseOverlay(Window window){
        Desktop.SetWindowPos(new WindowInteropHelper(window).Handle,new IntPtr(-1),0,0,0,0,0x213);
    }
    bool LargeApplication(){
        var h=Desktop.GetForegroundWindow();if(h==IntPtr.Zero)return maximized;
        int pid;Desktop.GetWindowThreadProcessId(h,out pid);
        if(pid==ownPid)h=lastApplication;
        else if(h!=lastApplication){
            lastApplication=h;
            recentApplications.Remove(h);recentApplications.Insert(0,h);
            if(recentApplications.Count>32)recentApplications.RemoveAt(recentApplications.Count-1);
        }
        if(h==IntPtr.Zero||!Desktop.IsWindowVisible(h)||Desktop.IsIconic(h))return false;
        var cls=new StringBuilder(80);Desktop.GetClassName(h,cls,80);
        if(new[]{"Progman","WorkerW","Shell_TrayWnd","Shell_SecondaryTrayWnd","TopLevelWindowForOverflowXamlIsland"}.Contains(cls.ToString()))return false;
        var screen=System.Windows.Forms.Screen.FromHandle(h);if(!screen.Primary)return false;
        return FillsWorkArea(h,screen);
    }
    static bool FillsWorkArea(IntPtr h,System.Windows.Forms.Screen screen){
        if(Desktop.IsZoomed(h))return true;
        Desktop.Rect r;if(!Desktop.GetWindowRect(h,out r))return false;
        var work=screen.WorkingArea;return (r.Left<=work.Left+2 && r.Top<=work.Top+2 && r.Right>=work.Right-2 && r.Bottom>=work.Bottom-2)||DesktopIcons.Fullscreen(h);
    }
    System.Drawing.Point MinimizeTarget(IntPtr h,bool reveal){
        var host=ShelfForWindow(h);
        if(host!=this)return host.MinimizeTarget(h,reveal);
        if(!Enabled(DockFeature.Dock)||primaryHost==null&&h!=IntPtr.Zero&&!System.Windows.Forms.Screen.FromHandle(h).Primary){
            var area=System.Windows.Forms.Screen.FromHandle(h).WorkingArea;
            return new System.Drawing.Point(area.Left+area.Width/2,area.Bottom-2);
        }
        FrameworkElement slot;double x=Width/2;
        if(windowTiles.TryGetValue(h,out slot)&&slot.IsLoaded)x=slot.TranslatePoint(new Point(slot.ActualWidth/2,0),this).X;
        else if(tiles.Count>0)x=tiles[tiles.Count-1].TranslatePoint(new Point(unit/2,0),this).X;
        var point=PointToScreen(new Point(x,Height-22));
        if(reveal){keepDockUntil=DateTime.UtcNow.AddMilliseconds(650);Controller.TrackEdge();}
        return new System.Drawing.Point((int)point.X,(int)point.Y);
    }
    void ShowOverview(int direction){
        if(closing)return;
        if(overview!=null){if(direction!=0)overview.Cycle(direction);return;}
        var front=Desktop.GetForegroundWindow();CloseLauncher();if(status!=null)status.Dismiss();
        var items=Windows(true).Select(w=>new WindowOverview.Item{Title=w.Title,Handle=w.Handle,Icon=IconFor(w.Path)}).ToList();
        var stage=new WindowOverview(items,front,h=>FocusWindow(h),h=>windowEvents==null?null:windowEvents.Frame(h));
        overview=stage;
        stage.Closed+=(s,e)=>{if(overview==stage)overview=null;};
        stage.Show();
        if(overview!=stage)return;
        ActivateWindow(new WindowInteropHelper(stage).Handle);stage.Focus();RaiseOverlay(this);
        if(overview!=stage)return;
        if(direction!=0&&items.Count>1)stage.Cycle(direction);
        stage.EnableDismiss();
    }
    bool barHidden;
    DateTime nextBarCheck,keepBarUntil;
    IntPtr barApplication;
    Color? captionTint;
    bool BottomBar {get{return status!=null&&status.AtBottom;}}
    double UnreservedBottom(){
        return dockBottomPixels/VisualTreeHelper.GetDpi(this).DpiScaleY;
    }
    bool AtDockEdge(System.Drawing.Point mouse,System.Drawing.Rectangle screen){
        return DockShelfOverlap.AtBottomEdge(mouse,screen)||Enabled(DockFeature.ShowNativeTaskbar)&&
            screen.Contains(mouse)&&mouse.Y>=dockBottomPixels-2&&mouse.Y<dockBottomPixels;
    }
    bool PointerOnNativeTaskbar(System.Drawing.Point mouse,System.Drawing.Rectangle screen,System.Drawing.Rectangle restingShelf){
        if(!Enabled(DockFeature.ShowNativeTaskbar)||!screen.Contains(mouse)||dockBottomPixels>=screen.Bottom-2)return false;
        int probeY=mouse.Y;
        if(mouse.Y<dockBottomPixels){
            // Keep the two interactive surfaces connected across the Dock's small visual margin.
            if(mouse.X<restingShelf.Left||mouse.X>=restingShelf.Right||mouse.Y<restingShelf.Bottom||
                dockBottomPixels-mouse.Y>Math.Ceiling(8*nativeScale))return false;
            probeY=Math.Min(screen.Bottom-1,dockBottomPixels+2);
        }
        return ScreenEdge.TaskbarOwnsPoint(ScreenEdge.PrimaryTaskbar(),mouse.X,probeY);
    }
    void PlaceUnreservedBar(bool hidden,bool animate){
        var area=SystemParameters.WorkArea;
        double width=BottomBar?Math.Min(560,area.Width):SystemParameters.PrimaryScreenWidth;
        double left=BottomBar?area.Left+(area.Width-width)/2:0;
        double y=BottomBar?(hidden?SystemParameters.PrimaryScreenHeight:UnreservedBottom()-status.Height):(hidden?-status.Height:0);
        if(status.Width!=width)status.Width=width;
        if(status.Left!=left)status.Left=left;
        if((double)status.GetAnimationBaseValue(Window.TopProperty)!=y){
            if(animate)SlideBar(status,y);
            else{status.BeginAnimation(Window.TopProperty,null);status.Top=y;}
        }
    }
    readonly DockShelfOverlap statusOverlap=new DockShelfOverlap();
    void UpdateBar(bool large,bool coversTop,bool fullscreen,System.Drawing.Point mouse,System.Drawing.Rectangle screen){
        if(status==null){
            if(island!=null){island.BeginAnimation(Window.TopProperty,null);island.Top=3;island.Topmost=island.NeedsAttention&&!fullscreen||large&&!coversTop;}
            barHidden=false;return;
        }
        status.UpdateTabletBar();
        if(status.IsEmbedded){
            if(island!=null)island.Topmost=!fullscreen&&(!coversTop||island.NeedsAttention);
            return;
        }
        bool auto=Enabled(DockFeature.AutoHideBar),match=Enabled(DockFeature.MatchCaption);
        var now=DateTime.UtcNow;
        if((auto||match)&&now>=nextBarCheck){
            var app=TopBarAppearance.LargeWindow(ownPid);
            captionTint=match&&app!=IntPtr.Zero?TopBarAppearance.Caption(app,app==barApplication?captionTint:null):(Color?)null;
            barApplication=app;nextBarCheck=now.AddMilliseconds(280);
        }
        bool filled=(auto||match)?barApplication!=IntPtr.Zero:large;
        bool edge=screen.Contains(mouse)&&mouse.Y<=screen.Top+2;
        if(BottomBar){
            var dpi=VisualTreeHelper.GetDpi(status);
            double bottom=auto?UnreservedBottom():status.Top+status.Height;
            var zone=System.Drawing.Rectangle.FromLTRB((int)Math.Floor(status.Left*dpi.DpiScaleX),
                (int)Math.Floor((bottom-status.Height)*dpi.DpiScaleY),(int)Math.Ceiling((status.Left+status.Width)*dpi.DpiScaleX),
                (int)Math.Ceiling(bottom*dpi.DpiScaleY));
            edge=AtDockEdge(mouse,screen)||zone.Contains(mouse)&&(mouse.Y>=zone.Bottom-3||mouse.X>=zone.Right-3);
            if(auto&&!filled)filled=statusOverlap.Occupied(Desktop.GetForegroundWindow(),ownPid,zone,
                System.Windows.Forms.Screen.PrimaryScreen);
        }
        bool notice=island!=null&&island.NeedsAttention&&!fullscreen;
        if(edge||status.IsMouseOver||status.PanelOpen||launcher!=null||!BottomBar&&((island!=null&&island.IsMouseOver)||notice))keepBarUntil=now.AddMilliseconds(350);
        bool tabletBar=status.TabletActive&&!fullscreen;
        bool hide=!tabletBar&&auto&&filled&&now>=keepBarUntil;
        if(auto){
            PlaceUnreservedBar(hide,hide!=barHidden);
            if(hide!=barHidden){
                if(!BottomBar&&island!=null)SlideBar(island,hide?-island.Height:3);
                barHidden=hide;
            }else if(!BottomBar&&island!=null&&hide&&!island.HasAnimatedProperties&&island.Top>=0)SlideBar(island,-island.Height);
        }
        bool onTop=(tabletBar||!auto||filled)&&(!fullscreen||edge||status.PanelOpen||launcher!=null);
        if(status.Topmost!=onTop)status.Topmost=onTop;
        bool islandAbove=BottomBar?(notice||!fullscreen&&!coversTop):(onTop||notice);
        if(island!=null&&island.Topmost!=islandAbove)island.Topmost=islandAbove;
        if(auto&&filled&&edge&&!hide&&Desktop.GetAncestor(Desktop.WindowFromPoint(mouse),2)!=new WindowInteropHelper(status).Handle){
            RaiseOverlay(status);if(!BottomBar&&island!=null)RaiseOverlay(island);
        }
        status.PaintBar(match&&filled?captionTint:(auto&&filled||coversTop)?lastTint:null);
    }
    static void SlideBar(Window window,double destination){
        double start=window.Top;
        window.BeginAnimation(Window.TopProperty,null);window.Top=destination;
        if(DockSettings.AnimationsEnabled&&start!=destination&&!Double.IsNaN(start))
            window.AnimateAtDisplayRate(Window.TopProperty,new DoubleAnimation(start,destination,TimeSpan.FromMilliseconds(170)){
                EasingFunction=new CubicEase{EasingMode=EasingMode.EaseOut},FillBehavior=FillBehavior.Stop});
    }
    static void YieldBarWindow(Window window,bool yield){
        if(window==null)return;
        double opacity=yield?0:1;
        if(window.Opacity!=opacity)window.Opacity=opacity;
        if(window.IsHitTestVisible==yield)window.IsHitTestVisible=!yield;
    }
    IntPtr fullscreenWindow;
    readonly NativeTaskbarHover nativeTaskbarHover=new NativeTaskbarHover();
    bool atBottomEdge,previouslyObstructed;
    readonly DockShelfOverlap shelfOverlap=new DockShelfOverlap();
    System.Drawing.Rectangle RestingShelfBounds(){
        if(baseWidth<=0||!IsVisible||PresentationSource.FromVisual(this)==null)return System.Drawing.Rectangle.Empty;
        // Anchor to the stationary host, not the child that slides off-screen.
        double left=(ActualWidth-baseWidth)/2,bottom=ActualHeight-shelf.Margin.Bottom;
        var a=PointToScreen(new Point(left,bottom-shelf.Height));
        var b=PointToScreen(new Point(left+baseWidth,bottom));
        return System.Drawing.Rectangle.FromLTRB((int)Math.Floor(a.X),(int)Math.Floor(a.Y),
            (int)Math.Ceiling(b.X),(int)Math.Ceiling(b.Y));
    }
    bool IsTabletApp(IntPtr foreground){
        if(foreground==IntPtr.Zero||foreground==DesktopShell())return false;
        int pid;Desktop.GetWindowThreadProcessId(foreground,out pid);
        return pid!=ownPid&&(Desktop.GetWindowLong(foreground,-16)&0x00c00000)!=0;
    }
    void TrackEdge(){
        if(closing)return;
        var foreground=Desktop.GetForegroundWindow();
        if(!preview){
            DesktopIcons.RefreshGameState(foreground);FullscreenSession.Observe(foreground);
            if(BlockFullscreenGame(foreground)){ReleaseIdleTaskbar();SuspendSecondaryShelves();return;}
        }
        if(windowEvents!=null)windowEvents.CheckProtectedWindow();
        if(upperEdge!=null)upperEdge.Align();
        UpdateBottomBoundary();
        bool large=LargeApplication();
        maximized=large;
        if(status!=null&&status.TabletActive)status.UpdateHomeEdge((large||IsTabletApp(foreground))&&(dockHidden||!Enabled(DockFeature.Dock)));
        var mouse=System.Windows.Forms.Cursor.Position;
        var screen=System.Windows.Forms.Screen.PrimaryScreen.Bounds;
        if(lastLayout!=null&&lastLayout.Length>1){
            var physical=DisplaySpace.Pointer(mouse);
            foreach(var other in secondaryShelves.Values)other.TrackSecondary(physical,foreground);
            if(display!=null&&!display.Physical.Contains(physical))mouse=new System.Drawing.Point(screen.Left-1,screen.Top-1);
        }
        // A borderless client may draw its caption inside the appbar reservation.
        bool coversTop=large && overview==null && WindowFrame.DisplayBounds(lastApplication).Top <
            screen.Top+34*VisualTreeHelper.GetDpi(this).DpiScaleY-2;
        var fullscreen=large&&DesktopIcons.Fullscreen(foreground)?foreground:IntPtr.Zero;
        if(!preview){
            bool coexist=!replacesTaskbar&&Enabled(DockFeature.Dock)&&Enabled(DockFeature.ShowNativeTaskbar);
            var tray=coexist?ScreenEdge.PrimaryTaskbar():IntPtr.Zero;
            if(guardReady&&coexist&&DockSettings.NativeTaskbarAutoHide(features))CheckIdleTaskbar(tray,foreground,screen,mouse,readNativeAutoHide);
            nativeTaskbarHover.Track(tray,foreground,screen,mouse,coexist&&
                DockShelfOverlap.AtBottomEdge(mouse,screen)&&FullscreenSession.AllowsTaskbarReveal(foreground),Environment.TickCount);
        }
        UpdateBar(large,coversTop,fullscreen!=IntPtr.Zero,mouse,screen);
        UpdateBottomContrast(lastApplication);
        // An app can enforce its own bounds or run at a higher integrity level.
        // Let the actual title buttons receive input while it occupies the reservation.
        bool overlap=upperEdge!=null?upperEdge.OverlapsBar(foreground):
            status!=null&&!status.IsEmbedded&&status.TabletActive&&ScreenEdge.OverlapsUnreservedBar(foreground,new WindowInteropHelper(status).Handle);
        bool yieldBar=(overlap||
            fullscreen!=IntPtr.Zero&&FullscreenSession.NativePresentation(foreground))&&
            launcher==null&&(status==null||!status.PanelOpen);
        if(status!=null&&!status.IsEmbedded)YieldBarWindow(status,yieldBar);
        if(island!=null)YieldBarWindow(island,BottomBar?(fullscreen!=IntPtr.Zero&&FullscreenSession.NativePresentation(foreground)||
            !island.NeedsAttention&&ScreenEdge.OverlapsUnreservedBar(foreground,new WindowInteropHelper(island).Handle)):
            yieldBar&&(fullscreen!=IntPtr.Zero||!island.NeedsAttention));
        if(!Enabled(DockFeature.Dock)||status!=null&&status.CenterOpen)return;
        var restingShelf=RestingShelfBounds();
        bool obstructed=!large&&!restingShelf.IsEmpty&&shelfOverlap.Occupied(foreground,ownPid,restingShelf,
            System.Windows.Forms.Screen.PrimaryScreen);
        bool autoHideDock=large||obstructed;
        bool bottom=AtDockEdge(mouse,screen);
        bool enteringFullscreen=fullscreen!=IntPtr.Zero&&fullscreen!=fullscreenWindow;
        bool enteringOverlap=obstructed&&!previouslyObstructed;
        previouslyObstructed=obstructed;
        if(fullscreenWindow!=fullscreen)RunLog.Event("display.fullscreen",fullscreen==IntPtr.Zero?"left":"entered");
        fullscreenWindow=fullscreen;
        if((enteringOverlap||enteringFullscreen)&&!(status!=null&&status.TabletActive))keepDockUntil=DateTime.MinValue;
        bool reveal=bottom&&(fullscreen==IntPtr.Zero||!enteringFullscreen&&(!atBottomEdge||!dockHidden));
        atBottomEdge=bottom;
        if(reveal){
            ShellBars.CheckEdgeMask();
            keepDockUntil=DateTime.UtcNow.AddMilliseconds(420);
            // Another topmost app may have moved ahead of an already visible Dock.
            // Reassert its position only on an explicit reach into the bottom shelf.
            var midpoint=PointToScreen(new Point(ActualWidth/2,Height-26));
            int probeX=mouse.X>=restingShelf.Left&&mouse.X<restingShelf.Right?mouse.X:(int)midpoint.X;
            if(Desktop.GetAncestor(Desktop.WindowFromPoint(new System.Drawing.Point(probeX,(int)midpoint.Y)),2)!=new WindowInteropHelper(this).Handle)
                RaiseOverlay(this);
        }
        if(hoverPreview!=null){
            if(menuOpen||overview!=null||launcher!=null||(Mouse.Captured!=null&&!hoverPreview.HasCapture)||dockHidden)hoverPreview.Dismiss();
            else{
                var over=windowTiles.Values.FirstOrDefault(tile=>tile.IsMouseOver) as TileSlot;
                hoverPreview.Tick(over,over==null?DockPreview.NoItems:over.Item.Members,over==null?null:over.PreviewIcon);
            }
        }
        if(DateTime.UtcNow>=keepDockUntil&&!enteringFullscreen&&!enteringOverlap&&!dockHidden&&(IsMouseOver||hoverPreview!=null&&hoverPreview.Open||
            autoHideDock&&(restingShelf.Contains(mouse)||PointerOnNativeTaskbar(mouse,screen,restingShelf)||
                Desktop.GetAncestor(Desktop.WindowFromPoint(mouse),2)==new WindowInteropHelper(this).Handle)))
            keepDockUntil=DateTime.UtcNow.AddMilliseconds(220);
        bool statusBusy=status!=null&&(status.IsEmbedded?status.PanelOpen:status.UsingNativeTray);
        bool hide=(status!=null&&status.Keyboard!=null&&status.Keyboard.Visible)||autoHideDock && pressedTile==null && overview==null && launcher==null && !statusBusy && !menuOpen && !(ContextMenu!=null&&ContextMenu.IsOpen) && DateTime.UtcNow>=keepDockUntil;
        if(hide==dockHidden)return;
        dockHidden=hide;
        if(!hide&&autoHideDock)RaiseOverlay(this);
        if(!hide&&status!=null&&status.IsEmbedded)UpdateBottomContrast(lastApplication);
        edgeSlide.AnimateAtDisplayRate(TranslateTransform.YProperty,new DoubleAnimation(edgeSlide.Y,hide?Height+8:0,
            TimeSpan.FromMilliseconds(DockSettings.AnimationsEnabled?230:0)){EasingFunction=new CubicEase{EasingMode=EasingMode.EaseInOut}});
    }
    static string Identity(Entry e){
        if(e.FixedId!=null)return "item/"+e.FixedId;
        if(e.Pinned)return "pin/"+e.Path;
        if(e.GroupKey!=null)return "group/"+e.GroupKey;
        if(e.Handle!=IntPtr.Zero)return "window/"+e.Handle;
        return "item/"+e.Title;
    }
    static System.Drawing.Point TileCenter(FrameworkElement tile){
        if(PresentationSource.FromVisual(tile)!=null){
            try{
                var p=tile.PointToScreen(new Point(tile.ActualWidth/2,tile.ActualHeight/2));
                return new System.Drawing.Point((int)Math.Round(p.X),(int)Math.Round(p.Y));
            }catch(InvalidOperationException){}
        }
        return System.Windows.Forms.Cursor.Position;
    }
    System.Drawing.Point? PinOrigin(string identity){
        var tile=tiles.FirstOrDefault(t=>Same((string)((FrameworkElement)t.Parent).Tag,identity))??tiles.LastOrDefault();
        return tile!=null&&tile.IsLoaded?(System.Drawing.Point?)TileCenter(tile):null;
    }
    void RememberMinimized(IntPtr h){
        int pid;if(Desktop.GetWindowThreadProcessId(h,out pid)==0||hiddenMinimized.ContainsKey(h)||LaunchTransition.IsCloudMusicConsole(h,pid))return;
        var title=new StringBuilder(256);Desktop.GetWindowText(h,title,title.Capacity);
        if(title.Length==0||IsDwmNotification(h,title.ToString()))return;
        hiddenMinimized[h]=new Entry(title.ToString(),"\uE737","#7F91AB","#48536A",()=>FocusWindow(h)){
            Handle=h,ProcessId=pid,Path=WindowIdentity.Executable(h,pid),AppId=WindowIdentity.AppId(h)};
    }
    static bool IsDwmNotification(IntPtr handle,string title){
        if(title!="DWM Notification Window")return false;
        var cls=new StringBuilder(64);
        return Desktop.GetClassName(handle,cls,cls.Capacity)>0 && cls.ToString()=="Dwm";
    }
    bool IsLive(Entry item){
        int pid,cloaked;
        return item.Handle!=IntPtr.Zero&&Desktop.GetWindowThreadProcessId(item.Handle,out pid)!=0&&pid==item.ProcessId&&
            (Desktop.IsWindowVisible(item.Handle)||Desktop.IsIconic(item.Handle)||hiddenMinimized.ContainsKey(item.Handle))&&(hiddenMinimized.ContainsKey(item.Handle)||Desktop.IsIconic(item.Handle)||item.LaunchPath==null||MonitorFromWindow(item.Handle,0)!=IntPtr.Zero)&&
            (Desktop.DwmGetWindowAttribute(item.Handle,14,out cloaked,4)!=0||cloaked==0);
    }
    static void Glide(Animatable target,DependencyProperty property,double from,double to){
        target.AnimateAtDisplayRate(property,new DoubleAnimation(from,to,TimeSpan.FromMilliseconds(DockSettings.AnimationsEnabled?330:0)){
            EasingFunction=new CubicEase{EasingMode=EasingMode.EaseOut}});
    }
    async void UpdateDock() {
        if(refreshing||closing)return;
        refreshing=true;
        try{
        if(guardReady&&Enabled(DockFeature.Dock)){
            var tray=ScreenEdge.PrimaryTaskbar();
            if(tray!=configuredTaskbar||replacesTaskbar&&status!=null&&status.TabletActive){
                configuredTaskbar=tray;
                ShellBars.SetTaskbarMode(replacesTaskbar,DockSettings.NativeTaskbarAutoHide(features));
            }else if(replacesTaskbar)ShellBars.Native(false);
        }
        if(!preview)SyncDisplays();
        if(menuOpen)return;
        if((island!=null||Enabled(DockFeature.Dock)||status!=null) && tintTicks++%12==0 && opening==null){
            var color=await System.Threading.Tasks.Task.Run(()=>WallpaperTint.Sample());
            if(closing)return;
            if(color.HasValue && color!=lastTint){
                lastTint=color;var c=color.Value;PanelGlass.DockTint=c;
                LiquidGlass.TintBody((LinearGradientBrush)shelf.Background,c);
                foreach(var other in secondaryShelves.Values)LiquidGlass.TintBody((LinearGradientBrush)other.shelf.Background,c);
                if(island!=null)island.Tint(c);
            }
        }
        if(!preview){TrackEdge();VirtualDesktop.Follow(this,status,island);}
        if(island!=null)island.UpdateStatus();
        if(status!=null)status.UpdateStatus();
        if(!Enabled(DockFeature.Dock)||opening!=null)return;
        var wins=await System.Threading.Tasks.Task.Run(()=>Windows(true));
        if(closing||!Enabled(DockFeature.Dock)||opening!=null||menuOpen||pressedTile!=null||Mouse.LeftButton==MouseButtonState.Pressed)return;
        foreach(var entry in hiddenMinimized.Values.ToArray()){
            int pid;
            if(Desktop.GetWindowThreadProcessId(entry.Handle,out pid)==0||pid!=entry.ProcessId||
                Desktop.IsWindowVisible(entry.Handle)&&!Desktop.IsIconic(entry.Handle))hiddenMinimized.Remove(entry.Handle);
            else if(!wins.Any(w=>w.Handle==entry.Handle))wins.Add(entry);
        }
        wins=GroupWindows(wins);
        var qqWindow=wins.FirstOrDefault(w=>ChatActivation.IsQqTarget(w.Path,w.AppId));
        var entries=new List<Entry> {
            new Entry("开始 · 搜索应用","\uE782","#46CAFF","#116BCB",OpenStart),
            new Entry("访达 · 文件资源管理器","\uE8B7","#68DAFF","#176CEF",()=>Launch("explorer.exe")),
            new Entry("启动台","\uECA5","#AA95FF","#653EE0",OpenLauncher),
            new Entry("默认浏览器","\uE774","#65CFFF","#087FBA",()=>Launch("https://www.bing.com/"))
        };
        var area=SystemParameters.WorkArea;
        int capacity=DockCapacity(area.Width),inventory=capacity;
        foreach(var other in secondaryShelves.Values)inventory=Math.Max(inventory,DockCapacity(other.SecondaryArea().Width));
        var system=Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var explorer=entries[1];explorer.Builtin="explorer";explorer.LaunchPath="explorer.exe";
        var browser=entries[3];browser.Builtin="browser";browser.LaunchPath="https://www.bing.com/";
        var settings=new Entry("系统设置","\uE713","#A5B3C1","#536070",()=>Launch("ms-settings:")){Builtin="settings",LaunchPath="ms-settings:"};
        if(!hiddenDefaults.Contains(explorer.Builtin))BindWindow(explorer,wins,System.IO.Path.Combine(system,"explorer.exe"),"Microsoft.Windows.Explorer");
        if(!hiddenDefaults.Contains(browser.Builtin))BindWindow(browser,wins,BrowserExecutable());
        if(!hiddenDefaults.Contains(settings.Builtin))BindWindow(settings,wins,System.IO.Path.Combine(system,@"ImmersiveControlPanel\SystemSettings.exe"),SettingsId);
        entries.RemoveAll(entry=>entry.Builtin!=null&&hiddenDefaults.Contains(entry.Builtin));
        foreach(var p in pins.Take(Math.Max(1,inventory-6))) {
            string target=p,exe=PinExecutable(p),id=TaskbarList.ShellId(p);
            Entry remembered,win=null;
            if(launchedPins.TryGetValue(p,out remembered)){
                win=wins.FirstOrDefault(w=>w.Members.Any(m=>m.Handle==remembered.Handle&&m.ProcessId==remembered.ProcessId));
                int owner;
                if(win==null&&(Desktop.GetWindowThreadProcessId(remembered.Handle,out owner)==0||owner!=remembered.ProcessId))launchedPins.Remove(p);
            }
            bool qqPin=ChatActivation.IsQqTarget(exe,id);
            if(qqPin&&entries.Any(x=>x.Pinned&&ChatActivation.IsQqTarget(x.AppPath,x.AppId)))continue;
            if(qqPin&&wins.Contains(qqWindow))win=qqWindow;
            win=win??wins.FirstOrDefault(w=>Same(w.GroupKey,id))??wins.FirstOrDefault(w=>Same(w.Path,exe));
            var item=new Entry(PinName(p),"\uE8B7","#81B9E1","#3878AA",()=>{if(win!=null)FocusWindow(win.Handle);else Launch(target);});
            item.Path=p;item.LaunchPath=p;item.Pinned=true;item.AppId=id;item.AppPath=exe;if(win!=null){item.Handle=win.Handle;item.ProcessId=win.ProcessId;item.PreviewPath=win.Path;item.AppId=qqPin?"QQ":win.AppId??id;item.Members=win.Members;wins.Remove(win);}entries.Add(item);
        }
        // Prefer recently used windows when the shelf is full. Keep the visible
        // tiles in a stable order while a window is minimized or restored.
        var visibleWindows=wins.OrderBy(w=>{
            return w.Members.Select(m=>recentApplications.IndexOf(m.Handle)).Where(i=>i>=0).DefaultIfEmpty(Int32.MaxValue).Min();
        }).Take(Math.Max(0,inventory-entries.Count-3));
        entries.AddRange(visibleWindows.OrderBy(w=>w.Members[0].Handle.ToInt64()));
        if(!hiddenDefaults.Contains(settings.Builtin))entries.Add(settings);
        entries.Add(new Entry("回收站","\uE74D","#ABC9DE","#638098",()=>Launch("explorer.exe","shell:RecycleBinFolder")));
        entries.Add(new Entry("Dock 菜单","\uE712","#536178","#303A4C",()=>{ContextMenu.PlacementTarget=row;ContextMenu.IsOpen=true;}));
        ApplyTileOrder(entries);
        foreach(var other in secondaryShelves.Values)other.UpdateSecondary(entries);
        RenderEntries(entries,area,capacity);
        }finally{refreshing=false;}
    }
    void RenderEntries(List<Entry> entries,Rect area,int capacity){
        double statusWidth=dockStatusVisible&&status!=null?status.MeasureDockStatus(Math.Min(560,Math.Max(72,Math.Min(area.Width-190,Math.Max(160,area.Width*.39))))):0;
        double statusSpace=dockStatusVisible?statusWidth+statusDivider.Width+statusDivider.Margin.Left+statusDivider.Margin.Right:0;
        double appsWidth=area.Width-statusSpace;
        string geometry=area.ToString()+"|"+statusSpace;
        string key=String.Join("|",entries.Select(v=>Identity(v)+"~"+v.Title+"~"+v.Handle+"~"+String.Join(";",v.Members.Select(m=>m.Handle+":"+m.ProcessId+":"+m.Title))))+"|"+geometry;
        if(key==signature)return;
        if(primaryHost==null)foreach(var pin in entries){
            if(pin.LaunchPath==null||pin.Handle==IntPtr.Zero||!Desktop.IsWindowVisible(pin.Handle)||Desktop.IsIconic(pin.Handle))continue;
            var bounds=WindowFrame.DisplayBounds(pin.Handle);
            if(bounds.Width>0&&bounds.Height>0)lastPinBounds[pin.LaunchPath]=bounds;
        }
        // An app closing or acquiring a new HWND changes its running dot. Keep
        // the control under the pointer alive when the same icons occupy the row.
        overflowEntries.Clear();
        int limit=ShelfLayout.VisibleCount(appsWidth,capacity,dockStatusVisible);
        if(entries.Count>limit){
            overflowEntries.AddRange(entries.Where(v=>v.Title!="Dock 菜单").Skip(limit-1));
            entries.RemoveAll(overflowEntries.Contains);
        }
        string layout=geometry+"|"+String.Join("|",entries.Select(v=>Identity(v)+"~"+v.Path));
        if(signature!=null&&tileLayout==layout&&tiles.Count==entries.Count){
            windowTiles.Clear();
            for(int i=0;i<tiles.Count;i++)BindTile((TileSlot)tiles[i].Parent,entries[i]);
            signature=key;return;
        }
        tileLayout=layout;
        var previous=new Dictionary<string,Point>();var zoom=new Dictionary<string,double>();
        foreach(var tile in tiles){
            var slot=(FrameworkElement)tile.Parent;var id=(string)slot.Tag;
            previous[id]=slot.TranslatePoint(new Point(0,0),this);zoom[id]=((ScaleTransform)tile.RenderTransform).ScaleX;
        }
        double visibleWidth=baseWidth*shelfScale.ScaleX;
        signature=key;row.Children.Clear();tiles.Clear();windowTiles.Clear();
        statusSlot.Width=statusWidth;
        unit=Math.Max(8,Math.Min(44,(appsWidth-90)/entries.Count-10));
        foreach(var item in entries){
            if(item.Title=="回收站")row.Children.Add(tileDivider);
            AddTile(item);
        }
        Width=Math.Min(area.Width,capacity*(unit+10)+170+statusSpace);Left=area.Left+(area.Width-Width)/2;
        baseWidth=Math.Min(Width-20,entries.Count*(unit+10)+44+statusSpace);
        if(dockStatusVisible){
            // The app icons animate inside their own column. Keep tray and clock hit targets stationary.
            double divider=row.Children.Contains(tileDivider)?tileDivider.Width+tileDivider.Margin.Left+tileDivider.Margin.Right:0;
            double appWidth=entries.Count*(unit+10)+divider;
            baseWidth=appWidth+statusSpace+26;
            appZoomRoom=Math.Min(64,Math.Max(0,(Width-baseWidth)/2-2));
            // Grow leftwards on hover. The glass and the app row share a fixed right edge
            // so there is no empty magnification gutter between the last app and the status controls.
            appSlot.Width=appWidth+appZoomRoom;
            appSlot.Margin=new Thickness(-appZoomRoom,0,0,0);
        }
        shelf.Width=baseWidth;
        shelfScale.ScaleX=visibleWidth>0&&!dockStatusVisible&&!resetShelfWidth?visibleWidth/baseWidth:1;
        resetShelfWidth=false;
        UpdateLayout();
        foreach(var tile in tiles){
            var slot=(FrameworkElement)tile.Parent;var id=(string)slot.Tag;
            var translate=new TranslateTransform();slot.RenderTransform=translate;
            Point current=slot.TranslatePoint(new Point(0,0),this),old;
            if(previous.TryGetValue(id,out old)){
                var scale=(ScaleTransform)tile.RenderTransform;scale.ScaleX=scale.ScaleY=zoom[id];
                Glide(translate,TranslateTransform.XProperty,old.X-current.X,0);
                Glide(translate,TranslateTransform.YProperty,old.Y-current.Y,0);
            }else if(previous.Count>0){
                Glide(translate,TranslateTransform.YProperty,23,0);
                slot.AnimateAtDisplayRate(OpacityProperty,new DoubleAnimation(0,1,TimeSpan.FromMilliseconds(DockSettings.AnimationsEnabled?230:0)));
            }
        }
        StartAnimation();
        ContextMenu=Controller.DockMenu(this);
    }
    ImageSource IconFor(string path){return IconFor(path,false);}
    ImageSource IconFor(string path,bool shortcutBadge) {
        if(primaryHost!=null)return primaryHost.IconFor(path,shortcutBadge);
        if(String.IsNullOrEmpty(path))return null;
        string key=shortcutBadge?"link-overlay|"+path:path;
        ImageSource image;lock(icons){if(icons.TryGetValue(key,out image))return image;}
        try {if(path.StartsWith("shell:AppsFolder",StringComparison.OrdinalIgnoreCase)||path.EndsWith(".lnk",StringComparison.OrdinalIgnoreCase)||path.EndsWith(".url",StringComparison.OrdinalIgnoreCase))image=CatalogApp.Icon(path,shortcutBadge);
        else if(File.Exists(path))using(var icon=System.Drawing.Icon.ExtractAssociatedIcon(path)) if(icon!=null){
            image=Imaging.CreateBitmapSourceFromHIcon(icon.Handle,Int32Rect.Empty,BitmapSizeOptions.FromEmptyOptions());image.Freeze();
        }} catch(Exception){image=null;}
        lock(icons){if(icons.Count>500)icons.Clear();icons[key]=image;}return image;
    }
    sealed class TileSlot : StackPanel {
        internal Entry Item;
        internal StackPanel RunningDots;
        internal ImageSource PreviewIcon;
        internal double ScaleVelocity;
        protected override System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer(){
            return new System.Windows.Automation.Peers.FrameworkElementAutomationPeer(this);
        }
    }
    static string WindowGroup(Entry w){
        string executable=System.IO.Path.GetFileName(w.Path);
        if(Same(executable,"explorer.exe")){
            var cls=new StringBuilder(64);Desktop.GetClassName(w.Handle,cls,cls.Capacity);
            if(cls.ToString()=="CabinetWClass"||cls.ToString()=="ExploreWClass")return "Microsoft.Windows.Explorer";
        }
        if(!String.IsNullOrEmpty(w.AppId))return w.AppId;
        if(Same(executable,"ApplicationFrameHost.exe")||Same(executable,"rundll32.exe"))return "window/"+w.Handle;
        return w.Path??("pid/"+w.ProcessId);
    }
    static List<Entry> GroupWindows(List<Entry> windows){
        return windows.GroupBy(WindowGroup,StringComparer.OrdinalIgnoreCase).Select(group=>{
            var representative=group.First();
            representative.GroupKey=group.Key;
            representative.Members=group.OrderBy(w=>w.Handle.ToInt64()).Select(w=>new DockPreview.Item(w.Handle,w.ProcessId,w.Title)).ToArray();
            return representative;
        }).ToList();
    }
    void BindTile(TileSlot slot,Entry next){
        var item=slot.Item;
        item.Handle=next.Handle;item.ProcessId=next.ProcessId;item.AppId=next.AppId;item.OrderKey=next.OrderKey;
        item.PreviewPath=next.PreviewPath;item.AppPath=next.AppPath;item.Open=next.Open;
        bool running=item.Handle!=IntPtr.Zero;
        item.Title=next.Title;item.Members=next.Members;
        foreach(var member in item.Members)windowTiles[member.Handle]=slot;
        slot.PreviewIcon=running?IconFor(item.Path)??IconFor(item.PreviewPath):null;
        int dots=running?Math.Min(3,Math.Max(1,item.Members.Length)):0;
        while(slot.RunningDots.Children.Count>dots)slot.RunningDots.Children.RemoveAt(slot.RunningDots.Children.Count-1);
        while(slot.RunningDots.Children.Count<dots)slot.RunningDots.Children.Add(new Border{Width=4,Height=4,Margin=new Thickness(1,0,1,0),CornerRadius=new CornerRadius(2),Background=Brushes.White});
        slot.ToolTip=running&&!preview?null:item.Title;
        System.Windows.Automation.AutomationProperties.SetName(slot,item.Title);
        if(hoverPreview!=null)hoverPreview.Refresh(slot,item.Members);
    }
    void AddTile(Entry item) {
        var stack=new TileSlot {Item=item,Width=unit+10,VerticalAlignment=VerticalAlignment.Bottom,Background=Brushes.Transparent,Cursor=Cursors.Hand};
        ToolTipService.SetInitialShowDelay(stack,480); ToolTipService.SetPlacement(stack,System.Windows.Controls.Primitives.PlacementMode.Top);
        var tile=new Border {Width=unit,Height=unit,CornerRadius=new CornerRadius(12),BorderThickness=new Thickness(0),
            Background=new LinearGradientBrush(Brush(item.Upper).Color,Brush(item.Lower).Color,90),RenderTransformOrigin=new Point(.5,1),RenderTransform=new ScaleTransform(1,1)};
        bool shortcut=item.Pinned&&item.Path!=null&&(item.Path.EndsWith(".lnk",StringComparison.OrdinalIgnoreCase)||item.Path.EndsWith(".url",StringComparison.OrdinalIgnoreCase));
        var img=IconFor(item.Path,shortcut&&!Enabled(DockFeature.HideShortcutArrows));
        bool startButton=item.Open==Controller.OpenStart;
        if(startButton){
            var mark=new System.Windows.Controls.Primitives.UniformGrid{Rows=2,Columns=2,Margin=new Thickness(9)};
            for(int i=0;i<4;i++)mark.Children.Add(new Border{Background=Brushes.White,Margin=new Thickness(1),CornerRadius=new CornerRadius(.6)});
            tile.Child=mark;
        }else if(item.Title=="启动台"){
            var matrix=new System.Windows.Controls.Primitives.UniformGrid{Rows=3,Columns=3,Margin=new Thickness(7)};
            foreach(string c in new[]{"#5CECFF","#FF8D70","#FAD05B","#A1ED75","#F4F7FF","#FF85BA","#81B4FF","#E5A1FF","#71F1C5"})
                matrix.Children.Add(new Border{Background=Brush(c),Margin=new Thickness(1.2),CornerRadius=new CornerRadius(2.6)});
            tile.Child=matrix;
        }else if(item.Title=="默认浏览器"){
            var face=new Grid{Margin=new Thickness(5)};
            face.Children.Add(new System.Windows.Shapes.Ellipse{Stroke=Brush("#DDFFFFFF"),StrokeThickness=1.6});
            var compass=new Grid{Width=28,Height=28,RenderTransformOrigin=new Point(.5,.5),RenderTransform=new RotateTransform(38)};
            compass.Children.Add(new System.Windows.Shapes.Path{Data=Geometry.Parse("M 14,0 L 18,15 L 10,15 Z"),Fill=Brush("#FF666F")});
            compass.Children.Add(new System.Windows.Shapes.Path{Data=Geometry.Parse("M 10,15 L 18,15 L 14,28 Z"),Fill=Brushes.White});
            face.Children.Add(compass);tile.Child=face;
        }else if(img==null)tile.Child=new TextBlock {Text=item.Glyph,FontFamily=new FontFamily("Segoe MDL2 Assets"),FontSize=unit*.57,Foreground=Brushes.White,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
        else {
            tile.Background=Brushes.Transparent;
            tile.Child=new Image {Source=img,Margin=new Thickness(3),Stretch=Stretch.Uniform};
        }
        stack.Tag=Identity(item);System.Windows.Automation.AutomationProperties.SetAutomationId(stack,Identity(item));System.Windows.Automation.AutomationProperties.SetAutomationId(tile,Identity(item));stack.Children.Add(tile);
        stack.RunningDots=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Center,Height=4,Margin=new Thickness(0,3,0,0)};
        stack.Children.Add(stack.RunningDots);BindTile(stack,item);
        System.Windows.Automation.AutomationProperties.SetName(stack,item.Title);
        TouchDevice tileFinger=null;Point touchStart=new Point();IntPtr touchFront=IntPtr.Zero;int? tileTouch=null;
        stack.PreviewTouchDown+=(s,e)=>{
            if(status==null||!status.TabletActive)return;
            e.Handled=true;tileTouch=e.Timestamp;
            if(tileFinger!=null||!e.TouchDevice.Capture(stack))return;
            tileFinger=e.TouchDevice;touchStart=e.GetTouchPoint(stack).Position;
            touchFront=Desktop.GetForegroundWindow();if(touchFront==new WindowInteropHelper(this).Handle)touchFront=lastApplication;
        };
        stack.PreviewTouchUp+=(s,e)=>{
            if(tileFinger!=e.TouchDevice)return;
            e.Handled=true;tileTouch=e.Timestamp;var p=e.GetTouchPoint(stack).Position;
            tileFinger=null;e.TouchDevice.Capture(null);
            if((p-touchStart).Length<12&&new Rect(stack.RenderSize).Contains(p))
                ActivateTile(stack,touchFront,TileCenter(tile));
        };
        stack.LostTouchCapture+=(s,e)=>{if(e.TouchDevice==tileFinger)tileFinger=null;};
        stack.MouseLeftButtonDown+=(s,e)=>{
            if(TouchPromotion.IsPromoted(e,tileTouch)){e.Handled=true;return;}
            if(closing)return;
            pressedTile=stack;pressedAt=System.Windows.Forms.Cursor.Position;pressedOrigin=TileCenter(tile);
            pressInDock=e.GetPosition(this);gripX=e.GetPosition(stack).X;
            pressedApp=Desktop.GetForegroundWindow();
            if(pressedApp==new WindowInteropHelper(this).Handle)pressedApp=Controller.lastApplication;
            Mouse.Capture(this,CaptureMode.SubTree);
            pulseId=(string)stack.Tag;pressClock.Restart();StartAnimation();e.Handled=true;
            keepDockUntil=DateTime.UtcNow.AddMilliseconds(500);
            if(dockHidden)Controller.TrackEdge();
            if(Controller.IsLive(item) && Controller.windowEvents!=null && !Desktop.IsIconic(item.Handle))Controller.windowEvents.Remember(item.Handle,true);
        };
        if(item.Handle!=IntPtr.Zero||item.Pinned||item.Builtin!=null){
            var menu=GlassMenu.Create();
            menu.MinWidth=218;
            menu.PlacementTarget=stack;menu.Placement=System.Windows.Controls.Primitives.PlacementMode.Top;menu.VerticalOffset=-8;
            stack.ContextMenu=menu;
            stack.ContextMenuOpening+=(s,e)=>{
                Desktop.SetForegroundWindow(new WindowInteropHelper(this).Handle);
                if(hoverPreview!=null)hoverPreview.Dismiss();
                Controller.FillAppMenu(menu,item);
            };
            Controller.TrackMenu(menu);
            menu.Closed+=(s,e)=>menu.Dispatcher.BeginInvoke(new Action(()=>{if(!menu.IsOpen)menu.Items.Clear();}));
        }else if(startButton){
            stack.ContextMenuOpening+=(s,e)=>{
                e.Handled=true;
                CloseLauncher();
                if(hoverPreview!=null)hoverPreview.Dismiss();
                if(status!=null)status.Dismiss();
                ShellBars.Shortcut(0x5B,0x58); // Explorer owns the localized Win+X menu and its commands.
            };
        }else if(item.Title!="Dock 菜单"){
            var menu=GlassMenu.Create();menu.Items.Add(Command(item.Title,item.Open));stack.ContextMenu=menu;
            Controller.TrackMenu(menu);
        }
        row.Children.Add(stack);tiles.Add(tile);
    }
    void ReleaseTile(object sender,MouseButtonEventArgs e){
        // Refresh can replace a tile between native input and WPF dispatch.
        // The Dock window owns the gesture and retains the original launch point.
        var slot=pressedTile;
        if(slot==null)return;
        if(dragStartOrder!=null){
            UpdateReorder(e.GetPosition(row).X);
            FinishReorder(InsideShelf(e.GetPosition(row)));
            pressedTile=null;pressedApp=IntPtr.Zero;e.Handled=true;
            if(IsMouseCaptured)ReleaseMouseCapture();
            return;
        }
        var front=pressedApp;var origin=pressedOrigin;
        pressedTile=null;pressedApp=IntPtr.Zero;e.Handled=true;
        if(IsMouseCaptured)ReleaseMouseCapture();
        var cursor=System.Windows.Forms.Cursor.Position;
        if(!slot.IsMouseOver&&
            (Math.Abs(cursor.X-pressedAt.X)>SystemParameters.MinimumHorizontalDragDistance||
             Math.Abs(cursor.Y-pressedAt.Y)>SystemParameters.MinimumVerticalDragDistance))return;
        ActivateTile(slot,front,origin);
    }
    void ActivateTile(TileSlot slot,IntPtr front,System.Drawing.Point origin){
        if(primaryHost!=null){primaryHost.ActivateTile(slot,front,origin);return;}
        var host=Window.GetWindow(slot) as Dock??this;
        var item=slot.Item;
        if(status!=null)status.Dismiss();
        if(item.Title!="启动台"&&!item.Title.StartsWith("开始 ·"))CloseLauncher();
        bool qq=ChatActivation.IsQqTarget(item.AppPath??item.Path,item.AppId);
        bool wx=ChatActivation.IsWeChatTarget(item.AppPath??item.Path,item.AppId);
        if((qq||wx)&&ReturnToCall(wx?"微信":"QQ"))return;
        if(opening!=null){
            if(Same(opening.Key,item.LaunchPath))return;
            selection++;EndLaunch(opening);
        }
        if(host!=this){
            if(item.Title=="Dock 菜单"){host.ContextMenu.PlacementTarget=slot;host.ContextMenu.IsOpen=true;return;}
            if(item.Open==OpenStart||item.Open==OpenLauncher){OpenAppMenuAt(item.Open==OpenStart,host);return;}
        }
        if(item.Members.Length>1 && host.hoverPreview!=null){
            host.hoverPreview.ShowGroup(slot,item.Members,slot.PreviewIcon);return;
        }
        bool live=IsLive(item);
        if(live&&front==item.Handle&&Desktop.IsWindowEnabled(item.Handle)&&!Desktop.IsIconic(item.Handle)&&!IsCovered(item.Handle)){
            selection++;
            MinimizeFromDock(item.Handle);
        }else if(live&&Desktop.IsIconic(item.Handle)){
            FocusWindow(item.Handle,origin);
        }else if((qq||wx)&&(!live||item.LaunchPath!=null)){
            if(live&&Desktop.IsWindowVisible(item.Handle))
                FocusWindow(item.Handle,origin);
            else Launch(item.LaunchPath??item.Path,"",origin);
        }
        else if(item.LaunchPath!=null&&!live)Launch(item.LaunchPath,"",origin);
        else if(live&&(host!=this||item.LaunchPath!=null||!Desktop.IsWindowVisible(item.Handle)))FocusWindow(item.Handle,origin);
        else if(live||item.Handle==IntPtr.Zero)item.Open();
    }
    void StartAnimation(){
        if(animating)return;
        animating=true;animationClock.Restart();CompositionTarget.Rendering+=RenderFrame;
    }
    void StopAnimation(){
        if(!animating)return;
        animating=false;CompositionTarget.Rendering-=RenderFrame;
    }
    void RenderFrame(object sender,EventArgs args){Animate();}
    readonly Stopwatch pressClock=new Stopwatch();
    string pulseId;
    double frameVelocityX,frameVelocityY;
    internal static double HoverMagnification(double distance){
        return .56*Math.Exp(-distance*distance*1.25);
    }
    internal static double Spring(double value,double target,ref double velocity,double elapsed){
        int steps=(int)Math.Ceiling(elapsed/.007);
        double dt=elapsed/steps;
        for(int i=0;i<steps;i++){
            velocity+=((target-value)*740-velocity*35)*dt;
            value+=velocity*dt;
        }
        if(Math.Abs(target-value)<.0003 && Math.Abs(velocity)<.008){velocity=0;return target;}
        return value;
    }
    void Animate(){
        if(dragStartOrder!=null)return;
        double elapsed=Math.Max(.001,Math.Min(.055,animationClock.Elapsed.TotalSeconds));animationClock.Restart();
        bool enabled=DockSettings.AnimationsEnabled;
        bool hover=IsMouseOver && (!dockStatusVisible||appSlot.IsMouseOver) && !menuOpen && enabled;
        double x=Mouse.GetPosition(this).X,extraWidth=0;bool moving=false;
        double t=pressClock.Elapsed.TotalSeconds;
        bool pressed=enabled && pulseId!=null && t<.55;
        if(!pressed)pulseId=null;
        double pulse=pressed?Math.Exp(-Math.Max(0,t-.09)*13):0;
        foreach(var tile in tiles){
            var slot=(TileSlot)tile.Parent;
            double mid=slot.TranslatePoint(new Point(slot.ActualWidth/2,0),this).X;
            double distance=(x-mid)/unit;
            double target=1+(hover?HoverMagnification(distance):0);
            if(pressed && (string)slot.Tag==pulseId)target=Math.Max(target,1+.88*pulse);
            if(dockStatusVisible)target=Math.Min(target,1+appZoomRoom/(2*unit));
            var transform=(ScaleTransform)tile.RenderTransform;
            double scale=Spring(transform.ScaleX,target,ref slot.ScaleVelocity,elapsed);
            double extra=unit*(scale-1);
            slot.Width=unit+10+extra;extraWidth+=extra;
            transform.ScaleX=transform.ScaleY=scale;
            moving|=scale!=target;
        }
        double tx=1+(extraWidth+(hover?9:0))/Math.Max(1,baseWidth)+.052*pulse;
        double maxGrowth=dockStatusVisible?(Width-baseWidth)/2-2:Width-baseWidth-4;
        tx=Math.Min(tx,1+Math.Max(0,maxGrowth)/Math.Max(1,baseWidth));
        double ty=1+(hover?.055:0)+.14*pulse;
        shelfScale.ScaleX=Spring(shelfScale.ScaleX,tx,ref frameVelocityX,elapsed);
        shelfScale.ScaleY=Spring(shelfScale.ScaleY,ty,ref frameVelocityY,elapsed);
        if(!moving && !pressed && shelfScale.ScaleX==tx && shelfScale.ScaleY==ty)StopAnimation();
    }
    readonly System.Threading.SemaphoreSlim appIconWorkers=new System.Threading.SemaphoreSlim(3);
    List<CatalogApp> catalog;
    bool loadingCatalog;
    DateTime catalogRefresh;
    event Action<List<CatalogApp>> CatalogChanged;
    async void WarmCatalog(){
        if(loadingCatalog || (catalog!=null&&DateTime.UtcNow<catalogRefresh))return;
        loadingCatalog=true;
        try{
            var paths=await System.Threading.Tasks.Task.Run(()=>EnumerateApps());
            if(catalog==null){
                catalog=paths.Select(p=>new CatalogApp{Name=System.IO.Path.GetFileNameWithoutExtension(p),Target=p}).ToList();
                if(CatalogChanged!=null)CatalogChanged(catalog);
            }
            catalog=await System.Threading.Tasks.Task.Run(()=>CatalogApp.Read(paths));catalogRefresh=DateTime.UtcNow.AddMinutes(3);
            if(CatalogChanged!=null)CatalogChanged(catalog);
        }finally{loadingCatalog=false;}
    }
    AppShelf activeShelf;
    Window launcher;
    void CloseLauncher(){if(launcher!=null)launcher.Close();}
    void OpenLauncher(){OpenAppMenu(false);}
    void OpenStart(){OpenAppMenu(true);}
    void OpenStartFromKey(){
        if(closing||!Enabled(DockFeature.Dock))return;
        OpenStart();
        if(launcher!=null&&launcher.IsHitTestVisible)ActivateWindow(new WindowInteropHelper(launcher).Handle);
    }
    void OpenAppMenu(bool start) {OpenAppMenuAt(start,this);}
    void OpenAppMenuAt(bool start,Dock host) {
        RunLog.Event("menu.toggle",start?"start":"applications");
        string title=start?"Chino Docker design 开始":"启动台";
        if(launcher!=null){bool same=launcher.Title==title && launcher.Owner==host && launcher.IsHitTestVisible;
            if(same){Frost.Retract(launcher);return;}CloseLauncher();}
        if(status!=null)status.Dismiss();
        var area=host.ShelfWorkArea();
        var place=ShelfLayout.Launcher(area,host.Top+host.Height);
        var window=new Window {Title=title,WindowStyle=WindowStyle.None,AllowsTransparency=true,Background=Brushes.Transparent,
            ShowInTaskbar=false,Topmost=true,ResizeMode=ResizeMode.NoResize,Width=place.Width,Height=place.Height};
        launcher=window;window.Owner=host;window.Left=place.Left;window.Top=place.Top;
        var frame=Frost.Frame(window,host,PanelGlass.DockTint,new Thickness(25),dockMaterial:true,
            appearance:PanelAppearance.Read(start?GlassPanel.StartMenu:GlassPanel.Applications));
        var layout=new DockPanel();frame.Child=layout;window.Content=frame;
        var head=new DockPanel{Margin=new Thickness(0,0,0,14)};
        var close=QuickControls.ActionButton("关闭",()=>Frost.Retract(window));
        DockPanel.SetDock(close,System.Windows.Controls.Dock.Right);head.Children.Add(close);
        head.Children.Add(new TextBlock{Text=start?"开始":"应用",FontSize=26});
        DockPanel.SetDock(head,System.Windows.Controls.Dock.Top);layout.Children.Add(head);
        var search=new TextBox{Background=Brushes.Transparent,Foreground=window.Foreground,CaretBrush=window.Foreground,BorderThickness=new Thickness(0),FontSize=16,Padding=new Thickness(9,6,9,6),Margin=new Thickness(0,0,0,16),ToolTip="输入应用名称搜索"};
        System.Windows.Automation.AutomationProperties.SetName(search,"搜索应用");
        var searchBox=new Grid();searchBox.Children.Add(new Border{CornerRadius=new CornerRadius(14),BorderThickness=new Thickness(.7),BorderBrush=Brush("#35FFFFFF"),Background=PanelGlass.ControlFill(false),Margin=new Thickness(0,0,0,16)});searchBox.Children.Add(search);
        var hint=new TextBlock{Text="搜索应用",IsHitTestVisible=false,Opacity=.74,Margin=new Thickness(10,6,0,16),FontSize=16};
        searchBox.Children.Add(hint);search.TextChanged+=(s,e)=>hint.Visibility=search.Text.Length==0?Visibility.Visible:Visibility.Collapsed;
        DockPanel.SetDock(searchBox,System.Windows.Controls.Dock.Top);layout.Children.Add(searchBox);
        var apps=new AppShelf(start,IconFor,appIconWorkers,app=>{
            var origin=host.PinOrigin(start?"item/开始 · 搜索应用":"item/启动台");
            window.Close();
            if(app.IsShell)Launch("explorer.exe",app.Target,origin,start);else Launch(app.Target,"",origin,start);
        },app=>AddPins(new[]{app.Target}),(app,command)=>RunCatalogCommand(window,app,command));
        activeShelf=apps;layout.Children.Add(apps);
        window.Closed+=(s,e)=>{if(activeShelf==apps)activeShelf=null;};
        Action<List<CatalogApp>> update=items=>{
            if(start && pins.Count!=0)items=pins.Select(p=>new CatalogApp{Name=PinName(p),Target=p}).Concat(items).GroupBy(a=>(String.Equals(a.Name,"QQ",StringComparison.OrdinalIgnoreCase)||ChatActivation.IsQqTarget(a.Target,TaskbarList.ShellId(a.Target)))?"shell:AppsFolder\\QQ":a.Target,StringComparer.OrdinalIgnoreCase).Select(g=>g.First()).ToList();
            apps.SetApps(items);
        };
        CatalogChanged+=update;
        search.TextChanged+=(s,e)=>apps.Filter(search.Text);
        search.KeyDown+=(s,e)=>{if(e.Key==Key.Enter && search.Text.Trim().Length!=0){e.Handled=true;apps.OpenFirst();}};
        window.KeyDown+=(s,e)=>{if(e.Key==Key.Escape){e.Handled=true;Frost.Retract(window);}};
        window.Deactivated+=(s,e)=>{if(window.IsVisible && !apps.MenuOpen && !host.IsMouseOver && (status==null||!status.IsMouseOver))Frost.Retract(window);};
        window.Closed+=(s,e)=>{CatalogChanged-=update;if(launcher==window)launcher=null;};
        if(catalog!=null)update(catalog);
        Frost.Reveal(window,frame,false);window.Show();window.Activate();search.Focus();WarmCatalog();
    }
    void RunCatalogCommand(Window window,CatalogApp app,CatalogCommand command){
        if(window!=launcher)return;
        window.Close();
        if(Same(command.Verb,"runas")&&BlockTabletLaunch(app.Target,""))return;
        if(command.IsUninstall && MessageBox.Show(this,"要卸载“"+app.Name+"”吗？","卸载应用",
            MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
        try{
            if(command.Run(new WindowInteropHelper(this).Handle)){
                if(command.IsUninstall)catalogRefresh=DateTime.MinValue;
                return;
            }
        }catch(Exception error){RunLog.Error("catalog.command",error);}
        MessageBox.Show(this,"Windows 未能对“"+app.Name+"”完成此操作。请重新打开菜单再试。","应用操作",
            MessageBoxButton.OK,MessageBoxImage.Information);
    }
    static List<string> EnumerateApps(){
        var apps=new List<string>();
        foreach(var kind in new[]{Environment.SpecialFolder.Programs,Environment.SpecialFolder.CommonPrograms}){
            var todo=new Stack<string>();todo.Push(Environment.GetFolderPath(kind));
            while(todo.Count>0){
                string dir=todo.Pop();
                try{apps.AddRange(Directory.GetFiles(dir,"*.lnk"));foreach(var sub in Directory.GetDirectories(dir))
                    if((File.GetAttributes(sub)&FileAttributes.ReparsePoint)==0)todo.Push(sub);
                }catch(UnauthorizedAccessException){}catch(IOException){}
            }
        }
        return apps.GroupBy(p=>System.IO.Path.GetFileNameWithoutExtension(p),StringComparer.CurrentCultureIgnoreCase)
            .Select(g=>g.First()).OrderBy(p=>System.IO.Path.GetFileName(p),StringComparer.CurrentCultureIgnoreCase).ToList();
    }
    static MenuItem Command(string name,Action action) {var m=new MenuItem{Header=name};m.Click+=(s,e)=>action();return m;}
    internal static MenuItem AppCommand(string name,string glyph,Action action){
        var row=Command(name,action);
        row.Icon=new TextBlock{Text=glyph,FontFamily=new FontFamily("Segoe MDL2 Assets"),FontSize=15,VerticalAlignment=VerticalAlignment.Center};
        row.MaxWidth=365;
        return row;
    }
    static bool Same(string a,string b){return !String.IsNullOrEmpty(a)&&String.Equals(a,b,StringComparison.OrdinalIgnoreCase);}
    [DllImport("user32.dll",SetLastError=true)]static extern bool PostMessage(IntPtr hwnd,uint message,IntPtr wParam,IntPtr lParam);
    List<Entry> AppWindows(Entry current,TaskbarList.Application app){
        var windows=Windows(true);
        string exe=current.PreviewPath??current.AppPath??current.Path;
        return windows.Where(w=>{
            if(w.Handle==current.Handle)return true;
            if(!String.IsNullOrEmpty(w.AppId))return Same(w.AppId,app.Id);
            if(!Same(exe,w.Path)&&!Same(app.Id,WindowIdentity.PackageId(w.Handle)))return false;
            var identity=TaskbarList.WindowId(w.Handle);
            return String.IsNullOrEmpty(identity)?Same(exe,w.Path):Same(identity,app.Id);
        }).ToList();
    }
    static int DockCapacity(double width){return Math.Max(6,Math.Min(17,(int)((width-95)/55)));}
    void SetDockPin(Entry current,TaskbarList.Application app,bool pinned){
        string builtin=current.Builtin,exe=current.PreviewPath??current.AppPath??current.Path;
        if(builtin==null&&hiddenDefaults.Count!=0){
            var system=Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            if(Same(exe,System.IO.Path.Combine(system,"explorer.exe"))||Same(app.Id,"Microsoft.Windows.Explorer"))builtin="explorer";
            else if(Same(app.Id,SettingsId)||Same(exe,System.IO.Path.Combine(system,@"ImmersiveControlPanel\SystemSettings.exe")))builtin="settings";
            else if(Same(exe,BrowserExecutable()))builtin="browser";
        }
        if(builtin!=null){
            if(pinned)hiddenDefaults.Remove(builtin);else hiddenDefaults.Add(builtin);
        }else if(pinned){
            if(!pins.Contains(app.Target,StringComparer.OrdinalIgnoreCase)&&ValidPath(app.Target)){
                int lastVisible=Math.Max(0,DockCapacity(SystemParameters.WorkArea.Width)-7);
                pins.Insert(Math.Min(pins.Count,lastVisible),app.Target);
            }
        }else pins.RemoveAll(p=>Same(p,current.Path)||Same(p,app.Target));
        SavePins();
    }
    void FillAppMenu(ItemsControl menu,Entry current){
        menu.Items.Clear();
        string path=current.Path??current.AppPath;
        var app=TaskbarList.Identify(current.Handle,path,current.AppId);
        app.Executable=current.PreviewPath??current.AppPath??current.Path;
        var owner=new WindowInteropHelper(this).Handle;
        var windows=AppWindows(current,app);
        var items=TaskbarList.Read(app.Id);
        string group=null;
        foreach(var item in items){
            if(group!=item.Group){
                group=item.Group;
                var title=new TextBlock{Text=group,Margin=new Thickness(11,7,6,2),FontSize=11,Opacity=.78,Focusable=false};
                title.SetResourceReference(TextBlock.ForegroundProperty,"PanelInk");menu.Items.Add(title);
            }
            if(item.Separator){menu.Items.Add(new Separator());continue;}
            var command=AppCommand(item.Title,"\uE8A5",()=>{
                try{if(!item.Run(app,owner))MessageBox.Show("Windows 未能打开这项任务。",app.Name);}
                catch(Exception ex){MessageBox.Show(ex.Message,app.Name);}
            });
            command.ToolTip=item.Title;menu.Items.Add(command);
        }
        if(menu.Items.Count!=0)menu.Items.Add(new Separator());
        string name=String.IsNullOrWhiteSpace(app.Name)?current.Title:app.Name;
        var launch=AppCommand(name,"\uE8A7",()=>{
            if(current.LaunchPath!=null)Launch(current.LaunchPath,"",PinOrigin(Identity(current)));
            else if(ValidPath(app.Target))Launch(app.Target);else current.Open();
        });
        var image=IconFor(app.Target)??IconFor(current.PreviewPath??current.Path);
        if(image!=null)launch.Icon=new Image{Source=image,Width=18,Height=18};
        menu.Items.Add(launch);
        bool localPinned=current.Pinned||current.Builtin!=null;
        if(!app.PreventPin && ValidPath(app.Target)){
            bool? native=TaskbarList.WindowsPin(app.Target);
            if(native.HasValue){
                bool pin=!native.Value;
                var command=AppCommand(pin?"固定到任务栏":"从任务栏取消固定",pin?"\uE718":"\uE77A",async ()=>{
                    if(changingTaskbarPin)return;
                    changingTaskbarPin=true;
                    try{
                        // Persist the requested Dock pin even if Explorer reports its own change late.
                        var window=current.Handle;
                        if(pin&&!localPinned)SetDockPin(current,app,true);
                        var changed=await TaskbarPin.Change(app,window,pin);
                        if(closing)return;
                        if(changed||TaskbarList.WindowsPin(app.Target)==pin){
                            pendingPinNotice=null;
                            if(!pin&&localPinned)SetDockPin(current,app,false);
                        }else pendingPinNotice=app.Target;
                    }finally{changingTaskbarPin=false;}
                });
                command.IsEnabled=!changingTaskbarPin;menu.Items.Add(command);
                if(Same(pendingPinNotice,app.Target)){
                    menu.Items.Add(new TextBlock{Text="上次操作后，尚未确认 Windows 任务栏的固定状态。",Margin=new Thickness(11,2,6,3),FontSize=11,Opacity=.8});
                    pendingPinNotice=null;
                }
            }
            if(!native.HasValue||native.Value!=localPinned)
                menu.Items.Add(AppCommand(localPinned?"从 Dock 取消固定":"固定到 Dock",localPinned?"\uE77A":"\uE718",()=>SetDockPin(current,app,!localPinned)));
        }
        if(windows.Count!=0){
            var owners=windows.ToDictionary(w=>w.Handle,w=>{int pid;Desktop.GetWindowThreadProcessId(w.Handle,out pid);return pid;});
            menu.Items.Add(AppCommand(windows.Count==1?"关闭窗口":"关闭所有窗口","\uE711",()=>{
                foreach(var pair in owners)CloseAppWindow(pair.Key,pair.Value);
            }));
        }
    }
    void TrackMenu(ContextMenu menu){
        menu.Opened+=(s,e)=>{
            activeDockMenu=menu;
            if(hoverPreview!=null)hoverPreview.Dismiss();
            var source=PresentationSource.FromVisual(menu) as HwndSource;
            if(source!=null)Desktop.SetWindowPos(source.Handle,new IntPtr(-1),0,0,0,0,0x13);
            menu.Focus();
        };
        menu.Closed+=(s,e)=>{if(activeDockMenu==menu)activeDockMenu=null;};
    }
    ContextMenu DockMenu(Dock source) {
        var m=GlassMenu.Create();
        TrackMenu(m);
        m.Items.Add(Command("设置",ShowSettings));
        if(source.dockStatusVisible||source.overflowEntries.Count>0){
            var more=new MenuItem{Header="更多 Dock 项目"};
            m.Items.Add(more);
            m.Opened+=(s,e)=>{
                more.Items.Clear();
                more.Visibility=source.overflowEntries.Count>0?Visibility.Visible:Visibility.Collapsed;
                foreach(var current in source.overflowEntries){
                    var item=current;
                    if(item.Open==OpenStart||item.Open==OpenLauncher){
                        more.Items.Add(Command(item.Title,()=>OpenAppMenuAt(item.Open==OpenStart,source)));continue;
                    }
                    if(item.Handle==IntPtr.Zero&&!item.Pinned&&item.Builtin==null){more.Items.Add(Command(item.Title,item.Open));continue;}
                    var entry=new MenuItem{Header=item.Title};
                    entry.Items.Add(new MenuItem());
                    entry.SubmenuOpened+=(sender,args)=>{
                        if(args.OriginalSource!=entry)return;
                        FillAppMenu(entry,item);entry.Items.Insert(0,Command("打开",item.Open));
                    };
                    more.Items.Add(entry);
                }
            };
        }
        m.Items.Add(Command("固定应用或快捷方式…",()=>{var d=new OpenFileDialog{Multiselect=true,Filter="应用和快捷方式|*.exe;*.lnk;*.url|所有文件|*.*",DereferenceLinks=false};if(d.ShowDialog()==true)AddPins(d.FileNames);}));
        if(pins.Count>0){var list=new MenuItem{Header="已固定项目"};foreach(var p in pins){string path=p;var entry=new MenuItem{Header=PinName(path)};entry.Items.Add(Command("打开",()=>Launch(path)));entry.Items.Add(Command("取消固定",()=>{pins.Remove(path);SavePins();}));list.Items.Add(entry);}m.Items.Add(list);}
        m.Items.Add(Command("切换窗口",()=>ShowOverview(0)));
        if(!Enabled(DockFeature.Bar))m.Items.Add(Command("Windows 通知区域",()=>{
            ShellBars.Shortcut(0x5b,0x42);
        }));
        m.Items.Add(new Separator());
        if(dockStatusVisible)m.Items.Add(Command("任务管理器",()=>Launch(taskManagerPath)));
        m.Items.Add(Command(dockStatusVisible?"任务栏设置":"Windows 任务栏设置",()=>Launch("ms-settings:taskbar")));
        if(desktopIcons!=null)m.Items.Add(Command("隐藏或显示桌面图标",desktopIcons.Toggle));
        if(desktopLayout!=null){
            var arrange=Command("桌面图标为 Dock 留白",()=>{try{desktopLayout.Toggle();}catch(System.IO.IOException ex){MessageBox.Show(ex.Message,"桌面图标");}});
            arrange.IsCheckable=true;m.Opened+=(s,e)=>arrange.IsChecked=desktopLayout.Enabled;m.Items.Add(arrange);
        }
        var startup=Command("登录后启动 Dock",()=>{
            var choice=DockStartup.Current;
            try{choice.Set(choice.Read()==StartupMode.Off?StartupMode.Normal:StartupMode.Off);}
            catch(Exception error){MessageBox.Show("Windows 未能切换启动方式。\n"+error.Message,"开机自启动");}
        });
        startup.IsCheckable=true;m.Opened+=(s,e)=>startup.IsChecked=DockStartup.Current.Read()!=StartupMode.Off;m.Items.Add(startup);
        m.Items.Add(new Separator());m.Items.Add(Command("退出 Dock",Close));return m;
    }
    [DllImport("user32.dll",EntryPoint="SendMessageTimeoutW",CharSet=CharSet.Unicode)]static extern IntPtr WindowSettingChanged(IntPtr w,uint msg,IntPtr wp,string setting,uint flags,uint timeout,out IntPtr result);
    internal static void NotifySettingChanged(string setting){
        IntPtr ignored;
        WindowSettingChanged(new IntPtr(0xffff),0x1A,IntPtr.Zero,setting,2,100,out ignored);
    }
    static bool DesktopReady(){
        return DesktopShell()!=IntPtr.Zero&&Desktop.FindWindow("Shell_TrayWnd",null)!=IntPtr.Zero&&DockRecovery.ExplorerReady();
    }
    internal static int RunAtLogon(Application app,Window main,Func<bool> ready){
        if(ready())return app.Run(main);
        var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(350)};
        timer.Tick+=(s,e)=>{if(ready()){timer.Stop();main.Show();}};
        timer.Start();
        try{return app.Run();}finally{timer.Stop();}
    }
    [STAThread] static int Main(string[] args) {
        // Prefer WM_POINTER for digitizers that are attached after the Dock starts.
        AppContext.SetSwitch("Switch.System.Windows.Input.Stylus.EnablePointerSupport",true);
        if(args.Length==1&&args[0]=="--open-existing-qq")return ChatActivation.OpenQq();
        if(args.Length==1&&args[0]=="--invoke-wechat-tray"){
            try{return ChatActivation.TrayAction("微信")?0:1;}catch(Exception){return 1;}
        }
        if(args.Length==1&&args[0]=="--tray-read")return TrayGlass.ReadWorker();
        if(args.Length==1&&args[0]=="--tray-focus")return ShellBars.OpenFocusedTray()?0:1;
        if(args.Length==1&&(args[0]=="--tray-open"||args[0]=="--tray-close"))return ShellBars.SetNativeTray(args[0]=="--tray-open")?0:1;
        if(args.Length==1&&args[0]=="--remove-startup"){
            try{DockStartup.Current.RemoveThisCopy();return 0;}
            catch(Exception error){RunLog.Error("startup.remove",error);return 1;}
        }
        if(args.Length>=2&&args[0]=="--install-options"){
            var startup=DockStartup.Current;
            try{startup.Set(args[1]!="startup"?StartupMode.Off:startup.Read()==StartupMode.Priority?StartupMode.Priority:StartupMode.Normal);}
            catch(Exception error){MessageBox.Show("Windows 未能保存启动方式。可在 Dock 设置中重试。\n"+error.Message,"开机自启动");}
            if(args.Contains("glass")){
                using(var theme=Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                using(var state=Registry.CurrentUser.CreateSubKey(@"Software\LumaDock\Installer")){
                    int prior=(int)theme.GetValue("EnableTransparency",2);
                    if(prior!=1){state.SetValue("PriorTransparency",prior);theme.SetValue("EnableTransparency",1);
                        NotifySettingChanged(null);}
                }
            }return 0;
        }
        if(args.Length>0&&args[0]=="--restore")return DockRecovery.Run(args);
        if(args.Contains("--stop")){
            try{using(var signal=System.Threading.EventWaitHandle.OpenExisting("Local\\LumaDock.Stop"))signal.Set();}
            catch(System.Threading.WaitHandleCannotBeOpenedException){return 0;}
            var self=Process.GetCurrentProcess();
            foreach(var p in Process.GetProcessesByName(self.ProcessName))using(p){
                try{if(p.Id!=self.Id && p.SessionId==self.SessionId && String.Equals(p.MainModule.FileName,self.MainModule.FileName,StringComparison.OrdinalIgnoreCase) && !p.WaitForExit(6000))return 3;}catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}
            }
            string recoveryPath=System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory,DockRecovery.Helper);
            foreach(var p in Process.GetProcessesByName(System.IO.Path.GetFileNameWithoutExtension(recoveryPath)))using(p){
                try{if(p.SessionId==self.SessionId&&String.Equals(p.MainModule.FileName,recoveryPath,StringComparison.OrdinalIgnoreCase)&&!p.WaitForExit(6000))return 3;}
                catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}
            }
            return 0;
        }
        if(args.Contains("--verify-icons"))return VerifyIcons();
        bool preview=args.Contains("--verify");
        bool priority=args.Length==1&&args[0]==DockStartup.PriorityArgument;
        bool logon=priority||(args.Length==1&&args[0]==DockStartup.NormalArgument);
        if(logon&&!DockStartup.Current.SelectedAtLogon(priority))return 0;
        bool first;using(var mutex=new System.Threading.Mutex(true,preview?"Local\\LumaDock.Check":"Local\\LumaDock.73B119",out first)){
            if(!first){
                if(logon)return 0;
                try{using(var signal=System.Threading.EventWaitHandle.OpenExisting("Local\\LumaDock.Settings"))signal.Set();}
                catch(System.Threading.WaitHandleCannotBeOpenedException){}
                return 0;
            }
            if(!preview){
                RunLog.Initialize();RunLog.Started();
                AppDomain.CurrentDomain.UnhandledException+=(s,e)=>{RunLog.Error("session.unhandled",e.ExceptionObject as Exception);RunLog.Flush();};
            }
            DisplayAnimation.Initialize();
            var app=new Application{ShutdownMode=ShutdownMode.OnMainWindowClose};
            if(!preview)app.DispatcherUnhandledException+=(s,e)=>{RunLog.Error("dispatcher.unhandled",e.Exception);RunLog.Flush();};
            GlassScroll.Apply(app.Resources,false);
            var dock=new Dock(preview){launchedAtLogon=logon};app.MainWindow=dock;
            if(preview){var timer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(2)};timer.Tick+=(s,e)=>{
                timer.Stop();dock.Animate();dock.OpenLauncher();dock.launcher.UpdateLayout();
                bool ok=dock.tiles.Count>=6 && dock.launcher.IsVisible && dock.ContextMenu.Items.Count>=5 && dock.island.IsVisible;
                dock.island.Expand(true);
                dock.launcher.Close();app.Shutdown(ok?0:2);
            };timer.Start();}
            if(preview)return app.Run(dock);
            dock.Loaded+=(s,e)=>dock.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(()=>TabletComponent.FirstRun(dock)));
            if(!args.Contains("--from-setup")){
                Action checkShortcuts=()=>{
                    try{if(NativeShortcuts.NeedsRepair())NativeShortcuts.StartRepair(false);}
                    catch(Exception error){MessageBox.Show("请在设置中点击“修复旧版桌面图标”。"+error.Message,"桌面图标修复");}
                };
                dock.Loaded+=(s,e)=>dock.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,checkShortcuts);
            }
            if(args.Contains("--settings"))dock.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(dock.ShowSettings));
            using(var settingsSignal=new System.Threading.EventWaitHandle(false,System.Threading.EventResetMode.AutoReset,"Local\\LumaDock.Settings"))
            using(var signal=new System.Threading.EventWaitHandle(false,System.Threading.EventResetMode.AutoReset,"Local\\LumaDock.Stop")){
                var watch=System.Threading.ThreadPool.RegisterWaitForSingleObject(signal,(o,t)=>dock.Dispatcher.BeginInvoke(new Action(dock.Close)),null,-1,true);
                var show=System.Threading.ThreadPool.RegisterWaitForSingleObject(settingsSignal,(o,t)=>dock.Dispatcher.BeginInvoke(new Action(dock.ShowSettings)),null,-1,false);
                try{return logon?RunAtLogon(app,dock,DesktopReady):app.Run(dock);}
                finally{show.Unregister(null);watch.Unregister(null);RunLog.Event("session.ended");RunLog.Flush();}
            }
        }
    }
    static int VerifyIcons(){
        var app=new Application();
        var window=new Window{ShowInTaskbar=false,ShowActivated=false,Left=-2000,Top=-2000,Width=8,Height=8,WindowStyle=WindowStyle.None};
        window.Loaded+=(s,e)=>{
            var icons=new DesktopIcons(HwndSource.FromHwnd(new WindowInteropHelper(window).Handle));
            IntPtr list=DesktopIcons.List();
            if(list==IntPtr.Zero||!Desktop.IsWindowVisible(list)){icons.Dispose();app.Shutdown(4);return;}
            var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(1250)};
            int step=0;int style=Desktop.GetWindowLong(list,-20);bool ok=icons.Registered;icons.Toggle();ok&=icons.FadeInProgress;
            timer.Tick+=(ss,ee)=>{
                if(step++==0){ok&=style==Desktop.GetWindowLong(list,-20)&&!Desktop.IsWindowVisible(list);icons.Toggle();ok&=icons.FadeInProgress;}
                else{ok&=style==Desktop.GetWindowLong(list,-20)&&Desktop.IsWindowVisible(list);timer.Stop();icons.Dispose();app.Shutdown(ok?0:5);}
            };timer.Start();
        };return app.Run(window);
    }
}
