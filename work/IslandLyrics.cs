using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

// Local associations take precedence. Online matching is opt-in, in memory only.
internal sealed class IslandLyrics : IDisposable {
    internal sealed class Line { internal double At;internal string Text; }
    static readonly Regex Stamp=new Regex(@"\[(\d{1,4}):([0-5]\d)(?:[.:](\d{1,3}))?\]");
    static readonly Regex Adjustment=new Regex(@"\[offset\s*:\s*([+-]?\d{1,8})\s*\]",RegexOptions.IgnoreCase);
    static readonly Regex WordTime=new Regex(@"<\d{1,4}:[0-5]\d(?:[.:]\d{1,3})?>");
    static readonly Brush Pink=new SolidColorBrush(Color.FromRgb(255,136,172)),
        Dim=new SolidColorBrush(Color.FromRgb(175,176,190)),Slate=new SolidColorBrush(Color.FromRgb(35,35,41)),
        Selected=new SolidColorBrush(Color.FromRgb(79,40,61));
    const int MaxBytes=512*1024;
    readonly List<TextBlock> items=new List<TextBlock>();
    List<Line> lines=new List<Line>();
    string title="",artist="",key="",status;
    int revision,index=-1,adjust;
    bool disposed,playing,linked;
    double? seconds;
    StackPanel view,verse;
    ScrollViewer scroll;
    TextBlock trackInfo,detail;
    Button import,unlink,onlineButton,retry,earlier,later;
    internal Action TurnOff,Changed;
    bool online=IslandOptions.Read("LyricsOnline")=="1",allowed,asking;
    string album="",songId="",provider="";
    double duration;
    CancellationTokenSource fetching;
    internal Func<string,string,string,double,string,CancellationToken,Task<OnlineLyrics.Result>> Lookup=OnlineLyrics.Find;
    readonly LinkedList<Tuple<string,OnlineLyrics.Result>> cache=new LinkedList<Tuple<string,OnlineLyrics.Result>>();
    static readonly string[] Players={"cloudmusic","inflink","qqmusic","spotify","kugou","kgmusic","kuwo","kwmusic",
        "applemusic","appleinc.applemusic","itunes","lx-music","sodamusic","qishui","listen1","foobarmusic","tidal","youtube music","youtube-music","aimp","musicfree"};
    internal static bool MusicSource(string source){
        if(string.IsNullOrWhiteSpace(source))return false;
        string name=source.Substring(source.LastIndexOf('\\')+1);
        return Players.Any(id=>name.IndexOf(id,StringComparison.OrdinalIgnoreCase)>=0);
    }
    internal string Current {get{return index>=0&&!String.IsNullOrEmpty(lines[index].Text)?lines[index].Text:null;}}

