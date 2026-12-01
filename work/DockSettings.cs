using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;

[Flags]
internal enum DockFeature { Dock=1, Motion=2, Island=4, Bar=8, FollowWindowsMotion=16, AutoHideBar=32, MatchCaption=64, HideNotificationDetails=128, HideShortcutArrows=256, All=Dock|Motion|Island|Bar }

internal sealed class DockSettings : Window {
    internal static bool FollowWindowsMotion;
    internal static bool AnimationsEnabled {get{return !FollowWindowsMotion||SystemParameters.ClientAreaAnimation;}}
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
    internal DockSettings(DockFeature value,Action<DockFeature> apply,bool startup,Action<bool> setStartup,Action quit){
        Title="Chino Docker design 设置";WindowStartupLocation=WindowStartupLocation.CenterScreen;
        Rect area=SystemParameters.WorkArea;
        Width=Math.Min(460,area.Width);Height=Math.Min(548,Math.Max(220,area.Height-160));
        ResizeMode=ResizeMode.NoResize;UseLayoutRounding=true;
        Background=Ink(244,246,251);Foreground=Ink(31,42,66);FontFamily=new FontFamily("Microsoft YaHei UI");
        using(var stream=typeof(DockSettings).Assembly.GetManifestResourceStream("DockSettingsStyles.xaml"))
            Resources.MergedDictionaries.Add((ResourceDictionary)System.Windows.Markup.XamlReader.Load(stream));
        var layout=new Grid{Background=Background};Content=layout;
        layout.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        layout.RowDefinitions.Add(new RowDefinition());
        layout.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        var heading=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(20,13,20,10)};
        heading.Children.Add(new Border{Width=34,Height=34,CornerRadius=new CornerRadius(9),Background=Ink(229,233,253),
            Child=new TextBlock{Text="\uE713",FontFamily=new FontFamily("Segoe MDL2 Assets"),FontSize=18,Foreground=Ink(69,90,187),
            HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center}});
        heading.Children.Add(new TextBlock{Text="设置",FontSize=21,FontWeight=FontWeights.SemiBold,Margin=new Thickness(10,0,0,0),VerticalAlignment=VerticalAlignment.Center});
        layout.Children.Add(heading);
        var scroll=new ScrollViewer{VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,
            PanningMode=PanningMode.VerticalOnly,Content=sections};
        Grid.SetRow(scroll,1);layout.Children.Add(scroll);
        Section("桌面与窗口");
        foreach(var entry in new[]{
            Tuple.Create(DockFeature.Dock,"Dock 栏","固定应用、窗口预览和开始菜单。关闭后显示 Windows 任务栏。"),
            Tuple.Create(DockFeature.Motion,"最小化动画","窗口收向图标，打开和还原时展开。关闭后使用系统动画。"),
            Tuple.Create(DockFeature.Island,"灵动岛","在屏幕顶部查看歌曲、播放进度和媒体控制。"),
            Tuple.Create(DockFeature.Bar,"顶部栏","显示控制中心、通知区域、日历和状态图标。"),
            Tuple.Create(DockFeature.AutoHideBar,"最大化时自动隐藏顶栏","让窗口占满顶部。将鼠标移到屏幕上边缘即可展开顶栏。"),
            Tuple.Create(DockFeature.MatchCaption,"顶栏跟随应用颜色","使用最上层最大化或全屏窗口的标题栏颜色。回到桌面时跟随壁纸。"),
            Tuple.Create(DockFeature.HideShortcutArrows,"运行时隐藏快捷方式小箭头","隐藏桌面和 Dock 中快捷方式左下角的小箭头。关闭开关或退出软件即可恢复，下次启动记住你的选择。"),
            Tuple.Create(DockFeature.FollowWindowsMotion,"动画跟随 Windows","开启后，Windows 关闭动画时，Dock 也会减少动画。")}){
            var flag=entry.Item1;
            Row(entry.Item2,entry.Item3,(value&flag)!=0,on=>{
                var next=on?value|flag:value&~flag;apply(next);value=next;
            });
        }
        AddWindowAccentSetting();
        Row("显示应用通知详情","解锁后在顶栏横幅显示发件人和消息预览。微信仅绘制界面时，在本机识别带未读标记的会话摘要。关闭后只显示应用提醒。",(value&DockFeature.HideNotificationDetails)==0,on=>{
            var next=on?value&~DockFeature.HideNotificationDetails:value|DockFeature.HideNotificationDetails;
            apply(next);value=next;
        });
        Section("启动与维护");
        var repair=new Button{Content="修复旧版桌面图标",HorizontalAlignment=HorizontalAlignment.Left,Margin=new Thickness(0,9,0,2),Padding=new Thickness(8,3,8,3)};
        repair.Click+=(sender,eventArgs)=>{
            try{NativeShortcuts.StartRepair(true);}catch(Exception error){MessageBox.Show(this,error.Message,"无法启动修复");}
        };
        rows.Children.Add(repair);
        rows.Children.Add(new TextBlock{Text="旧版留下黑块时，点击此按钮还原 Windows 的快捷方式图标设置。",FontSize=12,TextWrapping=TextWrapping.Wrap,Opacity=.76});
        Row("开机自启动","登录此 Windows 账户时启动 Chino Docker design。",startup,setStartup);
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
