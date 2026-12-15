using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

// Public metadata queries only. Never use player credentials, follow redirects,
// persist responses, or put track names/URLs into exceptions or the Dock log.
internal static class OnlineLyrics {
    internal sealed class Result { internal string Lrc,Source; }
    const string Cloud="https://music.163.com/api/";
    const string Library="https://lrclib.net/api/get?";
    const int MaxBytes=1024*1024;
    static readonly HttpClient client=new HttpClient(new HttpClientHandler{
        UseCookies=false,AllowAutoRedirect=false,UseDefaultCredentials=false,
        AutomaticDecompression=DecompressionMethods.GZip|DecompressionMethods.Deflate
    }){Timeout=Timeout.InfiniteTimeSpan};
    static readonly Regex Stamped=new Regex(@"^\s*\[[0-9]{1,4}:[0-5][0-9](?:[.:][0-9]{1,3})?\]");
    static readonly Regex NativeId=new Regex(@"\ANCM-([1-9][0-9]{0,17})\z");
    static readonly Regex Chinese=new Regex(@"[\u3400-\u9fff]");
    static readonly Regex Spaces=new Regex(@"\s+");
    static readonly Regex Separator=new Regex(@"\s*[/、,;；，&]\s*");

    [DataContract] sealed class Recording {
        [DataMember] public string trackName {get;set;}
        [DataMember] public string artistName {get;set;}
        [DataMember] public string albumName {get;set;}
        [DataMember] public string syncedLyrics {get;set;}
        [DataMember] public double? duration {get;set;}
        [DataMember] public bool instrumental {get;set;}
    }
    [DataContract] sealed class Search {
        [DataMember] public int code {get;set;}
        [DataMember] public Matches result {get;set;}
    }
    [DataContract] sealed class Matches { [DataMember] public Song[] songs {get;set;} }
    [DataContract] sealed class Name { [DataMember] public string name {get;set;} }
    [DataContract] sealed class Song {
        [DataMember] public long id {get;set;}
        [DataMember] public string name {get;set;}
        [DataMember] public double duration {get;set;}
        [DataMember] public Name[] artists {get;set;}
        [DataMember] public Name album {get;set;}
    }
    [DataContract] sealed class Response {
        [DataMember] public int code {get;set;}
        [DataMember] public bool nolyric {get;set;}
        [DataMember] public bool uncollected {get;set;}
        [DataMember] public LrcData lrc {get;set;}
    }
    [DataContract] sealed class LrcData { [DataMember] public string lyric {get;set;} }

    sealed class Throttle {
        DateTime next,blocked;
        readonly object gate=new object();
        internal async Task Enter(CancellationToken token){
            while(true){
                int pause;
                lock(gate){
                    var now=DateTime.UtcNow;
                    if(now<blocked)throw new IOException();
                    if(now>=next){next=now.AddMilliseconds(550);return;}
                    pause=(int)Math.Min(600,(next-now).TotalMilliseconds+1);
                }
                await Task.Delay(pause,token).ConfigureAwait(false);
            }
        }
        internal void BackOff(HttpResponseMessage response){
            var retry=response.Headers.RetryAfter;
            var until=DateTime.UtcNow.AddSeconds(30);
            if(retry!=null){
                if(retry.Date.HasValue)until=retry.Date.Value.UtcDateTime;
                else if(retry.Delta.HasValue)until=DateTime.UtcNow.Add(retry.Delta.Value);
            }
            lock(gate){if(until>blocked)blocked=until;}
        }
    }
    static readonly Throttle libraryRate=new Throttle(),cloudRate=new Throttle();

