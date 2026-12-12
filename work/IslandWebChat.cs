using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

// Use a separate, user-approved WebView2 profile per service. Never attach to a
// browser/client, handle login data, or run page scripts in the sign-in window.
internal sealed class IslandWebChat : IDisposable {
    sealed class Problem : InvalidOperationException { internal Problem(string text):base(text){} }
    const string SignIn="请点击「账号登录」，在专用网页完成登录并允许问答。";
    const string WebError="网页服务暂不可用，请检查网络、WebView2 运行时或账号登录。";
    const string PageChanged="网页已变化，无法确认本次回答。请在账号登录页检查会话，避免重复发送。";
    const string Busy="请先结束当前网页问答，再打开账号登录。";
    public void Dispose(){
        disposed=true;
        if(active!=null)active.Cancel();
        if(login!=null)login.Close();
        Changed=null;
    }
    internal event Action Changed;
    bool disposed;
    SignInWindow login;
    internal string LoginId { get { return login==null?null:login.Id; } }
    CancellationTokenSource active;
    internal static string Site(string id){
        switch(id){
            case "qwen":return "https://www.qianwen.com/";
            case "doubao":return "https://www.doubao.com/chat/";
            case "deepseek":return "https://chat.deepseek.com/";
            case "gemini":return "https://gemini.google.com/app";
            case "copilot":return "https://copilot.microsoft.com/";
            case "claude":return "https://claude.ai/new";
            case "kimi":return "https://www.kimi.com/";
            case "minimax":return "https://agent.minimax.cn/";
            case "yuanbao":return "https://yuanbao.tencent.com/";
            case "wenxin":return "https://wenxin.baidu.com/";
            default:return null;
        }
    }
    static string Host(string address){
        Uri uri;
        if(!Uri.TryCreate(address,UriKind.Absolute,out uri)||uri.Scheme!=Uri.UriSchemeHttps||
            !uri.IsDefaultPort||uri.UserInfo.Length!=0||uri.HostNameType!=UriHostNameType.Dns)return null;
        return uri.IdnHost.ToLowerInvariant();
    }
    internal static string ServiceOrigin(string id,string address){
        string host=Host(address);
        if(host==null||Site(id)==null)return null;
        if(host==Host(Site(id))||id=="copilot"&&host=="copilot.com"||id=="qwen"&&host=="qianwen.com"||
            id=="doubao"&&host=="doubao.com"||id=="kimi"&&host=="kimi.com"||
            id=="wenxin"&&host=="yiyan.baidu.com")return "https://"+host;
        return null;
    }
    // Permit only official identity redirects in the visible, manual window.
    // No use of the user's browser profile or system single sign-on.
    static bool AllowedLogin(string id,string address){
        if(ServiceOrigin(id,address)!=null)return true;
        string host=Host(address);
        switch(id){
            case "qwen":return host=="login.taobao.com"||host=="passport.alibaba.com"||host=="passport.aliyun.com"||host=="login.qianwen.com";
            case "doubao":return host=="passport.doubao.com"||host=="passport.bytedance.com"||host=="sso.douyin.com";
            case "deepseek":return host=="login.deepseek.com";
            case "gemini":return host=="accounts.google.com"||host=="consent.google.com";
            case "copilot":return host=="login.microsoftonline.com"||host=="login.live.com"||host=="account.live.com"||host=="account.microsoft.com"||host=="login.microsoft.com";
            case "claude":return host=="auth.claude.ai"||host=="auth.anthropic.com";
            case "kimi":return host=="login.kimi.com";
            case "minimax":return host=="www.minimax.cn";
            case "yuanbao":return host=="open.weixin.qq.com"||host=="graph.qq.com";
            case "wenxin":return host=="passport.baidu.com";
            default:return false;
        }
    }
    static string Folder(string id){
        if(Site(id)==null)throw new Problem("暂不支持此网页服务。");
#if CHINO_WEB_TEST
        return Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"MockProfiles",id);
#else
        var local=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if(!Path.IsPathRooted(local))throw new Problem("无法访问本地应用数据目录。");
        return Path.Combine(local,"LumaDock","AssistantWeb",id);
#endif
    }
    static string Permit(string id){return Path.Combine(Folder(id),"allow-chat.v1");}
    internal static bool Connected(string id){
        try{return Site(id)!=null&&File.Exists(Permit(id))&&File.ReadAllText(Permit(id))==Site(id);}
        catch{return false;}
    }
    static Task<CoreWebView2Environment> EnvironmentFor(string id){
        return CoreWebView2Environment.CreateAsync(null,Path.Combine(Folder(id),"Profile"));
    }
    static void Restrict(CoreWebView2 page){
        var prefs=page.Settings;
        prefs.AreHostObjectsAllowed=false;prefs.IsWebMessageEnabled=false;
        prefs.AreDefaultScriptDialogsEnabled=false;prefs.AreDevToolsEnabled=false;
        prefs.AreBrowserAcceleratorKeysEnabled=false;prefs.AreDefaultContextMenusEnabled=false;
        prefs.IsPasswordAutosaveEnabled=false;prefs.IsGeneralAutofillEnabled=false;
        page.PermissionRequested+=(s,e)=>{e.State=CoreWebView2PermissionState.Deny;};
        page.LaunchingExternalUriScheme+=(s,e)=>e.Cancel=true;
        page.DownloadStarting+=(s,e)=>{e.Cancel=true;e.Handled=true;};
        page.ClientCertificateRequested+=(s,e)=>{e.Cancel=true;e.Handled=true;};
        page.BasicAuthenticationRequested+=(s,e)=>e.Cancel=true;
        page.ServerCertificateErrorDetected+=(s,e)=>e.Action=CoreWebView2ServerCertificateErrorAction.Cancel;
    }
    internal void Show(string id){
        if(disposed||Site(id)==null)throw new Problem("暂不支持此网页服务。");
        if(active!=null)throw new Problem(Busy);
        try{
            if(login!=null&&login.Id!=id)login.Close();
            if(login==null){
                var dialog=new SignInWindow(id,()=>{if(Changed!=null)Changed();});
                login=dialog;
                dialog.Closed+=delegate{if(login==dialog)login=null;};
#if CHINO_WEB_TEST
                dialog.ShowActivated=false;dialog.ShowInTaskbar=false;
                dialog.WindowStartupLocation=WindowStartupLocation.Manual;
                dialog.Left=-30000;dialog.Top=-30000;
#endif
                dialog.Show();
            }
#if !CHINO_WEB_TEST
            if(login!=null){
                if(login.WindowState==WindowState.Minimized)login.WindowState=WindowState.Normal;
                login.Activate();
            }
#endif
        }catch(Exception){login=null;throw new Problem(WebError);}
    }
    sealed class SignInWindow:Window {
        internal readonly string Id;
        readonly Action changed;
        readonly WebView2 view=new WebView2();
        readonly TextBlock origin=new TextBlock{FontWeight=FontWeights.SemiBold,FontSize=15,Foreground=Brushes.White,VerticalAlignment=VerticalAlignment.Center};
        readonly TextBlock hint=new TextBlock{TextWrapping=TextWrapping.Wrap,Foreground=Brushes.Gainsboro,FontSize=13};
        readonly Button connect,clear,home;
        bool closed,loaded,clearing;
        const string Guide="此网页登录独立于桌面客户端。请在官网完成登录，回到聊天页后点「允许问答」。仅在你提问时新建网页会话。";
        static Button ActionButton(string text,Action action,bool primary=false){
            var fill=primary?Color.FromRgb(95,66,170):Color.FromRgb(50,50,63);
            var edge=new FrameworkElementFactory(typeof(Border));
            edge.SetValue(Border.BackgroundProperty,new TemplateBindingExtension(Control.BackgroundProperty));
            edge.SetValue(Border.CornerRadiusProperty,new CornerRadius(11));
            edge.SetValue(Border.PaddingProperty,new Thickness(15,9,15,9));
            edge.AppendChild(new FrameworkElementFactory(typeof(ContentPresenter)));
            var b=new Button{Content=text,Background=new SolidColorBrush(fill),Foreground=Brushes.White,
                Margin=new Thickness(7,0,0,0),Template=new ControlTemplate(typeof(Button)){VisualTree=edge}};
            b.IsEnabledChanged+=delegate{b.Opacity=b.IsEnabled?1:.55;};
            b.Click+=delegate{action();};b.IsEnabled=false;
            return b;
        }
        internal SignInWindow(string id,Action callback){
            Id=id;changed=callback;Title="AI 助手  ·  账号登录";
            Width=Math.Min(1040,SystemParameters.WorkArea.Width);
            Height=Math.Min(790,SystemParameters.WorkArea.Height);
            MinWidth=Math.Min(640,Width);MinHeight=Math.Min(410,Height);
            WindowStartupLocation=WindowStartupLocation.CenterScreen;
            Background=new SolidColorBrush(Color.FromRgb(18,18,28));
            var bar=new DockPanel{Margin=new Thickness(18,12,18,8)};
            connect=ActionButton("允许问答",Allow,true);clear=ActionButton("清除登录",Clear);
            home=ActionButton("返回官网",()=>Navigate(Site(Id)));
            foreach(var b in new[]{connect,clear,home}){
                DockPanel.SetDock(b,System.Windows.Controls.Dock.Right);bar.Children.Add(b);
            }
            origin.Text=Host(Site(Id));bar.Children.Add(origin);
            hint.Margin=new Thickness(18,0,18,12);hint.Text="正在打开专用网页…";
            var panel=new DockPanel();
            DockPanel.SetDock(bar,System.Windows.Controls.Dock.Top);DockPanel.SetDock(hint,System.Windows.Controls.Dock.Top);
            panel.Children.Add(bar);panel.Children.Add(hint);panel.Children.Add(view);Content=panel;
            Loaded+=Start;
            Closed+=delegate{closed=true;view.Dispose();};
        }
        void Navigate(string url){
            if(closed||clearing)return;
            try{view.CoreWebView2.Navigate(url);}catch{hint.Text=WebError;}
        }
        async void Start(object sender,RoutedEventArgs args){
            Loaded-=Start;
            try{
                var env=await EnvironmentFor(Id);
                if(closed)return;
                await view.EnsureCoreWebView2Async(env);
                if(closed)return;
                var page=view.CoreWebView2;
                Restrict(page);
#if CHINO_WEB_TEST
                TestPage(page);
#endif
                page.NavigationStarting+=(s,e)=>{
                    if(closed||clearing&&e.Uri!="about:blank"||!clearing&&!AllowedLogin(Id,e.Uri)){
                        e.Cancel=true;hint.Text="无法打开此外部链接。请在官网内登录，或改用其他接入方式。";return;
                    }
                    loaded=false;connect.IsEnabled=false;origin.Text=Host(e.Uri)??"清除登录";
                };
                page.NavigationCompleted+=(s,e)=>{
                    if(closed||clearing)return;
                    origin.Text=Host(page.Source)??"网页不可用";
                    loaded=e.IsSuccess;
                    connect.IsEnabled=loaded&&ServiceOrigin(Id,page.Source)!=null;
                    hint.Text=!loaded?"网页加载失败，请检查网络后点「返回官网」。":Id=="doubao"?
                        "请登录豆包，回到空白对话后点「允许问答」。以后在灵动岛点发送会提交问题及最近四轮岛内对话，豆包可能保存会话。":Guide;
                };
                page.NewWindowRequested+=(s,e)=>{
                    e.Handled=true;
                    if(closed||clearing)return;
                    var address=e.Uri;
                    if(e.IsUserInitiated&&AllowedLogin(Id,address))
                        Dispatcher.BeginInvoke(new Action(()=>Navigate(address)));
                    else hint.Text="此登录方式需要弹出窗口。请尝试官网提供的其他方式。";
                };
                home.IsEnabled=clear.IsEnabled=true;
                Navigate(Site(Id));
            }catch{if(!closed)hint.Text=WebError;}
        }
        void Allow(){
            if(closed||clearing||!loaded)return;
            try{
                if(ServiceOrigin(Id,view.CoreWebView2.Source)==null)return;
                File.WriteAllText(Permit(Id),Site(Id));changed();Close();
            }
            catch{hint.Text="无法保存授权，请检查应用数据目录。";}
        }
        async void Clear(){
            if(closed||clearing)return;
            if((string)clear.Content!="确认清除"){
                clear.Content="确认清除";hint.Text="再次点击将移除这个站点的专用登录状态，不影响浏览器和桌面客户端。";return;
            }
            clearing=true;connect.IsEnabled=home.IsEnabled=clear.IsEnabled=false;
            hint.Text="正在清除本机登录数据…";
            try{
                File.Delete(Permit(Id));changed();
                var page=view.CoreWebView2;
                var blank=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                page.NavigationCompleted+=(s,e)=>{if(!closed&&page.Source=="about:blank")blank.TrySetResult(e.IsSuccess);};
                page.Stop();page.Navigate("about:blank");
                if(await Task.WhenAny(blank.Task,Task.Delay(7500))!=blank.Task||closed||!blank.Task.Result)throw new IOException();
                await page.Profile.ClearBrowsingDataAsync();
                if(!closed)Close();
            }catch{
                if(!closed){
                    hint.Text="清除未完成，请再次清除登录。";clearing=false;clear.IsEnabled=home.IsEnabled=true;
                }
            }
        }
    }

    [DataContract] sealed class Command {
        [DataMember] public string id,action,origin,nonce;
        [DataMember(EmitDefaultValue=false)] public string prompt;
    }
    [DataContract] internal sealed class Reply {
        [DataMember] public string state {get;set;}
        [DataMember] public string text {get;set;}
        [DataMember] public bool? generating {get;set;}
    }
    static readonly Lazy<string> PageScript=new Lazy<string>(()=>{
        using(var input=typeof(IslandWebChat).Assembly.GetManifestResourceStream("IslandChatPage.js"))
        using(var file=new StreamReader(input,Encoding.UTF8))return file.ReadToEnd().Trim();
    });
    static string Call(Command command){
        using(var stream=new MemoryStream()){
            new DataContractJsonSerializer(typeof(Command)).WriteObject(stream,command);
            string data=Encoding.UTF8.GetString(stream.ToArray()).Replace("\u2028","\\u2028").Replace("\u2029","\\u2029");
            return PageScript.Value+"\n("+data+")";
        }
    }
    static Reply Parse(string result){
        if(String.IsNullOrEmpty(result)||result.Length>460000)throw new Problem(PageChanged);
        using(var stream=new MemoryStream(Encoding.UTF8.GetBytes(result))){
            var value=new DataContractJsonSerializer(typeof(Reply)).ReadObject(stream) as Reply;
            if(value==null||String.IsNullOrEmpty(value.state))throw new Problem(PageChanged);
            return value;
        }
    }
    static Problem Reject(string state){
        switch(state){
            case "login":return new Problem(SignIn);
            case "busy":return new Problem("此网页有弹窗或仍在生成，请点「账号登录」检查。");
            case "draft":return new Problem("网页保留了草稿或历史消息。请点「账号登录」新建空白对话后重试。");
            case "missing":return new Problem("未找到网页输入框或发送按钮，请在账号登录页检查，或切换接入方式。");
            default:return new Problem(PageChanged);
        }
    }
    // A send is retried only while the helper confirms the control isn't
    // available and no click occurred. Never retry after an ambiguous result.
    internal static async Task<string> Exchange(Func<string,Task<Reply>> action,CancellationToken token){
        var clock=Stopwatch.StartNew();
        for(;;){
            token.ThrowIfCancellationRequested();
            var probe=await action("probe");
            if(probe.state=="ready")break;
            if(clock.ElapsedMilliseconds>16000||probe.state!="missing"&&probe.state!="busy")throw Reject(probe.state);
            await Task.Delay(370,token);
        }
        token.ThrowIfCancellationRequested();
        var draft=await action("fill");
        if(draft.state!="filled")throw Reject(draft.state);
        clock.Restart();
        for(;;){
            await Task.Delay(300,token);
            var send=await action("send");
            if(send.state=="sent")break;
            if(send.state!="waiting")throw Reject(send.state);
            if(clock.ElapsedMilliseconds>4200)throw Reject("missing");
        }
        string previous=null;
        for(;;){
            await Task.Delay(460,token);
            var value=await action("read");
            token.ThrowIfCancellationRequested();
            if(value.state=="waiting"||value.state=="busy"){
                previous=null;continue;
            }
            if(value.state!="answer"||value.text==null||value.text.Length>65536)throw Reject(value.state);
            if(value.generating!=false||String.IsNullOrWhiteSpace(value.text)){
                previous=null;continue;
            }
            if(value.text!=previous){previous=value.text;clock.Restart();continue;}
            if(clock.ElapsedMilliseconds>=2100)return value.text;
        }
    }
    // WebView2 COM creation and ExecuteScriptAsync lack cancellation tokens.
    // Observe late failures and close any controller created after cancellation.
    static async void Drain<T>(Task<T> work){
        try{
            var controller=(object)await work as CoreWebView2Controller;
            if(controller!=null)controller.Close();
        }catch{}
    }
    static async Task<T> Wait<T>(Task<T> work,CancellationToken token){
        var stop=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        using(token.Register(()=>stop.TrySetResult(true))){
            if(await Task.WhenAny(work,stop.Task)!=work){Drain(work);throw new OperationCanceledException(token);}
            return await work;
        }
    }
    // Place each question in a fresh controller with no visible top-level
    // window, independent of the manual login view and any previous dialogue.
    static async Task<string> Background(string id,string prompt,CancellationToken token){
        var environment=await Wait(EnvironmentFor(id),token);
        token.ThrowIfCancellationRequested();
        var settings=new HwndSourceParameters("Chino · AI",1180,850){
            WindowStyle=unchecked((int)0x80000000),ExtendedWindowStyle=0x08000080};
        using(var host=new HwndSource(settings)){
            var browser=await Wait(environment.CreateCoreWebView2ControllerAsync(host.Handle),token);
            try{
                token.ThrowIfCancellationRequested();
                browser.Bounds=new System.Drawing.Rectangle(0,0,1180,850);
                browser.IsVisible=true;
#if CHINO_WEB_TEST
                if(TestHost!=null)TestHost(host.Handle);
#endif
                var page=browser.CoreWebView2;
                Restrict(page);
                page.IsMuted=true;
                var loaded=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                bool blocked=false,sending=false,interrupted=false,mayHaveSent=false;
                page.NewWindowRequested+=(s,e)=>e.Handled=true;
                page.NavigationStarting+=(s,e)=>{
                    if(ServiceOrigin(id,e.Uri)==null||sending){
                        e.Cancel=true;blocked=true;loaded.TrySetResult(false);
                    }
                };
                page.NavigationCompleted+=(s,e)=>loaded.TrySetResult(e.IsSuccess);
                page.ProcessFailed+=(s,e)=>{interrupted=true;loaded.TrySetResult(false);};
#if CHINO_WEB_TEST
                TestPage(page);
#endif
                page.Navigate(Site(id));
                using(var navigation=CancellationTokenSource.CreateLinkedTokenSource(token)){
                    navigation.CancelAfter(TimeSpan.FromSeconds(25));
                    if(!await Wait(loaded.Task,navigation.Token))throw new Problem(blocked?SignIn:WebError);
                }
                string origin=ServiceOrigin(id,page.Source);
                if(blocked||origin==null)throw new Problem(SignIn);
                // Let the signed-in composer replace the initial guest page.
                // A tap never initiates navigation to a desktop protocol.
                if(id=="doubao")await Task.Delay(1050,token);
                string nonce=Guid.NewGuid().ToString("N");
                Func<string,Task<Reply>> act=async command=>{
                    token.ThrowIfCancellationRequested();
                    if(blocked||interrupted||ServiceOrigin(id,page.Source)!=origin)throw new Problem(sending?PageChanged:SignIn);
                    if(command=="fill")sending=true;
                    var request=new Command{id=id,origin=origin,action=command,nonce=nonce,prompt=command=="fill"?prompt:null};
                    if(command=="send")mayHaveSent=true;
                    var data=await Wait(page.ExecuteScriptAsync(Call(request)),token);
                    if(blocked||interrupted||ServiceOrigin(id,page.Source)!=origin)throw new Problem(PageChanged);
                    var result=Parse(data);
                    if(command=="send")mayHaveSent=result.state=="sent";
                    return result;
                };
                try{return await Exchange(act,token);}
                catch(OperationCanceledException){if(!token.IsCancellationRequested)throw;}
                // The original token is already cancelled. Give the page a bounded
                // chance to click this turn's verified stop control before teardown.
                try{
                    if(mayHaveSent&&!blocked&&!interrupted&&ServiceOrigin(id,page.Source)==origin){
                        var stop=new Command{id=id,origin=origin,action="stop",nonce=nonce};
                        using(var grace=new CancellationTokenSource(700))
                            await Wait(page.ExecuteScriptAsync(Call(stop)),grace.Token);
                    }
                }catch(Exception){/* A missing stop action must not resume or retry the request. */}
                throw new OperationCanceledException(token);
            }finally{try{browser.Close();}catch{}}
        }
    }
