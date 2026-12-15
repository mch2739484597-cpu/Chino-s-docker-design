using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;

[Flags]
internal enum DockFeature { Dock=1, Motion=2, Island=4, Bar=8, FollowWindowsMotion=16, AutoHideBar=32, MatchCaption=64, HideNotificationDetails=128, HideShortcutArrows=256, IslandNotifications=512, BottomBar=1024, ShowNativeTaskbar=2048, FollowNativeTaskbarSetting=4096, SecondaryAlways=8192, PrimaryOnly=16384, All=Dock|Motion|Island|Bar }

internal sealed class DockSettings : Window {
    internal static bool FollowWindowsMotion;
    internal static bool AnimationsEnabled {get{return !FollowWindowsMotion||SystemParameters.ClientAreaAnimation;}}
    internal static bool NativeTaskbarAutoHide(DockFeature flags){
        if((flags&DockFeature.Dock)==0)return false;
        return (flags&DockFeature.ShowNativeTaskbar)==0||(flags&DockFeature.FollowNativeTaskbarSetting)==0;
    }
    const string FeaturesKey=@"Software\LumaDock\Features";
    internal static DockFeature Read(){
        using(var k=Registry.CurrentUser.OpenSubKey(FeaturesKey))return k==null?DockFeature.All:(DockFeature)(int)k.GetValue("Enabled",(int)DockFeature.All);
    }
    internal static void Save(DockFeature value){
        using(var k=Registry.CurrentUser.CreateSubKey(FeaturesKey))k.SetValue("Enabled",(int)value,RegistryValueKind.DWord);
    }
    readonly StackPanel sections=new StackPanel{Margin=new Thickness(18,0,18,16)};
    StackPanel rows;
    static SolidColorBrush Ink(byte r,byte g,byte b){return new SolidColorBrush(Color.FromRgb(r,g,b));}
    void Section(string title){
        sections.Children.Add(new TextBlock{Text=title,FontSize=14,FontWeight=FontWeights.SemiBold,Margin=new Thickness(2,14,0,6)});
        rows=new StackPanel();
        sections.Children.Add(new Border{Background=Brushes.White,BorderBrush=Ink(219,224,236),BorderThickness=new Thickness(1),
            CornerRadius=new CornerRadius(9),Padding=new Thickness(6),Child=rows});
    }
    internal Action ShowIslandOptions;
    internal DockSettings(DockFeature value,Action<DockFeature> apply,DockStartup startup,Action quit){
        Title="Chino Docker design 设置";WindowStartupLocation=WindowStartupLocation.CenterScreen;
        Rect area=SystemParameters.WorkArea;
        Width=Math.Min(460,Math.Max(1,area.Width-8));Height=Math.Min(Math.Max(1,area.Height-8),Math.Min(548,Math.Max(220,area.Height-160)));
        ResizeMode=ResizeMode.NoResize;UseLayoutRounding=true;
        Background=Ink(244,246,251);Foreground=Ink(31,42,66);FontFamily=new FontFamily("Microsoft YaHei UI");
        using(var stream=typeof(DockSettings).Assembly.GetManifestResourceStream("DockSettingsStyles.xaml"))
            Resources.MergedDictionaries.Add((ResourceDictionary)System.Windows.Markup.XamlReader.Load(stream));
        GlassScroll.Apply(Resources,true);
        var layout=new Grid{Background=Background};Content=layout;
        ShelfLayout.FitDialog(this,layout,new Size(460,Height),true);
        layout.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        layout.RowDefinitions.Add(new RowDefinition());
        layout.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        var heading=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(20,13,20,10)};
        heading.Children.Add(new Border{Width=34,Height=34,CornerRadius=new CornerRadius(9),Background=Ink(229,233,253),
            Child=new TextBlock{Text="\uE713",FontFamily=new FontFamily("Segoe MDL2 Assets"),FontSize=18,Foreground=Ink(69,90,187),
            HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center}});
        heading.Children.Add(new TextBlock{Text="设置",FontSize=21,FontWeight=FontWeights.SemiBold,Margin=new Thickness(10,0,0,0),VerticalAlignment=VerticalAlignment.Center});
        heading.Children.Add(new TextBlock{Text=DockUpdates.CurrentLabel,FontSize=13,Foreground=Ink(73,88,139),Margin=new Thickness(12,4,0,0),VerticalAlignment=VerticalAlignment.Center});
        layout.Children.Add(heading);
        var scroll=new ScrollViewer{VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,
            PanningMode=PanningMode.VerticalOnly,Content=sections};
        Grid.SetRow(scroll,1);layout.Children.Add(scroll);
        Section("桌面与窗口");
        const DockFeature coexist=DockFeature.Dock|DockFeature.ShowNativeTaskbar;
        CheckBox nativeAutoHide=null;
        var secondary=Choices("副屏 Dock",new[]{"移到屏幕底部呼出","常驻显示","仅在主屏显示"});
        secondary.SelectedIndex=(value&DockFeature.PrimaryOnly)!=0?2:(value&DockFeature.SecondaryAlways)!=0?1:0;
        secondary.IsEnabled=(value&DockFeature.Dock)!=0;
        secondary.SelectionChanged+=(s,e)=>{
            if(secondary.SelectedIndex<0)return;
            var next=value&~(DockFeature.SecondaryAlways|DockFeature.PrimaryOnly);
            if(secondary.SelectedIndex==1)next|=DockFeature.SecondaryAlways;
            if(secondary.SelectedIndex==2)next|=DockFeature.PrimaryOnly;
            apply(next);value=next;
        };
        foreach(var entry in new[]{
            Tuple.Create(DockFeature.Dock,"Dock 栏","固定应用、窗口预览和开始菜单。"),
            Tuple.Create(DockFeature.ShowNativeTaskbar,"保留 Windows 原生任务栏","系统任务栏展开时，Dock 显示在它上方。可单独关闭下方的「状态栏」。"),
            Tuple.Create(DockFeature.Motion,"最小化动画","窗口收向图标，打开和还原时展开。关闭后使用系统动画。"),
            Tuple.Create(DockFeature.Island,"灵动岛","悬停预览，点击展开，向下拖动搜索。右键可调整活动和工具顺序。"),
            Tuple.Create(DockFeature.Bar,"状态栏","显示控制中心、通知区域、日历和电源。"),
            Tuple.Create(DockFeature.AutoHideBar,"最大化时自动隐藏状态栏","将指针移到状态栏所在的屏幕边缘即可再次展开。"),
            Tuple.Create(DockFeature.MatchCaption,"状态栏跟随应用颜色","使用最上层最大化或全屏窗口的标题栏颜色。回到桌面时跟随壁纸。"),
            Tuple.Create(DockFeature.HideShortcutArrows,"运行时隐藏快捷方式小箭头","隐藏桌面和 Dock 中快捷方式左下角的小箭头。关闭开关或退出软件即可恢复，下次启动记住你的选择。"),
            Tuple.Create(DockFeature.FollowWindowsMotion,"动画跟随 Windows","开启后，Windows 关闭动画时，Dock 也会减少动画。")}){
            var flag=entry.Item1;
            Row(entry.Item2,entry.Item3,(value&flag)!=0,on=>{
                var next=on?value|flag:value&~flag;apply(next);value=next;
                if(nativeAutoHide!=null)nativeAutoHide.IsEnabled=(value&coexist)==coexist;
                secondary.IsEnabled=(value&DockFeature.Dock)!=0;
            });
            if(flag==DockFeature.Dock){
                var displayRow=new DockPanel{Margin=new Thickness(10,6,10,6)};
                DockPanel.SetDock(secondary,System.Windows.Controls.Dock.Right);
                displayRow.Children.Add(secondary);
                displayRow.Children.Add(new TextBlock{Text="副屏 Dock",FontWeight=FontWeights.SemiBold,VerticalAlignment=VerticalAlignment.Center,
                    ToolTip="适用于所有扩展屏幕，主屏保持原来的显示方式。"});
                rows.Children.Add(displayRow);
            }
            if(flag==DockFeature.ShowNativeTaskbar){
                nativeAutoHide=Row("共存时自动隐藏 Windows 任务栏","移开鼠标后由 Windows 收起任务栏，触底时展开。关闭此项或退出 Dock 后，沿用原有的 Windows 设置。",
                    (value&DockFeature.FollowNativeTaskbarSetting)==0,on=>{
                        var next=on?value&~DockFeature.FollowNativeTaskbarSetting:value|DockFeature.FollowNativeTaskbarSetting;
                        apply(next);value=next;
                    });
                nativeAutoHide.IsEnabled=(value&coexist)==coexist;
            }
            if(flag==DockFeature.Bar){
                var edge=Choices("状态栏位置",new[]{"屏幕顶部","屏幕底部（合并到 Dock）"});
                edge.SelectedIndex=(value&DockFeature.BottomBar)!=0?1:0;
                var barRow=new DockPanel{Margin=new Thickness(10,6,10,6)};
                DockPanel.SetDock(edge,System.Windows.Controls.Dock.Right);barRow.Children.Add(edge);
                barRow.Children.Add(new TextBlock{Text="状态栏位置",FontWeight=FontWeights.SemiBold,VerticalAlignment=VerticalAlignment.Center});
                rows.Children.Add(barRow);
                edge.SelectionChanged+=(s,e)=>{
                    var next=edge.SelectedIndex==1?value|DockFeature.BottomBar:value&~DockFeature.BottomBar;
                    apply(next);value=next;
                };
            }
        }
        AddWindowAccentSetting();
        Section("平板模式");
        var tablet=Row("启用平板模式组件","首次使用时离线加载。关闭会退出平板桌面，释放触摸键盘、手势和桌面图像。",TabletComponent.Choice==true,TabletComponent.SetEnabled);
        Activated+=(s,e)=>tablet.IsChecked=TabletComponent.Choice==true;
        Section("灵动岛与消息通知");
        var islandOptions=new Button{Content="管理灵动岛活动、外观和工具",HorizontalAlignment=HorizontalAlignment.Left,Padding=new Thickness(14,7,14,7),Margin=new Thickness(0,4,0,8)};
        islandOptions.Click+=(s,e)=>{
            if((value&DockFeature.Island)==0){islandOptions.Content="请先在上方开启灵动岛";return;}
            islandOptions.Content="管理灵动岛活动、外观和工具";
            if(ShowIslandOptions!=null)ShowIslandOptions();
        };
        rows.Children.Add(islandOptions);
        var musicSetup=new Button{Content="网易云音乐联动 · 下载与检测",HorizontalAlignment=HorizontalAlignment.Left,
            Padding=new Thickness(14,7,14,7),Margin=new Thickness(0,0,0,6)};
        musicSetup.Click+=(s,e)=>InfLinkSetup.Open();
        rows.Children.Add(musicSetup);
        var position=Choices("通知显示位置",new[]{"右上角横幅","灵动岛"});
        position.SelectedIndex=(value&DockFeature.IslandNotifications)!=0?1:0;
        var noticeRow=new DockPanel{Margin=new Thickness(10,7,10,4)};
        DockPanel.SetDock(position,System.Windows.Controls.Dock.Right);noticeRow.Children.Add(position);
        noticeRow.Children.Add(new TextBlock{Text="通知显示位置",FontWeight=FontWeights.SemiBold,VerticalAlignment=VerticalAlignment.Center});
        rows.Children.Add(noticeRow);
        rows.Children.Add(Hint("选择灵动岛后，点击岛上的消息即可打开来源应用。关闭灵动岛时，通知会转到已启用的状态栏。"));
        position.SelectionChanged+=(s,e)=>{
            var next=position.SelectedIndex==1?value|DockFeature.IslandNotifications:value&~DockFeature.IslandNotifications;
            apply(next);value=next;
        };
        Row("显示应用通知详情","解锁后显示发件人和消息预览。关闭后只显示应用提醒。",(value&DockFeature.HideNotificationDetails)==0,on=>{
            var next=on?value&~DockFeature.HideNotificationDetails:value|DockFeature.HideNotificationDetails;
            apply(next);value=next;
        });
        Section("面板外观");
        AddPanelAppearance();
        Section("启动与维护");
        AddStartup(startup);
        var repair=new Button{Content="修复旧版桌面图标",HorizontalAlignment=HorizontalAlignment.Left,Margin=new Thickness(0,9,0,2),Padding=new Thickness(8,3,8,3)};
        repair.Click+=(sender,eventArgs)=>{
            try{NativeShortcuts.StartRepair(true);}catch(Exception error){MessageBox.Show(this,error.Message,"无法启动修复");}
        };
        rows.Children.Add(repair);
        rows.Children.Add(new TextBlock{Text="旧版留下黑块时，点击此按钮还原 Windows 的快捷方式图标设置。",FontSize=12,TextWrapping=TextWrapping.Wrap,Opacity=.76});
        Section("自动更新");
        DockUpdates.AddSettings(rows,this);
        Section("日志与关于");
        Row("记录运行日志","开启后记录版本、功能开关、全屏切换、更新、桌面恢复和异常。日志保存在本机，最多保留 5 份，每份约 512 KB。",RunLog.Enabled,RunLog.SetEnabled);
        var export=new Button{Content="导出日志报告…",HorizontalAlignment=HorizontalAlignment.Left,Padding=new Thickness(8,3,8,3)};
        export.Click+=async(s,e)=>{
            var save=new SaveFileDialog{Title="导出运行日志",Filter="日志报告 (*.log)|*.log",DefaultExt=".log",
                FileName="ChinoDock-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+".log"};
            if(save.ShowDialog(this)!=true)return;
            string path=save.FileName;export.IsEnabled=false;
            try{await System.Threading.Tasks.Task.Run(()=>RunLog.Export(path));MessageBox.Show(this,"已导出日志报告，可作为附件发送。","日志报告");}
            catch(Exception error){MessageBox.Show(this,error.Message,"未能导出日志");}
            finally{export.IsEnabled=true;}
        };
        rows.Children.Add(export);
        var about=new Button{Content="关于与开源许可",HorizontalAlignment=HorizontalAlignment.Left,Padding=new Thickness(8,3,8,3),Margin=new Thickness(0,10,0,0)};
        about.Click+=(s,e)=>AboutDock.Show(this);rows.Children.Add(about);
        var actions=new DockPanel();
        var footer=new Border{Child=actions,Background=Brushes.White,BorderBrush=Ink(219,224,236),BorderThickness=new Thickness(0,1,0,0),Padding=new Thickness(18,9,18,9)};
        Grid.SetRow(footer,2);layout.Children.Add(footer);
        var exit=new Button{Content="退出 Chino Docker design",Padding=new Thickness(10,5,10,5),HorizontalAlignment=HorizontalAlignment.Left};
        exit.Click+=(s,e)=>quit();DockPanel.SetDock(exit,System.Windows.Controls.Dock.Left);actions.Children.Add(exit);
        var done=new Button{Content="完成",Background=Ink(69,90,187),Foreground=Brushes.White,IsDefault=true,MinWidth=80,Padding=new Thickness(10,5,10,5),HorizontalAlignment=HorizontalAlignment.Right};
        done.Click+=(s,e)=>Close();actions.Children.Add(done);
        KeyDown+=(s,e)=>{if(e.Key==Key.Escape)Close();};
    }
    static ComboBox Choices(string name,string[] values){
        var box=new ComboBox{ItemsSource=values,MinWidth=115,MinHeight=28,VerticalContentAlignment=VerticalAlignment.Center};
        System.Windows.Automation.AutomationProperties.SetName(box,name);
        return box;
    }
    static TextBlock Hint(string text){
        return new TextBlock{Text=text,FontSize=12,Foreground=Ink(80,93,115),TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,5,0,3)};
    }
    static Slider AppearanceSlider(Panel parent,string title){
        var line=new DockPanel{Margin=new Thickness(0,9,0,0)};
        var percent=new TextBlock{VerticalAlignment=VerticalAlignment.Center,MinWidth=42,TextAlignment=TextAlignment.Right};
        DockPanel.SetDock(percent,System.Windows.Controls.Dock.Right);line.Children.Add(percent);
        line.Children.Add(new TextBlock{Text=title,FontWeight=FontWeights.SemiBold});parent.Children.Add(line);
        var slider=new Slider{Minimum=0,Maximum=100,TickFrequency=5,SmallChange=5,LargeChange=10,
            IsSnapToTickEnabled=true,IsMoveToPointEnabled=true,Margin=new Thickness(0,2,0,0)};
        System.Windows.Automation.AutomationProperties.SetName(slider,title);
        percent.Text="0%";slider.ValueChanged+=(s,e)=>percent.Text=((int)Math.Round(e.NewValue))+"%";
        parent.Children.Add(slider);return slider;
    }
    void AddPanelAppearance(){
        var body=new StackPanel{Margin=new Thickness(10,6,10,5)};rows.Children.Add(body);
        var panels=new[]{GlassPanel.StartMenu,GlassPanel.Applications,GlassPanel.Tray,GlassPanel.ControlCenter};
        var choose=Choices("选择面板",new[]{"开始菜单","应用菜单","小托盘","控制中心"});
        var heading=new DockPanel();body.Children.Add(heading);
        var reset=new Button{Content="恢复此面板默认值",Margin=new Thickness(10,0,0,0)};
        DockPanel.SetDock(reset,System.Windows.Controls.Dock.Right);heading.Children.Add(reset);heading.Children.Add(choose);
        var transparency=AppearanceSlider(body,"透明度");
        var frost=AppearanceSlider(body,"磨砂强度");
        body.Children.Add(Hint("透明度 100% 对齐 Dock 栏，磨砂 0% 保留清晰背景。重新打开所选面板即可查看效果。"));
        var saving=false;
        Action load=()=>{
            saving=true;
            try{
                var current=PanelAppearance.Read(panels[choose.SelectedIndex]);
                transparency.Value=current.Transparency;frost.Value=current.Frost;
            }finally{saving=false;}
        };
        Action<PanelAppearance> save=look=>{
            try{look.Save(panels[choose.SelectedIndex]);}
            catch(Exception error){load();MessageBox.Show(this,error.Message,"无法保存面板外观");}
        };
        RoutedPropertyChangedEventHandler<double> change=(s,e)=>{
            if(!saving)save(new PanelAppearance((int)Math.Round(transparency.Value),(int)Math.Round(frost.Value)));
        };
        transparency.ValueChanged+=change;frost.ValueChanged+=change;
        choose.SelectionChanged+=(s,e)=>{if(choose.SelectedIndex>=0)load();};
        choose.SelectedIndex=0;
        reset.Click+=(s,e)=>{save(new PanelAppearance(PanelAppearance.DefaultTransparency,PanelAppearance.DefaultFrost));load();};
    }
    void AddStartup(DockStartup startup){
        var body=new StackPanel{Margin=new Thickness(10,6,10,5)};rows.Children.Add(body);
        var line=new DockPanel();body.Children.Add(line);
        var mode=Choices("开机自启动",new[]{"关闭","普通启动","优先启动"});
        DockPanel.SetDock(mode,System.Windows.Controls.Dock.Right);line.Children.Add(mode);
        line.Children.Add(new TextBlock{Text="开机自启动",FontWeight=FontWeights.SemiBold,FontSize=14,VerticalAlignment=VerticalAlignment.Center});
        body.Children.Add(Hint("普通启动使用 Windows 启动项。优先启动在登录时触发，桌面就绪后显示 Dock。"));
        bool syncing=false;
        Action refresh=()=>{
            syncing=true;
            try{mode.SelectedIndex=(int)startup.Read();}
            finally{syncing=false;}
        };
        refresh();
        mode.SelectionChanged+=(s,e)=>{
            if(syncing||mode.SelectedIndex<0)return;
            try{startup.Set((StartupMode)mode.SelectedIndex);}
            catch(Exception error){refresh();MessageBox.Show(this,"Windows 未能切换启动方式。"+Environment.NewLine+error.Message,"开机自启动");}
        };
        Activated+=(s,e)=>refresh();
    }
    void AddWindowAccentSetting(){
        var toggle=Row("标题栏和窗口边框使用强调色","同步当前 Windows 账户的「个性化 → 颜色」设置。关闭后，窗口使用应用和系统的默认配色。",false,enabled=>{
            if(WindowAccent.SetEnabled(enabled))
                System.Threading.ThreadPool.QueueUserWorkItem(_=>Dock.NotifySettingChanged("ImmersiveColorSet"));
        });
        Action refresh=()=>{
            bool? enabled=WindowAccent.ReadEnabled();
            toggle.IsChecked=enabled;
            toggle.IsEnabled=enabled.HasValue;
            toggle.ToolTip=enabled.HasValue?null:"请在 Windows 设置 → 个性化 → 颜色中调整。";
        };
        ToolTipService.SetShowOnDisabled(toggle,true);
        refresh();
        Activated+=(s,e)=>refresh();
    }
    CheckBox Row(string name,string description,bool initial,Action<bool> set){
        var labels=new StackPanel();
        labels.Children.Add(new TextBlock{Text=name,FontSize=14,FontWeight=FontWeights.SemiBold,TextWrapping=TextWrapping.Wrap});
        labels.Children.Add(new TextBlock{Text=description,FontSize=12,Foreground=Ink(80,93,115),TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,3,0,0)});
        var button=new CheckBox{Content=labels,IsChecked=initial};
        System.Windows.Automation.AutomationProperties.SetName(button,name);
        button.Click+=(s,e)=>{try{set(button.IsChecked==true);}
            catch(Exception ex){button.IsChecked=button.IsChecked!=true;MessageBox.Show(this,ex.Message,"无法应用设置");}};
        rows.Children.Add(button);
        return button;
    }
}