    internal static List<Line> Parse(string text){
        if(string.IsNullOrEmpty(text)||text.Length>MaxBytes)throw new InvalidDataException();
        var entries=new List<Line>();int offset=0;
        foreach(var row in text.Split('\n')){
            if(row.Length>4096)continue;
            var correction=Adjustment.Match(row);
            if(correction.Success)int.TryParse(correction.Groups[1].Value,NumberStyles.Integer,CultureInfo.InvariantCulture,out offset);
            var stamps=Stamp.Matches(row);
            if(stamps.Count==0)continue;
            string words=WordTime.Replace(Stamp.Replace(row,""),"").Trim();
            if(words.Length>360)words=words.Substring(0,360)+"…";
            foreach(Match stamp in stamps){
                var fields=stamp.Groups;
                double t=int.Parse(fields[1].Value,CultureInfo.InvariantCulture)*60+
                    int.Parse(fields[2].Value,CultureInfo.InvariantCulture)+
                    int.Parse(fields[3].Value.PadRight(3,'0'),CultureInfo.InvariantCulture)/1000.0;
                entries.Add(new Line{At=t,Text=words});
                if(entries.Count>1800)throw new InvalidDataException();
            }
        }
        if(!entries.Any(line=>line.Text.Length>0))throw new InvalidDataException();
        return entries.GroupBy(line=>line.At).OrderBy(g=>g.Key)
            .Select(g=>new Line{At=g.Key-offset/1000.0,Text=String.Join("\n",g.Select(v=>v.Text)
                .Where(t=>t.Length>0).Distinct().Take(2))}).ToList();
    }
    static List<Line> ReadFile(string path){
        if(string.IsNullOrEmpty(path)||!path.EndsWith(".lrc",StringComparison.OrdinalIgnoreCase)||
            path.Length<3||!char.IsLetter(path[0])||path[1]!=':'||path[2]!='\\')throw new InvalidDataException();
        byte[] bytes;
        using(var f=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){
            if(f.Length>MaxBytes)throw new InvalidDataException();
            using(var reader=new BinaryReader(f))bytes=reader.ReadBytes((int)f.Length);
        }
        string text;
        try{
            using(var reader=new StreamReader(new MemoryStream(bytes),new UTF8Encoding(false,true),true))text=reader.ReadToEnd();
        }catch(DecoderFallbackException){text=Encoding.GetEncoding(54936).GetString(bytes);}
        return Parse(text);
    }
    static string Association(string name,string author){
        using(var digest=SHA256.Create()){
            var identity=name.ToUpperInvariant()+"\0"+author.ToUpperInvariant();
            return "Lyrics."+BitConverter.ToString(digest.ComputeHash(Encoding.UTF8.GetBytes(identity))).Replace("-","");
        }
    }
    void Remember(string path){
        IslandOptions.Save(key,adjust.ToString(CultureInfo.InvariantCulture)+"|"+path);
    }
    void CancelLookup(){
        var previous=fetching;fetching=null;
        if(previous!=null)previous.Cancel();
    }
    void Notify(){if(Changed!=null)Changed();}
    bool CanFetch(){
        if(!online||!allowed||disposed||linked||title.Length==0||title.Length>200||artist.Length>200||album.Length>200)return false;
        if(songId.Length==0&&artist.Length==0)return false;
        return !new[]{title,artist,album}.Any(s=>s.Contains("://")||s.Contains(@":\")||s.StartsWith(@"\\")||s.Any(char.IsControl));
    }
    async void Fetch(bool refresh=false){
        if(!CanFetch()||fetching!=null)return;
        int request=++revision;
        var job=fetching=new CancellationTokenSource();
        try{
            status="正在匹配同步歌词…";Rebuild();
            // Let a burst of skip events settle and allow the player to publish duration.
            if(!refresh)await Task.Delay(520,job.Token);
            if(disposed||revision!=request||!CanFetch())return;
            var identity=key+"\n"+album+"\n"+songId+"\n"+Math.Round(duration);
            var cached=cache.FirstOrDefault(x=>x.Item1==identity);
            var result=refresh||cached==null?null:cached.Item2;
            if(result==null){
                result=await Lookup(title,artist,album,duration,songId,job.Token);
                if(disposed||revision!=request||job.IsCancellationRequested)return;
            }
            if(result==null){status="没有找到匹配的逐行歌词，可导入 LRC";return;}
            var parsed=await Task.Run(()=>Parse(result.Lrc),job.Token);
            if(disposed||revision!=request||job.IsCancellationRequested)return;
            if(cached!=null)cache.Remove(cached);
            if(result.Lrc.Length<=90000){
                cache.AddFirst(Tuple.Create(identity,result));
                if(cache.Count>6)cache.RemoveLast();
            }
            lines=parsed;provider=result.Source;index=-1;status=null;
            Rebuild();Synchronize();Notify();
        }catch(OperationCanceledException){if(!job.IsCancellationRequested&&request==revision)status="请求超时，请重试";}
        catch(InvalidDataException){if(request==revision&&!job.IsCancellationRequested)status="未收到有效的定时歌词，可导入 LRC";}
        catch(Exception){if(!disposed&&revision==request)status="歌词服务暂时不可用，请重试或导入 LRC";}
        finally{
            if(fetching==job){
                fetching=null;
                if(!disposed&&request==revision){if(lines.Count==0)Rebuild();else Refresh();}
            }
            job.Dispose();
        }
    }
    void SetOnline(bool enabled){
        asking=false;online=enabled;
        IslandOptions.Save("LyricsOnline",enabled?"1":"0");
        if(!enabled){
            CancelLookup();cache.Clear();
            if(!linked){lines.Clear();provider="";status=null;index=-1;adjust=0;Notify();}
        }
        Rebuild();
        if(enabled&&lines.Count==0)Fetch();
    }
    async void Load(string path,bool save){
        CancelLookup();
        int request=++revision;
        status="正在读取本地歌词…";Refresh();
        try{
            var loaded=await Task.Run(()=>ReadFile(path));
            if(disposed||request!=revision)return;
            if(save){adjust=0;Remember(path);}
            lines=loaded;linked=true;status=null;index=-1;provider="本地 LRC";
            Rebuild();Synchronize();Notify();
        }catch(Exception){
            if(disposed||request!=revision)return;
            status="无法读取，请选择含时间标记的本地 LRC（≤ 512 KB）";Refresh();
        }
    }
    internal void Update(string name,string author,double? elapsed,bool active){
        UpdateTrack(name,author,elapsed,active,"","",0,false);
    }
    internal void UpdateTrack(string name,string author,double? elapsed,bool active,string record,string id,double length,bool music){
        if(disposed)return;
        seconds=elapsed.HasValue&&!double.IsNaN(elapsed.Value)&&!double.IsInfinity(elapsed.Value)?elapsed:null;
        playing=active;
        name=(name??"").Trim();author=(author??"").Trim();
        record=(record??"").Trim();id=id??"";
        duration=length>0&&length<86400?length:0;
        if(title!=name||artist!=author||album!=record||songId!=id||allowed!=music){
            CancelLookup();revision++;title=name;artist=author;album=record;songId=id;allowed=music;
            lines.Clear();index=-1;adjust=0;status=null;linked=false;provider="";
            key=title.Length==0?"":Association(title,artist);
            var binding=key.Length==0?"":IslandOptions.Read(key);
            var separator=binding.IndexOf('|');
            linked=separator>=0;
            Rebuild();Notify();
            if(linked){
                int.TryParse(binding.Substring(0,separator),NumberStyles.Integer,CultureInfo.InvariantCulture,out adjust);
                adjust=Math.Max(-30000,Math.Min(30000,adjust));
                Load(binding.Substring(separator+1),false);
            }else Fetch();
        }
        Synchronize();
    }
    void Synchronize(){
        int next=-1;
        if(seconds.HasValue){
            var time=seconds.Value+adjust/1000.0;
            int lo=0,hi=lines.Count;
            while(lo<hi){
                int mid=lo+(hi-lo)/2;
                if(lines[mid].At<=time){next=mid;lo=mid+1;}else hi=mid;
            }
        }
        if(next!=index){
            int old=index;index=next;
            if(view!=null){
                Paint(old);Paint(index);Center();
            }
        }
        Refresh();
    }
    void Refresh(){
        if(view==null)return;
        import.IsEnabled=title.Length>0;
        import.Opacity=import.IsEnabled?1:.5;
        unlink.IsEnabled=linked;unlink.Opacity=linked?1:.45;
        earlier.IsEnabled=later.IsEnabled=lines.Count>0;
        earlier.Opacity=later.Opacity=earlier.IsEnabled?1:.45;
        retry.IsEnabled=CanFetch()&&fetching==null;
        retry.Opacity=retry.IsEnabled?1:.45;
        ((TextBlock)onlineButton.Content).Text=online?"在线匹配  ✓":"开启在线匹配";
        onlineButton.Background=online?Selected:Slate;
        onlineButton.ToolTip=online?"关闭在线匹配，保留本地歌词":"开启自动联网匹配";
        string caption=title.Length==0?"等待音乐播放":title+(artist.Length==0?"":"   ·   "+artist);
        if(trackInfo.Text!=caption)trackInfo.Text=caption;
        string summary=asking?"可随时关闭，关闭后立即停止查询":status??(lines.Count==0?(online?"在线匹配已开启 · 本地 LRC 优先":"仅本地 · 可开启在线匹配"):
            !seconds.HasValue?"播放器没有提供进度，可手动滚动查看":
            provider+"  ·  "+(playing?"正在同步":"已暂停")+"  ·  偏移 "+(adjust>0?"+":"")+(adjust/1000.0).ToString("0.0",CultureInfo.InvariantCulture)+" 秒");
        if(detail.Text!=summary)detail.Text=summary;
    }
    void Paint(int i){
        if(i<0||i>=items.Count)return;
        var line=items[i];
        line.FontWeight=i==index?FontWeights.SemiBold:FontWeights.Normal;
        line.Foreground=i==index?Pink:Dim;
    }
    void Center(){
        if(view==null)return;
        var owner=view;
        owner.Dispatcher.BeginInvoke(DispatcherPriority.Loaded,new Action(()=>{
            if(owner!=view||!owner.IsLoaded)return;
            if(index<0||index>=items.Count){scroll.ScrollToTop();return;}
            var line=items[index];
            var y=line.TranslatePoint(new Point(0,0),verse).Y;
            scroll.ScrollToVerticalOffset(Math.Max(0,y-(scroll.ViewportHeight-line.ActualHeight)/2));
        }));
    }
    void Rebuild(){
        if(view==null)return;
        items.Clear();verse.Children.Clear();
        if(asking){
            var hint=IslandTools.Label("开启后，Chino 会把当前歌曲的编号、歌名、歌手、专辑和时长发给网易云音乐或 LRCLIB 匹配歌词。歌词仅缓存在内存中。",Dim);
            hint.TextWrapping=TextWrapping.Wrap;hint.TextTrimming=TextTrimming.None;hint.Margin=new Thickness(9,10,9,7);
            verse.Children.Add(hint);
            verse.Children.Add(new System.Windows.Controls.Primitives.UniformGrid{Columns=2,Children={
                Command("取消",Dim,()=>{asking=false;Rebuild();}),Command("同意并开启",Pink,()=>SetOnline(true))}});
        }else if(lines.Count==0){
            var sign=IslandTools.Symbol("\uE8D2",Pink);sign.FontSize=28;sign.Margin=new Thickness(0,31,0,10);
            verse.Children.Add(sign);
            var hint=IslandTools.Label(title.Length==0?"在音乐播放器中播放一首歌":!online?"在线匹配歌词，或导入本地 LRC":
                !allowed?"此播放器可使用本地 LRC":!CanFetch()?"歌曲信息不足，请导入本地 LRC":
                fetching!=null?"正在匹配…":"暂无定时歌词",Dim);
            hint.TextAlignment=TextAlignment.Center;verse.Children.Add(hint);
        }else{
            foreach(var entry in lines){
                var row=IslandTools.Label(entry.Text.Length==0?"· · ·":entry.Text,Dim,15.5);
                row.Margin=new Thickness(5,6,5,6);row.TextWrapping=TextWrapping.Wrap;row.TextAlignment=TextAlignment.Center;
                row.TextTrimming=TextTrimming.None;
                items.Add(row);verse.Children.Add(row);
            }
            Paint(index);
        }
        Refresh();Center();
    }
    void Import(){
        if(disposed||string.IsNullOrEmpty(title)||view==null)return;
        int request=revision;
        var choose=new Microsoft.Win32.OpenFileDialog{Title="选择本地同步歌词",Filter="LRC 歌词文件 (*.lrc)|*.lrc",Multiselect=false};
        try{
            if(choose.ShowDialog(Window.GetWindow(view))==true&&!disposed&&request==revision)Load(choose.FileName,true);
        }catch(Exception){status="无法打开选择器，请稍后重试";Refresh();}
    }
    void Remove(){
        if(!linked||disposed)return;
        ++revision;IslandOptions.Save(key,"");lines.Clear();status=null;linked=false;index=-1;adjust=0;provider="";Rebuild();Notify();Fetch();
    }
    void Shift(int amount){
        if(lines.Count==0)return;
        adjust=Math.Max(-30000,Math.Min(30000,adjust+amount));
        var old=IslandOptions.Read(key);int split=old.IndexOf('|');
        if(split>=0)Remember(old.Substring(split+1));
        Synchronize();Center();Notify();
    }
    readonly ControlTemplate template=IslandTools.RoundedButton();
    Button Command(string text,Brush ink,Action action){
        var label=IslandTools.Label(text,ink);label.TextAlignment=TextAlignment.Center;
        var button=new Button{Content=label,Template=template,Padding=new Thickness(9,3,9,3),MinHeight=36,
            Margin=new Thickness(2),Background=Slate,Cursor=System.Windows.Input.Cursors.Hand};
        button.Click+=(s,e)=>{e.Handled=true;if(!disposed)action();};return button;
    }
    internal FrameworkElement Page(){
        var panel=view=new StackPanel();
        trackInfo=IslandTools.Label("",Brushes.White,15);trackInfo.Margin=new Thickness(6,2,6,3);
        trackInfo.TextAlignment=TextAlignment.Center;trackInfo.FontWeight=FontWeights.SemiBold;
        panel.Children.Add(trackInfo);
        onlineButton=Command("",Pink,()=>{if(online)SetOnline(false);else{asking=!asking;Rebuild();}});
        retry=Command("重新匹配",Dim,()=>Fetch(true));
        var off=Command("关闭歌词",Dim,()=>{if(TurnOff!=null)TurnOff();});
        off.ToolTip="关闭同步歌词，可在灵动岛设置中重新开启";
        panel.Children.Add(IslandTools.Row(onlineButton,retry,off));
        verse=new StackPanel();scroll=IslandTools.Scroll(verse,148);panel.Children.Add(scroll);
        detail=IslandTools.Label("",Dim,12);detail.TextAlignment=TextAlignment.Center;detail.Margin=new Thickness(3,5,3,5);
        panel.Children.Add(detail);
        import=Command("导入 LRC",Pink,Import);unlink=Command("解除",Dim,Remove);
        earlier=Command("提前 0.5s",Pink,()=>Shift(500));later=Command("延后 0.5s",Pink,()=>Shift(-500));
        panel.Children.Add(IslandTools.Row(import,earlier,later,unlink));
        panel.Loaded+=delegate{if(panel==view)Center();};
        panel.Unloaded+=delegate{panel.Dispatcher.BeginInvoke(DispatcherPriority.Background,new Action(()=>{
            if(!panel.IsLoaded&&panel==view)Release();
        }));};
        Rebuild();
        return new Border{Width=368,MaxHeight=310,Padding=new Thickness(12,4,12,10),Child=panel};
    }
    void Release(){
        asking=false;view=verse=null;scroll=null;items.Clear();trackInfo=detail=null;import=unlink=retry=earlier=later=onlineButton=null;
    }
    public void Dispose(){disposed=true;revision++;CancelLookup();Release();lines.Clear();cache.Clear();index=-1;Changed=TurnOff=null;}
}
