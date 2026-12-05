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

internal sealed class Island : Window {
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
    double? cloudFraction;
    DateTime cloudSample;
    IntPtr sampledPlayer;
    string trackKey;
    bool haveArt,lowerBound;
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
    int metadataRevision;
    int loadedRevision=-1;
    DateTime retryMetadata;
    TimeSpan start,end,minSeek,maxSeek;
    T Part<T>(string name) where T:FrameworkElement{return (T)layout.FindName(name);}
    public Island(){
        Title="Chino Docker design 灵动岛";Width=382;Height=197;ShowActivated=false;ShowInTaskbar=false;
        WindowStyle=WindowStyle.None;ResizeMode=ResizeMode.NoResize;AllowsTransparency=true;Background=null;
        using(var stream=typeof(Island).Assembly.GetManifestResourceStream("MusicIsland.xaml"))layout=(Grid)XamlReader.Load(stream);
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
        compact.MouseLeftButtonUp+=(s,e)=>Expand(true);shell.MouseLeftButtonUp+=(s,e)=>Expand(!expanded);
        Part<DockPanel>("Header").MouseLeftButtonUp+=(s,e)=>Expand(false);
        Part<StackPanel>("Idle").MouseLeftButtonUp+=(s,e)=>Expand(false);
        MouseEnter+=(s,e)=>Hover(true);MouseLeave+=(s,e)=>{Hover(false);if(expanded&&!dragging)Expand(false);};
        KeyDown+=(s,e)=>{if(e.Key==Key.Escape)Expand(false);};
        IsVisibleChanged+=(s,e)=>{if(!IsVisible && expanded)Expand(false);};
        Closed+=(s,e)=>{closed=true;ClearSession();};
        UpdateStatus();
    }
    internal void Tint(Color tint){
        var brush=new SolidColorBrush(WallpaperTint.Mix(tint,Colors.White,.6,255));brush.Freeze();
        foreach(Border bar in wave.Children)bar.Background=brush;
    }
    void Position(){var area=SystemParameters.WorkArea;Left=area.Left+(area.Width-Width)/2;if(Owner==null||Owner.Top>=0)Top=(Owner==null?0:Owner.Top)+3;}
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
        if(dragging){dragging=false;rail.ReleaseMouseCapture();}
        accessibleSample=DateTime.MinValue;accessiblePosition=null;accessibleMode=false;percentOnly=false;
        fraction=0;canSeek=false;session=selected;metadataRevision++;loadedRevision=-1;
        retryMetadata=DateTime.MinValue;song.Text=artist.Text="";
        try{if(session!=null)session.MediaPropertiesChanged+=MetadataChanged;}catch(System.Runtime.InteropServices.COMException){}
        trackKey=null;cloudSample=DateTime.MinValue;cloudFraction=null;cloudDuration=0;
        SetArt(null);
    }
    void MetadataChanged(Session sender,MediaPropertiesChangedEventArgs args){
        if(!Dispatcher.HasShutdownStarted)Dispatcher.BeginInvoke(new Action(()=>{if(sender==session && !closed){metadataRevision++;retryMetadata=DateTime.MinValue;ReadMedia();}}));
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
    }
    async void ReadMedia(){
        if(reading||closed)return;reading=true;
        try{
            if(systemMedia)await ReadSystemMedia();
            else{
                var stream=await Task.Run(()=>AudioStatus.PlayingMusicOutput());
                if(!closed)ShowMusicOutput(stream);
            }
        }
        catch(Exception){if(!closed)ResetTimeline();}
        finally{reading=false;}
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
                    artist.Text=String.IsNullOrWhiteSpace(props.Artist)?props.AlbumArtist:props.Artist;
                    string key=source+"\n"+song.Text+"\n"+artist.Text+"\n"+props.AlbumTitle;
                    if(key!=trackKey){
                        lowerBound=trackKey==null;trackKey=key;SetArt(null);
                        backgroundClock.Reset();cloudSample=accessibleSample=retryAlbum=DateTime.MinValue;
                        publishedDuration=cloudDuration=0;cloudFraction=accessiblePosition=null;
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
            var timeline=selected.GetTimelineProperties();
            var first=timeline.StartTime;var last=timeline.EndTime;
            if(last<=first&&timeline.MaxSeekTime>timeline.MinSeekTime){first=timeline.MinSeekTime;last=timeline.MaxSeekTime;}
            bool local=last<=first&&player=="网易云音乐";
            cloudMode=local;
            bool probeAccessible=true;
            if(trackKey!=null)backgroundClock.Update(running,state.PlaybackRate??1);
            if(last>first)publishedDuration=(last-first).TotalSeconds;
            else if(publishedDuration>0&&trackKey!=null){
                double pos=Math.Min(publishedDuration,backgroundClock.Position);
                canSeek=accessibleMode=cloudMode=false;rail.Cursor=Cursors.Arrow;rail.Opacity=1;
                rail.ToolTip="根据上次收到的播放位置推算";
                fraction=pos/publishedDuration;progress.Width=rail.ActualWidth*fraction;
                elapsed.Text="≈"+TimeLabel(pos);remaining.Text="−"+TimeLabel(publishedDuration-pos);return;
            }
            if(local&&trackKey!=null){
                var visiblePlayer=CloudTimeline.VisiblePlayer();
                probeAccessible=visiblePlayer!=IntPtr.Zero;
                if(visiblePlayer!=sampledPlayer){accessibleSample=DateTime.MinValue;accessiblePosition=null;}
                if(visiblePlayer!=sampledPlayer||(DateTime.UtcNow-cloudSample).TotalSeconds>(probeAccessible&&expanded?3:12)){
                    int revision=metadataRevision;
                    var value=await cloud.Sample(song.Text,artist.Text,null);
                    if(closed||selected!=session||revision!=metadataRevision||dragging||commandPending)return;
                    sampledPlayer=visiblePlayer;cloudSample=DateTime.UtcNow;
                    cloudFraction=value==null?null:value.Fraction;
                    if(value!=null){
                        cloudDuration=value.Duration;
                        if(value.Fraction.HasValue){backgroundClock.Align(value.Duration*value.Fraction.Value);lowerBound=false;}
                        if(!haveArt&&value.Artwork!=null&&DateTime.UtcNow>=retryAlbum){
                            retryAlbum=DateTime.UtcNow.AddSeconds(30);LoadAlbum(value.Artwork,trackKey);
                        }
                    }
                }
                if(cloudDuration>0){
                    accessibleMode=percentOnly=false;
                    start=minSeek=TimeSpan.Zero;end=maxSeek=TimeSpan.FromSeconds(cloudDuration);canSeek=probeAccessible&&cloudFraction.HasValue;
                    rail.Opacity=1;rail.Cursor=canSeek?Cursors.Hand:Cursors.Arrow;
                    rail.ToolTip=canSeek?"点击或拖动调整网易云音乐进度":lowerBound?"从识别到这首歌起累计的播放时间":"根据播放状态推算，下次取得播放器进度时校准";
                    double pos=Math.Min(cloudDuration,backgroundClock.Position);
                    fraction=pos/cloudDuration;progress.Width=rail.ActualWidth*fraction;
                    elapsed.Text=(lowerBound?"≥":canSeek?"":"≈")+TimeLabel(pos);
                    remaining.Text=lowerBound?"共 "+TimeLabel(cloudDuration):"−"+TimeLabel(cloudDuration-pos);return;
                }
            }
            if(expanded&&probeAccessible&&(!controls.IsPlaybackPositionEnabled||last<=first)){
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
            accessibleMode=percentOnly=false;start=first;end=last;minSeek=timeline.MinSeekTime;maxSeek=timeline.MaxSeekTime;
            if(maxSeek<=minSeek){minSeek=start;maxSeek=end;}
            canSeek=controls.IsPlaybackPositionEnabled && maxSeek>minSeek && end>start;
            rail.Cursor=canSeek?Cursors.Hand:Cursors.Arrow;
            rail.ToolTip=canSeek?"点击或拖动调整歌曲进度":end>start?"播放器仅提供进度显示":"播放器未提供时间轴";
            rail.Opacity=canSeek?1:.65;
            if(dragging||commandPending)return;
            if(end<=start){
                fraction=0;progress.Width=0;elapsed.Text="–:––";
                remaining.Text=local&&cloudDuration>0?"共 "+TimeLabel(cloudDuration):"–:––";
            }
            if(end>start){
                var age=Math.Max(0,(DateTimeOffset.UtcNow-timeline.LastUpdatedTime).TotalSeconds);
                double position=timeline.Position.TotalSeconds;
                if(playing && timeline.LastUpdatedTime.Year>2000)position+=age*(state.PlaybackRate??1);
                double duration=(end-start).TotalSeconds;
                double t=Math.Max(0,Math.Min(duration,position-start.TotalSeconds));
                backgroundClock.Align(t);lowerBound=false;
                elapsed.Text=TimeLabel(t);remaining.Text="−"+TimeLabel(duration-t);
                fraction=t/duration;progress.Width=rail.ActualWidth*fraction;
            }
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
        clock.Visibility=active?Visibility.Collapsed:Visibility.Visible;
        Part<Grid>("MiniPlayer").Visibility=active?Visibility.Visible:Visibility.Collapsed;
        Part<StackPanel>("Player").Visibility=active?Visibility.Visible:Visibility.Collapsed;
        Part<StackPanel>("Idle").Visibility=active?Visibility.Collapsed:Visibility.Visible;
        if(!active)compact.ToolTip="查看日期和电量";
        if(!changed)return;
        foreach(var band in new[]{wave,detailWave})for(int i=0;i<band.Children.Count;i++){
            var bar=(Border)band.Children[i];bar.BeginAnimation(HeightProperty,null);bar.Height=active?4+(i*5)%9:4;
            if(animate){
                var pulse=new DoubleAnimation(3,8+(i*7)%10,TimeSpan.FromMilliseconds(270+(i*57)%180)){AutoReverse=true,RepeatBehavior=RepeatBehavior.Forever,BeginTime=TimeSpan.FromMilliseconds(i*47)};
                Timeline.SetDesiredFrameRate(pulse,20);
                bar.BeginAnimation(HeightProperty,pulse);
            }
        }
        if(expanded)ResizeShell();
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
    async void Seek(double fraction){
        var target=session;if(target==null||commandPending||!canSeek)return;
        long ticks=start.Ticks+(long)((end-start).Ticks*Math.Max(0,Math.Min(1,fraction)));
        commandPending=true;
        try{
            if(accessibleMode){accessiblePosition=await accessible.Position(target.SourceAppUserModelId,fraction);accessibleSample=DateTime.MinValue;}
            else if(cloudMode){
                var value=await cloud.Sample(song.Text,artist.Text,Math.Max(0,Math.Min(1,fraction)));
                cloudSample=DateTime.MinValue;if(target==session&&value!=null&&value.Fraction.HasValue){
                    cloudFraction=value.Fraction;cloudDuration=value.Duration;backgroundClock.Align(value.Duration*value.Fraction.Value);lowerBound=false;
                }
            }else await Desktop.Result<bool>(target.TryChangePlaybackPositionAsync(Math.Max(minSeek.Ticks,Math.Min(maxSeek.Ticks,ticks))));
        }
        catch(Exception){}finally{commandPending=false;ReadMedia();}
    }
    static DoubleAnimation Motion(double from,double to){
        return new DoubleAnimation(from,to,TimeSpan.FromMilliseconds(DockSettings.AnimationsEnabled?260:0)){EasingFunction=new CubicEase{EasingMode=EasingMode.EaseOut}};
    }
    void ResizeShell(){
        shell.BeginAnimation(WidthProperty,Motion(shell.Width,ShowingNotice?352:expanded?(hasMedia?360:296):206));
        shell.BeginAnimation(HeightProperty,Motion(shell.Height,ShowingNotice?78:expanded?(hasMedia?175:76):28));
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
        ResizeShell();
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
        expanded=expanded&&IsMouseOver;
        detail.Visibility=expanded?Visibility.Visible:Visibility.Collapsed;
        compact.Visibility=expanded?Visibility.Collapsed:Visibility.Visible;
        ResizeShell();
    }
    void Hover(bool over){
        hover.BeginAnimation(ScaleTransform.ScaleXProperty,Motion(hover.ScaleX,over?1.018:1));
        hover.BeginAnimation(ScaleTransform.ScaleYProperty,Motion(hover.ScaleY,over?1.025:1));
    }
    internal void Expand(bool value){
        if(ShowingNotice||expanded==value)return;expanded=value;ResizeShell();
        compact.Visibility=value?Visibility.Collapsed:Visibility.Visible;
        detail.Visibility=value?Visibility.Visible:Visibility.Collapsed;
        if(value){
            cloudSample=accessibleSample=DateTime.MinValue;
            detail.BeginAnimation(OpacityProperty,Motion(0,1));
            slide.BeginAnimation(TranslateTransform.YProperty,Motion(-8,0));
            ReadMedia();
        }
    }
}
