using System;
using System.Linq;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Automation;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Windows.UI.Notifications;
using Windows.UI.Notifications.Management;

internal sealed class MessageBanners : IDisposable {
    sealed class Message {internal string App,Title,Body;internal Windows.ApplicationModel.AppDisplayInfo Display;internal string AppId;internal IntPtr Popup;internal int PopupPid;internal long ProcessStarted;internal bool SystemPopup;internal uint? Id;internal DateTimeOffset Created;internal bool Generic;}
    readonly DispatcherTimer poll=new DispatcherTimer{Interval=TimeSpan.FromSeconds(2)};
    readonly Queue<Message> queue=new Queue<Message>();
    static readonly bool hasListener=Windows.Foundation.Metadata.ApiInformation.IsTypePresent("Windows.UI.Notifications.Management.UserNotificationListener");
    readonly Window anchor;
    readonly NotificationPlacement placement;
    readonly HashSet<IntPtr> inspecting=new HashSet<IntPtr>();
    sealed class NativeText { internal string[] Lines; internal DateTime Time; }
    readonly List<NativeText> recentNative=new List<NativeText>();
    Dictionary<uint,DateTimeOffset> seen=new Dictionary<uint,DateTimeOffset>();
    readonly DateTimeOffset started=DateTimeOffset.Now;
    bool disposed,reading;
    Window visible;
    Island island;
    int presentation;
    Message showing;
    bool locked;
    [DllImport("user32.dll")]static extern IntPtr OpenInputDesktop(uint flags,bool inherit,uint access);
    [DllImport("user32.dll")]static extern bool CloseDesktop(IntPtr desktop);
    static bool Interactive(){
        var desktop=OpenInputDesktop(0,false,1);if(desktop==IntPtr.Zero)return false;
        CloseDesktop(desktop);return true;
    }
    void SessionChanged(object sender,Microsoft.Win32.SessionSwitchEventArgs e){
        if(e.Reason!=Microsoft.Win32.SessionSwitchReason.SessionLock&&e.Reason!=Microsoft.Win32.SessionSwitchReason.SessionUnlock)return;
        anchor.Dispatcher.BeginInvoke(new Action(()=>{
            if(disposed)return;
            sessionRevision++;previews.Clear();locked=e.Reason==Microsoft.Win32.SessionSwitchReason.SessionLock;
            if(locked){queue.Clear();nativeCards.Clear();recentNative.Clear();lastContent.Clear();Dismiss();}
            else{WarmPreviews();Read();ShowNext();}
        }));
    }
    [DllImport("user32.dll",EntryPoint="SetWindowLongW")]static extern int SetWindowLong(IntPtr h,int index,int value);
    [DllImport("user32.dll")]static extern bool RegisterShellHookWindow(IntPtr h);
    delegate void Shown(IntPtr hook,uint evt,IntPtr hwnd,int obj,int child,uint thread,uint time);
    [DllImport("user32.dll")]static extern IntPtr SetWinEventHook(uint first,uint last,IntPtr module,Shown callback,uint pid,uint thread,uint flags);
    [DllImport("user32.dll")]static extern bool UnhookWinEvent(IntPtr hook);
    readonly Shown onShow;
    readonly IntPtr showHook,nameHook,locationHook;
    readonly Dictionary<IntPtr,uint> shellChecks=new Dictionary<IntPtr,uint>();
    readonly Dictionary<IntPtr,string> unreadTitles=new Dictionary<IntPtr,string>();
    [DllImport("user32.dll")]static extern bool DeregisterShellHookWindow(IntPtr h);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern uint RegisterWindowMessage(string name);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]delegate void Sound(int app);
    [DllImport("LumaGenie.dll",CallingConvention=CallingConvention.Cdecl,ExactSpelling=true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory|DllImportSearchPath.System32)]
    static extern void WatchChatAudio([In,Out]int[] stop,Sound notify);
    readonly int[] stop=new int[1];
    readonly uint shellMessage=RegisterWindowMessage("SHELLHOOK");
    readonly HwndSource host;
    readonly Dictionary<string,DateTime> details=new Dictionary<string,DateTime>(),conservative=new Dictionary<string,DateTime>();
    readonly HashSet<string> waiting=new HashSet<string>(),pendingSignal=new HashSet<string>();
    bool showDetails;
    internal MessageBanners(Window anchor,bool showDetails=true,Island island=null){
        this.showDetails=showDetails;
        this.anchor=anchor;host=HwndSource.FromHwnd(new WindowInteropHelper(anchor).Handle);
        placement=new NotificationPlacement(host.Handle);
        this.island=island;placement.SetIsland(island!=null);
        placement.OnPrivateCard=PrivateCard;placement.SetPrivate(!showDetails);
        Microsoft.Win32.SystemEvents.SessionSwitch+=SessionChanged;
        host.AddHook(Shell);RegisterShellHookWindow(host.Handle);
        onShow=(hook,evt,h,obj,child,thread,time)=>{
            if(disposed||obj!=0||child!=0||(Desktop.GetWindowLong(h,-16)&0x40000000)!=0)return;
            if(evt==0x800B){
                uint last;
                if(shellChecks.TryGetValue(h,out last)&&unchecked(time-last)<450)return;
                var cls=new System.Text.StringBuilder(80);Desktop.GetClassName(h,cls,cls.Capacity);
                if(cls.ToString()!="Windows.UI.Core.CoreWindow"||!NotificationPlacement.NearCorner(h))return;
                if(shellChecks.Count>=32)shellChecks.Clear();
                shellChecks[h]=time;
                if(NotificationPlacement.SystemHost(ProcessName(h)))Popup(h);
            }else if(evt==0x800C)UnreadChanged(h);else Popup(h);
        };
        showHook=SetWinEventHook(0x8002,0x8002,IntPtr.Zero,onShow,0,0,2);
        nameHook=SetWinEventHook(0x800C,0x800C,IntPtr.Zero,onShow,0,0,2);
        locationHook=SetWinEventHook(0x800B,0x800B,IntPtr.Zero,onShow,0,0,2);
        Desktop.EnumWindows((w,p)=>{if(Desktop.IsWindowVisible(w)&&NotificationPlacement.NearCorner(w))Popup(w);return true;},IntPtr.Zero);
        poll.Tick+=(s,e)=>{
            nativeCards.RemoveAll(c=>(DateTime.UtcNow-c.Time).TotalSeconds>7);
            Read();
            if(showDetails&&!locked&&!warming&&!previews.ContainsKey("微信")&&DateTime.UtcNow>=nextWarm){
                nextWarm=DateTime.UtcNow.AddSeconds(8);WarmPreviews();
            }
        };poll.Start();if(hasListener)Enable();
        WarmPreviews();
        Task.Factory.StartNew(()=>{try{WatchChatAudio(stop,app=>{
            if(!anchor.Dispatcher.HasShutdownStarted)anchor.Dispatcher.BeginInvoke(new Action(()=>Signal(app==1?"微信":"QQ",true)));
        });}catch(DllNotFoundException){}catch(EntryPointNotFoundException){}},TaskCreationOptions.LongRunning);
    }
    void PrivateCard(IntPtr h){
        string process=ProcessName(h);
        if(process==null)return;
        if(NotificationPlacement.SystemHost(process)){PrivateSystemCard(h);return;}
        var app=Client(process)??process;
        var message=new Message{App=app,Generic=true,Popup=h,Title="有新的提醒"};
        if(island!=null)SetOrigin(message,h,false);
        Detail(message);
    }
    async void PrivateSystemCard(IntPtr h){
        var when=DateTime.UtcNow;
        Read();
        await Task.Delay(780);
        if(disposed||locked||showDetails||!Desktop.IsWindowVisible(h)||lastSystemRecord>=when.AddMilliseconds(-850))return;
        Detail(new Message{App="Windows 通知",Generic=true,Popup=h,Title="有新的提醒"});
    }
    DateTime lastSystemRecord;
    internal void SetDetails(bool value){
        if(showDetails==value)return;
        showDetails=value;sessionRevision++;previews.Clear();details.Clear();lastContent.Clear();recentNative.Clear();nativeCards.Clear();
        queue.Clear();Dismiss();
        placement.SetPrivate(!value);
        if(value)WarmPreviews();
    }
    internal void SetIsland(Island target){
        if(island==target)return;
        var pending=queue.ToArray();var current=showing;
        queue.Clear();Dismiss();
        island=target;placement.SetIsland(target!=null);
        recentNative.Clear();nativeCards.Clear();
        if(current!=null)queue.Enqueue(current);
        foreach(var msg in pending)queue.Enqueue(msg);
        ShowNext();
    }
    void Dismiss(){
        if(visible!=null){visible.Close();return;}
        if(showing==null)return;
        showing=null;presentation++;
        if(island!=null)island.ClearNotice();
        ShowNext();
    }
    static string Client(string name){
        if(String.IsNullOrEmpty(name))return null;
        switch(name.Trim().ToLowerInvariant()){
            case "微信":case "wechat":case "weixin":return "微信";
            case "qqnt":case "腾讯qq":case "qq":return "QQ";
        }return null;
    }
    static string ProcessName(IntPtr h){
        int pid;Desktop.GetWindowThreadProcessId(h,out pid);
        if(pid<=0)return null;
        var path=WindowIdentity.Executable(IntPtr.Zero,pid);
        if(path!=null)return System.IO.Path.GetFileNameWithoutExtension(path);
        try{using(var p=Process.GetProcessById(pid))return p.ProcessName;}catch(ArgumentException){return null;}catch(InvalidOperationException){return null;}
    }
    static string Client(IntPtr h){
        return Client(ProcessName(h));
    }
    void UnreadChanged(IntPtr h){
        string app=Client(h);if(app==null)return;
        var text=new System.Text.StringBuilder(180);Desktop.GetWindowText(h,text,text.Capacity);
        var match=System.Text.RegularExpressions.Regex.Match(text.ToString(),@"(?:[（(\[]\s*(\d{1,4})\+?\s*[）)\]]|(^\d{1,4})(?=\s*条未读))");
        string value=match.Groups[1].Success?match.Groups[1].Value:match.Groups[2].Value;
        string old;unreadTitles.TryGetValue(h,out old);
        int count,previous;Int32.TryParse(old,out previous);
        if(!Int32.TryParse(value,out count)){unreadTitles.Remove(h);return;}
        unreadTitles[h]=value;
        if(count>previous)Signal(app,false);
    }
    IntPtr Shell(IntPtr h,int msg,IntPtr wp,IntPtr lp,ref bool handled){
        if(msg==shellMessage && wp.ToInt64()==0x8006){var app=Client(lp);if(app!=null)Signal(app,false);}
        return IntPtr.Zero;
    }
    readonly Dictionary<string,HashSet<string>> previews=new Dictionary<string,HashSet<string>>();
    int sessionRevision;
    bool warming;
    DateTime nextWarm;
    async void WarmPreviews(){
        if(!showDetails||warming)return;
        warming=true;
        try{
        int revision=sessionRevision;
        foreach(var app in new[]{"微信","QQ"}){
            if(disposed||locked||!Interactive()||revision!=sessionRevision)return;
            if(previews.ContainsKey(app))continue;
            try{
                var baseline=await Task.Run(()=>Snapshot(app));
                if(baseline!=null&&!disposed&&revision==sessionRevision&&!previews.ContainsKey(app))previews[app]=Keys(baseline);
            }catch(Exception){}
        }
       }finally{warming=false;}
    }
    static List<ChatActivation.Preview> Snapshot(string app){
        bool available;
        var rows=ChatActivation.Conversations(app,true,true,out available);
        return available?rows:null;
    }
    static HashSet<string> Keys(IEnumerable<ChatActivation.Preview> rows){
        return new HashSet<string>(rows.Select(m=>m.Sender+"\n"+m.Body));
    }
    async void Signal(string app,bool audio){
        if(disposed||app==null)return;
        if(!waiting.Add(app)){pendingSignal.Add(app);return;}
        int revision=sessionRevision;
        Read();await Task.Delay(620);
        var candidates=new List<ChatActivation.Preview>();
        if(showDetails&&!disposed&&!locked&&revision==sessionRevision&&Interactive()){
            try{
                var rows=await Task.Run(()=>Snapshot(app));
                if(rows!=null&&revision==sessionRevision&&!disposed&&!locked){
                    HashSet<string> before;
                    if(previews.TryGetValue(app,out before)){
                        var changes=rows.Where(m=>!before.Contains(m.Sender+"\n"+m.Body)).ToArray();
                        if(changes.Length==1)candidates.Add(changes[0]);
                        else foreach(var row in changes){
                            // More than one session can update between audio/shell events.
                            // A known sender with a changed summary can still be attributed.
                            if(before.Any(key=>key.StartsWith(row.Sender+"\n",StringComparison.Ordinal)))candidates.Add(row);
                        }
                    }
                    previews[app]=Keys(rows);
                }
            }catch(Exception){}
        }
        await Task.Delay(500);waiting.Remove(app);
        bool again=pendingSignal.Remove(app);
        if(disposed||locked||revision!=sessionRevision)return;
        if(again)Signal(app,audio);
        if(candidates.Count>0){
            foreach(var candidate in candidates)Detail(new Message{App=app,Title=candidate.Sender,Body=candidate.Body});
            return;
        }
        DateTime t;
        if((details.TryGetValue(app,out t)&&(DateTime.UtcNow-t).TotalSeconds<3)||
           (conservative.TryGetValue(app,out t)&&(DateTime.UtcNow-t).TotalSeconds<4))return;
        conservative[app]=DateTime.UtcNow;
        Enqueue(new Message{App=app,Generic=true,Title=showDetails&&audio?"应用发出了短提示音":"有新的提醒"});
    }
    static bool Matches(string[] labels,Message msg){
        return !msg.Generic&&labels.Contains(msg.Title)&&
            (String.IsNullOrEmpty(msg.Body)||labels.Contains(msg.Body)||String.Join(" ",labels).Contains(msg.Body));
    }
    bool NativeDisplayed(Message msg){
        recentNative.RemoveAll(n=>(DateTime.UtcNow-n.Time).TotalSeconds>12);
        return recentNative.Any(n=>Matches(n.Lines,msg));
    }
    void NativeShown(string[] labels,string app){
        if(labels.Length==0)return;
        recentNative.RemoveAll(n=>(DateTime.UtcNow-n.Time).TotalSeconds>12);
        recentNative.Add(new NativeText{Lines=labels,Time=DateTime.UtcNow});
        if(app!=null)details[app]=DateTime.UtcNow;
        var kept=queue.Where(m=>!Matches(labels,m)&&!(m.Generic&&app!=null&&Client(m.App)==app)).ToArray();
        queue.Clear();foreach(var m in kept)queue.Enqueue(m);
        if(showing!=null&&(Matches(labels,showing)||(showing.Generic&&app!=null&&Client(showing.App)==app)))Dismiss();
    }
    internal async void Popup(IntPtr h){
        if(disposed||locked||!Desktop.IsWindowVisible(h)||!inspecting.Add(h))return;
        try{
            string process=ProcessName(h),app=Client(process);
            bool system=NotificationPlacement.SystemHost(process),known=NotificationPlacement.Known(h,process);
            if(app=="微信"&&WeChatVisualPreview.ClientWindow(h)){
                if(showDetails&&!previews.ContainsKey(app))WarmPreviews();
                return;
            }
            bool inspectFirst=island!=null&&showDetails;
            bool moved=known&&!inspectFirst&&placement.Track(h);
            if(moved&&!showDetails)return;
            if(!known&&!system&&app==null&&(!NotificationPlacement.PopupStyle(h)||!NotificationPlacement.NearCorner(h)))return;
            await Task.Delay(130);
            if(disposed||locked||!Interactive()||!Desktop.IsWindowVisible(h)||ProcessName(h)!=process)return;
            if(known&&!moved&&!inspectFirst)moved=placement.Track(h);
            if(!known&&!NotificationPlacement.NearCorner(h)&&app==null)return;
            bool card=false;
            var labels=await Task.Run(()=>{
                var root=AutomationElement.FromHandle(h);
                var ariaRole=AutomationProperty.LookupById(30101);
                var toast=root.FindFirst(TreeScope.Subtree,new OrCondition(
                    new PropertyCondition(AutomationElement.AutomationIdProperty,"ToastView"),
                    new PropertyCondition(AutomationElement.ClassNameProperty,"ToastView"),
                    new PropertyCondition(AutomationElement.ClassNameProperty,"ToastNotification"),
                    new PropertyCondition(AutomationElement.AutomationIdProperty,"NotificationPopup"),
                    ariaRole==null?System.Windows.Automation.Condition.FalseCondition:new PropertyCondition(ariaRole,"alert")));
                card=toast!=null;
                if(!known&&!card&&app==null)return new string[0];
                if(!known&&!card&&(!NotificationPlacement.PopupStyle(h)||!NotificationPlacement.NearCorner(h)))return new string[0];
                return showDetails?Labels(toast??root):new string[0];
            });
            if(disposed||locked||!Desktop.IsWindowVisible(h)||ProcessName(h)!=process)return;
            if(!moved&&(known||card||app!=null&&labels.Length>0))moved=placement.Track(h);
            if(moved&&island!=null&&showDetails){
                IslandCard(h,process,system,labels);
                return;
            }
            if(moved){if(!showDetails)return;NativeShown(labels,app??labels.Select(Client).FirstOrDefault(n=>n!=null));return;}
            if(app!=null&&labels.Length>0)Detail(new Message{App=app,Popup=h,Title=labels[0],Body=String.Join(" ",labels.Skip(1))});
        }catch(ElementNotAvailableException){}catch(InvalidOperationException){}catch(COMException){}finally{inspecting.Remove(h);}
    }
    sealed class IslandNativeCard {
        internal IntPtr Handle;internal string[] Labels;internal DateTime Time;internal Message Item;
    }
    readonly List<IslandNativeCard> nativeCards=new List<IslandNativeCard>();
    void IslandCard(IntPtr handle,string process,bool system,string[] labels){
        nativeCards.RemoveAll(c=>(DateTime.UtcNow-c.Time).TotalSeconds>7);
        if(nativeCards.Any(c=>c.Handle==handle&&c.Labels.SequenceEqual(labels)))return;
        string app=system?(labels.Length>1?labels[0]:"Windows 通知"):Client(process)??process;
        var lines=labels.Skip(labels.Length>1&&labels[0]==app?1:0).ToArray();
        var record=system?queue.Concat(new[]{showing}).FirstOrDefault(m=>m!=null&&m.Id.HasValue&&labels.Contains(m.App)&&Matches(labels,m)):null;
        var item=record??new Message{App=app,Title=lines.FirstOrDefault()??"有新的提醒",Body=String.Join(" ",lines.Skip(1)),Generic=lines.Length==0};
        SetOrigin(item,handle,system);
        nativeCards.Add(new IslandNativeCard{Handle=handle,Labels=labels,Time=DateTime.UtcNow,Item=item});
        if(record==null)Detail(item);
    }
    static void SetOrigin(Message msg,IntPtr window,bool system){
        msg.Popup=window;msg.SystemPopup=system;
        Desktop.GetWindowThreadProcessId(window,out msg.PopupPid);
        if(!system&&msg.PopupPid>0)try{
            using(var process=Process.GetProcessById(msg.PopupPid))msg.ProcessStarted=process.StartTime.ToUniversalTime().Ticks;
        }catch(System.ComponentModel.Win32Exception){}catch(InvalidOperationException){}catch(ArgumentException){}
    }
    readonly Dictionary<string,string> lastContent=new Dictionary<string,string>();
    void Detail(Message msg){
        if(!showDetails){
            msg.Title="有新的提醒";msg.Body=null;msg.Generic=true;
        }
        if(NativeDisplayed(msg))return;
        if(island!=null&&msg.Id.HasValue&&showDetails){
            var native=nativeCards.LastOrDefault(c=>c.Item.SystemPopup&&!c.Item.Id.HasValue&&(DateTime.UtcNow-c.Time).TotalSeconds<=7&&c.Labels.Contains(msg.App)&&Matches(c.Labels,msg));
            if(native!=null){
                native.Item.Id=msg.Id;native.Item.Created=msg.Created;native.Item.AppId=msg.AppId;native.Item.Display=msg.Display;
                native.Item.App=msg.App;native.Item.Title=msg.Title;native.Item.Body=msg.Body;
                return;
            }
        }
        string app=Client(msg.App);
        if(app!=null){
            var duplicate=queue.Concat(new[]{showing}).LastOrDefault(m=>m!=null&&Client(m.App)==app&&m.Title==msg.Title&&m.Body==msg.Body);
            if(duplicate!=null&&(duplicate.Id==null||msg.Id==null||duplicate.Id==msg.Id&&duplicate.Created==msg.Created)){
                if(msg.Popup!=IntPtr.Zero)duplicate.Popup=msg.Popup;
                if(msg.Id.HasValue){duplicate.Id=msg.Id;duplicate.Created=msg.Created;duplicate.AppId=msg.AppId;duplicate.Display=msg.Display;}
                return;
            }
            var kept=queue.Where(m=>!m.Generic||Client(m.App)!=app).ToArray();
            queue.Clear();foreach(var priorMessage in kept)queue.Enqueue(priorMessage);
            if(showing!=null&&showing.Generic&&Client(showing.App)==app)Dismiss();
            string key=msg.Title+"\n"+msg.Body;DateTime when;string prior;
            if(details.TryGetValue(app,out when)&&(DateTime.UtcNow-when).TotalSeconds<2 &&
                lastContent.TryGetValue(app,out prior)&&prior==key)return;
            lastContent[app]=key;details[app]=DateTime.UtcNow;
        }
        Enqueue(msg);
    }
    void Enqueue(Message message){
        if(disposed||locked)return;
        if(queue.Count>=20)queue.Dequeue();queue.Enqueue(message);ShowNext();
    }
    internal void Enable(){if(hasListener)EnableListener();}
    async void EnableListener(){
        try{
            var listener=UserNotificationListener.Current;
            var access=listener.GetAccessStatus();
            if(access==UserNotificationListenerAccessStatus.Unspecified)access=await Desktop.Result<UserNotificationListenerAccessStatus>(listener.RequestAccessAsync(),1200);
            if(!disposed&&access==UserNotificationListenerAccessStatus.Allowed){Read();poll.Start();}
        }catch(Exception){}
    }
    void Read(){if(hasListener)ReadNotifications();}
    async void ReadNotifications(){
        if(reading||disposed)return;reading=true;
        try{
            var listener=UserNotificationListener.Current;
            if(listener.GetAccessStatus()!=UserNotificationListenerAccessStatus.Allowed)return;
            var records=await Desktop.Result<IReadOnlyList<UserNotification>>(listener.GetNotificationsAsync(NotificationKinds.Toast));
            if(disposed)return;
            if(records.Any(n=>n.CreationTime>=started&&!seen.ContainsKey(n.Id)))await Task.Delay(380);
            if(disposed)return;
            foreach(var n in records.Where(n=>!locked&&n.CreationTime>=started&&(!seen.ContainsKey(n.Id)||seen[n.Id]!=n.CreationTime)).OrderBy(n=>n.CreationTime)){
                if(!showDetails){
                    var appInfo=n.AppInfo;
                    lastSystemRecord=DateTime.UtcNow;
                    Detail(new Message{App=appInfo.DisplayInfo.DisplayName,Display=appInfo.DisplayInfo,AppId=appInfo.AppUserModelId,Id=n.Id,Created=n.CreationTime,Generic=true,Title="有新的提醒"});
                    continue;
                }
                var binding=n.Notification.Visual.GetBinding(KnownNotificationBindings.ToastGeneric);
                if(binding==null)continue;
                var lines=binding.GetTextElements().Select(t=>t.Text).Where(t=>!String.IsNullOrWhiteSpace(t)).ToArray();
                if(lines.Length==0)continue;
                var info=n.AppInfo.DisplayInfo;
                Detail(new Message{App=info.DisplayName,Display=info,AppId=n.AppInfo.AppUserModelId,Id=n.Id,Created=n.CreationTime,Title=lines[0],Body=String.Join(" ",lines.Skip(1))});
            }
            seen=records.ToDictionary(n=>n.Id,n=>n.CreationTime);ShowNext();
        }catch(Exception){}finally{reading=false;}
    }
    async void ShowNext(){
        if(disposed||locked||showing!=null||queue.Count==0||!Interactive())return;
        var msg=queue.Dequeue();
        showing=msg;
        if(island!=null){
            int ticket=++presentation;
            island.ShowNotice(String.IsNullOrEmpty(msg.Body)?msg.App:msg.App+"  ·  "+msg.Title,
                String.IsNullOrEmpty(msg.Body)?msg.Title:msg.Body,()=>{
                if(ticket!=presentation||locked||!Interactive())return;
                Dismiss();Activate(msg);
            });
            await Task.Delay(3500);
            if(ticket==presentation&&!disposed)Dismiss();
            return;
        }
        var w=new Window{Title="Chino Docker design 消息通知",Width=358,Height=92,WindowStyle=WindowStyle.None,AllowsTransparency=true,Background=null,ShowActivated=false,Topmost=true,ShowInTaskbar=false,ResizeMode=ResizeMode.NoResize,WindowStartupLocation=WindowStartupLocation.Manual};
        w.SourceInitialized+=(s,e)=>{
            var handle=new WindowInteropHelper(w).Handle;
            SetWindowLong(handle,-20,Desktop.GetWindowLong(handle,-20)|0x08000080);
        };
        visible=w;w.Left=anchor.Left+anchor.Width-w.Width-12;w.Top=Math.Max(0,anchor.Top+anchor.Height)+8;
        var shell=Frost.Frame(w,anchor,PanelGlass.DockTint,new Thickness(14),true,18);
        var row=new DockPanel();shell.Child=row;
        var icon=new Border{Width=44,Height=44,CornerRadius=new CornerRadius(11),Margin=new Thickness(0,0,11,0),VerticalAlignment=VerticalAlignment.Center,Background=new SolidColorBrush(Color.FromRgb(70,85,115))};
        icon.Child=new TextBlock{Text=String.IsNullOrEmpty(msg.App)?"♪":msg.App.Substring(0,1),FontSize=18,Foreground=Brushes.White,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
        row.Children.Add(icon);
        var text=new StackPanel{VerticalAlignment=VerticalAlignment.Center};row.Children.Add(text);
        var head=new DockPanel();text.Children.Add(head);
        var time=new TextBlock{Text="刚刚",FontSize=11,Opacity=.82,Margin=new Thickness(6,0,0,0)};DockPanel.SetDock(time,System.Windows.Controls.Dock.Right);head.Children.Add(time);
        head.Children.Add(new TextBlock{Text=String.IsNullOrEmpty(msg.Body)?msg.App:msg.App+"  ·  "+msg.Title,FontSize=14,FontWeight=FontWeights.SemiBold,TextTrimming=TextTrimming.CharacterEllipsis});
        text.Children.Add(new TextBlock{Text=String.IsNullOrEmpty(msg.Body)?msg.Title:msg.Body,Margin=new Thickness(0,5,0,0),FontSize=13,TextTrimming=TextTrimming.CharacterEllipsis,TextWrapping=TextWrapping.Wrap,MaxHeight=36});
        var slide=new TranslateTransform(w.Width,0);shell.RenderTransform=slide;
        w.Content=new Grid{ClipToBounds=true,Children={shell}};
        int ms=DockSettings.AnimationsEnabled?260:0;
        var enter=new DoubleAnimation(w.Width,0,TimeSpan.FromMilliseconds(ms)){EasingFunction=new CubicEase{EasingMode=EasingMode.EaseOut}};
        shell.Cursor=System.Windows.Input.Cursors.Hand;
        shell.MouseLeftButtonUp+=(s,e)=>{e.Handled=true;if(visible!=w||locked||!Interactive())return;w.Close();Activate(msg);};
        w.Closed+=(s,e)=>{visible=null;showing=null;ShowNext();};
        w.Loaded+=(s,e)=>slide.BeginAnimation(TranslateTransform.XProperty,enter);w.Show();
        DismissAfter(w,slide,ms);
        try{ImageSource logo;
            if(msg.Display!=null)logo=await Island.Cover(msg.Display.GetLogo(new Windows.Foundation.Size(64,64)));
            else logo=await Task.Run(()=>ClientIcon(msg.App));if(logo!=null&&w.IsVisible){icon.Background=new ImageBrush(logo){Stretch=Stretch.Uniform};icon.Child=null;}}catch(Exception){}
    }
    static bool ShellHost(string process){return String.Equals(process,"ShellExperienceHost",StringComparison.OrdinalIgnoreCase)||
        String.Equals(process,"ShellHost",StringComparison.OrdinalIgnoreCase)||String.Equals(process,"StartMenuExperienceHost",StringComparison.OrdinalIgnoreCase);}
    static string[] Labels(AutomationElement element){
        return element.FindAll(TreeScope.Descendants,new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Text))
            .Cast<AutomationElement>().Select(x=>x.Current.Name).Where(n=>!String.IsNullOrWhiteSpace(n)).Distinct().ToArray();
    }
    static bool OriginalAction(Message msg,IntPtr handle){
        if(handle==IntPtr.Zero||!Desktop.IsWindowVisible(handle))return false;
        var process=ProcessName(handle);bool system=ShellHost(process);
        if(!system&&(Client(process)==null||Client(process)!=Client(msg.App)))return false;
        var root=AutomationElement.FromHandle(handle);
        // Match title and body in the same notification. Only invoke its primary
        // surface, never an arbitrary child action (reply, delete, dismiss, ...).
        var candidates=system?root.FindAll(TreeScope.Subtree,new OrCondition(
            new PropertyCondition(AutomationElement.AutomationIdProperty,"ToastView"),
            new PropertyCondition(AutomationElement.ClassNameProperty,"ToastView"),
            new PropertyCondition(AutomationElement.ClassNameProperty,"NotificationCenterItem"),
            new PropertyCondition(AutomationElement.AutomationIdProperty,"NotificationCenterItem"))).Cast<AutomationElement>().ToArray():new[]{root};
        if(system&&candidates.Length==0){
            // Windows builds use different template names in Notification Center.
            // Walk from the exact title to its invokable notification card.
            var titles=root.FindAll(TreeScope.Descendants,new PropertyCondition(AutomationElement.NameProperty,msg.Title));
            var cards=new List<AutomationElement>();
            foreach(AutomationElement title in titles){
                var parent=TreeWalker.ControlViewWalker.GetParent(title);
                for(int depth=0;parent!=null&&depth<7;depth++,parent=TreeWalker.ControlViewWalker.GetParent(parent)){
                    object action;var rect=parent.Current.BoundingRectangle;
                    if(rect.IsEmpty||rect.Height>520||!parent.TryGetCurrentPattern(InvokePattern.Pattern,out action))continue;
                    if(!cards.Any(card=>Automation.Compare(card,parent)))cards.Add(parent);
                    break;
                }
            }
            candidates=cards.ToArray();
        }
        var matching=new List<AutomationElement>();
        foreach(var item in candidates){
            var lines=Labels(item);
            if(!lines.Contains(msg.Title)||(!String.IsNullOrEmpty(msg.Body)&&String.Join(" ",lines).IndexOf(msg.Body,StringComparison.Ordinal)<0))continue;
            if(system&&!lines.Any(x=>String.Equals(x,msg.App,StringComparison.OrdinalIgnoreCase)||Client(msg.App)!=null&&Client(x)==Client(msg.App)))continue;
            matching.Add(item);
        }
        if(matching.Count!=1)return false;
        var primary=matching[0];
        if(ChatActivation.Invoke(primary))return true;
            // Native popup can expose the whole clickable card as a single button.
            if(!system){
                var buttons=primary.FindAll(TreeScope.Descendants,new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Button));
                var actions=buttons.Cast<AutomationElement>().Where(button=>Labels(button).Contains(msg.Title)||
                    new[]{"打开","查看","打开对话","查看消息","Open","View"}.Contains(button.Current.Name,StringComparer.OrdinalIgnoreCase)).ToArray();
                if(actions.Length==1)return ChatActivation.Invoke(actions[0]);
            }
        return false;
    }
    static bool FindOriginal(Message msg){
        bool opened=false;
        Desktop.EnumWindows((h,p)=>{
            if(!Desktop.IsWindowVisible(h)||!ShellHost(ProcessName(h)))return true;
            try{opened=OriginalAction(msg,h);}catch(ElementNotAvailableException){}catch(COMException){}
            return !opened;
        },IntPtr.Zero);return opened;
    }
    [DllImport("user32.dll")]static extern void keybd_event(byte key,byte scan,uint flags,UIntPtr extra);
    static void NotificationCenter(){
        keybd_event(0x5b,0,0,UIntPtr.Zero);keybd_event(0x4e,0,0,UIntPtr.Zero);
        keybd_event(0x4e,0,2,UIntPtr.Zero);keybd_event(0x5b,0,2,UIntPtr.Zero);
    }
    async void Activate(Message msg){
        try{
            if(msg.PopupPid!=0){
                int pid;Desktop.GetWindowThreadProcessId(msg.Popup,out pid);
                if(pid!=msg.PopupPid)msg.Popup=IntPtr.Zero;
                if(!msg.Id.HasValue&&Client(msg.App)==null&&!msg.SystemPopup&&msg.ProcessStarted!=0){
                    using(var process=Process.GetProcessById(msg.PopupPid)){
                        if(process.StartTime.ToUniversalTime().Ticks!=msg.ProcessStarted)return;
                        var main=process.MainWindowHandle;
                        if(main!=IntPtr.Zero&&main!=msg.Popup){
                            if(Desktop.IsIconic(main))Desktop.ShowWindowAsync(main,9);
                            if(Desktop.SetForegroundWindow(main))return;
                        }
                    }
                    if(placement.Reveal(msg.Popup))return;
                }
            }
            if(msg.Generic&&msg.Popup!=IntPtr.Zero&&!msg.Id.HasValue){
                if(NotificationPlacement.SystemHost(ProcessName(msg.Popup))){NotificationCenter();return;}
                if(Client(msg.App)==null&&placement.Reveal(msg.Popup))return;
            }
            if(!msg.Generic&&await Task.Run(()=>OriginalAction(msg,msg.Popup)||FindOriginal(msg)))return;
            string chat=Client(msg.App);
            if(chat!=null&&!msg.Generic&&!String.IsNullOrWhiteSpace(msg.Body)){
                var state=await ChatActivation.Reopen(chat);
                if(disposed||locked||!Interactive())return;
                if(state==ChatActivation.Result.Opened&&await ChatActivation.OpenConversation(chat,msg.Title))return;
                if(!msg.Id.HasValue&&state==ChatActivation.Result.Opened)return;
            }
            if(msg.Id.HasValue&&!msg.Generic){
                var current=UserNotificationListener.Current.GetNotification(msg.Id.Value);
                if(current!=null&&current.CreationTime==msg.Created&&current.AppInfo.AppUserModelId==msg.AppId){
                    if(locked||!Interactive())return;
                    NotificationCenter();
                    for(int i=0;i<6;i++){
                        await Task.Delay(130);if(disposed||locked||!Interactive())return;
                        if(await Task.Run(()=>FindOriginal(msg)))return;
                    }
                    // If Windows did not expose an invokable card, open the registered app below.
                }
            }
            if(!msg.Id.HasValue&&msg.SystemPopup){NotificationCenter();return;}
        }catch(Exception){}
        if(disposed||locked||!Interactive())return;
        var client=Client(msg.App);
        if(client!=null){
            try{if(await ChatActivation.Reopen(client)==ChatActivation.Result.Opened&&!msg.Generic&&!String.IsNullOrWhiteSpace(msg.Body))
                await ChatActivation.OpenConversation(client,msg.Title);}catch(Exception){}
            return;
        }
        if(!String.IsNullOrWhiteSpace(msg.AppId)&&msg.AppId.IndexOf('"')<0)
            try{Process.Start("explorer.exe","\"shell:AppsFolder\\"+msg.AppId+"\"");}catch(System.ComponentModel.Win32Exception){}
    }
    async void DismissAfter(Window window,TranslateTransform slide,int animationMs){
        // A covered WPF surface can stop receiving rendering callbacks. Its queue
        // still needs to advance when the banner's display time expires.
        await Task.Delay(3000+animationMs);
        if(disposed||visible!=window)return;
        if(animationMs>0){
            var exit=new DoubleAnimation(slide.X,window.Width,TimeSpan.FromMilliseconds(animationMs)){EasingFunction=new CubicEase{EasingMode=EasingMode.EaseIn}};
            slide.BeginAnimation(TranslateTransform.XProperty,exit);
            await Task.Delay(animationMs);
        }
        if(!disposed&&visible==window)window.Close();
    }
    static ImageSource ClientIcon(string app){
        if(Client(app)==null)return null;
        foreach(var name in app=="微信"?new[]{"Weixin","WeChat"}:new[]{"QQ","QQNT"}){
            var instances=Process.GetProcessesByName(name);
            try{foreach(var p in instances){
                try{var icon=CatalogApp.Icon(p.MainModule.FileName);if(icon!=null)return icon;}catch(System.ComponentModel.Win32Exception){}catch(InvalidOperationException){}
            }}finally{foreach(var p in instances)p.Dispose();}
        }
        return null;
    }
    public void Dispose(){disposed=true;placement.Dispose();Microsoft.Win32.SystemEvents.SessionSwitch-=SessionChanged;if(showHook!=IntPtr.Zero)UnhookWinEvent(showHook);if(nameHook!=IntPtr.Zero)UnhookWinEvent(nameHook);if(locationHook!=IntPtr.Zero)UnhookWinEvent(locationHook);System.Threading.Interlocked.Exchange(ref stop[0],1);DeregisterShellHookWindow(host.Handle);host.RemoveHook(Shell);poll.Stop();queue.Clear();Dismiss();}
}
