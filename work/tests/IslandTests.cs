using System;
using System.IO;
using System.Windows;
using System.Reflection;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

internal static class IslandTests {
    const BindingFlags Flags=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance|BindingFlags.Static;
    static Type type,activity;
    static Window window;
    static string root;
    [DllImport("user32.dll",CharSet=CharSet.Unicode,SetLastError=true)]static extern IntPtr CreateDesktop(string name,IntPtr device,IntPtr mode,int flags,uint access,IntPtr attrs);
    [DllImport("user32")]static extern bool CloseDesktop(IntPtr desktop);
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)] struct Startup {
        public int Size; public string Reserved,Desktop,Title; public int X,Y,Width,Height,XCount,YCount,Fill,Flags;
        public short Show,ReservedSize;public IntPtr ReservedData,In,Out,Error;
    }
    [StructLayout(LayoutKind.Sequential)] struct Handles {public IntPtr Process,Thread;public int ProcessId,ThreadId;}
    [DllImport("kernel32",CharSet=CharSet.Unicode,SetLastError=true)]static extern bool CreateProcess(string exe,System.Text.StringBuilder args,IntPtr processSecurity,IntPtr threadSecurity,bool inherit,uint flags,IntPtr env,string cwd,ref Startup start,out Handles child);
    [DllImport("kernel32")]static extern uint WaitForSingleObject(IntPtr h,uint timeout);
    [DllImport("kernel32")]static extern bool GetExitCodeProcess(IntPtr h,out int code);
    [DllImport("kernel32")]static extern bool CloseHandle(IntPtr h);
    static void Check(bool ok,string reason){if(!ok)throw new Exception(reason);}
    static object Get(string field){return type.GetField(field,Flags).GetValue(window);}
    static void Call(string name,params object[] values){type.GetMethod(name,Flags).Invoke(window,values);}
    static void Wait(int ms){
        var frame=new DispatcherFrame();
        var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(ms)};
        timer.Tick+=(s,e)=>{timer.Stop();frame.Continue=false;};
        timer.Start();Dispatcher.PushFrame(frame);
    }
    static void Shot(string key){
        Wait(330);
        window.UpdateLayout();
        var g=(Grid)window.Content;
        var canvas=new RenderTargetBitmap(660,(int)(window.Height*1.5),144,144,PixelFormats.Pbgra32);
        canvas.Render(g);
        var enc=new PngBitmapEncoder();enc.Frames.Add(BitmapFrame.Create(canvas));
        using(var f=File.Create(Path.Combine(root,key+".png")))enc.Save(f);
        var body=(FrameworkElement)Get("body");
        if(body!=null){
            Check(body.ActualHeight<=320&&body.ActualWidth<=369,key+" overflow "+body.ActualWidth+" / "+body.ActualHeight);
            Check(body.ActualHeight>25,key+" empty content");
        }
    }
    static object Item(string id,int priority){
        object a=Activator.CreateInstance(activity,true);
        activity.GetField("Id",Flags).SetValue(a,id);
        activity.GetField("Title",Flags).SetValue(a,"语音通话");
        activity.GetField("Subtitle",Flags).SetValue(a,"微信  ·  01:35");
        activity.GetField("Compact",Flags).SetValue(a,"01:35");
        activity.GetField("Glyph",Flags).SetValue(a,"\uE717");
        activity.GetField("Color",Flags).SetValue(a,"#63E89D");
        activity.GetField("Priority",Flags).SetValue(a,priority);
        activity.GetField("Open",Flags).SetValue(a,(Action)(()=>{}));
        activity.GetField("ActionLabel",Flags).SetValue(a,"返回通话");
        return a;
    }
    static string Primary(){var a=Get("current");return a==null?null:(string)activity.GetField("Id",Flags).GetValue(a);}
    static void SavedState(){
        var asm=type.Assembly;
        var updates=asm.GetType("DockUpdates",true);
        var version=asm.GetName().Version;
        var same=new Version(version.ToString());
        var next=new Version(version.Major,version.Minor,version.Build+1,0);
        // When the patch number is zero, clamping it at zero tests the same
        // version twice. A beta may upgrade to its same-number stable build.
        var previous=version.Build>0?new Version(version.Major,version.Minor,version.Build-1,0):
            version.Minor>0?new Version(version.Major,version.Minor-1,0,0):new Version(version.Major-1,0,0,0);
        Check(previous<version&&next>version,"test versions must straddle the running build");
        bool beta=System.Diagnostics.FileVersionInfo.GetVersionInfo(asm.Location).ProductVersion.Contains("-beta");
        Func<Version,bool,bool> allowed=(v,official)=>(bool)updates.GetMethod("CanUpdate",Flags).Invoke(null,new object[]{version,v,official});
        Check(allowed(same,true)==beta&&!allowed(same,false),"same-version update policy");
        Check(!allowed(previous,true)&&!allowed(previous,false)&&allowed(next,true)&&allowed(next,false),"upgrade/downgrade");
        var t=asm.GetType("IslandOptions",true);
        Func<object> create=()=>Activator.CreateInstance(t,true);
        Func<object,System.Collections.IList> order=o=>(System.Collections.IList)t.GetField("Order",Flags).GetValue(o);
        Func<object,string,bool> enabled=(o,id)=>(bool)t.GetMethod("Enabled",Flags).Invoke(o,new object[]{id});
        var original=create();
        var list=order(original);
        var ids=list.Cast<object>().Select(e=>(string)e.GetType().GetField("Id",Flags).GetValue(e)).ToArray();
        Check(ids.Length==ids.Distinct().Count()&&ids.Length>0,"duplicate activity");
        foreach(string id in ids){
            bool before=enabled(original,id);
            t.GetMethod("Toggle",Flags).Invoke(original,new object[]{id});
            Check(enabled(create(),id)!=before,"toggle persistence "+id);
            t.GetMethod("Toggle",Flags).Invoke(original,new object[]{id});
            Check(enabled(create(),id)==before,"restore "+id);
        }
        object first=list[0];
        var move=t.GetMethod("Move",Flags);
        move.Invoke(original,new object[]{first,-1});
        Check(order(create())[0]==first,"top boundary");
        move.Invoke(original,new object[]{first,1});
        Check(order(create())[1]==first,"saved order");
        move.Invoke(original,new object[]{first,-1});
        Check(order(create())[0]==first,"restored order");
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        System.Threading.SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(app.Dispatcher));
        Func<Window> fresh=()=>(Window)Activator.CreateInstance(type,Flags,null,new object[]{false},null);
        window=fresh();window.Show();Wait(150);
        Call("StartTimer",0,true);Check((int)Get("duration")==0,"invalid timer");
        Call("StartTimer",25,true);Call("ToggleTimer");
        int seconds=(int)Get("paused");Check(seconds>0&&seconds<=1500,"paused timer");
        window.Close();
        window=fresh();window.Show();Wait(150);
        t.GetMethod("Save",Flags).Invoke(null,new object[]{"Todos","1|测试待办"});
        Call("InitClock");
        Check((int)Get("paused")==seconds&&(int)Get("duration")==1500&&(bool)Get("focus"),"restored timer");
        Call("TickClock");Check(Primary()=="agenda","past due reminder");
        Call("Withdraw","agenda");Call("TickClock");Check(Primary()=="timer","duplicate reminder");
        Call("ToggleTimer");Check(Get("deadline")!=null,"resumed timer");
        type.GetField("deadline",Flags).SetValue(window,DateTime.UtcNow.AddSeconds(-2));
        Call("TickClock");
        Check(Primary()=="timer"&&(int)Get("duration")==0&&Get("deadline")==null,"timer expiry");
        window.Close();app.Shutdown();
        Console.WriteLine("PASS update policy, "+ids.Length+" persisted switches, sorting, timer restoration, expiry, single reminder");
    }
    static int queries;
    static CancellationToken lastQuery;
    static async Task<T> SyntheticSong<T>(string title,string artist,string album,double length,string id,CancellationToken token){
        queries++;lastQuery=token;
        await Task.Delay(title=="A"?1300:10); // Deliberately complete out of order.
        var result=Activator.CreateInstance(typeof(T),true);
        typeof(T).GetField("Source",Flags).SetValue(result,"LRCLIB");
        typeof(T).GetField("Lrc",Flags).SetValue(result,"[00:00]"+title+" · 第一行\n[00:02]第二行\n[00:05]第三行\n[00:08]第四行\n[00:11]第五行");
        return (T)result;
    }
    static void Music(){
        var asm=type.Assembly;
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(app.Dispatcher));
        window=(Window)Activator.CreateInstance(type,Flags,null,new object[]{false},null);
        window.Show();Wait(220);
        ((DispatcherTimer)Get("pulse")).Stop();
        Call("Navigate","prefs");Shot("prefs-new");
        Call("SetMode",true,true);
        Action<string,object> set=(name,value)=>type.GetField(name,Flags).SetValue(window,value);
        Action<string> song=name=>{
            ((TextBlock)Get("song")).Text=name;
            ((TextBlock)Get("artist")).Text="测试歌手";
            set("trackKey",name);set("allowSongLookup",true);set("publishedDuration",100d);set("fraction",0.01d);
            Call("TickLyrics");
        };
        song("A");Call("Navigate","lyrics");Shot("lyrics-offline");
        var lyrics=Get("lyrics");var t=lyrics.GetType();
        Func<string,object> field=name=>t.GetField(name,Flags).GetValue(lyrics);
        Func<string> current=()=>(string)t.GetProperty("Current",Flags).GetValue(lyrics,null);
        Check(!(bool)field("online"),"online matching started before opt-in");
        foreach(var id in new[]{"cloudmusic.exe","QQMusic.exe","SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify","KuGou.exe","KwMusic.exe","AppleInc.AppleMusic_abc!App"})
            Check((bool)t.GetMethod("MusicSource",Flags).Invoke(null,new object[]{id}),"player "+id);
        Check(!(bool)t.GetMethod("MusicSource",Flags).Invoke(null,new object[]{"msedge.exe"}),"unexpected browser");
        var hook=t.GetField("Lookup",Flags);
        var response=asm.GetType("OnlineLyrics+Result",true);
        hook.SetValue(lyrics,Delegate.CreateDelegate(hook.FieldType,typeof(IslandTests).GetMethod("SyntheticSong",Flags).MakeGenericMethod(response)));
        ((Button)field("onlineButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Shot("lyrics-consent");Check(queries==0,"network before consent");
        t.GetMethod("SetOnline",Flags).Invoke(lyrics,new object[]{true});
        Wait(710);Check(queries==1,"first request");
        var first=lastQuery;
        song("B");Check(first.IsCancellationRequested,"track change did not cancel");
        Wait(1450);
        Check(queries==2&&current()=="B · 第一行"&&(string)Get("shownLyrics")==current(),"stale track replaced new song");
        set("fraction",.06);set("playing",false);Call("TickLyrics");
        Check(current()=="第三行","seek while paused");Shot("lyrics-online");
        set("fraction",.01);Call("TickLyrics");
        Check(current()=="B · 第一行"&&queries==2,"seek caused request");
        song("C");Wait(700);
        ((Button)field("onlineButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(current()==null&&Get("shownLyrics")==null&&!(bool)field("online"),"offline did not clear display");
        song("D");Wait(650);Check(queries==3,"network after disabling");
        ((Action)field("TurnOff"))();Check(Get("lyrics")==null&&Get("shownLyrics")==null,"lyrics toggle");
        var prefs=Get("prefs");
        Check(!(bool)prefs.GetType().GetMethod("Enabled",Flags).Invoke(Activator.CreateInstance(prefs.GetType(),true),new object[]{"lyrics"}),"lyrics not disabled on restart");
        var setup=asm.GetType("InfLinkSetup",true);
        var helper=(Window)Activator.CreateInstance(setup,true);
        helper.Show();Wait(250);
        for(int i=0;i<40&&(bool)setup.GetField("scanning",Flags).GetValue(helper);i++)Wait(100);
        Check(setup.GetField("plan",Flags).GetValue(helper)!=null,"component detection failed");
        Check(((CheckBox)setup.GetField("accelerate",Flags).GetValue(helper)).IsVisible,"missing download switch");
        helper.Close();
        var resource=(string)setup.GetField("Wizard",Flags).GetRawConstantValue();
        using(var file=asm.GetManifestResourceStream(resource)){
            Check(file!=null&&file.Length>100000&&file.ReadByte()==77&&file.ReadByte()==90,"missing embedded wizard");
        }
        var home=Path.Combine(root,Guid.NewGuid().ToString("N"));
        Func<bool,bool,bool,string> kind=(manager,other,match)=>{
            var plan=setup.GetMethod("MakePlan",Flags).Invoke(null,new object[]{home,"test","3.1.45.205680",manager,other,match,false});
            return plan.GetType().GetField("Kind",Flags).GetValue(plan).ToString();
        };
        Check(kind(false,false,true)=="Full","fresh install");
        Check(kind(true,false,false)=="Plugin","manager already present");
        Check(kind(false,true,false)=="None"&&kind(false,false,false)=="None","unknown manager or client");
        var folder=Directory.CreateDirectory(Path.Combine(home,"plugins"));
        var plugin=Path.Combine(folder.FullName,"InfLink-rs.plugin");
        try{
            File.WriteAllText(plugin,"fixture");
            Check(kind(true,false,false)=="None","conflicting plugin");
            var original=Path.Combine(root,"InfLink","InfLink-rs.plugin");
            if(File.Exists(original)){
                File.Copy(original,plugin,true);
                Check(kind(true,false,false)=="None"&&kind(false,false,true)=="Full","installed or missing manager");
                File.Move(plugin,plugin+".disabled");
                Check(kind(true,false,false)=="Restore","disabled plugin");
            }
        }finally{
            File.Delete(plugin);File.Delete(plugin+".disabled");Directory.Delete(folder.FullName);Directory.Delete(home);
        }
        window.Close();app.Shutdown();
        Console.WriteLine("PASS music settings, local-only, consent, delayed results, seek, disable, supported players, bundled wizard and installation plans");
    }
    static void Run(){
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        System.Threading.SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(app.Dispatcher));
        window=(Window)Activator.CreateInstance(type,Flags,null,new object[]{false},null);
        window.Show();Wait(480);Call("ClearSession");Call("SetMode",false,false);Call("DrawActivity");Shot("idle");
        Call("Expand",true);Check((string)Get("page")=="search","Idle tap does not search");
        Call("Expand",false);
        Call("SetMode",true,true);((TextBlock)Get("song")).Text="Daybreak";((TextBlock)Get("artist")).Text="Chino";
        Call("DrawActivity");Shot("song");Call("Expand",true);Shot("player");
        Check(((Button)Get("play")).Content.ToString()=="\uE769","missing pause control");
        var play=(Button)Get("play");
        var hit=window.InputHitTest(play.TranslatePoint(new Point(26,14),window)) as DependencyObject;
        while(hit!=null&&hit!=play)hit=VisualTreeHelper.GetParent(hit);
        Check(hit==play,"overlapping visual blocks media control");
        Call("Expand",false);
        Call("FinishGesture",new Vector(0,50),false);
        Check((string)Get("page")=="search","swipe down");Call("Expand",false);
        Call("Publish",Item("mic",8));Check(Primary()=="media","mic displaced music");
        Call("Publish",Item("camera",8));Check(((StackPanel)Get("indicators")).Children.Count==2,"privacy dots");
        var dots=((StackPanel)Get("indicators")).Children;
        var firstDot=dots[0];var queue=Get("activities");
        queue.GetType().GetMethod("Hide",Flags).Invoke(queue,new object[]{"camera"});
        Call("DrawActivity");
        Check(dots.Count==2&&dots[0]==firstDot,"refresh retains indicators, including a hidden activity");
        Call("Withdraw","mic");
        Check(dots.Count==1&&((SolidColorBrush)((Border)dots[0]).Background).Color==Color.FromRgb(86,222,120),"remaining camera indicator");
        Call("Withdraw","camera");Check(dots.Count==0,"privacy indicators cleared");
        Call("StartTimer",25,true);Check(Primary()=="timer","timer did not compact media");Shot("timer-mini");
        Call("Publish",Item("call",100));Check(Primary()=="call","call priority");
        Call("SetMode",true,true);
        Check(!((Grid)((Grid)window.Content).FindName("MiniPlayer")).IsVisible,"metadata overlay on call");
        Shot("phone");Call("Expand",true);Shot("phone-open");Call("Expand",false);
        Call("Withdraw","call");Check(Primary()=="timer","timer restoration");
        Call("ToggleTimer");Check(Primary()=="media","paused should yield to playing media");
        Call("ToggleTimer");Call("Expand",true);Shot("countdown");Call("Expand",false);
        Call("FinishGesture",new Vector(-70,8),false);Check(Primary()=="media","swipe priority");
        Call("OpenActivity","timer");Check(Primary()=="timer","activity reactivation");
        Call("ResetTimer");Call("Expand",false);
        Call("Publish",Item("volume",80));Check(Primary()=="volume","volume should occupy primary");
        Call("Withdraw","volume");Check(Primary()=="media","restore media after HUD");
        Call("Publish",Item("call",100));Call("SelectActivity","media");Call("DrawActivity");
        Check(Primary()=="media","bubble swap");
        Call("Withdraw","call");Call("Publish",Item("call",100));
        Check(Primary()=="call","another call must preempt a selected activity");
        Call("Withdraw","call");
        Call("ShowNotice","提醒","来自测试的通知",(Action)(()=>{}));Shot("notice");Call("ClearNotice");
        foreach(string id in "home activities prefs timer agenda ai clipboard files control graph games kit lyrics weather world wallpaper search".Split(' ')){
            var tools=Get("tools");
            Action<string,object> state=(key,value)=>tools.GetType().GetField(key,Flags).SetValue(tools,value);
            if(id=="ai"){
                state("provider","account");state("probed",true);state("accountReady",true);
                state("question","如何准备周五的项目例会？");
                state("reply","先请每位负责人更新进度和风险。会上用 5 分钟回顾目标，15 分钟讨论需要决策的问题，最后确认每项任务的负责人和截止日期。");
                state("notice","回答");
            }
            Call("Navigate",id);Shot(id);
            if(id=="ai"){
                Action<int> view=n=>tools.GetType().GetMethod("ShowAssistant",Flags).Invoke(tools,new object[]{n});
                var clientMap=(System.Collections.IDictionary)tools.GetType().GetField("clients",Flags).GetValue(tools);
                var statuses=(System.Collections.IDictionary)tools.GetType().GetField("clientStates",Flags).GetValue(tools);
                var clientType=type.Assembly.GetType("CatalogApp");
                foreach(string label in new[]{"千问","豆包","DeepSeek Harness","Gemini","Copilot"}){
                    var entry=Activator.CreateInstance(clientType,true);
                    clientType.GetField("Name",Flags).SetValue(entry,label);
                    clientMap[label]=entry;
                }
                statuses["qwen"]="limited";statuses["doubao"]="login";statuses["dsh"]="installed";
                tools.GetType().GetMethod("AssistantOptions",Flags).Invoke(tools,null);Shot("ai-settings");
                var appInfo=type.Assembly.GetType("IslandClientChat").GetMethod("ById",Flags);
                state("channel",appInfo.Invoke(null,new object[]{"qwen"}));view(3);Shot("ai-qwen");
                state("channel",appInfo.Invoke(null,new object[]{"doubao"}));view(3);Shot("ai-doubao");
                state("channel",appInfo.Invoke(null,new object[]{"dsh"}));view(3);Shot("ai-dsh");
                view(2);Shot("ai-api");
                state("provider","office");state("agent",true);state("question","创建 Excel 预算表：项目,金额；交通,120");
                view(0);tools.GetType().GetMethod("SendQuestion",Flags).Invoke(tools,null);Shot("ai-office");
            }
            Check(Get("body") is Panel||Get("body") is Decorator||Get("body") is ContentControl,id+" error");
        }
        Call("Navigate","timer");Call("Detach","timer","计时");
        Check(Get("detached")!=null,"standalone");((Window)Get("detached")).Close();
        window.Close();app.Shutdown();
        Console.WriteLine("PASS private island: priority, media, pause, restoration, hide, reopen, notice, layouts, detach");
    }
    [STAThread]static int Main(string[] args){
        try{
            if(args.Length==2||args[2]!="--private"){
                var name="ChinoIsland"+Guid.NewGuid().ToString("N");
                var desktop=CreateDesktop(name,IntPtr.Zero,IntPtr.Zero,0,0x1ff,IntPtr.Zero);
                Check(desktop!=IntPtr.Zero,"private desktop");
                try{
                    string exe=Assembly.GetExecutingAssembly().Location;
                    var command=new System.Text.StringBuilder("\""+exe+"\" \""+args[0]+"\" \""+args[1]+"\" --private");
                    if(args.Length==3)command.Append(" "+args[2]);
                    var start=new Startup{Size=Marshal.SizeOf(typeof(Startup)),Desktop=name};
                    Handles child;
                    Check(CreateProcess(exe,command,IntPtr.Zero,IntPtr.Zero,true,0,IntPtr.Zero,null,ref start,out child),"launch probe");
                    try{
                        Check(WaitForSingleObject(child.Process,45000)==0,"timeout");
                        int status;Check(GetExitCodeProcess(child.Process,out status),"exit code");return status;
                    }finally{CloseHandle(child.Thread);CloseHandle(child.Process);}
                }finally{CloseDesktop(desktop);}
            }
            root=args[1];
            Assembly asm=Assembly.LoadFrom(args[0]);type=asm.GetType("Island",true);activity=asm.GetType("IslandActivity",true);
            var hive=Path.Combine(root,"test-"+Guid.NewGuid().ToString("N")+".hiv");
            if(args.Length==4&&args[3]=="music"){PanelSettingsTests.PrivateRegistry(hive,Music);return 0;}
            if(args.Length==4&&args[3]!="saved"){
                string mode=args[3];
                string[] panelArgs=mode=="preferences"?new[]{args[0],hive}:new[]{args[0],hive,mode};
                int code=1;
                Action panel=()=>code=(int)typeof(PanelSettingsTests).GetMethod("Main",Flags).Invoke(null,new object[]{panelArgs});
                if(mode=="preferences"||mode=="tablet-component")panel();
                else PanelSettingsTests.PrivateRegistry(hive,panel);
                return code;
            }
            PanelSettingsTests.PrivateRegistry(hive,args.Length==4?(Action)SavedState:Run);
            return 0;
        }catch(Exception e){Console.WriteLine(e.ToString());return 1;}
    }
}
