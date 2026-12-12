using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;

// One explicit user-selected provider per request. The client has no access
// to stored keys, browser sessions, app cookies, clipboard or conversation logs.
internal sealed class IslandApi {
    internal string Url,Model,Key;
    internal int Format; // Chat Completions, Responses, Messages, generateContent
    const int MaxBytes=512*1024,MaxText=65000;
    static readonly Regex Version=new Regex(@"/v[0-9]+(?:\.[0-9]+)?(?:alpha|beta)?[0-9]*\z",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    static readonly Regex GeminiModel=new Regex(@"\A[A-Za-z0-9][A-Za-z0-9_.-]{0,199}\z");
    // A version parameter is used by some deployed endpoints. All other
    // parameters, including encoded keys and signed query strings, are refused.
    static readonly Regex ApiVersion=new Regex(@"\A\?api-version=[A-Za-z0-9._-]{1,40}\z");
    static readonly Regex SecretPath=new Regex(@"(?:^|/)(?:sk-|gsk_|AIza|bearer[ +]|api[_-]?key[=/]|token[=/])",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    sealed class Problem:InvalidOperationException {internal Problem(string message):base(message){}}
    sealed class Options {
        internal Uri Endpoint;
        internal bool Local;
        internal string Key,Model;
        internal int Format;
    }
#if CHINO_API_TEST
    internal HttpClient TestClient;
    internal int TimeLimit=90000;
#else
    const int TimeLimit=90000;
    static readonly HttpClient LocalClient=Client(false),RemoteClient=Client(true);
    static HttpClient Client(bool proxy){
        return new HttpClient(new HttpClientHandler{
            AllowAutoRedirect=false,UseCookies=false,UseDefaultCredentials=false,UseProxy=proxy,
            AutomaticDecompression=DecompressionMethods.Deflate|DecompressionMethods.GZip
        }){Timeout=Timeout.InfiniteTimeSpan};
    }
#endif
    internal void Validate(){Resolve();}
    Options Resolve(){
        try{
            int format=Format;
            if(format<0||format>3)throw new Problem("请选择接口协议。");
            string model=(Model??"").Trim(),key=Key??"",url=(Url??"").Trim();
            if(model.Length<1||model.Length>240||model.Any(Char.IsControl))
                throw new Problem("请填写有效的模型名称。");
            if(key.Length>4096||key.Any(c=>c<'!'||c>'~'))throw new Problem("密钥不能含空格、换行或特殊字符。");
            if(format==3){
                if(model.StartsWith("models/",StringComparison.Ordinal))model=model.Substring(7);
                if(!GeminiModel.IsMatch(model))throw new Problem("请填写 Gemini 模型名。");
                url=url.Replace("{model}",model);
            }
            Uri uri;
            if(url.Length==0||url.Length>2048||url.Any(c=>Char.IsControl(c)||Char.IsWhiteSpace(c))||
                url.IndexOfAny(new[]{'\\','#','@'})>=0||!Uri.TryCreate(url,UriKind.Absolute,out uri)||
                !uri.IsWellFormedOriginalString()||uri.Host.Length==0||uri.UserInfo.Length!=0||uri.Port==0||
                (uri.Query.Length!=0&&!ApiVersion.IsMatch(uri.Query)))
                throw new Problem("请填写有效的接口地址，勿包含账号、密钥或查询参数。");
            string decoded=Uri.UnescapeDataString(url);
            if(SecretPath.IsMatch(decoded)||decoded.Any(Char.IsControl)||decoded.Contains("@")||decoded.Contains("#")||
                decoded.Contains("\\")||decoded.Contains("%")||Uri.UnescapeDataString(uri.AbsolutePath).Contains("?")||
                (key.Length>=8&&decoded.IndexOf(key,StringComparison.Ordinal)>=0))
                throw new Problem("接口地址不可包含密钥，请单独填写。");
            IPAddress address;
            bool local=uri.Host.Equals("localhost",StringComparison.OrdinalIgnoreCase)||
                IPAddress.TryParse(uri.Host.Trim('[',']'),out address)&&IPAddress.IsLoopback(address);
            if(uri.Scheme!="https"&&!(local&&uri.Scheme=="http"))
                throw new Problem("远程接口必须使用 HTTPS，HTTP 仅限本机。");
            // A bare origin gets the standard API version. A version or custom
            // directory ending in / is a prefix. Preserve other endpoint paths.
            string path=uri.AbsolutePath.TrimEnd('/');
            if(path.Length==0)path=format==3?"/v1beta":"/v1";
            string suffix=new[]{"/chat/completions","/responses","/messages","/models/"+model+":generateContent"}[format];
            if(path.EndsWith(":generateContent",StringComparison.Ordinal)){
                int marker=path.LastIndexOf("/models/",StringComparison.Ordinal);
                if(format!=3||marker>=0&&!path.EndsWith(suffix,StringComparison.Ordinal))
                    throw new Problem("接口地址中的 Gemini 模型与所选模型不一致。");
            }else if(path.EndsWith("/chat/completions",StringComparison.Ordinal)||
                path.EndsWith("/responses",StringComparison.Ordinal)||path.EndsWith("/messages",StringComparison.Ordinal)){
                if(!path.EndsWith(suffix,StringComparison.Ordinal))throw new Problem("接口路径与所选协议不一致。");
            }else if(Version.IsMatch(path)||uri.AbsolutePath.EndsWith("/",StringComparison.Ordinal)){
                uri=new Uri(uri.GetLeftPart(UriPartial.Authority)+path+suffix+uri.Query);
            }
            return new Options{Format=format,Model=model,Key=key,Endpoint=uri,Local=local};
        }catch(Problem){throw;}
        catch(Exception){throw new Problem("请检查模型和接口地址。");}
    }

    [DataContract] sealed class Body {
        [DataMember(EmitDefaultValue=false)] public string model,input;
        [DataMember(EmitDefaultValue=false)] public Message[] messages,contents;
        [DataMember(EmitDefaultValue=false)] public bool? stream;
        [DataMember(EmitDefaultValue=false)] public int max_tokens;
        [DataMember(EmitDefaultValue=false)] public bool? store;
    }
    [DataContract] sealed class Message {
        [DataMember] public string role="user";
        [DataMember(EmitDefaultValue=false)] public string content;
        [DataMember(EmitDefaultValue=false)] public Part[] parts;
    }
    [DataContract] sealed class Part {[DataMember] public string text;}

    static void Fill(HttpRequestMessage request,Options options,string prompt){
        var body=new Body{model=options.Model,stream=false};
        if(options.Format==3){
            body.model=null;body.stream=null;
            body.contents=new[]{new Message{parts=new[]{new Part{text=prompt}}}};
            if(options.Key.Length>0)request.Headers.Add("x-goog-api-key",options.Key);
        }else{
            if(options.Format==1){body.input=prompt;body.store=false;}
            else body.messages=new[]{new Message{content=prompt}};
            if(options.Format==2){
                body.max_tokens=4096;
                request.Headers.Add("anthropic-version","2023-06-01");
                if(options.Key.Length>0)request.Headers.Add("x-api-key",options.Key);
            }else if(options.Key.Length>0)request.Headers.Authorization=new AuthenticationHeaderValue("Bearer",options.Key);
        }
        using(var encoded=new MemoryStream()){
            new DataContractJsonSerializer(typeof(Body)).WriteObject(encoded,body);
            request.Content=new ByteArrayContent(encoded.ToArray());
        }
        request.Content.Headers.ContentType=new MediaTypeHeaderValue("application/json"){CharSet="utf-8"};
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
    }

    static string Text(XmlElement node,string field){
        var v=node==null?null:node[field];return v!=null&&v.GetAttribute("type")=="string"?v.InnerText:null;
    }
    static IEnumerable<XmlElement> Items(XmlElement container){
        if(container!=null&&container.GetAttribute("type")=="array")
            foreach(XmlNode child in container.ChildNodes){
                var item=child as XmlElement;
                if(item!=null&&item.GetAttribute("type")=="object")yield return item;
            }
    }
    static void Blocks(List<string> output,XmlElement node,string type){
        foreach(var part in Items(node))if(Text(part,"type")==type)output.Add(Text(part,"text"));
    }
    static string Read(byte[] json,Options options){
        var limits=new XmlDictionaryReaderQuotas{MaxDepth=24,MaxStringContentLength=MaxBytes,MaxNameTableCharCount=8192};
        var tree=new XmlDocument{XmlResolver=null,PreserveWhitespace=true};
        using(var reader=JsonReaderWriterFactory.CreateJsonReader(json,limits))tree.Load(reader);
        var root=tree.DocumentElement;
        if(root==null||root.GetAttribute("type")!="object")throw new Problem("接口返回格式与所选协议不匹配。");
        if(root["error"]!=null&&root["error"].GetAttribute("type")!="null")throw new Problem("接口报告错误，请检查模型和设置。");
        var parts=new List<string>();
        switch(options.Format){
            case 0:
                var choice=Items(root["choices"]).FirstOrDefault();
                var message=choice==null?null:choice["message"];
                if(message!=null&&(Text(message,"role")??"assistant")=="assistant"){
                    parts.Add(Text(message,"content"));
                    Blocks(parts,message["content"],"text");
                }
                break;
            case 1:
                if((Text(root,"status")??"completed")!="completed")throw new Problem("本次回复未完成，请缩短问题后重试。");
                foreach(var item in Items(root["output"]))
                    if(Text(item,"type")=="message"&&(Text(item,"role")??"assistant")=="assistant")
                        Blocks(parts,item["content"],"output_text");
                if(parts.Count==0)parts.Add(Text(root,"output_text"));
                break;
            case 2:
                if((Text(root,"role")??"assistant")=="assistant")Blocks(parts,root["content"],"text");
                break;
            case 3:
                var candidate=Items(root["candidates"]).FirstOrDefault();
                var content=candidate==null?null:candidate["content"];
                if(content!=null&&(Text(content,"role")??"model")=="model")
                    foreach(var item in Items(content["parts"]))
                        if(item["thought"]==null||item["thought"].InnerText=="false")parts.Add(Text(item,"text"));
                break;
        }
        string result=String.Join("\n",parts.Where(p=>!String.IsNullOrWhiteSpace(p))).Trim();
        if(result.Length==0)throw new Problem("接口未返回文字，请检查模型和协议。");
        if(result.Length>MaxText)throw new Problem("回复过长，请要求更简短的回答。");
        if(options.Key.Length>=8&&result.Contains(options.Key))throw new Problem("回复包含密钥，已隐藏。");
        return result;
    }
    static string Failure(int status){
        if(status>=300&&status<400)return "已拒绝重定向，请填写最终接口地址。";
        if(status==401||status==403)return "接口鉴权失败，请检查密钥和模型权限。";
        if(status==404)return "未找到接口或模型，请核对地址。";
        if(status==429)return "请求过多或额度不足，请稍后再试。";
        if(status>=500)return "接口服务暂时不可用。";
        return "请求未成功，请检查接口设置。";
    }
    internal async Task<string> Ask(string prompt,CancellationToken token){
        token.ThrowIfCancellationRequested();
        if(String.IsNullOrWhiteSpace(prompt)||prompt.Length>MaxText)throw new Problem("请输入问题并限制长度。");
        var options=Resolve();
#if CHINO_API_TEST
        var client=TestClient;
#else
        var client=options.Local?LocalClient:RemoteClient;
#endif
        using(var stop=CancellationTokenSource.CreateLinkedTokenSource(token)){
            stop.CancelAfter(TimeLimit);
            try{
                using(var request=new HttpRequestMessage(HttpMethod.Post,options.Endpoint)){
                    Fill(request,options,prompt);
                    using(var response=await client.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,stop.Token).ConfigureAwait(false))
                    using(stop.Token.Register(response.Dispose)){
                        if(!response.IsSuccessStatusCode)throw new Problem(Failure((int)response.StatusCode));
                        if(response.Content==null||response.Content.Headers.ContentLength>MaxBytes)
                            throw new Problem("接口回复为空或过大。");
                        using(var stream=await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                        using(var bytes=new MemoryStream()){
                            var chunk=new byte[8192];
                            int count;
                            while((count=await stream.ReadAsync(chunk,0,chunk.Length,stop.Token).ConfigureAwait(false))!=0){
                                if(bytes.Length+count>MaxBytes)throw new Problem("接口回复过大。");
                                bytes.Write(chunk,0,count);
                            }
                            stop.Token.ThrowIfCancellationRequested();
                            string result=Read(bytes.ToArray(),options);
                            stop.Token.ThrowIfCancellationRequested();
                            return result;
                        }
                    }
                }
            }catch(Exception error){
                token.ThrowIfCancellationRequested();
                if(stop.IsCancellationRequested||error is OperationCanceledException)throw new Problem("请求超时，请稍后重试。");
                if(error is Problem)throw;
                if(error is XmlException)throw new Problem("接口回复无效，请检查协议和地址。");
                throw new Problem("无法完成请求，请检查网络和接口设置。");
            }
        }
    }
}
