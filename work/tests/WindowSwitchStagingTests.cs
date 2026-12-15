using System;
using System.Collections.Generic;
using System.Drawing;
using System.Reflection;
using System.Runtime.Serialization;
using System.Text;
using System.Threading.Tasks;

// Compiled separately with the production WindowSwitchAnimation. Model the
// point at which SW_RESTORE can first paint, before the asynchronous selection
// check has a chance to run. No captures, injected input or live test windows.
internal static class WindowSwitchStagingTests {
    static void Check(bool ok,string message){if(!ok)throw new Exception(message);}
    static void CheckHandoff(bool iconic,bool hidden,bool enabled,bool fail){
        var target=new IntPtr(3);
        Desktop.Front=new IntPtr(2);
        Desktop.Minimized=iconic;Desktop.Hidden=hidden;
        DockSettings.AnimationsEnabled=enabled;
        TransitionSurface.Fail=fail;
        bool covered=false;
        int calls=0;
        using(var motion=new WindowSwitchAnimation(target,()=>true)){
            var task=motion.Play(new Point(2450,1550),new IntPtr(4),null,()=>{
                calls++;
                covered=TransitionSurface.Visible;
                // The window paints immediately, then another application wins
                // foreground. The Dock must not retry or leave its cover behind.
                Desktop.Minimized=Desktop.Hidden=false;
                Desktop.Front=new IntPtr(5);
            });
            Check(calls==1,"activation was not delivered synchronously, exactly once");
            Check(covered==((iconic||hidden)&&enabled&&!fail),"incorrect scene visibility at handoff");
            task.GetAwaiter().GetResult();
            Check(calls==1&&!TransitionSurface.Visible,"stale cover or duplicate activation");
        }
    }
    // Model SW_RESTORE and DWM readiness independently. Use the actual
    // selection loop, including its timeout and the live thumbnail fallback.
    static void CheckRestore(int restoreMs,int exposeMs,int emptyPreviews,bool cancel,bool expectMotion,
        int foregroundMs=0,bool transientLoss=false,bool maximize=false,bool failFirstDraw=false){
        var target=new IntPtr(3);
        Desktop.Front=new IntPtr(2);
        Desktop.Minimized=true;Desktop.Hidden=false;
        var maximized=new Rectangle(0,0,2560,1600);
        WindowFrame.BoundsNow=maximized;
        DockSettings.AnimationsEnabled=true;
        TransitionSurface.Fail=false;
        WindowPreview.EmptyAttempts=emptyPreviews;
        WindowPreview.FailFirstDraw=failFirstDraw;
        WindowPreview.DrawCalls=0;
        ThumbnailMotion.Frames=0;
        ThumbnailMotion.Destination=Rectangle.Empty;
        int activated=0,suppressed=0;
        var clock=new System.Diagnostics.Stopwatch();
        var firstExposure=new System.Diagnostics.Stopwatch();
        using(var motion=new WindowSwitchAnimation(target,()=>!cancel||clock.ElapsedMilliseconds<60)){
            motion.Play(new Point(120,1500),new IntPtr(4),null,()=>{
                activated++;
                if(!TransitionSurface.Visible)throw new Exception("missing pre-restore scene");
                clock.Start();
                if(transientLoss){
                    // Simulate two actual foreground notifications before the
                    // restored HWND regains focus. A third app must still cancel.
                    Desktop.Front=target;motion.ForegroundChanged();
                    Desktop.Front=IntPtr.Zero;motion.ForegroundChanged();
                }
                Desktop.ReadForeground=()=>clock.ElapsedMilliseconds<foregroundMs?Desktop.Front:target;
                Desktop.Restoring=()=>clock.ElapsedMilliseconds<restoreMs;
                WindowFrame.Exposed=()=>{
                    if(clock.ElapsedMilliseconds<exposeMs)return false;
                    firstExposure.Start();
                    return true;
                };
                // Some apps first expose their normal window before committing
                // the saved maximized placement on the next compositor tick.
                if(maximize)WindowFrame.ReadBounds=()=>firstExposure.ElapsedMilliseconds<8
                    ?new Rectangle(100,100,800,600):maximized;
            },()=>suppressed++).GetAwaiter().GetResult();
        }
        Desktop.ReadForeground=null;
        Desktop.Restoring=null;
        Desktop.Minimized=false;
        WindowFrame.BoundsNow=new Rectangle(0,0,800,600);
        WindowFrame.ReadBounds=null;
        WindowFrame.Exposed=null;
        TransitionSurface.Clipped.Reset();
        Check(activated==1&&suppressed==1&&!TransitionSurface.Visible,"wrong restore handoff");
        Check(ThumbnailMotion.Frames==(expectMotion?1:0),"wrong number of expansions after "+restoreMs+
              "ms restore, "+exposeMs+"ms exposure delay, "+foregroundMs+"ms focus delay and "+
              emptyPreviews+" empty previews, first draw failure="+failFirstDraw);
        if(maximize)Check(ThumbnailMotion.Destination==maximized,"expanded before maximized placement was ready");
        if(failFirstDraw)Check(WindowPreview.DrawCalls>=2,"first failed draw was not retried");
        Check(clock.ElapsedMilliseconds<4000,"restore held old scene too long");
    }
    static void CheckCandidate(string exe,string cls,bool expected,bool existing){
        // Bypass the native hook-registration constructor. All HWND state is
        // supplied below. Even a positive candidate stops before any masking.
        var stage=(LaunchTransition)FormatterServices.GetUninitializedObject(typeof(LaunchTransition));
        var result=new TaskCompletionSource<IntPtr>();
        IntPtr w=Desktop.Front=new IntPtr(5);
        var before=new HashSet<IntPtr>();
        if(existing)before.Add(w);
        Action<string,object> set=(name,value)=>typeof(LaunchTransition).GetField(name,BindingFlags.Instance|BindingFlags.NonPublic).SetValue(stage,value);
        set("gate",new object());
        set("found",result);
        set("previouslyVisible",before);
        set("matches",new Func<IntPtr,bool>(h=>true));
        set("mayStage",true);
        Desktop.Class=cls;
        Desktop.Hidden=true;
        WindowIdentity.Image=exe;
        FullscreenSession.MockLaunch=true;
        FullscreenSession.HoldAttempts=0;
        Check(LaunchTransition.HiddenMain(w,exe)==expected,"wrong hidden candidate "+cls+" "+exe);
        stage.PrepareHidden(w);
        Check(!result.Task.IsCompleted,"a hidden candidate was selected");
        Desktop.Hidden=false;
        stage.WindowShown(w);
        Check(result.Task.IsCompleted==expected,"wrong visible candidate "+cls+" "+exe);
        if(!expected)Check(FullscreenSession.HoldAttempts==0,"log window reached masking");
        if(expected&&!existing)Check(FullscreenSession.HoldAttempts>0,"normal staging was skipped");
    }
    static void CheckSlowLaunch(){
        const BindingFlags fields=BindingFlags.Instance|BindingFlags.NonPublic;
        var stage=(LaunchTransition)FormatterServices.GetUninitializedObject(typeof(LaunchTransition));
        typeof(LaunchTransition).GetField("gate",fields).SetValue(stage,new object());
        typeof(LaunchTransition).GetField("previouslyVisible",fields).SetValue(stage,new HashSet<IntPtr>());
        var covered=typeof(LaunchTransition).GetMethod("Covered",fields);
        Func<bool> coversClient=()=>(bool)covered.Invoke(stage,new object[]{new IntPtr(5)});
        FullscreenSession.MockLaunch=false;
        WindowFrame.BoundsNow=new Rectangle(0,0,2560,1600);
        stage.CoverLaunch(IntPtr.Zero,new Rectangle(100,100,900,700),IntPtr.Zero);
        Check(coversClient(),"initial scene did not cover the full display");
        Check(TransitionSurface.Clipped.Wait(3500),"slow launch did not restrict its scene");
        Check(!coversClient(),"small old window counted as a fullscreen backdrop");
        WindowFrame.BoundsNow=new Rectangle(100,100,900,700);
        Check(coversClient(),"matching prior window lost its animation");
        WindowFrame.BoundsNow=new Rectangle(0,0,2560,1600);
        int activated=0;
        stage.Expand(new IntPtr(5),()=>true,()=>activated++).GetAwaiter().GetResult();
        Check(activated==1&&!TransitionSurface.Visible,"partly uncovered client replayed or failed to activate");
    }
    static void CheckLaunchFallback(int misses,bool failDraw){
        const BindingFlags fields=BindingFlags.Instance|BindingFlags.NonPublic;
        var stage=(LaunchTransition)FormatterServices.GetUninitializedObject(typeof(LaunchTransition));
        typeof(LaunchTransition).GetField("gate",fields).SetValue(stage,new object());
        typeof(LaunchTransition).GetField("previouslyVisible",fields).SetValue(stage,new HashSet<IntPtr>());
        FullscreenSession.MockLaunch=false;
        WindowFrame.BoundsNow=new Rectangle(20,20,850,600);
        Desktop.Minimized=Desktop.Hidden=false;
        ThumbnailMotion.Frames=WindowPreview.DrawCalls=TransitionSurface.Revealed=0;
        WindowPreview.EmptyAttempts=misses;WindowPreview.FailFirstDraw=failDraw;
        stage.CoverLaunch(IntPtr.Zero,Rectangle.Empty,IntPtr.Zero);
        int activated=0;
        stage.Expand(new IntPtr(5),()=>true,()=>activated++,0).GetAwaiter().GetResult();
        Check(activated==1&&!TransitionSurface.Visible&&ThumbnailMotion.Frames==1,"cold start did not animate exactly once");
        Check(TransitionSurface.Revealed==(misses==Int32.MaxValue?1:0),"wrong cold launch recovery");
        if(failDraw)Check(WindowPreview.DrawCalls>=2,"launch did not retry a rejected draw");
    }
    static void CheckSwitch(int delay,int misses,bool rejectFirstDraw){
        var target=new IntPtr(3);
        Desktop.Front=new IntPtr(2);
        Desktop.Minimized=Desktop.Hidden=false;
        WindowFrame.BoundsNow=new Rectangle(0,0,2560,1600);
        DockSettings.AnimationsEnabled=true;
        TransitionSurface.Fail=false;
        ThumbnailMotion.Frames=WindowPreview.DrawCalls=TransitionSurface.Revealed=0;
        WindowPreview.EmptyAttempts=misses;WindowPreview.FailFirstDraw=rejectFirstDraw;
        int calls=0;
        var clock=new System.Diagnostics.Stopwatch();
        WindowFrame.Exposed=()=>!clock.IsRunning||clock.ElapsedMilliseconds>=delay;
        using(var motion=new WindowSwitchAnimation(target,()=>true)){
            motion.Play(new Point(300,1500),new IntPtr(4),null,()=>{
                calls++;Check(TransitionSurface.Visible,"missing cover on occluded switch");
                clock.Start();Desktop.Front=target;
            }).GetAwaiter().GetResult();
        }
        WindowFrame.Exposed=null;
        Check(calls==1&&!TransitionSurface.Visible&&ThumbnailMotion.Frames==1,"visible switch animation wrong");
        Check(TransitionSurface.Revealed==(misses==Int32.MaxValue?1:0),"wrong switch recovery");
        if(rejectFirstDraw)Check(WindowPreview.DrawCalls>=2,"switch did not retry a rejected draw");
    }
    [STAThread] static int Main(){
        try{
            CheckHandoff(true,false,true,false);
            CheckHandoff(false,true,true,false);
            CheckHandoff(false,false,true,false);
            CheckHandoff(true,false,false,false);
            CheckHandoff(true,false,true,true);
            Console.WriteLine("PASS immediate restore, hidden launch, rejected switch, disabled motion and capture failure");
            CheckRestore(300,320,0,false,true);
            CheckRestore(30,305,0,false,true);
            CheckRestore(0,0,2,false,true);
            CheckRestore(720,850,0,false,true,foregroundMs:1000);
            CheckRestore(80,110,0,false,true,foregroundMs:150,transientLoss:true);
            CheckRestore(0,0,0,false,true,maximize:true);
            CheckRestore(0,0,6,false,true);
            CheckRestore(0,0,0,false,true,failFirstDraw:true);
            CheckRestore(300,320,0,true,false);
            CheckRestore(Int32.MaxValue,Int32.MaxValue,0,false,false);
            CheckRestore(0,Int32.MaxValue,0,false,false);
            Check(TransitionSurface.Revealed==0,"gave up too early on a transient thumbnail failure");
            CheckRestore(0,0,Int32.MaxValue,false,true);
            Check(TransitionSurface.Revealed==1,"no live reveal after persistent DWM failure");
            Console.WriteLine("PASS slow restore, focus gap, maximized placement, DWM source and first draw retries, cancellation and timeouts");
            Desktop.Class="ConsoleWindowClass";WindowIdentity.Image=@"C:\Windows\System32\conhost.exe";
            Check(LaunchTransition.IsCloudMusicConsole(new IntPtr(5),17,@"C:\Music\cloudmusic.exe"),"early console host");
            Check(!LaunchTransition.IsCloudMusicConsole(new IntPtr(5),17,@"C:\Windows\System32\cmd.exe"),"normal console host");
            foreach(bool existing in new[]{false,true}){
                CheckCandidate(@"C:\Music\CloudMusic.EXE","ConsoleWindowClass",false,existing);
                CheckCandidate(@"C:\Music\cloudmusic.exe","OrpheusBrowserHost",true,existing);
                CheckCandidate(@"C:\Windows\System32\cmd.exe","ConsoleWindowClass",true,existing);
                CheckCandidate(@"C:\Tools\mycloudmusic.exe","ConsoleWindowClass",true,existing);
            }
            Console.WriteLine("PASS hidden/new/foreground CloudMusic console ignored, player and command windows retained");
            CheckSlowLaunch();
            Console.WriteLine("PASS slow launch with resized client, previous-bounds match and single native activation");
            CheckLaunchFallback(5,false);CheckLaunchFallback(0,true);CheckLaunchFallback(Int32.MaxValue,false);
            CheckSwitch(240,3,false);CheckSwitch(180,0,true);CheckSwitch(0,Int32.MaxValue,false);
            Console.WriteLine("PASS cold launch and occluded switch with late exposure, initial thumbnail failures and missing DWM");
            return 0;
        }catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
    }
}
internal static class RunLog {internal static void Event(string name,string detail){}}
internal static class Desktop {
    internal static IntPtr Front;
    internal static bool Minimized,Hidden;
    internal static Func<IntPtr> ReadForeground;
    internal static IntPtr GetForegroundWindow(){return ReadForeground==null?Front:ReadForeground();}
    internal static Func<bool> Restoring;
    internal static bool IsIconic(IntPtr h){return Restoring==null?Minimized:Restoring();}
    internal static bool IsWindowVisible(IntPtr h){return !Hidden;}
    internal static string Class;
    internal static int GetClassName(IntPtr h,StringBuilder buffer,int length){buffer.Append(Class);return Class.Length;}
    internal static int GetWindowLong(IntPtr h,int index){return index==-16?0x20000:0;}
    internal static IntPtr GetWindow(IntPtr h,int type){return IntPtr.Zero;}
    internal struct Rect {internal int Left,Right,Top,Bottom;}
    internal static bool GetWindowRect(IntPtr h,out Rect r){r=new Rect{Left=0,Right=800,Top=0,Bottom=600};return true;}
    internal static int DwmGetWindowAttribute(IntPtr h,int attr,out int cloak,int size){cloak=0;return 0;}
    internal static uint GetWindowThreadProcessId(IntPtr h,out int pid){pid=123456789;return 1;}
    internal static void ShowWindowAsync(IntPtr h,int mode){throw new NotSupportedException();}
}
internal static class WindowIdentity {
    internal static string Image;
    internal static string Executable(IntPtr h,int pid){return Image;}
}
internal static class DesktopIcons {internal static bool Fullscreen(IntPtr h){return false;}}
internal static class FullscreenSession {
    internal static bool MockLaunch;
    internal static int HoldAttempts;
    internal static bool UseNativeSwitch(IntPtr h){return NativePresentation(h);}
    internal static bool NativePresentation(IntPtr h){
        if(MockLaunch)HoldAttempts++;
        return MockLaunch;
    }
}
internal static class DockSettings {internal static bool AnimationsEnabled;}
internal sealed class TransitionSurface : IDisposable {
    internal static bool Visible,Fail;
    internal static readonly System.Threading.ManualResetEventSlim Clipped=new System.Threading.ManualResetEventSlim();
    internal IntPtr Handle{get{return new IntPtr(6);}}
    internal static void DwmFlush(){}
    internal static int Revealed;
    internal void Reveal(Rectangle clip,Rectangle target,Rectangle frame){Revealed++;}
    internal static TransitionSurface CaptureBehindDock(Rectangle bounds,IntPtr dock){Visible=true;return new TransitionSurface();}
    internal static TransitionSurface CaptureDockScene(Rectangle bounds,IntPtr dock,bool show){
        if(Fail)throw new InvalidOperationException("fixture capture failure");
        Visible=show;return new TransitionSurface();
    }
    internal bool ShowAfter(IntPtr dock){throw new InvalidOperationException("rejected switch shown");}
    internal void Clip(Region region){Clipped.Set();}
    public void Dispose(){Visible=false;}
}
namespace System.Windows.Forms {
    internal static class Application {internal static void Run(){throw new NotSupportedException();}}
    internal static class SystemInformation {internal static Rectangle VirtualScreen{get{return new Rectangle(0,0,2560,1600);}}}
    internal sealed class Screen {
        internal Rectangle Bounds=new Rectangle(0,0,2560,1600);
        internal static Screen FromHandle(IntPtr h){return new Screen();}
        internal static Screen FromRectangle(Rectangle r){return new Screen();}
        internal static Screen FromPoint(System.Drawing.Point p){return new Screen();}
        internal static Screen[] AllScreens{get{return new[]{new Screen()};}}
    }
}
internal sealed class WindowFrame {
    internal static Func<bool> Exposed;
    internal static IntPtr VisibleRootAt(Point p){return Exposed!=null&&Exposed()?Desktop.GetForegroundWindow():IntPtr.Zero;}
    internal Rectangle Bounds=new Rectangle(0,0,2560,1600);
    internal Size Texture=new Size(2560,1600);
    internal int CapturedAt=Environment.TickCount;
    internal static bool Allowed(IntPtr h){return true;}
    internal static bool RestoresMaximized(IntPtr h){return false;}
    internal static void RequestRestorePaint(IntPtr h){}
    internal bool SameDisplayLayout(IntPtr h){return true;}
    internal bool Valid(IntPtr h){return true;}
    internal bool HasCurrentBounds(IntPtr h){return true;}
    internal static Rectangle BoundsNow=new Rectangle(0,0,800,600);
    internal static Func<Rectangle> ReadBounds;
    internal static Rectangle DisplayBounds(IntPtr h){return ReadBounds==null?BoundsNow:ReadBounds();}
    internal static WindowFrame Capture(IntPtr h,WindowFrame previous,bool client,bool full){return null;}
}
internal sealed class MinimizeEffect {
    internal static bool Ready=true;
    internal static void Warm(){}
    internal MinimizeEffect(IntPtr h,bool restore){throw new NotSupportedException();}
    internal void Cancel(){}
    internal Task Play(WindowFrame frame,Point dock,Action prepared,Action expanded){throw new NotSupportedException();}
}
internal sealed class WindowPreview : IDisposable {
    internal static int EmptyAttempts;
    internal static int DrawCalls;
    internal static bool FailFirstDraw;
    internal Size Size;
    internal WindowPreview(IntPtr dest,IntPtr source){Size=EmptyAttempts-- > 0?Size.Empty:new Size(800,600);}
    internal bool Draw(Rectangle dest,Rectangle? source,byte alpha){return ++DrawCalls!=1||!FailFirstDraw;}
    public void Dispose(){}
}
internal static class ThumbnailMotion {
    internal static int Frames;
    internal static Rectangle Destination;
    internal static Task<bool> Play(Rectangle target,Point icon,Func<bool> current,Func<Rectangle,byte,bool> draw){
        bool shown=current()&&TransitionSurface.Visible&&draw(target,255);
        if(shown){Frames++;Destination=target;}
        return Task.FromResult(shown);
    }
}
