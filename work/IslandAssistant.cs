using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

internal sealed partial class IslandTools {
    readonly List<Message> conversation=new List<Message>();
    readonly Dictionary<string,CatalogApp> clients=new Dictionary<string,CatalogApp>();
    string[] models=new string[0];
    string provider,question="",reply="",notice="",document="",consent,pendingDestination;
    bool agent,writingOffice,confirmSend,looking,accountReady,probed;
    int assistantGeneration;
    CancellationTokenSource asking;
    IslandOfficeAgent.Plan proposal;
    Border assistantPane;
    Action refreshAI;
    int aiView; // 0 chat, 1 provider settings, 2 API editor, 3 account
    internal void StopAssistant(){
        assistantGeneration++;scanNumber++;scanningClients=false;
        clientStates.Clear();channel=null;channelError="";
        if(web!=null){web.Dispose();web=null;}
        if(asking!=null)asking.Cancel();
        asking=null;refreshAI=null;assistantPane=null;
        looking=probed=confirmSend=writingOffice=false;provider=consent=null;
        clients.Clear();models=new string[0];ResetChat();
    }
    void CancelConsent(){
        if(confirmSend)notice=reply="";
        pendingDestination=null;confirmSend=false;
    }
    void ResetChat(){
        question=reply=notice=document="";proposal=null;confirmSend=false;conversation.Clear();
    }
    static bool IsAssistant(CatalogApp app){return IslandAssistantPrefs.Recognize(app)!=null;}
    static TextBlock Paragraph(string value,Brush brush,double size=12){
        var t=Label(value,brush,size);t.TextWrapping=TextWrapping.Wrap;t.TextTrimming=TextTrimming.None;return t;
    }
    static Border AIFrame(UIElement content,Brush fill,double padding=10){
        return new Border{Child=content,CornerRadius=new CornerRadius(15),Background=fill,
            Padding=new Thickness(padding),Margin=new Thickness(2,3,2,3)};
    }
    static bool IsLocal(string source){return source!=null&&source.StartsWith("ollama:",StringComparison.Ordinal);}
    string AssistantName(){
        if(IsLocal(provider))return provider.Substring(7);
        var app=IslandClientChat.Service(provider);
        if(app!=null)return RouteName(app,IslandClientChat.Web(provider));
        if(provider=="account")return "ChatGPT · Codex";
        if(provider=="custom"){
            var api=IslandAssistantPrefs.Profile();return api==null?"自定义 API":api.Model;
        }
        return "本机办公";
    }
    void RefreshAssistant(){if(!disposed&&refreshAI!=null)refreshAI();}
    FrameworkElement AssistantPage(){
        if(provider==null){
            provider=IslandAssistantPrefs.Read("Provider","auto");
            agent=IslandAssistantPrefs.Read("Agent")=="1";
        }
        provider=BackgroundProvider(provider);
        var pane=assistantPane=new Border{Height=295,ClipToBounds=true};
        GlassScroll.Apply(pane.Resources,false);
        pane.PreviewKeyDown+=(s,e)=>{
            if(e.Key==Key.Escape&&aiView>0){e.Handled=true;ShowAssistant(aiView>1?1:0);}
        };
        if(Host!=null)Host.IslandCatalog(pane,all=>{
            if(pane!=assistantPane||disposed)return;
            clients.Clear();
            foreach(var app in all){
                var name=IslandAssistantPrefs.Recognize(app);
                if(name!=null&&!clients.ContainsKey(name))clients[name]=app;
            }
            if(aiView==1||aiView==3)RefreshAssistant();
        });
        pane.Unloaded+=delegate{pane.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background,new Action(()=>{
            if(pane==assistantPane&&!pane.IsLoaded){
                refreshAI=null;assistantPane=null;CancelConsent();pane.Child=null;
            }
        }));};
        ShowAssistant(0);
        pane.Loaded+=delegate{if(pane==assistantPane&&!probed)Discover();};
        return pane;
    }
    internal void AssistantOptions(){
        if(assistantPane!=null&&!disposed)ShowAssistant(aiView==0?1:0);
    }
    void ShowAssistant(int screen){
        if(disposed||assistantPane==null)return;
        CancelConsent();
        bool back=screen<aiView;
        bool animate=assistantPane.Child!=null&&screen!=aiView&&DockSettings.AnimationsEnabled;
        aiView=screen;refreshAI=null;
        var next=screen==3?ChannelPage():screen==2?ApiEditor():screen==1?AssistantSettings():ChatPanel();
        assistantPane.Child=next;
        if(screen==1)ProbeClients();
        if(animate){
            var move=new TranslateTransform();next.RenderTransform=move;
            var d=TimeSpan.FromMilliseconds(160);
            move.AnimateAtDisplayRate(TranslateTransform.XProperty,new DoubleAnimation(back?-17:17,0,d){
                EasingFunction=new CubicEase{EasingMode=EasingMode.EaseOut},FillBehavior=FillBehavior.Stop});
            next.AnimateAtDisplayRate(UIElement.OpacityProperty,new DoubleAnimation(.45,1,d){FillBehavior=FillBehavior.Stop});
        }
    }
    async void Discover(){
        if(looking||disposed)return;
        int gen=assistantGeneration;looking=true;RefreshAssistant();
        var ready=IslandChatAccount.Ready();
        if(aiView==1)RecheckClients();
        string[] found=new string[0];
        try{
            var list=await LocalOllama<ModelList>(null,CancellationToken.None);
            found=LocalModels(list);
        }catch(Exception){}
        bool signedIn=await ready;
        if(disposed||gen!=assistantGeneration)return;
        accountReady=signedIn;models=found;looking=false;probed=true;
        if(provider=="auto"){
            notice="";provider=found.Length>0?"ollama:"+found[0]:accountReady?"account":"office";
            if(provider=="office")agent=true;
        }
        RefreshAssistant();
    }
    static string[] LocalModels(ModelList list){
        return ((list==null?null:list.models)??new Model[0]).Where(m=>m!=null&&!String.IsNullOrWhiteSpace(m.name)
            &&m.size>0&&String.IsNullOrEmpty(m.remote_host)&&String.IsNullOrEmpty(m.remote_model)
            &&!Matches(m.name,"cloud")&&m.name.Length<=180&&!m.name.Any(Char.IsControl))
            .Select(m=>m.name).Distinct().Take(64).ToArray();
    }
    static string FollowUp(List<Message> previous,string current){
        if(previous.Count==0)return current;
        int budget=10000;
        var included=new Stack<string>();
        for(int i=previous.Count-2;i>=0;i-=2){
            string pair="用户\n"+previous[i].content+"\n回答\n"+previous[i+1].content+"\n";
            if(pair.Length>budget)break;
            budget-=pair.Length;included.Push(pair);
        }
        return included.Count==0?current:"此前的对话内容\n"+String.Concat(included)+"\n当前问题\n"+current;
    }
    // This delegate is also the boundary used by the offline regression tests.
    internal Func<string,string,CancellationToken,Task<string>> AssistantTransport=null;
    async Task<string> Request(string source,string prompt,IslandApi api,CancellationToken token){
        source=BackgroundProvider(source);
        if(AssistantTransport!=null)return await AssistantTransport(source,prompt,token);
        if(source=="account")return await IslandChatAccount.Ask(prompt,token);
        var service=IslandClientChat.Service(source);
        if(service!=null)return await ThroughChannel(service,IslandClientChat.Web(source),prompt,token);
        if(source=="custom")return await api.Ask(prompt,token);
        if(!IsLocal(source))throw new InvalidOperationException("请在右上角选择可回答的模型。");
        string model=source.Substring(7);
        if(!LocalModels(await LocalOllama<ModelList>(null,token)).Contains(model))
            throw new InvalidOperationException("本机模型不可用，请检查 Ollama 或重新选择。");
        var response=await LocalOllama<ChatResult>(new ChatRequest{model=model,stream=false,
            messages=new[]{new Message{role="user",content=prompt}}},token);
        return response.message==null?null:response.message.content;
    }
    void Preview(IslandOfficeAgent.Plan plan){
        proposal=plan;notice=plan.Summary+" · 等待确认";reply=plan.Preview;document="";
    }
    void SendQuestion(){
        if(disposed||!enabled("ai")||writingOffice||asking!=null||aiView!=0)return;
        provider=BackgroundProvider(provider);
        var text=question.Trim();if(text.Length==0)return;
        if(provider=="auto"){notice="正在检查可用模型，请稍候";RefreshAssistant();return;}
        confirmSend=false;proposal=null;document="";
        if(agent||provider=="office"){
            var local=IslandOfficeAgent.Local(text);
            if(local!=null){Preview(local);RefreshAssistant();return;}
            if(provider=="office"){
                notice="本机办公 · 请提供文件内容";
                reply="试试「创建 Excel 预算表：项目,金额；交通,120」。\n\n需要 AI 帮你起草时，在右上角选择模型。";
                RefreshAssistant();return;
            }
        }
        IslandApi api=null;
        var identity=provider;
        if(provider=="custom"){
            api=IslandAssistantPrefs.Profile();
            if(api==null){notice="请先在右上角配置自定义 API";reply="";RefreshAssistant();return;}
            identity="custom\n"+api.Format+"\n"+api.Url+"\n"+api.Model;
            if(consent!=null&&consent!=identity)conversation.Clear();
        }
        var channelApp=IslandClientChat.Service(provider);
        if(provider==DoubaoWeb&&!DoubaoReady()){
            notice="连接豆包";reply=DoubaoLoginTip;RefreshAssistant();return;
        }
        // The dedicated login window already asks for permission. Only the
        // explicit Send action starts a turn. Keep separate office consent.
        if((provider=="custom"||provider=="account"||channelApp!=null&&(provider!=DoubaoWeb||agent))&&consent!=identity){
            string destination=api==null?"ChatGPT 账号 · Codex":new Uri(api.Url.Replace("{model}","model")).Authority;
            pendingDestination=identity;confirmSend=true;notice="确认使用 "+destination;
            reply="将把输入的问题和本次对话上下文发送到 "+destination+"。"+
                (provider=="custom"?"服务商可能按用量收费。":"使用现有账号额度，无需另填 API Key。")+
                "\n停用助手或切换服务后会重新确认。";
            if(channelApp!=null){
                bool page=IslandClientChat.Web(provider);
                notice="确认使用 "+RouteName(channelApp,page);
                string how=page?"将通过独立网页登录的账号发起新对话。":
                    channelApp.Id=="dsh"?"将使用 DeepSeek Harness 的账号和额度，不会改用 API Key。":
                    "将在客户端中新建对话，输入并发送问题，读取本次回答。";
                reply=how+"会发送问题"+(agent?"和办公要求":"和本次上下文")+"。服务商可能保存对话，费用按账号规则计算。";
            }
            RefreshAssistant();return;
        }
        Generate(text,api);
    }
    async void Generate(string text,IslandApi api){
        int gen=assistantGeneration;
        var pending=asking=new CancellationTokenSource();
        pending.CancelAfter(TimeSpan.FromSeconds(150));
        string source=provider;
        notice=agent?"正在起草办公计划…":"正在回答…";reply="";
        RefreshAssistant();
        try{
            string prompt=agent?IslandOfficeAgent.Prompt(text):FollowUp(conversation,text);
            var result=await Request(source,prompt,api,pending.Token);
            pending.Token.ThrowIfCancellationRequested();
            if(disposed||assistantGeneration!=gen||asking!=pending||!enabled("ai"))return;
            if(String.IsNullOrWhiteSpace(result)||result.Length>65536)throw new InvalidDataException();
            if(agent){
                var plan=IslandOfficeAgent.Propose(result);
                if(plan!=null)Preview(plan);
                else{notice="未生成可执行计划 · 未创建文件";reply=result;}
            }else{
                conversation.Add(new Message{role="user",content=text});
                conversation.Add(new Message{role="assistant",content=result});
                if(conversation.Count>8)conversation.RemoveRange(0,2);
                notice="回答";reply=result;
            }
        }catch(OperationCanceledException){if(asking==pending)notice=IslandClientChat.Service(source)==null?"已停止或请求超时":"已停止等待，已提交的问题可能继续生成";}
        catch(InvalidOperationException ex){
            if(asking==pending){
                if(IslandClientChat.Service(source)!=null&&!pending.IsCancellationRequested){
                    notice="暂时无法回答";reply=ex.Message;consent=null;
                }else notice=pending.IsCancellationRequested?"已停止":ex.Message;
            }
        }catch(Exception){if(asking==pending)notice=pending.IsCancellationRequested?"已停止":"模型未返回有效回答，请检查连接";}
        finally{
            if(asking==pending){asking=null;RefreshAssistant();}
            pending.Dispose();
        }
    }
    async void SaveDocument(IslandOfficeAgent.Plan plan){
        if(plan==null||proposal!=plan||writingOffice||asking!=null||disposed||!enabled("ai")||aiView!=0)return;
        int gen=assistantGeneration;
        proposal=null;writingOffice=true;notice="正在创建…";RefreshAssistant();
        try{
            string path=await Task.Run(()=>IslandOfficeAgent.Execute(plan));
            if(disposed||gen!=assistantGeneration)return;
            document=path;reply=path;notice="已创建 · "+Path.GetFileName(path);
        }catch(Exception){if(gen==assistantGeneration)notice="未能创建，请检查文档目录或文件权限。";}
        finally{if(gen==assistantGeneration){writingOffice=false;RefreshAssistant();}}
    }
}
