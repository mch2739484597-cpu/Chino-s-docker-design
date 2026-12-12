using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

// Use the same catalogue, tablet rules and launch animation as the main Dock.
internal sealed partial class Dock {
    internal void IslandOpen(string target,string arguments){Launch(target,arguments);}
    internal IEnumerable<CatalogApp> IslandPins(){
        return pins.Select(path=>new CatalogApp{Name=PinName(path),Target=path});
    }
    internal void IslandCatalog(FrameworkElement owner,Action<List<CatalogApp>> update){
        owner.Loaded+=delegate{
            CatalogChanged-=update;CatalogChanged+=update;
            if(catalog!=null)update(catalog);
            WarmCatalog();
        };
        owner.Unloaded+=delegate{CatalogChanged-=update;};
    }
}

internal sealed partial class IslandTools {
    static Dock Host {get{return Application.Current==null?null:Application.Current.MainWindow as Dock;}}
    void OpenTarget(string path,string arguments=""){
        if(disposed||Host==null)return;
        close();Host.IslandOpen(path,arguments);
    }
    static bool Matches(string name,string query){
        return !String.IsNullOrEmpty(name)&&name.IndexOf(query,StringComparison.CurrentCultureIgnoreCase)>=0;
    }
    static readonly HashSet<string> DocumentTypes=new HashSet<string>(StringComparer.OrdinalIgnoreCase){
        ".txt",".md",".pdf",".docx",".xlsx",".pptx",".png",".jpg",".jpeg",".bmp",".webp",".gif",".mp3",".flac",".mp4",".mov"
    };
    static List<string> QuickFiles(){
        var results=new List<string>();
        var folders=new[]{Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),"Downloads"),
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)};
        foreach(var folder in folders){
            try{
                if(String.IsNullOrEmpty(folder)||folder.StartsWith(@"\\"))continue;
                foreach(var path in Directory.EnumerateFileSystemEntries(folder).Take(800)){
                    if(path.EndsWith(".lnk",StringComparison.OrdinalIgnoreCase)||path.EndsWith(".url",StringComparison.OrdinalIgnoreCase))continue;
                    try{if((File.GetAttributes(path)&(FileAttributes.Hidden|FileAttributes.System))==0)results.Add(path);}
                    catch(IOException){}catch(UnauthorizedAccessException){}
                }
            }catch(Exception){}
        }
        return results;
    }
    FrameworkElement SearchPage(){
        var box=new StackPanel();var query=new TextBox();var list=new StackPanel();
        var scroll=Scroll(list,239);
        var applications=new List<CatalogApp>();var files=new List<string>();
        var pinned=Host==null?new List<CatalogApp>():Host.IslandPins().ToList();
        Action first=null;
        Action all=()=>{
            var value=query.Text.Trim();
            if(value.Length==0){close();ShellBars.Shortcut(0x5b,0x53);}
            else OpenTarget("search-ms:query="+Uri.EscapeDataString(value));
        };
        var search=Field(query,"搜索应用、文件和已收录的文字",Blue);
        box.Children.Add(Row(search,Icon("使用 Windows 搜索","\uE721",Blue,all)));
        box.Children.Add(scroll);
        Action redraw=()=>{
            string q=query.Text.Trim();
            list.Children.Clear();scroll.ScrollToHome();first=null;
            Action<string,string,string,Brush,Action> add=(title,glyph,detail,color,run)=>{
                if(first==null)first=run;
                list.Children.Add(Item(title,glyph,detail,color,run));
            };
            if(q.Length==0){
                var heading=Label("快速启动",Sub,12);heading.Margin=new Thickness(8,7,0,3);list.Children.Add(heading);
                foreach(var pin in pinned.Take(6))add(pin.Name,"\uE840",null,Blue,()=>OpenTarget(pin.Target));
                add("文件资源管理器","\uE8B7",null,Gold,()=>OpenTarget("explorer.exe"));
                add("Windows 设置","\uE713",null,Blue,()=>OpenTarget("ms-settings:"));
                add("Windows 搜索","\uE721",null,Sub,all);
                return;
            }
            var apps=pinned.Concat(applications).Where(a=>Matches(a.Name,q))
                .OrderByDescending(a=>a.Name.StartsWith(q,StringComparison.CurrentCultureIgnoreCase))
                .GroupBy(a=>a.Name,StringComparer.CurrentCultureIgnoreCase).Select(g=>g.First()).Take(12);
            foreach(var app in apps)add(app.Name,"\uE71D","应用",Blue,()=>OpenTarget(app.Target));
            var results=files.AsEnumerable();
            if(enabled("files"))results=paths.Concat(results);
            foreach(var file in results.Distinct(StringComparer.OrdinalIgnoreCase).Where(p=>Matches(Path.GetFileName(p),q)).Take(10)){
                // Only launch documents directly. Executables and scripts are located in Explorer.
                Action locate=()=>OpenTarget("explorer.exe","/select,\""+file+"\"");
                if(DocumentTypes.Contains(Path.GetExtension(file))){
                    Action open=()=>OpenTarget(file);
                    if(first==null)first=open;
                    var result=Item(Path.GetFileName(file),"\uE8A5","打开文件 · "+Path.GetDirectoryName(file),Gold,open);
                    list.Children.Add(Row(result,Icon("在资源管理器中定位","\uE8B7",Gold,locate)));
                }else add(Path.GetFileName(file),"\uE8B7","定位文件 · "+Path.GetDirectoryName(file),Gold,locate);
            }
            if(enabled("clipboard")&&clipStore!=null){
                foreach(var clip in clipStore.Items.Where(c=>Matches(c.Text,q)&&!Sensitive(c.Text)).OrderByDescending(c=>c.Star).Take(6)){
                    add(SingleLine(clip.Text),"\uE8C8","复制 · 已收录文字",Mint,()=>{
                        var hint=Label(null,Mint);CopyText(clip.Text,hint);list.Children.Insert(0,hint);scroll.ScrollToHome();
                    });
                }
            }
            add("在 Windows 中搜索「"+SingleLine(q)+"」","\uE721","查找更多本地结果",Sub,all);
        };
        query.TextChanged+=async delegate{
            redraw();
            if(query.Text.Trim().Length>0&&liveClipboard&&clipStore==null&&enabled("clipboard")&&!disposed){
                await History();
                if(box.IsLoaded&&!disposed&&enabled("clipboard"))redraw();
            }
        };
        query.KeyDown+=(s,e)=>{
            if(e.Key==Key.Enter&&first!=null){e.Handled=true;first();}
            else if(e.Key==Key.Down){e.Handled=true;list.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));}
        };
        if(Host!=null)Host.IslandCatalog(box,apps=>{applications=apps;redraw();});
        box.Loaded+=async delegate{
            files=await Task.Run(()=>QuickFiles());
            if(box.IsLoaded&&!disposed&&query.Text.Trim().Length>0)redraw();
        };
        redraw();return box;
    }

    [DataContract] sealed class ModelList {
        [DataMember] public Model[] models {get;set;}
    }
    [DataContract] sealed class Model {
        [DataMember] public string name {get;set;}
        [DataMember] public string remote_model {get;set;}
        [DataMember] public string remote_host {get;set;}
        [DataMember] public long size {get;set;}
    }
    [DataContract] sealed class Message {
        [DataMember] public string content {get;set;}
        [DataMember] public string role {get;set;}
    }
    [DataContract] sealed class ChatRequest {
        [DataMember] public string model {get;set;}
        [DataMember] public Message[] messages {get;set;}
        [DataMember] public bool stream {get;set;}
    }
    [DataContract] sealed class ChatResult {
        [DataMember] public Message message {get;set;}
    }
    static async Task<T> LocalOllama<T>(ChatRequest chat,CancellationToken token){
        // Never send prompts via a system proxy or follow redirects to another host.
        using(var http=new HttpClient(new HttpClientHandler{UseProxy=false,AllowAutoRedirect=false}))
        using(var req=new HttpRequestMessage(chat==null?HttpMethod.Get:HttpMethod.Post,
            "http://127.0.0.1:11434/api/"+(chat==null?"tags":"chat"))){
            http.MaxResponseContentBufferSize=1024*1024;
            http.Timeout=TimeSpan.FromSeconds(chat==null?5:120);
            if(chat!=null){
                using(var bytes=new MemoryStream()){
                    new DataContractJsonSerializer(typeof(ChatRequest)).WriteObject(bytes,chat);
                    req.Content=new ByteArrayContent(bytes.ToArray());
                    req.Content.Headers.ContentType=new System.Net.Http.Headers.MediaTypeHeaderValue("application/json");
                }
            }
            using(var response=await http.SendAsync(req,token).ConfigureAwait(false)){
                response.EnsureSuccessStatusCode();
                using(var data=await response.Content.ReadAsStreamAsync().ConfigureAwait(false)){
                    return (T)new DataContractJsonSerializer(typeof(T)).ReadObject(data);
                }
            }
        }
    }
}
