using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using System.Runtime.InteropServices;

internal sealed partial class Island {
    readonly IslandOptions prefs=new IslandOptions();
    readonly IslandQueue activities=new IslandQueue();
    IslandActivity current,other;
    IslandSignals signals;
    IslandTools tools;
    IslandFeeds feeds;
    IslandDesk desk;
    IslandControl controls;
    IslandExtras extras;
    readonly DispatcherTimer pulse=new DispatcherTimer(DispatcherPriority.Background);
    readonly DispatcherTimer peekDelay=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(260)};
    Grid small,preview,card;
    Grid shortcuts;
    StackPanel indicators;
    Border panel,fill,strip,miniProgress;
    Button bubble;
    TextBlock smallIcon,shortTitle,valueLabel,peekTitle,peekInfo,cardTitle,cardInfo,cardIcon;
    TextBlock liveLine;
    Button firstAction,secondAction;
    bool peeking,urgent,pressed,dragFiles,leftDown;
    Point origin;
    TouchDevice touch;
    int touchStarted;
    double startOffset,offset,desiredWidth=-1,desiredHeight=-1;
    string page,cardId,themeKey,sticky,songHue="#FF82A0";
    DateTime stickyUntil;
    readonly DispatcherTimer settle=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(275)};
    bool light;
    DateTime lastTick;
    bool CanDismiss {
        get{
            // Clicking the Windows consent dialog belongs to the current page.
            if(page=="weather"&&desk!=null&&desk.WeatherPromptOpen){
                leftDown=true;
                return false;
            }
            return expanded&&IsEnabled&&!ShowingNotice&&Desktop.IsWindowEnabled(new System.Windows.Interop.WindowInteropHelper(this).Handle);
        }
    }
    static readonly FontFamily Icons=new FontFamily("Segoe MDL2 Assets");
    // Reuse frozen brushes. Album and activity accents can change indefinitely.
    [ThreadStatic] static Dictionary<Color,SolidColorBrush> palette;
    static Brush Paint(string rgb,byte opacity=255){
        Color c;
        try{c=(Color)ColorConverter.ConvertFromString(rgb??"#B1CDF8");}catch{c=Colors.LightSteelBlue;}
        c.A=opacity;
        if(palette==null)palette=new Dictionary<Color,SolidColorBrush>();
        SolidColorBrush brush;
        if(palette.TryGetValue(c,out brush))return brush;
        if(palette.Count>=128)palette.Clear();
        brush=new SolidColorBrush(c);brush.Freeze();return palette[c]=brush;
    }
    static TextBlock Label(string text,double size=13,string color="#F6F7FC",bool bold=false){
        return new TextBlock{Text=text,FontSize=size,Foreground=Paint(color),VerticalAlignment=VerticalAlignment.Center,
            TextTrimming=TextTrimming.CharacterEllipsis,FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal};
    }
    static TextBlock IslandGlyph(string text,string color,double size=18){
        var t=Label(text,size,color);t.FontFamily=Icons;t.HorizontalAlignment=HorizontalAlignment.Center;return t;
    }
    Button KeyButton(string label,Action click,double width=34,double height=32,string icon=null,string color="#EEF1FC"){
        var b=new Button{Style=(Style)layout.Resources["IslandKey"],Width=width,Height=height,ToolTip=label,
            Content=icon==null?Label(label,13,color,true):IslandGlyph(icon,color,16),Background=Paint("#BBC5EE",24)};
        System.Windows.Automation.AutomationProperties.SetName(b,label);
        b.Click+=(s,e)=>{e.Handled=true;if(click!=null)click();};return b;
    }
    static void Place(FrameworkElement t,HorizontalAlignment h,double x,double y){
        t.HorizontalAlignment=h;t.VerticalAlignment=VerticalAlignment.Top;
        t.Margin=h==HorizontalAlignment.Right?new Thickness(0,y,x,0):new Thickness(x,y,0,0);
    }
    static void Visible(UIElement t,bool show){t.Visibility=show?Visibility.Visible:Visibility.Collapsed;}
    void InitActivities(bool live){
        light=IslandOptions.Read("Light")=="1";
        double.TryParse(IslandOptions.Read("Offset"),out offset);
        small=new Grid{Height=28,IsHitTestVisible=false};
        smallIcon=IslandGlyph("","#FF9977",15);smallIcon.Width=21;Place(smallIcon,HorizontalAlignment.Left,8,6);
        shortTitle=Label("",12,"#FCFCFE",true);shortTitle.Margin=new Thickness(34,0,96,0);
        valueLabel=Label("",12,"#FF9977",true);valueLabel.MaxWidth=88;valueLabel.HorizontalAlignment=HorizontalAlignment.Right;valueLabel.Margin=new Thickness(0,0,12,0);
        miniProgress=new Border{Height=2,CornerRadius=new CornerRadius(1),VerticalAlignment=VerticalAlignment.Bottom,HorizontalAlignment=HorizontalAlignment.Left,Margin=new Thickness(15,0,0,1)};
        small.Children.Add(smallIcon);small.Children.Add(shortTitle);small.Children.Add(valueLabel);small.Children.Add(miniProgress);
        compact.Children.Add(small);
        liveLine=Label("",12,"#FFE2EC",true);
        liveLine.Width=114;liveLine.Margin=new Thickness(0,0,12,0);liveLine.TextAlignment=TextAlignment.Center;
        liveLine.IsHitTestVisible=false;compact.Children.Add(liveLine);
        preview=new Grid{Width=306,Height=31,Background=Brushes.Transparent,Cursor=Cursors.Hand};
        Place(preview,HorizontalAlignment.Center,0,32);
        peekTitle=Label("",13,"#F4F5F9",true);peekTitle.MaxWidth=175;peekTitle.HorizontalAlignment=HorizontalAlignment.Left;
        peekInfo=Label("",12,"#B4BDD6");peekInfo.MaxWidth=121;peekInfo.HorizontalAlignment=HorizontalAlignment.Right;
        preview.Children.Add(peekTitle);preview.Children.Add(peekInfo);layout.Children.Add(preview);
        bubble=KeyButton("切换活动",()=>{if(other!=null){SelectActivity(other.Id);DrawActivity();}},29,28,"");
        ((TextBlock)bubble.Content).FontSize=14;bubble.Background=Paint("#10121B");
        layout.Children.Add(bubble);
        indicators=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Top,Height=28,IsHitTestVisible=false};
        layout.Children.Add(indicators);
        card=new Grid{Width=354,Height=140,VerticalAlignment=VerticalAlignment.Top};
        cardIcon=IslandGlyph("","#A1D2FF",26);
        var pad=new Border{Width=52,Height=52,CornerRadius=new CornerRadius(18),Child=cardIcon};
        Place(pad,HorizontalAlignment.Left,0,18);
        cardTitle=Label("",17,"#FFFFFF",true);cardTitle.Width=285;Place(cardTitle,HorizontalAlignment.Left,66,19);
        cardInfo=Label("",12,"#BDC1D4");cardInfo.Width=285;cardInfo.TextWrapping=TextWrapping.Wrap;cardInfo.MaxHeight=36;Place(cardInfo,HorizontalAlignment.Left,66,45);
        fill=new Border{Height=5,CornerRadius=new CornerRadius(3),HorizontalAlignment=HorizontalAlignment.Left};
        strip=new Border{Width=354,Height=5,Background=Paint("#363944"),CornerRadius=new CornerRadius(3),Child=fill};
        Place(strip,HorizontalAlignment.Left,0,87);
        firstAction=KeyButton("打开",()=>Act(false),172,32);secondAction=KeyButton("更多",()=>Act(true),172,32);
        Place(firstAction,HorizontalAlignment.Left,0,104);Place(secondAction,HorizontalAlignment.Right,0,104);
        foreach(var child in new FrameworkElement[]{pad,cardTitle,cardInfo,strip,firstAction,secondAction})card.Children.Add(child);
        layout.Children.Add(card);
        shortcuts=new Grid{Width=354,VerticalAlignment=VerticalAlignment.Top};
        layout.Children.Add(shortcuts);
        panel=new Border{Width=368,VerticalAlignment=VerticalAlignment.Top,Margin=new Thickness(0,10,0,0)};
        layout.Children.Add(panel);
        detail.PreviewMouseWheel+=Wheel;card.PreviewMouseWheel+=Wheel;shortcuts.PreviewMouseWheel+=Wheel;
        settle.Tick+=(s,e)=>{settle.Stop();Height=PanelHeight(desiredHeight);};
        if(live){
            signals=new IslandSignals(Publish,Withdraw,prefs.Enabled);
            feeds=new IslandFeeds(Publish,Withdraw,prefs.Enabled);
        }
        tools=new IslandTools(CloseTools,Publish,Withdraw,prefs.Enabled);
        if(live){
            tools.BindClipboard(this,()=>{
                if(!IsVisible||ShowingNotice)return;
                if(expanded&&page=="clipboard")Expand(false);else Navigate("clipboard");
            });
            InitClock();
        }
        pulse.Interval=TimeSpan.FromMilliseconds(400);
        pulse.Tick+=(s,e)=>Tick();pulse.Start();
        peekDelay.Tick+=(s,e)=>{peekDelay.Stop();if(compact.IsMouseOver&&!expanded&&!ShowingNotice&&!pressed){peeking=true;DrawActivity();}};
        foreach(var el in new FrameworkElement[]{compact,preview,shell}){
            el.MouseLeftButtonDown+=BeginGesture;el.MouseLeftButtonUp+=EndGesture;el.MouseMove+=MoveGesture;
            el.LostMouseCapture+=(s,e)=>pressed=false;
            el.TouchDown+=TouchBegin;el.TouchUp+=TouchFinish;
            el.LostTouchCapture+=(s,e)=>{if(touch==e.TouchDevice)touch=null;};
            el.MouseRightButtonUp+=(s,e)=>{e.Handled=true;IslandMenu();};
            el.PreviewMouseWheel+=Wheel;
            Stylus.SetIsPressAndHoldEnabled(el,false);
        }
        AllowDrop=true;
        PreviewDragOver+=(s,e)=>{
            if(!prefs.Enabled("files")||!e.Data.GetDataPresent(DataFormats.FileDrop))return;
            e.Handled=true;e.Effects=DragDropEffects.Copy;
            if(!dragFiles){dragFiles=true;DrawActivity();}
        };
        DragLeave+=(s,e)=>{if(dragFiles){dragFiles=false;DrawActivity();}};
        PreviewDrop+=(s,e)=>{
            dragFiles=false;
            if(prefs.Enabled("files")&&e.Data.GetDataPresent(DataFormats.FileDrop)){
                e.Handled=true;e.Effects=DragDropEffects.Copy;
                var paths=e.Data.GetData(DataFormats.FileDrop) as string[];
                if(paths!=null){tools.Drop(paths);Navigate("files");}
            }
            DrawActivity();
        };
        Deactivated+=(s,e)=>{if(CanDismiss&&!IsMouseOver&&!dragging&&Mouse.Captured==null)Expand(false);};
        DrawActivity();
    }
    void StopActivities(){
        pulse.Stop();peekDelay.Stop();settle.Stop();
        if(detached!=null)detached.Close();
        if(lyrics!=null)lyrics.Dispose();
        if(signals!=null)signals.Dispose();if(feeds!=null)feeds.Dispose();tools.Dispose();
        if(desk!=null)desk.Dispose();if(controls!=null)controls.Dispose();if(extras!=null)extras.Dispose();
    }
    double Offset(double screen){
        if(double.IsNaN(offset)||double.IsInfinity(offset))offset=0;
        double bound=Math.Max(0,(screen-Width)/2);return Math.Min(bound,Math.Max(-bound,offset));
    }
    void BeginGesture(object s,MouseButtonEventArgs e){
        if(expanded||ShowingNotice||touch!=null)return;
        e.Handled=true;origin=PointToScreen(e.GetPosition(this));startOffset=offset;
        pressed=((UIElement)s).CaptureMouse();peekDelay.Stop();
    }
    Vector Travel(MouseEventArgs e){
        var raw=PointToScreen(e.GetPosition(this))-origin;
        return PresentationSource.FromVisual(this).CompositionTarget.TransformFromDevice.Transform(raw);
    }
    void MoveGesture(object s,MouseEventArgs e){
        if(!pressed||e.LeftButton!=MouseButtonState.Pressed||(Keyboard.Modifiers&ModifierKeys.Shift)==0)return;
        offset=startOffset+Travel(e).X;offset=Offset(SystemParameters.WorkArea.Width);Position();
    }
    void EndGesture(object s,MouseButtonEventArgs e){
        if(!pressed)return;
        e.Handled=true;var delta=Travel(e);pressed=false;((UIElement)s).ReleaseMouseCapture();
        if(offset!=startOffset){IslandOptions.Save("Offset",Math.Round(offset).ToString());return;}
        FinishGesture(delta,(Keyboard.Modifiers&ModifierKeys.Control)!=0);
    }
    void TouchBegin(object s,TouchEventArgs e){
        if(expanded||ShowingNotice||pressed)return;
        e.Handled=true;
        if(touch!=null)return;
        origin=PointToScreen(e.GetTouchPoint(this).Position);
        touchStarted=e.Timestamp;
        if(e.TouchDevice.Capture((IInputElement)s))touch=e.TouchDevice;
        peekDelay.Stop();
    }
    void TouchFinish(object s,TouchEventArgs e){
        if(touch!=e.TouchDevice)return;
        e.Handled=true;
        var delta=PointToScreen(e.GetTouchPoint(this).Position)-origin;
        touch=null;e.TouchDevice.Capture(null);
        if(ShowingNotice||expanded)return;
        var source=PresentationSource.FromVisual(this);if(source==null)return;
        var distance=source.CompositionTarget.TransformFromDevice.Transform(delta);
        if(distance.Length<18&&unchecked((uint)(e.Timestamp-touchStarted))>=600){IslandMenu();return;}
        FinishGesture(distance,false);
    }
    void FinishGesture(Vector delta,bool hide){
        peeking=false;
        if(Math.Abs(delta.X)>38&&Math.Abs(delta.X)>Math.Abs(delta.Y)){HideCurrent();return;}
        if(delta.Y>26&&prefs.Enabled("search")){Navigate("search");return;}
        if(hide){HideCurrent();return;}
        Expand(true);
    }
    void Wheel(object s,MouseWheelEventArgs e){
        e.Handled=true;
        if(e.Delta<0){if(expanded)Navigate("home");else Expand(true);}
        else if(page!=null&&current!=null)OpenActivity(current.Id);else Expand(false);
    }
    void HideCurrent(){
        if(current!=null)activities.Hide(current.Id);
        sticky=null;Expand(false);DrawActivity();
    }
    void SelectActivity(string id){
        activities.Choose(id);sticky=id;
        stickyUntil=DateTime.UtcNow.AddSeconds(8);
    }
    void IslandMenu(){
        var m=new ContextMenu();
        Action<string,Action> add=(label,action)=>{var item=new MenuItem{Header=label};item.Click+=(s,e)=>action();m.Items.Add(item);};
        add("实时活动",()=>Navigate("activities"));
        if(prefs.Enabled("search"))add("搜索",()=>Navigate("search"));
        if(prefs.Enabled("clipboard"))add("剪贴板",()=>Navigate("clipboard"));
        if(prefs.Enabled("ai"))add("AI 助手",()=>Navigate("ai"));
        add("更多工具",()=>Navigate("home"));
        if(current!=null)add("暂时隐藏当前活动",HideCurrent);
        add("恢复居中",()=>{offset=0;IslandOptions.Save("Offset","0");Position();});
        add("网易云音乐联动",()=>{Expand(false);InfLinkSetup.Open();});
        add("灵动岛设置",()=>Navigate("prefs"));
        m.PlacementTarget=compact;m.IsOpen=true;
    }
    void Peek(bool on){
        peekDelay.Stop();if(on&&prefs.Enabled("peek")&&!expanded&&!ShowingNotice)peekDelay.Start();
        if(!on&&peeking&&!pressed){peeking=false;DrawActivity();}
    }
    internal void Observe(string app,string text,Action open){if(!closed&&feeds!=null)feeds.Observe(app,text,open);}
    internal void ForgetLive(){if(!closed&&feeds!=null){feeds.ForgetNotice();Withdraw("live");}}
    internal bool IslandVolume {get{return IsVisible&&prefs.Enabled("volume");}}
    void Publish(IslandActivity a){
        if(closed||a==null||String.IsNullOrEmpty(a.Id))return;
        if(!Dispatcher.CheckAccess()){if(!Dispatcher.HasShutdownStarted)Dispatcher.BeginInvoke(new Action(()=>Publish(a)));return;}
        if(!prefs.Enabled(a.Id))return;
        if(a.Id=="call"&&!activities.Contains("call"))sticky=null;
        activities.Set(a,DateTime.UtcNow);
        // On continuous knob turns the activity, its priority, its actions and
        // the neighbouring bubble are unchanged. Refresh the existing controls
        // without recreating the stack or restarting its entrance transition.
        if(a.Id=="volume"&&current!=null&&current.Id==a.Id&&current.Color==a.Color&&
           !ShowingNotice&&page==null&&!dragFiles){
            current=a;
            double fraction=a.Progress??0;
            smallIcon.Text=a.Glyph;valueLabel.Text=a.Compact;miniProgress.Width=fraction*206;
            compact.ToolTip=a.Title+"  "+a.Subtitle;
            if(peeking)peekInfo.Text=a.Subtitle;
            if(expanded){
                cardIcon.Text=a.Glyph;cardInfo.Text=a.Subtitle;
                cardInfo.ToolTip=a.Subtitle;fill.Width=fraction*354;
            }
            return;
        }
        DrawActivity();
    }
    void Withdraw(string id){
        if(closed)return;
        if(!Dispatcher.CheckAccess()){if(!Dispatcher.HasShutdownStarted)Dispatcher.BeginInvoke(new Action(()=>Withdraw(id)));return;}
        activities.Clear(id);if(sticky==id)sticky=null;DrawActivity();
    }
    void Tick(){
        if(closed)return;
        if(CanDismiss){
            bool down=Desktop.GetAsyncKeyState(1)<0||Desktop.GetAsyncKeyState(2)<0;
            if(down&&!leftDown&&!IsMouseOver&&Mouse.Captured==null&&!dragging)Expand(false);
            leftDown=down;
        }
        var now=DateTime.UtcNow;
        if(sticky!=null&&now>stickyUntil&&!expanded){sticky=null;DrawActivity();}
        if(activities.Expire(now))DrawActivity();
        if(now.Ticks/TimeSpan.TicksPerSecond==lastTick.Ticks/TimeSpan.TicksPerSecond)return;
        lastTick=now;
        TickClock();TickLyrics();
    }
    void Act(bool second){
        var item=current;if(item==null)return;
        var action=second?item.Second:item.Open;if(action==null)return;
        Expand(false);
        try{action();}catch(Exception error){RunLog.Error("island.action",error);}
    }
    void Morph(){
        bool full=page!=null;
        double w=ShowingNotice?352:expanded?402:peeking||dragFiles?338:current!=null&&current.Id!="media"?236:206;
        double h=ShowingNotice?78:expanded?(full?382:current!=null&&current.Id=="media"?174:
            current!=null&&(current.Open!=null||current.Second!=null)?154:108):peeking||dragFiles?69:28;
        if(w==desiredWidth&&h==desiredHeight)return;
        desiredWidth=w;desiredHeight=h;
        settle.Stop();
        if(Height>PanelHeight(h)&&DockSettings.AnimationsEnabled)settle.Start();
        else Height=PanelHeight(h);
        shell.CornerRadius=new CornerRadius(h<40?15:26);
        shell.AnimateAtDisplayRate(WidthProperty,Motion(shell.Width,w));
        shell.AnimateAtDisplayRate(HeightProperty,Motion(shell.Height,h));
    }

    IslandLyrics lyrics;
    string shownLyrics;
    void ClearLyricTrack(){
        lyricSongId=lyricAlbum="";allowSongLookup=false;
        shownLyrics=null;
        if(lyrics!=null)lyrics.Update("","",null,false);
    }
    IslandLyrics LyricsController(){
        if(lyrics==null){
            lyrics=new IslandLyrics();
            lyrics.TurnOff=()=>{
                if(prefs.Enabled("lyrics"))prefs.Toggle("lyrics");
                StopLyrics();
                if(page=="lyrics")Navigate("home");
                else if(page=="prefs")Navigate("prefs");
                else DrawActivity();
            };
            lyrics.Changed=()=>{
                if(closed||lyrics==null||!prefs.Enabled("lyrics")||shownLyrics==lyrics.Current)return;
                shownLyrics=lyrics.Current;DrawActivity();
            };
        }
        return lyrics;
    }
    void StopLyrics(){
        if(detached!=null&&detachedId=="lyrics")detached.Close();
        if(lyrics!=null)lyrics.Dispose();
        lyrics=null;shownLyrics=null;cardId=null;
    }
    void TickLyrics(){
        if(!prefs.Enabled("lyrics")||!prefs.Enabled("media")||!hasMedia||trackKey==null){
            shownLyrics=null;if(lyrics!=null)lyrics.Update("","",null,false);return;
        }
        double duration=publishedDuration>0?publishedDuration:cloudDuration;
        if(duration<=0&&!percentOnly)duration=(end-start).TotalSeconds;
        LyricsController().UpdateTrack(song.Text,artist.Text,duration>0?(double?)(fraction*duration):null,
            playing,lyricAlbum,lyricSongId,duration>0?duration:knownCloudLength,allowSongLookup);
        if(shownLyrics!=lyrics.Current){shownLyrics=lyrics.Current;DrawActivity();}
    }
    void DrawActivity(){
        if(closed||panel==null)return;
        if(hasMedia&&prefs.Enabled("media")){
            activities.Set(new IslandActivity{Id="media",Title=song.Text,Subtitle=artist.Text,Compact=playing?"正在播放":"已暂停",
                Glyph="\uE8D6",Color=songHue,Priority=playing?30:10},DateTime.UtcNow);
        }else activities.Clear("media");
        var all=activities.Sorted(prefs);
        var list=activities.Visible(all);
        var previous=current;
        current=list.FirstOrDefault();
        // Never move a live action button under the user's finger.
        if((expanded||sticky!=null)&&!ShowingNotice&&list.Length>0){
            var requested=list.FirstOrDefault(x=>x.Id==(sticky??(previous==null?null:previous.Id)));
            if(requested!=null&&(expanded&&current.Priority<95||current.Id=="call"&&requested.Id==sticky))current=requested;
        }
        if(current==null&&expanded&&page==null){expanded=false;ResetPage();}
        if((current==null?null:current.Id)!=(previous==null?null:previous.Id)){
            if(current!=null&&current.Id=="volume")compact.BeginAnimation(OpacityProperty,null);
            else compact.AnimateAtDisplayRate(OpacityProperty,Motion(.32,1));
        }
        other=list.FirstOrDefault(a=>a!=current&&a.Id!="mic"&&a.Id!="camera");
        if(sticky!=null&&list.All(a=>a.Id!=sticky))sticky=null;
        bool media=current!=null&&current.Id=="media",active=current!=null&&!media;
        bool mini=!expanded&&!ShowingNotice;
        urgent=list.Any(x=>x.Priority>=80&&x.Id!="call"||x.Id=="call"&&x.Second!=null);
        bool peek=mini&&(peeking||dragFiles);
        Visible(compact,mini);Visible(preview,peek);
        Visible(clock,!active&&!media);Visible(small,active);Visible(Part<Grid>("MiniPlayer"),media);
        Visible(liveLine,media&&prefs.Enabled("lyrics")&&!String.IsNullOrEmpty(shownLyrics));
        liveLine.Text=(shownLyrics??"").Replace('\n',' ');
        liveLine.Foreground=light?Paint("#492034"):Paint("#FFE1EC");
        Visible(bubble,mini&&!peek&&other!=null);
        Visible(indicators,mini&&!peek);
        bool showCard=expanded&&page==null&&!ShowingNotice;
        if(page=="activities")UpdateLiveList(all);
        if(page=="home"&&liveCount!=null)liveCount.Text="活动  "+all.Length;
        Visible(detail,showCard&&media);Visible(card,showCard&&active);
        Visible(panel,expanded&&page!=null&&!ShowingNotice);
        Visible(shortcuts,showCard);
        string accent=ShowingNotice?"#81AEFF":page=="ai"?"#B08AFF":page=="search"||current==null?"#8FCBFF":current.Color??"#9EC5FF";
        bool pale=light&&mini;
        string key=accent+(pale?"L":"D")+(expanded?page??"card":"");
        if(themeKey!=key){
            themeKey=key;
            var tint=((SolidColorBrush)Paint(accent)).Color;
            var baseTone=pale?Color.FromRgb(248,249,253):Color.FromRgb(13,14,20);
            var tone=WallpaperTint.Mix(baseTone,tint,mini ? .13 : .085,255);
            shell.Background=new LinearGradientBrush(tone,baseTone,45);
            shell.BorderBrush=Paint(pale?"#404762":"#D9DEFF",45);shell.BorderThickness=new Thickness(.75);
            clock.Foreground=shortTitle.Foreground=peekTitle.Foreground=Paint(pale?"#13182B":"#F8F9FC");
            peekInfo.Foreground=Paint(pale?"#43506B":"#B4BDD6");
        }
        compact.Width=active?236:206;
        if(active){
            var ink=Paint(pale?"#1D3554":accent);
            smallIcon.Text=current.Glyph;smallIcon.Foreground=ink;shortTitle.Text=current.Title;
            valueLabel.Text=current.Compact;valueLabel.Foreground=ink;
            double p=current.Progress??0;
            miniProgress.Width=Double.IsNaN(p)?0:Math.Min(1,Math.Max(0,p))*206;miniProgress.Background=ink;
            compact.ToolTip=current.Title+"  "+current.Subtitle;
            if(showCard){
                cardIcon.Text=current.Glyph;cardIcon.Foreground=Paint(accent);
                ((Border)cardIcon.Parent).Background=Paint(accent,32);
                cardTitle.Text=current.Title;cardInfo.Text=current.Subtitle;
                cardInfo.ToolTip=current.Subtitle;
                Visible(strip,current.Progress.HasValue);fill.Width=miniProgress.Width*354/206;fill.Background=Paint(accent);
                SetAction(firstAction,current.Open,current.ActionLabel??"打开",accent);
                SetAction(secondAction,current.Second,current.SecondLabel??"更多","#FF8588");
                firstAction.Width=current.Second==null?354:172;
            }
        }else if(!media)compact.ToolTip="点按搜索 · 长按或右键管理活动";
        if(peek){
            peekTitle.Text=dragFiles?"松开以暂存文件":current==null?Part<TextBlock>("Power").Text:current.Title;
            peekInfo.Text=dragFiles?"仅保存路径":current==null?(prefs.Enabled("search")?"点按搜索":"点按打开工具"):current.Subtitle;
        }
        if(other!=null&&mini&&!peek){
            Place(bubble,HorizontalAlignment.Center,compact.Width+40,0);
            var icon=(TextBlock)bubble.Content;
            icon.Text=other.Glyph;icon.Foreground=Paint(other.Color);
            bubble.ToolTip="切换到 "+other.Title;
        }
        // Hidden activities still need privacy indicators in the user's chosen order.
        int dots=0;
        foreach(var sensor in all){
            if(sensor.Id!="mic"&&sensor.Id!="camera")continue;
            if(dots==indicators.Children.Count)indicators.Children.Add(new Border{Width=6,Height=6,
                CornerRadius=new CornerRadius(3),Margin=new Thickness(2,0,2,0),BorderBrush=Paint("#222431"),BorderThickness=new Thickness(.5)});
            ((Border)indicators.Children[dots++]).Background=Paint(sensor.Id=="mic"?"#FF993B":"#56DE78");
        }
        while(indicators.Children.Count>dots)indicators.Children.RemoveAt(dots);
        Place(indicators,HorizontalAlignment.Center,compact.Width+(other!=null?102:35),0);
        if(showCard&&(cardId!=current.Id||shortcuts.Children.Count==0)){
            cardId=current.Id;
            shortcuts.Children.Clear();
            var more=KeyButton("更多工具",()=>Navigate("home"),32,30,"\uE712");
            Place(more,HorizontalAlignment.Right,0,media?30:19);shortcuts.Children.Add(more);
            detailWave.Margin=new Thickness(8,0,44,0);
            cardTitle.Width=cardInfo.Width=240;
            if(media&&prefs.Enabled("lyrics")){
                var words=KeyButton("同步歌词",()=>Navigate("lyrics"),36,30,"\uE8D2","#FFADC7");
                Place(words,HorizontalAlignment.Left,0,124);shortcuts.Children.Add(words);
            }
            if(media&&prefs.Enabled("search")){
                var find=KeyButton("搜索",()=>Navigate("search"),36,30,"\uE721","#A5D6FF");
                Place(find,HorizontalAlignment.Right,0,124);shortcuts.Children.Add(find);
            }
            card.AnimateAtDisplayRate(OpacityProperty,Motion(0,1));
        }
        Morph();
    }
    void SetAction(Button button,Action action,string name,string accent){
        Visible(button,action!=null);if(action==null)return;
        var label=(TextBlock)button.Content;
        label.Text=name;label.Foreground=Paint(accent);
        button.Background=Paint(accent,26);button.ToolTip=name;
        System.Windows.Automation.AutomationProperties.SetName(button,name);
    }
}
