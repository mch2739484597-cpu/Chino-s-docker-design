using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Automation;
using System.Windows.Threading;
using Forms=System.Windows.Forms;

// A slow accessibility provider or an unavailable radio must never stall the
// dispatcher, nor hold up an unrelated indicator such as the camera.
internal sealed partial class IslandSignals : IDisposable {
    readonly Dispatcher ui=Dispatcher.CurrentDispatcher;
    readonly Action<IslandActivity> publish;
    readonly Action<string> clear;
    readonly Func<string,bool> enabled;
    readonly DispatcherTimer timer;
    readonly Stopwatch elapsed=Stopwatch.StartNew();
    readonly List<Source> sources=new List<Source>();
    volatile bool disposed;

    sealed class Source {
        internal string Id,Previous;
        internal int Interval,Generation;
        internal long Next;
        internal bool Active,Busy,Initialized;
        internal Func<Task<Sample>> Read;
    }
    sealed class Sample {
        internal string Key;
        internal IslandActivity Value;
        internal Sample(string key,IslandActivity value){Key=key;Value=value;}
    }

    internal IslandSignals(Action<IslandActivity> publish,Action<string> clear,Func<string,bool> enabled){
        this.publish=publish;this.clear=clear;this.enabled=enabled;
        Add("call",900,ReadCall);
        Add("record",1500,()=>ReadCapture(false));
        Add("screen",1500,()=>ReadCapture(true));
        Add("clock",1000,ReadClock);
        sources.Add(new Source{Id="camera",Interval=1000,Read=()=>Task.Run((Func<Sample>)camera.Read)});
        sources.Add(new Source{Id="mic",Interval=1000,Read=()=>Task.Run((Func<Sample>)microphone.Read)});
        Add("power",1250,ReadPower);
        CheckVolume();
        sources.Add(new Source{Id="bluetooth",Interval=5000,Read=()=>Task.Run((Func<Task<Sample>>)ReadBluetooth)});
        timer=new DispatcherTimer(DispatcherPriority.Background,ui){Interval=TimeSpan.FromMilliseconds(250)};
        timer.Tick+=Tick;timer.Start();
    }
    void Add(string id,int interval,Func<Sample> read){
        sources.Add(new Source{Id=id,Interval=interval,Read=()=>Task.Run(read)});
    }
    void Tick(object sender,EventArgs e){
        if(disposed)return;
        long now=elapsed.ElapsedMilliseconds;
        foreach(var s in sources){
            if(!enabled(s.Id)){
                if(s.Active){
                    s.Active=s.Initialized=false;s.Previous=null;s.Next=0;s.Generation++;
                    if(s.Id=="camera"){camera.Dispose();camera=new PrivacyWatch(true);}
                    if(s.Id=="mic"){microphone.Dispose();microphone=new PrivacyWatch(false);}
                    clear(s.Id);
                }
                continue;
            }
            s.Active=true;
            if(!s.Busy&&now>=s.Next){
                s.Next=now+s.Interval;Poll(s);
            }
        }
        CheckCaps();
        CheckVolume();
        CheckBrightness(now);
    }
    async void Poll(Source source){
        source.Busy=true;
        int generation=source.Generation;
        Sample sample;
        try{sample=await source.Read().ConfigureAwait(false);}
        catch(Exception){sample=null;}
        Post(()=>{
            source.Busy=false;
            if(generation!=source.Generation||!enabled(source.Id))return;
            if(sample==null){
                // A provider failure isn't a mute event, a disconnect or a call.
                if(source.Initialized)clear(source.Id);
                source.Initialized=false;source.Previous=null;
                source.Next=elapsed.ElapsedMilliseconds+4000;
                return;
            }
            bool first=!source.Initialized;
            source.Initialized=true;
            if(!first&&sample.Key==source.Previous)return;
            source.Previous=sample.Key;
            if(sample.Value==null){if(!first)clear(source.Id);}
            else if(!first||sample.Value.Seconds==0)publish(sample.Value);
        });
    }
    void Post(Action work){
        if(disposed||ui.HasShutdownStarted)return;
        ui.BeginInvoke(DispatcherPriority.Background,new Action(()=>{if(!disposed)work();}));
    }
    public void Dispose(){
        if(disposed)return;
        disposed=true;timer.Stop();timer.Tick-=Tick;
        if(volumeFeed!=null){volumeFeed.Dispose();volumeFeed=null;}
        StopBrightness();camera.Dispose();microphone.Dispose();
    }

