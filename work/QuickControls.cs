using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Windows.Devices.Radios;
using Windows.Networking.Connectivity;

internal sealed class QuickControls : DockPanel {
    readonly Window window;
    StackPanel list;
    readonly Grid pages=new Grid{ClipToBounds=true};
    DockPanel home,detail;
    string current;
    readonly TranslateTransform slide=new TranslateTransform();
    readonly RectangleGeometry reveal=new RectangleGeometry();
    static readonly DependencyProperty SlideFractionProperty=DependencyProperty.Register("SlideFraction",typeof(double),typeof(QuickControls),
        new PropertyMetadata(1.0,(d,e)=>((QuickControls)d).ArrangeSlide((double)e.NewValue)));
    void ArrangeSlide(double fraction){
        double width=pages.ActualWidth;
        slide.X=fraction*width;
        reveal.Rect=new Rect(0,0,Math.Max(0,slide.X),Math.Max(0,pages.ActualHeight));
    }
    readonly System.Windows.Threading.DispatcherTimer audioPoll=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromMilliseconds(500)};
    Action syncAudio;
    static readonly ControlTemplate DetailViewer=(ControlTemplate)System.Windows.Markup.XamlReader.Parse(
@"<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='ScrollViewer'>
    <Grid><Grid.ColumnDefinitions><ColumnDefinition/><ColumnDefinition Width='Auto'/></Grid.ColumnDefinitions>
        <ScrollContentPresenter x:Name='PART_ScrollContentPresenter' Content='{TemplateBinding Content}' CanContentScroll='{TemplateBinding CanContentScroll}' Margin='0,0,2,0'/>
        <ScrollBar x:Name='PART_VerticalScrollBar' Grid.Column='1' Style='{DynamicResource DeviceListScrollBar}' Orientation='Vertical'
            Maximum='{TemplateBinding ScrollableHeight}' ViewportSize='{TemplateBinding ViewportHeight}' Value='{Binding VerticalOffset,RelativeSource={RelativeSource TemplatedParent},Mode=OneWay}'
            Visibility='{TemplateBinding ComputedVerticalScrollBarVisibility}'/>
    </Grid></ControlTemplate>");
    int page;
    static readonly DependencyProperty ActiveControlProperty=DependencyProperty.RegisterAttached(
        "ActiveControl",typeof(bool),typeof(QuickControls),new PropertyMetadata(false));
    static SolidColorBrush Ink(byte a){return new SolidColorBrush(Color.FromArgb(a,225,237,255));}
    internal static Button ActionButton(string text,Action click){
        var b=new Button{Content=text,Background=PanelGlass.ControlFill(false),BorderBrush=Ink(24),BorderThickness=new Thickness(1),Padding=new Thickness(11,8,11,8),Margin=new Thickness(2),Cursor=Cursors.Hand,HorizontalContentAlignment=HorizontalAlignment.Left,VerticalContentAlignment=VerticalAlignment.Center};
        b.SetResourceReference(Control.ForegroundProperty,"PanelInk");
        var rim=new FrameworkElementFactory(typeof(Border));rim.Name="Rim";rim.SetValue(Border.CornerRadiusProperty,new CornerRadius(11));
        rim.SetValue(Border.BackgroundProperty,new TemplateBindingExtension(Control.BackgroundProperty));rim.SetValue(Border.BorderBrushProperty,new TemplateBindingExtension(Control.BorderBrushProperty));
        rim.SetValue(Border.BorderThicknessProperty,new TemplateBindingExtension(Control.BorderThicknessProperty));rim.SetValue(Border.PaddingProperty,new TemplateBindingExtension(Control.PaddingProperty));
        var content=new FrameworkElementFactory(typeof(ContentPresenter));content.SetValue(FrameworkElement.VerticalAlignmentProperty,VerticalAlignment.Center);content.SetValue(FrameworkElement.HorizontalAlignmentProperty,new TemplateBindingExtension(Control.HorizontalContentAlignmentProperty));rim.AppendChild(content);
        var template=new ControlTemplate(typeof(Button)){VisualTree=rim};var hover=new Trigger{Property=UIElement.IsMouseOverProperty,Value=true};
        hover.Setters.Add(new Setter(Border.BackgroundProperty,new DynamicResourceExtension("PanelHover"),"Rim"));template.Triggers.Add(hover);
        var activeHover=new MultiTrigger();
        activeHover.Conditions.Add(new System.Windows.Condition(ActiveControlProperty,true));
        activeHover.Conditions.Add(new System.Windows.Condition(UIElement.IsMouseOverProperty,true));
        activeHover.Setters.Add(new Setter(Border.BackgroundProperty,new DynamicResourceExtension("QuickActiveHover"),"Rim"));
        template.Triggers.Add(activeHover);b.Template=template;
        AutomationProperties.SetName(b,text);b.Click+=(s,e)=>click();return b;
    }
    readonly PanelAppearance appearance;
    public QuickControls(Window window):this(window,PanelAppearance.Read(GlassPanel.ControlCenter)){}
    internal enum StartPage { Home,Wifi,Bluetooth,Sound }
    internal QuickControls(Window window,PanelAppearance appearance,StartPage first=StartPage.Home){
        this.window=window;this.appearance=appearance;Children.Add(pages);
        ApplyPalette(PanelGlass.DockTint);
        PanelGlass.DockTintChanged+=ApplyPalette;
        pages.SizeChanged+=(s,e)=>ArrangeSlide((double)GetValue(SlideFractionProperty));
        audioPoll.Tick+=(s,e)=>{if(syncAudio!=null)syncAudio();};
        window.Closed+=(s,e)=>{page++;audioPoll.Stop();PanelGlass.DockTintChanged-=ApplyPalette;};
        switch(first){
            case StartPage.Wifi:Wifi();break;
            case StartPage.Bluetooth:Bluetooth();break;
            case StartPage.Sound:Sound();break;
            default:Home();break;
        }
    }
    static double Luminance(Color color){return .2126*color.ScR+.7152*color.ScG+.0722*color.ScB;}
    void ApplyPalette(Color tint){
        var ink=window.TryFindResource("PanelInk") as SolidColorBrush;
        bool darkPanel=ink!=null?Luminance(ink.Color)>.5:Luminance(tint)<.25;
        var fill=tint;
        // Keep the wallpaper hue, including neutral wallpapers, while separating the active tile from the glass.
        if(darkPanel){
            while(Luminance(fill)<.32)fill=WallpaperTint.Mix(fill,Colors.White,.13,255);
        }else{
            while(Luminance(fill)>.14)fill=WallpaperTint.Mix(fill,Colors.Black,.13,255);
        }
        bool tablet=window is ITabletQuickControls;
        if(tablet)fill=Color.FromRgb(39,108,207);
        window.Resources["QuickActiveFill"]=new SolidColorBrush(fill);
        window.Resources["QuickActiveInk"]=darkPanel&&!tablet?new SolidColorBrush(Color.FromRgb(16,20,27)):Brushes.White;
        window.Resources["QuickActiveHover"]=new SolidColorBrush(WallpaperTint.Mix(fill,darkPanel?Colors.White:Colors.Black,.14,255));
        byte washAlpha=(byte)Math.Round(97*(1-appearance.ClearBlend));
        window.Resources["QuickPanelTint"]=new SolidColorBrush(WallpaperTint.Mix(tint,darkPanel?Colors.Black:Colors.White,.44,washAlpha));
    }
    int Begin(string name){
        audioPoll.Stop();syncAudio=null;
        bool isHome=name=="控制中心",change=current!=null&&name!=current;
        var view=new DockPanel();
        var head=new DockPanel{Margin=new Thickness(0,0,0,9)};
        if(!isHome){
            var back=ActionButton("‹",Home);AutomationProperties.SetName(back,"返回控制中心");
            SetDock(back,System.Windows.Controls.Dock.Left);head.Children.Add(back);
        }
        head.Children.Add(new TextBlock{Text=name,FontSize=21,FontWeight=FontWeights.SemiBold,VerticalAlignment=VerticalAlignment.Center});
        SetDock(head,System.Windows.Controls.Dock.Top);view.Children.Add(head);
        var scroller=new ScrollViewer{VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
        if(window is ITabletQuickControls){scroller.VerticalScrollBarVisibility=ScrollBarVisibility.Disabled;}
        if(name=="Wi-Fi"||name=="蓝牙"){scroller.Resources["DeviceListScrollBar"]=GlassScroll.Style;scroller.Template=DetailViewer;}
        list=new StackPanel();scroller.Content=list;view.Children.Add(scroller);
        double from=(double)GetValue(SlideFractionProperty);
        if(isHome){
            if(home!=null)pages.Children.Remove(home);
            home=view;home.Clip=reveal;pages.Children.Insert(0,home);
        }else{
            if(detail!=null)pages.Children.Remove(detail);
            detail=view;detail.RenderTransform=slide;pages.Children.Add(detail);
        }
        current=name;int ticket=++page;
        if(home!=null)home.IsHitTestVisible=isHome;if(detail!=null)detail.IsHitTestVisible=!isHome;
        double to=isHome?1:0;
        if(detail!=null&&change&&DockSettings.AnimationsEnabled){
            var motion=new DoubleAnimation(from,to,TimeSpan.FromMilliseconds(280*Math.Abs(to-from))){EasingFunction=new CubicEase{EasingMode=EasingMode.EaseInOut}};
            motion.Completed+=(s,e)=>{if(ticket==page&&isHome){pages.Children.Remove(detail);detail=null;}};
            this.AnimateAtDisplayRate(SlideFractionProperty,motion);
        }else{BeginAnimation(SlideFractionProperty,null);SetValue(SlideFractionProperty,to);ArrangeSlide(to);}
        return ticket;
    }
    void Settings(string uri){window.Close();Process.Start("explorer.exe",uri);}
    void Note(string text){ListNote(list,text);}
    static readonly Brush IdleFill=PanelGlass.ControlFill(false);
    static readonly Style OnText=new Style(typeof(TextBlock)){Setters={new Setter(TextBlock.ForegroundProperty,new DynamicResourceExtension("QuickActiveInk"))}};
    static void SetActive(Button button,bool active){
        if((bool)button.GetValue(ActiveControlProperty)==active)return;
        button.SetValue(ActiveControlProperty,active);
        if(active){
            button.SetResourceReference(Control.BackgroundProperty,"QuickActiveFill");
            button.SetResourceReference(Control.ForegroundProperty,"QuickActiveInk");
            button.Resources[typeof(TextBlock)]=OnText;
        }else{
            button.Background=IdleFill;
            button.SetResourceReference(Control.ForegroundProperty,"PanelInk");
            button.Resources.Remove(typeof(TextBlock));
        }
    }
    sealed class ConnectionTile {
        internal readonly Button Button;
        readonly TextBlock subtitle=new TextBlock{FontSize=11.5,Opacity=.92,TextTrimming=TextTrimming.CharacterEllipsis,
            TextWrapping=TextWrapping.NoWrap,Visibility=Visibility.Collapsed};
        internal ConnectionTile(string glyph,string label,Action open){
            Button=ActionButton(label,open);
            Button.HorizontalContentAlignment=HorizontalAlignment.Stretch;
            Button.Padding=new Thickness(9,4,8,4);Button.MinHeight=54;
            var body=new DockPanel();
            var icon=new TextBlock{Text=glyph,FontFamily=new FontFamily("Segoe MDL2 Assets"),FontSize=19,
                Margin=new Thickness(0,0,8,0),VerticalAlignment=VerticalAlignment.Center};
            var arrow=new TextBlock{Text="›",FontSize=16,Opacity=.8,Margin=new Thickness(4,0,0,0),VerticalAlignment=VerticalAlignment.Center};
            SetDock(icon,System.Windows.Controls.Dock.Left);SetDock(arrow,System.Windows.Controls.Dock.Right);
            body.Children.Add(icon);body.Children.Add(arrow);
            body.Children.Add(new StackPanel{VerticalAlignment=VerticalAlignment.Center,Children={
                new TextBlock{Text=label,FontSize=14,FontWeight=FontWeights.SemiBold},subtitle}});
            Button.Content=body;
        }
        internal void Update(bool? enabled,string name,string info){
            bool named=enabled!=false&&!String.IsNullOrWhiteSpace(name);
            subtitle.Text=named?SingleLine(name):"";
            subtitle.Visibility=named?Visibility.Visible:Visibility.Collapsed;
            SetActive(Button,enabled==true);
            string status=enabled==true?"已开启":enabled==false?"已关闭":"状态不可用";
            if(!String.IsNullOrEmpty(info))status+=" · "+info;
            AutomationProperties.SetItemStatus(Button,status);
            Button.ToolTip=AutomationProperties.GetName(Button)+" · "+status;
        }
    }
    static string SingleLine(string name){return name.Replace('\r',' ').Replace('\n',' ').Replace('\t',' ');}
    static Button DeviceRow(string name,string status,bool active,Action click){
        var button=ActionButton(String.IsNullOrEmpty(status)?name:name+"  ·  "+status,click);
        button.HorizontalContentAlignment=HorizontalAlignment.Stretch;
        var body=new DockPanel();
        if(!String.IsNullOrEmpty(status)){
            var badge=new TextBlock{Text=status,FontSize=12,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(8,0,0,0)};
            SetDock(badge,System.Windows.Controls.Dock.Right);body.Children.Add(badge);
        }
        body.Children.Add(new TextBlock{Text=SingleLine(name),TextTrimming=TextTrimming.CharacterEllipsis});
        button.Content=body;button.ToolTip=AutomationProperties.GetName(button);
        ToolTipService.SetShowOnDisabled(button,true);
        SetActive(button,active);
        return button;
    }
    // Each view has one outstanding read per source. Ignore replies after navigation or close.
    async void WatchPage<T>(int ticket,Func<Task<T>> read,Action<T> show) where T:class{
        while(ticket==page){
            T result=null;
            try{result=await read();}catch(Exception){/* Windows may revoke access or remove a device. */}
            if(ticket!=page)return;
            show(result);
            await Task.Delay(3500);
        }
    }
    internal static bool? AirplaneMode(){
        try{
            object state=Microsoft.Win32.Registry.GetValue(
                @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\RadioManagement\SystemRadioState","",null);
            if(Equals(state,1))return true;
            if(Equals(state,0))return false;
        }catch(System.Security.SecurityException){}catch(UnauthorizedAccessException){}catch(System.IO.IOException){}
        return null;
    }
    // Shared by the tablet and the island. Do not load the optional tablet
    // assembly just to change the system radio state on a desktop.
    [ComImport,Guid("DB3AFBFB-08E6-46C6-AA70-BF9A34C30AB7"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IRadioManager {
        void IsRMSupported(out int supported);
        void GetUIRadioInstances(out IntPtr instances);
        void GetSystemRadioState(out int radiosOn,out int hardware,out int reason);
        void SetSystemRadioState(int radiosOn);
    }
    internal static bool ToggleFlight(bool? target=null){
        var type=Type.GetTypeFromCLSID(new Guid("581333F6-28DB-41BE-BC7A-FF201F12F3F6"),true);
        var radio=(IRadioManager)Activator.CreateInstance(type);
        try{
            int enabled,hardware,reason;
            radio.GetSystemRadioState(out enabled,out hardware,out reason);
            bool desired=target??(enabled!=0);
            if(desired!=(enabled==0))radio.SetSystemRadioState(desired?0:1);
            radio.GetSystemRadioState(out enabled,out hardware,out reason);
            return enabled==0;
        }finally{Marshal.ReleaseComObject(radio);}
    }
    static readonly ControlTemplate SliderSkin=(ControlTemplate)System.Windows.Markup.XamlReader.Parse(
@"<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='{x:Type Slider}'>
    <Grid Background='Transparent' Height='26'>
        <Border Height='6' Margin='7,0' Background='#489DAAC6' CornerRadius='3'/>
        <Track x:Name='PART_Track' VerticalAlignment='Center'>
            <Track.DecreaseRepeatButton><RepeatButton Command='{x:Static Slider.DecreaseLarge}' Focusable='False'>
                <RepeatButton.Template><ControlTemplate TargetType='RepeatButton'><Border Margin='7,0,-5,0' Height='6' CornerRadius='3' Background='{DynamicResource QuickActiveFill}'/></ControlTemplate></RepeatButton.Template>
            </RepeatButton></Track.DecreaseRepeatButton>
            <Track.Thumb><Thumb Width='15' Height='15'><Thumb.Template><ControlTemplate TargetType='Thumb'>
                <Border CornerRadius='8' BorderThickness='1' BorderBrush='#EFFFFFFF'><Border.Background>
                    <LinearGradientBrush StartPoint='0,0' EndPoint='0,1'><GradientStop Color='White' Offset='0'/><GradientStop Color='#E0EAF9' Offset='1'/></LinearGradientBrush>
                </Border.Background></Border>
            </ControlTemplate></Thumb.Template></Thumb></Track.Thumb>
            <Track.IncreaseRepeatButton><RepeatButton Command='{x:Static Slider.IncreaseLarge}' Focusable='False'>
                <RepeatButton.Template><ControlTemplate TargetType='RepeatButton'><Border Background='Transparent' Height='18'/></ControlTemplate></RepeatButton.Template>
            </RepeatButton></Track.IncreaseRepeatButton>
        </Track>
    </Grid><ControlTemplate.Triggers><Trigger Property='IsEnabled' Value='False'><Setter Property='Opacity' Value='0.42'/></Trigger></ControlTemplate.Triggers>
</ControlTemplate>");
    internal static Slider LevelSlider(string name){
        var s=new Slider{Template=SliderSkin,Minimum=0,Maximum=100,IsMoveToPointEnabled=false,Margin=new Thickness(10,0,6,0),VerticalAlignment=VerticalAlignment.Center};
        Action<Point> seek=point=>{
            var track=(Track)s.Template.FindName("PART_Track",s);
            if(track==null||track.Thumb==null)return;
            var p=s.TranslatePoint(point,track);
            bool vertical=s.Orientation==Orientation.Vertical;
            double thumb=vertical?track.Thumb.ActualHeight:track.Thumb.ActualWidth;
            double length=vertical?track.ActualHeight:track.ActualWidth;
            double fraction=((vertical?p.Y:p.X)-thumb/2)/Math.Max(1,length-thumb);
            s.Value=Math.Round(Math.Max(0,Math.Min(1,vertical?1-fraction:fraction))*100);
        };
        Stylus.SetIsPressAndHoldEnabled(s,false);
        TouchDevice finger=null;
        s.PreviewTouchDown+=(sender,e)=>{
            e.Handled=true;
            if(finger!=null||!e.TouchDevice.Capture(s))return;
            finger=e.TouchDevice;seek(e.GetTouchPoint(s).Position);
        };
        s.PreviewTouchMove+=(sender,e)=>{e.Handled=true;if(e.TouchDevice==finger)seek(e.GetTouchPoint(s).Position);};
        s.PreviewTouchUp+=(sender,e)=>{
            e.Handled=true;if(e.TouchDevice!=finger)return;
            seek(e.GetTouchPoint(s).Position);finger=null;e.TouchDevice.Capture(null);
        };
        s.LostTouchCapture+=(sender,e)=>{if(e.TouchDevice==finger)finger=null;};
        s.PreviewMouseLeftButtonDown+=(sender,e)=>{s.Focus();s.CaptureMouse();seek(e.GetPosition(s));e.Handled=true;};
        s.PreviewMouseMove+=(sender,e)=>{if(s.IsMouseCaptured&&e.LeftButton==MouseButtonState.Pressed){seek(e.GetPosition(s));e.Handled=true;}};
        s.PreviewMouseLeftButtonUp+=(sender,e)=>{if(s.IsMouseCaptured){seek(e.GetPosition(s));s.ReleaseMouseCapture();e.Handled=true;}};
        AutomationProperties.SetName(s,name);return s;
    }
    void ToggleMute(){
        try{AudioStatus.ToggleMute();syncAudio();}catch(Exception){Note("音频设备不可用");}
    }
    DockPanel VolumeLine(Slider volume,Button mute){
        var line=new DockPanel{Margin=new Thickness(0,3,0,2)};
        SetDock(mute,System.Windows.Controls.Dock.Left);line.Children.Add(mute);line.Children.Add(volume);
        bool syncing=false;
        syncAudio=()=>{
            if(volume.IsMouseCaptured||volume.AreAnyTouchesCaptured)return;
            try{
                syncing=true;bool silent;int level=AudioStatus.ReadLevel(out silent);
                volume.Value=silent?0:level;
                string label=silent?"取消静音":"静音";mute.Content=label;AutomationProperties.SetName(mute,label);
                SetActive(mute,silent);volume.IsEnabled=true;mute.IsEnabled=true;
            }catch(Exception){SetActive(mute,false);volume.IsEnabled=false;mute.IsEnabled=false;}finally{syncing=false;}
        };
        syncAudio();audioPoll.Start();
        volume.ValueChanged+=(s,e)=>{if(!syncing)try{
            AudioStatus.SetLevel(e.NewValue);string label=e.NewValue==0?"取消静音":"静音";mute.Content=label;AutomationProperties.SetName(mute,label);SetActive(mute,e.NewValue==0);
        }catch(Exception){volume.IsEnabled=false;}};
        return line;
    }
    void Home(){
        int ticket=Begin("控制中心");
        var tablet=window as ITabletQuickControls;
        ConnectionTile wifi=null,bluetooth=null;
        wifi=new ConnectionTile("\uE701","Wi-Fi",()=>{if(tablet==null)Wifi();else ToggleRadio(wifi.Button,RadioKind.WiFi);});
        bluetooth=new ConnectionTile("\uE702","蓝牙",()=>{if(tablet==null)Bluetooth();else ToggleRadio(bluetooth.Button,RadioKind.Bluetooth);});
        if(tablet!=null){tablet.Hold(wifi.Button,Wifi);tablet.Hold(bluetooth.Button,Bluetooth);}
        var connections=new UniformGrid{Rows=1,Columns=2,Children={wifi.Button,bluetooth.Button}};
        var tools=new StackPanel{VerticalAlignment=VerticalAlignment.Center};
        if(tablet!=null){
            connections.Rows=2;connections.Columns=1;
            list.Children.Add(new UniformGrid{Rows=1,Columns=2,Children={tablet.GlassPanel(connections,20),tablet.MediaTile()}});
        }else list.Children.Add(connections);
        var output=ActionButton("声音输出    ›",Sound);
        if(tablet==null)list.Children.Add(output);else tools.Children.Add(output);
        var volume=LevelSlider("音量");
        var mute=ActionButton("静音",ToggleMute);
        var line=VolumeLine(volume,mute);
        if(tablet==null)list.Children.Add(line);
        var brightness=new DockPanel{Margin=new Thickness(0,2,0,1)};
        var display=ActionButton(tablet==null?"亮度":"显示设置",()=>Settings("ms-settings:display"));SetDock(display,System.Windows.Controls.Dock.Left);brightness.Children.Add(display);
        var slider=LevelSlider("亮度");slider.IsEnabled=false;brightness.Children.Add(slider);if(tablet==null)list.Children.Add(brightness);
        else{
            line.Children.Clear();brightness.Children.Clear();
            var levels=new Grid();
            levels.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(2,GridUnitType.Star)});
            levels.ColumnDefinitions.Add(new ColumnDefinition());levels.ColumnDefinitions.Add(new ColumnDefinition());
            levels.Children.Add(tablet.GlassPanel(tools,22));
            levels.Children.Add(tablet.LevelPanel("亮度",slider,display));levels.Children.Add(tablet.LevelPanel("音量",volume,mute));
            Grid.SetColumn(levels.Children[1],1);Grid.SetColumn(levels.Children[2],2);
            list.Children.Add(levels);
        }
        ReadBrightness(slider,page);
        var options=new UniformGrid{Rows=1,Columns=3};if(tablet==null)list.Children.Add(options);
        Button airplane=null;
        airplane=ActionButton("飞行模式",async ()=>{
            if(tablet==null){Settings("ms-settings:network-airplanemode");return;}
            airplane.IsEnabled=false;
            try{bool active=await Task.Run(()=>tablet.ToggleFlight());SetActive(airplane,active);}
            catch(Exception){if(ticket==page)Note("Windows 未能切换飞行模式");}
            finally{airplane.IsEnabled=true;}
        });
        if(tablet==null)options.Children.Add(airplane);else tools.Children.Add(airplane);
        if(tablet!=null){
            Button focus=null;
            focus=ActionButton("Dock 专注",()=>{
                MessageBanners.FocusMode=!MessageBanners.FocusMode;
                SetActive(focus,MessageBanners.FocusMode);
            });
            focus.ToolTip="静音 Dock 通知横幅，通知仍会保存在通知中心";
            SetActive(focus,MessageBanners.FocusMode);tools.Children.Insert(0,focus);
        }else
        options.Children.Add(ActionButton("辅助功能",()=>Settings("ms-settings:easeofaccess")));
        if(tablet==null)options.Children.Add(ActionButton("电源",()=>Settings("ms-settings:powersleep")));
        var power=System.Windows.Forms.SystemInformation.PowerStatus;
        if(tablet==null&&power.BatteryLifePercent>=0 && power.BatteryLifePercent<=1 && power.BatteryChargeStatus!=System.Windows.Forms.BatteryChargeStatus.NoSystemBattery)
            list.Children.Add(new TextBlock{Text="电池   "+Math.Round(power.BatteryLifePercent*100)+"%"+(power.PowerLineStatus==System.Windows.Forms.PowerLineStatus.Online?"   ·   已接通电源":""),FontSize=12,Margin=new Thickness(6,10,0,0)});
        WatchPage(ticket,()=>Task.Run(()=>Wireless.Current()),state=>{
            string name=state==null?null:state.TileName;
            string info=null;
            if(!String.IsNullOrWhiteSpace(name))info="已连接 "+name;
            else if(state!=null && state.Level!=NetworkConnectivityLevel.None)
                info=state.Level==NetworkConnectivityLevel.InternetAccess?"已连接":"已连接局域网，暂无 Internet";
            wifi.Update(state==null?null:state.Enabled,name,info);
            bool? flight=AirplaneMode();
            SetActive(airplane,flight==true);
            string flightStatus=flight==true?"已开启":flight==false?"已关闭":"状态不可用";
            airplane.ToolTip="飞行模式 · "+flightStatus;AutomationProperties.SetItemStatus(airplane,flightStatus);
        });
        WatchPage(ticket,()=>Task.Run(()=>BluetoothStatus.Read(false)),state=>{
            string names=state==null?null:String.Join("、",state.Connected);
            string info=!String.IsNullOrEmpty(names)?"已连接 "+names:null;
            if(info==null && state!=null && state.Enabled==true && state.ConnectionsKnown)info="未连接设备";
            bluetooth.Update(state==null?null:state.Enabled,names,info);
        });
    }
    async void ToggleRadio(Button button,RadioKind kind){
        if(!button.IsEnabled)return;
        int ticket=page;button.IsEnabled=false;
        try{
            if(await Desktop.Result<RadioAccessStatus>(Radio.RequestAccessAsync())!=RadioAccessStatus.Allowed)
                throw new InvalidOperationException();
            var radios=await Desktop.Result<IReadOnlyList<Radio>>(Radio.GetRadiosAsync());
            var devices=radios.Where(r=>r.Kind==kind&&r.State!=RadioState.Disabled).ToArray();
            if(devices.Length==0)throw new InvalidOperationException();
            var target=devices.Any(r=>r.State==RadioState.On)?RadioState.Off:RadioState.On;
            foreach(var radio in devices)
                if(await Desktop.Result<RadioAccessStatus>(radio.SetStateAsync(target))!=RadioAccessStatus.Allowed)
                    throw new InvalidOperationException();
            SetActive(button,target==RadioState.On);
        }catch(Exception){if(ticket==page)Note("Windows 未能切换"+AutomationProperties.GetName(button)+"，长按可查看设备");}
        finally{button.IsEnabled=true;}
    }
    async void ReadBrightness(Slider slider,int ticket){
        try{
            int level=await Task.Run(()=>{
                using(var query=new System.Management.ManagementObjectSearcher(@"root\wmi","SELECT CurrentBrightness FROM WmiMonitorBrightness WHERE Active=TRUE"))
                using(var results=query.Get()){foreach(System.Management.ManagementObject monitor in results)using(monitor)return Convert.ToInt32(monitor["CurrentBrightness"]);}
                return -1;
            });
            if(level<0||ticket!=page)return;
            slider.Value=level;slider.IsEnabled=true;
            slider.ValueChanged+=(s,e)=>QueueBrightness((byte)e.NewValue,slider);
        }catch(Exception){}
    }
    static byte? pendingBrightness;
    static bool writingBrightness;
    internal static async void QueueBrightness(byte target,Slider slider){
        pendingBrightness=target;
        if(writingBrightness)return;
        writingBrightness=true;
        try{
            while(pendingBrightness.HasValue){
                byte value=pendingBrightness.Value;pendingBrightness=null;
                await Task.Run(()=>{
                    using(var query=new System.Management.ManagementObjectSearcher(@"root\wmi","SELECT * FROM WmiMonitorBrightnessMethods WHERE Active=TRUE"))
                    using(var results=query.Get())foreach(System.Management.ManagementObject monitor in results)using(monitor)
                    using(var args=monitor.GetMethodParameters("WmiSetBrightness")){
                        args["Timeout"]=0u;args["Brightness"]=value;
                        using(var result=monitor.InvokeMethod("WmiSetBrightness",args,null)){
                            if(Convert.ToUInt32(result["ReturnValue"])!=0)throw new InvalidOperationException();
                        }
                    }
                });
                await Task.Delay(32);
            }
        }catch(Exception){slider.ToolTip="显示器未接受亮度调整";}finally{writingBrightness=false;}
    }
    async void Sound(){
        int ticket=Begin("声音输出");
        list.Children.Add(VolumeLine(LevelSlider("音量"),ActionButton("静音",ToggleMute)));
        list.Children.Add(ActionButton("更多声音设置",()=>Settings("ms-settings:sound")));
        try{
            var devices=await Task.Run(()=>AudioStatus.Outputs());if(ticket!=page)return;
            foreach(var item in devices){
                var target=item;
                var button=ActionButton((item.Current?"✓   ":"      ")+item.Name,()=>{
                    try{AudioStatus.Select(target.Id);Sound();}catch(Exception){Note("Windows 未能切换该输出设备");}
                });
                SetActive(button,item.Current);list.Children.Add(button);
            }
            if(devices.Count==0)Note("未找到可用的输出设备");
        }catch(Exception){if(ticket==page)Note("请在声音设置中选择输出设备");}
    }
    static void ListNote(StackPanel rows,string text){
        rows.Children.Add(new TextBlock{Text=text,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(6,5,2,5)});
    }
    void Wifi(){
        int ticket=Begin("Wi-Fi");
        list.Children.Add(ActionButton("管理 Wi-Fi 网络",()=>Settings("ms-settings:network-wifi")));
        var feedback=new TextBlock{TextWrapping=TextWrapping.Wrap,Margin=new Thickness(6,4,2,4),Visibility=Visibility.Collapsed};
        var rows=new StackPanel();list.Children.Add(feedback);list.Children.Add(rows);
        List<Wireless.Choice> previous=null;
        string requested=null;
        WatchPage(ticket,()=>Task.Run(()=>Wireless.Choices()),networks=>{
            if(networks!=null && requested!=null && networks.Any(n=>n.Connected && n.Name==requested)){
                requested=null;feedback.Visibility=Visibility.Collapsed;
            }
            if(networks!=null && previous!=null && previous.Count==networks.Count && previous.Zip(networks,(a,b)=>
                a.Adapter==b.Adapter && a.Name==b.Name && a.Profile==b.Profile && a.Connected==b.Connected && a.KnownOnly==b.KnownOnly).All(equal=>equal))return;
            previous=networks;rows.Children.Clear();
            if(networks==null){ListNote(rows,"Windows 未提供无线网络列表，请在网络设置中查看");return;}
            if(networks.Any(n=>n.KnownOnly))ListNote(rows,"已保存的网络 · 可用性由 Windows 确认");
            foreach(var network in networks){
                var target=network;
                var row=DeviceRow(network.Name,network.Connected?"已连接":String.IsNullOrEmpty(network.Profile)?"Windows 连接":"",network.Connected,
                    async ()=>{
                        if(String.IsNullOrEmpty(target.Profile)){Settings("ms-settings:network-wifi");return;}
                        try{
                            await Task.Run(()=>Wireless.Connect(target));
                            if(ticket!=page)return;
                            requested=target.Name;feedback.Text="已请求连接 "+target.Name;
                        }catch(Exception){if(ticket!=page)return;feedback.Text="未能连接，可在网络设置中重试";}
                        feedback.Visibility=Visibility.Visible;
                    });
                row.IsEnabled=!network.Connected;rows.Children.Add(row);
            }
            if(networks.Count==0)ListNote(rows,"未发现网络，可在 Windows 中检查无线开关");
        });
    }
    void Bluetooth(){
        int ticket=Begin("蓝牙");list.Children.Add(ActionButton("配对或管理设备    ›",()=>Settings("ms-settings:bluetooth")));
        BluetoothStatus previous=null;
        bool switching=false;
        var toggle=ActionButton("蓝牙",async ()=>{
            if(switching || previous==null || previous.Switch==null)return;
            switching=true;
            try{
                var radio=previous.Switch;
                var state=radio.State==RadioState.On?RadioState.Off:RadioState.On;
                var result=await Desktop.Result<RadioAccessStatus>(radio.SetStateAsync(state));
                if(ticket!=page)return;
                if(result==RadioAccessStatus.Allowed)Bluetooth();
                else Note("请在 Windows 蓝牙设置中切换开关");
            }catch(Exception){if(ticket==page)Note("蓝牙开关不可用");}finally{switching=false;}
        });
        toggle.Visibility=Visibility.Collapsed;list.Children.Add(toggle);
        var rows=new StackPanel();list.Children.Add(rows);
        WatchPage(ticket,()=>Task.Run(()=>BluetoothStatus.Read(true)),state=>{
            toggle.Visibility=state!=null && state.Switch!=null?Visibility.Visible:Visibility.Collapsed;
            if(toggle.Visibility==Visibility.Visible){
                bool on=state.Enabled==true;
                toggle.IsEnabled=state.CanSwitch;
                string text=state.CanSwitch?(on?"蓝牙已开启  ·  关闭":"蓝牙已关闭  ·  开启"):"蓝牙开关不可用";
                toggle.Content=text;AutomationProperties.SetName(toggle,text);SetActive(toggle,on);
            }
            var before=previous;previous=state;
            if(state!=null && before!=null && state.Connected.SequenceEqual(before.Connected) && state.Paired.SequenceEqual(before.Paired)
                && state.PairingsKnown==before.PairingsKnown && state.ConnectionsKnown==before.ConnectionsKnown)return;
            rows.Children.Clear();
            if(state==null){ListNote(rows,"请在蓝牙设置中查看设备");return;}
            foreach(string name in state.Connected)
                rows.Children.Add(DeviceRow(name,"已连接",true,()=>Settings("ms-settings:bluetooth")));
            foreach(string name in state.Paired)
                rows.Children.Add(DeviceRow(name,"已配对",false,()=>Settings("ms-settings:bluetooth")));
            if(rows.Children.Count==0)ListNote(rows,state.PairingsKnown&&state.ConnectionsKnown?"暂无已配对或连接的设备":"请在蓝牙设置中查看设备");
        });
    }
}