#if CHINO_WEB_TEST
    internal static Action<IntPtr> TestHost;
    internal static Action<CoreWebView2> TestPage;
#endif
    internal async Task<string> Ask(string id,string prompt,CancellationToken token){
        token.ThrowIfCancellationRequested();
        if(disposed||Site(id)==null)throw new Problem("网页服务不可用。");
        if(String.IsNullOrWhiteSpace(prompt)||prompt.Length>65536)throw new Problem("请检查问题长度。");
        if(active!=null)throw new Problem("请等待上一个网页请求完成。");
        if(login!=null)throw new Problem("请先完成或关闭账号登录窗口。");
        if(!Connected(id))throw new Problem(SignIn);
        using(var cancel=CancellationTokenSource.CreateLinkedTokenSource(token)){
            active=cancel;cancel.CancelAfter(TimeSpan.FromSeconds(142));
            try{return await Background(id,prompt,cancel.Token);}
            catch(Problem){throw;}
            catch(OperationCanceledException){
                if(token.IsCancellationRequested||disposed)throw;
                throw new Problem("网页问答超时，未重复发送。请在账号登录页检查会话。");
            }catch(Exception){
                token.ThrowIfCancellationRequested();
                throw new Problem(WebError);
            }finally{active=null;}
        }
    }
}