    static IslandActivity Notice(string id,string title,string subtitle,string compact,string glyph,string color){
        return new IslandActivity{Id=id,Title=title,Subtitle=subtitle,Compact=compact,Glyph=glyph,
            Color=color,Priority=80,Seconds=3};
    }
    static void Settings(IslandActivity item,string section){
        item.ActionLabel="打开设置";
        item.Open=()=>{
            try{using(Process.Start(new ProcessStartInfo("ms-settings:"+section){UseShellExecute=true})){}}
            catch(Exception){}
        };
    }
    bool? caps;
    void CheckCaps(){
        if(!enabled("caps")){
            if(caps.HasValue){caps=null;clear("caps");}
            return;
        }
        // The toggle bit belongs to the UI thread's message queue.
        bool on=Forms.Control.IsKeyLocked(Forms.Keys.CapsLock);
        if(caps.HasValue&&caps.Value!=on){
            var a=Notice("caps",on?"大写锁定已开启":"大写锁定已关闭","Caps Lock",on?"ABC":"abc","\uE84B",on?"#FFD60A":"#B5B5BA");
            a.Seconds=2;publish(a);
        }
        caps=on;
    }

    sealed class Surface {
        internal IntPtr Handle;
        internal int Pid;
        internal string App,Kind;
        internal bool Live(){
            int pid;
            return Desktop.GetWindowThreadProcessId(Handle,out pid)!=0&&pid==Pid&&
                (Desktop.IsWindowVisible(Handle)||Desktop.IsIconic(Handle));
        }
        internal void Focus(){
            if(!Live())return;
            if(Desktop.IsIconic(Handle))Desktop.ShowWindowAsync(Handle,9);
            Desktop.SetForegroundWindow(Handle);
        }
        internal Sample Activity(string title,string subtitle,string compact,string glyph,string color){
            return new Sample(Pid+":"+Handle+":"+subtitle+":"+compact,new IslandActivity{
                Id=Kind,Title=title,Subtitle=subtitle,Compact=compact,Glyph=glyph,Color=color,
                Priority=Kind=="record"||Kind=="screen"?45:40,Open=Focus,ActionLabel="返回"+App});
        }
    }
    readonly object surfaceLock=new object();
    readonly Dictionary<IntPtr,int> unrelated=new Dictionary<IntPtr,int>();
    List<Surface> surfaces;
    long nextScan,resetUnrelated;
    // Share one top-level enumeration between the four window providers.
    // Never walk arbitrary applications' accessibility trees.
    IEnumerable<Surface> Surfaces(string kind){
        lock(surfaceLock){
            if(surfaces==null||elapsed.ElapsedMilliseconds>=nextScan){
                if(elapsed.ElapsedMilliseconds>=resetUnrelated){
                    unrelated.Clear();resetUnrelated=elapsed.ElapsedMilliseconds+15000;
                }
                var current=new List<Surface>();
                Desktop.EnumWindows((h,p)=>{
                    if(disposed)return false;
                    try{
                        if(!Desktop.IsWindowVisible(h)&&!Desktop.IsIconic(h))return true;
                        int pid;
                        if(Desktop.GetWindowThreadProcessId(h,out pid)==0)return true;
                        int known;
                        if(unrelated.TryGetValue(h,out known)&&known==pid)return true;
                        string path=WindowIdentity.Executable(h,pid);
                        if(String.IsNullOrEmpty(path))return true;
                        string app,group;
                        switch(Path.GetFileNameWithoutExtension(path).ToLowerInvariant()){
                            case "wechat":case "weixin":group="call";app="微信";break;
                            case "qq":case "qqnt":group="call";app="QQ";break;
                            case "soundrecorder":case "voicerecorder":case "windowssoundrecorder":
                                group="record";app="录音机";break;
                            case "obs64":case "obs32":group="screen";app="OBS Studio";break;
                            case "snippingtool":case "screenclippinghost":group="screen";app="截图工具";break;
                            case "gamebar":case "gamebarftserver":group="screen";app="Game Bar";break;
                            case "time":case "windowsalarms":case "windowsclock":case "clock":
                                if(path.IndexOf("Microsoft.WindowsAlarms_",StringComparison.OrdinalIgnoreCase)<0)return true;
                                group="clock";app="时钟";break;
                            default:unrelated[h]=pid;return true;
                        }
                        int cloaked;
                        if(Desktop.DwmGetWindowAttribute(h,14,out cloaked,4)==0&&cloaked!=0)return true;
                        if(group=="call"&&(Desktop.GetWindowLong(h,-20)&0x08000000)!=0)return true;
                        current.Add(new Surface{Handle=h,Pid=pid,Kind=group,App=app});
                    }catch(Exception){}
                    return true;
                },IntPtr.Zero);
                surfaces=current;nextScan=elapsed.ElapsedMilliseconds+800;
            }
            return surfaces.Where(w=>w.Kind==kind);
        }
    }
    static AutomationElementCollection Controls(Surface s,ControlType type){
        if(!s.Live())return null;
        var root=AutomationElement.FromHandle(s.Handle);
        if(root==null)return null;
        return root.FindAll(TreeScope.Descendants,new AndCondition(
            new PropertyCondition(AutomationElement.ControlTypeProperty,type),
            new PropertyCondition(AutomationElement.IsEnabledProperty,true),
            new PropertyCondition(AutomationElement.IsOffscreenProperty,false)));
    }
    static bool Matches(string label,string choices){
        return Regex.IsMatch((label??"").Trim(),"^(?:"+choices+")$",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    }
    // Both buttons must be unambiguous. Keep only runtime IDs between polls.
    string CallButtons(Surface s,bool? answer,string expected){
        if(!s.Live()||Desktop.IsIconic(s.Handle)||!ChatActivation.CallSurface(s.Handle))return null;
        var controls=Controls(s,ControlType.Button);
        if(controls==null)return null;
        AutomationElement accept=null,reject=null;
        foreach(AutomationElement b in controls){
            string name=b.Current.Name;
            bool yes=Matches(name,"接听|接听通话|接受通话|Answer|Answer Call|Accept Call");
            if(!yes&&!Matches(name,"拒接|拒绝|拒绝通话|Decline|Decline Call|Reject Call"))continue;
            if(b.Current.ProcessId!=s.Pid||b.Current.BoundingRectangle.IsEmpty||
               !(bool)b.GetCurrentPropertyValue(AutomationElement.IsInvokePatternAvailableProperty))return null;
            if(yes){if(accept!=null)return null;accept=b;}
            else{if(reject!=null)return null;reject=b;}
        }
        if(accept==null||reject==null)return null;
        string key=String.Join(".",accept.GetRuntimeId())+"/"+String.Join(".",reject.GetRuntimeId());
        if(answer.HasValue&&!disposed&&key==expected&&s.Live()&&ChatActivation.CallSurface(s.Handle))
            ChatActivation.Invoke(answer.Value?accept:reject);
        return key;
    }
    void Answer(Surface s,string expected,bool answer){
        if(disposed||!enabled("call"))return;
        Task.Run(()=>{
            try{
                if(!disposed)CallButtons(s,answer,expected);
            }catch(Exception){}
        });
    }
    Sample ReadCall(){
        var s=Surfaces("call").FirstOrDefault(w=>w.Live()&&ChatActivation.CallSurface(w.Handle));
        if(s==null)return new Sample("",null);
        var sample=s.Activity(s.App,"轻点返回通话窗口","通话","\uE717","#30D158");
        var item=sample.Value;item.Priority=100;item.ActionLabel="返回通话";
        try{
            string key=CallButtons(s,null,null);
            if(key!=null){
                sample.Key+=":"+key;
                item.Compact="来电";item.Subtitle="等待接听";
                item.ActionLabel="接听";item.Open=()=>Answer(s,key,true);
                item.SecondLabel="拒绝";item.Second=()=>Answer(s,key,false);
            }
        }catch(Exception){}
        return sample;
    }
    Sample ReadCapture(bool screen){
        foreach(var s in Surfaces(screen?"screen":"record")){
            try{
                var buttons=Controls(s,ControlType.Button);
                if(buttons==null)continue;
                bool stop=false,paused=false;
                foreach(AutomationElement b in buttons){
                    string name=b.Current.Name;
                    stop|=Matches(name,@"(?:停止录制|停止录屏|停止录音|Stop Recording|Stop Capture)(?:\s*[(（].*?[)）])?");
                    if((s.App=="录音机"||s.App=="截图工具")&&Matches(name,"停止|Stop"))
                        stop|=Regex.IsMatch(b.Current.AutomationId??"","record|capture",RegexOptions.IgnoreCase);
                    paused|=Matches(name,"继续录制|继续录音|恢复录制|Resume Recording|Resume");
                }
                if(!stop)continue;
                string text=screen?"屏幕录制":"录音";
                string state=paused?text+"已暂停":"正在"+text;
                return s.Activity(s.App,state,paused?"已暂停":text+"中",screen?"\uE7F4":"\uE7C8","#FF453A");
            }catch(Exception){}
        }
        return new Sample("",null);
    }
    Sample ReadClock(){
        foreach(var s in Surfaces("clock")){
            try{
                var buttons=Controls(s,ControlType.Button);
                if(buttons==null)continue;
                bool running=false;
                foreach(AutomationElement b in buttons)
                    running|=Matches(b.Current.Name,"暂停(?:计时器|倒计时|秒表)?|Pause(?: timer| stopwatch)?");
                if(!running)continue;
                var text=Controls(s,ControlType.Text);
                if(text==null)continue;
                foreach(AutomationElement t in text){
                    string value=(t.Current.Name??"").Trim();
                    if(!Matches(value,@"\d{1,2}:\d{2}(?::\d{2})?(?:[.,]\d{1,3})?"))continue;
                    return s.Activity("Windows 时钟","计时中   ·   "+value,value,"\uE916","#FF9F0A");
                }
            }catch(Exception){}
        }
        return new Sample("",null);
    }
}
