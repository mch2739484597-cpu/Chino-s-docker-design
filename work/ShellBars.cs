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
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Forms=System.Windows.Forms;

internal sealed partial class ShellBars : Window {
    [DllImport("gdi32.dll")] static extern IntPtr CreateRectRgn(int l,int t,int r,int b);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr h);
    [DllImport("user32.dll")] static extern int GetWindowRgn(IntPtr w,IntPtr r);
    const string Mask="LumaDock.ShellRegion";
    [DllImport("gdi32.dll")] static extern int GetRgnBox(IntPtr r,out Desktop.Rect bounds);
    static void MaskBar(IntPtr w,bool restore){
        if(w==IntPtr.Zero)return;
        bool owned=Desktop.GetProp(w,Mask)!=IntPtr.Zero;
        if(restore){
            if(owned){
                bool rectangle=Desktop.GetProp(w,Mask).ToInt32()==2;
                IntPtr original=rectangle?CreateRectRgn(Desktop.GetProp(w,Mask+"L").ToInt32(),Desktop.GetProp(w,Mask+"T").ToInt32(),Desktop.GetProp(w,Mask+"R").ToInt32(),Desktop.GetProp(w,Mask+"B").ToInt32()):IntPtr.Zero;
                if(rectangle&&original==IntPtr.Zero)return;
                if(Desktop.SetWindowRgn(w,original,true)==0){if(original!=IntPtr.Zero)DeleteObject(original);return;}
                foreach(string suffix in new[]{"","L","T","R","B"})Desktop.RemoveProp(w,Mask+suffix);
            }
            if(Desktop.GetProp(w,Mask+"Hidden")!=IntPtr.Zero&&Desktop.ShowWindowAsync(w,8))Desktop.RemoveProp(w,Mask+"Hidden");
            return;
        }
        IntPtr empty=CreateRectRgn(0,0,0,0);if(empty==IntPtr.Zero)return;
        int kind=GetWindowRgn(w,empty);
        if(!owned&&kind==2){
            Desktop.Rect b;
            if(GetRgnBox(empty,out b)==0||!Desktop.SetProp(w,Mask+"L",new IntPtr(b.Left))||!Desktop.SetProp(w,Mask+"T",new IntPtr(b.Top))||
               !Desktop.SetProp(w,Mask+"R",new IntPtr(b.Right))||!Desktop.SetProp(w,Mask+"B",new IntPtr(b.Bottom))){DeleteObject(empty);return;}
        }
        if(kind==1 && owned){DeleteObject(empty);return;}
        DeleteObject(empty);
        if(kind==0||kind==2||owned){
            empty=CreateRectRgn(0,0,0,0);
            if(empty==IntPtr.Zero)return;
            if(!owned&&!Desktop.SetProp(w,Mask,new IntPtr(kind==2?2:1))){DeleteObject(empty);return;}
            if(Desktop.SetWindowRgn(w,empty,true)!=0)return;
            DeleteObject(empty);if(!owned)Desktop.RemoveProp(w,Mask);
        }
        if(Desktop.IsWindowVisible(w)&&Desktop.SetProp(w,Mask+"Hidden",new IntPtr(1))&&!Desktop.ShowWindowAsync(w,0))Desktop.RemoveProp(w,Mask+"Hidden");
    }
    internal static void Shortcut(byte modifier,byte key){
        Desktop.keybd_event(modifier,0,0,UIntPtr.Zero);Desktop.keybd_event(key,0,0,UIntPtr.Zero);
        Desktop.keybd_event(key,0,2,UIntPtr.Zero);Desktop.keybd_event(modifier,0,2,UIntPtr.Zero);
    }
    internal static bool StartIsForeground(){return IsStartOrSearch(Desktop.GetForegroundWindow());}
    internal static bool IsStartOrSearch(IntPtr window){
        return IsStartProcess(WindowIdentity.ProcessName(window));
    }
    internal static bool IsStartProcess(string name){
        return name=="StartMenuExperienceHost"||name=="SearchHost";
    }
    internal static void DismissNativeStart(){if(StartIsForeground())MediaKey(0x1b);}
    internal static void Native(bool visible){
        var w=Desktop.FindWindow("Shell_TrayWnd",null);
        CoverBar(w,visible);
        w=IntPtr.Zero;while((w=Desktop.FindWindowEx(IntPtr.Zero,w,"Shell_SecondaryTrayWnd",null))!=IntPtr.Zero)
            CoverBar(w,visible);
    }
    static EventWaitHandle undoAutoHide;
    internal static bool HideIdleTaskbar(IntPtr tray){
        MaskBar(tray,false);
        return Desktop.GetProp(tray,Mask)!=IntPtr.Zero||Desktop.GetProp(tray,Mask+"Hidden")!=IntPtr.Zero;
    }
    internal static bool RevealIdleTaskbar(IntPtr tray){
        MaskBar(tray,true);
        return Desktop.GetProp(tray,Mask)==IntPtr.Zero&&Desktop.GetProp(tray,Mask+"Hidden")==IntPtr.Zero;
    }
    internal static void ApplyAutoHidePreference(bool requested,EventWaitHandle restore,Func<bool> read,Func<bool,bool> write){
        if(requested){
            // Arm recovery before Explorer receives the first change.
            if(!read()){restore.Set();write(true);}
        }else if(restore.WaitOne(0)){
            if(!read()||write(false))restore.Reset();
        }
    }
    internal static void SetTaskbarMode(bool replace,bool autoHide){
        if(undoAutoHide==null)return;
        WatchBars(replace);
        Native(!replace);
        if(ScreenEdge.PrimaryTaskbar()!=IntPtr.Zero)
            ApplyAutoHidePreference(autoHide,undoAutoHide,ScreenEdge.NativeAutoHide,ScreenEdge.SetNativeAutoHide);
        if(replace)Native(false);
    }
    internal static bool Guard(Action lost){
        int pid=Process.GetCurrentProcess().Id;
        undoAutoHide=new EventWaitHandle(false,EventResetMode.ManualReset,"Local\\LumaDock.AutoHide."+pid);
        if(!DockRecovery.Start(pid,lost))return false;
        WindowOrder.RecoverAbandoned();
        return true;
    }
    [DllImport("dwmapi.dll")]static extern int DwmSetWindowAttribute(IntPtr h,int attribute,ref int value,int size);
    internal static void RestoreAfterExit(int pid,bool undo){
        try{
            NativeTaskbarHover.Recover(pid);
            DesktopShortcutArrows.Recover(pid);
            Native(true);
            if(undo)ScreenEdge.SetNativeAutoHide(false);
            Desktop.EnumWindows(delegate(IntPtr h,IntPtr unused){
                WindowOrder.Release(h,pid);
                LaunchTransition.Recover(h,pid);
                const string tag="LumaDock.GenieRestoreOwner";
                if(Desktop.GetProp(h,tag).ToInt64()==pid){
                    int normal=0;if(DwmSetWindowAttribute(h,13,ref normal,4)==0)Desktop.RemoveProp(h,tag);
                }
                return true;
            },IntPtr.Zero);
            foreach(var handle in TrayWindows()){TrayGlass.Restore(handle);UnmaskTray(handle);}
        }finally{
            // If the parent exited during a fade or while icons were hidden, reveal Explorer's list.
            var list=DesktopIcons.List();
            if(list!=IntPtr.Zero && DesktopIcons.RecoverOwned(list,pid))Desktop.ShowWindowAsync(list,8);
            string folder=System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"LumaDock");
            DesktopLayout.RestoreSession(folder);
        }
    }
    readonly StackPanel row=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
    readonly TextBlock power=new TextBlock(),time=new TextBlock(),net=new TextBlock();
    System.Windows.Documents.Run mergedTime,mergedDate;
    readonly TextBlock bottomWifi=new TextBlock{Opacity=BottomInactiveOpacity,Padding=new Thickness(5,3,5,3),IsHitTestVisible=false,
        VerticalAlignment=VerticalAlignment.Center,ToolTip="Wi-Fi · 查看无线网络"};
    readonly TextBlock audio=new TextBlock(),bluetooth=new TextBlock();
    readonly Dictionary<string,AutomationElement> buttons=new Dictionary<string,AutomationElement>();
    readonly StackPanel appIcons=new StackPanel{Orientation=Orientation.Horizontal};
    readonly RotateTransform trayArrow=new RotateTransform();
    readonly Button trayButton,powerMenuButton,moreButton;
    readonly Border bottomDivider;
    readonly ContextMenu statusMore=GlassMenu.Create();
    readonly Dictionary<TextBlock,Button> bottomLabels=new Dictionary<TextBlock,Button>();
    readonly ControlTemplate cellTemplate=StatusCellTemplate();
    readonly ControlTemplate glyphTemplate=new ControlTemplate(typeof(Button)){VisualTree=new FrameworkElementFactory(typeof(ContentPresenter))};
    string iconNames="";
    AutomationElement overflow;
    int ticks;bool reading;
    Window panel;

    internal static IntPtr NoActivateOnClick(IntPtr window,int message,IntPtr wp,IntPtr lp,ref bool handled){
        if(message==0x21){handled=true;return new IntPtr(3);}return IntPtr.Zero;
    }
    const double BottomCell=34,BottomClockWidth=86,BottomPowerWidth=66,BottomBrandLimit=84;
    double dockStatusBudget=Double.PositiveInfinity;
    readonly Grid tabletBar=new Grid();
    readonly Grid barLayout=new Grid();
    readonly StackPanel bottomTools=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
    readonly Viewbox bottomFit=new Viewbox{Stretch=Stretch.Uniform,StretchDirection=StretchDirection.DownOnly,HorizontalAlignment=HorizontalAlignment.Center};
    readonly LinearGradientBrush bottomGlass=LiquidGlass.BodyBrush();
    readonly TextBlock quickButton=new TextBlock();
    UIElement[] topItems,bottomItems;
    readonly UIElement[] topShortcuts;
    System.Windows.Controls.Panel dockHost;
    Window dockWindow;
    IntPtr dockHandle;
    internal bool IsEmbedded {get{return dockHost!=null;}}
    internal Window HostWindow {get{return dockWindow??this;}}
    internal FrameworkElement HostedLayout {get{return barLayout;}}
    FrameworkElement AnchorSurface {get{return IsEmbedded?(FrameworkElement)dockHost:this;}}
    FrameworkElement BarBackdrop {
        get{
            var dock=dockWindow as Dock;
            return dock==null?AnchorSurface:dock.StatusBarBackdrop;
        }
    }
    IntPtr HostHandle {get{return IsEmbedded?dockHandle:barHandle;}}
    bool SurfaceVisible {get{return AnchorSurface.IsVisible;}}
    internal Rect VisibleBarBounds {
        get{
            var surface=BarBackdrop;
            if(!surface.IsVisible||HostWindow.Opacity<=0)return Rect.Empty;
            var source=PresentationSource.FromVisual(surface);
            if(source==null||source.CompositionTarget==null)return Rect.Empty;
            var dip=source.CompositionTarget.TransformFromDevice;
            return new Rect(dip.Transform(surface.PointToScreen(new Point())),
                dip.Transform(surface.PointToScreen(new Point(surface.ActualWidth,surface.ActualHeight))));
        }
    }
    internal void SetDockHost(System.Windows.Controls.Panel host,Window dock){
        if(dockHost==host&&dockWindow==dock)return;
        Dismiss();ContextMenu.IsOpen=false;
        if(tabletCenter!=null)tabletCenter.Close();
        var frame=(Border)Content;
        if(dockHost==null)frame.Child=null;else{
            dockHost.SizeChanged-=DockHostResized;
            dockHost.Children.Remove(barLayout);
        }
        dockHost=host;dockWindow=dock;dockStatusBudget=Double.PositiveInfinity;
        SetMergedSurface(host!=null);
        if(host==null){
            dockHandle=IntPtr.Zero;
            barLayout.ContextMenu=null;barLayout.Background=null;
            frame.Child=barLayout;
        }else{
            new WindowInteropHelper(this).EnsureHandle();
            dockHandle=new WindowInteropHelper(dock).EnsureHandle();
            if(IsVisible)Hide();
            barLayout.ContextMenu=ContextMenu;barLayout.Background=Brushes.Transparent;
            host.Children.Add(barLayout);
            host.SizeChanged+=DockHostResized;
        }
        ConfigureStatusMenu();
        UpdateBottomWidth();
    }
    internal double MeasureDockStatus(double budget){
        if(dockStatusBudget!=budget){dockStatusBudget=budget;UpdateBottomWidth();}
        bottomTools.Measure(new Size(Double.PositiveInfinity,Double.PositiveInfinity));
        return Math.Min(budget,Math.Ceiling(bottomTools.DesiredSize.Width));
    }
    void DockHostResized(object sender,SizeChangedEventArgs e){if(e.WidthChanged&&Double.IsInfinity(dockStatusBudget))UpdateBottomWidth();}
    void UpdateBottomWidth(){
        double width=AtBottom?(IsEmbedded?dockStatusBudget:Math.Max(0,ActualWidth-13)):Double.PositiveInfinity;
        // Preserve device hit areas; move less frequently used actions into More before scaling text.
        double throughTray=BottomCell*4;
        double throughClock=throughTray+BottomClockWidth;
        double throughControls=throughClock+BottomCell+bottomDivider.Width+bottomDivider.Margin.Left+bottomDivider.Margin.Right;
        double throughPower=throughControls+BottomPowerWidth+BottomCell;
        double throughBrand=throughPower+BottomBrandLimit+4;
        bool allFit=width>=throughBrand+appIcons.Children.Count*BottomCell;
        double available=allFit?width:width-BottomCell;
        // All three devices open the same control center. When fewer than
        // four cells fit, keep the full-size More button and its controls.
        bottomLabels[net].Visibility=bottomLabels[bluetooth].Visibility=bottomLabels[audio].Visibility=
            available>=3*BottomCell?Visibility.Visible:Visibility.Collapsed;
        trayButton.Visibility=available>=throughTray?Visibility.Visible:Visibility.Collapsed;
        bottomLabels[time].Visibility=available>=throughClock?Visibility.Visible:Visibility.Collapsed;
        bottomLabels[quickButton].Visibility=bottomDivider.Visibility=available>=throughControls?Visibility.Visible:Visibility.Collapsed;
        bottomLabels[power].Visibility=powerMenuButton.Visibility=available>=throughPower?Visibility.Visible:Visibility.Collapsed;
        desktopLeft.Children[0].Visibility=available>=throughBrand?Visibility.Visible:Visibility.Collapsed;
        appIcons.Visibility=allFit?Visibility.Visible:Visibility.Collapsed;
        moreButton.Visibility=allFit?Visibility.Collapsed:Visibility.Visible;
        row.InvalidateMeasure();desktopLeft.InvalidateMeasure();bottomTools.InvalidateMeasure();
        UpdateClock();
        if(!AtBottom)FitTopBar(ActualWidth);
        RefreshBottomMotion();
    }
    internal IEnumerable<FrameworkElement> BottomMotionItems(){
        if(!AtBottom)yield break;
        foreach(Button item in desktopLeft.Children.OfType<Button>().Concat(row.Children.OfType<Button>()).Concat(appIcons.Children.OfType<Button>()))
            if(item.Visibility==Visibility.Visible&&(item.Parent!=appIcons||appIcons.Visibility==Visibility.Visible))yield return item;
    }
    static ControlTemplate StatusCellTemplate(){
        var hit=new FrameworkElementFactory(typeof(Border));hit.SetValue(Border.BackgroundProperty,Brushes.Transparent);
        var content=new FrameworkElementFactory(typeof(ContentPresenter));
        content.SetValue(FrameworkElement.HorizontalAlignmentProperty,HorizontalAlignment.Center);
        content.SetValue(FrameworkElement.VerticalAlignmentProperty,VerticalAlignment.Center);
        hit.AppendChild(content);return new ControlTemplate(typeof(Button)){VisualTree=hit};
    }
    Button StatusLabel(TextBlock text,string title,double width){
        var button=new Button{Height=44,Width=width,VerticalAlignment=VerticalAlignment.Center,
            Cursor=Cursors.Hand,Style=new Style(typeof(Button)),Template=cellTemplate};
        if(text==net)button.SetBinding(ToolTipProperty,new System.Windows.Data.Binding("ToolTip"){Source=bottomWifi});
        else if(text==bluetooth)button.ToolTip="查看蓝牙设备";
        else if(text==audio)button.ToolTip="查看声音输出和音量";
        else button.SetBinding(ToolTipProperty,new System.Windows.Data.Binding("ToolTip"){Source=text});
        AutomationProperties.SetName(button,AutomationProperties.GetName(text));
        button.Click+=(s,e)=>{
            if(TabletActive&&(text==quickButton||text==time))ShowTabletCenter(text==quickButton);
            else Panel(title,button);
        };
        bottomLabels.Add(text,button);
        RegisterBottomInk(button,text==net?bottomWifi:text);
        return button;
    }
    internal bool AtBottom {get;private set;}
    internal event Action BarEdgeChanged;
    readonly StackPanel desktopLeft=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Center};
    internal DesktopShortcutArrows TabletCorners;
    bool tabletRequested,tabletLeaving;
    int tabletRevision;
    Button homeBrand;
    TextBlock tabletDate,tabletStatus;
    void SetTabletHeader(bool enabled){
        tabletBar.Children.Clear();
        homeBrand=null;tabletDate=null;tabletStatus=null;
        if(!enabled)return;
        tabletDate=new TextBlock();tabletStatus=new TextBlock();
        homeBrand=QuickControls.ActionButton("返回普通桌面",ToggleTablet);homeBrand.Background=Brushes.Transparent;homeBrand.BorderThickness=new Thickness(0);
        homeBrand.MinWidth=48;homeBrand.Height=32;homeBrand.Padding=new Thickness(2);HardwareBrand.Show(homeBrand);
        var homeLeft=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Left};
        homeLeft.Children.Add(homeBrand);homeLeft.Children.Add(tabletDate);tabletBar.Children.Add(homeLeft);
        tabletDate.Text=DateTime.Now.ToString("HH:mm   M月d日 ddd",System.Globalization.CultureInfo.GetCultureInfo("zh-CN"));tabletStatus.Text="控制中心   ﹀";
        tabletDate.VerticalAlignment=VerticalAlignment.Center;tabletDate.Margin=new Thickness(8,0,0,0);tabletDate.Foreground=Brushes.White;
        tabletStatus.HorizontalAlignment=HorizontalAlignment.Right;tabletStatus.VerticalAlignment=VerticalAlignment.Center;
        tabletStatus.Foreground=Brushes.White;tabletStatus.Margin=new Thickness(8,0,12,0);tabletBar.Children.Add(tabletStatus);
        if(AtBottom){tabletDate.FontSize=11;tabletDate.TextAlignment=TextAlignment.Center;}
        UpdateClock();
    }
    internal bool TabletActive {get{return tabletRequested;}}
    internal bool CenterOpen {get{return tabletCenter!=null;}}
    internal event Action TabletModeChanged;
    void RequestTablet(bool enabled){
        if(tabletRequested==enabled)return;
        tabletRequested=enabled;SetTabletHeader(enabled);UpdateTabletBar();
        if(TabletModeChanged!=null)TabletModeChanged();
    }
    internal void UpdateTabletBar(){
        if(tablet!=null&&!tablet.Alive){CloseTablet();return;}
        bool home=TabletActive&&!AtBottom;
        bool changed=tabletBar.Visibility!=(home?Visibility.Visible:Visibility.Collapsed);
        tabletBar.Visibility=home?Visibility.Visible:Visibility.Collapsed;
        desktopLeft.Visibility=row.Visibility=home?Visibility.Collapsed:Visibility.Visible;
        bottomFit.Visibility=AtBottom?Visibility.Visible:Visibility.Collapsed;
        Height=AtBottom?44:34;
        if(changed)RefreshBottomMotion();
    }
    internal void SetBarEdge(bool bottom){
        if(AtBottom==bottom)return;
        Dismiss();
        ContextMenu.IsOpen=false;
        if(tabletCenter!=null)tabletCenter.Close();
        AtBottom=bottom;
        if(tablet!=null)tablet.StatusBarAtBottom=bottom;
        var from=bottom?(System.Windows.Controls.Panel)barLayout:bottomTools;
        var to=bottom?(System.Windows.Controls.Panel)bottomTools:barLayout;
        from.Children.Remove(desktopLeft);from.Children.Remove(row);
        foreach(var item in topShortcuts){
            if(bottom)desktopLeft.Children.Remove(item);else desktopLeft.Children.Add(item);
        }
        row.Children.Clear();
        foreach(var pair in bottomLabels){
            pair.Key.Visibility=Visibility.Visible;
            pair.Key.IsHitTestVisible=!bottom;
            if(bottom)pair.Value.Content=pair.Key==net?bottomWifi:pair.Key;else pair.Value.Content=null;
        }
        foreach(var button in new[]{trayButton,powerMenuButton}){
            button.Template=bottom?cellTemplate:glyphTemplate;
            button.Height=bottom?44:Double.NaN;button.Width=bottom?BottomCell:Double.NaN;
            button.VerticalAlignment=bottom?VerticalAlignment.Center:VerticalAlignment.Stretch;
        }
        foreach(var item in bottom?bottomItems:topItems)row.Children.Add(item);
        moreButton.Height=bottom?44:30;
        to.Children.Add(desktopLeft);to.Children.Add(row);
        var frame=(Border)Content;
        frame.CornerRadius=new CornerRadius(bottom?21:0);
        frame.BorderThickness=new Thickness(bottom?1.2:0);
        frame.BorderBrush=bottom?LiquidGlass.RimBrush():null;
        frame.Padding=bottom?new Thickness(5,0,5,0):new Thickness(8,0,10,0);
        tabletBar.Margin=bottom?new Thickness(0):new Thickness(-8,0,-10,0);
        tabletBar.Effect=bottom?TextShadow():null;
        SetBottomInkMode(bottom);
        ConfigureStatusMenu();
        var brand=(Button)desktopLeft.Children[0];
        brand.MaxWidth=bottom?BottomBrandLimit:Double.PositiveInfinity;
        brand.Margin=bottom?new Thickness(0,0,4,0):new Thickness(8,0,10,0);
        foreach(var glyph in new[]{quickButton,bluetooth,audio,(TextBlock)((Border)trayButton.Content).Child,(TextBlock)powerMenuButton.Content})
            glyph.FontSize=bottom?21:15;
        foreach(var label in new[]{time,power,quickButton,bluetooth,audio})
            label.Padding=bottom?new Thickness(2,0,2,0):new Thickness(5,3,5,3);
        time.TextAlignment=bottom?TextAlignment.Center:TextAlignment.Left;
        time.FontSize=bottom?16:13;power.FontSize=bottom?16:13;
        time.FontWeight=power.FontWeight=bottom?FontWeights.Medium:FontWeights.Normal;
        if(tabletDate!=null){
            tabletDate.TextAlignment=bottom?TextAlignment.Center:TextAlignment.Left;
            if(bottom)tabletDate.FontSize=11;else tabletDate.ClearValue(TextBlock.FontSizeProperty);
        }
        trayArrow.BeginAnimation(RotateTransform.AngleProperty,null);
        trayArrow.Angle=bottom?180:0;
        iconNames=null;DrawApps();
        UpdateBottomWidth();UpdateTabletBar();UpdateBarBrush();
        if(BarEdgeChanged!=null)BarEdgeChanged();
    }
    bool PullsIntoScreen(Vector delta){
        double inward=AtBottom?-delta.Y:delta.Y;
        return inward>=26&&inward>=Math.Abs(delta.X);
    }
    TabletSurface tablet;
    Window tabletCenter;
    TabletEdgeWindow homeEdge;
    internal TabletInputKeyboard Keyboard {get;private set;}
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
            homeEdge.Align();homeEdge.LeaveStatusBarClear(this);if(!homeEdge.IsVisible)homeEdge.Show();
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
        try{
            if(!TabletComponent.Authorize(HostWindow))return;
            RequestTablet(true);int request=++tabletRevision;
            if(TabletCorners!=null)await TabletCorners.PauseForTablet();
            if(request!=tabletRevision)return;
            tablet=TabletComponent.Open(TabletLaunch,ShowTabletCenter);tablet.StatusBarAtBottom=AtBottom;
            Keyboard=tablet.CreateKeyboard();
            homeEdge=tablet.CreateEdge(()=>{if(RevealTabletDock!=null)RevealTabletDock();},ReturnTabletHome);
            ReturnTabletHome();
            UpdateTabletBar();}
        catch(Exception error){CloseTablet();RunLog.Error("tablet.desktop",error);MessageBox.Show("无法打开平板桌面。请确认 Windows 桌面资源管理器正在运行。","平板模式");}
    }
    void ShowTabletCenter(bool controls){
        if(tablet==null||!tablet.Alive||tabletLeaving)return;
        Dismiss();closeLauncher();
        if(tabletCenter!=null)tabletCenter.Close();
        var center=tablet.CreateCenter(controls,TabletMessages==null?null:TabletMessages(),this);
        center.Owner=HostWindow;
        tabletCenter=center;center.Closed+=(s,e)=>{if(tabletCenter==center)tabletCenter=null;};
        center.Show();center.Activate();
    }
    static bool DesktopFocused(){
        var name=new System.Text.StringBuilder(80);
        Desktop.GetClassName(Desktop.GetForegroundWindow(),name,name.Capacity);
        return name.ToString()=="Progman"||name.ToString()=="WorkerW";
    }
    readonly Action closeLauncher;
    double menuX;
    void ConfigureStatusMenu(){
        var owner=IsEmbedded?(FrameworkElement)barLayout:this;
        if(AtBottom){
            ContextMenuService.SetPlacementTarget(owner,BarBackdrop);
            ContextMenuService.SetPlacement(owner,PlacementMode.Custom);
            ContextMenu.CustomPopupPlacementCallback=(size,target,offset)=>new[]{
                new CustomPopupPlacement(new Point(menuX,-size.Height-4),PopupPrimaryAxis.Horizontal)};
        }else{
            ContextMenu.CustomPopupPlacementCallback=null;
            owner.ClearValue(ContextMenuService.PlacementTargetProperty);
            owner.ClearValue(ContextMenuService.PlacementProperty);
        }
    }
    void StatusMenuOpening(object sender,ContextMenuEventArgs e){
        Dismiss();
        var surface=BarBackdrop;
        menuX=e.CursorLeft<0?surface.ActualWidth/2:Mouse.GetPosition(surface).X;
    }
    void MoreCommand(string name,Action run){
        var item=new MenuItem{Header=name};
        item.Click+=(s,e)=>run();statusMore.Items.Add(item);
    }
    void OpenStatusMore(){
        Dismiss();
        statusMore.Items.Clear();
        if(!AtBottom&&!topShortcuts[0].IsVisible){
            MoreCommand("应用",openApps);
            MoreCommand("文件",()=>{closeLauncher();Process.Start("explorer.exe");});
        }
        if(!desktopLeft.Children[0].IsVisible)MoreCommand("切换平板桌面",ToggleTablet);
        if(!bottomLabels[quickButton].IsVisible)MoreCommand("控制中心",()=>{if(TabletActive)ShowTabletCenter(true);else Panel("控制中心",moreButton);});
        if(!time.IsVisible)MoreCommand("日历和通知",()=>{if(TabletActive)ShowTabletCenter(false);else Panel("日历",moreButton);});
        if(!trayButton.IsVisible)MoreCommand("所有托盘图标",Overflow);
        if(!appIcons.IsVisible)foreach(var name in buttons.Keys.Take(3)){
            string target=name;MoreCommand(target,()=>{closeLauncher();OpenTrayApp(target,moreButton);});
        }
        if(!powerMenuButton.IsVisible){
            MoreCommand("电池和电源",()=>Panel("电源",moreButton));
            MoreCommand(PowerMenu.Title,()=>Panel(PowerMenu.Title,moreButton));
        }
        var surface=BarBackdrop;
        double x=moreButton.TranslatePoint(new Point(moreButton.ActualWidth/2,0),surface).X;
        statusMore.PlacementTarget=surface;statusMore.Placement=PlacementMode.Custom;
        statusMore.CustomPopupPlacementCallback=(size,target,offset)=>new[]{
            new CustomPopupPlacement(new Point(x-size.Width/2,AtBottom?-size.Height-4:target.Height+4),PopupPrimaryAxis.Horizontal)};
        statusMore.IsOpen=true;
    }
    readonly Action openApps;
    void FitTopBar(double width){
        if(AtBottom||width<=0||moreButton==null)return;
        // Leave the collapsed island and both click targets clear of each
        // other on portrait displays. Hidden actions stay in the More menu.
        double side=Math.Max(34,(width-222)/2-12);
        var brand=(Button)desktopLeft.Children[0];
        bool foldLeft=side<184;
        foreach(var item in topShortcuts)item.Visibility=foldLeft?Visibility.Collapsed:Visibility.Visible;
        brand.Visibility=side<90?Visibility.Collapsed:Visibility.Visible;
        brand.MaxWidth=Math.Max(16,side-(foldLeft?18:116));
        desktopLeft.InvalidateMeasure();
        if(!row.Children.Contains(moreButton))row.Children.Add(moreButton);
        moreButton.Height=30;
        foreach(var item in topItems)item.Visibility=Visibility.Visible;
        moreButton.Visibility=foldLeft?Visibility.Visible:Visibility.Collapsed;
        var infinity=new Size(Double.PositiveInfinity,Double.PositiveInfinity);
        foreach(var group in new UIElement[][]{new UIElement[]{appIcons},new UIElement[]{power,powerMenuButton},
            new UIElement[]{net,bluetooth,audio},new UIElement[]{time},new UIElement[]{trayButton}}){
            row.InvalidateMeasure();
            row.Measure(infinity);
            if(row.DesiredSize.Width<=side)break;
            moreButton.Visibility=Visibility.Visible;
            foreach(var item in group)item.Visibility=Visibility.Collapsed;
        }
        row.InvalidateMeasure();
    }
    public ShellBars(Action openApps,Action closeLauncher,Action openTaskManager,Action openTaskbarSettings){
        this.openApps=openApps;
        ContextMenu=GlassMenu.Create();
        foreach(var action in new[]{Tuple.Create("任务管理器",openTaskManager),Tuple.Create("任务栏设置",openTaskbarSettings)}){
            var cmd=new MenuItem{Header=action.Item1};var run=action.Item2;
            cmd.Click+=(s,e)=>run();ContextMenu.Items.Add(cmd);
        }
        ContextMenuOpening+=(s,e)=>{if(!IsEmbedded)StatusMenuOpening(s,e);};
        barLayout.ContextMenuOpening+=(s,e)=>{if(IsEmbedded)StatusMenuOpening(s,e);};
        this.closeLauncher=closeLauncher;
        PanelGlass.DockTintChanged+=OnDockTintChanged;
        TabletComponent.Disabled+=CloseTablet;
        Closed+=(s,e)=>{TabletComponent.Disabled-=CloseTablet;PanelGlass.DockTintChanged-=OnDockTintChanged;CloseTablet();StopTrayTracking();ReleasePreparation();ClearTrayGlass();};
        SourceInitialized+=(s,e)=>{barHandle=new WindowInteropHelper(this).Handle;HwndSource.FromHwnd(barHandle).AddHook(NoActivateOnClick);};
        Title="Chino Docker design 状态栏";Left=0;Top=0;Width=SystemParameters.PrimaryScreenWidth;Height=34;WindowStyle=WindowStyle.None;AllowsTransparency=true;Background=Brushes.Transparent;ShowInTaskbar=false;Topmost=false;ShowActivated=false;ResizeMode=ResizeMode.NoResize;
        var layout=barLayout;row.HorizontalAlignment=HorizontalAlignment.Right;layout.Children.Add(row);
        bottomFit.Child=bottomTools;bottomFit.Visibility=Visibility.Collapsed;layout.Children.Add(bottomFit);
        var left=desktopLeft;
        var brand=QuickControls.ActionButton("切换平板桌面",ToggleTablet);
        brand.Margin=new Thickness(8,0,10,0);brand.Padding=new Thickness(0);brand.MinWidth=16;brand.Height=32;
        brand.VerticalAlignment=VerticalAlignment.Center;brand.Background=Brushes.Transparent;brand.BorderThickness=new Thickness(0);
        brand.Resources["PanelHover"]=Brushes.Transparent;
        AutomationProperties.SetAutomationId(brand,"HardwareBrand");
        RegisterBottomInk(brand,null);
        left.Children.Add(brand);HardwareBrand.Show(brand,true);
        AutomationProperties.SetHelpText(brand,"点击切换平板桌面与普通桌面");
        foreach(string name in new[]{"应用","文件"}){
            var label=new TextBlock{Text=name,FontSize=13,Foreground=Brushes.White,VerticalAlignment=VerticalAlignment.Center};
            var item=new Border{Child=label,Padding=new Thickness(8,0,10,0),Background=Brushes.Transparent,Cursor=Cursors.Hand};
            item.MouseLeftButtonUp+=(s,e)=>{Dismiss();if(name=="文件"){closeLauncher();Process.Start("explorer.exe");}else openApps();};left.Children.Add(item);
        }
        topShortcuts=left.Children.Cast<UIElement>().Skip(1).ToArray();
        layout.Children.Add(left);
        layout.PreviewMouseLeftButtonDown+=(s,e)=>{if(!left.IsMouseOver && !row.IsMouseOver){if(panel!=null)Frost.Retract(panel);RequestTray(false);}};
        row.Effect=TextShadow();left.Effect=TextShadow();
        var frame=new Border{Background=BarHitSurface,Padding=new Thickness(8,0,10,0),Child=layout};Content=frame;
        var arrow=new TextBlock{Text="\uE70D",FontFamily=new FontFamily("Segoe MDL2 Assets"),FontSize=15,
            Foreground=Brushes.White,RenderTransformOrigin=new Point(.5,.5),RenderTransform=trayArrow};
        // Explorer can consume mouse-up while dismissing its flyout. Toggle on
        // press, and rotate only the glyph so the button stays at a fixed hit area.
        trayButton=new Button{ClickMode=ClickMode.Press,Cursor=Cursors.Hand,ToolTip="所有托盘图标",
            Style=new Style(typeof(Button)),Content=new Border{Background=Brushes.Transparent,Padding=new Thickness(5,3,5,3),Child=arrow},
            Template=new ControlTemplate(typeof(Button)){VisualTree=new FrameworkElementFactory(typeof(ContentPresenter))}};
        AutomationProperties.SetName(trayButton,"所有托盘图标");trayButton.Click+=(s,e)=>Overflow();
        RegisterBottomInk(trayButton,arrow);
        row.Children.Add(trayButton);row.Children.Add(appIcons);
        var powerMenu=powerMenuButton=new Button();
        powerMenu.Style=new Style(typeof(Button));
        powerMenu.Template=new ControlTemplate(typeof(Button)){VisualTree=new FrameworkElementFactory(typeof(ContentPresenter))};
        powerMenu.Content=new TextBlock{Text="\uE7E8",FontFamily=new FontFamily("Segoe MDL2 Assets"),FontSize=15,
            Padding=new Thickness(5,3,5,3),Background=Brushes.Transparent,Foreground=Brushes.White};
        powerMenu.Cursor=Cursors.Hand;powerMenu.ToolTip=PowerMenu.Title;
        AutomationProperties.SetName(powerMenu,PowerMenu.Title);
        RegisterBottomInk(powerMenu,(TextBlock)powerMenu.Content);
        powerMenu.Click+=(s,e)=>Panel(PowerMenu.Title,powerMenu);
        row.Children.Add(powerMenu);
        bottomWifi.Inlines.Add(WifiMark(bottomWifi));
        AddDevice(net,"Wi-Fi");
        bluetooth.Text="\uE702";AddDevice(bluetooth,"蓝牙设备");
        audio.Text="\uE767";AddDevice(audio,"声音输出");
        System.Windows.Automation.AutomationProperties.SetName(power,"电池和电源");System.Windows.Automation.AutomationProperties.SetName(time,"日历和通知");
        Add(power,"电池和电源",()=>Panel("电源",power));Add(time,"日历和通知",()=>Panel("日历",time));
        topItems=row.Children.Cast<UIElement>().ToArray();
        quickButton.Text="\uE9E9";AddGlyph(quickButton,"控制中心",()=>Panel("控制中心",quickButton));
        row.Children.Remove(quickButton);
        bottomDivider=new Border{Width=1,Height=24,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(3,0,3,0),Background=new SolidColorBrush(Color.FromArgb(115,255,255,255))};
        moreButton=new Button{Content=new TextBlock{Text="···",FontSize=16,Foreground=Brushes.White},Style=new Style(typeof(Button)),
            Template=cellTemplate,Height=44,Width=BottomCell,ToolTip="更多状态栏操作",VerticalAlignment=VerticalAlignment.Center,Cursor=Cursors.Hand};
        AutomationProperties.SetName(moreButton,"更多状态栏操作");
        RegisterBottomInk(moreButton,(TextBlock)moreButton.Content);
        moreButton.Click+=(s,e)=>OpenStatusMore();
        bottomItems=new UIElement[]{StatusLabel(quickButton,"控制中心",BottomCell),StatusLabel(time,"日历",BottomClockWidth),bottomDivider,
            trayButton,appIcons,StatusLabel(net,"控制中心",BottomCell),StatusLabel(bluetooth,"控制中心",BottomCell),
            StatusLabel(audio,"控制中心",BottomCell),StatusLabel(power,"电源",BottomPowerWidth),powerMenu,moreButton};
        tabletBar.Margin=new Thickness(-8,0,-10,0);tabletBar.Background=BarHitSurface;tabletBar.Visibility=Visibility.Collapsed;
        tabletBar.HorizontalAlignment=HorizontalAlignment.Stretch;
        layout.Children.Add(tabletBar);
        Stylus.SetIsPressAndHoldEnabled(tabletBar,false);
        Action<Point> tapBar=p=>{
            if(AtBottom){
                var hit=VisualTreeHelper.HitTest(layout,p);
                for(var element=hit==null?null:hit.VisualHit;element!=null&&element!=layout;element=VisualTreeHelper.GetParent(element)){
                    var button=element as Button;
                    if(button!=null){if(button.IsEnabled)button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));return;}
                }
            }else if(new Rect(homeBrand.RenderSize).Contains(layout.TranslatePoint(p,homeBrand))){ToggleTablet();return;}
            ShowTabletCenter(p.X>layout.ActualWidth/2);
        };
        Point? edgePress=null;
        TouchDevice edgeFinger=null;
        int? lastTouch=null;
        bool pulled=false;
        layout.PreviewTouchDown+=(s,e)=>{
            if(!TabletActive)return;
            e.Handled=true;
            if(edgeFinger!=null||!e.TouchDevice.Capture(layout))return;
            pulled=false;lastTouch=e.Timestamp;edgeFinger=e.TouchDevice;edgePress=e.GetTouchPoint(layout).Position;
        };
        Action releaseEdge=()=>{
            var finger=edgeFinger;edgeFinger=null;edgePress=null;
            if(finger!=null&&finger.Captured==layout)finger.Capture(null);
        };
        layout.LostTouchCapture+=(s,e)=>{if(e.TouchDevice==edgeFinger){edgeFinger=null;edgePress=null;}};
        layout.PreviewTouchMove+=(s,e)=>{
            if(!TabletActive)return;
            e.Handled=true;
            if(e.TouchDevice!=edgeFinger||!edgePress.HasValue)return;
            var delta=e.GetTouchPoint(layout).Position-edgePress.Value;
            if(!PullsIntoScreen(delta))return;
            pulled=true;lastTouch=e.Timestamp;
        };
        layout.PreviewTouchUp+=(s,e)=>{
            if(!TabletActive)return;
            e.Handled=true;
            if(e.TouchDevice!=edgeFinger||!edgePress.HasValue)return;
            var p=edgePress.Value;
            var delta=e.GetTouchPoint(layout).Position-p;
            bool tap=delta.Length<14;lastTouch=e.Timestamp;
            releaseEdge();
            if(pulled||PullsIntoScreen(delta))ShowTabletCenter(p.X>layout.ActualWidth/2);
            else if(tap)tapBar(p);
        };
        layout.PreviewMouseLeftButtonDown+=(s,e)=>{
            if(!TabletActive)return;
            if(TouchPromotion.IsPromoted(e,lastTouch)){e.Handled=true;return;}
            if(edgeFinger!=null)return;
            edgePress=e.GetPosition(layout);layout.CaptureMouse();e.Handled=true;
        };
        layout.PreviewMouseMove+=(s,e)=>{
            if(edgeFinger!=null||!edgePress.HasValue||e.LeftButton!=MouseButtonState.Pressed)return;
            var delta=e.GetPosition(layout)-edgePress.Value;
            if(!PullsIntoScreen(delta))return;
            bool right=edgePress.Value.X>layout.ActualWidth/2;edgePress=null;layout.ReleaseMouseCapture();
            ShowTabletCenter(right);e.Handled=true;
        };
        layout.PreviewMouseLeftButtonUp+=(s,e)=>{
            if(!TabletActive)return;
            if(TouchPromotion.IsPromoted(e,lastTouch)){e.Handled=true;return;}
            if(!edgePress.HasValue)return;
            var p=edgePress.Value;edgePress=null;layout.ReleaseMouseCapture();e.Handled=true;
            if((e.GetPosition(layout)-p).Length<14){
                tapBar(p);
            }
        };
        layout.LostMouseCapture+=(s,e)=>{if(edgeFinger==null)edgePress=null;};
        Loaded+=(s,e)=>TrayGlass.Warm(TrayHandle());
        SizeChanged+=(s,e)=>{if(!IsEmbedded&&e.WidthChanged)UpdateBottomWidth();};
        Read();UpdateStatus();InitializeBottomMotion();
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

    internal bool PanelOpen {get{return CenterOpen||panel!=null||UsingNativeTray||ContextMenu.IsOpen||statusMore.IsOpen;}}
    // Alpha zero makes empty parts of a layered HWND transparent to native hit testing.
    static readonly Brush BarHitSurface=new SolidColorBrush(Color.FromArgb(1,0,0,0));
    Color? barColor;
    internal void PaintBar(Color? color){
        if(barColor==color)return;
        barColor=color;UpdateBarBrush();
    }
    void UpdateBarBrush(){
        var frame=(Border)Content;
        if(!AtBottom){frame.Background=barColor.HasValue?(Brush)new SolidColorBrush(barColor.Value):BarHitSurface;return;}
        LiquidGlass.TintBody(bottomGlass,barColor??PanelGlass.DockTint);
        frame.Background=bottomGlass;
    }
    void OnDockTintChanged(Color value){if(AtBottom&&!barColor.HasValue)LiquidGlass.TintBody(bottomGlass,value);}
    internal void Dismiss(){
        statusMore.IsOpen=false;
        if(panel!=null)panel.Close();
        RequestTray(false);
    }
    bool PointerOverBar(){
        var surface=AnchorSurface;
        if(!surface.IsVisible||PresentationSource.FromVisual(surface)==null)return false;
        var p=Forms.Cursor.Position;var point=surface.PointFromScreen(new Point(p.X,p.Y));
        return point.X>=0 && point.X<surface.ActualWidth && point.Y>=0 && point.Y<surface.ActualHeight;
    }
    IntPtr barHandle;
    volatile string livePanelTitle,pressedPanel;
    volatile bool pressedTray;
    internal void RecordPress(IntPtr root){
        if(root!=barHandle&&root!=dockHandle)return;
        pressedPanel=livePanelTitle;pressedTray=wantTray&&(trayBusy||needsTrayRetry||TrayVisible());
    }
    static IEnumerable<IntPtr> TrayWindows(){
        int shell;
        if(Desktop.GetWindowThreadProcessId(Desktop.FindWindow("Shell_TrayWnd",null),out shell)==0)yield break;
        foreach(string cls in trayClasses){
            var w=IntPtr.Zero;
            while((w=Desktop.FindWindowEx(IntPtr.Zero,w,cls,null))!=IntPtr.Zero){
                int pid;
                if(Desktop.GetWindowThreadProcessId(w,out pid)!=0&&pid==shell)yield return w;
            }
        }
    }
    internal static IntPtr TrayHandle(){
        IntPtr hidden=IntPtr.Zero,opening=IntPtr.Zero;
        foreach(var w in TrayWindows()){
            if(!Desktop.IsWindowVisible(w)){
                if(hidden==IntPtr.Zero)hidden=w;
                continue;
            }
            Desktop.Rect r;
            if(Desktop.GetWindowRect(w,out r)&&TrayGlass.ValidSize(
                System.Drawing.Rectangle.FromLTRB(r.Left,r.Top,r.Right,r.Bottom)))return w;
            if(opening==IntPtr.Zero)opening=w;
        }
        return opening!=IntPtr.Zero?opening:hidden;
    }
    static readonly string[] trayClasses={"TopLevelWindowForOverflowXamlIsland","NotifyIconOverflowWindow"};
    static readonly string[] nativeFlyouts={"TopLevelWindowForOverflowXamlIsland","NotifyIconOverflowWindow","ControlCenterWindow"};
    internal static bool NativeFlyoutVisible(System.Drawing.Rectangle screen){
        foreach(string name in nativeFlyouts){
            IntPtr w=IntPtr.Zero;
            while((w=Desktop.FindWindowEx(IntPtr.Zero,w,name,null))!=IntPtr.Zero){
                System.Drawing.Rectangle rect;
                if(!ScreenEdge.ReadTaskbar(w,out rect))continue;
                rect=System.Drawing.Rectangle.Intersect(screen,rect);
                if(rect.Width>2&&rect.Height>2&&ScreenEdge.TaskbarOwnsPoint(w,rect.Left+rect.Width/2,rect.Top+rect.Height/2))return true;
            }
        }
        return false;
    }
    internal bool UsingNativeTray {get{return trayBusy||wantTray;}}
    static bool IsChevron(AutomationElement element){
        if(element==null)return false;
        var v=element.Current;
        return ChevronIdentity(v.AutomationId??"",v.ClassName??"",v.Name??"");
    }
    static bool ChevronIdentity(string id,string cls,string name){
        return id.IndexOf("Chevron",StringComparison.OrdinalIgnoreCase)>=0||
            cls.StartsWith("SystemTray.Chevron",StringComparison.OrdinalIgnoreCase)||
            name.Contains("隐藏的图标")||name.Contains("隐藏图标")||name.Contains("隱藏的圖示")||name.Contains("隱藏圖示")||
            name.IndexOf("hidden icons",StringComparison.OrdinalIgnoreCase)>=0||
            name.IndexOf("system tray overflow",StringComparison.OrdinalIgnoreCase)>=0||name.IndexOf("溢出",StringComparison.Ordinal)>=0;
    }
    static bool InvokeTrayButton(AutomationElement el){
        try{
            if(!IsChevron(el))return false;
            object pattern;
            if(el.TryGetCurrentPattern(InvokePattern.Pattern,out pattern)){if(!TrayVisible())((InvokePattern)pattern).Invoke();return true;}
            if(el.TryGetCurrentPattern(TogglePattern.Pattern,out pattern)){if(!TrayVisible())((TogglePattern)pattern).Toggle();return true;}
            if(el.TryGetCurrentPattern(ExpandCollapsePattern.Pattern,out pattern)){if(!TrayVisible())((ExpandCollapsePattern)pattern).Expand();return true;}
        }catch(ElementNotAvailableException){}catch(InvalidOperationException){}catch(COMException){}
        return false;
    }
    // Explorer may already be dismissing the overflow as our next panel
    // takes focus. A queued chevron click would toggle it back on. Never
    // send Escape to whichever window happens to have focus at that point.
    static bool HideOverflow(IntPtr w){
        if(w==IntPtr.Zero||!Desktop.IsWindowVisible(w))return true;
        int pid,shell;
        var name=new System.Text.StringBuilder(64);
        return Desktop.GetWindowThreadProcessId(Desktop.FindWindow("Shell_TrayWnd",null),out shell)!=0&&
            Desktop.GetWindowThreadProcessId(w,out pid)!=0&&pid==shell&&
            Desktop.GetClassName(w,name,name.Capacity)!=0&&Array.IndexOf(trayClasses,name.ToString())>=0&&
            Desktop.ShowWindowAsync(w,0);
    }
    // A stalled foreground app must not block the direct taskbar query. Use
    // focus only in a fresh, time-limited helper after Win+B, never globally
    // inject Enter into an unrelated window if the user changed focus.
    internal static bool OpenFocusedTray(){
        try{
            if(TrayVisible())return true;
            var bar=Desktop.FindWindow("Shell_TrayWnd",null);int shell;
            if(Desktop.GetWindowThreadProcessId(bar,out shell)==0)return false;
            var active=AutomationElement.FocusedElement;
            if(active==null||active.Current.ProcessId!=shell||!IsChevron(active))return false;
            var ancestor=active;
            for(int i=0;i<32&&ancestor!=null&&new IntPtr(ancestor.Current.NativeWindowHandle)!=bar;i++)
                ancestor=TreeWalker.RawViewWalker.GetParent(ancestor);
            if(ancestor==null||new IntPtr(ancestor.Current.NativeWindowHandle)!=bar)return false;
            if(InvokeTrayButton(active)||TrayVisible())return true;
            if(Desktop.GetForegroundWindow()!=bar||!active.Current.HasKeyboardFocus)return false;
            if(!TrayVisible()&&Desktop.GetForegroundWindow()==bar)MediaKey(0x0D);
            return true;
        }catch(Exception){return false;}
    }
    [DllImport("user32.dll",EntryPoint="SendMessageTimeoutW")]
    static extern IntPtr ClickTrayButton(IntPtr button,uint message,IntPtr wp,IntPtr lp,uint flags,uint timeout,out IntPtr result);
    static bool OpenClassicTray(IntPtr bar){
        var notify=Desktop.FindWindowEx(bar,IntPtr.Zero,"TrayNotifyWnd",null);
        if(notify==IntPtr.Zero)return false;
        var button=Desktop.FindWindowEx(notify,IntPtr.Zero,"Button",null);
        int shell,pid;
        if(button==IntPtr.Zero||Desktop.GetWindowThreadProcessId(bar,out shell)==0||
           Desktop.GetWindowThreadProcessId(button,out pid)==0||pid!=shell||!Desktop.IsWindowEnabled(button))return false;
        try{
            var element=AutomationElement.FromHandle(button);
            if(!IsChevron(element))return false;
            // The classic UIA proxy tries to focus a masked taskbar using
            // simulated keyboard input, which can fail before it clicks.
            // BM_CLICK is confined to Explorer's verified notification button.
            IntPtr result;
            if(!TrayVisible())ClickTrayButton(button,0xF5,IntPtr.Zero,IntPtr.Zero,3,180,out result);
            // A timed-out click can still land. Let the caller wait for the
            // native flyout before deciding whether a fallback is needed.
            return true;
        }catch(ElementNotAvailableException){}catch(InvalidOperationException){}catch(COMException){}
        return false;
    }
    // When the taskbar is hidden (including our region-only fallback),
    // Shell_TrayWnd can expose an empty UIA tree. Its Windows 11 content
    // bridge still exposes the notification area. Never reveal the taskbar
    // just to query it, and never cache this HWND across Explorer restarts.
    static IntPtr TrayContentHost(IntPtr bar){
        if(bar==IntPtr.Zero)return bar;
        int shell,pid;
        var bridge=Desktop.FindWindowEx(bar,IntPtr.Zero,"Windows.UI.Composition.DesktopWindowContentBridge",null);
        if(bridge!=IntPtr.Zero&&Desktop.GetWindowThreadProcessId(bar,out shell)!=0&&
           Desktop.GetWindowThreadProcessId(bridge,out pid)!=0&&pid==shell)return bridge;
        return bar;
    }
    static IEnumerable<AutomationElement> TrayButtons(IntPtr host){
        var root=AutomationElement.FromHandle(host);
        var candidates=root.FindAll(TreeScope.Descendants,new OrCondition(
            new PropertyCondition(AutomationElement.AutomationIdProperty,"SystemTrayIcon"),
            new PropertyCondition(AutomationElement.ClassNameProperty,"SystemTray.ChevronIcon"),
            new PropertyCondition(AutomationElement.AutomationIdProperty,"SystemTray.ChevronButton")));
        foreach(AutomationElement el in candidates)yield return el;
        var nodes=root.FindAll(TreeScope.Descendants,new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Button));
        foreach(AutomationElement el in nodes)yield return el;
    }
    internal static bool SetNativeTray(bool show){
        if(!show)return HideOverflow(TrayHandle());
        try{
            if(TrayVisible())return true;
            var bar=Desktop.FindWindow("Shell_TrayWnd",null);if(bar==IntPtr.Zero)return false;
            if(OpenClassicTray(bar))return true;
            var host=TrayContentHost(bar);
            if(host!=bar)foreach(var el in TrayButtons(host))if(InvokeTrayButton(el))return true;
            foreach(var el in TrayButtons(bar))if(InvokeTrayButton(el))return true;
        }catch(Exception){return false;}
        return false;
    }
    internal static bool TrayVisible(){var w=TrayHandle();return w!=IntPtr.Zero&&Desktop.IsWindowVisible(w);}
    internal void PointerDown(IntPtr root){
        if(root==barHandle||IsEmbedded&&root==dockHandle&&PointerOverBar()||
            printerTile!=null&&root==new WindowInteropHelper(printerTile).Handle||(trayGlass!=null&&root==trayGlass.Handle))return;
        pressedPanel=null;pressedTray=false;
        if(panel!=null && root!=new WindowInteropHelper(panel).Handle)Frost.Retract(panel);
        if(wantTray && root!=TrayHandle())RequestTray(false);
    }
    Point FlyoutEdge(){
        var surface=BarBackdrop;
        return surface.PointToScreen(new Point(surface.ActualWidth-6,AtBottom?-5:surface.ActualHeight+5));
    }
    // Calculate in monitor pixels so WPF panels and the Explorer input window share an anchor.
    internal System.Drawing.Rectangle PopupBounds(FrameworkElement anchor,int width,int height){
        var monitor=Forms.Screen.FromHandle(HostHandle).Bounds;
        var edge=FlyoutEdge();
        double x=edge.X-width,y=edge.Y;
        if(AtBottom){
            var source=anchor??(trayButton.IsVisible?trayButton:moreButton);
            if(source!=null&&source.IsVisible&&source.IsLoaded)
                x=source.PointToScreen(new Point(source.ActualWidth/2,0)).X-width/2.0;
            y-=height;
        }
        int left=Math.Max(monitor.Left,Math.Min((int)Math.Round(x),monitor.Right-width));
        int top=Math.Max(monitor.Top,Math.Min((int)Math.Round(y),monitor.Bottom-height));
        return new System.Drawing.Rectangle(left,top,width,height);
    }
    double PlacePanel(Window win,FrameworkElement anchor){
        var target=PresentationSource.FromVisual(AnchorSurface).CompositionTarget;
        var pixels=target.TransformToDevice.Transform(new Vector(win.Width,win.Height));
        var monitor=Forms.Screen.FromHandle(HostHandle).Bounds;
        double edge=FlyoutEdge().Y;
        double available=Math.Max(1,Math.Floor(AtBottom?edge-monitor.Top:monitor.Bottom-edge));
        double fit=Math.Min(1,Math.Min(monitor.Width/pixels.X,available/pixels.Y));
        win.Width*=fit;win.Height*=fit;
        var bounds=PopupBounds(anchor,(int)Math.Ceiling(pixels.X*fit),(int)Math.Ceiling(pixels.Y*fit));
        var origin=target.TransformFromDevice.Transform(new Point(bounds.Left,bounds.Top));
        win.Left=origin.X;win.Top=origin.Y;
        return fit;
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
            Background=Brushes.Transparent,ShowInTaskbar=false,Topmost=true,ResizeMode=ResizeMode.NoResize,Owner=HostWindow,WindowStartupLocation=WindowStartupLocation.Manual};
        bool powerMenu=title==PowerMenu.Title;
        double fit=1;
        FrameworkElement frame;
        if(powerMenu&&!AtBottom){
            var screen=Forms.Screen.FromHandle(HostHandle).Bounds;
            var toDip=PresentationSource.FromVisual(AnchorSurface).CompositionTarget.TransformFromDevice;
            var origin=toDip.Transform(new Point(screen.Left,screen.Top));
            var size=toDip.Transform(new Vector(screen.Width,screen.Height));
            win.Left=origin.X;win.Top=origin.Y;win.Width=size.X;win.Height=size.Y;
            frame=PowerMenu.Create(PowerMenu.IsPwrHibernateAllowed(),(name,args)=>{
                win.Close();PowerMenu.Run(name,args);
            },win.Close);
        }else if(powerMenu){
            win.Width=560;win.Height=218;
            fit=PlacePanel(win,anchor);
            var surface=Frost.Frame(win,HostWindow,PanelGlass.DockTint,new Thickness(6));
            surface.Child=PowerMenu.CreateCompact(PowerMenu.IsPwrHibernateAllowed(),(name,args)=>{
                win.Close();PowerMenu.Run(name,args);
            },()=>Frost.Retract(win));
            frame=surface;
        }else{
            fit=PlacePanel(win,anchor);
            var appearance=quick?PanelAppearance.Read(GlassPanel.ControlCenter):null;
            var surface=Frost.Frame(win,HostWindow,PanelGlass.DockTint,new Thickness(18),quick,appearance:appearance);
            frame=surface;
            if(quick){
                var first=anchor==bottomLabels[net]?QuickControls.StartPage.Wifi:anchor==bottomLabels[bluetooth]?QuickControls.StartPage.Bluetooth:
                    anchor==bottomLabels[audio]?QuickControls.StartPage.Sound:QuickControls.StartPage.Home;
                var wash=new Border{CornerRadius=new CornerRadius(21),Margin=new Thickness(2),Padding=new Thickness(16),Child=new QuickControls(win,appearance,first)};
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
        if(fit<1){
            frame.Width=win.Width/fit;frame.Height=win.Height/fit;
            frame.LayoutTransform=new ScaleTransform(fit,fit);
        }
        win.Content=new Grid{ClipToBounds=true,Children={frame}};
        panel=win;livePanelTitle=source;
        win.Closed+=(s,e)=>{if(panel==win){panel=null;livePanelTitle=null;}};
        win.Deactivated+=(s,e)=>{if(win.IsVisible && !PointerOverBar())Frost.Retract(win);};
        win.PreviewKeyDown+=(s,e)=>{if(e.Key==Key.Escape){e.Handled=true;Frost.Retract(win);}};
        if(!powerMenu||AtBottom)Frost.Reveal(win,frame,!AtBottom);
        win.Show();win.Activate();
    }
    internal static void MediaKey(byte key){Desktop.keybd_event(key,0,0,UIntPtr.Zero);Desktop.keybd_event(key,0,2,UIntPtr.Zero);}
    void Add(TextBlock label,string tip,Action action){
        label.Background=new SolidColorBrush(Color.FromArgb(1,0,0,0));label.Foreground=Brushes.White;label.FontSize=13;label.Padding=new Thickness(5,3,5,3);label.Cursor=Cursors.Hand;label.ToolTip=tip;label.MouseLeftButtonUp+=(s,e)=>action();row.Children.Add(label);
    }
    void Read(){
        if(reading)return;reading=true;
        System.Threading.Tasks.Task.Run(delegate{
            var found=new Dictionary<string,AutomationElement>();AutomationElement more=null;
            bool complete=false;
            try{
                var taskbar=Desktop.FindWindow("Shell_TrayWnd",null);
                var root=AutomationElement.FromHandle(Desktop.IsWindowVisible(taskbar)?taskbar:TrayContentHost(taskbar));
                var filter=new OrCondition(new PropertyCondition(AutomationElement.ClassNameProperty,"SystemTray.NormalButton"),
                    new PropertyCondition(AutomationElement.AutomationIdProperty,"NotifyItemIcon"));
                var legacy=taskbar==IntPtr.Zero?IntPtr.Zero:Desktop.FindWindowEx(taskbar,IntPtr.Zero,"TrayNotifyWnd",null);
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
            if(AtBottom){
                icon.IsHitTestVisible=false;
                icon.Width=icon.Height=24;label.FontSize=15;
                var hit=new Button{Content=icon,Height=44,Width=BottomCell,Template=cellTemplate,Style=new Style(typeof(Button)),
                    Cursor=Cursors.Hand,ToolTip=name,VerticalAlignment=VerticalAlignment.Center};
                AutomationProperties.SetName(hit,name);
                hit.Click+=(s,e)=>{closeLauncher();Dismiss();OpenTrayApp(target,hit);};appIcons.Children.Add(hit);
            }else{
                icon.MouseLeftButtonUp+=(s,e)=>{closeLauncher();Dismiss();OpenTrayApp(target,icon);};appIcons.Children.Add(icon);
            }
        }
        if(AtBottom)UpdateBottomWidth();else FitTopBar(ActualWidth);
    }
    async void OpenTrayApp(string name,FrameworkElement anchor=null){
        AutomationElement el;if(!buttons.TryGetValue(name,out el))return;
        var before=new HashSet<IntPtr>();Desktop.EnumWindows((w,p)=>{if(Desktop.IsWindowVisible(w))before.Add(w);return true;},IntPtr.Zero);
        Invoke(el);
        var screen=Forms.Screen.FromHandle(HostHandle).Bounds;
        for(int i=0;i<22 && SurfaceVisible;i++){
            await System.Threading.Tasks.Task.Delay(60);
            Desktop.EnumWindows((w,p)=>{
                Desktop.Rect b;if(before.Contains(w)||!Desktop.IsWindowVisible(w)||!Desktop.GetWindowRect(w,out b))return true;
                int width=b.Right-b.Left,height=b.Bottom-b.Top;
                if(width<120||height<70||width>screen.Width*.55||height>screen.Height*.85||b.Bottom<screen.Bottom-screen.Height*.15||b.Right<screen.Right-screen.Width*.3)return true;
                var proc=WindowIdentity.ProcessName(w);if(String.IsNullOrEmpty(proc))return true;
                if(name.IndexOf(proc,StringComparison.OrdinalIgnoreCase)>=0||proc=="ShellExperienceHost"){
                    var dest=PopupBounds(anchor,width,height);
                    Desktop.SetWindowPos(w,IntPtr.Zero,dest.Left,dest.Top,0,0,0x15);
                }
                return true;
            },IntPtr.Zero);
        }
    }
    const string OpeningMask="LumaDock.TrayOpeningMask";
    static IntPtr MaskUnshapedTray(IntPtr w){
        if(w==IntPtr.Zero || Desktop.IsWindowVisible(w))return IntPtr.Zero;
        var empty=CreateRectRgn(0,0,0,0);
        if(empty==IntPtr.Zero)return IntPtr.Zero;
        if(GetWindowRgn(w,empty)==0 && Desktop.SetProp(w,OpeningMask,new IntPtr(1))){
            if(Desktop.SetWindowRgn(w,empty,false)!=0)return w;
            Desktop.RemoveProp(w,OpeningMask);
        }
        DeleteObject(empty);return IntPtr.Zero;
    }
    internal static void UnmaskTray(IntPtr w){
        if(w!=IntPtr.Zero&&Desktop.GetProp(w,OpeningMask)!=IntPtr.Zero&&Desktop.SetWindowRgn(w,IntPtr.Zero,true)!=0)
            Desktop.RemoveProp(w,OpeningMask);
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
        printerTile=new Window{Owner=HostWindow,Title="打印任务",WindowStyle=WindowStyle.None,ResizeMode=ResizeMode.NoResize,
            AllowsTransparency=true,ShowInTaskbar=false,ShowActivated=false,Topmost=true,Background=Brushes.Transparent};
        var scale=PresentationSource.FromVisual(AnchorSurface).CompositionTarget.TransformFromDevice;
        var pos=scale.Transform(new Point(r.Left,AtBottom?r.Top:r.Bottom));printerTile.Left=pos.X;printerTile.Top=AtBottom?pos.Y-40:pos.Y;
        printerTile.Width=42;printerTile.Height=40;
        var surface=Frost.Frame(printerTile,HostWindow,PanelGlass.DockTint,new Thickness(2),appearance:PanelAppearance.Read(GlassPanel.Tray));
        var button=QuickControls.ActionButton("\uE749",()=>{RequestTray(false);OpenTrayApp(name);});
        button.FontFamily=new FontFamily("Segoe MDL2 Assets");button.ToolTip=name;
        AutomationProperties.SetName(button,name);surface.Child=button;printerTile.Content=surface;
        var handle=new WindowInteropHelper(printerTile).EnsureHandle();HwndSource.FromHwnd(handle).AddHook(NoActivateOnClick);printerTile.Show();
    }
    void SetTrayIntent(bool show){
        if(wantTray==show)return;
        wantTray=show;if(!show){StopTrayTracking();ClosePrinterTile();}
        double angle=show!=AtBottom?180:0;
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
        if(!wantTray||trayGlass==null||!trayGlass.Active)return;
        needsTrayRetry=true;
        RunLog.Event("tray.open.retry");
        trayGlass.Retry(()=>RequestTray(true));
    }
    void ReleasePreparation(){
        TrayGlass.Restore(preparingTray);UnmaskTray(preparingTray);preparingTray=IntPtr.Zero;
    }
    void PrepareCurrentTray(bool allowHidden){
        var w=TrayHandle();
        PrepareTray(allowHidden||Desktop.IsWindowVisible(w)?w:IntPtr.Zero);
    }
    void PrepareTray(IntPtr w){
        if(w==preparingTray)return;
        ReleasePreparation();preparingTray=w;
        if(w!=IntPtr.Zero && !TrayGlass.Suppress(w))MaskUnshapedTray(w);
    }
    bool CurrentTrayRequest(int request){return (SurfaceVisible||!wantTray) && request==trayRequest;}
    async Task<bool> InvokeChevron(int request,int attempt){
        // UI Automation can block inside Explorer. Isolate that call so abandoning
        // a request cannot leave a worker waiting to toggle a later tray.
        if(!CurrentTrayRequest(request)||TrayVisible())return true;
        var start=new ProcessStartInfo(typeof(ShellBars).Assembly.Location,attempt==1?"--tray-focus":"--tray-open"){
            UseShellExecute=false,CreateNoWindow=true
        };
        using(var worker=await Task.Run(()=>Process.Start(start))){
            if(worker==null)return false;
            try{
                var clock=Stopwatch.StartNew();
                while(CurrentTrayRequest(request)&&!worker.HasExited&&clock.ElapsedMilliseconds<(attempt==1?700:1250)){
                    PrepareCurrentTray(attempt==0);
                    if(TrayVisible())break;
                    await Task.Delay(12);
                }
                if(!worker.HasExited&&!TrayVisible()&&CurrentTrayRequest(request))RunLog.Event("tray.open.timeout","attempt="+attempt);
                return TrayVisible()||!worker.HasExited||worker.ExitCode==0;
            }finally{
                try{if(!worker.HasExited)worker.Kill();}catch(InvalidOperationException){}
            }
        }
    }
    IntPtr trackedTray;
    bool trackedClassic;
    System.Windows.Threading.DispatcherTimer trayPositionTimer;
    internal static bool IsClassicTray(IntPtr handle){
        var name=new System.Text.StringBuilder(64);
        return Desktop.GetClassName(handle,name,name.Capacity)>0&&name.ToString()=="NotifyIconOverflowWindow";
    }
    void StopTrayTracking(){
        if(trayPositionTimer!=null)trayPositionTimer.Stop();
        trackedTray=IntPtr.Zero;
    }
    void TrackTray(IntPtr w){
        trackedTray=w;trackedClassic=IsClassicTray(w);
        if(trayPositionTimer==null){
            trayPositionTimer=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromMilliseconds(80)};
            trayPositionTimer.Tick+=(s,e)=>PositionTray();
        }
        trayPositionTimer.Start();
        PositionTray();
    }
    void PositionTray(){
        Desktop.Rect rect;
        if(!wantTray||!SurfaceVisible||trackedTray==IntPtr.Zero){
            StopTrayTracking();return;
        }
        if(!Desktop.IsWindowVisible(trackedTray)||!Desktop.GetWindowRect(trackedTray,out rect)){
            StopTrayTracking();
            // Explorer may replace its XAML island without closing the flyout.
            if(!trayBusy&&TrayVisible()){ClearTrayGlass();RequestTray(true);}
            return;
        }
        // XAML overflow can add rows or snap back to its taskbar edge after
        // the first visible frame. Follow its real dimensions in both modes.
        if(!TrayGlass.ValidSize(System.Drawing.Rectangle.FromLTRB(rect.Left,rect.Top,rect.Right,rect.Bottom)))return;
        var dest=TrayGlass.Destination(this,rect.Right-rect.Left,rect.Bottom-rect.Top);
        if(rect.Left!=dest.Left||rect.Top!=dest.Top)
            Desktop.SetWindowPos(trackedTray,IntPtr.Zero,dest.Left,dest.Top,0,0,trackedClassic?0x4415u:0x4015u);
        if(trayGlass!=null)trayGlass.UpdateBounds(trackedTray,dest);
        if(printerTile!=null){
            var pos=PresentationSource.FromVisual(AnchorSurface).CompositionTarget.TransformFromDevice.Transform(
                new Point(dest.Left,AtBottom?dest.Top:dest.Bottom));
            printerTile.Left=pos.X;printerTile.Top=AtBottom?pos.Y-40:pos.Y;
        }
    }
    async Task<bool> PresentTray(int request){
        var clock=Stopwatch.StartNew();
        while(CurrentTrayRequest(request)){
            // A short-lived or zero-sized HWND can precede the real flyout.
            // Re-resolve it while waiting rather than attaching to the first one.
            PrepareCurrentTray(false);
            var w=preparingTray;Desktop.Rect r;
            if(w!=IntPtr.Zero&&Desktop.GetWindowRect(w,out r)&&
               TrayGlass.ValidSize(System.Drawing.Rectangle.FromLTRB(r.Left,r.Top,r.Right,r.Bottom))){
                var glass=trayGlass;
                var dest=glass.Destination(r.Right-r.Left,r.Bottom-r.Top);
                TrackTray(w);
                if(!TrayGlass.Suppress(w)){ReleasePreparation();glass.UseNative();return true;}
                UnmaskTray(w);preparingTray=IntPtr.Zero;
                glass.Start(w,dest);UpdatePrinterTile();
                return true;
            }
            if(clock.ElapsedMilliseconds>=350)break;
            await Task.Delay(16);
        }
        if(CurrentTrayRequest(request)){
            HideOverflow(preparingTray);
            ReleasePreparation();
        }
        return false;
    }
    async Task CloseTray(int request,bool interrupted){
        // Keep the input surface transparent until Explorer acknowledges the
        // hide. If an open was in flight, its UIA call can land after cancellation.
        var clock=Stopwatch.StartNew();
        long quietUntil=interrupted?400:60;
        while(CurrentTrayRequest(request)){
            var w=TrayHandle();
            if(w!=IntPtr.Zero&&Desktop.IsWindowVisible(w)){
                PrepareTray(w);
                HideOverflow(w);
                quietUntil=Math.Max(quietUntil,clock.ElapsedMilliseconds+60);
            }else if(clock.ElapsedMilliseconds>=quietUntil)break;
            // Fail open if Explorer is unresponsive. Never leave an invisible
            // hit target on the desktop or keep a timer running indefinitely.
            if(clock.ElapsedMilliseconds>=900)break;
            await Task.Delay(20);
        }
        if(CurrentTrayRequest(request))RetireTrayGlass();
    }
    async Task OpenTray(int request){
        await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);

        // First use the accessible overflow button directly. Win+B wakes
        // Explorer's whole taskbar; reserve it for an unavailable chevron.
        CheckEdgeMask();
        for(int attempt=0;attempt<3&&CurrentTrayRequest(request);attempt++){
            // A hidden overflow with an empty region can fail to initialize.
            // On retries let Explorer create it normally before suppressing it.
            if(attempt>0)ReleasePreparation();
            PrepareCurrentTray(attempt==0);
            if(attempt==1&&!TrayVisible()&&Desktop.FindWindow("Shell_TrayWnd",null)!=IntPtr.Zero){
                CheckEdgeMask();
                Shortcut(0x5B,0x42);
                for(int i=0;i<8&&CurrentTrayRequest(request)&&!TrayVisible();i++){
                    await Task.Delay(20);CheckEdgeMask();
                }
            }
            if(!await InvokeChevron(request,attempt))continue;
            CheckEdgeMask();
            var clock=Stopwatch.StartNew();
            while(CurrentTrayRequest(request)&&!TrayVisible()&&clock.ElapsedMilliseconds<350){
                CheckEdgeMask();
                PrepareCurrentTray(attempt==0);
                await Task.Delay(25);
            }
            if(CurrentTrayRequest(request)&&TrayVisible()&&await PresentTray(request))return;
        }
        if(CurrentTrayRequest(request))OfferTrayRetry();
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
            bool interruptedOpen=false;
            do{
                request=trayRequest;
                bool opening=wantTray;
                try{
                    if(opening)await OpenTray(request);
                    else await CloseTray(request,interruptedOpen);
                }
                catch(System.ComponentModel.Win32Exception){if(wantTray)OfferTrayRetry();else ClearTrayGlass();}
                finally{
                    // Transfer the mask only if another pass will consume it.
                    interruptedOpen=opening&&request!=trayRequest;
                    if(request==trayRequest||(!SurfaceVisible&&wantTray))ReleasePreparation();
                }
            }while((SurfaceVisible||!wantTray)&&request!=trayRequest);
        }finally{
            trayBusy=false;
            bool keep=wantTray&&SurfaceVisible&&(needsTrayRetry||TrayVisible());
            SetTrayIntent(keep);
            // Explorer may dismiss the flyout between Invoke and Start, before
            // the glass timer can observe it. Do not strand the preview HWND.
            if(!keep&&trayGlass!=null&&trayGlass.Active)ClearTrayGlass();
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
        if(wantTray && !trayBusy && !needsTrayRetry && !TrayVisible()){SetTrayIntent(false);ClearTrayGlass();}
        if(needsTrayRetry&&trayGlass!=null&&trayGlass.Ready)needsTrayRetry=false;
        if(needsTrayRetry&&!trayBusy&&TrayVisible()&&trayGlass!=null&&!trayGlass.Attached){
            Desktop.Rect rect;
            if(Desktop.GetWindowRect(TrayHandle(),out rect)&&TrayGlass.ValidSize(
                System.Drawing.Rectangle.FromLTRB(rect.Left,rect.Top,rect.Right,rect.Bottom)))RequestTray(true);
        }
        if(++ticks%15==0)Read();
        var p=Forms.SystemInformation.PowerStatus;power.Text=p.BatteryLifePercent>=0&&p.BatteryLifePercent<=1?String.Format("▰ {0:0}%",p.BatteryLifePercent*100):"电源";
        if(ticks%3==1 && !checkingDevices)RefreshDevices();
        if(ticks%8==1 && !readingRadio)RefreshBluetooth();
        UpdateClock();
    }
    void UpdateClock(){
        var now=DateTime.Now;
        var invariant=System.Globalization.CultureInfo.InvariantCulture;
        if(AtBottom&&IsEmbedded){
            // Keep the same calendar target and full date. A separate, smaller
            // line leaves room for both the divider and the neighboring controls.
            string minute=now.ToString("HH:mm",invariant),date=now.ToString("yyyy/MM/dd",invariant);
            if(mergedTime==null){
                // Before the first measure WPF may defer syncing inline edits
                // back to Text. Seed the same value for readers of plain text.
                time.Text=minute+"\n"+date;
                time.Inlines.Clear();
                time.Inlines.Add(mergedTime=new System.Windows.Documents.Run{FontSize=16,FontWeight=FontWeights.SemiBold});
                time.Inlines.Add(new System.Windows.Documents.LineBreak());
                time.Inlines.Add(mergedDate=new System.Windows.Documents.Run{FontSize=12,FontWeight=FontWeights.Medium});
                time.LineStackingStrategy=LineStackingStrategy.BlockLineHeight;
                time.LineHeight=18;
            }
            if(mergedTime.Text!=minute)mergedTime.Text=minute;
            if(mergedDate.Text!=date)mergedDate.Text=date;
        }else{
            if(mergedTime!=null){
                mergedTime=mergedDate=null;
                time.Inlines.Clear();
                time.ClearValue(TextBlock.LineHeightProperty);
                time.ClearValue(TextBlock.LineStackingStrategyProperty);
            }
            time.Text=now.ToString(AtBottom?"HH:mm\nyyyy/MM/dd":"HH:mm",invariant);
        }
        if(tabletDate==null)return;
        tabletDate.Text=now.ToString(AtBottom?"HH:mm\nM月d日":"HH:mm   M月d日 ddd",System.Globalization.CultureInfo.GetCultureInfo("zh-CN"));
        tabletStatus.Text=AtBottom&&IsEmbedded&&dockHost.ActualWidth<220?"▴":(AtBottom?"控制中心   ▴   ":"控制中心   ﹀   ")+power.Text;
    }
    async void RefreshBluetooth(){
        readingRadio=true;
        string status="蓝牙状态不可用";
        try{
            var radios=await Desktop.Result<IReadOnlyList<Windows.Devices.Radios.Radio>>(Windows.Devices.Radios.Radio.GetRadiosAsync());
            var radio=radios.FirstOrDefault(r=>r.Kind==Windows.Devices.Radios.RadioKind.Bluetooth);
            if(radio!=null){
                bool enabled=radio.State==Windows.Devices.Radios.RadioState.On;
                bluetoothOn=enabled;UpdateBluetoothOpacity();
                status=enabled?"蓝牙已开启":"蓝牙已关闭";
                bluetooth.ToolTip=status+" · 打开控制中心";
            }else status="未检测到蓝牙适配器";
        }catch(Exception){bluetooth.ToolTip="蓝牙设备 · 控制中心";}
        finally{bottomLabels[bluetooth].ToolTip=status+" · 查看蓝牙设备";readingRadio=false;}
    }
    static System.Windows.Documents.InlineUIContainer WifiMark(TextBlock inkSource=null){
        var arcs=new System.Windows.Shapes.Path{
            Data=Geometry.Parse("M1,5 Q8,-0.5 15,5 M3.4,8 Q8,4 12.6,8 M5.8,11 Q8,9.1 10.2,11 M8,13.5 L8.1,13.5"),
            Stroke=Brushes.White,StrokeThickness=1.7,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,
            Width=inkSource==null?17:22,Height=inkSource==null?16:21,Stretch=inkSource==null?Stretch.None:Stretch.Uniform,IsHitTestVisible=false};
        if(inkSource!=null)arcs.SetBinding(System.Windows.Shapes.Shape.StrokeProperty,
            new System.Windows.Data.Binding("Foreground"){Source=inkSource});
        return new System.Windows.Documents.InlineUIContainer(arcs){BaselineAlignment=BaselineAlignment.Center};
    }
    async void RefreshDevices(){
        checkingDevices=true;
        try{
            var state=await System.Threading.Tasks.Task.Run(()=>{
            string network="\uE774",connection="Wi-Fi 状态不可用";
            bool wireless=false;
            try{
                var profile=NetworkInformation.GetInternetConnectionProfile();
                var level=profile==null?NetworkConnectivityLevel.None:profile.GetNetworkConnectivityLevel();
                bool online=level==NetworkConnectivityLevel.InternetAccess;
                wireless=level!=NetworkConnectivityLevel.None&&profile.IsWlanConnectionProfile;
                network=online?(profile.IsWlanConnectionProfile?"\uE701":"\uE839"):"\uE774";
                if(wireless)connection=online?"Wi-Fi 已连接":"Wi-Fi 已连接，互联网访问受限";
                else if(level==NetworkConnectivityLevel.None)connection="当前未连接网络";
                else if(profile.IsWwanConnectionProfile)connection="当前使用移动网络";
                else if(profile.NetworkAdapter!=null&&profile.NetworkAdapter.IanaInterfaceType==6)connection="当前使用以太网";
                else connection="当前使用其他网络连接";
            }catch(Exception){}
            return Tuple.Create(network,wireless,connection,AudioStatus.Glyph());
            });
            if(networkGlyph!=state.Item1){
                networkGlyph=state.Item1;net.Inlines.Clear();
                if(networkGlyph=="\uE701")net.Inlines.Add(WifiMark());else net.Text=networkGlyph;
            }
            bottomWifi.Opacity=state.Item2?1:BottomInactiveOpacity;
            bottomWifi.ToolTip=state.Item3+" · 查看 Wi-Fi 网络";
            audio.Text=state.Item4;
        }finally{checkingDevices=false;}
    }
}
