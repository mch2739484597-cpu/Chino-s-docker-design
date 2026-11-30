using System;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;
using Windows.Devices.Radios;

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
    internal static Style ScrollStyle(){
        var barStyle=new Style(typeof(ScrollBar));
        barStyle.Setters.Add(new Setter(FrameworkElement.WidthProperty,8.0));
        barStyle.Setters.Add(new Setter(Control.TemplateProperty,System.Windows.Markup.XamlReader.Parse(
            @"<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='ScrollBar'>
                <Track x:Name='PART_Track' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' Orientation='Vertical' IsDirectionReversed='True'>
                    <Track.DecreaseRepeatButton><RepeatButton Command='ScrollBar.PageUpCommand' Opacity='0'/></Track.DecreaseRepeatButton>
                    <Track.Thumb><Thumb><Thumb.Template><ControlTemplate TargetType='Thumb'><Border HorizontalAlignment='Center' Width='3.5' Background='#65C4CBE1' CornerRadius='2'/></ControlTemplate></Thumb.Template></Thumb></Track.Thumb>
                    <Track.IncreaseRepeatButton><RepeatButton Command='ScrollBar.PageDownCommand' Opacity='0'/></Track.IncreaseRepeatButton>
                </Track></ControlTemplate>")));
        return barStyle;
    }
    static readonly ControlTemplate DetailViewer=(ControlTemplate)System.Windows.Markup.XamlReader.Parse(
@"<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='ScrollViewer'>
    <Grid><Grid.ColumnDefinitions><ColumnDefinition/><ColumnDefinition Width='Auto'/></Grid.ColumnDefinitions>
        <ScrollContentPresenter x:Name='PART_ScrollContentPresenter' Content='{TemplateBinding Content}' CanContentScroll='{TemplateBinding CanContentScroll}' Margin='0,0,2,0'/>
        <ScrollBar x:Name='PART_VerticalScrollBar' Grid.Column='1' Style='{DynamicResource DeviceListScrollBar}' Width='9' MinWidth='0' MaxWidth='9' Orientation='Vertical'
            Maximum='{TemplateBinding ScrollableHeight}' ViewportSize='{TemplateBinding ViewportHeight}' Value='{Binding VerticalOffset,RelativeSource={RelativeSource TemplatedParent},Mode=OneWay}'
            Visibility='{TemplateBinding ComputedVerticalScrollBarVisibility}'/>
    </Grid></ControlTemplate>");
    int page;
    static SolidColorBrush Ink(byte a){return new SolidColorBrush(Color.FromArgb(a,225,237,255));}
    internal static Button ActionButton(string text,Action click){
        var b=new Button{Content=text,Background=PanelGlass.ControlFill(false),BorderBrush=Ink(24),BorderThickness=new Thickness(1),Padding=new Thickness(11,8,11,8),Margin=new Thickness(2),Cursor=Cursors.Hand,HorizontalContentAlignment=HorizontalAlignment.Left,VerticalContentAlignment=VerticalAlignment.Center};
        b.SetResourceReference(Control.ForegroundProperty,"PanelInk");
        var rim=new FrameworkElementFactory(typeof(Border));rim.Name="Rim";rim.SetValue(Border.CornerRadiusProperty,new CornerRadius(11));
        rim.SetValue(Border.BackgroundProperty,new TemplateBindingExtension(Control.BackgroundProperty));rim.SetValue(Border.BorderBrushProperty,new TemplateBindingExtension(Control.BorderBrushProperty));
        rim.SetValue(Border.BorderThicknessProperty,new TemplateBindingExtension(Control.BorderThicknessProperty));rim.SetValue(Border.PaddingProperty,new TemplateBindingExtension(Control.PaddingProperty));
        var content=new FrameworkElementFactory(typeof(ContentPresenter));content.SetValue(FrameworkElement.VerticalAlignmentProperty,VerticalAlignment.Center);content.SetValue(FrameworkElement.HorizontalAlignmentProperty,new TemplateBindingExtension(Control.HorizontalContentAlignmentProperty));rim.AppendChild(content);
        var template=new ControlTemplate(typeof(Button)){VisualTree=rim};var hover=new Trigger{Property=UIElement.IsMouseOverProperty,Value=true};
        hover.Setters.Add(new Setter(Border.BackgroundProperty,new DynamicResourceExtension("PanelHover"),"Rim"));template.Triggers.Add(hover);b.Template=template;
        AutomationProperties.SetName(b,text);b.Click+=(s,e)=>click();return b;
    }
    public QuickControls(Window window){
        this.window=window;Children.Add(pages);
        pages.SizeChanged+=(s,e)=>ArrangeSlide((double)GetValue(SlideFractionProperty));
        audioPoll.Tick+=(s,e)=>{if(syncAudio!=null)syncAudio();};
        window.Closed+=(s,e)=>{page++;audioPoll.Stop();};
        Home();
    }
    int Begin(string name){
        audioPoll.Stop();syncAudio=null;
        bool isHome=name=="控制中心",change=name!=current;
        var view=new DockPanel();
        var head=new DockPanel{Margin=new Thickness(0,0,0,9)};
        if(!isHome){
            var back=ActionButton("‹",Home);AutomationProperties.SetName(back,"返回控制中心");
            SetDock(back,System.Windows.Controls.Dock.Left);head.Children.Add(back);
        }
        head.Children.Add(new TextBlock{Text=name,FontSize=21,FontWeight=FontWeights.SemiBold,VerticalAlignment=VerticalAlignment.Center});
        SetDock(head,System.Windows.Controls.Dock.Top);view.Children.Add(head);
        var scroller=new ScrollViewer{VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
        if(name=="Wi-Fi"||name=="蓝牙"){scroller.Resources["DeviceListScrollBar"]=ScrollStyle();scroller.Template=DetailViewer;}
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
        home.IsHitTestVisible=isHome;if(detail!=null)detail.IsHitTestVisible=!isHome;
        double to=isHome?1:0;
        if(detail!=null&&change&&DockSettings.AnimationsEnabled){
            var motion=new DoubleAnimation(from,to,TimeSpan.FromMilliseconds(280*Math.Abs(to-from))){EasingFunction=new CubicEase{EasingMode=EasingMode.EaseInOut}};
            motion.Completed+=(s,e)=>{if(ticket==page&&isHome){pages.Children.Remove(detail);detail=null;}};
            BeginAnimation(SlideFractionProperty,motion);
        }else{BeginAnimation(SlideFractionProperty,null);SetValue(SlideFractionProperty,to);ArrangeSlide(to);}
        return ticket;
    }
    void Settings(string uri){window.Close();Process.Start("explorer.exe",uri);}
    void Note(string text){list.Children.Add(new TextBlock{Text=text,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(6,5,2,5)});}
    static Button Tile(string glyph,string label,Action open){
        var b=ActionButton(label,open);
        b.Background=PanelGlass.ControlFill(true);
        var icon=new TextBlock{Text=glyph,FontFamily=new FontFamily("Segoe MDL2 Assets"),FontSize=19};
        b.Content=new StackPanel{Children={icon,new TextBlock{Text=label+"   ›",FontSize=14,Margin=new Thickness(0,5,0,0)}}};return b;
    }
    static readonly ControlTemplate SliderSkin=(ControlTemplate)System.Windows.Markup.XamlReader.Parse(
@"<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='{x:Type Slider}'>
    <Grid Background='Transparent' Height='26'>
        <Border Height='6' Margin='7,0' Background='#489DAAC6' CornerRadius='3'/>
        <Track x:Name='PART_Track' VerticalAlignment='Center'>
            <Track.DecreaseRepeatButton><RepeatButton Command='{x:Static Slider.DecreaseLarge}' Focusable='False'>
                <RepeatButton.Template><ControlTemplate TargetType='RepeatButton'><Border Margin='7,0,-5,0' Height='6' CornerRadius='3' Background='{DynamicResource PanelInk}' Opacity='.72'/></ControlTemplate></RepeatButton.Template>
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
    static Slider LevelSlider(string name){
        var s=new Slider{Template=SliderSkin,Minimum=0,Maximum=100,IsMoveToPointEnabled=false,Margin=new Thickness(10,0,6,0),VerticalAlignment=VerticalAlignment.Center};
        Action<MouseEventArgs> seek=e=>{
            var track=(Track)s.Template.FindName("PART_Track",s);
            if(track==null)return;
            double thumb=track.Thumb.ActualWidth;
            double fraction=(e.GetPosition(track).X-thumb/2)/Math.Max(1,track.ActualWidth-thumb);
            s.Value=Math.Round(Math.Max(0,Math.Min(1,fraction))*100);
        };
        s.PreviewMouseLeftButtonDown+=(sender,e)=>{s.Focus();s.CaptureMouse();seek(e);e.Handled=true;};
        s.PreviewMouseMove+=(sender,e)=>{if(s.IsMouseCaptured&&e.LeftButton==MouseButtonState.Pressed){seek(e);e.Handled=true;}};
        s.PreviewMouseLeftButtonUp+=(sender,e)=>{if(s.IsMouseCaptured){seek(e);s.ReleaseMouseCapture();e.Handled=true;}};
        AutomationProperties.SetName(s,name);return s;
    }
    void Home(){
        Begin("控制中心");
        list.Children.Add(new UniformGrid{Rows=1,Columns=2,Children={Tile("\uE701","Wi-Fi",Wifi),Tile("\uE702","蓝牙",Bluetooth)}});
        list.Children.Add(ActionButton("声音输出    ›",Sound));
        var volume=LevelSlider("音量");
        var mute=ActionButton("静音",()=>{try{AudioStatus.ToggleMute();syncAudio();}catch(Exception){Note("音频设备不可用");}});
        var line=new DockPanel{Margin=new Thickness(0,3,0,2)};SetDock(mute,System.Windows.Controls.Dock.Left);line.Children.Add(mute);line.Children.Add(volume);list.Children.Add(line);
        bool syncing=false;
        syncAudio=()=>{
            if(volume.IsMouseCaptured)return;
            try{
                syncing=true;bool silent;int level=AudioStatus.ReadLevel(out silent);
                volume.Value=silent?0:level;
                string label=silent?"取消静音":"静音";mute.Content=label;AutomationProperties.SetName(mute,label);
            }catch(Exception){volume.IsEnabled=false;mute.IsEnabled=false;}finally{syncing=false;}
        };
        syncAudio();audioPoll.Start();
        volume.ValueChanged+=(s,e)=>{if(!syncing)try{
            AudioStatus.SetLevel(e.NewValue);string label=e.NewValue==0?"取消静音":"静音";mute.Content=label;AutomationProperties.SetName(mute,label);
        }catch(Exception){volume.IsEnabled=false;}};
        var brightness=new DockPanel{Margin=new Thickness(0,2,0,1)};
        var display=ActionButton("亮度",()=>Settings("ms-settings:display"));SetDock(display,System.Windows.Controls.Dock.Left);brightness.Children.Add(display);
        var slider=LevelSlider("亮度");slider.IsEnabled=false;brightness.Children.Add(slider);list.Children.Add(brightness);ReadBrightness(slider,page);
        var options=new UniformGrid{Rows=1,Columns=3};list.Children.Add(options);
        options.Children.Add(ActionButton("飞行模式",()=>Settings("ms-settings:network-airplanemode")));
        options.Children.Add(ActionButton("辅助功能",()=>Settings("ms-settings:easeofaccess")));
        options.Children.Add(ActionButton("电源",()=>Settings("ms-settings:powersleep")));
        var power=System.Windows.Forms.SystemInformation.PowerStatus;
        if(power.BatteryLifePercent>=0 && power.BatteryLifePercent<=1 && power.BatteryChargeStatus!=System.Windows.Forms.BatteryChargeStatus.NoSystemBattery)
            list.Children.Add(new TextBlock{Text="电池   "+Math.Round(power.BatteryLifePercent*100)+"%"+(power.PowerLineStatus==System.Windows.Forms.PowerLineStatus.Online?"   ·   已接通电源":""),FontSize=12,Margin=new Thickness(6,10,0,0)});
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
    static async void QueueBrightness(byte target,Slider slider){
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
        int ticket=Begin("声音输出");list.Children.Add(ActionButton("更多声音设置",()=>Settings("ms-settings:sound")));
        try{
            var devices=await Task.Run(()=>AudioStatus.Outputs());if(ticket!=page)return;
            foreach(var item in devices){
                var target=item;
                list.Children.Add(ActionButton((item.Current?"✓   ":"      ")+item.Name,()=>{
                    try{AudioStatus.Select(target.Id);Sound();}catch(Exception){Note("Windows 未能切换该输出设备");}
                }));
            }
            if(devices.Count==0)Note("未找到可用的输出设备");
        }catch(Exception){if(ticket==page)Note("请在声音设置中选择输出设备");}
    }
    async void Wifi(){
        int ticket=Begin("Wi-Fi");
        list.Children.Add(ActionButton("管理 Wi-Fi 网络",()=>Settings("ms-settings:network-wifi")));
        try{
            var networks=await Task.Run(()=>Wireless.Choices());if(ticket!=page)return;
            if(networks.Any(n=>n.KnownOnly))Note("已保存的网络 · 可用性由 Windows 确认");
            foreach(var network in networks){
                var target=network;
                var row=ActionButton(network.Name+(network.Connected?"  ·  已连接":String.IsNullOrEmpty(network.Profile)?"  ·  Windows 连接":""),
                    async ()=>{
                        if(String.IsNullOrEmpty(target.Profile)){Settings("ms-settings:network-wifi");return;}
                        try{
                            Wireless.Connect(target);
                            Note("已请求连接 "+target.Name);
                            await Task.Delay(2100);if(ticket==page)Wifi();
                        }catch(Exception){if(ticket==page)Note("未能连接，可在网络设置中重试");}
                    });
                row.IsEnabled=!network.Connected;list.Children.Add(row);
            }
            if(networks.Count==0)Note("未发现网络，可在 Windows 中检查无线开关");
        }catch(Exception){if(ticket==page)Note("Windows 未提供无线网络列表，请在网络设置中查看");}
    }
    async void Bluetooth(){
        int ticket=Begin("蓝牙");list.Children.Add(ActionButton("配对或管理设备    ›",()=>Settings("ms-settings:bluetooth")));
        try{
            var radios=await Desktop.Result<System.Collections.Generic.IReadOnlyList<Radio>>(Radio.GetRadiosAsync());if(ticket!=page)return;
            var radio=radios.FirstOrDefault(r=>r.Kind==RadioKind.Bluetooth);
            if(radio!=null){
                bool on=radio.State==RadioState.On;
                list.Children.Add(ActionButton(on?"蓝牙已开启  ·  关闭":"蓝牙已关闭  ·  开启",async ()=>{
                    try{var result=await Desktop.Result<RadioAccessStatus>(radio.SetStateAsync(on?RadioState.Off:RadioState.On));if(ticket==page){if(result==RadioAccessStatus.Allowed)Bluetooth();else Note("请在 Windows 蓝牙设置中切换开关");}}
                    catch(Exception){if(ticket==page)Note("蓝牙开关不可用");}
                }));
            }
            var props=new[]{"System.Devices.Aep.IsConnected"};
            var classic=Desktop.Result<DeviceInformationCollection>(DeviceInformation.FindAllAsync(BluetoothDevice.GetDeviceSelectorFromPairingState(true),props));
            var le=Desktop.Result<DeviceInformationCollection>(DeviceInformation.FindAllAsync(BluetoothLEDevice.GetDeviceSelectorFromPairingState(true),props));
            var all=await Task.WhenAll(classic,le);if(ticket!=page)return;
            var items=all.SelectMany(x=>x).Where(d=>!String.IsNullOrWhiteSpace(d.Name)).GroupBy(d=>d.Name).OrderBy(g=>g.Key).ToList();
            foreach(var group in items){
                bool connected=group.Any(d=>{object v;return d.Properties.TryGetValue(props[0],out v)&&v is bool&&(bool)v;});
                list.Children.Add(ActionButton(group.Key+(connected?"  ·  已连接":"  ·  已配对"),()=>Settings("ms-settings:bluetooth")));
            }
            if(items.Count==0)Note("暂无已配对设备");
        }catch(Exception){if(ticket==page)Note("请在蓝牙设置中查看设备");}
    }
}
