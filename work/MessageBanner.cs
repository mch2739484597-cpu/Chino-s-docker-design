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
    [Flags]enum Source{None=0,Popup=1,Windows=2,Tone=4,SystemCard=8,Snapshot=16}
    sealed class Message {internal Task<ImageSource> Icon;internal ChatActivation.Preview Visual;internal Message MergedInto;internal string App,Title,Body;internal Windows.ApplicationModel.AppDisplayInfo Display;internal string AppId;internal IntPtr Popup;internal int PopupPid;internal long ProcessStarted;internal bool SystemPopup;internal Source Arrivals;internal uint? Id;internal DateTimeOffset Created;internal bool Generic;internal Source Sources;internal DateTime Observed;}
    readonly List<Message> recentChats=new List<Message>();
    internal sealed class Notice {
        internal string App,Title,Body;
        internal DateTime Time;
        internal ChatActivation.Preview Visual;
        internal Action Open;
        internal Func<Task<ImageSource>> Icon;
    }
    readonly List<Message> history=new List<Message>();
    internal int HistoryVersion {get;private set;}
    internal void ClearHistory(){history.Clear();HistoryVersion++;}
    internal IEnumerable<Notice> Notices(){
        if(disposed||locked||!Interactive())yield break;
        foreach(var item in history){
            var msg=item;
            yield return new Notice{App=msg.App,Title=showDetails?msg.Title:"有新的提醒",Body=showDetails?msg.Body:null,
                Icon=()=>Logo(msg),Visual=showDetails?msg.Visual:null,Time=msg.Created.LocalDateTime,Open=()=>{if(!disposed&&!locked&&Interactive())Activate(msg);}};
        }
    }
    void Remember(Message msg){
        if(disposed||locked)return;
        if(msg.Created==default(DateTimeOffset))msg.Created=DateTimeOffset.Now;
        if(msg.Id.HasValue)history.RemoveAll(m=>m.Id==msg.Id&&m.Created==msg.Created);
        history.Insert(0,msg);if(history.Count>40)history.RemoveAt(40);HistoryVersion++;
    }
    Action refreshShowing;
    DateTime readableUntil;
    readonly DispatcherTimer poll=new DispatcherTimer{Interval=TimeSpan.FromSeconds(2)};
    readonly Queue<Message> queue=new Queue<Message>();
    static readonly bool hasListener=Windows.Foundation.Metadata.ApiInformation.IsTypePresent("Windows.UI.Notifications.Management.UserNotificationListener");
    readonly Window anchor;
    readonly ShellBars status;
    bool TabletBanner {get{return status!=null&&status.TabletActive;}}
    void PositionBanner(){
        if(visible==null)return;
        bool bottom=status!=null&&status.AtBottom;
        double width=status!=null?SystemParameters.PrimaryScreenWidth:anchor.Width;
        visible.Width=Math.Min(TabletBanner?426:358,Math.Max(1,width-24));
        visible.Left=(status!=null?0:anchor.Left)+(TabletBanner?(width-visible.Width)/2:width-visible.Width-12);
        visible.Top=(bottom?0:Math.Min(anchor.Height,Math.Max(0,anchor.Top+anchor.Height)))+8;
    }
    void ModeChanged(){
        placement.SetTablet(TabletBanner);PositionBanner();
    }
    readonly NotificationPlacement placement;
    readonly Dictionary<IntPtr,object> inspecting=new Dictionary<IntPtr,object>();
    sealed class NativeText { internal string[] Lines; internal DateTime Time;internal IntPtr Handle; }
    readonly List<NativeText> recentNative=new List<NativeText>();
    Dictionary<uint,DateTimeOffset> seen=new Dictionary<uint,DateTimeOffset>();
    readonly Dictionary<uint,DateTime> awaitingBodies=new Dictionary<uint,DateTime>();
    readonly DateTimeOffset started=DateTimeOffset.Now;
    bool disposed,reading;
    bool listenerSubscribed,notificationPending;
    Window visible;
    Island island;
    internal Island ActivityTarget;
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
            sessionRevision++;toneBaseline=null;observedRows.Clear();rowOrder.Clear();previousPollKeys=null;locked=e.Reason==Microsoft.Win32.SessionSwitchReason.SessionLock;
            if(locked){if(ActivityTarget!=null)ActivityTarget.ForgetLive();ClearHistory();queue.Clear();nativeCards.Clear();recentNative.Clear();recentChats.Clear();pendingRecords.Clear();Dismiss();}
            else{if(showDetails)PrimeWeChat();Read();ShowNext();}
        }));
    }
    [DllImport("user32.dll",EntryPoint="SetWindowLongW")]static extern int SetWindowLong(IntPtr h,int index,int value);
    delegate void Shown(IntPtr hook,uint evt,IntPtr hwnd,int obj,int child,uint thread,uint time);
    [DllImport("user32.dll")]static extern IntPtr SetWinEventHook(uint first,uint last,IntPtr module,Shown callback,uint pid,uint thread,uint flags);
    readonly Shown onShow;
    readonly IntPtr showHook,nameHook,locationHook,destroyHook;
    readonly Dictionary<IntPtr,uint> shellChecks=new Dictionary<IntPtr,uint>();
    int sessionRevision;
    readonly HwndSource host;
    bool showDetails;
    internal MessageBanners(Window anchor,bool showDetails=true,Island island=null){
        this.showDetails=showDetails;
        this.anchor=anchor;host=HwndSource.FromHwnd(new WindowInteropHelper(anchor).Handle);
        placement=new NotificationPlacement(host.Handle);
        status=anchor as ShellBars;
        if(status!=null){status.TabletModeChanged+=ModeChanged;status.BarEdgeChanged+=PositionBanner;ModeChanged();}
        this.island=island;placement.SetIsland(island!=null);
        placement.OnPrivateCard=PrivateCard;placement.SetPrivate(!showDetails);
        Microsoft.Win32.SystemEvents.SessionSwitch+=SessionChanged;

        onShow=(hook,evt,h,obj,child,thread,time)=>{
            if(obj==0&&child==0&&(evt==0x8001||evt==0x8003)){
                inspecting.Remove(h);nativeCards.RemoveAll(c=>c.Handle==h);
                placement.Forget(h,evt==0x8003);recentNative.RemoveAll(n=>n.Handle==h);shellChecks.Remove(h);return;
            }
            if(evt==0x800C&&(child!=0||(Desktop.GetWindowLong(h,-16)&0x40000000)!=0)){
                var root=Desktop.GetAncestor(h,2);
                if(placement.Tracks(root))Popup(root);
                return;
            }
            if(disposed||evt==0x8001||evt==0x8003||(obj!=0&&!(evt==0x800C&&obj==-4))||child!=0||(Desktop.GetWindowLong(h,-16)&0x40000000)!=0)return;
            if(evt==0x800B){
                if(placement.CorrectPosition(h))return;
                uint last;
                if(shellChecks.TryGetValue(h,out last)&&unchecked(time-last)<450)return;
                var cls=new System.Text.StringBuilder(80);Desktop.GetClassName(h,cls,cls.Capacity);
                if(placement.Tracks(h)||!NotificationPlacement.NearCorner(h))return;
                bool shell=cls.ToString()=="Windows.UI.Core.CoreWindow";
                if(!shell&&!NotificationPlacement.PopupStyle(h))return;
                if(shellChecks.Count>=32)shellChecks.Clear();
                shellChecks[h]=time;
                string proc=WindowIdentity.ProcessName(h);
                if(shell&&NotificationPlacement.SystemHost(proc)||Client(proc)!=null)Popup(h);
            }else if(evt==0x800C){

                if(placement.Tracks(h)||placement.ChatCardBounds(h))Popup(h);
            }else Popup(h);
        };
        destroyHook=SetWinEventHook(0x8001,0x8001,IntPtr.Zero,onShow,0,0,2);
        showHook=SetWinEventHook(0x8002,0x8003,IntPtr.Zero,onShow,0,0,2);
        nameHook=SetWinEventHook(0x800C,0x800C,IntPtr.Zero,onShow,0,0,2);
        locationHook=SetWinEventHook(0x800B,0x800B,IntPtr.Zero,onShow,0,0,2);
        poll.Tick+=(s,e)=>{
            Read();
            if(showDetails&&!locked&&!disposed&&DateTime.UtcNow>=nextPrime&&
                (weChatScan==null||weChatScan.IsCompleted))PrimeWeChat();
        };
        poll.Start();if(hasListener)Enable();
        Task.Factory.StartNew(()=>{try{
            WatchWeChatTone(stopTone,app=>{
                if(!anchor.Dispatcher.HasShutdownStarted){
                    var heard=DateTime.UtcNow;
                    anchor.Dispatcher.BeginInvoke(new Action(()=>WeChatTone(heard)));
                }
            });
        }catch(DllNotFoundException){}catch(EntryPointNotFoundException){}},TaskCreationOptions.LongRunning);
        if(showDetails)PrimeWeChat();
    }
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]delegate void ToneCallback(int app);
    [DllImport("LumaGenie.dll",CallingConvention=CallingConvention.Cdecl,ExactSpelling=true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory|DllImportSearchPath.System32)]
    static extern void WatchWeChatTone([In,Out]int[] stop,ToneCallback callback);
    readonly int[] stopTone=new int[1];
    HashSet<string> toneBaseline;
    int toneGeneration;
    Task<List<ChatActivation.Preview>> weChatScan;
    Task<List<ChatActivation.Preview>> ScanWeChat(){
        if(weChatScan==null||weChatScan.IsCompleted)weChatScan=Task.Run(()=>{
            bool readable=false;
            var rows=new List<ChatActivation.Preview>();
            try{
                var summaries=new Dictionary<string,ChatActivation.Preview>();
                var icons=ChatUnread.Tray(true,summaries);
                ChatActivation.Preview summary;
                if(summaries.TryGetValue("微信",out summary)&&!Placeholder(summary.Body)){
                    summary.FromTray=true;rows.Add(summary);
                }
                readable|=icons.ContainsKey("微信");
            }catch(Exception){}
            try{
                bool list;
                rows.AddRange(ChatActivation.Conversations("微信",true,true,out list));
                readable|=list;
            }catch(Exception){}
            return readable?rows:null;
        });
        return weChatScan;
    }
    DateTime nextPrime;
    readonly HashSet<string> observedRows=new HashSet<string>();
    readonly Queue<string> rowOrder=new Queue<string>();
    bool pollingWeChat;
    HashSet<string> previousPollKeys;
    DateTime pollChangedAt;
    async void PrimeWeChat(){
        if(pollingWeChat||!Interactive())return;
        pollingWeChat=true;
        nextPrime=DateTime.UtcNow.AddSeconds(3);
        int revision=sessionRevision,generation=toneGeneration;
        try{
            var rows=await ScanWeChat();
            if(disposed||locked||!showDetails||revision!=sessionRevision||rows==null||!Interactive())return;
            var prior=toneBaseline;
            var selected=prior==null?null:TonePreview(rows,prior);
            bool unseen=selected!=null&&!observedRows.Contains(selected.Key);
            foreach(var row in rows)if(observedRows.Add(row.Key))rowOrder.Enqueue(row.Key);
            while(rowOrder.Count>256)observedRows.Remove(rowOrder.Dequeue());
            if(generation!=toneGeneration)return;
            toneBaseline=new HashSet<string>(rows.Select(r=>r.Key));
            if(prior!=null&&!prior.SetEquals(toneBaseline)){
                previousPollKeys=prior;
                pollChangedAt=DateTime.UtcNow;
            }
            if(unseen){
                var message=FromPreview(selected);
                message.App="微信";message.Sources=Source.Snapshot;
                Detail(message);
            }
        }finally{pollingWeChat=false;}
    }
    static Message FromPreview(ChatActivation.Preview row){
        return new Message{Title=row.Sender,Body=row.Body,Visual=row.BodyGlyphs!=null?row:null};
    }
    static ChatActivation.Preview TonePreview(List<ChatActivation.Preview> rows,HashSet<string> before){
        if(before==null)return null;
        var fresh=rows.Where(r=>!before.Contains(r.Key)&&!r.Muted&&
            !String.IsNullOrWhiteSpace(r.Sender)&&!String.IsNullOrWhiteSpace(r.Body)).ToList();
        var tray=fresh.FirstOrDefault(r=>r.FromTray);
        if(tray!=null&&!rows.Any(r=>r.Muted&&r.Sender==tray.Sender))return tray;
        var candidates=fresh.Where(r=>r.NumberedBadge&&(r.ThisMinute||r.BodyGlyphs!=null)).Take(2).ToArray();
        return candidates.Length==1?candidates[0]:null;
    }
    // A confirmed arrival can disambiguate a single changed visual row even
    // when the client's badge has no accessible digits. Never poll on this rule.
    static ChatActivation.Preview ArrivalPreview(List<ChatActivation.Preview> rows,HashSet<string> before){
        var known=TonePreview(rows,before);
        if(known!=null||before==null)return known;
        var changed=rows.Where(r=>!before.Contains(r.Key)).Take(2).ToArray();
        if(changed.Length!=1)return null;
        var row=changed[0];
        return !row.Muted&&row.SenderGlyphs!=null&&row.BodyGlyphs!=null?row:null;
    }
    async void WeChatTone(DateTime heard){
        if(disposed||locked||!Interactive()||(DateTime.UtcNow-heard).TotalSeconds>4)return;
        var msg=new Message{App="微信",Title="有新的提醒",Generic=true,Sources=Source.Tone,Observed=heard};
        await ReadWeChatPreview(msg,true);
    }
    async Task ReadWeChatPreview(Message msg,bool announce){
        int revision=sessionRevision,generation=++toneGeneration;
        var before=toneBaseline;
        if(previousPollKeys!=null&&DateTime.UtcNow-pollChangedAt<TimeSpan.FromSeconds(1.8))
            before=previousPollKeys;
        for(int attempt=0;attempt<3;attempt++){
            if(attempt>0)await Task.Delay(350*attempt);
            if(disposed||locked||revision!=sessionRevision||!Interactive())return;
            if(generation!=toneGeneration){if(announce)Detail(msg);return;}
            if(!showDetails){if(announce)Detail(msg);return;}
            var scan=ScanWeChat();
            if(announce&&await Task.WhenAny(scan,Task.Delay(600))!=scan){
                if(disposed||locked||revision!=sessionRevision||!Interactive())return;
                Detail(msg);announce=false;
            }
            var rows=await scan;
            if(disposed||locked||revision!=sessionRevision||!Interactive())return;
            if(generation!=toneGeneration){if(announce)Detail(msg);return;}
            var target=msg.MergedInto??msg;
            if(!announce&&(!target.Generic||!(target==showing||queue.Contains(target))))return;
            if(rows!=null){
                var selected=ArrivalPreview(rows,before);
                if(before!=null){
                    var changed=rows.Where(r=>!before.Contains(r.Key)).ToList();
                    if(changed.Count>0&&changed.All(r=>r.Muted))return;
                }
                toneBaseline=new HashSet<string>(rows.Select(r=>r.Key));
                if(before==null)before=toneBaseline;
                if(selected!=null){
                    var preview=FromPreview(selected);
                    UpdatePreview(target,preview);
                    if(announce)Detail(msg);
                    return;
                }
            }
            if(announce){Detail(msg);announce=false;}
        }
    }

    void PrivateCard(IntPtr h){
        string process=WindowIdentity.ProcessName(h);
        if(process==null)return;
        if(NotificationPlacement.SystemHost(process)){PrivateSystemCard(h);return;}
        var app=Client(process)??process;
        var message=new Message{App=app,Generic=true,Popup=h,Title="有新的提醒",Sources=Source.Popup};
        if(island!=null)SetOrigin(message,h,false);
        Detail(message);
    }
    async void PrivateSystemCard(IntPtr h){
        var when=DateTime.UtcNow;
        int revision=sessionRevision;
        string client=null;
        try{
            client=await Task.Run(()=>{
                var root=AutomationElement.FromHandle(h);
                foreach(string name in new[]{"QQ","微信","WeChat","Weixin","腾讯QQ"}){
                    if(root.FindFirst(TreeScope.Descendants,new PropertyCondition(AutomationElement.NameProperty,name))!=null)return Client(name);
                }
                return null;
            });
        }catch(ElementNotAvailableException){}catch(InvalidOperationException){}catch(COMException){}
        if(disposed||locked||revision!=sessionRevision||!placement.Tracks(h)||!Desktop.IsWindowVisible(h))return;
        if(client!=null){
            var item=new Message{App=client,Generic=true,Title="有新的提醒",Sources=Source.Popup};
            SetOrigin(item,h,true);Detail(item);return;
        }
        Read();
        await Task.Delay(780);
        if(disposed||locked||revision!=sessionRevision||showDetails||!Desktop.IsWindowVisible(h)||lastSystemRecord>=when.AddMilliseconds(-850))return;
        Detail(new Message{App="Windows 通知",Generic=true,Popup=h,Title="有新的提醒"});
    }
    DateTime lastSystemRecord;
    internal void SetDetails(bool value){
        if(showDetails==value)return;
        if(!value&&ActivityTarget!=null)ActivityTarget.ForgetLive();
        ClearHistory();showDetails=value;sessionRevision++;toneBaseline=null;observedRows.Clear();rowOrder.Clear();previousPollKeys=null;recentChats.Clear();recentNative.Clear();nativeCards.Clear();pendingRecords.Clear();
        queue.Clear();Dismiss();
        placement.SetPrivate(!value);if(value)PrimeWeChat();

    }
    internal void SetIsland(Island target){
        if(island==target)return;
        var pending=queue.ToArray();var current=showing;
        queue.Clear();Dismiss();
        island=target;placement.SetIsland(target!=null);
        recentNative.Clear();
        if(current!=null)queue.Enqueue(current);
        foreach(var msg in pending)queue.Enqueue(msg);
        ShowNext();
    }
    void Dismiss(){
        if(visible!=null){visible.Close();return;}
        if(showing==null)return;
        showing=null;refreshShowing=null;presentation++;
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
    static bool Matches(string[] labels,Message msg){
        return !msg.Generic&&labels.Contains(msg.Title)&&
            (String.IsNullOrEmpty(msg.Body)||labels.Contains(msg.Body)||String.Join(" ",labels).Contains(msg.Body));
    }
    bool NativeDisplayed(Message msg){
        if(Client(msg.App)!=null)return false;
        recentNative.RemoveAll(n=>(DateTime.UtcNow-n.Time).TotalSeconds>12);
        return recentNative.Any(n=>Matches(n.Lines,msg));
    }
    void NativeShown(IntPtr handle,string[] labels,string app){
        if(labels.Length==0)return;
        recentNative.RemoveAll(n=>(DateTime.UtcNow-n.Time).TotalSeconds>12);
        recentNative.Add(new NativeText{Handle=handle,Lines=labels,Time=DateTime.UtcNow});

        var kept=queue.Where(m=>Client(m.App)!=null||!Matches(labels,m)).ToArray();
        queue.Clear();foreach(var m in kept)queue.Enqueue(m);
        if(showing!=null&&Client(showing.App)==null&&Matches(labels,showing))Dismiss();
    }
    internal async void Popup(IntPtr h){
        if(disposed||locked||!Desktop.IsWindowVisible(h)||inspecting.ContainsKey(h))return;
        var token=new object();inspecting[h]=token;
        Func<bool> current=()=>{object value;return inspecting.TryGetValue(h,out value)&&value==token;};
        try{
            string process=WindowIdentity.ProcessName(h),app=Client(process);
            if(PointerOverlayRefresh.Overlay(h,process))return;
            if(app!=null&&ChatActivation.CallSurface(h))return;
            bool system=NotificationPlacement.SystemHost(process),known=NotificationPlacement.Known(h,process);
            if(app=="微信"&&WeChatVisualPreview.TraySurface(h)){
                if(showDetails&&!pollingWeChat)PrimeWeChat();
                return;
            }
            if(app=="微信"&&WeChatVisualPreview.ClientWindow(h))return;
            int revision=sessionRevision;
            bool inspectFirst=showDetails&&app==null&&(island!=null||system);
            bool moved=known&&!inspectFirst&&placement.Track(h,app!=null);
            // Inspect a system toast before moving it. G HUB may use this
            // surface for pointer DPI and keyboard state announcements.
            if(moved&&!showDetails)return;
            if(!known&&!system&&app==null&&(!NotificationPlacement.PopupStyle(h)||!NotificationPlacement.NearCorner(h)))return;
            if(!known&&!system&&app==null)await Task.Delay(130);
            if(!current()||disposed||locked||!Interactive()||!Desktop.IsWindowVisible(h)||WindowIdentity.ProcessName(h)!=process)return;
            if(known&&!moved&&!inspectFirst)moved=placement.Track(h,app!=null);
            if(!known&&!placement.Tracks(h)&&!NotificationPlacement.NearCorner(h)&&app==null)return;
            bool chatCard=app!=null&&placement.ChatCardBounds(h);
            if(app!=null&&!known&&!chatCard)return;
            bool card=false;
            Func<string[]> inspect=()=>{
                string[] native;
                if(chatCard&&ChatUnread.NativeCard(h,showDetails,out native)){card=true;return native;}
                var root=AutomationElement.FromHandle(h);
                var ariaRole=AutomationProperty.LookupById(30101);
                var toast=root.FindFirst(TreeScope.Subtree,new OrCondition(
                    new PropertyCondition(AutomationElement.AutomationIdProperty,"ToastView"),
                    new PropertyCondition(AutomationElement.ClassNameProperty,"ToastView"),
                    new PropertyCondition(AutomationElement.ClassNameProperty,"ToastNotification"),
                    new PropertyCondition(AutomationElement.AutomationIdProperty,"NotificationPopup"),
                    ariaRole==null||app!=null&&!chatCard?System.Windows.Automation.Condition.FalseCondition:new PropertyCondition(ariaRole,"alert")));
                card=toast!=null;
                if(chatCard&&!known&&!card){
                    // Qt/Electron popups can expose just the sender and preview as text.
                    // Call controls can also float at a screen edge and must stay interactive.
                    var controls=root.FindAll(TreeScope.Descendants,new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Button));
                    if(controls.Cast<AutomationElement>().Any(b=>System.Text.RegularExpressions.Regex.IsMatch(b.Current.Name??"",
                        @"挂断|挂斷|接听|接聽|静音|麦克风|摄像头|扬声器|hang up|end call|microphone|camera|mute",System.Text.RegularExpressions.RegexOptions.IgnoreCase)))return new string[0];
                    var leaves=root.FindAll(TreeScope.Descendants,new OrCondition(
                        new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Text),
                        new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Pane),
                        new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Custom)))
                        .Cast<AutomationElement>().Where(e=>TreeWalker.ControlViewWalker.GetFirstChild(e)==null).ToArray();
                    if(!showDetails){
                        card=leaves.Length>=2;
                        return new string[0];
                    }
                    var lines=leaves.Select(e=>e.Current.Name).Where(s=>!String.IsNullOrWhiteSpace(s)).Distinct().ToArray();
                    card=lines.Length>=2;
                    return card?lines:new string[0];
                }
                if(!known&&!card)return new string[0];
                if(!showDetails)return new string[0];
                var result=Labels(toast??root);
                if(system&&toast!=null&&!result.Any(v=>Client(v)!=null)){
                    var header=Labels(root).FirstOrDefault(v=>Client(v)!=null);
                    if(header!=null)result=new[]{header}.Concat(result).ToArray();
                }
                return result;
            };
            var labels=await Task.Run(inspect);
            if((chatCard&&!known&&!card)||(system&&labels.Length<2)){
                await Task.Delay(120);
                if(disposed||locked||!Desktop.IsWindowVisible(h)||WindowIdentity.ProcessName(h)!=process||ChatActivation.CallSurface(h))return;
                labels=await Task.Run(inspect);
            }
            if(!current()||disposed||locked||revision!=sessionRevision||!Desktop.IsWindowVisible(h)||WindowIdentity.ProcessName(h)!=process)return;
            if(system&&PointerOverlayRefresh.DriverNotice(null,null,labels,h))return;
            if(system&&PointerOverlayRefresh.BatteryNotice(null,null,labels))PointerOverlayRefresh.WatchBattery(h);
            string owner=app??(system?Client(labels.FirstOrDefault()):null);
            if(system&&owner==null&&showDetails){
                var match=pendingRecords.LastOrDefault(m=>Matches(labels,m)&&(DateTime.UtcNow-m.Observed).TotalSeconds<5);
                if(match!=null){owner=Client(match.App);labels=new[]{owner}.Concat(labels).ToArray();}
            }
            if(!moved&&(known||card||app!=null&&labels.Length>0))moved=placement.Track(h,owner!=null);
            if(moved&&showDetails&&(owner!=null||island!=null)){
                if(owner!=null){
                    for(int retry=0;retry<3;retry++){
                        var parsed=ChatItem(owner,labels);
                        if(!parsed.Generic&&!String.IsNullOrEmpty(parsed.Body))break;
                        await Task.Delay(240*(retry+1));
                        if(!current()||disposed||locked||revision!=sessionRevision)return;
                        if(!Desktop.IsWindowVisible(h)||process!=WindowIdentity.ProcessName(h))break;
                        var next=await Task.Run(inspect);
                        if(next.Length>0)labels=next;
                    }
                    if(!current()||disposed||locked||revision!=sessionRevision)return;
                    var prior=nativeCards.LastOrDefault(c=>c.Handle==h);
                    if(prior==null||!prior.Labels.SequenceEqual(labels)){
                        var item=ChatItem(owner,labels);
                        item.Sources=Source.Popup;
                        if(Desktop.IsWindowVisible(h)&&process==WindowIdentity.ProcessName(h))SetOrigin(item,h,system);
                        if(prior!=null&&(prior.Item.Generic||prior.Item.Title==item.Title&&String.IsNullOrEmpty(prior.Item.Body))){
                            prior.Labels=labels;UpdatePreview(prior.Item,item);
                        }else{
                            nativeCards.RemoveAll(c=>c.Handle==h);
                            nativeCards.Add(new IslandNativeCard{Handle=h,Labels=labels,Time=DateTime.UtcNow,Item=item});
                            Detail(item);
                        }
                    }
                    return;
                }
                IslandCard(h,process,system,labels);
                return;
            }
            if(moved){if(!showDetails)return;NativeShown(h,labels,app);return;}
            // If the original could not be parked it remains the only visible card.
        }catch(ElementNotAvailableException){}catch(InvalidOperationException){}catch(COMException){}finally{if(current())inspecting.Remove(h);}
    }
    sealed class IslandNativeCard {
        internal IntPtr Handle;internal string[] Labels;internal DateTime Time;internal Message Item;
    }
    readonly List<IslandNativeCard> nativeCards=new List<IslandNativeCard>();
    void IslandCard(IntPtr handle,string process,bool system,string[] labels){

        if(nativeCards.Any(c=>c.Handle==handle&&c.Labels.SequenceEqual(labels)))return;
        string app=system?(labels.Length>1?labels[0]:"Windows 通知"):Client(process)??process;
        var lines=labels.Skip(labels.Length>1&&labels[0]==app?1:0).ToArray();
        var record=system?queue.Concat(new[]{showing}).FirstOrDefault(m=>m!=null&&m.Id.HasValue&&labels.Contains(m.App)&&Matches(labels,m)):null;
        var item=record??new Message{App=app,Title=lines.FirstOrDefault()??"有新的提醒",Body=String.Join(" ",lines.Skip(1)),Generic=lines.Length==0};
        SetOrigin(item,handle,system);
        nativeCards.RemoveAll(c=>c.Handle==handle);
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
    static bool Placeholder(string text){
        return String.IsNullOrWhiteSpace(text)||System.Text.RegularExpressions.Regex.IsMatch(text.Trim(),
            @"^(?:有新的提醒|(?:你|您)?(?:已)?(?:收到|接收到|有)(?:了)?\s*(?:[一二两三四五六七八九十几多\d+]+\s*条)?\s*(?:新的?|未读)?消息|新消息|new message)[。.!！]?$",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);
    }
    static Message ChatItem(string app,string[] labels){
        var lines=labels.SelectMany(s=>(s??"").Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries)).Select(s=>s.Trim()).Where(s=>s.Length>0).ToList();
        if(lines.Count>0&&Client(lines[0])==app)lines.RemoveAt(0);
        if(lines.Count==1){
            var preview=ChatUnread.TrayPreview(app,lines[0]);
            if(preview!=null)lines=new List<string>{preview.Sender,preview.Body};
        }
        string title=lines.FirstOrDefault(),body=String.Join(" ",lines.Skip(1));
        bool generic=Placeholder(title)&&Placeholder(body);
        return new Message{App=app,Generic=generic,Title=generic?"有新的提醒":title,Body=generic?null:body};
    }
    static bool SamePreview(string a,string b){
        a=(a??"").Trim();b=(b??"").Trim();
        if(a==b)return true;
        var shorter=a.Length<b.Length?a:b;var longer=a.Length<b.Length?b:a;
        string prefix=shorter.TrimEnd('…','.');
        return prefix.Length>=2&&prefix!=shorter&&longer.StartsWith(prefix,StringComparison.Ordinal);
    }
    readonly List<Message> pendingRecords=new List<Message>();
    static bool SameMessage(Message a,Message b){
        return a.App==b.App&&!a.Generic&&!b.Generic&&a.Title==b.Title&&
            (String.IsNullOrEmpty(a.Body)||String.IsNullOrEmpty(b.Body)||SamePreview(a.Body,b.Body));
    }
    void UpdatePreview(Message target,Message source){
        if(source.Id.HasValue){target.Id=source.Id;target.Created=source.Created;target.Display=source.Display;target.AppId=source.AppId;}
        if(source.Generic||source.Visual!=null&&!target.Generic&&target.Visual==null&&!String.IsNullOrEmpty(target.Body)||!target.Generic&&target.Visual==null&&!String.IsNullOrEmpty(target.Body)&&(source.Body??"").Length<=target.Body.Length)return;
        HistoryVersion++;target.Visual=source.Visual;target.Title=source.Title;target.Body=source.Body;target.Generic=false;
        if(target==showing&&refreshShowing!=null){readableUntil=DateTime.UtcNow.AddSeconds(3);refreshShowing();}
    }
    bool ChatDelivery(Message msg){
        var now=DateTime.UtcNow;
        recentChats.RemoveAll(m=>(now-m.Observed).TotalSeconds>12);
        pendingRecords.RemoveAll(m=>(now-m.Observed).TotalSeconds>12);
        if(msg.Id.HasValue){
            // Notification Center includes silent deliveries. Only an actual
            // popup authorizes a banner. Its record can supply better text.
            var peer=recentChats.FirstOrDefault(m=>m.Id==msg.Id&&m.Created==msg.Created)??
                recentChats.FirstOrDefault(m=>!m.Id.HasValue&&SameMessage(m,msg));
            if(peer!=null)UpdatePreview(peer,msg);
            else{
                pendingRecords.RemoveAll(m=>m.Id==msg.Id);
                if(pendingRecords.Count>=64)pendingRecords.RemoveAt(0);
                msg.Observed=now;pendingRecords.Add(msg);
            }
            return false;
        }
        bool tone=msg.Sources==Source.Tone;
        bool snapshot=msg.App=="微信"&&msg.Sources==Source.Snapshot;
        if(!tone&&!snapshot&&msg.Sources!=Source.Popup)return false;
        var kind=snapshot?Source.Snapshot:tone?Source.Tone:msg.SystemPopup?Source.SystemCard:Source.Popup;
        var at=tone?msg.Observed:now;
        var record=pendingRecords.FirstOrDefault(m=>SameMessage(m,msg));
        if(record!=null){UpdatePreview(msg,record);pendingRecords.Remove(record);}
        // Each arrival can consume one observation from each independent source.
        // An identical second message on the same source still gets its own card.
        var match=recentChats.FirstOrDefault(m=>m.App==msg.App&&(m.Arrivals&kind)==0&&
            Math.Abs((at-m.Observed).TotalSeconds)<=((kind==Source.Snapshot||(m.Arrivals&Source.Snapshot)!=0)?6:3)&&
            (SameMessage(m,msg)||((kind==Source.Tone||(m.Arrivals&Source.Tone)!=0)&&(m.Generic||msg.Generic||m.Visual!=null||msg.Visual!=null)))&&
            (!m.Id.HasValue||!msg.Id.HasValue||m.Id==msg.Id));
        if(match!=null){
            match.Arrivals|=kind;
            if(kind==Source.Popup||kind==Source.SystemCard){
                match.Popup=msg.Popup;match.SystemPopup=msg.SystemPopup;match.PopupPid=msg.PopupPid;
                match.ProcessStarted=msg.ProcessStarted;match.Sources=Source.Popup;
            }
            msg.MergedInto=match;UpdatePreview(match,msg);
            return false;
        }
        msg.Arrivals=kind;msg.Observed=at;
        if(recentChats.Count>=64)recentChats.RemoveAt(0);
        recentChats.Add(msg);return true;
    }
    void Detail(Message msg){
        if(showDetails&&!locked&&!disposed&&!FocusMode&&ActivityTarget!=null&&!msg.Generic){
            int generation=sessionRevision;
            ActivityTarget.Observe(msg.App,msg.Title+" "+msg.Body,()=>{
                if(!disposed&&!locked&&showDetails&&generation==sessionRevision&&Interactive())Activate(msg);
            });
        }
        if(!showDetails){
            msg.Visual=null;msg.Title="有新的提醒";msg.Body=null;msg.Generic=true;
        }
        if(NativeDisplayed(msg)){Remember(msg);return;}
        if(island!=null&&msg.Id.HasValue&&showDetails&&Client(msg.App)==null){
            var native=nativeCards.LastOrDefault(c=>c.Item.SystemPopup&&!c.Item.Id.HasValue&&(DateTime.UtcNow-c.Time).TotalSeconds<=7&&c.Labels.Contains(msg.App)&&Matches(c.Labels,msg));
            if(native!=null){
                native.Item.Id=msg.Id;native.Item.Created=msg.Created;native.Item.AppId=msg.AppId;native.Item.Display=msg.Display;
                native.Item.App=msg.App;native.Item.Title=msg.Title;native.Item.Body=msg.Body;
                return;
            }
        }
        string app=Client(msg.App);
        if(app!=null){
            if(msg.Id.HasValue&&!msg.Generic){
                var surface=recentNative.LastOrDefault(n=>(DateTime.UtcNow-n.Time).TotalSeconds<6&&Matches(n.Lines,msg)&&placement.Tracks(n.Handle));
                if(surface!=null&&NotificationPlacement.SystemHost(WindowIdentity.ProcessName(surface.Handle))&&placement.Track(surface.Handle,true)){
                    recentNative.Remove(surface);
                    if(!nativeCards.Any(c=>c.Handle==surface.Handle&&c.Labels.SequenceEqual(surface.Lines))){
                        var popup=ChatItem(app,new[]{msg.Title,msg.Body});
                        popup.Sources=Source.Popup;SetOrigin(popup,surface.Handle,true);
                        nativeCards.RemoveAll(c=>c.Handle==surface.Handle);
                        nativeCards.Add(new IslandNativeCard{Handle=surface.Handle,Labels=surface.Lines,Time=DateTime.UtcNow,Item=popup});
                        msg.App=app;ChatDelivery(msg);Detail(popup);return;
                    }
                }
            }
            msg.App=app;if(!ChatDelivery(msg))return;
            if(showDetails&&!msg.Generic&&String.IsNullOrEmpty(msg.Body))FillSenderPreview(msg);
        }
        Enqueue(msg);
        if(showDetails&&msg.App=="微信"&&msg.Generic&&msg.Sources==Source.Popup)
            ReadGenericPopup(msg);
    }
    async void ReadGenericPopup(Message msg){await ReadWeChatPreview(msg,false);}
    async void FillSenderPreview(Message msg){
        int revision=sessionRevision;
        try{
            var rows=await Task.Run(()=>ChatActivation.Conversations(msg.App,true)
                .Where(r=>r.ThisMinute&&!r.Muted&&r.Sender==msg.Title&&!Placeholder(r.Body)).Take(2).ToArray());
            if(disposed||locked||revision!=sessionRevision||rows.Length!=1||!(msg==showing||queue.Contains(msg)))return;
            UpdatePreview(msg,new Message{Title=msg.Title,Body=rows[0].Body});
        }catch(ElementNotAvailableException){}catch(InvalidOperationException){}catch(COMException){}
    }
    internal static bool FocusMode;
    void Enqueue(Message message){
        if(disposed||locked)return;
        Remember(message);
        if(FocusMode)return;
        if(queue.Count>=20)queue.Dequeue();queue.Enqueue(message);ShowNext();
    }
    internal void Enable(){if(hasListener)EnableListener();}
    async void EnableListener(){
        try{
            var listener=UserNotificationListener.Current;
            var access=listener.GetAccessStatus();
            if(access==UserNotificationListenerAccessStatus.Unspecified)access=await Desktop.Result<UserNotificationListenerAccessStatus>(listener.RequestAccessAsync(),1200);
            if(!disposed&&access==UserNotificationListenerAccessStatus.Allowed){
                if(!listenerSubscribed)try{listener.NotificationChanged+=NotificationChanged;listenerSubscribed=true;}catch(Exception){}
                Read();poll.Start();
            }
        }catch(Exception){}
    }
    void Read(){if(hasListener)ReadNotifications();}
    void NotificationChanged(UserNotificationListener listener,UserNotificationChangedEventArgs args){
        if(args.ChangeKind!=UserNotificationChangedKind.Added||anchor.Dispatcher.HasShutdownStarted)return;
        anchor.Dispatcher.BeginInvoke(new Action(()=>{if(!disposed){if(reading)notificationPending=true;else Read();}}));
    }
    async void ReadNotifications(){
        if(reading||disposed)return;reading=true;
        try{
            var listener=UserNotificationListener.Current;
            if(listener.GetAccessStatus()!=UserNotificationListenerAccessStatus.Allowed)return;
            var records=await Desktop.Result<IReadOnlyList<UserNotification>>(listener.GetNotificationsAsync(NotificationKinds.Toast));
            if(disposed)return;
            foreach(var id in awaitingBodies.Where(p=>p.Value<=DateTime.UtcNow).Select(p=>p.Key).ToArray())awaitingBodies.Remove(id);
            foreach(var n in records.Where(n=>!locked&&n.CreationTime>=started&&(!seen.ContainsKey(n.Id)||seen[n.Id]!=n.CreationTime||awaitingBodies.ContainsKey(n.Id))).OrderBy(n=>n.CreationTime)){
                try{
                    var appInfo=n.AppInfo;

                    var item=new Message{App=appInfo.DisplayInfo.DisplayName,Display=appInfo.DisplayInfo,AppId=appInfo.AppUserModelId,Id=n.Id,Created=n.CreationTime,Generic=true,Title="有新的提醒",Sources=Source.Windows};
                    string chat=Client(item.App)??(ChatActivation.IsQqTarget(null,item.AppId)?"QQ":ChatActivation.IsWeChatTarget(null,item.AppId)?"微信":null);
                    if(chat!=null)item.App=chat;else lastSystemRecord=DateTime.UtcNow;
                    if(showDetails){
                        var visual=n.Notification.Visual;
                        var binding=visual.GetBinding(KnownNotificationBindings.ToastGeneric)??visual.Bindings.FirstOrDefault();
                        if(binding!=null){
                            var lines=binding.GetTextElements().SelectMany(t=>(t.Text??"").Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries)).Where(t=>!String.IsNullOrWhiteSpace(t)).ToArray();
                            if(PointerOverlayRefresh.DriverNotice(item.App,item.AppId,lines,IntPtr.Zero))continue;
                            if(chat==null&&PointerOverlayRefresh.BatteryNotice(item.App,item.AppId,lines))
                                PointerOverlayRefresh.WatchBattery(IntPtr.Zero);
                            if(chat!=null){
                                var parsed=ChatItem(chat,lines);item.Generic=parsed.Generic;item.Title=parsed.Title;item.Body=parsed.Body;
                            }else if(lines.Length>0){item.Generic=false;item.Title=lines[0];item.Body=String.Join(" ",lines.Skip(1));}
                        }
                    }
                    if(showDetails&&chat!=null&&(item.Generic||String.IsNullOrEmpty(item.Body))){
                        if(!awaitingBodies.ContainsKey(n.Id))awaitingBodies[n.Id]=DateTime.UtcNow.AddSeconds(9);

                    }else awaitingBodies.Remove(n.Id);
                    Detail(item);
                }catch(Exception error){
                    RunLog.Error("notification.system-record",error);
                }
            }
            seen=records.ToDictionary(n=>n.Id,n=>n.CreationTime);ShowNext();
        }catch(Exception){}finally{reading=false;if(notificationPending&&!disposed){notificationPending=false;Read();}}
    }
    async void ShowNext(){
        if(FocusMode){queue.Clear();return;}
        if(disposed||locked||showing!=null||queue.Count==0||!Interactive())return;
        var msg=queue.Dequeue();
        showing=msg;
        readableUntil=DateTime.UtcNow.AddSeconds(msg.Generic&&showDetails?7:3);
        if(island!=null){
            int ticket=++presentation;
            refreshShowing=()=>{island.ShowNotice(String.IsNullOrEmpty(msg.Body)?msg.App:msg.App+"  ·  "+msg.Title,
                String.IsNullOrEmpty(msg.Body)?msg.Title:msg.Body,()=>{
                if(ticket!=presentation||locked||!Interactive())return;
                Dismiss();Activate(msg);
            });
            if(msg.Visual!=null)island.SetNoticeGlyphs(msg.App,msg.Visual);
            };
            refreshShowing();
            await Task.Delay(3500);
            while(ticket==presentation&&!disposed&&DateTime.UtcNow<readableUntil)await Task.Delay(Math.Max(1,(int)(readableUntil-DateTime.UtcNow).TotalMilliseconds));
            if(ticket==presentation&&!disposed)Dismiss();
            return;
        }
        var w=new Window{Title="Chino Docker design 消息通知",Width=358,Height=92,WindowStyle=WindowStyle.None,AllowsTransparency=true,Background=null,ShowActivated=false,Topmost=true,ShowInTaskbar=false,ResizeMode=ResizeMode.NoResize,WindowStartupLocation=WindowStartupLocation.Manual};
        w.SourceInitialized+=(s,e)=>{
            var handle=new WindowInteropHelper(w).Handle;
            SetWindowLong(handle,-20,Desktop.GetWindowLong(handle,-20)|0x08000080);
        };
        visible=w;PositionBanner();
        var shell=Frost.Frame(w,anchor,PanelGlass.DockTint,new Thickness(14),true,18);
        var row=new DockPanel();shell.Child=row;
        var icon=new Border{Width=44,Height=44,CornerRadius=new CornerRadius(11),Margin=new Thickness(0,0,11,0),VerticalAlignment=VerticalAlignment.Center,Background=new SolidColorBrush(Color.FromRgb(70,85,115))};
        icon.Child=new TextBlock{Text=String.IsNullOrEmpty(msg.App)?"♪":msg.App.Substring(0,1),FontSize=18,Foreground=Brushes.White,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
        row.Children.Add(icon);
        var text=new StackPanel{VerticalAlignment=VerticalAlignment.Center};row.Children.Add(text);
        var head=new DockPanel();text.Children.Add(head);
        var time=new TextBlock{Text="刚刚",FontSize=11,Opacity=.82,Margin=new Thickness(6,0,0,0)};DockPanel.SetDock(time,System.Windows.Controls.Dock.Right);head.Children.Add(time);
        var heading=new TextBlock{Text=String.IsNullOrEmpty(msg.Body)?msg.App:msg.App+"  ·  "+msg.Title,FontSize=14,FontWeight=FontWeights.SemiBold,TextTrimming=TextTrimming.CharacterEllipsis};
        var body=new TextBlock{Text=String.IsNullOrEmpty(msg.Body)?msg.Title:msg.Body,Margin=new Thickness(0,5,0,0),FontSize=13,TextTrimming=TextTrimming.CharacterEllipsis,TextWrapping=TextWrapping.Wrap,MaxHeight=36};
        head.Children.Add(heading);text.Children.Add(body);
        refreshShowing=()=>{
            heading.ClearValue(AutomationProperties.NameProperty);body.ClearValue(AutomationProperties.NameProperty);
            heading.Text=String.IsNullOrEmpty(msg.Body)?msg.App:msg.App+"  ·  "+msg.Title;
            body.Text=String.IsNullOrEmpty(msg.Body)?msg.Title:msg.Body;
            if(msg.Visual!=null)SetGlyphs(heading,body,msg.App,msg.Visual);

        };
        refreshShowing();
        var slide=new TranslateTransform();shell.RenderTransform=slide;
        w.Content=new Grid{ClipToBounds=true,Children={shell}};
        int ms=DockSettings.AnimationsEnabled?260:0;
        var enter=new DoubleAnimation(TabletBanner?-w.Height:w.Width,0,TimeSpan.FromMilliseconds(ms)){EasingFunction=new CubicEase{EasingMode=EasingMode.EaseOut}};
        shell.Cursor=System.Windows.Input.Cursors.Hand;
        shell.MouseLeftButtonUp+=(s,e)=>{e.Handled=true;if(visible!=w||locked||!Interactive())return;w.Close();Activate(msg);};
        w.Closed+=(s,e)=>{visible=null;showing=null;refreshShowing=null;ShowNext();};
        w.Loaded+=(s,e)=>slide.AnimateAtDisplayRate(TabletBanner?TranslateTransform.YProperty:TranslateTransform.XProperty,enter);w.Show();
        DismissAfter(w,slide,ms);
        var logo=await Logo(msg);
        if(logo!=null&&w.IsVisible){icon.Background=new ImageBrush(logo){Stretch=Stretch.Uniform};icon.Child=null;}
    }
    static Task<ImageSource> Logo(Message msg){
        return msg.Icon??(msg.Icon=ReadLogo(msg));
    }
    static async Task<ImageSource> ReadLogo(Message msg){
        try{
            if(msg.Display!=null)return await Island.Cover(msg.Display.GetLogo(new Windows.Foundation.Size(96,96)));
            return await Task.Run(()=>ClientIcon(msg.App));
        }catch(Exception){return null;}
    }
    internal static void SetGlyphs(TextBlock heading,TextBlock body,string app,ChatActivation.Preview row){
        PutGlyphs(heading,app+"  ·  ",row.SenderGlyphs);
        PutGlyphs(body,"",row.BodyGlyphs);
    }
    static void PutGlyphs(TextBlock text,string prefix,System.Windows.Media.Imaging.BitmapSource mask){
        if(mask==null)return;
        text.Text=prefix;
        double height=text.FontSize;
        double width=height*mask.Width/mask.Height;
        var glyphs=new Border{Width=width,Height=height,OpacityMask=new ImageBrush(mask){Stretch=Stretch.Fill}};
        glyphs.SetBinding(Border.BackgroundProperty,new System.Windows.Data.Binding("Foreground"){Source=text});
        var clip=new Grid{Width=Math.Min(width,210),Height=height,ClipToBounds=true};
        glyphs.HorizontalAlignment=HorizontalAlignment.Left;clip.Children.Add(glyphs);
        text.Inlines.Add(new System.Windows.Documents.InlineUIContainer(clip){BaselineAlignment=BaselineAlignment.Center});
    }
    static bool ShellHost(string process){return String.Equals(process,"ShellExperienceHost",StringComparison.OrdinalIgnoreCase)||
        String.Equals(process,"ShellHost",StringComparison.OrdinalIgnoreCase)||String.Equals(process,"StartMenuExperienceHost",StringComparison.OrdinalIgnoreCase);}
    static string[] Labels(AutomationElement element){
        return element.FindAll(TreeScope.Descendants,new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Text))
            .Cast<AutomationElement>().Select(x=>x.Current.Name).Where(n=>!String.IsNullOrWhiteSpace(n)).ToArray();
    }
    static bool OriginalAction(Message msg,IntPtr handle){
        if(handle==IntPtr.Zero||!Desktop.IsWindowVisible(handle))return false;
        var process=WindowIdentity.ProcessName(handle);bool system=ShellHost(process);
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
            if(!Desktop.IsWindowVisible(h)||!ShellHost(WindowIdentity.ProcessName(h)))return true;
            try{opened=OriginalAction(msg,h);}catch(ElementNotAvailableException){}catch(COMException){}
            return !opened;
        },IntPtr.Zero);return opened;
    }
    static void NotificationCenter(){
        Desktop.keybd_event(0x5b,0,0,UIntPtr.Zero);Desktop.keybd_event(0x4e,0,0,UIntPtr.Zero);
        Desktop.keybd_event(0x4e,0,2,UIntPtr.Zero);Desktop.keybd_event(0x5b,0,2,UIntPtr.Zero);
    }
    async void Activate(Message msg){
        try{
            if(Client(msg.App)=="微信"){
                if(!msg.Generic&&msg.Popup!=IntPtr.Zero&&await Task.Run(()=>OriginalAction(msg,msg.Popup)))return;
                if(disposed||locked||!Interactive())return;
                if(await ChatActivation.Reopen("微信")==ChatActivation.Result.Opened&&
                    !disposed&&!locked&&Interactive()&&!msg.Generic&&msg.Visual==null)
                    await ChatActivation.OpenConversation("微信",msg.Title);
                return;
            }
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
                if(NotificationPlacement.SystemHost(WindowIdentity.ProcessName(msg.Popup))){NotificationCenter();return;}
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
        while(!disposed&&visible==window&&DateTime.UtcNow<readableUntil)await Task.Delay(Math.Max(1,(int)(readableUntil-DateTime.UtcNow).TotalMilliseconds));
        if(disposed||visible!=window)return;
        if(animationMs>0){
            var exit=new DoubleAnimation(TabletBanner?slide.Y:slide.X,TabletBanner?-window.Height:window.Width,TimeSpan.FromMilliseconds(animationMs)){EasingFunction=new CubicEase{EasingMode=EasingMode.EaseIn}};
            slide.AnimateAtDisplayRate(TabletBanner?TranslateTransform.YProperty:TranslateTransform.XProperty,exit);
            await Task.Delay(animationMs);
        }
        if(!disposed&&visible==window)window.Close();
    }
    static ImageSource ClientIcon(string app){
        if(Client(app)==null)return null;
        foreach(int pid in ChatActivation.Processes(app)){
            var path=WindowIdentity.Executable(IntPtr.Zero,pid);
            if(path==null)continue;
            var icon=CatalogApp.DesktopIcon(path,96);
            if(icon!=null)return icon;
        }
        return null;
    }
    public void Dispose(){if(status!=null){status.TabletModeChanged-=ModeChanged;status.BarEdgeChanged-=PositionBanner;}disposed=true;System.Threading.Interlocked.Exchange(ref stopTone[0],1);if(listenerSubscribed)try{UserNotificationListener.Current.NotificationChanged-=NotificationChanged;}catch(Exception){}placement.Dispose();Microsoft.Win32.SystemEvents.SessionSwitch-=SessionChanged;if(showHook!=IntPtr.Zero)Desktop.UnhookWinEvent(showHook);if(nameHook!=IntPtr.Zero)Desktop.UnhookWinEvent(nameHook);if(locationHook!=IntPtr.Zero)Desktop.UnhookWinEvent(locationHook);if(destroyHook!=IntPtr.Zero)Desktop.UnhookWinEvent(destroyHook);poll.Stop();queue.Clear();Dismiss();}
}
