using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Windows.Networking.Connectivity;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Forms=System.Windows.Forms;

internal sealed class ShellBars : Window {
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern IntPtr FindWindow(string cls,string title);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent,IntPtr after,string cls,string title);
    [DllImport("user32.dll")] static extern bool ShowWindowAsync(IntPtr w,int cmd);
    [DllImport("gdi32.dll")] static extern IntPtr CreateRectRgn(int l,int t,int r,int b);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr h);
    [DllImport("user32.dll")] static extern int GetWindowRgn(IntPtr w,IntPtr r);
    [DllImport("user32.dll")] static extern int SetWindowRgn(IntPtr w,IntPtr r,bool redraw);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern bool SetProp(IntPtr w,string name,IntPtr value);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern IntPtr GetProp(IntPtr w,string name);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern IntPtr RemoveProp(IntPtr w,string name);
    const string Mask="LumaDock.ShellRegion";
    [DllImport("gdi32.dll")] static extern int GetRgnBox(IntPtr r,out Desktop.Rect bounds);
    static void MaskBar(IntPtr w,bool restore){
        if(w==IntPtr.Zero)return;
        bool owned=GetProp(w,Mask)!=IntPtr.Zero;
        if(restore){if(owned){
            IntPtr original=GetProp(w,Mask).ToInt32()==2?CreateRectRgn(GetProp(w,Mask+"L").ToInt32(),GetProp(w,Mask+"T").ToInt32(),GetProp(w,Mask+"R").ToInt32(),GetProp(w,Mask+"B").ToInt32()):IntPtr.Zero;
            if(SetWindowRgn(w,original,true)==0&&original!=IntPtr.Zero)DeleteObject(original);
            foreach(string suffix in new[]{"","L","T","R","B"})RemoveProp(w,Mask+suffix);
        }if(!Desktop.IsWindowVisible(w))ShowWindowAsync(w,8);return;}
        IntPtr empty=CreateRectRgn(0,0,0,0);if(empty==IntPtr.Zero)return;
        int kind=GetWindowRgn(w,empty);
        if(!owned&&kind==2){
            Desktop.Rect b;GetRgnBox(empty,out b);SetProp(w,Mask+"L",new IntPtr(b.Left));SetProp(w,Mask+"T",new IntPtr(b.Top));
            SetProp(w,Mask+"R",new IntPtr(b.Right));SetProp(w,Mask+"B",new IntPtr(b.Bottom));
        }
        if(kind==1 && owned){DeleteObject(empty);return;}
        DeleteObject(empty);
        if(kind==0||kind==2||owned){
            empty=CreateRectRgn(0,0,0,0);
            if(!owned)SetProp(w,Mask,new IntPtr(kind==2?2:1));
            if(SetWindowRgn(w,empty,true)!=0)return;
            DeleteObject(empty);RemoveProp(w,Mask);
        }
        if(Desktop.IsWindowVisible(w))ShowWindowAsync(w,0);
    }
    [DllImport("user32.dll")] static extern void keybd_event(byte key,byte scan,uint flags,UIntPtr extra);
    internal static void Shortcut(byte modifier,byte key){
        keybd_event(modifier,0,0,UIntPtr.Zero);keybd_event(key,0,0,UIntPtr.Zero);
        keybd_event(key,0,2,UIntPtr.Zero);keybd_event(modifier,0,2,UIntPtr.Zero);
    }
    internal static bool StartIsForeground(){return IsStartOrSearch(Desktop.GetForegroundWindow());}
    internal static bool IsStartOrSearch(IntPtr window){
        int pid;if(Desktop.GetWindowThreadProcessId(window,out pid)==0)return false;
        try{using(var process=Process.GetProcessById(pid))return process.ProcessName=="StartMenuExperienceHost"||process.ProcessName=="SearchHost";}
        catch(ArgumentException){return false;}catch(InvalidOperationException){return false;}
    }
    internal static void DismissNativeStart(){if(StartIsForeground())MediaKey(0x1b);}
    internal static void Native(bool visible){
        var w=FindWindow("Shell_TrayWnd",null);
        MaskBar(w,visible);
        w=IntPtr.Zero;while((w=FindWindowEx(IntPtr.Zero,w,"Shell_SecondaryTrayWnd",null))!=IntPtr.Zero)
            MaskBar(w,visible);
    }
    static EventWaitHandle undoAutoHide;
    internal static void ReplaceTaskbar(bool enable){
        if(undoAutoHide==null)return;
        if(enable){
            if(!ScreenEdge.NativeAutoHide()){undoAutoHide.Set();ScreenEdge.SetNativeAutoHide(true);}
            Native(false);
        }else{
            Native(true);
            if(undoAutoHide.WaitOne(0)){ScreenEdge.SetNativeAutoHide(false);undoAutoHide.Reset();}
        }
    }
    internal static bool Guard(Action lost){
        int pid=Process.GetCurrentProcess().Id;
        undoAutoHide=new EventWaitHandle(false,EventResetMode.ManualReset,"Local\\LumaDock.AutoHide."+pid);
        return DockRecovery.Start(pid,lost);
    }
    [DllImport("dwmapi.dll")]static extern int DwmSetWindowAttribute(IntPtr h,int attribute,ref int value,int size);
    internal static void RestoreAfterExit(int pid,bool undo){
        DesktopShortcutArrows.Recover(pid);
        Native(true);
        if(undo)ScreenEdge.SetNativeAutoHide(false);
        Desktop.EnumWindows(delegate(IntPtr h,IntPtr unused){
            WindowOrder.Release(h,pid);
            LaunchTransition.Recover(h,pid);
            const string tag="LumaDock.GenieRestoreOwner";
            if(GetProp(h,tag).ToInt64()==pid){
                int normal=0;if(DwmSetWindowAttribute(h,13,ref normal,4)==0)RemoveProp(h,tag);
            }
            return true;
        },IntPtr.Zero);
        TrayGlass.Restore(TrayHandle());UnmaskTray(TrayHandle());
        // If the parent exited during a fade or while icons were hidden, reveal Explorer's list.
        var list=DesktopIcons.List();
        if(list!=IntPtr.Zero && DesktopIcons.RecoverOwned(list,pid))ShowWindowAsync(list,8);
        string folder=System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"LumaDock");
        DesktopLayout.RestoreSession(folder);
    }
    readonly StackPanel row=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
    readonly TextBlock power=new TextBlock(),time=new TextBlock(),net=new TextBlock();
    readonly TextBlock audio=new TextBlock(),bluetooth=new TextBlock();
    readonly Dictionary<string,AutomationElement> buttons=new Dictionary<string,AutomationElement>();
    readonly StackPanel appIcons=new StackPanel{Orientation=Orientation.Horizontal};
    readonly RotateTransform trayArrow=new RotateTransform();
    string iconNames="";
    AutomationElement overflow;
    int ticks;bool reading;
    Window panel;

    internal static IntPtr NoActivateOnClick(IntPtr window,int message,IntPtr wp,IntPtr lp,ref bool handled){
        if(message==0x21){handled=true;return new IntPtr(3);}return IntPtr.Zero;
    }
    readonly Grid tabletBar=new Grid();
    readonly StackPanel desktopLeft=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Center};
    internal DesktopShortcutArrows TabletCorners;
    bool tabletRequested,tabletLeaving;
    int tabletRevision;
    readonly TextBlock tabletDate=new TextBlock(),tabletStatus=new TextBlock();
    internal bool TabletActive {get{return tabletRequested;}}
    internal bool CenterOpen {get{return tabletCenter!=null;}}
    internal event Action TabletModeChanged;
    void RequestTablet(bool enabled){
        if(tabletRequested==enabled)return;
        tabletRequested=enabled;UpdateTabletBar();
        if(TabletModeChanged!=null)TabletModeChanged();
    }
    internal void UpdateTabletBar(){
        if(tablet!=null&&!tablet.Alive){CloseTablet();return;}
        bool home=TabletActive;
        tabletBar.Visibility=home?Visibility.Visible:Visibility.Collapsed;
        desktopLeft.Visibility=row.Visibility=home?Visibility.Collapsed:Visibility.Visible;
    }
    TabletDesktop tablet;
    TabletCenter tabletCenter;
    TabletHomeEdge homeEdge;
    internal TabletKeyboard Keyboard {get;private set;}
    internal System.Drawing.Point? TabletLaunchOrigin {get{return tablet==null?null:tablet.LaunchOrigin;}}
    internal Action RevealTabletDock;
    void ReturnTabletHome(){
        Dismiss();closeLauncher();
        if(DesktopFocused())return;
        var foreground=Desktop.GetForegroundWindow();
        WindowFrame frame=null;
        if(tablet!=null&&tablet.Ready&&DockSettings.AnimationsEnabled&&Forms.Screen.FromHandle(foreground).Primary&&
            !FullscreenSession.NativePresentation(foreground)){
            try{frame=WindowFrame.CaptureVisible(foreground);}
            catch(System.Runtime.InteropServices.ExternalException error){RunLog.Error("tablet.return-frame",error);}
        }
        object shell=Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application"));
        try{((dynamic)shell).MinimizeAll();}finally{Marshal.ReleaseComObject(shell);}
        if(frame!=null&&tablet!=null)tablet.AnimateReturn(frame);
    }
    internal void UpdateHomeEdge(bool inApp){
        if(homeEdge==null)return;
        if(tabletCenter==null&&(Keyboard==null||!Keyboard.Visible)){
            homeEdge.SetAppVisible(inApp);
            homeEdge.Align();if(!homeEdge.IsVisible)homeEdge.Show();
            homeEdge.CheckStart();
        }else if(homeEdge.IsVisible&&!homeEdge.AreAnyTouchesCaptured&&!homeEdge.IsMouseCaptured)homeEdge.Hide();
    }
    internal Action<string> TabletLaunch;
    internal Func<MessageBanners> TabletMessages;
    void CloseTablet(){
        if(Keyboard!=null){Keyboard.Dispose();Keyboard=null;}
        if(homeEdge!=null){homeEdge.Close();homeEdge=null;}
        if(tabletCenter!=null)tabletCenter.Close();
        if(tablet!=null)tablet.Dispose();
        tablet=null;tabletLeaving=false;tabletRevision++;RequestTablet(false);
        if(TabletCorners!=null)TabletCorners.ResumeDesktop();
    }
    async void ToggleTablet(){
        Dismiss();closeLauncher();
        if(tabletLeaving&&tablet!=null){tabletLeaving=false;tablet.CancelLeave();return;}
        if(tabletRequested){
            if(tablet==null){CloseTablet();return;}
            tabletLeaving=true;tablet.Leave(CloseTablet);return;
        }
        RequestTablet(true);int request=++tabletRevision;
        try{
            if(TabletCorners!=null)await TabletCorners.PauseForTablet();
            if(request!=tabletRevision)return;
            tablet=new TabletDesktop(TabletDesktop.Host,TabletLaunch,ShowTabletCenter);
            Keyboard=new TabletKeyboard();
            homeEdge=new TabletHomeEdge(()=>{if(RevealTabletDock!=null)RevealTabletDock();},ReturnTabletHome);
            ReturnTabletHome();
            UpdateTabletBar();}
        catch(Exception error){CloseTablet();RunLog.Error("tablet.desktop",error);MessageBox.Show("无法打开平板桌面。请确认 Windows 桌面资源管理器正在运行。","平板模式");}
    }
    void ShowTabletCenter(bool controls){
        if(tablet==null||!tablet.Alive||tabletLeaving)return;
        Dismiss();closeLauncher();
        if(tabletCenter!=null)tabletCenter.Close();
        var center=new TabletCenter(controls,TabletMessages==null?null:TabletMessages());
        center.Owner=this;
        center.AttachDesktop(tablet,Height);
        tabletCenter=center;center.Closed+=(s,e)=>{if(tabletCenter==center)tabletCenter=null;};
        center.Show();center.Activate();
    }
    static bool DesktopFocused(){
        var name=new System.Text.StringBuilder(80);
        Desktop.GetClassName(Desktop.GetForegroundWindow(),name,name.Capacity);
        return name.ToString()=="Progman"||name.ToString()=="WorkerW";
    }
    readonly Action closeLauncher;
    public ShellBars(Action openApps,Action closeLauncher,Action openTaskManager,Action openTaskbarSettings){
        ContextMenu=GlassMenu.Create();
        foreach(var action in new[]{Tuple.Create("任务管理器",openTaskManager),Tuple.Create("任务栏设置",openTaskbarSettings)}){
            var cmd=new MenuItem{Header=action.Item1};var run=action.Item2;
            cmd.Click+=(s,e)=>run();ContextMenu.Items.Add(cmd);
        }
        ContextMenuOpening+=(s,e)=>Dismiss();
        this.closeLauncher=closeLauncher;Closed+=(s,e)=>{CloseTablet();StopClassicTrayTracking();ReleasePreparation();ClearTrayGlass();};
        SourceInitialized+=(s,e)=>{barHandle=new WindowInteropHelper(this).Handle;HwndSource.FromHwnd(barHandle).AddHook(NoActivateOnClick);};
        Title="Chino Docker design 状态栏";Left=0;Top=0;Width=SystemParameters.PrimaryScreenWidth;Height=34;WindowStyle=WindowStyle.None;AllowsTransparency=true;Background=Brushes.Transparent;ShowInTaskbar=false;Topmost=false;ShowActivated=false;ResizeMode=ResizeMode.NoResize;
        var layout=new Grid();row.HorizontalAlignment=HorizontalAlignment.Right;layout.Children.Add(row);
        var left=desktopLeft;
        var brand=QuickControls.ActionButton("切换平板桌面",ToggleTablet);
        brand.Margin=new Thickness(8,0,10,0);brand.Padding=new Thickness(0);brand.MinWidth=16;brand.Height=32;
        brand.VerticalAlignment=VerticalAlignment.Center;brand.Background=Brushes.Transparent;brand.BorderThickness=new Thickness(0);
        brand.Resources["PanelHover"]=Brushes.Transparent;
        AutomationProperties.SetAutomationId(brand,"HardwareBrand");
        left.Children.Add(brand);HardwareBrand.Show(brand);
        AutomationProperties.SetHelpText(brand,"点击切换平板桌面与普通桌面");
        foreach(string name in new[]{"应用","文件"}){
            var label=new TextBlock{Text=name,FontSize=13,Foreground=Brushes.White,VerticalAlignment=VerticalAlignment.Center};
            var item=new Border{Child=label,Padding=new Thickness(8,0,10,0),Background=Brushes.Transparent,Cursor=Cursors.Hand};
            item.MouseLeftButtonUp+=(s,e)=>{Dismiss();if(name=="文件"){closeLauncher();Process.Start("explorer.exe");}else openApps();};left.Children.Add(item);
        }
        layout.Children.Add(left);
        PreviewMouseLeftButtonDown+=(s,e)=>{if(!left.IsMouseOver && !row.IsMouseOver){if(panel!=null)Frost.Retract(panel);RequestTray(false);}};
        row.Effect=TextShadow();left.Effect=TextShadow();
        var frame=new Border{Background=BarHitSurface,Padding=new Thickness(8,0,10,0),Child=layout};Content=frame;
        var arrow=new TextBlock{Text="\uE70D",FontFamily=new FontFamily("Segoe MDL2 Assets"),FontSize=15,
            Foreground=Brushes.White,RenderTransformOrigin=new Point(.5,.5),RenderTransform=trayArrow};
        // Explorer can consume mouse-up while dismissing its flyout. Toggle on
        // press, and rotate only the glyph so the button stays at a fixed hit area.
        var trayButton=new Button{ClickMode=ClickMode.Press,Cursor=Cursors.Hand,ToolTip="所有托盘图标",
            Style=new Style(typeof(Button)),Content=new Border{Background=Brushes.Transparent,Padding=new Thickness(5,3,5,3),Child=arrow},
            Template=new ControlTemplate(typeof(Button)){VisualTree=new FrameworkElementFactory(typeof(ContentPresenter))}};
        AutomationProperties.SetName(trayButton,"所有托盘图标");trayButton.Click+=(s,e)=>Overflow();
        row.Children.Add(trayButton);row.Children.Add(appIcons);
        var powerMenu=new Button();
        powerMenu.Style=new Style(typeof(Button));
        powerMenu.Template=new ControlTemplate(typeof(Button)){VisualTree=new FrameworkElementFactory(typeof(ContentPresenter))};
        powerMenu.Content=new TextBlock{Text="\uE7E8",FontFamily=new FontFamily("Segoe MDL2 Assets"),FontSize=15,
            Padding=new Thickness(5,3,5,3),Background=Brushes.Transparent,Foreground=Brushes.White};
        powerMenu.Cursor=Cursors.Hand;powerMenu.ToolTip=PowerMenu.Title;
        AutomationProperties.SetName(powerMenu,PowerMenu.Title);
        powerMenu.Click+=(s,e)=>Panel(PowerMenu.Title,powerMenu);
        row.Children.Add(powerMenu);
        AddDevice(net,"Wi-Fi");
        bluetooth.Text="\uE702";AddDevice(bluetooth,"蓝牙设备");
        audio.Text="\uE767";AddDevice(audio,"声音输出");
        System.Windows.Automation.AutomationProperties.SetName(power,"电池和电源");System.Windows.Automation.AutomationProperties.SetName(time,"日历和通知");
        Add(power,"电池和电源",()=>Panel("电源",power));Add(time,"日历和通知",()=>Panel("日历",time));
        tabletBar.Margin=new Thickness(-8,0,-10,0);tabletBar.Background=BarHitSurface;tabletBar.Visibility=Visibility.Collapsed;
        tabletBar.HorizontalAlignment=HorizontalAlignment.Stretch;
        var homeBrand=TabletDesktop.Button("返回普通桌面",ToggleTablet);
        homeBrand.MinWidth=48;homeBrand.Height=32;homeBrand.Padding=new Thickness(2);HardwareBrand.Show(homeBrand);
        var homeLeft=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Left};
        homeLeft.Children.Add(homeBrand);homeLeft.Children.Add(tabletDate);tabletBar.Children.Add(homeLeft);
        tabletDate.Text=DateTime.Now.ToString("HH:mm   M月d日 ddd",System.Globalization.CultureInfo.GetCultureInfo("zh-CN"));tabletStatus.Text="控制中心   ﹀";
        tabletDate.VerticalAlignment=VerticalAlignment.Center;tabletDate.Margin=new Thickness(8,0,0,0);tabletDate.Foreground=Brushes.White;
        tabletStatus.HorizontalAlignment=HorizontalAlignment.Right;tabletStatus.VerticalAlignment=VerticalAlignment.Center;
        tabletStatus.Foreground=Brushes.White;tabletStatus.Margin=new Thickness(8,0,12,0);tabletBar.Children.Add(tabletStatus);
        layout.Children.Add(tabletBar);
        Stylus.SetIsPressAndHoldEnabled(tabletBar,false);
        bool brandPress=false;
        Action<bool> tapBar=right=>{if(brandPress)ToggleTablet();else ShowTabletCenter(right);};
        Point? edgePress=null;
        TouchDevice edgeFinger=null;
        int? lastTouch=null;
        bool pulled=false;
        tabletBar.PreviewTouchDown+=(s,e)=>{
            e.Handled=true;
            if(edgeFinger!=null||!e.TouchDevice.Capture(tabletBar))return;
            pulled=false;lastTouch=e.Timestamp;edgeFinger=e.TouchDevice;edgePress=e.GetTouchPoint(tabletBar).Position;
            var p=e.GetTouchPoint(homeBrand).Position;
            brandPress=new Rect(homeBrand.RenderSize).Contains(p);
        };
        Action releaseEdge=()=>{
            var finger=edgeFinger;edgeFinger=null;edgePress=null;
            if(finger!=null&&finger.Captured==tabletBar)finger.Capture(null);
        };
        tabletBar.LostTouchCapture+=(s,e)=>{if(e.TouchDevice==edgeFinger){edgeFinger=null;edgePress=null;}};
        tabletBar.PreviewTouchMove+=(s,e)=>{
            e.Handled=true;
            if(e.TouchDevice!=edgeFinger||!edgePress.HasValue)return;
            var delta=e.GetTouchPoint(tabletBar).Position-edgePress.Value;
            if(delta.Y<26||delta.Y<Math.Abs(delta.X))return;
            pulled=true;lastTouch=e.Timestamp;
        };
        tabletBar.PreviewTouchUp+=(s,e)=>{
            e.Handled=true;
            if(e.TouchDevice!=edgeFinger||!edgePress.HasValue)return;
            var p=edgePress.Value;
            var delta=e.GetTouchPoint(tabletBar).Position-p;
            bool tap=delta.Length<14;lastTouch=e.Timestamp;
            releaseEdge();
            if(pulled||(delta.Y>=26&&delta.Y>Math.Abs(delta.X)))ShowTabletCenter(p.X>tabletBar.ActualWidth/2);
            else if(tap)tapBar(p.X>tabletBar.ActualWidth/2);
        };
        tabletBar.PreviewMouseLeftButtonDown+=(s,e)=>{
            if(TabletDesktop.PromotedTouch(e,lastTouch)){e.Handled=true;return;}
            if(edgeFinger!=null)return;
            brandPress=homeBrand.IsMouseOver;
            edgePress=e.GetPosition(tabletBar);tabletBar.CaptureMouse();e.Handled=true;
        };
        tabletBar.PreviewMouseMove+=(s,e)=>{
            if(edgeFinger!=null||!edgePress.HasValue||e.LeftButton!=MouseButtonState.Pressed)return;
            var delta=e.GetPosition(tabletBar)-edgePress.Value;
            if(delta.Y<26||delta.Y<Math.Abs(delta.X))return;
            bool right=edgePress.Value.X>tabletBar.ActualWidth/2;edgePress=null;tabletBar.ReleaseMouseCapture();
            ShowTabletCenter(right);e.Handled=true;
        };
        tabletBar.PreviewMouseLeftButtonUp+=(s,e)=>{
            if(TabletDesktop.PromotedTouch(e,lastTouch)){e.Handled=true;return;}
            if(!edgePress.HasValue)return;
            var p=edgePress.Value;edgePress=null;tabletBar.ReleaseMouseCapture();e.Handled=true;
            if((e.GetPosition(tabletBar)-p).Length<14){
                tapBar(p.X>tabletBar.ActualWidth/2);
            }
        };
        tabletBar.LostMouseCapture+=(s,e)=>{if(edgeFinger==null)edgePress=null;};
        Loaded+=(s,e)=>TrayGlass.Warm(TrayHandle());
        Read();UpdateStatus();
    }
    static System.Windows.Media.Effects.DropShadowEffect TextShadow(){
        return new System.Windows.Media.Effects.DropShadowEffect{Color=Colors.Black,Opacity=.92,BlurRadius=4,ShadowDepth=1};
    }
    void AddDevice(TextBlock icon,string name){
        AddGlyph(icon,name,()=>Panel("控制中心",icon));
        icon.ToolTip=name+" · 控制中心";
    }
    void AddGlyph(TextBlock label,string name,Action action){
        Add(label,name,action);label.FontFamily=new FontFamily("Segoe MDL2 Assets");label.FontSize=15;
        System.Windows.Automation.AutomationProperties.SetName(label,name);
    }

    internal bool PanelOpen {get{return CenterOpen||panel!=null||UsingNativeTray||ContextMenu.IsOpen;}}
    // Alpha zero makes empty parts of a layered HWND transparent to native hit testing.
    static readonly Brush BarHitSurface=new SolidColorBrush(Color.FromArgb(1,0,0,0));
    Color? barColor;
    internal void PaintBar(Color? color){
        if(barColor==color)return;
        barColor=color;((Border)Content).Background=color.HasValue?(Brush)new SolidColorBrush(color.Value):BarHitSurface;
    }
    internal void Dismiss(){
        if(panel!=null)panel.Close();
        RequestTray(false);
    }
    bool PointerOverBar(){
        var p=Forms.Cursor.Position;var point=PointFromScreen(new Point(p.X,p.Y));
        return point.X>=0 && point.X<ActualWidth && point.Y>=0 && point.Y<ActualHeight;
    }
    IntPtr barHandle;
    volatile string livePanelTitle,pressedPanel;
    volatile bool pressedTray;
    internal void RecordPress(IntPtr root){
        if(root!=barHandle)return;
        pressedPanel=livePanelTitle;pressedTray=wantTray&&(trayBusy||needsTrayRetry||TrayVisible());
    }
    static IntPtr TrayHandle(){
        IntPtr hidden=IntPtr.Zero;
        foreach(string cls in trayClasses){
            var w=IntPtr.Zero;
            while((w=FindWindowEx(IntPtr.Zero,w,cls,null))!=IntPtr.Zero){
                if(Desktop.IsWindowVisible(w))return w;
                if(hidden==IntPtr.Zero)hidden=w;
            }
        }
        return hidden;
    }
    static readonly string[] trayClasses={"TopLevelWindowForOverflowXamlIsland","NotifyIconOverflowWindow"};
    internal bool UsingNativeTray {get{return trayBusy||wantTray;}}
    static bool IsChevron(AutomationElement element){
        if(element==null)return false;
        var v=element.Current;string id=v.AutomationId??"",name=v.Name??"";
        return id.IndexOf("Chevron",StringComparison.OrdinalIgnoreCase)>=0||
            name.IndexOf("隐藏",StringComparison.Ordinal)>=0||name.IndexOf("hidden icons",StringComparison.OrdinalIgnoreCase)>=0||
            name.IndexOf("system tray overflow",StringComparison.OrdinalIgnoreCase)>=0||name.IndexOf("溢出",StringComparison.Ordinal)>=0;
    }
    static bool InvokeTrayButton(AutomationElement el,bool show){
        if(!IsChevron(el))return false;
        object pattern;
        if(el.TryGetCurrentPattern(InvokePattern.Pattern,out pattern)){if(TrayVisible()!=show)((InvokePattern)pattern).Invoke();return true;}
        if(el.TryGetCurrentPattern(TogglePattern.Pattern,out pattern)){if(TrayVisible()!=show)((TogglePattern)pattern).Toggle();return true;}
        return false;
    }
    internal static bool SetNativeTray(bool show){
        try{
            if(TrayVisible()==show)return true;
            var bar=FindWindow("Shell_TrayWnd",null);if(bar==IntPtr.Zero)return false;
            var root=AutomationElement.FromHandle(bar);
            var focused=AutomationElement.FocusedElement;
            if(focused!=null&&focused.Current.ProcessId==root.Current.ProcessId&&InvokeTrayButton(focused,show))return true;
            var notify=FindWindowEx(bar,IntPtr.Zero,"TrayNotifyWnd",null);
            var classic=notify==IntPtr.Zero?IntPtr.Zero:FindWindowEx(notify,IntPtr.Zero,"Button",null);
            if(classic!=IntPtr.Zero&&InvokeTrayButton(AutomationElement.FromHandle(classic),show))return true;
            var chevron=root.FindFirst(TreeScope.Descendants,new OrCondition(
                new PropertyCondition(AutomationElement.AutomationIdProperty,"SystemTrayIcon"),
                new PropertyCondition(AutomationElement.AutomationIdProperty,"SystemTray.ChevronButton")));
            if(InvokeTrayButton(chevron,show))return true;
            var nodes=root.FindAll(TreeScope.Descendants,new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Button));
            foreach(AutomationElement el in nodes)if(InvokeTrayButton(el,show))return true;
            var active=AutomationElement.FocusedElement;
            if(active!=null&&active.Current.ProcessId==root.Current.ProcessId&&IsChevron(active)){if(TrayVisible()!=show)MediaKey(0x0D);return true;}
        }catch(ElementNotAvailableException){}catch(InvalidOperationException){}catch(COMException){}
        return false;
    }
    internal static bool TrayVisible(){var w=TrayHandle();return w!=IntPtr.Zero&&Desktop.IsWindowVisible(w);}
    internal void PointerDown(IntPtr root){
        var bar=new WindowInteropHelper(this).Handle;
        if(root==bar||printerTile!=null&&root==new WindowInteropHelper(printerTile).Handle||(trayGlass!=null&&root==trayGlass.Handle))return;
        pressedPanel=null;pressedTray=false;
        if(panel!=null && root!=new WindowInteropHelper(panel).Handle)Frost.Retract(panel);
        if(wantTray && root!=TrayHandle())RequestTray(false);
    }
    void Panel(string title,FrameworkElement anchor){
        string source=System.Windows.Automation.AutomationProperties.GetName(anchor);
        if(String.IsNullOrEmpty(source))source=title;
        bool same=pressedPanel==source || (panel!=null&&livePanelTitle==source);
        pressedPanel=null;closeLauncher();
        if(same && panel!=null && panel.IsHitTestVisible){livePanelTitle=null;Frost.Retract(panel);return;}
        Dismiss();
        if(StartIsForeground())MediaKey(0x1B);
        bool quick=title=="控制中心";
        var win=new Window{Title=title,Width=quick?350:title=="日历"?356:292,Height=quick?335:title=="日历"?402:158,WindowStyle=WindowStyle.None,AllowsTransparency=true,
            Background=Brushes.Transparent,ShowInTaskbar=false,Topmost=true,ResizeMode=ResizeMode.NoResize,Owner=this,WindowStartupLocation=WindowStartupLocation.Manual};
        bool powerMenu=title==PowerMenu.Title;
        FrameworkElement frame;
        if(powerMenu){
            var screen=Forms.Screen.FromHandle(barHandle).Bounds;
            var toDip=PresentationSource.FromVisual(this).CompositionTarget.TransformFromDevice;
            var origin=toDip.Transform(new Point(screen.Left,screen.Top));
            var size=toDip.Transform(new Vector(screen.Width,screen.Height));
            win.Left=origin.X;win.Top=origin.Y;win.Width=size.X;win.Height=size.Y;
            frame=PowerMenu.Create(PowerMenu.IsPwrHibernateAllowed(),(name,args)=>{
                win.Close();PowerMenu.Run(name,args);
            },win.Close);
        }else{
            win.Left=Left+ActualWidth-win.Width-8;win.Top=Top+Height+5;
            var appearance=quick?PanelAppearance.Read(GlassPanel.ControlCenter):null;
            var surface=Frost.Frame(win,this,PanelGlass.DockTint,new Thickness(18),quick,appearance:appearance);
            frame=surface;
            if(quick){
                var wash=new Border{CornerRadius=new CornerRadius(21),Margin=new Thickness(2),Padding=new Thickness(16),Child=new QuickControls(win,appearance)};
                wash.SetResourceReference(Border.BackgroundProperty,"QuickPanelTint");
                surface.Padding=new Thickness(0);surface.Child=wash;
            }
            else{
                var stack=new StackPanel();surface.Child=stack;
                stack.Children.Add(new TextBlock{Text=title,FontSize=19,Margin=new Thickness(0,0,0,9)});
                if(title=="日历"){
                    using(var template=typeof(ShellBars).Assembly.GetManifestResourceStream("GlassCalendar.xaml")){
                        var calendar=(Calendar)System.Windows.Markup.XamlReader.Load(template);calendar.SelectedDate=DateTime.Today;stack.Children.Add(calendar);
                    }
                }
                else stack.Children.Add(new TextBlock{Text=power.Text,FontSize=24});
                stack.Children.Add(QuickControls.ActionButton(title=="日历"?"通知设置":"电源和电池设置",()=>{win.Close();Process.Start("explorer.exe",title=="日历"?"ms-settings:notifications":"ms-settings:powersleep");}));
            }
        }
        win.Content=new Grid{ClipToBounds=true,Children={frame}};
        panel=win;livePanelTitle=source;
        win.Closed+=(s,e)=>{if(panel==win){panel=null;livePanelTitle=null;}};
        win.Deactivated+=(s,e)=>{if(win.IsVisible && !PointerOverBar())Frost.Retract(win);};
        win.PreviewKeyDown+=(s,e)=>{if(e.Key==Key.Escape){e.Handled=true;Frost.Retract(win);}};
        if(!powerMenu)Frost.Reveal(win,frame,true);
        win.Show();win.Activate();
    }
    internal static void MediaKey(byte key){keybd_event(key,0,0,UIntPtr.Zero);keybd_event(key,0,2,UIntPtr.Zero);}
    void Add(TextBlock label,string tip,Action action){
        label.Background=new SolidColorBrush(Color.FromArgb(1,0,0,0));label.Foreground=Brushes.White;label.FontSize=13;label.Padding=new Thickness(5,3,5,3);label.Cursor=Cursors.Hand;label.ToolTip=tip;label.MouseLeftButtonUp+=(s,e)=>action();row.Children.Add(label);
    }
    void Read(){
        if(reading)return;reading=true;
        System.Threading.Tasks.Task.Run(delegate{
            var found=new Dictionary<string,AutomationElement>();AutomationElement more=null;
            bool complete=false;
            try{var root=AutomationElement.FromHandle(FindWindow("Shell_TrayWnd",null));
                var filter=new OrCondition(new PropertyCondition(AutomationElement.ClassNameProperty,"SystemTray.NormalButton"),
                    new PropertyCondition(AutomationElement.AutomationIdProperty,"NotifyItemIcon"));
                var taskbar=FindWindow("Shell_TrayWnd",null);
                var legacy=taskbar==IntPtr.Zero?IntPtr.Zero:FindWindowEx(taskbar,IntPtr.Zero,"TrayNotifyWnd",null);
                var all=root.FindAll(TreeScope.Descendants,filter).Cast<AutomationElement>();
                if(legacy!=IntPtr.Zero)all=all.Concat(AutomationElement.FromHandle(legacy).FindAll(TreeScope.Descendants,
                    new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Button)).Cast<AutomationElement>());
                foreach(AutomationElement el in all){var prop=el.Current;
                    if(prop.AutomationId=="SystemTrayIcon"||legacy!=IntPtr.Zero&&IsChevron(el)){
                        if(IsChevron(el))more=el;
                        continue;
                    }
                    if(prop.AutomationId=="NotifyItemIcon"||prop.AutomationId!="SystemTrayIcon"&&(prop.ClassName=="SystemTray.NormalButton"||legacy!=IntPtr.Zero)){string name=prop.Name.Split('\n')[0].Trim();if(name.Length>0)found[name]=el;}
                }
                complete=true;
            }catch(Exception){}
            Dispatcher.BeginInvoke(new Action(()=>{
                reading=false;
                if(!complete)return;
                buttons.Clear();foreach(var p in found)buttons.Add(p.Key,p.Value);
                DrawApps();if(wantTray)UpdatePrinterTile();
                if(more!=null)overflow=more;
            }));
        });
    }
    void DrawApps(){
        var names=buttons.Keys.Take(3).ToList();string key=String.Join("|",names);if(iconNames==key)return;
        iconNames=key;appIcons.Children.Clear();
        foreach(var name in names){
            string target=name;bool cloud=name.StartsWith("OneDrive",StringComparison.OrdinalIgnoreCase);
            var label=new TextBlock{Text=cloud?"\uE753":name.Substring(0,1),FontFamily=new FontFamily(cloud?"Segoe MDL2 Assets":"Segoe UI"),FontSize=13,Foreground=Brushes.White,VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Center};
            var icon=new Border{Width=21,Height=21,CornerRadius=new CornerRadius(6),Margin=new Thickness(2,0,2,0),Background=new SolidColorBrush(Color.FromRgb(64,116,161)),Child=label,ToolTip=name,Cursor=Cursors.Hand};
            icon.MouseLeftButtonUp+=(s,e)=>{closeLauncher();Dismiss();OpenTrayApp(target);};appIcons.Children.Add(icon);
        }
    }
    [DllImport("user32.dll")]static extern bool SetWindowPos(IntPtr w,IntPtr after,int x,int y,int cx,int cy,uint flags);
    async void OpenTrayApp(string name){
        AutomationElement el;if(!buttons.TryGetValue(name,out el))return;
        var before=new HashSet<IntPtr>();Desktop.EnumWindows((w,p)=>{if(Desktop.IsWindowVisible(w))before.Add(w);return true;},IntPtr.Zero);
        Invoke(el);
        var screen=Forms.Screen.PrimaryScreen.Bounds;var anchor=PointToScreen(new Point(Width-8,Height+5));
        for(int i=0;i<22 && IsVisible;i++){
            await System.Threading.Tasks.Task.Delay(60);
            Desktop.EnumWindows((w,p)=>{
                Desktop.Rect b;if(before.Contains(w)||!Desktop.IsWindowVisible(w)||!Desktop.GetWindowRect(w,out b))return true;
                int width=b.Right-b.Left,height=b.Bottom-b.Top;
                if(width<120||height<70||width>screen.Width*.55||height>screen.Height*.85||b.Bottom<screen.Bottom-screen.Height*.15||b.Right<screen.Right-screen.Width*.3)return true;
                int pid;Desktop.GetWindowThreadProcessId(w,out pid);string proc;
                try{using(var app=Process.GetProcessById(pid))proc=app.ProcessName;}catch(ArgumentException){return true;}
                if(name.IndexOf(proc,StringComparison.OrdinalIgnoreCase)>=0||proc=="ShellExperienceHost")
                    SetWindowPos(w,IntPtr.Zero,Math.Max(screen.Left,(int)anchor.X-width),(int)anchor.Y,0,0,0x15);
                return true;
            },IntPtr.Zero);
        }
    }
    const string OpeningMask="LumaDock.TrayOpeningMask";
    static IntPtr MaskUnshapedTray(IntPtr w){
        if(w==IntPtr.Zero || Desktop.IsWindowVisible(w))return IntPtr.Zero;
        var empty=CreateRectRgn(0,0,0,0);
        if(empty==IntPtr.Zero)return IntPtr.Zero;
        if(GetWindowRgn(w,empty)==0 && SetProp(w,OpeningMask,new IntPtr(1))){
            if(SetWindowRgn(w,empty,false)!=0)return w;
            RemoveProp(w,OpeningMask);
        }
        DeleteObject(empty);return IntPtr.Zero;
    }
    internal static void UnmaskTray(IntPtr w){
        if(w!=IntPtr.Zero && RemoveProp(w,OpeningMask)!=IntPtr.Zero)SetWindowRgn(w,IntPtr.Zero,true);
    }
    TrayGlass trayGlass;
    void ClearTrayGlass(){if(trayGlass!=null){trayGlass.Dispose();trayGlass=null;}}
    void RetireTrayGlass(){
        var glass=trayGlass;
        if(glass!=null){glass.ReleaseNative();glass.Retract();}
    }
    volatile bool wantTray,trayBusy;
    Window printerTile;
    string printerName;
    bool IsPrintIcon(string name){
        return name.IndexOf("打印",StringComparison.Ordinal)>=0||name.IndexOf("print",StringComparison.OrdinalIgnoreCase)>=0||name.IndexOf("列印",StringComparison.Ordinal)>=0;
    }
    void ClosePrinterTile(){
        if(printerTile!=null){printerTile.Close();printerTile=null;}
        printerName=null;
    }
    void UpdatePrinterTile(){
        // Explorer puts promoted job icons on the taskbar rather than in the overflow.
        // Mirror only a real, currently registered print icon alongside that native grid.
        string name=buttons.Keys.FirstOrDefault(IsPrintIcon);
        Desktop.Rect r;
        if(!wantTray||name==null||!TrayVisible()||!Desktop.GetWindowRect(TrayHandle(),out r)){ClosePrinterTile();return;}
        if(printerTile!=null&&name==printerName)return;
        ClosePrinterTile();printerName=name;
        printerTile=new Window{Owner=this,Title="打印任务",WindowStyle=WindowStyle.None,ResizeMode=ResizeMode.NoResize,
            AllowsTransparency=true,ShowInTaskbar=false,ShowActivated=false,Topmost=true,Background=Brushes.Transparent};
        var scale=PresentationSource.FromVisual(this).CompositionTarget.TransformFromDevice;
        var pos=scale.Transform(new Point(r.Left,r.Bottom));printerTile.Left=pos.X;printerTile.Top=pos.Y;
        printerTile.Width=42;printerTile.Height=40;
        var surface=Frost.Frame(printerTile,this,PanelGlass.DockTint,new Thickness(2),appearance:PanelAppearance.Read(GlassPanel.Tray));
        var button=QuickControls.ActionButton("\uE749",()=>{RequestTray(false);OpenTrayApp(name);});
        button.FontFamily=new FontFamily("Segoe MDL2 Assets");button.ToolTip=name;
        AutomationProperties.SetName(button,name);surface.Child=button;printerTile.Content=surface;
        var handle=new WindowInteropHelper(printerTile).EnsureHandle();HwndSource.FromHwnd(handle).AddHook(NoActivateOnClick);printerTile.Show();
    }
    void SetTrayIntent(bool show){
        if(wantTray==show)return;
        wantTray=show;if(!show){StopClassicTrayTracking();ClosePrinterTile();}
        double angle=show?180:0;
        var duration=TimeSpan.FromMilliseconds(DockSettings.AnimationsEnabled?165:0);
        trayArrow.AnimateAtDisplayRate(RotateTransform.AngleProperty,new System.Windows.Media.Animation.DoubleAnimation(trayArrow.Angle,angle,duration));
    }
    void Overflow(){
        bool wasOpen=pressedTray || (wantTray&&(trayBusy||needsTrayRetry||TrayVisible()));
        pressedTray=false;pressedPanel=null;
        closeLauncher();if(panel!=null)panel.Close();
        if(StartIsForeground())MediaKey(0x1B);
        RequestTray(!wasOpen);
    }
    int trayRequest;
    IntPtr preparingTray;
    bool needsTrayRetry;
    void OfferTrayRetry(){
        if(!wantTray||trayGlass==null)return;
        needsTrayRetry=true;
        trayGlass.Retry(()=>RequestTray(true));
    }
    void ReleasePreparation(){
        TrayGlass.Restore(preparingTray);UnmaskTray(preparingTray);preparingTray=IntPtr.Zero;
    }
    void PrepareCurrentTray(){
        var w=TrayHandle();
        if(w==preparingTray)return;
        ReleasePreparation();preparingTray=w;
        if(w!=IntPtr.Zero && !TrayGlass.Suppress(w))MaskUnshapedTray(w);
    }
    bool CurrentTrayRequest(int request){return IsVisible && request==trayRequest;}
    async Task<bool> InvokeChevron(bool show,int request){
        // UI Automation can block inside Explorer. Isolate that call so abandoning
        // a request cannot leave a worker waiting to toggle a later tray.
        if(!CurrentTrayRequest(request)||TrayVisible()==show)return true;
        var start=new ProcessStartInfo(typeof(ShellBars).Assembly.Location,show?"--tray-open":"--tray-close"){
            UseShellExecute=false,CreateNoWindow=true
        };
        using(var worker=Process.Start(start)){
            try{
                var clock=Stopwatch.StartNew();
                while(CurrentTrayRequest(request)&&!worker.HasExited&&clock.ElapsedMilliseconds<1800){
                    if(show)PrepareCurrentTray();
                    if(TrayVisible()==show)break;
                    await Task.Delay(12);
                }
                return TrayVisible()==show||!worker.HasExited||worker.ExitCode==0;
            }finally{
                try{if(!worker.HasExited)worker.Kill();}catch(InvalidOperationException){}
            }
        }
    }
    IntPtr classicTray;
    System.Windows.Threading.DispatcherTimer classicPositionTimer;
    internal static bool IsClassicTray(IntPtr handle){
        var name=new System.Text.StringBuilder(64);
        return Desktop.GetClassName(handle,name,name.Capacity)>0&&name.ToString()=="NotifyIconOverflowWindow";
    }
    void StopClassicTrayTracking(){
        if(classicPositionTimer!=null)classicPositionTimer.Stop();
        classicTray=IntPtr.Zero;
    }
    void TrackClassicTray(IntPtr w){
        classicTray=w;
        if(classicPositionTimer==null){
            classicPositionTimer=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromMilliseconds(90)};
            classicPositionTimer.Tick+=(s,e)=>PositionClassicTray();
        }
        PositionClassicTray();
        classicPositionTimer.Start();
    }
    void PositionClassicTray(){
        Desktop.Rect rect;
        if(!wantTray||!IsVisible||classicTray==IntPtr.Zero||!Desktop.IsWindowVisible(classicTray)||
           !IsClassicTray(classicTray)||!Desktop.GetWindowRect(classicTray,out rect)){
            StopClassicTrayTracking();return;
        }
        var dest=TrayGlass.Destination(this,rect.Right-rect.Left,rect.Bottom-rect.Top);
        if(rect.Left!=dest.Left||rect.Top!=dest.Top)
            SetWindowPos(classicTray,IntPtr.Zero,dest.Left,dest.Top,0,0,0x4415u); // Skip Explorer's taskbar-edge WM_WINDOWPOSCHANGING adjustment.
        if(trayGlass!=null)trayGlass.UpdateClassicBounds(classicTray,dest);
    }
    async Task PresentTray(int request){
        PrepareCurrentTray();
        var w=preparingTray;Desktop.Rect r;
        if(w==IntPtr.Zero||!Desktop.GetWindowRect(w,out r)||r.Right<=r.Left||r.Bottom<=r.Top){OfferTrayRetry();return;}
        var glass=trayGlass;
        var dest=glass.Destination(r.Right-r.Left,r.Bottom-r.Top);
        if(IsClassicTray(w))TrackClassicTray(w);
        else SetWindowPos(w,IntPtr.Zero,dest.X,dest.Y,0,0,0x4015u);
        var clock=Stopwatch.StartNew();
        while(CurrentTrayRequest(request)&&Desktop.IsWindowVisible(w)&&Desktop.GetWindowRect(w,out r)&&
            (r.Left!=dest.X||r.Top!=dest.Y)&&clock.ElapsedMilliseconds<500)await Task.Delay(12);
        if(!CurrentTrayRequest(request)||!Desktop.IsWindowVisible(w))return;
        if(TrayGlass.Suppress(w))UnmaskTray(w);
        preparingTray=IntPtr.Zero;
        glass.Start(w,dest);UpdatePrinterTile();
        clock.Restart();
        while(CurrentTrayRequest(request)&&TrayVisible()&&glass.Preparing&&clock.ElapsedMilliseconds<850)
            await Task.Delay(16);
        if(!CurrentTrayRequest(request))return;
        if(!TrayVisible())ClearTrayGlass();
        else if(glass.Preparing){
            // The capture worker keeps sampling while Explorer populates the
            // toolbar. Keep its original pixels masked throughout that wait.
            glass.OfferCaptureRetry(()=>RequestTray(true));
        }
    }
    async Task ChangeTray(bool show,int request){
        if(show)await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);

        // An auto-hidden taskbar can withdraw its chevron from the accessibility tree.
        // Wake the notification area while the isolated UIA helper is starting.
        if(show&&CurrentTrayRequest(request)&&!TrayVisible()&&ScreenEdge.NativeAutoHide())Shortcut(0x5B,0x42);
        for(int attempt=0;attempt<3&&CurrentTrayRequest(request)&&TrayVisible()!=show;attempt++){
            if(show){
                PrepareCurrentTray();
                if(attempt>0){
                    Shortcut(0x5B,0x42);
                    await Task.Delay(160);
                    if(!CurrentTrayRequest(request)||TrayVisible())break;
                }
            }
            if(!show && Desktop.GetForegroundWindow()==TrayHandle())MediaKey(0x1B);
            else if(!await InvokeChevron(show,request))continue;
            var clock=Stopwatch.StartNew();
            while(CurrentTrayRequest(request)&&TrayVisible()!=show&&clock.ElapsedMilliseconds<350){
                if(show)PrepareCurrentTray();
                await Task.Delay(25);
            }
        }
        if(!CurrentTrayRequest(request))return;
        if(show&&TrayVisible())await PresentTray(request);
        else if(show)OfferTrayRetry();else RetireTrayGlass();
    }
    async void RequestTray(bool show){
        if(!show&&!wantTray&&!trayBusy)return;
        if(wantTray!=show){trayRequest++;SetTrayIntent(show);}
        needsTrayRetry=false;
        if(show && (trayGlass==null||!trayGlass.Active)){
            if(trayGlass!=null){
                // A second click can reverse dismissal while Explorer still owns input.
                // Transfer its mask and finish the old fade before presenting a new frame.
                var native=trayGlass.DetachNative();
                if(native!=IntPtr.Zero){
                    if(preparingTray!=native)ReleasePreparation();
                    preparingTray=native;
                }
                trayGlass.FinishClosing();
            }
            trayGlass=new TrayGlass(this,PanelGlass.DockTint);trayGlass.Preview(TrayHandle());
        }
        if(!show&&trayGlass!=null)trayGlass.Retract();
        if(trayBusy)return;
        trayBusy=true;
        try{
            int request;
            do{
                request=trayRequest;
                try{await ChangeTray(wantTray,request);}
                catch(System.ComponentModel.Win32Exception){if(wantTray)OfferTrayRetry();else ClearTrayGlass();}
                finally{if(request==trayRequest||!TrayVisible())ReleasePreparation();}
            }while(IsVisible&&request!=trayRequest);
        }finally{

            trayBusy=false;SetTrayIntent(IsVisible&&(needsTrayRetry||TrayVisible()));
        }
    }
    static void Invoke(AutomationElement el){
        try{object pattern;if(el.TryGetCurrentPattern(InvokePattern.Pattern,out pattern))((InvokePattern)pattern).Invoke();
            else if(el.TryGetCurrentPattern(TogglePattern.Pattern,out pattern))((TogglePattern)pattern).Toggle();
            else Shortcut(0x5B,0x42);
        }catch(Exception){Shortcut(0x5B,0x42);}
    }
    string networkGlyph;
    bool readingRadio;
    bool checkingDevices;
    internal void UpdateStatus(){
        if(wantTray && !trayBusy && !needsTrayRetry && !TrayVisible())SetTrayIntent(false);
        if(needsTrayRetry&&trayGlass!=null&&trayGlass.Ready)needsTrayRetry=false;
        if(needsTrayRetry&&!trayBusy&&TrayVisible()&&trayGlass!=null&&!trayGlass.Attached)RequestTray(true);
        if(++ticks%15==0)Read();
        var p=Forms.SystemInformation.PowerStatus;power.Text=p.BatteryLifePercent>=0&&p.BatteryLifePercent<=1?String.Format("▰ {0:0}%",p.BatteryLifePercent*100):"电源";
        if(ticks%3==1 && !checkingDevices)RefreshDevices();
        if(ticks%8==1 && !readingRadio)RefreshBluetooth();
        time.Text=DateTime.Now.ToString("HH:mm");
        if(tablet!=null){
            tabletDate.Text=DateTime.Now.ToString("HH:mm   M月d日 ddd",System.Globalization.CultureInfo.GetCultureInfo("zh-CN"));
            tabletStatus.Text="控制中心   ﹀   "+power.Text;
        }
    }
    async void RefreshBluetooth(){
        readingRadio=true;
        try{
            var radios=await Desktop.Result<IReadOnlyList<Windows.Devices.Radios.Radio>>(Windows.Devices.Radios.Radio.GetRadiosAsync());
            var radio=radios.FirstOrDefault(r=>r.Kind==Windows.Devices.Radios.RadioKind.Bluetooth);
            if(radio!=null){
                bool enabled=radio.State==Windows.Devices.Radios.RadioState.On;
                bluetooth.Opacity=enabled?1:.55;
                bluetooth.ToolTip=(enabled?"蓝牙已开启":"蓝牙已关闭")+" · 点击打开控制中心";
            }
        }catch(Exception){bluetooth.ToolTip="蓝牙设备 · 控制中心";}finally{readingRadio=false;}
    }
    async void RefreshDevices(){
        checkingDevices=true;
        try{
            var state=await System.Threading.Tasks.Task.Run(()=>{
            string network;
            try{
                var profile=NetworkInformation.GetInternetConnectionProfile();
                bool online=profile!=null && profile.GetNetworkConnectivityLevel()==NetworkConnectivityLevel.InternetAccess;
                network=online?(profile.IsWlanConnectionProfile?"\uE701":"\uE839"):"\uE774";
            }catch(Exception){network="\uE774";}
            return new[]{network,AudioStatus.Glyph()};
            });
            if(networkGlyph!=state[0]){
                networkGlyph=state[0];net.Inlines.Clear();
                if(networkGlyph=="\uE701"){
                    var arcs=new System.Windows.Shapes.Path{
                        Data=Geometry.Parse("M1,5 Q8,-0.5 15,5 M3.4,8 Q8,4 12.6,8 M5.8,11 Q8,9.1 10.2,11 M8,13.5 L8.1,13.5"),
                        Stroke=Brushes.White,StrokeThickness=1.7,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,
                        Width=17,Height=16,IsHitTestVisible=false};
                    net.Inlines.Add(new System.Windows.Documents.InlineUIContainer(arcs){BaselineAlignment=BaselineAlignment.Center});
                }else net.Text=networkGlyph;
            }
            audio.Text=state[1];
        }finally{checkingDevices=false;}
    }
}
