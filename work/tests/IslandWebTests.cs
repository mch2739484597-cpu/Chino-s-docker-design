using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Linq;
using System.Runtime.InteropServices;
using Microsoft.Web.WebView2.Core;

internal static class IslandWebTests {
    static int checks,documents,submitted,stopped;
    static CancellationTokenSource stopRequest;
    static void Check(bool ok,string name){checks++;if(!ok)throw new Exception(name);}
    [DllImport("user32.dll")] static extern bool IsWindow(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] static extern IntPtr GetActiveWindow();
    [DllImport("user32.dll",EntryPoint="GetWindowLongW")] static extern int GetWindowLong(IntPtr hwnd,int index);
    static bool BackgroundOnly(IntPtr host){
        const int GwlExStyle=-20,NoActivate=0x08000000,ToolWindow=0x80;
        return IsWindow(host)&&!IsWindowVisible(host)&&GetActiveWindow()!=host&&
            (GetWindowLong(host,GwlExStyle)&(NoActivate|ToolWindow))==(NoActivate|ToolWindow)&&
            !Application.Current.Windows.OfType<Window>().Any(w=>w.IsVisible);
    }
    const string Prompt="测试 \"对话\" <inert> \\\\\n第二行 🙂";
    static string page;
    // Intercept all URLs before navigation. No network, third-party login,
    // clipboard, or contact with a model. The temporary profile is test-only.
    static void Fixture(CoreWebView2 core){
        core.DocumentTitleChanged+=delegate{
            if(stopRequest==null)return;
            if(core.DocumentTitle=="mock-submitted"){
                submitted++;stopRequest.CancelAfter(150);
            }
            if(core.DocumentTitle=="mock-stopped")stopped++;
        };
        core.AddWebResourceRequestedFilter("*",CoreWebView2WebResourceContext.All);
        core.WebResourceRequested+=(s,e)=>{
            var body=e.ResourceContext==CoreWebView2WebResourceContext.Document?page:"";
            if(body.Length>0)documents++;
            e.Response=core.Environment.CreateWebResourceResponse(new MemoryStream(Encoding.UTF8.GetBytes(body)),200,"OK",
                "Content-Type: text/html; charset=utf-8\r\nCache-Control: no-store\r\n");
        };
    }
    static async Task Login(IslandWebChat app,string id,bool clear=false){
        page=Mock(false);
        app.Show(id);
        var dialog=Application.Current.Windows.OfType<Window>().Single();
        var panel=(DockPanel)dialog.Content;
        var buttons=panel.Children.OfType<DockPanel>().Single().Children.OfType<Button>();
        var allow=buttons.Single(item=>(string)item.Content=="允许问答");
        for(int i=0;i<125&&!allow.IsEnabled;i++)await Task.Delay(100);
        var label=panel.Children.OfType<TextBlock>().Single();
        Check(allow.IsEnabled,"login window readiness: "+label.Text);
        if(!clear)allow.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        else {
            var forget=buttons.Single(item=>(string)item.Content=="清除登录");
            forget.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(IslandWebChat.Connected(id),"must confirm clear");
            forget.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            for(int i=0;i<125&&dialog.IsVisible;i++)await Task.Delay(100);
        }
        Check(!dialog.IsVisible&&IslandWebChat.Connected(id)!=clear,"account change: "+label.Text);
    }
    static string Mock(bool rich){
        string editor=rich?"<rich-textarea><div style='height:50px' contenteditable='true'></div></rich-textarea>":"<textarea data-testid='chat_input_input'></textarea>";
        return @"<!doctype html><html><body><form>" +editor+@"<button type='button' aria-label='发送' disabled>发送</button></form>
<script>
const b=document.querySelector('button'),box=document.querySelector('textarea,[contenteditable]');
let sent=0;
box.oninput=()=>setTimeout(()=>b.disabled=false,420);
b.onclick=()=>{
 const q=document.createElement('div'),a=document.createElement('div');
 q.className='user-message';q.innerText=box.value||box.innerText;
 a.className='assistant-message';a.innerText='临时答案';
 a.setAttribute('aria-busy','true');document.body.append(q,a);
 setTimeout(()=>{a.innerText='回答 '+(++sent)+' '+q.innerText;a.setAttribute('aria-busy','false');},2400);
};
</script></body></html>";
    }
    // Simulate the next turn using an independently loaded rich editor. Rebuild
    // it during typing, then change the SPA route only after one submission.
    const string DoubaoRich=@"<!doctype html><html><body>
<div id='input-engine-container'>
  <div class='tiptap ProseMirror' style='min-height:48px' contenteditable='true'><p class='is-empty is-editor-empty'><br></p></div>
  <div class='send-btn-wrapper'><button type='button' data-testid='chat_input_send_button' aria-label='发送' disabled>发送</button></div>
</div>
<script>
let box=document.querySelector('.ProseMirror'),button=document.querySelector('button'),started=false,clicks=0;
box.oninput=()=>{
 if(started)return;
 started=true;
 setTimeout(()=>{
  const fresh=box.cloneNode(true);
  box.replaceWith(fresh);box=fresh;
  setTimeout(()=>button.disabled=false,350);
 },90);
};
button.onclick=()=>{
 document.title='doubao-click-'+(++clicks);
 history.replaceState(null,'','/chat/fixture');
 const q=document.createElement('div'),a=document.createElement('div');
 q.dataset.testid='send_message';q.innerText=box.innerText;
 a.dataset.testid='receive_message';a.setAttribute('aria-busy','true');
 a.innerHTML='<div class=markdown></div>';
 document.body.append(q,a);box.replaceChildren();
 setTimeout(()=>{
   history.replaceState(null,'','/chat/1234567890');
   a.firstElementChild.innerText='第二轮 '+q.innerText.replace(/\s+/g,' ').trim();
   a.setAttribute('aria-busy','false');
   document.title='doubao-answer-'+clicks;
 },680);
};
</script></body></html>";
    static async Task TwoTurns(IslandWebChat app){
        int hosts=0,start=documents;
        bool hidden=true,clicked=false,finished=false;
        IslandWebChat.TestHost=host=>{
            hosts++;
            hidden&=BackgroundOnly(host);
            IslandWebChat.TestPage=core=>{
                Fixture(core);
                core.NavigationCompleted+=(s,e)=>hidden&=BackgroundOnly(host);
                core.DocumentTitleChanged+=delegate{
                    hidden&=BackgroundOnly(host);
                    if(core.DocumentTitle=="doubao-click-1")clicked=true;
                    if(core.DocumentTitle=="doubao-answer-1")finished=true;
                };
            };
        };
        try{
            using(var limit=new CancellationTokenSource(TimeSpan.FromSeconds(45))){
                page=Mock(false);
                var reply=await app.Ask("doubao",Prompt,limit.Token);
                Check(reply.Replace("\r","")=="回答 1 "+Prompt,"textarea "+reply);
                Console.WriteLine("PASS native textarea, delayed button, streaming and Unicode");
                page=DoubaoRich;
                const string followUp="此前的对话内容\n用户\n第一问\n回答\n第一答\n\n当前问题\n请继续";
                reply=await app.Ask("doubao",followUp,limit.Token);
                Check(reply=="第二轮 此前的对话内容 用户 第一问 回答 第一答 当前问题 请继续","rich follow-up "+reply);
                Check(hosts==2&&documents-start==2,"one isolated page per question");
                Check(hidden&&clicked&&finished,"hidden, non-activating host through submit and reply");
                Console.WriteLine("PASS two background Doubao turns, editor replacement, route change and hidden hosts");
            }
        }finally{IslandWebChat.TestHost=null;IslandWebChat.TestPage=Fixture;}
    }
    static async Task Denied(IslandWebChat app,string id,string expected){
        try{await app.Ask(id,Prompt,CancellationToken.None);throw new Exception("bad response accepted");}
        catch(InvalidOperationException e){Check(e.Message.Contains(expected),"unexpected reason: "+e.Message);}
    }
    static async Task Run(bool liveEngine){
        foreach(var key in "doubao qwen claude copilot deepseek gemini kimi minimax yuanbao wenxin".Split(' ')){
            var site=IslandWebChat.Site(key);
            Check(IslandWebChat.ServiceOrigin(key,site)!=null,key);
            Check(IslandWebChat.ServiceOrigin(key,site.Replace("https:","http:"))==null,"reject non-https");
        }
        foreach(var item in new[]{"https://gemini.google.com.bad.invalid/","https://gemini.google.com:9091/",
            "https://someone@gemini.google.com/","https://accounts.google.com/","file:///tmp/test","https://chat.deepseek.com/","about:blank"})
            Check(IslandWebChat.ServiceOrigin("gemini",item)==null,"origin rejected "+item);
        Check(!IslandWebChat.Connected(".."),"untrusted path");
        Check(IslandWebChat.ServiceOrigin("wenxin","https://yiyan.baidu.com/chat")=="https://yiyan.baidu.com","Wenxin official alternate");
        Check(IslandWebChat.ServiceOrigin("wenxin","https://yiyan.baidu.com.example.org/")==null,"Wenxin suffix rejected");
        Check(IslandWebChat.ServiceOrigin("kimi","https://yiyan.baidu.com/")==null,"alternate outside provider");
        using(var app=new IslandWebChat()){
            await Denied(app,"gemini","账号登录");
            int sent=0;
            try{
                await IslandWebChat.Exchange(k=>{
                    if(k=="send")sent++;
                    string state=k=="probe"?"ready":k=="fill"?"filled":"changed";
                    return Task.FromResult(new IslandWebChat.Reply{state=state});
                },CancellationToken.None);
                throw new Exception("ambiguous send accepted");
            }catch(InvalidOperationException){Check(sent==1,"no retry after ambiguous send");}
            if(!liveEngine)return;
            IslandWebChat.TestPage=Fixture;
            await Login(app,"doubao");
            Check(!IslandWebChat.Connected("gemini"),"separate consent");
            await TwoTurns(app);
            await Login(app,"gemini");
            page=Mock(true);
            var reply=await app.Ask("gemini",Prompt,CancellationToken.None);
            Check(reply.Replace("\r","").Replace('\u00a0',' ')=="回答 1 "+Prompt,"rich-text "+reply);
            Console.WriteLine("PASS contenteditable");
            page="<input type=password>";
            await Denied(app,"gemini","登录");
            page=Mock(false)+"<div class='user-message'>Other chat</div>";
            await Denied(app,"doubao","草稿");
            page=Mock(false).Replace("setTimeout(()=>{a.innerText=",@"
                b.textContent='停止生成';b.setAttribute('aria-label','停止生成');
                b.onclick=()=>{document.title='mock-stopped';};
                document.title='mock-submitted';
                setTimeout(()=>{a.innerText=");
            using(var cancel=new CancellationTokenSource(15000)){
                stopRequest=cancel;
                try{await app.Ask("doubao",Prompt,cancel.Token);throw new Exception("cancellation ignored");}
                catch(OperationCanceledException){Check(cancel.IsCancellationRequested,"cancellation");}
                finally{stopRequest=null;}
            }
            Check(submitted==1&&stopped==1,"submitted once, stop clicked before disposal: "+submitted+" / "+stopped);
            await Login(app,"gemini",true);
            Check(IslandWebChat.Connected("doubao"),"other login preserved");
            Check(documents>=7,"live offline pages");
        }
    }
    [STAThread] static int Main(string[] args){
        int code=1;
        var wpf=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        wpf.Startup+=async delegate{
            try{
                await Run(args.Length==1&&args[0]=="--engine");code=0;
                Console.WriteLine("PASS {0} checks, {1} offline documents",checks,documents);
            }catch(Exception ex){Console.Error.WriteLine(ex);}
            wpf.Shutdown(code);
        };
        wpf.Run();return code;
    }
}
