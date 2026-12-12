using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;

// Test mode compiles out the network transports. All requests terminate here.
internal static class IslandApiTests {
    const string Key="fake-key-76b71";
    const string Prompt="测试 \"明天\"\n下一行<&> 🍁";
    static int checks;
    static void Check(bool ok,string name){
        if(!ok)throw new Exception(name);
        checks++;
    }
    sealed class Mock:HttpMessageHandler {
        internal int count;
        internal string url,bearer,anthropic,version,google;
        internal XmlElement payload;
        internal HttpStatusCode code=HttpStatusCode.OK;
        internal string reply;
        internal bool hang,networkError,streamed;
        static string Header(HttpRequestMessage request,string header){
            return request.Headers.Contains(header)?request.Headers.GetValues(header).Single():null;
        }
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token){
            count++;
            if(networkError)throw new HttpRequestException("Do not print "+Key+" "+Prompt);
            if(hang)await Task.Delay(15000,token);
            url=request.RequestUri.AbsoluteUri;
            bearer=Header(request,"Authorization");
            anthropic=Header(request,"x-api-key");
            version=Header(request,"anthropic-version");
            google=Header(request,"x-goog-api-key");
            var bytes=await request.Content.ReadAsByteArrayAsync();
            var doc=new XmlDocument{XmlResolver=null};
            using(var reader=JsonReaderWriterFactory.CreateJsonReader(bytes,XmlDictionaryReaderQuotas.Max))doc.Load(reader);
            payload=doc.DocumentElement;
            Check(request.Method==HttpMethod.Post&&request.Content.Headers.ContentType.MediaType=="application/json","POST");
            Check(!url.Contains(Key)&&!payload.InnerText.Contains(Key),"no secrets outside headers");
            var response=new HttpResponseMessage(code);
            if(code==HttpStatusCode.Redirect)response.Headers.Location=new Uri("https://other.invalid/");
            if(streamed)response.Content=new StreamContent(new Streaming(Encoding.UTF8.GetBytes(reply)));
            else response.Content=new StringContent(reply,Encoding.UTF8,"application/json");
            return response;
        }
    }
    sealed class Streaming:MemoryStream {
        internal Streaming(byte[] bytes):base(bytes){}
        public override bool CanSeek{get{return false;}}
    }
    static string Run(IslandApi api,CancellationToken token=default(CancellationToken)){
        return api.Ask(Prompt,token).GetAwaiter().GetResult();
    }
    static string Reject(Action f){
        try{f();}
        catch(InvalidOperationException ex){
            Check(ex.InnerException==null&&!ex.ToString().Contains(Key)&&!ex.ToString().Contains(Prompt)&&
                !ex.Message.Contains("invalid"),"sanitized exception");
            return ex.Message;
        }
        throw new Exception("Expected rejection");
    }
    static int Main(){
        var mock=new Mock();
        using(var client=new HttpClient(mock)){
            var api=new IslandApi{TestClient=client,Url="https://provider.invalid",Model="foo",Key=Key};
            var suffixes=new[]{"v1/chat/completions","v1/responses","v1/messages","v1beta/models/foo:generateContent"};
            var replies=new[]{
                "{\"choices\":[{\"message\":{\"role\":\"assistant\",\"content\":\"回答\",\"reasoning_content\":\"ignore\"}}]}",
                "{\"error\":null,\"status\":\"completed\",\"output\":[{\"type\":\"reasoning\",\"text\":\"ignore\"},{\"type\":\"message\",\"role\":\"assistant\",\"content\":[{\"type\":\"output_text\",\"text\":\"回答\"}]}]}",
                "{\"content\":[{\"type\":\"thinking\",\"thinking\":\"ignore\"},{\"type\":\"text\",\"text\":\"回答\"}]}",
                "{\"candidates\":[{\"content\":{\"role\":\"model\",\"parts\":[{\"thought\":true,\"text\":\"ignore\"},{\"text\":\"回答\"}]}}]}"
            };
            for(int i=0;i<4;i++){
                api.Format=i;mock.reply=replies[i];api.Validate();
                Check(Run(api)=="回答","protocol "+i);
                var payload=mock.payload;
                Check(mock.url=="https://provider.invalid/"+suffixes[i],"endpoint "+i);
                Check(mock.anthropic==(i==2?Key:null)&&mock.version==(i==2?"2023-06-01":null)&&
                    mock.bearer==(i<2?"Bearer "+Key:null)&&mock.google==(i==3?Key:null),"headers "+i);
                if(i<3)Check(payload["model"].InnerText=="foo"&&payload["stream"].InnerText=="false","non-stream");
                if(i==0||i==2)Check(payload["messages"]["item"]["content"].InnerText==Prompt,"message");
                if(i==1)Check(payload["input"].InnerText==Prompt&&payload["store"].InnerText=="false","responses");
                if(i==2)Check(payload["max_tokens"].InnerText=="4096","token cap");
                if(i==3)Check(payload["contents"]["item"]["parts"]["item"]["text"].InnerText==Prompt&&payload["model"]==null,"parts");
            }
            api.Url="https://example.invalid/v1/models/{model}:generateContent";api.Model="models/gemini-1.0";
            Check(Run(api)=="回答"&&mock.url.EndsWith("/v1/models/gemini-1.0:generateContent"),"Gemini placeholder");
            api.Url="https://example.invalid/v1/models/other:generateContent";Reject(api.Validate);
            api.Model="../model";Reject(api.Validate);
            api.Model="a/model:latest";api.Format=0;api.Key=null;
            api.Url="http://127.0.0.1:11434/v1";mock.reply=replies[0];
            Check(Run(api)=="回答"&&mock.url=="http://127.0.0.1:11434/v1/chat/completions"&&mock.bearer==null,"loopback");
            api.Url="http://localhost:1234/abc/v3/";Run(api);Check(mock.url.EndsWith("/abc/v3/chat/completions"),"version prefix");
            api.Url="http://[::1]/models/local/";Run(api);Check(mock.url.EndsWith("/models/local/chat/completions"),"IPv6 local");
            api.Url="https://example.invalid/proxy/";Run(api);Check(mock.url.EndsWith("/proxy/chat/completions"),"custom prefix");
            api.Url="https://example.invalid/complete";Run(api);Check(mock.url==api.Url,"custom endpoint");
            api.Url="https://example.invalid/v1/chat/completions?api-version=2025-01-01";Run(api);Check(mock.url==api.Url,"version parameter");
            api.Key=Key;
            foreach(var bad in new[]{"","relative","http://test.invalid","ftp://localhost","http://localhost.evil.invalid/v1",
                "http://127.0.0.1.evil.invalid/v1","https://user:password@test.invalid","https://@test.invalid","https://test.invalid#",
                "https://test.invalid#token","https://test.invalid?api_key="+Key,"https://test.invalid?%74oken=z",
                "https://test.invalid?api-version=abc&token=z","https://test.invalid/"+Key,"https://test.invalid/%0d%0a",
                "https://test.invalid/sk-credential/path","https://test.invalid/api%3Fkey=secret","https://test.invalid/v1/messages"}){
                api.Url=bad;Reject(api.Validate);
            }
            api.Url="https://test.invalid";api.Key="ok\r\nX-Other: hello";Reject(api.Validate);
            api.Key=Key;api.Format=-1;Reject(api.Validate);api.Format=4;Reject(api.Validate);
            api.Format=0;api.Model="";Reject(api.Validate);api.Model="qwen";api.Validate();
            foreach(var code in new[]{301,302,307,401,403,404,429,500}){
                int count=mock.count;mock.code=(HttpStatusCode)code;mock.reply=Key;Reject(()=>Run(api));
                Check(mock.count==count+1,"no retries");
            }
            mock.code=HttpStatusCode.OK;
            foreach(var bad in new[]{"",Key,"no",replies[0].Replace("回答",Key),replies[0].Replace("回答",new string('m',65001)),
                "{\"error\":{\"message\":\""+Key+"\"}}","{\"choices\":[]}",replies[0].Replace("assistant","user"),
                new string('q',512*1024+1)}){mock.reply=bad;Reject(()=>Run(api));}
            mock.streamed=true;Check(Reject(()=>Run(api)).Contains("过大"),"stream byte limit");mock.streamed=false;
            mock.networkError=true;Reject(()=>Run(api));mock.networkError=false;
            mock.hang=true;api.TimeLimit=70;Check(Reject(()=>Run(api)).Contains("超时"),"deadline");
            api.TimeLimit=2500;
            using(var stop=new CancellationTokenSource(75)){
                bool cancelled=false;
                try{Run(api,stop.Token);}catch(OperationCanceledException){cancelled=true;}
                Check(cancelled,"caller cancellation");
            }
            Console.WriteLine("PASS {0} checks, 4 protocols, URL rules, authentication, privacy, limits, cancellation. All transports mocked.",checks);
            return 0;
        }
    }
}
