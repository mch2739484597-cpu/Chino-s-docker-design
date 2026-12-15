using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Markup;
using Windows.Media.Control;
using Windows.Storage.Streams;
using Forms=System.Windows.Forms;
using Session=Windows.Media.Control.GlobalSystemMediaTransportControlsSession;
using Status=Windows.Media.Control.GlobalSystemMediaTransportControlsSessionPlaybackStatus;

internal sealed partial class Island : Window {
    readonly Grid layout,compact,detail,rail;
    readonly Border shell,miniArt,art,progress;
    readonly StackPanel wave,detailWave;
    readonly CloudTimeline cloud=new CloudTimeline();
    readonly AccessibleTimeline accessible=new AccessibleTimeline();
    bool cloudMode,accessibleMode,percentOnly;
    DateTime accessibleSample;
    double? accessiblePosition;
    double cloudDuration;
    double publishedDuration;
    double knownCloudLength;
    DateTime cloudSample;
    string trackKey;
    string lyricAlbum="",lyricSongId="";
    bool allowSongLookup;
    bool haveArt;
    DateTime retryAlbum;
    readonly PlaybackClock backgroundClock=new PlaybackClock();
    bool dragging;
    double fraction;
    readonly TextBlock clock,song,artist,elapsed,remaining;
    readonly Button prev,play,next;
    readonly Brush fallback=new SolidColorBrush(Color.FromRgb(52,53,67));
    readonly ScaleTransform hover=new ScaleTransform(1,1);
    readonly TranslateTransform slide=new TranslateTransform();
    static readonly bool systemMedia=Windows.Foundation.Metadata.ApiInformation.IsTypePresent("Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager");
    object managerValue,currentSession;
    GlobalSystemMediaTransportControlsSessionManager manager {get{return (GlobalSystemMediaTransportControlsSessionManager)managerValue;}set{managerValue=value;}}
    Session session {get{return (Session)currentSession;}set{currentSession=value;}}
    bool expanded,reading,closed,playing,hasMedia,canSeek,commandPending;
    bool waveAnimated;
    Action openNotice;
    internal bool ShowingNotice {get{return openNotice!=null;}}
    internal bool NeedsAttention {get{return ShowingNotice || expanded || urgent;}}
    volatile int metadataRevision;
    int loadedRevision=-1;
    DateTime retryMetadata;
    TimeSpan start,end,minSeek,maxSeek;
    T Part<T>(string name) where T:FrameworkElement{return (T)layout.FindName(name);}
    public Island():this(true){}
    internal Island(bool live){
        reading=!live;
        Title="Chino Docker design 灵动岛";Width=440;Height=48;ShowActivated=false;ShowInTaskbar=false;
        WindowStyle=WindowStyle.None;ResizeMode=ResizeMode.NoResize;AllowsTransparency=true;Background=null;
        using(var stream=typeof(Island).Assembly.GetManifestResourceStream("MusicIsland.xaml"))layout=(Grid)XamlReader.Load(stream);
        GlassScroll.Apply(layout.Resources,false);
        Content=layout;layout.RenderTransform=hover;
        shell=Part<Border>("Shell");compact=Part<Grid>("Compact");detail=Part<Grid>("Detail");detail.RenderTransform=slide;
        clock=Part<TextBlock>("Clock");song=Part<TextBlock>("Song");artist=Part<TextBlock>("Artist");
        art=Part<Border>("Art");miniArt=Part<Border>("MiniArt");wave=Part<StackPanel>("Wave");
        elapsed=Part<TextBlock>("Elapsed");remaining=Part<TextBlock>("Remaining");rail=Part<Grid>("Rail");progress=Part<Border>("Progress");
        prev=Part<Button>("Prev");play=Part<Button>("Play");next=Part<Button>("Next");
        detailWave=Part<StackPanel>("DetailWave");
        foreach(var band in new[]{wave,detailWave})for(int i=0;i<6;i++)band.Children.Add(new Border{Width=2.5,Height=4,Margin=new Thickness(1,0,1,0),CornerRadius=new CornerRadius(2),Background=Brushes.LightSteelBlue});
        prev.Click+=(s,e)=>Transport(-1);play.Click+=(s,e)=>Transport(0);next.Click+=(s,e)=>Transport(1);
        Part<Button>("Notice").Click+=(s,e)=>{e.Handled=true;if(openNotice!=null)openNotice();};
        rail.MouseLeftButtonDown+=(s,e)=>{e.Handled=true;if(!canSeek||commandPending)return;rail.Focus();dragging=rail.CaptureMouse();PreviewSeek(e);};
        rail.MouseMove+=(s,e)=>{if(dragging)PreviewSeek(e);};
        rail.MouseLeftButtonUp+=(s,e)=>{e.Handled=true;if(!dragging)return;PreviewSeek(e);dragging=false;rail.ReleaseMouseCapture();Seek(fraction);};
        rail.LostMouseCapture+=(s,e)=>dragging=false;
        rail.KeyDown+=(s,e)=>{if(canSeek&&(e.Key==Key.Left||e.Key==Key.Right)){e.Handled=true;Seek(fraction+(e.Key==Key.Left?-5:5)/Math.Max(1,(end-start).TotalSeconds));}};
        rail.SizeChanged+=(s,e)=>progress.Width=rail.ActualWidth*fraction;
        InitActivities(live);
        Part<DockPanel>("Header").MouseLeftButtonUp+=(s,e)=>Expand(false);
        Part<StackPanel>("Idle").MouseLeftButtonUp+=(s,e)=>Expand(false);
        MouseEnter+=(s,e)=>Hover(true);MouseLeave+=(s,e)=>Hover(false);
        KeyDown+=(s,e)=>{if(e.Key==Key.Escape)Expand(false);};
        IsVisibleChanged+=(s,e)=>{if(!IsVisible && expanded)Expand(false);};
        Closed+=(s,e)=>{closed=true;StopActivities();ClearSession();};
        UpdateStatus();
    }
    internal void Tint(Color tint){
        var brush=new SolidColorBrush(WallpaperTint.Mix(tint,Colors.White,.6,255));brush.Freeze();
        foreach(Border bar in wave.Children)bar.Background=brush;
    }
    double islandFit=1;
    double PanelHeight(double h){return Math.Ceiling(Math.Max(44,h+12)*islandFit);}
    void Position(){
        var area=SystemParameters.WorkArea;
        double fit=ShelfLayout.IslandScale(area.Width,area.Height);
        if(Math.Abs(islandFit-fit)>.00001){
            islandFit=fit;
            Width=Math.Min(area.Width,440*fit);Height=PanelHeight(desiredHeight);
            layout.LayoutTransform=fit<1?new ScaleTransform(fit,fit):Transform.Identity;
        }
        Left=area.Left+(area.Width-Width)/2+Offset(area.Width);
        if(Owner==null||Owner.Top>=0)Top=(Owner==null?0:Owner.Top)+3;
    }
    internal void UpdateStatus(){
        var now=DateTime.Now;clock.Text=now.ToString("M月d日  HH:mm",CultureInfo.InvariantCulture);
        Part<TextBlock>("Date").Text=now.ToString("M月d日 dddd  HH:mm",CultureInfo.GetCultureInfo("zh-CN"));
        var power=Forms.SystemInformation.PowerStatus;float charge=power.BatteryLifePercent;
        Part<TextBlock>("Power").Text=charge>=0 && charge<=1?String.Format("电量 {0:0}%   ·   {1}",100*charge,power.PowerLineStatus==Forms.PowerLineStatus.Online?"已接电源":"使用电池"):"";
        Position();ReadMedia();
    }
    void Select(Session selected){
        if(session==selected)return;
        try{if(session!=null)session.MediaPropertiesChanged-=MetadataChanged;}catch(System.Runtime.InteropServices.COMException){}
        try{if(session!=null&&cloudMode)session.TimelinePropertiesChanged-=CloudTimelineChanged;}catch(System.Runtime.InteropServices.COMException){}
        if(dragging){dragging=false;rail.ReleaseMouseCapture();}
        accessibleSample=DateTime.MinValue;accessiblePosition=null;accessibleMode=false;percentOnly=false;
        fraction=0;canSeek=false;session=selected;metadataRevision++;loadedRevision=-1;
        retryMetadata=DateTime.MinValue;song.Text=artist.Text="";
        try{if(session!=null)session.MediaPropertiesChanged+=MetadataChanged;}catch(System.Runtime.InteropServices.COMException){}
        trackKey=null;cloudSample=DateTime.MinValue;knownCloudLength=cloudDuration=publishedDuration=0;
        ClearLyricTrack();
        ResetTimeline();
        if(CloudTimeline.IsPlayer(selected)){
            ShowCloudPosition(null);
            try{selected.TimelinePropertiesChanged+=CloudTimelineChanged;}catch(System.Runtime.InteropServices.COMException){}
        }
        SetArt(null);
    }
    void CloudTimelineChanged(Session sender,TimelinePropertiesChangedEventArgs args){
        if(!Dispatcher.HasShutdownStarted)Dispatcher.BeginInvoke(new Action(()=>{
            if(closed||sender!=session||!cloudMode||dragging||commandPending||loadedRevision!=metadataRevision)return;
            ShowCloudPosition(CloudTimeline.Read(sender));
            TickLyrics();
        }));
    }
    void MetadataChanged(Session sender,MediaPropertiesChangedEventArgs args){
        if(!Dispatcher.HasShutdownStarted)Dispatcher.BeginInvoke(new Action(()=>{
            if(sender!=session||closed)return;
            metadataRevision++;retryMetadata=DateTime.MinValue;
            if(cloudMode){
                if(dragging){dragging=false;rail.ReleaseMouseCapture();}
                canSeek=false;
            }
            ReadMedia();
        }));
    }
    internal static async Task<BitmapSource> Cover(IRandomAccessStreamReference thumbnail){
        if(thumbnail==null)return null;
        try{
            using(var stream=await Desktop.Result<IRandomAccessStreamWithContentType>(thumbnail.OpenReadAsync())){
                if(stream.Size==0||stream.Size>16*1024*1024)return null;
                using(var reader=new DataReader(stream.GetInputStreamAt(0))){
                    uint count=await Desktop.Result<uint>(reader.LoadAsync((uint)stream.Size));
                    var bytes=new byte[count];reader.ReadBytes(bytes);
                    using(var input=new MemoryStream(bytes)){
                    var image=new BitmapImage();image.BeginInit();image.DecodePixelWidth=136;image.CacheOption=BitmapCacheOption.OnLoad;
                    image.StreamSource=input;image.EndInit();image.Freeze();return image;
                    }
                }
            }
        }catch(Exception){return null;}
    }
    void SetArt(ImageSource image){
        haveArt=image!=null;
        Brush brush=image==null?fallback:(Brush)new ImageBrush(image){Stretch=Stretch.UniformToFill};
        var accent=CoverAccent(image as BitmapSource);
        songHue=image==null?"#FF82A0":String.Format("#{0:X2}{1:X2}{2:X2}",accent.R,accent.G,accent.B);
        progress.Background=new LinearGradientBrush(accent,WallpaperTint.Mix(accent,Colors.White,.38,255),0);
        artist.Foreground=new SolidColorBrush(WallpaperTint.Mix(accent,Colors.White,.30,255));
        foreach(Border bar in detailWave.Children)bar.Background=new SolidColorBrush(accent);
        foreach(var border in new[]{art,miniArt}){border.Background=brush;border.Child.Visibility=image==null?Visibility.Visible:Visibility.Hidden;}
    }
    static Color CoverAccent(BitmapSource source){
        if(source==null)return Color.FromRgb(170,175,212);
        var small=new TransformedBitmap(source,new ScaleTransform(18.0/source.PixelWidth,18.0/source.PixelHeight));
        var pixels=new FormatConvertedBitmap(small,PixelFormats.Bgra32,null,0);
        int stride=pixels.PixelWidth*4;var data=new byte[stride*pixels.PixelHeight];pixels.CopyPixels(data,stride,0);
        var bins=new double[18];var red=new double[18];var green=new double[18];var blue=new double[18];
        for(int i=0;i<data.Length;i+=4){
            var c=System.Drawing.Color.FromArgb(data[i+2],data[i+1],data[i]);
            int bin=Math.Min(17,(int)(c.GetHue()/20));double sat=c.GetSaturation(),light=c.GetBrightness();
            double w=(.08+sat*sat)*(1-Math.Abs(2*light-1))*data[i+3]/255;
            bins[bin]+=w;red[bin]+=w*c.R;green[bin]+=w*c.G;blue[bin]+=w*c.B;
        }
        int best=Array.IndexOf(bins,bins.Max());double n=bins[best];if(n<.01)return Colors.Silver;
        var tone=Color.FromRgb((byte)(red[best]/n),(byte)(green[best]/n),(byte)(blue[best]/n));
        return WallpaperTint.Mix(tone,Colors.White,Math.Max(.08,.48-(tone.R*.21+tone.G*.72+tone.B*.07)/255),255);
    }
    static GlobalSystemMediaTransportControlsSessionPlaybackInfo Playback(Session candidate){
        try{return candidate==null?null:candidate.GetPlaybackInfo();}catch(Exception){return null;}
    }
    async Task<Session> FindSession(){
        try{
            if(manager==null)manager=await Desktop.Result<GlobalSystemMediaTransportControlsSessionManager>(GlobalSystemMediaTransportControlsSessionManager.RequestAsync());
            var current=manager.GetCurrentSession();var info=Playback(current);
            if(info!=null&&info.PlaybackStatus==Status.Playing)return current;
            Session paused=info!=null&&info.PlaybackStatus==Status.Paused?current:null;
            foreach(var candidate in manager.GetSessions()){
                info=Playback(candidate);
                if(info==null)continue;
                if(info.PlaybackStatus==Status.Playing)return candidate;
                if(paused==null&&info.PlaybackStatus==Status.Paused)paused=candidate;
            }
            return paused;
        }catch(Exception){manager=null;return null;}
    }
    void ResetTimeline(){
        canSeek=cloudMode=accessibleMode=percentOnly=false;fraction=0;
        start=end=minSeek=maxSeek=TimeSpan.Zero;progress.Width=0;
        elapsed.Text=remaining.Text="–:––";rail.Cursor=Cursors.Arrow;rail.Opacity=.65;
        rail.ToolTip="播放器未提供时间轴";
    }
    void ClearSession(){if(currentSession!=null)ClearSystemSession();}
    void ClearSystemSession(){Select(null);}
    void ShowMusicOutput(AudioStatus.MusicStream stream){
        ClearSession();SetMode(stream!=null,stream!=null);
        if(stream==null)return;
        song.Text=stream.Player;artist.Text="正在播放";compact.ToolTip=stream.Player;
        prev.IsEnabled=play.IsEnabled=next.IsEnabled=false;
        play.Content="\uE769";play.ToolTip="请在播放器中控制播放";ResetTimeline();
        if(stream.Player=="网易云音乐")ShowCloudPosition(null);
    }
    async void ReadMedia(){
        if(reading||closed||!prefs.Enabled("media"))return;reading=true;
        try{
            if(systemMedia)await ReadSystemMedia();
            else{
                var stream=await Task.Run(()=>AudioStatus.PlayingMusicOutput());
                if(!closed)ShowMusicOutput(stream);
            }
        }
        catch(Exception){if(!closed){if(cloudMode)ShowCloudPosition(null);else ResetTimeline();}}
        finally{reading=false;if(!closed){if(!prefs.Enabled("media")){ClearSession();SetMode(false,false);}TickLyrics();DrawActivity();}}
    }
    async Task ReadSystemMedia(){await ReadSession(await FindSession());}
    async Task ReadSession(Session selected){
            if(closed)return;
            var state=Playback(selected);
            bool running=state!=null&&state.PlaybackStatus==Status.Playing;
            string source=selected==null?null:selected.SourceAppUserModelId;
            string player=AudioStatus.MusicPlayerName(source);
            if(!running){
                var stream=await Task.Run(()=>AudioStatus.PlayingMusicOutput());
                if(closed)return;
                if(stream!=null&&stream.Player!=player){
                    var match=manager==null?null:manager.GetSessions().FirstOrDefault(s=>AudioStatus.MusicPlayerName(s.SourceAppUserModelId)==stream.Player);
                    state=Playback(match);
                    if(state==null){ShowMusicOutput(stream);return;}
                    selected=match;source=match.SourceAppUserModelId;player=stream.Player;
                }
                if(state==null||state.PlaybackStatus!=Status.Paused&&state.PlaybackStatus!=Status.Playing){ShowMusicOutput(stream);return;}
                running=state.PlaybackStatus==Status.Playing||stream!=null&&stream.Peak>.0001f;
            }
            if(player=="网易云音乐"){
                selected=await CloudTimeline.Prefer(selected,manager);
                if(closed)return;
                state=Playback(selected);
                if(state==null||state.PlaybackStatus!=Status.Playing&&state.PlaybackStatus!=Status.Paused){ShowMusicOutput(null);return;}
                source=selected.SourceAppUserModelId;
                running=state.PlaybackStatus==Status.Playing;
            }
            Select(selected);
            SetMode(true,running);
            if(String.IsNullOrWhiteSpace(song.Text))song.Text=player??"媒体播放";
            if(DateTime.UtcNow>=retryMetadata){
                int version=metadataRevision;
                retryMetadata=DateTime.UtcNow.AddSeconds(5);
                GlobalSystemMediaTransportControlsSessionMediaProperties props=null;
                try{props=await Desktop.Result<GlobalSystemMediaTransportControlsSessionMediaProperties>(selected.TryGetMediaPropertiesAsync());}catch(Exception){}
                if(closed || version!=metadataRevision)return;
                if(props!=null&&!String.IsNullOrWhiteSpace(props.Title)){
                    song.Text=props.Title;
                    artist.Text=CloudTimeline.Performer(props);
                    string key=MediaKey(source,props,player=="网易云音乐");
                    if(key!=trackKey){
                        ClearLyricTrack();
                        lyricAlbum=props.AlbumTitle??"";
                        lyricSongId=player=="网易云音乐"?CloudTimeline.SongId(props):"";
                        allowSongLookup=IslandLyrics.MusicSource(source);
                        if(dragging){dragging=false;rail.ReleaseMouseCapture();}
                        trackKey=key;SetArt(null);
                        canSeek=false;
                        backgroundClock.Reset();cloudSample=accessibleSample=retryAlbum=DateTime.MinValue;
                        publishedDuration=cloudDuration=knownCloudLength=0;accessiblePosition=null;
                        if(player=="网易云音乐")ShowCloudPosition(null);
                        else ResetTimeline();
                    }
                    var cover=haveArt&&version==loadedRevision?null:await Cover(props.Thumbnail);
                    if(closed || version!=metadataRevision)return;
                    if(cover!=null)SetArt(cover);loadedRevision=version;
                    if(haveArt)retryMetadata=DateTime.UtcNow.AddSeconds(15);
                }
            }
            var controls=state.Controls;prev.IsEnabled=controls.IsPreviousEnabled;next.IsEnabled=controls.IsNextEnabled;
            play.IsEnabled=playing?controls.IsPauseEnabled:controls.IsPlayEnabled;
            play.Content=playing?"\uE769":"\uE768";play.ToolTip=playing?"暂停":"播放";
            compact.ToolTip=song.Text+(String.IsNullOrWhiteSpace(artist.Text)?"":" · "+artist.Text);
            if(dragging||commandPending)return;
            if(player=="网易云音乐"){
                await ReadCloudPosition(selected);
                return;
            }
            cloudMode=false;
            var timeline=selected.GetTimelineProperties();
            var first=timeline==null?TimeSpan.Zero:timeline.StartTime;
            var last=timeline==null?TimeSpan.Zero:timeline.EndTime;
            if(timeline!=null&&last<=first&&timeline.MaxSeekTime>timeline.MinSeekTime){first=timeline.MinSeekTime;last=timeline.MaxSeekTime;}
            if(trackKey!=null)backgroundClock.Update(running,state.PlaybackRate??1);
            if(last>first)publishedDuration=(last-first).TotalSeconds;
            else if(publishedDuration>0&&trackKey!=null){
                double pos=Math.Min(publishedDuration,backgroundClock.Position);
                canSeek=accessibleMode=cloudMode=false;rail.Cursor=Cursors.Arrow;rail.Opacity=1;
                rail.ToolTip="根据上次收到的播放位置推算";
                fraction=pos/publishedDuration;progress.Width=rail.ActualWidth*fraction;
                elapsed.Text="≈"+TimeLabel(pos);remaining.Text="−"+TimeLabel(publishedDuration-pos);return;
            }
            if(expanded&&(!controls.IsPlaybackPositionEnabled||last<=first)){
                if((DateTime.UtcNow-accessibleSample).TotalSeconds>(accessiblePosition.HasValue?1:6)){
                    var value=await accessible.Position(selected.SourceAppUserModelId,null);
                    if(closed||session!=selected||!expanded||dragging||commandPending)return;
                    accessiblePosition=value;accessibleSample=DateTime.UtcNow;
                }
                if(accessiblePosition.HasValue){
                    canSeek=accessibleMode=true;percentOnly=last<=first;
                    start=percentOnly?TimeSpan.Zero:first;end=percentOnly?TimeSpan.FromSeconds(100):last;
                    fraction=Math.Max(0,Math.Min(1,accessiblePosition.Value));UpdatePreview();
                    rail.Opacity=1;rail.Cursor=Cursors.Hand;rail.ToolTip="拖动调整播放器进度";return;
                }
            }
            accessibleMode=percentOnly=false;start=first;end=last;
            minSeek=timeline==null?first:timeline.MinSeekTime;maxSeek=timeline==null?last:timeline.MaxSeekTime;
            if(maxSeek<=minSeek){minSeek=start;maxSeek=end;}
            canSeek=controls.IsPlaybackPositionEnabled && maxSeek>minSeek && end>start;
            rail.Cursor=canSeek?Cursors.Hand:Cursors.Arrow;
            rail.ToolTip=canSeek?"点击或拖动调整歌曲进度":end>start?"播放器仅提供进度显示":"播放器未提供时间轴";
            rail.Opacity=canSeek?1:.65;
            if(dragging||commandPending)return;
            if(end<=start){
                fraction=0;progress.Width=0;elapsed.Text="–:––";
                remaining.Text="–:––";
            }
            if(end>start){
                var age=Math.Max(0,(DateTimeOffset.UtcNow-timeline.LastUpdatedTime).TotalSeconds);
                double position=timeline.Position.TotalSeconds;
                if(playing && timeline.LastUpdatedTime.Year>2000)position+=age*(state.PlaybackRate??1);
                double duration=(end-start).TotalSeconds;
                double t=Math.Max(0,Math.Min(duration,position-start.TotalSeconds));
                backgroundClock.Align(t);
                elapsed.Text=TimeLabel(t);remaining.Text="−"+TimeLabel(duration-t);
                fraction=t/duration;progress.Width=rail.ActualWidth*fraction;
            }
    }
    static string MediaKey(string source,GlobalSystemMediaTransportControlsSessionMediaProperties props,bool netease){
        string key=source+"\n"+props.Title+"\n"+CloudTimeline.Performer(props)+"\n"+props.AlbumTitle;
        return netease?key+"\n"+CloudTimeline.SongId(props):key;
    }
    async Task ReadCloudPosition(Session target){
        ShowCloudPosition(CloudTimeline.Read(target));
        if(trackKey==null||cloudDuration>0||DateTime.UtcNow-cloudSample<TimeSpan.FromSeconds(12))return;
        int revision=metadataRevision;
        cloudSample=DateTime.UtcNow;
        var local=await cloud.MetadataFor(song.Text,artist.Text);
        if(closed||target!=session||revision!=metadataRevision||dragging||commandPending||local==null)return;
        if(knownCloudLength<=0)knownCloudLength=local.Duration;
        if(!haveArt&&local.Artwork!=null&&DateTime.UtcNow>=retryAlbum){
            retryAlbum=DateTime.UtcNow.AddSeconds(30);LoadAlbum(local.Artwork,trackKey);
        }
        ShowCloudPosition(CloudTimeline.Read(target));
    }
    void ShowCloudPosition(CloudTimeline.Snapshot sample){
        cloudMode=true;accessibleMode=percentOnly=false;
        if(sample!=null)knownCloudLength=(sample.Last-sample.First).TotalSeconds;
        if(sample==null||!sample.HasPosition){
            // Keep a known length separate from the live timeline used by lyrics.
            cloudDuration=0;start=end=minSeek=maxSeek=TimeSpan.Zero;
            fraction=0;progress.Width=0;canSeek=false;
            elapsed.Text="--:--";remaining.Text=knownCloudLength>0?"共 "+TimeLabel(knownCloudLength):"--:--";
            rail.ToolTip="网易云音乐未提供实时进度，请确认 InfLink-rs 已启用系统媒体控制（SMTC）";
        }else{
            start=sample.First;end=sample.Last;minSeek=sample.Min;maxSeek=sample.Max;
            cloudDuration=knownCloudLength;
            double position=(sample.Position-start).TotalSeconds;
            fraction=position/cloudDuration;progress.Width=rail.ActualWidth*fraction;
            elapsed.Text=TimeLabel(position);remaining.Text="−"+TimeLabel((end-sample.Position).TotalSeconds);
            canSeek=sample.CanSeek&&trackKey!=null;
            rail.ToolTip=canSeek?"点击或拖动调整网易云音乐进度":"网易云音乐当前仅提供进度显示";
        }
        rail.Cursor=canSeek?Cursors.Hand:Cursors.Arrow;
        rail.Opacity=canSeek?1:.65;
    }
    async void LoadAlbum(Uri uri,string key){
        try{
            var image=await Cover(RandomAccessStreamReference.CreateFromUri(uri));
            if(!closed&&trackKey==key&&!haveArt&&image!=null)SetArt(image);
        }catch(Exception){}
    }
    static string TimeLabel(double s){int seconds=(int)Math.Floor(s);return String.Format("{0}:{1:00}",seconds/60,seconds%60);}
    void SetMode(bool active,bool running){
        bool animate=active&&running&&DockSettings.AnimationsEnabled;
        bool changed=hasMedia!=active || playing!=running || waveAnimated!=animate;
        waveAnimated=animate;
        hasMedia=active;playing=running;
        // Compact visibility belongs to the active event. Metadata can take
        // several dispatcher turns to arrive while a call or timer is visible.
        Part<StackPanel>("Player").Visibility=active?Visibility.Visible:Visibility.Collapsed;
        Part<StackPanel>("Idle").Visibility=active?Visibility.Collapsed:Visibility.Visible;
        if(!changed)return;
        if(active)play.Content=running?"\uE769":"\uE768";
        foreach(var band in new[]{wave,detailWave})for(int i=0;i<band.Children.Count;i++){
            var bar=(Border)band.Children[i];bar.BeginAnimation(HeightProperty,null);bar.Height=active?4+(i*5)%9:4;
            if(animate){
                var pulse=new DoubleAnimation(3,8+(i*7)%10,TimeSpan.FromMilliseconds(270+(i*57)%180)){AutoReverse=true,RepeatBehavior=RepeatBehavior.Forever,BeginTime=TimeSpan.FromMilliseconds(i*47)};

                bar.AnimateAtDisplayRate(HeightProperty,pulse);
            }
        }
        DrawActivity();
    }
    async void Transport(int direction){
        var target=session;if(target==null||commandPending)return;commandPending=true;
        try{
            var op=direction<0?target.TrySkipPreviousAsync():direction>0?target.TrySkipNextAsync():playing?target.TryPauseAsync():target.TryPlayAsync();
            await Desktop.Result<bool>(op);
        }catch(Exception){}finally{commandPending=false;ReadMedia();}
    }
    void PreviewSeek(MouseEventArgs e){
        fraction=Math.Max(0,Math.Min(1,e.GetPosition(rail).X/Math.Max(1,rail.ActualWidth)));
        UpdatePreview();
    }
    void UpdatePreview(){
        double duration=(end-start).TotalSeconds;progress.Width=rail.ActualWidth*fraction;
        elapsed.Text=percentOnly?Math.Round(fraction*100)+"%":TimeLabel(duration*fraction);
        remaining.Text=percentOnly?"":"−"+TimeLabel(duration*(1-fraction));
    }
    async Task SeekCloud(Session target,long ticks){
        int revision=metadataRevision;
        string key=trackKey;
        Func<bool> current=()=>!closed&&target==session&&revision==metadataRevision&&key==trackKey;
        // The drag preview ends at mouse-up. Do not display the requested
        // position as a real one, even when Windows accepts the request.
        var from=start;var to=end;
        ShowCloudPosition(CloudTimeline.Read(target));
        if(!canSeek||!CloudTimeline.IsPlayer(target))return;
        var props=await CloudTimeline.Properties(target);
        if(!current())return;
        if(props==null||key!=MediaKey(target.SourceAppUserModelId,props,true)){
            retryMetadata=DateTime.MinValue;canSeek=false;return;
        }
        var sample=CloudTimeline.Read(target);
        ShowCloudPosition(sample);
        if(!canSeek||from!=sample.First||to!=sample.Last)return;
        ticks=Math.Max(sample.Min.Ticks,Math.Min(sample.Max.Ticks,ticks));
        bool accepted=await Desktop.Result<bool>(target.TryChangePlaybackPositionAsync(ticks),24);
        // The next InfLink-rs publication can take a second. Re-read SMTC,
        // never extrapolate from the clock or activate the player on failure.
        for(int i=0;i<=12&&current();i++){
            var observed=CloudTimeline.Read(target);
            ShowCloudPosition(observed);
            if(!accepted||observed!=null&&observed.HasPosition&&
               Math.Abs(observed.Position.Ticks-ticks)<=2*TimeSpan.TicksPerSecond)return;
            if(i<12)await Task.Delay(100);
        }
    }
    async void Seek(double fraction){
        var target=session;if(target==null||commandPending||!canSeek)return;
        fraction=Math.Max(0,Math.Min(1,fraction));
        long ticks=start.Ticks+(long)((end-start).Ticks*fraction);
        ticks=Math.Max(minSeek.Ticks,Math.Min(maxSeek.Ticks,ticks));
        commandPending=true;
        try{
            if(cloudMode)await SeekCloud(target,ticks);
            else if(accessibleMode){accessiblePosition=await accessible.Position(target.SourceAppUserModelId,fraction);accessibleSample=DateTime.MinValue;}
            else await Desktop.Result<bool>(target.TryChangePlaybackPositionAsync(ticks));
        }
        catch(Exception){}finally{commandPending=false;ReadMedia();}
    }
    static DoubleAnimation Motion(double from,double to){
        return new DoubleAnimation(from,to,TimeSpan.FromMilliseconds(DockSettings.AnimationsEnabled?260:0)){EasingFunction=new CubicEase{EasingMode=EasingMode.EaseOut}};
    }
    internal void ShowNotice(string heading,string preview,Action open){
        if(dragging)rail.ReleaseMouseCapture();
        openNotice=open;
        Part<TextBlock>("NoticeHeading").ClearValue(System.Windows.Automation.AutomationProperties.NameProperty);
        Part<TextBlock>("NoticePreview").ClearValue(System.Windows.Automation.AutomationProperties.NameProperty);
        Part<TextBlock>("NoticeHeading").Text=heading;
        Part<TextBlock>("NoticePreview").Text=preview;
        compact.Visibility=detail.Visibility=Visibility.Collapsed;
        Part<Button>("Notice").Visibility=Visibility.Visible;
        DrawActivity();
    }
    internal void SetNoticeGlyphs(string app,ChatActivation.Preview row){
        MessageBanners.SetGlyphs(Part<TextBlock>("NoticeHeading"),Part<TextBlock>("NoticePreview"),app,row);
    }
    internal void ClearNotice(){
        if(!ShowingNotice)return;
        openNotice=null;
        Part<Button>("Notice").Visibility=Visibility.Collapsed;
        Part<TextBlock>("NoticeHeading").Text=Part<TextBlock>("NoticePreview").Text="";
        Part<TextBlock>("NoticeHeading").ClearValue(System.Windows.Automation.AutomationProperties.NameProperty);
        Part<TextBlock>("NoticePreview").ClearValue(System.Windows.Automation.AutomationProperties.NameProperty);
        DrawActivity();
    }
    void Hover(bool over){
        Peek(over);
        hover.AnimateAtDisplayRate(ScaleTransform.ScaleXProperty,Motion(hover.ScaleX,over?1.018:1));
        hover.AnimateAtDisplayRate(ScaleTransform.ScaleYProperty,Motion(hover.ScaleY,over?1.025:1));
    }
    internal void Expand(bool value){
        if(ShowingNotice||expanded==value)return;
        expanded=value;
        if(!value)ResetPage();
        else if(current==null)Navigate(prefs.Enabled("search")?"search":"home");
        else Arm();
        DrawActivity();
        if(value){
            cloudSample=accessibleSample=DateTime.MinValue;
            detail.AnimateAtDisplayRate(OpacityProperty,Motion(0,1));
            slide.AnimateAtDisplayRate(TranslateTransform.YProperty,Motion(-8,0));
            ReadMedia();
        }
    }
}