    static async Task<T> Read<T>(HttpClient http,string url,CancellationToken token) where T:class {
        var rate=url.StartsWith(Library,StringComparison.Ordinal)?libraryRate:cloudRate;
        using(var timeout=CancellationTokenSource.CreateLinkedTokenSource(token))
        using(var request=new HttpRequestMessage(HttpMethod.Get,url)){
            timeout.CancelAfter(4600);
            var ct=timeout.Token;
            request.Headers.UserAgent.ParseAdd("Chino-Docker-design/2.3.6 (https://github.com/mch2739484597-cpu/Chino-s-docker-design)");
            request.Headers.Accept.ParseAdd("application/json, text/plain");
            try{
                await rate.Enter(ct).ConfigureAwait(false);
                using(var response=await http.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,ct).ConfigureAwait(false))
                using(ct.Register(response.Dispose)){
                    if((int)response.StatusCode==429||response.StatusCode==HttpStatusCode.ServiceUnavailable)rate.BackOff(response);
                    if(response.StatusCode==HttpStatusCode.NotFound)return null;
                    if(response.StatusCode!=HttpStatusCode.OK||response.Content==null)throw new IOException();
                    var headers=response.Content.Headers;
                    string mime=headers.ContentType==null?"":headers.ContentType.MediaType.ToLowerInvariant();
                    if((mime!="application/json"&&mime!="text/plain")||headers.ContentLength>MaxBytes)throw new IOException();
                    using(var input=await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                    using(var memory=new MemoryStream()){
                        byte[] block=new byte[8192];int n;
                        while((n=await input.ReadAsync(block,0,block.Length,ct).ConfigureAwait(false))>0){
                            if(memory.Length+n>MaxBytes)throw new IOException();
                            memory.Write(block,0,n);
                        }
                        ct.ThrowIfCancellationRequested();
                        memory.Position=0;
                        var parser=new DataContractJsonSerializer(typeof(T),new DataContractJsonSerializerSettings{MaxItemsInObjectGraph=4096});
                        var value=parser.ReadObject(memory) as T;
                        if(value==null)throw new IOException();
                        return value;
                    }
                }
            }catch(Exception){
                token.ThrowIfCancellationRequested();
                throw new IOException("歌词服务暂时不可用。");
            }
        }
    }
    static string Clean(string value){
        if(String.IsNullOrWhiteSpace(value)||value.Length>256||value.Any(Char.IsControl))return "";
        try{return Spaces.Replace(value.Normalize(NormalizationForm.FormKC).Trim()," ");}catch(ArgumentException){return "";}
    }
    static bool Same(string a,string b){return String.Equals(a,b,StringComparison.OrdinalIgnoreCase);}
    static bool Match(string title,string artist,string album,double duration,
                      string name,string singer,string record,double seconds){
        // Keep qualifiers like Live, Remix, and language/edition names intact.
        if(!Same(title,Clean(name))||!Same(Separator.Replace(artist,"/"),Separator.Replace(Clean(singer),"/")))return false;
        if(duration>0&&(!(seconds>0)||Math.Abs(seconds-duration)>2.0))return false;
        return album.Length==0||String.IsNullOrWhiteSpace(record)||Same(album,Clean(record));
    }
    static Result Timed(string lrc,string source){
        if(String.IsNullOrWhiteSpace(lrc)||lrc.Length>512*1024)return null;
        int count=0;
        foreach(var line in lrc.Split('\n')){
            if(line.Length>4096)continue;
            var stamp=Stamped.Match(line);
            if(!stamp.Success)continue;
            var text=line.Substring(stamp.Length).Trim();
            if(text.Length==0||text.StartsWith("[",StringComparison.Ordinal)&&text.EndsWith("]",StringComparison.Ordinal))continue;
            if(text.Contains("纯音乐，请欣赏")||text.Contains("纯音乐，请您欣赏"))return null;
            if(++count==2)return new Result{Lrc=lrc,Source=source};
        }
        return null;
    }
    static async Task<Result> Native(HttpClient http,string id,CancellationToken token){
        var data=await Read<Response>(http,Cloud+"song/lyric?id="+id+"&lv=-1&kv=-1&tv=-1",token).ConfigureAwait(false);
        if(data==null)return null;
        if(data.code!=200)throw new IOException("网易云歌词服务不可用。");
        return data.nolyric||data.uncollected||data.lrc==null?null:Timed(data.lrc.lyric,"网易云音乐");
    }
    static async Task<Result> SearchNative(HttpClient http,string title,string artist,string album,double duration,CancellationToken token){
        string url=Cloud+"search/get?s="+Uri.EscapeDataString(title+" "+artist)+"&type=1&limit=8&offset=0";
        var data=await Read<Search>(http,url,token).ConfigureAwait(false);
        if(data==null)return null;
        if(data.code!=200)throw new IOException("网易云歌曲搜索不可用。");
        if(data.result==null||data.result.songs==null)return null;
        var matches=data.result.songs.Where(s=>s!=null&&s.id>0&&s.artists!=null&&
            Match(title,artist,album,duration,s.name,String.Join("/",s.artists.Where(a=>a!=null).Select(a=>a.name)),
                  s.album==null?null:s.album.name,s.duration/1000)).Select(s=>s.id).Distinct().Take(2).ToArray();
        if(matches.Length!=1)return null;
        return await Native(http,matches[0].ToString(CultureInfo.InvariantCulture),token).ConfigureAwait(false);
    }
    static async Task<Result> Lookup(HttpClient http,string title,string artist,string album,double duration,CancellationToken token){
        string url=Library+"track_name="+Uri.EscapeDataString(title)+"&artist_name="+Uri.EscapeDataString(artist);
        if(album.Length>0)url+="&album_name="+Uri.EscapeDataString(album);
        if(duration>=1&&duration<=3600)url+="&duration="+Math.Round(duration).ToString(CultureInfo.InvariantCulture);
        var r=await Read<Recording>(http,url,token).ConfigureAwait(false);
        if(r==null||r.instrumental||!Match(title,artist,album,duration,r.trackName,r.artistName,r.albumName,r.duration??0))return null;
        return Timed(r.syncedLyrics,"LRCLIB");
    }
    internal static Task<Result> Find(string title,string artist,string album,double duration,string neteaseId,CancellationToken token){
        return FindWith(client,title,artist,album,duration,neteaseId,token);
    }
    internal static async Task<Result> FindWith(HttpClient http,string title,string artist,string album,double duration,string neteaseId,CancellationToken token){
        token.ThrowIfCancellationRequested();
        title=Clean(title);artist=Clean(artist);album=Clean(album);
        if(!(duration>0)||Double.IsInfinity(duration))duration=0;
        var id=NativeId.Match(neteaseId??"");
        bool metadata=title.Length>0&&artist.Length>0;
        if(!id.Success&&!metadata)return null;
        bool queried=false;
        if(id.Success){
            try{
                var native=await Native(http,id.Groups[1].Value,token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                if(native!=null)return native;
                queried=true;
            }catch(IOException){}
        }
        if(metadata){
            try{
                var result=await Lookup(http,title,artist,album,duration,token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                if(result!=null)return result;
                queried=true;
            }catch(IOException){}
            if(!id.Success&&Chinese.IsMatch(title+artist)){
                try{
                    var result=await SearchNative(http,title,artist,album,duration,token).ConfigureAwait(false);
                    token.ThrowIfCancellationRequested();
                    if(result!=null)return result;
                    queried=true;
                }catch(IOException){}
            }
        }
        token.ThrowIfCancellationRequested();
        if(!queried)throw new IOException("无法连接在线歌词服务。");
        return null;
    }
}
