using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using AppService=IslandClientChat.App;

internal sealed partial class IslandTools {
    IslandWebChat web;
    AppService channel;
    string channelError="";
    bool scanningClients;
    int scanNumber;
    // Cache only the display hint. Every DSH request revalidates both files.
    DateTime harnessChecked;
    string harnessHint;
    readonly Dictionary<string,string> clientStates=new Dictionary<string,string>();
    string ChannelState(AppService app){
        string status;
        if(clientStates.TryGetValue(app.Id,out status))return status;
        return clients.ContainsKey(app.Name)?(scanningClients?"loading":"closed"):"missing";
    }
    const string DoubaoWeb="web:doubao";
    const string DoubaoLoginTip="登录一次豆包网页版并允许问答。以后点发送即可在这里收到回答，桌面客户端可以一直留在托盘。";
    static string BackgroundProvider(string source){return source=="app:doubao"?DoubaoWeb:source;}
    internal Func<bool> DoubaoReady=()=>IslandWebChat.Connected("doubao");
    static bool CanTry(AppService app,string state){
        if(app.Id=="doubao")return false;
        return app.Id=="dsh"?state=="installed"||state=="ready":state=="ready"||state=="check";
    }
    static string RouteName(AppService app,bool online){
        if(app.Id=="doubao")return "豆包 · 后台问答";
        return app.Name+(online?" · 网页":app.Id=="dsh"?"":" · 客户端");
    }
    static string RouteHint(AppService app,string state){
        switch(state){
            case "loading":return "正在检查客户端…";
            case "ready":return "客户端问答 · 在岛内接收回复";
            case "check":return "可尝试客户端问答 · 登录待确认";
            case "installed":return "账号问答 · 首次发送时验证登录";
            case "login":return "打开应用并登录";
            case "closed":return "打开应用后检测登录和问答";
            case "busy":return "客户端正在回答";
            case "draft":return "客户端有未发送的草稿";
            case "multiple":return "请只保留一个对话窗口";
            case "unsupported":return "当前版本暂不支持账号问答";
            case "missing":return "未检测到客户端";
            default:return "客户端未提供完整的后台控件";
        }
    }
    void RecheckClients(){
        if(scanningClients)return;
        clientStates.Remove("dsh");harnessHint=null;ProbeClients();
    }
    async void ProbeClients(){
        if(disposed||asking!=null||scanningClients||Host==null)return;
        int serial=++scanNumber;
        scanningClients=true;
        if(aiView==1||aiView==3)RefreshAssistant();
        try{
            var candidates=IslandClientChat.Services.Where(a=>a.Id!="dsh"&&a.Id!="doubao").ToArray();
            var harnessTask=harnessHint!=null&&DateTime.UtcNow-harnessChecked<TimeSpan.FromMinutes(2)
                ?Task.FromResult(harnessHint):IslandDsh.Status();
            var states=await IslandClientChat.Probe(candidates);
            if(serial!=scanNumber||disposed||asking!=null)return;
            foreach(var c in candidates){
                string s;
                if(!states.TryGetValue(c.Id,out s))s="unknown";
                if(s!="closed"&&(s!="unknown"||clients.ContainsKey(c.Name)))clientStates[c.Id]=s;
                else clientStates.Remove(c.Id);
            }
            if(!harnessTask.IsCompleted&&(aiView==1||aiView==3))RefreshAssistant();
            string harness=await harnessTask;
            if(serial!=scanNumber||disposed||asking!=null)return;
            if(harnessHint==null||DateTime.UtcNow-harnessChecked>=TimeSpan.FromMinutes(2)){
                harnessHint=harness;harnessChecked=DateTime.UtcNow;
            }
            string prior;
            if(!clientStates.TryGetValue("dsh",out prior)||harness!="installed"||prior!="ready"&&prior!="login")
                clientStates["dsh"]=harness;
        }catch(Exception){}
        finally{
            if(serial==scanNumber){
                scanningClients=false;
                if(aiView==1||aiView==3)RefreshAssistant();
            }
        }
    }
    IslandWebChat WebClient(){
        if(web==null){
            web=new IslandWebChat();
            web.Changed+=delegate{
                if(disposed)return;
                if(web==null)return;
                if(web.LoginId=="doubao"&&DoubaoReady()&&aiView==3&&channel!=null&&channel.Id=="doubao"&&provider!=DoubaoWeb){
                    StartChannel(channel,true);return;
                }
                if(IslandClientChat.Web(provider)&&provider=="web:"+web.LoginId){
                    ResetAfterLogin(web.LoginId);
                    if(aiView==0&&assistantPane!=null){ShowAssistant(0);return;}
                }
                if(aiView==1||aiView==3)RefreshAssistant();
            };
        }
        return web;
    }
    void ChooseChannel(AppService app){
        if(writingOffice||asking!=null)return;
        channel=app;channelError="";ShowAssistant(3);
    }
    void StartChannel(AppService app,bool website){
        if(asking==null&&!writingOffice)Pick((website||app.Id=="doubao"?"web:":"app:")+app.Id,agent&&provider!="office");
    }
    void ResetAfterLogin(string id){
        string keep=id=="doubao"?question:"";
        consent=null;ResetChat();question=keep;
    }
    void SignInPage(AppService app){
        if(provider=="web:"+app.Id)ResetAfterLogin(app.Id);
        try{channelError="";WebClient().Show(app.Id);}
        catch(InvalidOperationException ex){channelError=ex.Message;}
        catch(Exception){channelError="无法打开登录页，请检查 Microsoft Edge WebView2 运行时。";}
        if(aiView==0&&channelError.Length!=0){notice="暂时无法回答";reply=channelError;}
        RefreshAssistant();
    }
    void ChannelRow(StackPanel group,AppService app){
        if(app.Id=="doubao"){
            bool allowed=DoubaoReady();
            var row=Option("豆包",allowed?"后台问答 · 已允许网页连接":"登录网页版 · 在岛内问答","\uE8BD",Lilac,
                ()=>{if(allowed)StartChannel(app,true);else ChooseChannel(app);},provider==DoubaoWeb);
            var settings=Icon("豆包连接方式","\uE712",Sub,()=>ChooseChannel(app));
            settings.MinWidth=38;settings.Margin=new Thickness(5,3,2,3);
            group.Children.Add(Row(row,settings));return;
        }
        CatalogApp launcher;
        bool installed=clients.TryGetValue(app.Name,out launcher);
        string state=ChannelState(app);
        bool native=CanTry(app,state);
        bool webReady=IslandWebChat.Connected(app.Id);
        bool webSelected=provider=="web:"+app.Id;
        bool selected=provider=="app:"+app.Id||webSelected;
        bool preferWeb=webReady&&(webSelected||!native);
        string note=preferWeb?"网页问答 · 已允许":RouteHint(app,state);
        if(!native&&!preferWeb&&app.Id!="dsh"&&(state=="missing"||state=="limited"||state=="unknown"))
            note=state=="missing"?"可登录网页版问答":"客户端受限 · 可登录网页版";
        bool eligible=app.Id!="dsh"||installed||native;
        var choice=Option(app.Name,note,native||preferWeb?"\uE8BD":"\uE77B",native?Mint:preferWeb?Lilac:Blue,()=>{
            if(preferWeb||native){StartChannel(app,preferWeb);return;}
            if(state=="login"&&installed){OpenTarget(launcher.Target);return;}
            ChooseChannel(app);
        },selected,eligible);
        if(!eligible){group.Children.Add(choice);return;}
        var more=Icon(app.Name+" 连接方式","\uE712",Sub,()=>ChooseChannel(app));
        more.MinWidth=38;more.Margin=new Thickness(5,3,2,3);
        group.Children.Add(Row(choice,more));
    }
    FrameworkElement ChannelPage(){
        var app=channel;
        var refresh=Icon("刷新客户端状态","\uE72C",Blue,RecheckClients);
        var body=new StackPanel();
        var header=AssistantHeader("返回助手设置",()=>ShowAssistant(1),app.Name,refresh);
        var scroll=Scroll(body,249);scroll.Margin=new Thickness(0,5,0,0);
        var page=new StackPanel{Children={header,scroll}};
        refreshAI=()=>{
            refresh.IsEnabled=!scanningClients;
            body.Children.Clear();
            if(app.Id=="doubao"){
                refresh.Visibility=Visibility.Collapsed;
                bool allowed=DoubaoReady();
                body.Children.Add(Eyebrow("灵动岛后台问答",Lilac));
                if(allowed)body.Children.Add(Option("使用豆包","在岛内发送并接收回答","\uE8BD",Lilac,()=>StartChannel(app,true),provider==DoubaoWeb));
                body.Children.Add(Option(allowed?"管理豆包登录":"登录豆包","www.doubao.com","\uE774",Blue,()=>SignInPage(app)));
                var hint=Paragraph(allowed?"每次提问会带上最近四轮岛内对话。清空对话可从头开始，豆包官网可能保留会话。":DoubaoLoginTip,Sub,11.5);
                hint.Margin=new Thickness(6,8,6,4);body.Children.Add(hint);
                if(channelError.Length>0)body.Children.Add(Paragraph(channelError,Coral));
                return;
            }
            CatalogApp launcher;
            bool installed=clients.TryGetValue(app.Name,out launcher);
            string state=ChannelState(app);
            bool native=CanTry(app,state);
            body.Children.Add(Eyebrow(scanningClients?"正在检测客户端…":"客户端",Mint));
            if(native)body.Children.Add(Option("使用客户端问答",RouteHint(app,state),"\uE8BD",Mint,
                ()=>StartChannel(app,false),provider=="app:"+app.Id));
            if(installed)body.Children.Add(Option(state=="login"?"打开应用并登录":"打开应用",
                native?"只打开应用，不传递文字":state=="closed"||state=="login"?"进入空白新对话，再点右上角刷新":RouteHint(app,state),
                "\uE8A7",Blue,()=>OpenTarget(launcher.Target)));
            if(!installed&&!native)body.Children.Add(Paragraph(RouteHint(app,state),Sub,12));
            if(app.Id=="dsh"){
                var note=Paragraph("当前适配 Windows x64 的 0.2.1-rc.3 版。使用客户端随附的命令行和 DeepSeek 账号，额度以账号为准。",Sub,12);
                note.Margin=new Thickness(6,8,4,2);body.Children.Add(note);
                body.Children.Add(Option("DeepSeek 网页","独立登录，不使用 Harness 会话","\uE774",Lilac,
                    ()=>ChooseChannel(IslandClientChat.ById("deepseek"))));
            }else{
                bool connected=IslandWebChat.Connected(app.Id);
                var caption=Eyebrow("独立网页账号",Lilac);caption.Margin=new Thickness(6,10,2,3);body.Children.Add(caption);
                if(connected)body.Children.Add(Option("使用网页问答","在专用网页处理，回复显示在岛内","\uE8BD",Lilac,()=>StartChannel(app,true),provider=="web:"+app.Id));
                body.Children.Add(Option(connected?"管理网页登录":"账号登录",new Uri(IslandWebChat.Site(app.Id)).Host,
                    "\uE774",Lilac,()=>SignInPage(app)));
                var note=Paragraph("网页与应用分别登录。登录后点「允许问答」，再选用该服务。登录状态和用量由服务商管理。",Sub,11.5);
                note.Margin=new Thickness(6,6,4,2);body.Children.Add(note);
            }
            if(channelError.Length>0)body.Children.Insert(0,Paragraph(channelError,Coral));
        };
        refreshAI();return page;
    }
    async Task<string> ThroughChannel(AppService app,bool website,string prompt,CancellationToken token){
        if(website||app.Id=="doubao")return await WebClient().Ask(app.Id,prompt,token);
        if(app.Id=="dsh"){
            try{
                var answer=await IslandDsh.Ask(prompt,token);
                if(!token.IsCancellationRequested&&!disposed)clientStates["dsh"]="ready";
                return answer;
            }catch(InvalidOperationException ex){
                if(!disposed&&!token.IsCancellationRequested&&ex.Message.StartsWith("请先在 DeepSeek Harness 登录",StringComparison.Ordinal))
                    clientStates["dsh"]="login";
                throw;
            }
        }
        try{
            var progress=new Progress<string>(message=>{
                if(disposed||token.IsCancellationRequested||asking==null||asking.Token!=token)return;
                notice=message;
                if(aiView==0)RefreshAssistant();
            });
            return await IslandClientChat.Ask(app,prompt,token,progress);
        }
        catch(InvalidOperationException ex){
            if(!disposed&&!token.IsCancellationRequested&&ex.Message==IslandClientChat.Hint("login"))clientStates[app.Id]="login";
            throw;
        }
    }
}
