using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

internal static class OnlineLyricsTests {
    sealed class Fake:HttpMessageHandler {
        internal Func<Uri,string> Reply;
        internal int Count;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token){
            token.ThrowIfCancellationRequested();
            Count++;
            var content=Reply(request.RequestUri);
            return Task.FromResult(content==null?new HttpResponseMessage(HttpStatusCode.NotFound):
                new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(content,Encoding.UTF8,"application/json")});
        }
    }
    static void Verify(bool ok,string name){if(!ok)throw new Exception(name);}
    static void Live(string title,string artist,double duration,string id,string expected){
        var result=OnlineLyrics.Find(title,artist,"",duration,id,CancellationToken.None).GetAwaiter().GetResult();
        Console.WriteLine("Probe {0}, source {1}, LRC size {2}, timestamps {3}",expected,
            result==null?"none":result.Source,result==null?0:result.Lrc.Length,result==null?0:Regex.Matches(result.Lrc,@"\[\d+:\d\d").Count);
        Verify(result!=null&&result.Source==expected,"live source");
    }
    static void Offline(){
        const string sample=@"[00:01]A\n[00:02]B";
        const string record="{\"trackName\":\"Song\",\"artistName\":\"A, B\",\"albumName\":\"Album\",\"duration\":240,\"syncedLyrics\":\""+sample+"\"}";
        const string cloud="{\"code\":200,\"lrc\":{\"lyric\":\""+sample+"\"}}";
        var fake=new Fake();
        using(var http=new HttpClient(fake)){
            Func<string,string,OnlineLyrics.Result> request=(title,id)=>OnlineLyrics.FindWith(http,title,"A/B","Album",240,id,CancellationToken.None).GetAwaiter().GetResult();
            fake.Reply=uri=>uri.Host=="music.163.com"&&uri.Query.Contains("id=754")?cloud:null;
            Verify(request("Song","NCM-754").Source=="网易云音乐"&&fake.Count==1,"native ID");
            fake.Reply=uri=>uri.Host=="lrclib.net"&&uri.Scheme=="https"&&uri.Query.Contains("duration=240")?record:null;
            Verify(request("Song","NCM-2&other=value").Source=="LRCLIB"&&fake.Count==2,"reject malformed ID");
            Verify(request("Song (Live)","")==null,"different edition");
            fake.Reply=uri=>record.Replace("240","244");
            Verify(request("Song","")==null,"wrong duration");
            fake.Reply=uri=>record.Replace("A, B","B");
            Verify(request("Song","")==null,"wrong artist");
            fake.Reply=uri=>record.Replace(sample,"no timestamps");
            Verify(request("Song","")==null,"plain text");
            fake.Reply=uri=>uri.Host=="lrclib.net"?null:uri.AbsolutePath.Contains("search")?
                "{\"code\":200,\"result\":{\"songs\":[{\"id\":37,\"name\":\"歌\",\"artists\":[{\"name\":\"A\"},{\"name\":\"B\"}],\"duration\":240000}]}}":
                uri.Query.Contains("id=37")?cloud:null;
            Verify(request("歌","").Source=="网易云音乐","metadata fallback");
            fake.Reply=uri=>new string('X',1024*1024+1);
            try{request("Song","");throw new Exception("body cap");}catch(IOException){}
            var cancelled=new CancellationToken(true);int count=fake.Count;
            try{OnlineLyrics.FindWith(http,"a","b","",0,"",cancelled).GetAwaiter().GetResult();throw new Exception("cancel");}catch(OperationCanceledException){}
            Verify(fake.Count==count,"unexpected request on cancellation");
            Console.WriteLine("PASS native ID, fallback, edition, artist, duration, LRC, size and cancellation");
        }
    }
    static int Main(string[] args){
        if(args.Length==1&&args[0]=="--live"){
            Live("","",0,"NCM-186016","网易云音乐");
            Live("I Want to Live","Borislav Slavov",233,"","LRCLIB");
        }else Offline();
        return 0;
    }
}
