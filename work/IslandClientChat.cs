using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Automation;

// Only talk to explicitly recognised desktop chat controls. Never synthesize
// global keys, activate a window, fetch account storage or fall back to another
// service. Some versions expose only the tray, or a read-only editor.
internal static partial class IslandClientChat {
    internal sealed class App {
        internal readonly string Id,Name;
        internal readonly string[] Images,Publishers;
        internal App(string id,string name,string images="",string publishers=""){
            Id=id;Name=name;Images=images.Split('|');Publishers=publishers.Split('|');
        }
        internal bool Matches(string image,string signer){
            return !String.IsNullOrEmpty(image)&&!String.IsNullOrEmpty(signer)&&
                Images.Contains(image,StringComparer.OrdinalIgnoreCase)&&Publishers.Contains(signer,StringComparer.OrdinalIgnoreCase);
        }
    }
    internal static readonly App[] Services={
        new App("qwen","千问","qianwen.exe|Qwen.exe","ALIBABA (CHINA) NETWORK TECHNOLOGY CO.,LTD.|Alibaba (China) Co., Ltd."),
        new App("doubao","豆包","Doubao.exe","北京春田知韵科技有限公司|Beijing Chuntian Zhiyun Technology Co., Ltd."),
        new App("dsh","DeepSeek Harness"),
        new App("gemini","Gemini","Gemini.exe|GeminiApp.exe","Google LLC"),
        new App("copilot","Copilot","copilotapp.exe|copilotapphost.exe|Copilot.exe","Microsoft Corporation"),
        new App("claude","Claude","Claude.exe","Anthropic, PBC|Anthropic PBC"),
        new App("kimi","Kimi","Kimi.exe","北京月之暗面科技有限公司|Moonshot AI"),
        new App("minimax","MiniMax","MiniMax.exe|MiniMax Agent.exe","上海稀宇科技有限公司|MiniMax AI"),
        new App("deepseek","DeepSeek","DeepSeek.exe","杭州深度求索人工智能基础技术研究有限公司"),
        new App("yuanbao","腾讯元宝","Yuanbao.exe","Tencent Technology (Shenzhen) Company Limited|深圳市腾讯计算机系统有限公司"),
        new App("wenxin","文心一言","Wenxin.exe|Wenxiaoyan.exe","Beijing Baidu Netcom Science Technology Co., Ltd.")
    };
    internal static App ById(string id){return Services.FirstOrDefault(x=>x.Id==id);}
    internal static App Service(string source){
        if(source==null||!(source.StartsWith("app:",StringComparison.Ordinal)||source.StartsWith("web:",StringComparison.Ordinal)))return null;
        return ById(source.Substring(4));
    }
    internal static bool Web(string source){return source!=null&&source.StartsWith("web:",StringComparison.Ordinal);}

    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct FileInfoTrust {
        public int Size; [MarshalAs(UnmanagedType.LPWStr)] public string File;
        public IntPtr Handle,Subject;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct TrustData {
        public int Size;public IntPtr Policy,SIP;
        public uint UI,Revocation,Union;public IntPtr File;
        public uint State;public IntPtr StateData,Url;public uint Flags,Context;
        public IntPtr Signature;
    }
    [DllImport("wintrust.dll",ExactSpelling=true)] static extern int WinVerifyTrust(IntPtr hwnd,ref Guid action,ref TrustData data);
    static string Publisher(string path){
        var file=new FileInfoTrust{File=path,Size=Marshal.SizeOf(typeof(FileInfoTrust))};
        var p=Marshal.AllocHGlobal(file.Size);
        try{
            Marshal.StructureToPtr(file,p,false);
            try{
                var policy=new Guid("00AAC56B-CD44-11D0-8CC2-00C04FC295EE");
                var data=new TrustData{Size=Marshal.SizeOf(typeof(TrustData)),UI=2,Union=1,File=p,Flags=0x1000};
                if(WinVerifyTrust(new IntPtr(-1),ref policy,ref data)!=0)return null;
                using(var cert=X509Certificate.CreateFromSignedFile(path))
                using(var signer=new X509Certificate2(cert))return signer.GetNameInfo(X509NameType.SimpleName,false);
            }finally{Marshal.DestroyStructure(p,typeof(FileInfoTrust));}
        }catch(Exception){return null;}
        finally{Marshal.FreeHGlobal(p);}
    }
    sealed class Target {
        internal IntPtr Hwnd;
        internal int Pid;
        internal long Created;
        internal App Client;
        internal bool Valid(){
            int pid;
            return Desktop.GetWindowThreadProcessId(Hwnd,out pid)!=0&&pid==Pid&&Created!=0&&WindowIdentity.CreationTime(pid)==Created;
        }
    }
    static List<Target> Windows(App[] candidates){
        var result=new List<Target>();
        var paths=new Dictionary<int,string>();
        var publishers=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        Desktop.EnumWindows((w,state)=>{
            try{
                int pid;
                if(Desktop.GetWindowThreadProcessId(w,out pid)==0||pid==0)return true;
                Desktop.Rect r;
                if(!Desktop.GetWindowRect(w,out r)||!Desktop.IsIconic(w)&&(r.Right-r.Left<280||r.Bottom-r.Top<220))return true;
                string path;
                if(!paths.TryGetValue(pid,out path))paths[pid]=path=WindowIdentity.Executable(w,pid);
                if(String.IsNullOrEmpty(path))return true;
                string image=Path.GetFileName(path);
                var match=candidates.FirstOrDefault(a=>a.Images.Contains(image,StringComparer.OrdinalIgnoreCase));
                if(match==null)return true;
                string publisher;
                if(!publishers.TryGetValue(path,out publisher))publishers[path]=publisher=Publisher(path);
                if(!match.Matches(image,publisher))return true;
                result.Add(new Target{Hwnd=w,Pid=pid,Created=WindowIdentity.CreationTime(pid),Client=match});
            }catch(Exception){}
            return true;
        },IntPtr.Zero);
        return result;
    }

    static readonly string[] SignIn={"登录","登 录","立即登录","点击登录","登录/注册","登录或注册","登录账号","去登录","Log in","Sign in","Login","Sign in to continue"};
    static readonly string[] NewChat={"新对话","发起新对话","开启新对话","新建对话","新建聊天","新建会话","新聊天","New chat","New conversation","Start new chat"};
    static readonly string[] Send={"发送","发送消息","提交问题","发送问题","发送提示","发送提示词","Send","Send message","Send prompt","Submit prompt"};
    static readonly string[] Stop={"停止生成","停止回答","停止输出","停止响应","Stop generating","Stop response","Stop responding"};
    static readonly string[] End={"复制","复制回答","复制内容","复制回复","赞","有用","重新生成","Copy","Copy response","Copy message","Good response","Regenerate"};
    static readonly Regex Composer=new Regex(@"chat[-_]?input|message[-_]?input|prompt[-_]?input|composer|发消息|输入问题|输入消息|请输入|问问|给.+发消息|有什么.*帮|和.+对话|ask (anything|copilot|gemini|claude)|message (copilot|claude)|type a message|send a message|enter a prompt",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    static bool Is(string label,string[] names){
        label=(label??"").Trim();
        return names.Any(n=>String.Equals(label,n,StringComparison.OrdinalIgnoreCase)||
            label.StartsWith(n+" (",StringComparison.OrdinalIgnoreCase)||label.StartsWith(n+"（",StringComparison.OrdinalIgnoreCase));
    }
    internal static string Classify(bool login,bool draft,bool generating,int editors,int sends,int fresh){
        if(login)return "login";
        if(draft)return "draft";
        if(generating)return "busy";
        if(editors!=1||fresh!=1||sends>1)return "limited";
        return sends==1?"ready":"check";
    }
    sealed class Form {
        internal Target Owner;
        internal AutomationElement Edit,ComposerRoot;
        internal bool HasExtras;
        internal IProgress<string> Progress {get;set;}
        internal ValuePattern Value;
        internal List<AutomationElement> Fresh=new List<AutomationElement>(),Submit=new List<AutomationElement>();
        internal bool Login,Generating,Draft;
        internal DoubaoView View;
        internal int Editors;
        internal string ClassifyWindow(bool checkDraft){
            return Classify(Login,Draft||checkDraft&&Value!=null&&!String.IsNullOrEmpty(Value.Current.Value),Generating,Editors,Submit.Count,
                Owner.Client.Id=="doubao"?(View!=null?1:0):Fresh.Count);
        }
        internal string Status{
            get{return ClassifyWindow(true);}
        }
    }
    static void Guard(Target owner,CancellationToken token){
        token.ThrowIfCancellationRequested();
        if(!owner.Valid())throw new InvalidOperationException("客户端窗口已更换，请重新检测。");
    }
    static Condition TypeIs(ControlType t){return new PropertyCondition(AutomationElement.ControlTypeProperty,t);}
    static Form Inspect(Target target,CancellationToken token){
        Guard(target,token);
        var root=AutomationElement.FromHandle(target.Hwnd);
        var f=new Form{Owner=target};
        if(root==null||root.Current.ProcessId!=target.Pid)return f;
        bool rich=target.Client.Id=="doubao";
        if(rich){DoubaoControls(f,root,token);return f;}
        var filter=new OrCondition(TypeIs(ControlType.Button),TypeIs(ControlType.Hyperlink),TypeIs(ControlType.Edit));
        var request=new CacheRequest{TreeFilter=Automation.RawViewCondition};
        foreach(var key in new[]{AutomationElement.ControlTypeProperty,AutomationElement.NameProperty,AutomationElement.IsPasswordProperty,
            AutomationElement.AutomationIdProperty,AutomationElement.ClassNameProperty,AutomationElement.IsEnabledProperty})request.Add(key);
        using(request.Activate()){
            var controls=root.FindAll(TreeScope.Descendants,filter);
            if(controls.Count>650)return f;
            foreach(AutomationElement el in controls){
                var c=el.Cached;
                if(c.IsPassword)continue;
                if(c.ControlType==ControlType.Edit){
                    if(!c.IsEnabled||!Composer.IsMatch(c.AutomationId+" "+c.ClassName+" "+c.Name)||
                       Regex.IsMatch(c.Name??"","搜索|search",RegexOptions.IgnoreCase))continue;
                    object value;
                    if(!el.TryGetCurrentPattern(ValuePattern.Pattern,out value)||((ValuePattern)value).Current.IsReadOnly)continue;
                    f.Edit=el;f.Value=(ValuePattern)value;f.Editors++;
                }else if(c.IsEnabled&&Is(c.Name,SignIn))f.Login=true;
                else if(c.IsEnabled&&Is(c.Name,NewChat))f.Fresh.Add(el);
                else if(c.IsEnabled&&Is(c.Name,Stop))f.Generating=true;
                else if(Is(c.Name,Send))f.Submit.Add(el);
            }
        }
        return f;
    }
    static bool Capable(string state){return state=="ready"||state=="check";}
    static Form Resolve(IEnumerable<Target> windows,CancellationToken token,out string state,bool checkDraft=true){
        Form chosen=null;state="closed";
        foreach(var target in windows.Take(6)){
            token.ThrowIfCancellationRequested();
            Form f;string status;
            try{f=Inspect(target,token);status=f.ClassifyWindow(checkDraft);}catch(OperationCanceledException){throw;}catch(Exception){continue;}
            if(Capable(status)||target.Client.Id=="doubao"&&status=="draft"&&f.View!=null){
                if(chosen!=null){state="multiple";return null;}
                chosen=f;
            }else if(state=="closed"||state=="limited"||status=="login")state=status;
        }
        if(chosen!=null)state=chosen.ClassifyWindow(checkDraft);
        return chosen;
    }

    // One bounded worker even if an accessibility provider is not responding.
    static readonly SemaphoreSlim lane=new SemaphoreSlim(1,1);
    static async Task<T> Work<T>(Func<CancellationToken,T> job,CancellationToken token,int timeout){
        if(!lane.Wait(0))throw new InvalidOperationException("正在检查客户端，请稍后重试。");
        var deadline=CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(timeout);
        var cancel=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var signal=deadline.Token.Register(()=>cancel.TrySetResult(true));
        var work=Task.Run(()=>{try{return job(deadline.Token);}finally{lane.Release();}});
        try{
            if(await Task.WhenAny(work,cancel.Task).ConfigureAwait(false)!=work){
                token.ThrowIfCancellationRequested();
                throw new InvalidOperationException("客户端响应超时，请查看应用内的对话。");
            }
            return await work.ConfigureAwait(false);
        }finally{
            signal.Dispose();
            if(work.IsCompleted)deadline.Dispose();
            else ObserveWorker(work,deadline);
        }
    }
    static async void ObserveWorker(Task worker,CancellationTokenSource deadline){
        try{await worker.ConfigureAwait(false);}catch(Exception){}finally{deadline.Dispose();}
    }
    internal static async Task<Dictionary<string,string>> Probe(App[] candidates){
        var states=new Dictionary<string,string>();
        if(candidates.Length>0)try{
            await Work(token=>{
                var windows=Windows(candidates);
                foreach(var app in candidates){
                    string status;
                    Resolve(windows.Where(w=>w.Client==app),token,out status,false);
                    lock(states)states[app.Id]=status;
                }
                return true;
            },CancellationToken.None,10000).ConfigureAwait(false);
        }catch(Exception){}
        lock(states)return new Dictionary<string,string>(states);
    }

    static string Normal(string text){return Regex.Replace(text??"",@"\s+"," ").Trim();}
    internal sealed class Stream {
        readonly string prompt;
        readonly List<string> lines=new List<string>();
        internal bool Seen,Complete,Running;
        internal Stream(string question){prompt=Normal(question);}
        internal void Add(bool button,string text){
            if(button){
                if(Is(text,Stop))Running=true;
                if(Seen&&lines.Count>0&&Is(text,End))Complete=true;
                return;
            }
            if(Complete||String.IsNullOrWhiteSpace(text))return;
            if(Normal(text)==prompt){Seen=true;lines.Clear();return;}
            if(!Seen||Is(text,Stop)||Is(text,End))return;
            if(lines.Count==0||lines[lines.Count-1]!=text)lines.Add(text);
        }
        internal string Answer{get{return Seen&&Complete&&!Running?String.Join("\n",lines).Trim():null;}}
    }
    // Collect only control identities before submission. Existing text such as
    // sidebar history must not be treated as a new answer in a generic client.
    static readonly Condition Messages=new OrCondition(TypeIs(ControlType.Text),TypeIs(ControlType.Button));
    static HashSet<string> PriorControls(Target w){
        var root=AutomationElement.FromHandle(w.Hwnd);
        var ids=new HashSet<string>();
        var request=new CacheRequest();
        request.Add(AutomationElement.RuntimeIdProperty);
        using(request.Activate()){
            var parts=root.FindAll(TreeScope.Descendants,Messages);
            if(parts.Count>3000)throw new InvalidOperationException("无法可靠定位对话，请新建空白对话。");
            foreach(AutomationElement part in parts)ids.Add(ControlKey(part));
        }
        return ids;
    }
    static string ControlKey(AutomationElement el){
        return String.Join(".",(int[])el.GetCachedPropertyValue(AutomationElement.RuntimeIdProperty));
    }
    static string Reply(Target target,string prompt,DoubaoView before,HashSet<string> prior,CancellationToken token){
        Guard(target,token);
        var page=AutomationElement.FromHandle(target.Hwnd);
        if(before!=null)return DoubaoReply(page,before,prompt);
        var stream=new Stream(prompt);
        var request=new CacheRequest();
        request.Add(AutomationElement.NameProperty);request.Add(AutomationElement.ControlTypeProperty);request.Add(AutomationElement.RuntimeIdProperty);
        using(request.Activate()){
            var parts=page.FindAll(TreeScope.Descendants,Messages);
            if(parts.Count>3000)throw new InvalidOperationException("无法可靠定位这次回答，请在应用内查看。");
            foreach(AutomationElement part in parts){
                bool button=part.Cached.ControlType==ControlType.Button;
                if(!prior.Contains(ControlKey(part))||button&&Is(part.Cached.Name,Stop))
                    stream.Add(button,part.Cached.Name);
            }
        }
        return stream.Answer;
    }
    static void Invoke(AutomationElement button,Target target,CancellationToken token){
        object action;
        if(!button.Current.IsEnabled||!button.TryGetCurrentPattern(InvokePattern.Pattern,out action))
            throw new InvalidOperationException("客户端暂未提供可用的按钮，请在应用内检查。");
        Guard(target,token);
        ((InvokePattern)action).Invoke();
    }
    static void Pause(CancellationToken token,int ms){
        if(token.WaitHandle.WaitOne(ms))token.ThrowIfCancellationRequested();
    }
    internal static Task<string> Ask(App app,string prompt,CancellationToken token,IProgress<string> progress=null){
        if(app.Id=="doubao")throw new InvalidOperationException("请在灵动岛中连接豆包网页账号。");
        return Work(stop=>{
            try{
                var targets=Windows(new[]{app});
                string state;
                var f=Resolve(targets,stop,out state);
                if(f==null)throw new InvalidOperationException(Hint(state));
                var w=f.Owner;
                if(!Capable(f.Status))throw new InvalidOperationException("应用状态有变，已停止。");
                Invoke(f.Fresh[0],w,stop);
                Form fresh=null;
                for(int i=0;i<12;i++){
                    Pause(stop,180);
                    var next=Inspect(w,stop);
                    if(next.Status=="login")throw new InvalidOperationException(Hint("login"));
                    if(Capable(next.Status)&&!HasReplyButtons(w)){fresh=next;break;}
                }
                if(fresh==null)throw new InvalidOperationException("无法确认对话状态，未发送。请打开空白新对话再试。");
                var prior=PriorControls(w);
                Guard(w,stop);
                if(!String.IsNullOrEmpty(fresh.Value.Current.Value))throw new InvalidOperationException(Hint("draft"));
                fresh.Value.SetValue(prompt);
                bool sent=false;
                for(int i=0;i<12;i++){
                    Pause(stop,125);
                    var current=Inspect(w,stop);
                    if(current.Login||current.Generating||current.Editors!=1||!Automation.Compare(fresh.Edit,current.Edit))break;
                    if(current.Submit.Count!=1||!current.Submit[0].Current.IsEnabled)continue;
                    if(!DraftMatches(current,prompt))break;
                    Invoke(current.Submit[0],w,stop);sent=true;break;
                }
                if(!sent)throw new InvalidOperationException("客户端没有确认输入，请检查应用内草稿。不会自动重发。");
                string previous=null;int stable=0;
                for(int i=0;i<180;i++){
                    Pause(stop,620);
                    var value=Reply(w,prompt,null,prior,stop);
                    if(!String.IsNullOrWhiteSpace(value)&&value==previous){
                        if(++stable==2)return value;
                    }else stable=0;
                    previous=value;
                }
                throw new InvalidOperationException("未收到可确认的新回答，请在应用中查看。");
            }catch(InvalidOperationException){throw;}
             catch(OperationCanceledException){throw;}
             catch(Exception){throw new InvalidOperationException("客户端窗口已变化，请在应用内确认对话状态。");}
        },token,135000);
    }
    static bool HasReplyButtons(Target w){
        var root=AutomationElement.FromHandle(w.Hwnd);
        foreach(AutomationElement item in root.FindAll(TreeScope.Descendants,TypeIs(ControlType.Button)))
            if(Is(item.Current.Name,End))return true;
        return false;
    }
    internal static string Hint(string state){
        switch(state){
            case "login":return "请打开应用并登录，再回到助手刷新。";
            case "closed":return "请打开客户端并停在新对话页，再点刷新。";
            case "draft":return "客户端有未发送的草稿，请先处理草稿。";
            case "multiple":return "检测到多个对话窗口，请只保留一个再刷新。";
            case "busy":return "应用正在回答，请稍后重试。";
            default:return "当前窗口没有可用的对话控件，可改用独立网页账号。";
        }
    }
}
