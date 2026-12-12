// Exercise the production accessibility adapter against *our own* local
// WebView2 fixture. No real client, desktop enumeration or model account.
using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Automation;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
internal static class IslandDoubaoFlow {
    const string Html=@"<!doctype html><meta charset='utf-8'>
<style>div{padding:2px}#input-engine-container{width:520px}.ProseMirror{min-height:40px;border:1px solid}#thread{max-height:300px;overflow:auto}</style>
<aside>今天天气怎么样<span>旧记录</span><button onclick='fixture.unrelated++'>发送</button></aside>
<section id='thread'></section>
<div id='input-engine-container'><div role='group' class='guidance-input-editor-viewport'><div role='group' class='tiptap ProseMirror' contenteditable='true'><p class='is-empty is-editor-empty'><br></p></div></div>
<div role='group' class='guidance-input-actions'><div role='group' class='size-36'><span id='voice' role='img' aria-label='语音' class='size-20'>●</span></div><div role='group' class='send-btn-wrapper'></div></div></div>
<script>
const fixture=window.fixture={sent:[],inputs:0,clicks:0,unrelated:0,rebuilds:0,enabled:0};
let input=document.querySelector('.ProseMirror'), pending=false;
input.parentElement.addEventListener('input',e=>{if(e.isTrusted)fixture.inputs++;});
const wrapper=document.querySelector('.send-btn-wrapper');
// Rich editors normalize DOM mutations back to a paragraph. Some renderers
// do not dispatch an input event for the accessibility setter.
new MutationObserver(()=>{
 if(pending||input.textContent!=='今天天气怎么样')return;
 if(input.firstElementChild)input.firstElementChild.className='';
 pending=true;
 setTimeout(()=>{document.querySelector('#voice').hidden=true;},300);
 if(!input.firstElementChild){
   let p=document.createElement('p');p.textContent=input.textContent;input.replaceChildren(p);
 }
 // First turn remounts the populated editor without changing the conversation.
 if(!fixture.sent.length){
   const next=input.cloneNode(true);input.replaceWith(next);input=next;fixture.rebuilds++;
 }
 setTimeout(()=>{
   const send=document.createElement('button');send.textContent='发送';send.disabled=true;
   send.onclick=()=>{fixture.clicks++;submit();};
   if(fixture.sent.length===1)wrapper.append(send);
   else{
     const group=document.createElement('div');group.setAttribute('role','group');
     group.append(send);wrapper.append(group);
   }
   setTimeout(()=>{send.disabled=false;fixture.enabled++;},260);
 },420);
}).observe(input.parentElement,{childList:true,subtree:true,characterData:true});
function submit(){
 const n=fixture.sent.push(input.innerText.trim());
 if(n===1)document.querySelector('#thread').innerHTML='<div role=group class=""message-list-mock""><div role=group class=""list_items""></div></div>';
 let row=document.createElement('div');row.setAttribute('role','group');row.className='v_list_row';
 row.innerHTML='<div role=group><div></div></div><div role=group class=""message-action-bar-mock""><span>无关操作</span></div>';
 row.firstChild.firstChild.textContent=input.innerText;
 let list=document.querySelector('.list_items');list.append(row);
 input.innerHTML='<p class=""is-empty is-editor-empty""><br></p>';wrapper.replaceChildren();pending=false;document.querySelector('#voice').hidden=false;
 let response=document.createElement('div');response.setAttribute('role','group');response.className='v_list_row';
 response.innerHTML='<div role=group class=""grid mergedSelectionScope-mock""><div>正在生成</div></div><button>停止生成</button>';
 list.append(response);
 if(n===3)list.firstElementChild.remove(); // Four old rows become five, not six.
 setTimeout(()=>{
   response.innerHTML='<div role=group class=""grid mergedSelectionScope-mock""><div>回答 '+n+'</div></div><button>朗读</button><div role=group class=""suggest-message-mock"">今天天气怎么样</div>';
 },850);
}
</script>";
    [DllImport("user32.dll")]static extern bool ShowWindow(IntPtr h,int command);
    [DllImport("user32.dll")]static extern bool IsWindowVisible(IntPtr h);
    delegate bool EnumProc(IntPtr w,IntPtr arg);
    [DllImport("user32.dll")]static extern bool EnumChildWindows(IntPtr p,EnumProc handler,IntPtr arg);
    [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr w,out int pid);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern int GetClassName(IntPtr h,StringBuilder name,int n);
    [DllImport("user32.dll")]static extern IntPtr GetParent(IntPtr h);
    [DllImport("user32.dll")]static extern IntPtr SetThreadDpiAwarenessContext(IntPtr d);
    const BindingFlags Flags=BindingFlags.Static|BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic;
    static Type bridge;
    static object Call(string method,params object[] args){return bridge.GetMethod(method,Flags).Invoke(null,args);}
    static object Field(object value,string field){return value.GetType().GetField(field,Flags).GetValue(value);}
    static string Status(object form){return (string)form.GetType().GetProperty("Status",Flags).GetValue(form,null);}
    static void Check(bool ok,string why){if(!ok)throw new Exception(why);}
    static object WaitForForm(object target,string expected,CancellationToken token){
        object form=null;
        for(int i=0;i<20;i++){
            token.ThrowIfCancellationRequested();
            form=Call("Inspect",target,token);
            if(Status(form)==expected)return form;
            Thread.Sleep(160);
        }
        throw new Exception("expected "+expected+" got "+Status(form)+" editors="+Field(form,"Editors")+" view="+(Field(form,"View")!=null));
    }
    static void Flow(IntPtr host,int browser,Func<string,string> evaluate,CancellationToken token){
        SetThreadDpiAwarenessContext(new IntPtr(-4));
        IntPtr target=IntPtr.Zero;
        EnumChildWindows(host,(h,a)=>{
            int pid;GetWindowThreadProcessId(h,out pid);
            var cls=new StringBuilder(96);GetClassName(h,cls,96);
            if(pid!=browser||cls.ToString()!="Chrome_RenderWidgetHostHWND")return true;
            target=GetParent(h);
            return false;
        },IntPtr.Zero);
        int owner;GetWindowThreadProcessId(target,out owner);
        Check(target!=IntPtr.Zero&&owner==browser,"test renderer not available");
        var type=bridge.GetNestedType("Target",Flags);
        object t=Activator.CreateInstance(type,true);
        type.GetField("Hwnd",Flags).SetValue(t,target);
        type.GetField("Pid",Flags).SetValue(t,owner);
        type.GetField("Created",Flags).SetValue(t,bridge.Assembly.GetType("WindowIdentity").GetMethod("CreationTime",Flags).Invoke(null,new object[]{owner}));
        type.GetField("Client",Flags).SetValue(t,Call("ById","doubao"));
        const string prompt="今天天气怎么样";
        if(!IsWindowVisible(host)){
            var form=WaitForForm(t,"check",token);
            try{
                Call("SendDoubao",form,prompt,token);
                throw new Exception("submitted in tray");
            }catch(TargetInvocationException e){
                if(!(e.InnerException is InvalidOperationException)||!e.InnerException.Message.Contains("托盘"))throw;
            }
            Check(evaluate("fixture.sent.length===0&&!document.querySelector('.ProseMirror').textContent")=="true","hidden editor was altered");
            Console.WriteLine("PASS hidden window blocked before writing");
            return;
        }
        for(int turn=1;turn<=3;turn++){
            var form=WaitForForm(t,"check",token);
            Check(!(bool)Field(form,"HasExtras"),"empty voice icon misidentified as attachment");
            if(turn==1){
                evaluate("let a=document.createElement('span');a.setAttribute('role','img');a.id='photo';a.className='image-preview';a.innerText='image';document.querySelector('#input-engine-container').append(a);");
                Thread.Sleep(300);
                var unsafeForm=WaitForForm(t,"check",token);
                Check((bool)Field(unsafeForm,"HasExtras"),"attachment not detected");
                try{
                    Call("SendDoubao",unsafeForm,prompt,token);
                    throw new Exception("accepted attachment");
                }catch(TargetInvocationException e){
                    if(!(e.InnerException is InvalidOperationException)||!e.InnerException.Message.Contains("附件"))throw;
                }
                Check(evaluate("fixture.sent.length===0&&fixture.inputs===0")=="true","attachment form changed");
                evaluate("document.querySelector('#photo').remove();");
                Thread.Sleep(300);
                form=WaitForForm(t,"check",token);
                Console.WriteLine("PASS voice icon allowed, attachment blocked before typing");
            }
            if(turn==2){
                // Reproduce a previous attempt that filled but did not submit.
                var helper=bridge.Assembly.GetType("IslandDoubaoEditor").GetMethod("Fill",Flags);
                Check((bool)helper.Invoke(null,new object[]{target,Field(form,"Edit"),prompt}),"seed existing draft");
                form=WaitForForm(t,"draft",token);
                Check((bool)Call("DraftMatches",form,prompt),"existing draft mismatch");
                Check(!(bool)helper.Invoke(null,new object[]{target,Field(form,"Edit"),"draft overwrite"}),"repeat fill");
                try{
                    Call("SendDoubao",form,"完全不同的问题",token);
                    throw new Exception("accepted a different draft");
                }catch(TargetInvocationException e){
                    if(!(e.InnerException is InvalidOperationException))throw;
                }
                form=WaitForForm(t,"draft",token);
                Check((bool)Call("DraftMatches",form,prompt)&&evaluate("fixture.sent.length===1 && fixture.unrelated===0")=="true",
                    "foreign prompt overwrote or sent the existing draft");
                Console.WriteLine("PASS mismatched draft refused and unchanged");
            }
            var received=(string)Call("PresentDoubao",form,prompt,token);
            Check(received=="回答 "+turn,"incorrect response: "+(received??"null"));
            Check(evaluate("fixture.sent.length==="+turn+" && fixture.sent.every(q=>q==='今天天气怎么样')"+
                " && fixture.inputs>=6 && fixture.clicks==="+turn+" && fixture.unrelated===0 && fixture.enabled==="+turn+" && fixture.rebuilds===1"+
                " && !document.querySelector('.ProseMirror').textContent")=="true","wrong, duplicate or missing submission "+turn);
            Console.WriteLine("PASS "+new[]{"editor remount and delayed nested send","matching draft submitted exactly once","repeated question returns new answer"}[turn-1]);
        }
        // A previously queued action can arrive as soon as the hidden
        // renderer resumes. The bridge must only read the resulting reply.
        var empty=WaitForForm(t,"check",token);
        var fill=bridge.Assembly.GetType("IslandDoubaoEditor").GetMethod("Fill",Flags);
        Check((bool)fill.Invoke(null,new object[]{target,Field(empty,"Edit"),prompt}),"seed deferred draft");
        Thread.Sleep(950);
        ShowWindow(target,0);
        Thread.Sleep(250);
        Check(!IsWindowVisible(target),"fixture did not hide");
        var queued=WaitForForm(t,"draft",token);
        var deferred=Task.Run(()=>{
            for(int i=0;i<100&&!IsWindowVisible(target);i++)Thread.Sleep(50);
            if(IsWindowVisible(target))evaluate("submit()");
        });
        var result=(string)Call("PresentDoubao",queued,prompt,token);
        deferred.GetAwaiter().GetResult();
        Check(result=="回答 4"&&evaluate("fixture.sent.length===4 && fixture.clicks===3 && fixture.unrelated===0")=="true",
            "re-submitted or lost the deferred turn");
        Console.WriteLine("PASS tray restore with deferred submission captured once");
    }
    [STAThread]static int Main(string[] args){
        SetThreadDpiAwarenessContext(new IntPtr(-4));
        bridge=Assembly.LoadFrom(args[0]).GetType("IslandClientChat",true);
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        int code=1;
        app.Startup+=async delegate{
            var view=new WebView2();
            var win=new Window{ShowInTaskbar=false,ShowActivated=false,WindowStartupLocation=WindowStartupLocation.Manual,
                Left=-29000,Top=-29000,Width=790,Height=600,Content=view};
            try{
                win.Show();
                var options=new CoreWebView2EnvironmentOptions("--force-renderer-accessibility --disable-background-timer-throttling --disable-renderer-backgrounding");
                var env=await CoreWebView2Environment.CreateAsync(null,Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"Fixture"),options);
                await view.EnsureCoreWebView2Async(env);
                var page=view.CoreWebView2;
                page.AddWebResourceRequestedFilter("*",CoreWebView2WebResourceContext.All);
                page.WebResourceRequested+=(s,e)=>e.Response=env.CreateWebResourceResponse(new MemoryStream(Encoding.UTF8.GetBytes(Html)),200,"OK","Content-Type: text/html; charset=utf-8");
                page.Navigate("https://fixture.invalid/");
                await Task.Delay(1300);
                var hwnd=new WindowInteropHelper(win).Handle;
                int pid=(int)page.BrowserProcessId;
                if(args.Length>1&&args[1]=="--hidden"){ShowWindow(hwnd,0);await Task.Delay(550);}
                Func<string,string> evaluate=js=>view.Dispatcher.Invoke(new Func<Task<string>>(()=>page.ExecuteScriptAsync(js))).GetAwaiter().GetResult();
                using(var limit=new CancellationTokenSource(TimeSpan.FromSeconds(50)))
                    await Task.Run(()=>Flow(hwnd,pid,evaluate,limit.Token));
                code=0;
            }catch(Exception e){Console.Error.WriteLine(e.GetBaseException());}
            finally{view.Dispose();win.Close();app.Shutdown();}
        };
        app.Run();return code;
    }
}
