using System;
using System.Diagnostics;
using Windows.Media.Control;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using System.Windows.Media.Imaging;
using System.Windows.Media.Effects;

internal sealed class TabletCenter : Window, ITabletQuickControls {
    readonly Grid canvas=new Grid{ClipToBounds=true};
    readonly bool controls;
    ImageSource frostedScene;
    double statusHeight;
    bool fromBottom;
    int Outward {get{return fromBottom?1:-1;}}
    readonly DispatcherTimer tick=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(650)};
    readonly StackPanel cards=new StackPanel();
    readonly MessageBanners messages;
    readonly TextBlock date=Text("",22),clock=Text("",84);
    readonly Button clear;
    readonly Button handle;
    readonly TranslateTransform panelSlide=new TranslateTransform();
    FrameworkElement sheet;
    bool dismissing;
    int historyVersion=-1;
    static TextBlock Text(string value,double size){
        return new TextBlock{Text=value,FontSize=size,Foreground=Brushes.White,VerticalAlignment=VerticalAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis};
    }
    static LinearGradientBrush Gradient(Color from,Color to,double angle){
        var brush=new LinearGradientBrush(from,to,angle);brush.Freeze();return brush;
    }
    internal static Border Glass(UIElement child,int radius){
        var surface=new Border{CornerRadius=new CornerRadius(radius),Padding=new Thickness(12),Child=child,
            Background=Gradient(Color.FromArgb(136,101,108,126),Color.FromArgb(156,27,30,40),63),
            BorderBrush=Gradient(Color.FromArgb(125,255,255,255),Color.FromArgb(40,222,230,255),64),BorderThickness=new Thickness(1)};
        var tile=new Border{Child=surface,CornerRadius=surface.CornerRadius,Margin=new Thickness(4),
            Effect=new DropShadowEffect{BlurRadius=9,ShadowDepth=2,Opacity=.23}};
        var sample=new ImageBrush{Stretch=Stretch.Fill};
        // Sample the blurred wallpaper at this tile's position, including after list scrolling.
        tile.LayoutUpdated+=(sender,e)=>{
            var center=Window.GetWindow(tile) as TabletCenter;
            if(center==null||center.frostedScene==null||!tile.IsVisible||tile.ActualWidth<1||tile.ActualHeight<1)return;
            double w=center.canvas.ActualWidth,h=center.canvas.ActualHeight+center.statusHeight;
            if(w<1||h<1)return;
            var origin=tile.TranslatePoint(new Point(),center.canvas);
            var region=new Rect(origin.X/w,(origin.Y+center.Top)/h,tile.ActualWidth/w,tile.ActualHeight/h);
            if(sample.ImageSource!=center.frostedScene)sample.ImageSource=center.frostedScene;
            if(sample.Viewbox!=region)sample.Viewbox=region;
            if(tile.Background!=sample)tile.Background=sample;
        };
        return tile;
    }
    internal void AttachDesktop(TabletDesktop desktop,ShellBars bar){
        fromBottom=bar.AtBottom;
        double screenHeight=SystemParameters.PrimaryScreenHeight;
        Left=0;
        var bounds=bar.VisibleBarBounds;
        Top=fromBottom?0:bounds.IsEmpty?0:Math.Max(0,bounds.Bottom);
        Height=Math.Max(1,fromBottom&&!bounds.IsEmpty?Math.Min(screenHeight,bounds.Top):screenHeight-Top);
        statusHeight=screenHeight-Height;
        if(fromBottom){
            handle.VerticalAlignment=VerticalAlignment.Top;
            var margin=sheet.Margin;sheet.Margin=new Thickness(margin.Left,margin.Bottom,margin.Right,margin.Top);
            if(controls)sheet.VerticalAlignment=VerticalAlignment.Bottom;
            if(DockSettings.AnimationsEnabled)panelSlide.Y=controls?42:66;
        }
        if(controls){
            // DWM composites the actual windows beneath this overlay on each frame.
            canvas.Background=Gradient(Color.FromArgb(67,12,15,22),Color.FromArgb(121,12,15,22),0);
            SourceInitialized+=(sender,e)=>TabletBackdrop.Enable(this);
            return;
        }
        var background=desktop.Wallpaper;
        var scene=new Grid{Margin=new Thickness(0,-Top,0,-(statusHeight-Top)),Background=background,IsHitTestVisible=false};
        // Render a small blurred copy once per pull-down. Labels and glyphs stay at monitor DPI.
        int w=Math.Max(1,(int)(Width/5)),h=Math.Max(1,(int)(screenHeight/5));
        var outline=new Border{Background=background,Effect=new BlurEffect{Radius=5}};
        var extent=new Rect(-8,-8,w+16,h+16);
        outline.Measure(extent.Size);outline.Arrange(extent);
        var blurred=new RenderTargetBitmap(w,h,96,96,PixelFormats.Pbgra32);
        blurred.Render(outline);blurred.Freeze();frostedScene=blurred;
        scene.Children.Add(new Border{Background=Gradient(Color.FromArgb(94,12,15,22),Color.FromArgb(136,10,12,18),90)});
        canvas.Children.Insert(0,scene);
    }
    internal TabletCenter(bool controls,MessageBanners messages){
        this.controls=controls;this.messages=messages;Topmost=true;Title=controls?"平板控制中心":"平板通知中心";
        WindowStyle=WindowStyle.None;ResizeMode=ResizeMode.NoResize;AllowsTransparency=!controls;Background=Brushes.Transparent;ShowInTaskbar=false;
        Left=0;Top=0;Width=SystemParameters.PrimaryScreenWidth;Height=SystemParameters.PrimaryScreenHeight;
        Foreground=Brushes.White;Resources["PanelInk"]=Brushes.White;
        GlassScroll.Apply(Resources,false);
        Resources["PanelHover"]=new SolidColorBrush(Color.FromArgb(65,255,255,255));
        canvas.UseLayoutRounding=true;canvas.Background=new SolidColorBrush(Color.FromRgb(28,37,55));Content=canvas;
        bool backdropPress=false;
        canvas.PreviewMouseLeftButtonDown+=(s,e)=>backdropPress=e.OriginalSource==canvas;
        canvas.MouseLeftButtonUp+=(s,e)=>{if(backdropPress&&e.OriginalSource==canvas)DismissPanel();backdropPress=false;};
        PreviewKeyDown+=(s,e)=>{if(e.Key==Key.Escape){DismissPanel();e.Handled=true;}};
        Deactivated+=(s,e)=>{if(IsVisible)Close();};Closed+=(s,e)=>tick.Stop();
        if(controls)BuildControls();
        else{
            var main=new DockPanel{Width=Math.Min(530,Width-28),Margin=new Thickness(0,Math.Max(24,Height*.06),0,60),HorizontalAlignment=HorizontalAlignment.Center};
            sheet=main;canvas.Children.Add(main);var head=new StackPanel();
            DockPanel.SetDock(head,System.Windows.Controls.Dock.Top);main.Children.Add(head);
            date.HorizontalAlignment=clock.HorizontalAlignment=HorizontalAlignment.Center;clock.FontSize=Math.Min(130,Math.Max(76,Height*.134));clock.FontWeight=FontWeights.SemiBold;
            clock.Effect=new DropShadowEffect{BlurRadius=12,ShadowDepth=2,Opacity=.32};
            date.FontSize=Math.Max(18,clock.FontSize*.2);
            head.Children.Add(date);head.Children.Add(clock);
            var title=new DockPanel{Margin=new Thickness(8,10,8,6)};clear=TabletDesktop.Button("清除记录",()=>{if(messages!=null)messages.ClearHistory();UpdateNotices();});
            DockPanel.SetDock(clear,System.Windows.Controls.Dock.Right);title.Children.Add(clear);title.Children.Add(Text("通知中心",24));head.Children.Add(title);
            var notifications=new ScrollViewer{Content=cards,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,PanningMode=PanningMode.VerticalOnly,CanContentScroll=false};
            notifications.ScrollChanged+=(sender,args)=>{
                if(!DockSettings.AnimationsEnabled)return;
                foreach(FrameworkElement card in cards.Children){
                    var scale=card.RenderTransform as ScaleTransform;
                    if(scale==null){scale=new ScaleTransform();card.RenderTransformOrigin=new Point(.5,.5);card.RenderTransform=scale;}
                    double top=card.TranslatePoint(new Point(),notifications).Y;
                    double visible=Math.Min(top+card.ActualHeight,notifications.ViewportHeight-top);
                    double ratio=Math.Max(0,Math.Min(1,visible/Math.Max(1,card.ActualHeight)));
                    scale.ScaleX=scale.ScaleY=.94+.06*ratio;
                }
            };
            main.Children.Add(notifications);
            tick.Tick+=(s,e)=>UpdateNotices();UpdateNotices();tick.Start();
        }
        handle=TabletDesktop.Button("收起",DismissPanel);handle.HorizontalAlignment=HorizontalAlignment.Center;handle.VerticalAlignment=VerticalAlignment.Bottom;
        handle.Width=190;handle.Height=46;handle.Content=new Border{Width=140,Height=5,CornerRadius=new CornerRadius(3),Background=Brushes.White};
        double? handleY=null;
        double grabY=0;
        handle.PreviewMouseLeftButtonDown+=(s,e)=>{handleY=e.GetPosition(canvas).Y;grabY=panelSlide.Y;};
        handle.PreviewMouseMove+=(s,e)=>{
            if(dismissing||!handleY.HasValue||!handle.IsMouseCaptured||e.LeftButton!=MouseButtonState.Pressed)return;
            double distance=Math.Max(0,Outward*(e.GetPosition(canvas).Y-handleY.Value));
            if(distance<6)return;
            panelSlide.BeginAnimation(TranslateTransform.YProperty,null);panelSlide.Y=grabY+Outward*Math.Min(150,distance*.62);
            canvas.BeginAnimation(UIElement.OpacityProperty,null);canvas.Opacity=Math.Max(.45,1-distance/420);
        };
        handle.PreviewMouseLeftButtonUp+=(s,e)=>{
            if(!handleY.HasValue)return;
            double distance=Outward*(e.GetPosition(canvas).Y-handleY.Value);handleY=null;
            if(distance>32){e.Handled=true;handle.ReleaseMouseCapture();DismissPanel();}
            else if(distance>6){e.Handled=true;handle.ReleaseMouseCapture();SettlePanel();}
        };
        handle.LostMouseCapture+=(s,e)=>{if(handleY.HasValue&&!dismissing){handleY=null;SettlePanel();}};
        canvas.Children.Add(handle);
        sheet.RenderTransform=panelSlide;
        if(DockSettings.AnimationsEnabled){
            canvas.Opacity=0;panelSlide.Y=controls?-42:-66;
        }
        Loaded+=(s,e)=>{if(!dismissing)SettlePanel();};
    }
    void SettlePanel(){
        TabletMotion.Move(panelSlide,TranslateTransform.YProperty,panelSlide.Y,0,285);
        TabletMotion.Move(canvas,UIElement.OpacityProperty,canvas.Opacity,1,215);
    }
    void DismissPanel(){
        if(dismissing||!IsVisible)return;
        dismissing=true;canvas.IsHitTestVisible=false;
        TabletMotion.Move(panelSlide,TranslateTransform.YProperty,panelSlide.Y,Outward*Math.Max(36,Outward*panelSlide.Y+18),165);
        TabletMotion.Move(canvas,UIElement.OpacityProperty,canvas.Opacity,0,165,()=>{if(IsVisible)Close();});
    }
    void BuildControls(){
        double width=Math.Min(452,Width-36);
        var layout=new StackPanel{Width=width,HorizontalAlignment=HorizontalAlignment.Right};
        var viewport=new ScrollViewer{Content=layout,Width=width+12,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,PanningMode=PanningMode.VerticalOnly,
            HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(8,Math.Min(48,Height*.04),Math.Max(12,Width*.045),54)};
        sheet=viewport;canvas.Children.Add(viewport);
        var quick=new QuickControls(this);
        layout.Children.Add(quick);
        var tiles=new UniformGrid{Columns=4};
        Add(tiles,"辅助功能","\uE776",()=>Settings("ms-settings:easeofaccess"));
        Add(tiles,"屏幕投影","\uE7F4",()=>{Close();ShellBars.Shortcut(0x5b,0x50);});
        Add(tiles,"旋转设置","\uE7AD",()=>Settings("ms-settings:display"));
        Add(tiles,"相机","\uE722",()=>Settings("microsoft.windows.camera:"));
        Add(tiles,"计时器","\uE916",()=>Settings("ms-clock:"));
        Add(tiles,"屏幕截图","\uE8C8",()=>Settings("ms-screenclip:"));
        Add(tiles,"录屏工具","\uE714",()=>{Close();ShellBars.Shortcut(0x5b,0x47);});
        Add(tiles,"无线投屏","\uEC15",()=>{Close();ShellBars.Shortcut(0x5b,0x4b);});
        Add(tiles,"速记","\uE70B",()=>{Close();try{Process.Start("notepad.exe");}catch(System.ComponentModel.Win32Exception){}});

        Add(tiles,"电源","\uE7E8",()=>Settings("ms-settings:powersleep"));
        layout.Children.Add(tiles);
    }
    static readonly ControlTemplate PillSlider=(ControlTemplate)System.Windows.Markup.XamlReader.Parse(
@"<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='Slider'>
    <Grid Background='Transparent'>
        <Border CornerRadius='24' Background='#400A101B'/>
        <Grid><Grid.OpacityMask><VisualBrush><VisualBrush.Visual><Border Width='48' Height='100' CornerRadius='24' Background='White'/></VisualBrush.Visual></VisualBrush></Grid.OpacityMask>
            <Track x:Name='PART_Track' Orientation='Vertical'>
                <Track.DecreaseRepeatButton><RepeatButton Focusable='False' Command='{x:Static Slider.DecreaseLarge}'><RepeatButton.Template>
                    <ControlTemplate TargetType='RepeatButton'><Border Background='White'/></ControlTemplate></RepeatButton.Template></RepeatButton></Track.DecreaseRepeatButton>
                <Track.Thumb><Thumb Height='2' Opacity='0'/></Track.Thumb>
                <Track.IncreaseRepeatButton><RepeatButton Focusable='False' Command='{x:Static Slider.IncreaseLarge}' Opacity='0'/></Track.IncreaseRepeatButton>
            </Track>
        </Grid>
        <Border BorderBrush='#69FFFFFF' BorderThickness='1' CornerRadius='24' IsHitTestVisible='False'/>
    </Grid><ControlTemplate.Triggers><Trigger Property='IsEnabled' Value='False'><Setter Property='Opacity' Value='0.45'/></Trigger></ControlTemplate.Triggers>
</ControlTemplate>");
    internal static Border Level(string title,Slider slider,Button action){
        slider.Orientation=Orientation.Vertical;slider.Template=PillSlider;
        slider.Height=118;slider.Width=58;slider.Margin=new Thickness(4);
        var layout=new StackPanel{HorizontalAlignment=HorizontalAlignment.Center};
        var label=Text(title,13);label.HorizontalAlignment=HorizontalAlignment.Center;
        layout.Children.Add(label);layout.Children.Add(slider);
        action.Padding=new Thickness(3);action.HorizontalContentAlignment=HorizontalAlignment.Center;action.FontSize=11;
        layout.Children.Add(action);
        return Glass(layout,25);
    }
    GlobalSystemMediaTransportControlsSessionManager media;
    Button play;
    TextBlock mediaTitle;
    bool readingMedia;
    Border ITabletQuickControls.GlassPanel(UIElement child,int radius){return Glass(child,radius);}
    Border ITabletQuickControls.LevelPanel(string title,Slider slider,Button action){return Level(title,slider,action);}
    void ITabletQuickControls.Hold(Button button,Action action){TabletHold.Attach(button,action);}
    bool ITabletQuickControls.ToggleFlight(){return TabletRadio.ToggleFlight();}
    public Border MediaTile(){
        var body=new StackPanel{VerticalAlignment=VerticalAlignment.Center};
        mediaTitle=Text("未在播放",15);mediaTitle.Margin=new Thickness(6,4,4,10);body.Children.Add(mediaTitle);
        var transport=new UniformGrid{Columns=3};
        MediaButton(transport,"上一首","\uE892",0xB1);
        play=MediaButton(transport,"播放","\uE768",0xB3);
        MediaButton(transport,"下一首","\uE893",0xB0);
        body.Children.Add(transport);
        if(!tick.IsEnabled){tick.Tick+=(s,e)=>ReadMedia();tick.Start();}
        ReadMedia();return Glass(body,24);
    }
    Button MediaButton(Panel panel,string name,string glyph,byte key){
        var b=TabletDesktop.Button(name,async ()=>{
            try{
                var session=media==null?null:media.GetCurrentSession();
                if(session==null){ShellBars.MediaKey(key);return;}
                var request=key==0xB1?session.TrySkipPreviousAsync():key==0xB0?session.TrySkipNextAsync():session.TryTogglePlayPauseAsync();
                if(!await Desktop.Result<bool>(request))ShellBars.MediaKey(key);
                ReadMedia();
            }catch(Exception failure){RunLog.Error("tablet.media",failure);}
        });
        b.Content=glyph;b.FontFamily=new FontFamily("Segoe MDL2 Assets");b.Height=44;b.ToolTip=name;panel.Children.Add(b);return b;
    }
    async void ReadMedia(){
        if(readingMedia)return;
        readingMedia=true;
        try{
            if(media==null)media=await Desktop.Result<GlobalSystemMediaTransportControlsSessionManager>(GlobalSystemMediaTransportControlsSessionManager.RequestAsync());
            var session=media.GetCurrentSession();
            bool playing=session!=null&&session.GetPlaybackInfo().PlaybackStatus==GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
            play.Content=playing?"\uE769":"\uE768";play.ToolTip=playing?"暂停":"播放";
            System.Windows.Automation.AutomationProperties.SetName(play,(string)play.ToolTip);
            var props=session==null?null:await Desktop.Result<GlobalSystemMediaTransportControlsSessionMediaProperties>(session.TryGetMediaPropertiesAsync());
            mediaTitle.Text=props==null||String.IsNullOrWhiteSpace(props.Title)?"未在播放":props.Title;
            mediaTitle.ToolTip=mediaTitle.Text;
        }catch(Exception){mediaTitle.Text="媒体状态不可用";}finally{readingMedia=false;}
    }
    void Settings(string uri){Close();try{Process.Start("explorer.exe",uri);}catch(System.ComponentModel.Win32Exception){}}
    static void Add(Panel panel,string name,string glyph,Action run){
        var button=TabletDesktop.Button(name,run);button.ToolTip=name;
        var content=new StackPanel();
        var icon=Text(glyph,21);icon.FontFamily=new FontFamily("Segoe MDL2 Assets");icon.HorizontalAlignment=HorizontalAlignment.Center;
        var label=Text(name,12);label.Margin=new Thickness(0,4,0,0);label.HorizontalAlignment=HorizontalAlignment.Center;
        content.Children.Add(icon);content.Children.Add(label);button.Content=content;
        panel.Children.Add(Glass(button,19));
    }
    static async void LoadIcon(Border mark,MessageBanners.Notice notice){
        var image=await notice.Icon();
        if(image!=null){mark.Child=null;mark.Background=new ImageBrush(image){Stretch=Stretch.Uniform};}
    }
    void UpdateNotices(){
        var now=DateTime.Now;
        date.Text=now.ToString("M月d日 dddd",CultureInfo.GetCultureInfo("zh-CN"));clock.Text=now.ToString("HH:mm");
        int version=messages==null?0:messages.HistoryVersion;if(version==historyVersion)return;historyVersion=version;
        cards.Children.Clear();
        if(messages!=null)foreach(var notice in messages.Notices()){
            var n=notice;
            var row=new DockPanel();var time=Text(n.Time.ToString(n.Time.Date==now.Date?"HH:mm":"M/d HH:mm"),12);
            DockPanel.SetDock(time,System.Windows.Controls.Dock.Right);time.VerticalAlignment=VerticalAlignment.Top;row.Children.Add(time);
            var mark=new Border{Width=38,Height=38,Margin=new Thickness(0,0,12,0),CornerRadius=new CornerRadius(10),
                Background=Gradient(Color.FromRgb(93,119,151),Color.FromRgb(47,64,87),60)};
            var initial=Text(String.IsNullOrEmpty(n.App)?"•":n.App.Substring(0,1),17);
            initial.HorizontalAlignment=HorizontalAlignment.Center;mark.Child=initial;row.Children.Add(mark);
            LoadIcon(mark,n);
            var stack=new StackPanel();var heading=Text(String.IsNullOrEmpty(n.Body)?n.App:n.App+"  ·  "+n.Title,17);heading.FontWeight=FontWeights.SemiBold;
            var body=Text(String.IsNullOrEmpty(n.Body)?n.Title:n.Body,15);body.TextWrapping=TextWrapping.Wrap;body.MaxHeight=66;
            if(n.Visual!=null)MessageBanners.SetGlyphs(heading,body,n.App,n.Visual);
            stack.Children.Add(heading);stack.Children.Add(body);row.Children.Add(stack);
            var b=TabletDesktop.Button(n.App,()=>{Close();n.Open();});b.HorizontalContentAlignment=HorizontalAlignment.Stretch;b.Content=row;cards.Children.Add(Glass(b,18));
        }
        clear.IsEnabled=cards.Children.Count>0;
        if(cards.Children.Count==0){var empty=Text("暂无新通知",16);empty.HorizontalAlignment=HorizontalAlignment.Center;cards.Children.Add(Glass(empty,18));}
        var system=TabletDesktop.Button("查看 Windows 通知",()=>{Close();ShellBars.Shortcut(0x5b,Environment.OSVersion.Version.Build>=22000?(byte)0x4e:(byte)0x41);});
        system.MinHeight=44;cards.Children.Add(system);
    }
}
