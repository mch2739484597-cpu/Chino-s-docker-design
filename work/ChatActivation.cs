using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Automation;

internal static class ChatActivation {
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern IntPtr FindWindow(string name,string title);
    internal static bool IsQqTarget(string exe,string appId){
        var name=System.IO.Path.GetFileName(exe??"");
        return String.Equals(name,"QQ.exe",StringComparison.OrdinalIgnoreCase)||String.Equals(name,"QQNT.exe",StringComparison.OrdinalIgnoreCase)||
            String.Equals(appId,"QQ",StringComparison.OrdinalIgnoreCase)||String.Equals(appId,"Tencent.QQ",StringComparison.OrdinalIgnoreCase)||
            (appId??"").StartsWith("Tencent.QQ_",StringComparison.OrdinalIgnoreCase);
    }
    internal static bool IsWeChatTarget(string exe,string appId){
        var file=System.IO.Path.GetFileName(exe??"");
        return Regex.IsMatch(file,@"^(?:Weixin|WeChat)\.exe$",RegexOptions.IgnoreCase)||
            Regex.IsMatch(appId??"",@"^(?:Tencent\.)?(?:Weixin|WeChat)(?:$|[!_.])",RegexOptions.IgnoreCase);
    }
    internal static IntPtr WeChatMain(){
        var ids=Processes("微信");
        IntPtr best=IntPtr.Zero;int bestScore=-1;
        if(ids.Count!=0)Desktop.EnumWindows((h,p)=>{
            int pid;Desktop.GetWindowThreadProcessId(h,out pid);
            if(!ids.Contains(pid)||!WeChatVisualPreview.ClientWindow(h))return true;
            var bounds=WindowFrame.DisplayBounds(h);
            double scale=Math.Max(96u,Desktop.WindowDpi(h))/96.0;
            bool large=bounds.Width>=480*scale&&bounds.Height>=320*scale;
            bool shown=Desktop.IsWindowVisible(h);
            int score=(large?2:0)+(shown?1:0);
            if(score>bestScore){bestScore=score;best=h;}
            return true;
        },IntPtr.Zero);
        return best;
    }
    // Call windows can be owned by the chat window. Their minimized rectangle
    // is not representative of the original window size.
    internal static bool CallSurface(IntPtr h){
        var cls=new StringBuilder(160);Desktop.GetClassName(h,cls,cls.Capacity);
        if(Regex.IsMatch(cls.ToString(),@"(?:Voip|AudioCall|VideoCall|AVChat|AudioVideo)(?:Wnd|Window|View|Frame)|(?:Voip|AVChat)Main",RegexOptions.IgnoreCase))return true;
        var title=new StringBuilder(256);Desktop.GetWindowText(h,title,title.Capacity);
        return Regex.IsMatch(title.ToString().Trim(),
            @"^(?:(?:微信|腾讯QQ|QQ|WeChat|Weixin)\s*[-·:]?\s*)?(?:(?:(?:正在)?[与和].{1,60}?)(?:进行|的)?\s*)?(?:(?:语音|视频)(?:通话|聊天)|通话中|(?:voice|audio|video) call)(?:中|\s*[-·:：|(（].*|\s+with .+|\s+\d{1,2}:\d{2})?$",
            RegexOptions.IgnoreCase);
    }
    internal static IntPtr CallWindow(string app){
        var owners=Processes(app);IntPtr best=IntPtr.Zero;int bestScore=0;
        if(owners.Count!=0)Desktop.EnumWindows((h,p)=>{
            int pid;Desktop.GetWindowThreadProcessId(h,out pid);
            if(!owners.Contains(pid)||!Desktop.IsWindowVisible(h)&&!Desktop.IsIconic(h)||
                (Desktop.GetWindowLong(h,-20)&0x08000000)!=0||!CallSurface(h))return true;
            int cloaked;if(Desktop.DwmGetWindowAttribute(h,14,out cloaked,4)==0&&cloaked!=0)return true;
            int score=Desktop.IsIconic(h)?3:(Desktop.GetWindowLong(h,-20)&0x80)==0?2:1;
            if(score>bestScore){best=h;bestScore=score;}
            return score<3;
        },IntPtr.Zero);
        return best;
    }
    internal static bool Invoke(AutomationElement element){
        object pattern;
        if(element!=null&&element.TryGetCurrentPattern(InvokePattern.Pattern,out pattern)){
            ((InvokePattern)pattern).Invoke();return true;
        }
        return false;
    }
    internal static bool WakeWeChat(string registeredClient){
        try{
            if(registeredClient!=null){
                using(Process.Start(new ProcessStartInfo(registeredClient,"weixin://"){
                    UseShellExecute=false,WorkingDirectory=System.IO.Path.GetDirectoryName(registeredClient)
                })){}
                return true;
            }
        }catch(System.ComponentModel.Win32Exception){}catch(InvalidOperationException){}
        // Older clients may expose only their notification icon. An unresponsive
        // Explorer accessibility provider must not hold the Dock click open.
        try{
            using(var helper=Process.Start(new ProcessStartInfo(typeof(ChatActivation).Assembly.Location,"--invoke-wechat-tray"){
                UseShellExecute=false,CreateNoWindow=true
            })){
                if(helper.WaitForExit(750))return helper.ExitCode==0;
                if(!helper.HasExited)helper.Kill();
            }
        }catch(System.ComponentModel.Win32Exception){}catch(InvalidOperationException){}
        return false;
    }
    internal static bool TrayAction(string app){
        foreach(string cls in new[]{"TopLevelWindowForOverflowXamlIsland","NotifyIconOverflowWindow","Shell_TrayWnd"}){
            var handle=FindWindow(cls,null);if(handle==IntPtr.Zero)continue;
            var root=AutomationElement.FromHandle(handle);
            var icons=root.FindAll(TreeScope.Descendants,new OrCondition(
                new PropertyCondition(AutomationElement.AutomationIdProperty,"NotifyItemIcon"),
                new PropertyCondition(AutomationElement.ClassNameProperty,"SystemTray.NormalButton")));
            foreach(AutomationElement icon in icons){
                var name=(icon.Current.Name??"").Trim();
                string regex=app=="QQ"?@"^(?:腾讯\s*)?QQ(?:NT)?(?=$|[\s:：\(（\-])":@"^(?:微信|WeChat|Weixin)(?=$|[\s:：\(（\-])";
                if(Regex.IsMatch(name,regex,RegexOptions.IgnoreCase)&&Invoke(icon))return true;
            }
        }
        return false;
    }
    internal static HashSet<int> Processes(string app){
        var ids=new HashSet<int>();
        using(var me=Process.GetCurrentProcess()){
            foreach(string name in app=="QQ"?new[]{"QQ","QQNT"}:new[]{"Weixin","WeChat"})
                foreach(var p in Process.GetProcessesByName(name))using(p){
                    try{if(p.SessionId==me.SessionId)ids.Add(p.Id);}catch(InvalidOperationException){}
                }
        }
        return ids;
    }
    internal static bool QqWindow(IntPtr h,HashSet<int> owners){
        int pid;
        if(Desktop.GetWindowThreadProcessId(h,out pid)==0||!owners.Contains(pid)||Desktop.GetWindow(h,4)!=IntPtr.Zero||
           (Desktop.GetWindowLong(h,-20)&(0x80|0x08000000))!=0)return false;
        var title=new StringBuilder(128);Desktop.GetWindowText(h,title,title.Capacity);
        if(!Regex.IsMatch(title.ToString(),@"^(?:腾讯)?QQ(?:NT)?(?:\s*[\(（]\d+\+?[\)）])?$",RegexOptions.IgnoreCase))return false;
        var size=WindowFrame.DisplayBounds(h);return size.Width>=230&&size.Height>=250;
    }
    internal static List<IntPtr> VisibleQq(HashSet<int> owners){
        var windows=new List<IntPtr>();
        Desktop.EnumWindows((h,p)=>{if(Desktop.IsWindowVisible(h)&&QqWindow(h,owners))windows.Add(h);return true;},IntPtr.Zero);
        return windows;
    }
    static IntPtr MainWindow(HashSet<int> ids,string app,bool visible,Func<IntPtr,bool> accept=null){
        IntPtr found=IntPtr.Zero;
        Desktop.EnumWindows((h,p)=>{
            int pid;Desktop.GetWindowThreadProcessId(h,out pid);
            if(!ids.Contains(pid)||Desktop.IsWindowVisible(h)!=visible||Desktop.GetWindow(h,4)!=IntPtr.Zero||
                (Desktop.GetWindowLong(h,-20)&(0x80|0x08000000))!=0)return true;
            var title=new StringBuilder(256);Desktop.GetWindowText(h,title,title.Capacity);
            if(!Regex.IsMatch(title.ToString(),app=="QQ"?@"^(?:腾讯)?QQ(?:NT)?(?:\s*[\(（]\d+\+?[\)）])?$":@"^(?:微信|WeChat|Weixin)$",RegexOptions.IgnoreCase))return true;
            var box=WindowFrame.DisplayBounds(h);if(box.Width<230||box.Height<250)return true;
            if(accept!=null&&!accept(h))return true;
            found=h;return false;
        },IntPtr.Zero);return found;
    }
    internal sealed class Preview {
        internal string Sender,Body;internal AutomationElement Row;internal bool ThisMinute;
        internal string VisualKey;
        internal bool NumberedBadge,Muted,FromTray;
        internal string Key {get{return (FromTray?"tray:":"row:")+(VisualKey??Sender+"\n"+Body);}}
        internal System.Windows.Media.Imaging.BitmapSource SenderGlyphs,BodyGlyphs;
    }
    // Only inspect the client's exposed conversation list, including a tray-resident
    // main window. Keep a short in-memory baseline so an old unread is never replayed.
    internal static List<Preview> Conversations(string app,bool unreadOnly){
        bool available;
        return Conversations(app,unreadOnly,false,out available);
    }
    internal static List<Preview> Conversations(string app,bool unreadOnly,bool visual,out bool available){
        bool foundList=false;
        available=false;
        var results=new List<Preview>();var ids=Processes(app);
        if(ids.Count==0)return results;
        Desktop.EnumWindows((h,unused)=>{
            int pid;Desktop.GetWindowThreadProcessId(h,out pid);
            if(!ids.Contains(pid))return true;
            bool wx=app=="微信"&&(WeChatVisualPreview.ClientWindow(h)||visual&&WeChatVisualPreview.TraySurface(h)),windowList=false;
            var caption=new StringBuilder(128);
            bool qqMain=false;
            if(app=="QQ"&&Desktop.GetWindow(h,4)==IntPtr.Zero){
                Desktop.GetWindowText(h,caption,caption.Capacity);
                qqMain=Regex.IsMatch(caption.ToString(),@"^(?:腾讯\s*)?QQ(?:NT)?(?:\s*[（(]\d+\+?[）)])?$",RegexOptions.IgnoreCase);
            }
            if(!Desktop.IsWindowVisible(h)&&!(visual&&(wx||qqMain)))return true;
            Desktop.Rect bounds;if(!Desktop.GetWindowRect(h,out bounds)||(!wx&&!qqMain&&(bounds.Right-bounds.Left<220||bounds.Bottom-bounds.Top<180)))return true;
            try{
                var root=AutomationElement.FromHandle(h);
                var lists=root.FindAll(TreeScope.Descendants,new OrCondition(
                    new PropertyCondition(AutomationElement.AutomationIdProperty,"session_list"),
                    new PropertyCondition(AutomationElement.ClassNameProperty,"mmui::ChatSessionList"),
                    new PropertyCondition(AutomationElement.ClassNameProperty,"q-scroll-view scroll-view--memory scroll-view--show-scrollbar recent-contact-list recent-contact-default-theme-list"),
                    new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.List)));
                foreach(AutomationElement list in lists){
                    string label=(list.Current.Name+" "+list.Current.ClassName+" "+list.Current.AutomationId).ToLowerInvariant();
                    if(!Regex.IsMatch(label,"会话|聊天|conversation|session|recent-contact"))continue;
                    foundList=windowList=true;
                    var rows=list.FindAll(TreeScope.Descendants,new OrCondition(
                        new PropertyCondition(AutomationElement.ClassNameProperty,"mmui::ChatSessionCell"),
                        new PropertyCondition(AutomationElement.ClassNameProperty,"recent-contact-item"),
                        new PropertyCondition(AutomationElement.ClassNameProperty,"recent-contact-item recent-contact-item--top"),
                        new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.ListItem)));
                    foreach(AutomationElement row in rows.Cast<AutomationElement>().Take(40)){
                        var parts=row.FindAll(TreeScope.Descendants,Condition.TrueCondition).Cast<AutomationElement>().ToArray();
                        if(unreadOnly&&!parts.Any(x=>(x.Current.ClassName??"").Contains("badge")||Regex.IsMatch(x.Current.Name??"", @"\d+\+?\s*(?:条未读|条新消息)"))&&
                            !Regex.IsMatch(row.Current.Name??"", @"\d+\+?\s*(?:条未读|条新消息)"))continue;
                        var lines=parts.Where(x=>x.Current.ControlType==ControlType.Text&&(x.Current.ClassName??"").IndexOf("badge",StringComparison.OrdinalIgnoreCase)<0)
                            .OrderBy(x=>x.Current.BoundingRectangle.Top).ThenBy(x=>x.Current.BoundingRectangle.Left)
                            .Select(x=>x.Current.Name).Where(n=>!String.IsNullOrWhiteSpace(n)).ToArray();
                        if(lines.Length<2)lines=(row.Current.Name??"").Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries);
                        bool current=lines.Any(n=>n.Trim()==DateTime.Now.ToString("HH:mm")||n.Trim()==DateTime.Now.ToString("H:mm"));
                        lines=lines.Select(n=>n.Trim()).Where(n=>n.Length>0&&!Regex.IsMatch(n,@"^(?:\d{1,2}:\d{2}|昨天|星期.|\d+条未读消息)$")).ToArray();
                        if(lines.Length<2)continue;
                        string id=row.Current.AutomationId??"";
                        int senderIndex=id.StartsWith("session_item_",StringComparison.Ordinal)?Array.IndexOf(lines,id.Substring(13)):-1;
                        if(senderIndex<0)senderIndex=0;
                        bool numbered=parts.Any(x=>(x.Current.ClassName??"").IndexOf("badge",StringComparison.OrdinalIgnoreCase)>=0&&
                            Regex.IsMatch((x.Current.Name??"").Trim(),@"^\d+\+?$"))||Regex.IsMatch(row.Current.Name??"",@"\d+\+?\s*条(?:未读|新消息)");
                        bool muted=parts.Any(x=>Regex.IsMatch(x.Current.ClassName??"", "mute|do.?not.?disturb",RegexOptions.IgnoreCase)||
                            Regex.IsMatch((x.Current.Name??"").Trim(),@"^(?:消息免打扰|免打扰|已静音|muted|do not disturb)$",RegexOptions.IgnoreCase));
                        results.Add(new Preview{Sender=lines[senderIndex],Body=String.Join(" ",lines.Where((n,i)=>i!=senderIndex)),Row=row,
                            ThisMinute=current,NumberedBadge=numbered,Muted=muted});
                    }
                }
            }catch(ElementNotAvailableException){}catch(COMException){}catch(InvalidOperationException){}
            if(wx&&visual&&(!windowList||results.Count==0)){
                try{
                    bool readable;
                    results.AddRange(WeChatVisualPreview.Read(h,out readable));
                    foundList|=readable;
                }catch(Exception){}
            }
            return true;
        },IntPtr.Zero);
        available=foundList;
        return results;
    }
    internal static async Task<bool> OpenConversation(string app,string sender){
        if(String.IsNullOrWhiteSpace(sender))return false;
        return await Task.Run(()=>{
            var exact=Conversations(app,false).Where(v=>v.Sender==sender).ToArray();
            if(exact.Length>1)return false;
            if(exact.Length==1&&Invoke(exact[0].Row))return true;
            var h=MainWindow(Processes(app),app,true);if(h==IntPtr.Zero)return false;
            var root=AutomationElement.FromHandle(h);
            // Restrict selection to one exact, accessible conversation in a chat list.
            var lists=root.FindAll(TreeScope.Descendants,new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.List));
            var hits=new List<AutomationElement>();
            foreach(AutomationElement list in lists){
                var label=(list.Current.Name+" "+list.Current.ClassName).ToLowerInvariant();
                if(!Regex.IsMatch(label,"会话|聊天|conversation|session|recent-contact"))continue;
                foreach(AutomationElement item in list.FindAll(TreeScope.Descendants,new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.ListItem))){
                    if(item.Current.Name==sender||item.FindFirst(TreeScope.Descendants,new AndCondition(
                        new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Text),
                        new PropertyCondition(AutomationElement.NameProperty,sender)))!=null)hits.Add(item);
                }
            }
            if(hits.Count!=1)return false;
            if(Invoke(hits[0]))return true;
            object p;if(!hits[0].TryGetCurrentPattern(SelectionItemPattern.Pattern,out p))return false;
            ((SelectionItemPattern)p).Select();return true;
        });
    }
    internal enum Result { Absent, Opened, InTray }
    internal static bool ChatList(IntPtr h){
        try{
            var root=AutomationElement.FromHandle(h);
            var nav=new OrCondition(new PropertyCondition(AutomationElement.NameProperty,"联系人"),
                new PropertyCondition(AutomationElement.NameProperty,"Contacts"));
            return root.FindFirst(TreeScope.Descendants,new AndCondition(nav,
                new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Button)))!=null;
        }catch(ElementNotAvailableException){return false;}catch(COMException){return false;}
    }
    static void FocusQq(IntPtr h){
        if(Desktop.IsIconic(h))Desktop.ShowWindowAsync(h,9);
        Desktop.SetForegroundWindow(h);
    }
    internal static int OpenQq(){
        try{
            var owners=Processes("QQ");if(owners.Count==0)return (int)Result.Absent;
            var h=MainWindow(owners,"QQ",true,ChatList);
            if(h!=IntPtr.Zero){FocusQq(h);return (int)Result.Opened;}
            if(QqTray.Open(owners)){
                for(int i=0;i<15;i++){
                    System.Threading.Thread.Sleep(55);
                    h=MainWindow(owners,"QQ",true,ChatList);
                    if(h!=IntPtr.Zero){FocusQq(h);return (int)Result.Opened;}
                }
            }
            h=MainWindow(owners,"QQ",true);
            if(h!=IntPtr.Zero){FocusQq(h);return (int)Result.Opened;}
        }catch(Exception){}
        return (int)Result.InTray;
    }
    internal static async Task<Result> Reopen(string app){
        if(app=="QQ"){
            using(var process=Process.Start(new ProcessStartInfo(typeof(ChatActivation).Assembly.Location,"--open-existing-qq"){UseShellExecute=false,CreateNoWindow=true})){
                for(int i=0;i<60&&!process.HasExited;i++)await Task.Delay(60);
                if(!process.HasExited){try{process.Kill();}catch(InvalidOperationException){}return Result.InTray;}
                return process.ExitCode==0?Result.Absent:process.ExitCode==1?Result.Opened:Result.InTray;
            }
        }
        return await Task.Run(async ()=>{
            var ids=Processes(app);if(ids.Count==0)return Result.Absent;
            var h=WeChatMain();
            if(h!=IntPtr.Zero&&Desktop.IsWindowVisible(h)){
                if(Desktop.IsIconic(h))Desktop.ShowWindowAsync(h,9);
                Desktop.SetForegroundWindow(h);return Result.Opened;
            }
            string handler=Dock.AssociatedExecutable("weixin");
            if(IsWeChatTarget(handler,null)&&ids.Any(pid=>String.Equals(handler,WindowIdentity.Executable(IntPtr.Zero,pid),StringComparison.OrdinalIgnoreCase))&&WakeWeChat(handler)){
                for(int i=0;i<40;i++){
                    await Task.Delay(75);
                    h=WeChatMain();
                    if(h!=IntPtr.Zero&&Desktop.IsWindowVisible(h)){
                        if(Desktop.IsIconic(h))Desktop.ShowWindowAsync(h,9);
                        Desktop.SetForegroundWindow(h);return Result.Opened;
                    }
                }
            }
            bool openedTray=false;
            try{
                bool invoked=TrayAction(app);
                if(!invoked&&!ShellBars.TrayVisible()){
                    openedTray=ShellBars.SetNativeTray(true);
                    for(int i=0;i<12&&openedTray&&!invoked;i++){await Task.Delay(75);invoked=TrayAction(app);}
                }
                if(invoked){
                    for(int i=0;i<12;i++){await Task.Delay(75);if(MainWindow(ids,app,true)!=IntPtr.Zero)return Result.Opened;}
                }
            }catch(ElementNotAvailableException){}catch(InvalidOperationException){}catch(COMException){}
            finally{if(openedTray&&ShellBars.TrayVisible())ShellBars.SetNativeTray(false);}
            return Result.InTray;
        });
    }
}
