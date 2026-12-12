// .NET Framework STA, no Dock startup, no visible windows, no context-menu or input injection.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

internal static class ToolCheck {
    const BindingFlags Flags=BindingFlags.NonPublic|BindingFlags.Public|BindingFlags.Instance|BindingFlags.Static;
    static Assembly package;
    static string directory;
    static int failures,checks;
    static readonly List<object> events=new List<object>();
    static readonly List<string> removed=new List<string>();
    static readonly HashSet<string> disabled=new HashSet<string>();
    static Type T(string name){return package.GetType(name,true);}
    static object New(string name,params object[] args){return Activator.CreateInstance(T(name),Flags&~BindingFlags.Static,null,args,null);}
    static object Field(object host,string key){return host.GetType().GetField(key,Flags).GetValue(host);}
    static object Prop(object host,string key){return host.GetType().GetProperty(key,Flags).GetValue(host,null);}
    static void Set(object host,string key,object value){host.GetType().GetField(key,Flags).SetValue(host,value);}
    static object Call(object host,string method,params object[] args){
        var type=host as Type??host.GetType();
        return type.GetMethod(method,Flags).Invoke(host is Type?null:host,args);
    }
    static void Verify(bool ok,string why){checks++;if(!ok)throw new Exception(why);}
    static void Test(string name,Action test){
        int baseline=checks;
        try{test();Console.WriteLine("PASS "+name+" ("+(checks-baseline)+")");}
        catch(Exception err){failures++;Console.WriteLine("FAIL "+name+" "+err.GetBaseException().ToString());}
        finally{disabled.Clear();}
    }
    static IDisposable Tools(){
        events.Clear();removed.Clear();
        return (IDisposable)New("IslandTools",(Action)(()=>{}),(Action<object>)(activity=>events.Add(activity)),
            (Action<string>)(id=>removed.Add(id)),(Func<string,bool>)(id=>!disabled.Contains(id)));
    }
    static void Pump(Func<bool> done,int timeout){
        if(done())return;
        var frame=new DispatcherFrame();
        var watch=Stopwatch.StartNew();
        var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(16)};
        timer.Tick+=delegate{if(done()||watch.ElapsedMilliseconds>timeout)frame.Continue=false;};
        timer.Start();Dispatcher.PushFrame(frame);timer.Stop();
        Verify(done(),"dispatcher action timed out after "+timeout+" ms");
    }
    static void Layout(FrameworkElement view){
        view.Measure(new Size(368,310));
        view.Arrange(new Rect(0,0,368,310));view.UpdateLayout();
    }
    static FrameworkElement Page(object host,string id){
        var view=(FrameworkElement)(id=="lyrics"?Call(host,"Page"):Call(host,"Page",id));
        Layout(view);
        var border=(Border)view;
        Verify(view.DesiredSize.Width==368&&view.DesiredSize.Height<=310&&view.DesiredSize.Height>130,"invalid "+id+" bounds");
        Verify(border.Child.DesiredSize.Width<=344&&border.Child.DesiredSize.Height<=296,id+" overflow");
        return view;
    }
    static IEnumerable<DependencyObject> Walk(DependencyObject node){
        yield return node;
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(node);i++)
            foreach(var x in Walk(VisualTreeHelper.GetChild(node,i)))yield return x;
    }
    static bool Has(FrameworkElement page,string label){
        Layout(page);
        return Walk(page).OfType<TextBlock>().Any(t=>t.Text.Contains(label));
    }
    static Button Find(FrameworkElement page,string name){
        Layout(page);
        var hit=Walk(page).OfType<Button>().FirstOrDefault(b=>AutomationProperties.GetName(b)==name||
            name.Equals(b.Content)||b.Content is TextBlock&&((TextBlock)b.Content).Text==name);
        if(hit==null)throw new Exception("Button not found: "+name);
        return hit;
    }
    static void Click(Button button){
        if(!button.IsEnabled)throw new Exception("Disabled button");
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }
    static void TypeText(FrameworkElement page,string text){
        Layout(page);Walk(page).OfType<TextBox>().Single().Text=text;Layout(page);
    }
    static object Seed(object tools,string text){
        var store=Field(tools,"clipStore");
        if(store==null){store=New("IslandClipStore",false);Set(tools,"clipStore",store);}
        var item=New("IslandClip");Set(item,"Text",text);
        return Call(store,"Add",item);
    }
    static void Search(){
        using(var tools=Tools()){
            string source=Path.Combine(directory,"归档-QA-test.txt");
            File.WriteAllText(source,"fixture");
            Call(tools,"Drop",(object)new string[]{source});
            Seed(tools,"QA-test selected text");
            Seed(tools,"QA-test 验证码 123456");
            var page=Page(tools,"search");
            Verify(Has(page,"Windows 设置")&&Has(page,"文件资源管理器"),"launcher shortcuts missing");
            TypeText(page,"qa-TEST");
            Verify(Has(page,"归档-QA-test.txt")&&Has(page,"QA-test selected text"),"local matching");
            Verify(!Has(page,"QA-test 验证码"),"sensitive clipboard item in global results");
            Verify(Find(page,"在资源管理器中定位")!=null,"file locate affordance");
            Verify(Has(page,"在 Windows 中搜索"),"Windows Search fallback");
            disabled.Add("clipboard");TypeText(page,"selected");
            Verify(!Has(page,"QA-test selected text"),"disabled clipboard leaked a result");
            disabled.Add("files");TypeText(page,"归档");
            Verify(!Has(page,"归档-QA-test.txt"),"disabled shelf leaked a result");
            TypeText(page,"");Verify(Has(page,"快速启动"),"empty state");
        }
    }
    static void Clips(){
        // An in-memory store only. Do not read or write the Windows clipboard,
        // open websites, invoke paste, or touch the logged-in user's history.
        using(var tools=Tools()){
            const string url="https://example.org/样例";
            var clip=Seed(tools,url);
            var store=Field(tools,"clipStore");
            var items=(IList)Field(store,"Items");
            var plain=Seed(tools,"plain synthetic item");
            Verify(items.Count==2&&items[0]==plain&&items[1]==clip,"latest first");
            Verify((string)Prop(clip,"Kind")=="链接"&&(string)Prop(plain,"Kind")=="文本","clip types");
            Verify(Seed(tools,"   ")==null&&items.Count==2,"reject blank entries");
            Set(clip,"Star",true);Set(clip,"Note","sample");Set(clip,"Tags","work");
            Verify(Seed(tools,url)==clip&&items.Count==2&&items[0]==clip,"duplicate promoted");
            Verify((bool)Field(clip,"Star")&&(string)Field(clip,"Note")=="sample"&&(string)Field(clip,"Tags")=="work","duplicate retains annotations");
            items.Remove(plain);Call(store,"Save");
            Verify(items.Count==1&&items[0]==clip,"remove only selected entry");
            var pinned=Seed(tools,"keep");Set(pinned,"Pin",true);
            var oldest=Seed(tools,"oldest regular item");
            int capacity=(int)T("IslandClipStore").GetField("Capacity",Flags).GetRawConstantValue();
            for(int i=0;i<capacity;i++)Seed(tools,"fixture "+i);
            Verify(items.Count==capacity&&!items.Contains(oldest)&&items.Contains(clip)&&items.Contains(pinned),"bounded history protects favorites and pins");
            Verify((bool)Call(T("IslandTools"),"Sensitive","验证码 123456")&&!(bool)Call(T("IslandTools"),"Sensitive","plain synthetic item"),"sensitive preview filter");
            var safe=(Uri)Call(T("IslandTools"),"WebAddress",url);
            Verify(safe!=null&&safe.Scheme=="https"&&safe.Host=="example.org","safe web action");
            foreach(var bad in new[]{"file:///C:/example","javascript:demo","ms-settings:","https://a:b@example.org/","https://example.org/a b"})
                Verify(Call(T("IslandTools"),"WebAddress",bad)==null,"unsafe URL "+bad);
        }
    }
    static void Files(){
        using(var tools=Tools()){
            var folder=Directory.CreateDirectory(Path.Combine(directory,"dest")).FullName;
            var file=Path.Combine(directory,"原始内容.txt");
            var duplicate=Path.Combine(folder,Path.GetFileName(file));
            File.WriteAllText(file,"generated fixture");File.WriteAllText(duplicate,"prior");
            var page=Page(tools,"files");
            Verify(!(bool)Prop(tools,"HasFiles"),"initial shelf");
            Call(tools,"Drop",(object)new[]{file,file,"relative.txt"});
            Verify((bool)Prop(tools,"HasFiles")&&((IList)Field(tools,"paths")).Count==1,"drop deduplication");
            Verify(Has(page,"原始内容.txt"),"drop UI");
            Click(Find(page,"移出暂存区"));
            Verify(!(bool)Prop(tools,"HasFiles")&&File.ReadAllText(file)=="generated fixture","shelf removal modified original");
            Call(tools,"Drop",(object)new[]{file,folder});
            Call(tools,"CopyFiles",new[]{file,folder},folder);
            Pump(()=>Field(tools,"copying")==null,5000);
            Verify(File.ReadAllText(duplicate)=="prior","overwrote existing file");
            Verify(File.ReadAllText(Path.Combine(folder,"原始内容 (1).txt"))=="generated fixture","renamed duplicate missing");
            Verify(events.Count>=2&&(string)Field(events[0],"Id")=="transfer"&&(double)Field(events[0],"Progress")==0,"transfer activity");
            Verify(removed.Contains("transfer")&&((string)Field(events.Last(),"Title")).Contains("跳过 1 项"),"skip folder / final activity");
            var source=new CancellationTokenSource();int callbacks=0;
            try{
                Call(T("IslandTools"),"CopyOne",file,folder,source.Token,(Action<double>)(fraction=>{callbacks++;source.Cancel();}));
                throw new Exception("Cancellation was ignored");
            }catch(TargetInvocationException e){if(!(e.InnerException is OperationCanceledException))throw;}
            Verify(callbacks>0&&Directory.GetFiles(folder).Length==2,"cancellation cleanup");
            Click(Find(page,"清空"));Verify(!(bool)Prop(tools,"HasFiles")&&File.Exists(file),"clear removed source");
        }
    }
    static void AI(){
        using(var tools=Tools()){
            var app=New("CatalogApp");
            foreach(string client in new[]{"ChatGPT","Claude","通义千问","DSH","豆包","Kimi","MiniMax","Gemini","Copilot","DeepSeek Harness"}){
                Set(app,"Name",client);
                Verify((bool)Call(T("IslandTools"),"IsAssistant",app),client+" alias");
            }
            Set(app,"Name","NoSuchAssistant");Verify(!(bool)Call(T("IslandTools"),"IsAssistant",app),"AI launcher false positive");
            Set(tools,"provider","account");Set(tools,"probed",true);Set(tools,"accountReady",true);
            int sent=0;string sentText="",sentTo="";
            Set(tools,"DoubaoReady",(Func<bool>)(()=>true));
            Set(tools,"AssistantTransport",(Func<string,string,CancellationToken,System.Threading.Tasks.Task<string>>)((provider,prompt,token)=>{
                sent++;sentText=prompt;sentTo=provider;return System.Threading.Tasks.Task.FromResult("测试回答");
            }));
            var page=Page(tools,"ai");
            var boxes=Walk(page).OfType<TextBox>().ToArray();
            var question=boxes.Single(b=>!b.IsReadOnly);var answer=boxes.Single(b=>b.IsReadOnly);
            Verify(question.TransformToAncestor(page).Transform(new Point()).Y < answer.TransformToAncestor(page).Transform(new Point()).Y,"question must precede answer");
            Verify(question.ActualWidth>185&&answer.ActualHeight>65,"assistant input and answer sizes");
            question.Text="测试问题";Click(Find(page,"发送"));
            Verify(sent==0&&(bool)Field(tools,"confirmSend"),"unconfirmed transmission");
            Click(Find(page,"同意并发送"));
            Verify(sent==1&&sentText=="测试问题"&&answer.Text=="测试回答","return answer");
            question.Text="追问";Click(Find(page,"发送"));
            Verify(sent==2&&sentText.Contains("测试回答")&&sentText.Contains("追问"),"follow up");
            Call(tools,"AssistantOptions");
            Verify(Has(page,"助手设置")&&Find(page,"办公 Agent")!=null,"settings");
            Verify(Find(page,"Claude").IsEnabled,"independent web account available without an app");
            Click(Find(page,"自定义 API"));
            Verify(Find(page,"保存并选用")!=null&&Walk(page).OfType<PasswordBox>().Count()==1,"API configuration");
            foreach(var format in new[]{"OpenAI Chat","OpenAI Responses","Claude Messages","Gemini"})Click(Find(page,format));
            Call(tools,"AssistantOptions");
            Verify(Has(page,"ChatGPT")&&sent==2,"settings no re-submit");
            var channel=T("IslandClientChat");
            foreach(string key in new[]{"qwen","doubao","gemini","copilot","kimi","minimax","claude","deepseek","yuanbao","wenxin","dsh"}){
                var service=Call(channel,"ById",key);
                Verify(service!=null,"service "+key);
                var source=(key=="dsh"?"app:":"web:")+key;
                Set(tools,"provider",source);Set(tools,"consent",null);Call(tools,"ResetChat");
                page=Page(tools,"ai");
                Walk(page).OfType<TextBox>().Single(t=>!t.IsReadOnly).Text="offline "+key;
                Click(Find(page,"发送"));
                if(key=="doubao"){
                    Verify(!(bool)Field(tools,"confirmSend")&&sentTo=="web:doubao"&&sentText=="offline doubao","authorized single-click Doubao");
                    continue;
                }
                Verify((bool)Field(tools,"confirmSend"),"consent "+key);
                int before=sent;
                Click(Find(page,"取消"));Verify(sent==before,"cancel "+key);
                Click(Find(page,"发送"));Click(Find(page,"同意并发送"));
                Verify(sent==before+1&&sentText=="offline "+key&&Walk(page).OfType<TextBox>().Single(t=>t.IsReadOnly).Text=="测试回答","route "+key);
                Verify((string)Field(tools,"consent")==source,"separate consent "+key);
            }
            Verify((string)Call(channel,"Classify",true,false,false,1,1,1)=="login","explicit login");
            Verify((string)Call(channel,"Classify",false,true,false,1,1,1)=="draft","never overwrite drafts");
            Verify((string)Call(channel,"Classify",false,false,false,1,1,1)=="ready","exposed buttons");
            Verify((string)Call(channel,"Classify",false,false,false,2,1,1)=="limited","ambiguous input");
            Verify((string)Call(channel,"Classify",false,false,false,0,0,0)=="limited","missing controls not logged out");
            var previousRows=new[]{"question","answer"};
            Verify((bool)Call(channel,"IsNewPair","",new string[0],"list",previousRows),"first Doubao pair");
            Verify((bool)Call(channel,"IsNewPair","list",previousRows,"list",new[]{"question","answer","next","reply"}),"new Doubao response");
            Verify((bool)Call(channel,"IsNewPair","list",previousRows,"list",new[]{"answer","next","reply"}),"virtualized prior rows");
            Verify(!(bool)Call(channel,"IsNewPair","list",previousRows,"list",previousRows),"old reply ignored");
            Verify(!(bool)Call(channel,"IsNewPair","list",previousRows,"other",new[]{"answer","next","reply"}),"switched conversation");
            Verify(!(bool)Call(channel,"IsNewPair","list",previousRows,"list",new[]{"question","answer","next"}),"incomplete row ignored");
            Verify(!(bool)Call(channel,"IsNewPair","list",previousRows,"list",new[]{"answer","next","reply","foreign","other"}),"more than one new pair");
            Verify(!(bool)Call(channel,"IsNewPair","list",previousRows,"list",new[]{"question","answer","next","answer"}),"reused row ignored");
            Verify((bool)Call(channel,"Exact","line\r\n two\n","line\n two"),"editor line endings");
            Verify(!(bool)Call(channel,"Exact","a b","a  b"),"draft must match internal spaces");
            Verify(!(bool)Call(channel,"Exact","draft+prompt","prompt"),"draft must match exactly");
            Set(tools,"provider","app:doubao");Set(tools,"consent",null);Call(tools,"ResetChat");
            Set(tools,"DoubaoReady",(Func<bool>)(()=>false));
            page=Page(tools,"ai");int start=sent;
            Verify((string)Field(tools,"provider")=="web:doubao","migrate legacy desktop selection");
            Verify(!(bool)Call(T("IslandTools"),"CanTry",Call(channel,"ById","doubao"),"ready"),"never use native Doubao");
            Walk(page).OfType<TextBox>().Single(t=>!t.IsReadOnly).Text="first";
            Click(Find(page,"发送"));
            Verify(sent==start&&Find(page,"登录豆包")!=null,"unlinked stays in island");
            Call(tools,"ResetAfterLogin","doubao");
            Set(tools,"DoubaoReady",(Func<bool>)(()=>true));
            page=Page(tools,"ai");
            Verify(sent==start&&Walk(page).OfType<TextBox>().Single(t=>!t.IsReadOnly).Text=="first","login preserves unsent question");
            foreach(string item in new[]{"first","second"}){
                Walk(page).OfType<TextBox>().Single(t=>!t.IsReadOnly).Text=item;
                Click(Find(page,"发送"));
                Verify(!(bool)Field(tools,"confirmSend")&&sentTo=="web:doubao","only background Doubao");
                Verify(sent==++start&&sentText.EndsWith(item)&&((item=="first")==!sentText.Contains("测试回答")),"exactly one new turn");
            }
            var doubao=Call(channel,"ById","doubao");
            Verify(!(bool)Call(doubao,"Matches","Doubao.exe","another publisher"),"unrelated publisher");
            var parts=New("IslandClientChat+Stream","new prompt");
            Call(parts,"Add",false,"old response");Call(parts,"Add",true,"复制");
            Verify(Prop(parts,"Answer")==null,"no previous answers");
            Call(parts,"Add",false,"new prompt");Call(parts,"Add",false,"new response");
            Verify(Prop(parts,"Answer")==null,"no incomplete answers");
            Call(parts,"Add",true,"复制回答");Verify((string)Prop(parts,"Answer")=="new response","new answer only");
            Set(tools,"provider","office");Set(tools,"agent",true);int priorCount=sent;
            page=Page(tools,"ai");
            Walk(page).OfType<TextBox>().Single(t=>!t.IsReadOnly).Text="创建 Excel 预算表：项目,金额；交通,120";
            Click(Find(page,"预览"));
            Verify(Field(tools,"proposal")!=null&&Find(page,"确认创建")!=null&&sent==priorCount,"local preview");
            Click(Find(page,"取消"));Verify(Field(tools,"proposal")==null&&String.IsNullOrEmpty((string)Field(tools,"document")),"cancel");
            Call(tools,"StopAssistant");
            Verify(Field(tools,"assistantPane")==null&&((IList)Field(tools,"conversation")).Count==0,"forgot dialogue");
        }
    }
    static void Graph(){
        using(var host=(IDisposable)New("IslandExtras")){
            var page=Page(host,"graph");
            TypeText(page,"-2^2+2(5)+cos(0)");Verify(Has(page,"=  7"),"calculator precedence");
            TypeText(page,"1+");Verify(Has(page,"检查算式"),"invalid formula");
            Click(Find(page,"sin(x)"));Click(Find(page,"＋"));
            Verify(Has(page,"x ∈ [−3, 3]"),"zoom");
            var curve=Walk(page).OfType<System.Windows.Shapes.Path>().FirstOrDefault(p=>p.Data is StreamGeometry);
            Verify(curve!=null&&curve.Data.Bounds.Width>330&&curve.Data.Bounds.Height>90,"rendered curve");
            Func<string,Func<double,double>> parse=expression=>(Func<double,double>)Call(T("IslandExtras+Formula"),"Parse",expression);
            Verify(parse("2^3^2")(0)==512,"right-associative power");
            Verify(Math.Abs(parse("sqrt(x^2)+sin(pi/2)+log(100)")(3)-6)<.0001,"math functions");
            foreach(string invalid in new[]{"","1..2","unknown(3)","2;3","5+",new string('(',148)}){
                try{parse(invalid);throw new Exception("bad input accepted");}
                catch(TargetInvocationException ex){Verify(ex.InnerException is FormatException,"input validation");}
            }
        }
    }
    static void Kit(){
        using(var host=(IDisposable)New("IslandExtras")){
            var page=Page(host,"kit");TypeText(page,"1.609344");
            Verify(Has(page,"1 英里"),"kilometres to miles");
            Click(Find(page,"反向换算"));TypeText(page,"1");
            Verify(Has(page,"1.609344 千米"),"reverse conversion");
            Click(Find(page,"反向换算"));
            foreach(var unit in new[]{"千米 → 英里","米 → 英尺","厘米 → 英寸","千克 → 磅"})Click(Find(page,unit));
            TypeText(page,"0");Verify(Has(page,"32 华氏"),"temperature");
            TypeText(page,"oops");Verify(Has(page,"请输入有效数字"),"invalid unit");
            Click(Find(page,"色值转换"));TypeText(page,"#A8F");
            Verify(Has(page,"170, 136, 255"),"HEX shorthand");TypeText(page,"95,230,197");
            Verify(Has(page,"#5FE6C5"),"RGB to HEX");TypeText(page,"300 1 1");
            Verify(Has(page,"输入 #RGB"),"invalid RGB");
        }
    }
    static void Games(){
        using(var host=(IDisposable)New("IslandExtras")){
            var page=Page(host,"games");var a=Find(page,"卡片 1");var b=Find(page,"卡片 2");
            Click(a);Verify(!"•".Equals(a.Content),"turn card");
            Click(b);Verify(Has(page,"尝试 1 次"),"pair attempt");
            if(a.Content.Equals(b.Content))Verify(!a.IsEnabled&&!b.IsEnabled,"match");
            else Pump(()=>"•".Equals(a.Content)&&"•".Equals(b.Content),1500);
            Click(Find(page,"记忆翻牌"));Verify(Has(page,"0 / 6"),"restart");
            Click(Find(page,"反应挑战"));var button=Find(page,"点按开始");Click(button);Click(button);
            Verify(((string)button.Content).Contains("太早"),"early press");
            Click(button);Pump(()=>"现在点！".Equals(button.Content),4700);
            Click(button);Verify(((string)button.Content).Contains("ms")&&Has(page,"本次最佳"),"timed reaction");
        }
    }
    static void Lyrics(){
        using(var host=(IDisposable)New("IslandLyrics")){
            var page=Page(host,"lyrics");
            string fixture="[ar:Test]\n[offset:500]\n[00:00.50]开始\n[00:01.50][01:10.930]副歌\n[00:01.50]Chorus\n[02:01.00]\n[02:02]尾声";
            var file=Path.Combine(directory,"demo.lrc");
            File.WriteAllText(file,fixture,new UTF8Encoding(false));
            string name="QA-"+Guid.NewGuid().ToString("N");
            Action<double?> move=seconds=>Call(host,"Update",name,"Synthetic",seconds,true);
            move(0);Call(host,"Load",file,false); // no Save or association writes
            Pump(()=>Prop(host,"Current")!=null,3000);
            Verify((string)Prop(host,"Current")=="开始","offset");
            move(1);Verify((string)Prop(host,"Current")=="副歌\nChorus","bilingual");
            Verify(Has(page,"正在同步"),"lyrics page");
            move(121);Verify(Prop(host,"Current")==null,"silent interval");
            move(71);Verify((string)Prop(host,"Current")=="副歌","multi-timestamp / seek");
            move(null);Verify(Prop(host,"Current")==null&&Has(page,"没有提供进度"),"unknown progress");
            Call(host,"Update",name+"2","Synthetic",0.0,false);
            Verify(Prop(host,"Current")==null&&((IList)Field(host,"lines")).Count==0,"song change");
            File.WriteAllText(file,fixture,Encoding.GetEncoding(54936));
            var lines=(IList)Call(T("IslandLyrics"),"ReadFile",file);
            Verify(lines.Count==5&&(string)Field(lines[0],"Text")=="开始","GB18030 lyrics");
        }
    }
    [STAThread] public static int Main(string[] args){
        try{
            package=Assembly.LoadFrom(args[0]);directory=args[1];
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
            Console.WriteLine("Loaded "+package.FullName);
            Test("search",Search);Test("clipboard (in-memory fixtures)",Clips);Test("files",Files);
            Test("graph",Graph);Test("kit",Kit);Test("games",Games);Test("lyrics",Lyrics);Test("AI discovery",AI);
            Console.WriteLine("Result: "+checks+" checks, "+failures+" failed groups.");
            return failures==0?0:1;
        }catch(Exception ex){Console.WriteLine(ex.ToString());return 2;}
    }
}
