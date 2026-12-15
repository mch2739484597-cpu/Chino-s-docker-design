using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Drawing=System.Drawing;
using Screen=System.Windows.Forms.Screen;

// One controller owns shell hooks, window discovery, audio, island and settings.
// Additional screens create only the shelf UI. Never move the primary window.
internal sealed partial class Dock {
    readonly Dock primaryHost;
    Dock Controller {get{return primaryHost??this;}}
    readonly Dictionary<string,Dock> secondaryShelves=new Dictionary<string,Dock>(StringComparer.OrdinalIgnoreCase);
    DisplaySpace display;
    IntPtr displayBar;
    int slideGeneration;
    bool pendingDisplayRefresh;

    Dock(Dock host,DisplaySpace monitor){
        primaryHost=host;features=host.features;display=monitor;
        BuildShelf();
        Title="Chino Docker design 副屏 Dock";
        dockHidden=true;edgeSlide.Y=Height+8;
        var start=SecondaryArea();
        Width=1;Left=start.Left;Top=start.Top;
        new WindowInteropHelper(this).EnsureHandle();
        if(host.lastTint.HasValue)LiquidGlass.TintBody((LinearGradientBrush)shelf.Background,host.lastTint.Value);
        hoverPreview=new DockPreview(this,h=>host.windowEvents==null?null:host.windowEvents.Frame(h),
            h=>host.FocusWindow(h),host.CloseAppWindow);
        Closing+=(s,e)=>{
            closing=true;slideGeneration++;
            ReflowShelf();
            if(ContextMenu!=null)ContextMenu.IsOpen=false;
            StopAnimation();
        };
    }
    IntPtr DisplayChanged(IntPtr hwnd,int message,IntPtr wp,IntPtr lp,ref bool handled){
        if((message==0x7e||message==0x2e0||message==0x1a&&wp.ToInt64()==47)&&!closing&&!pendingDisplayRefresh){
            pendingDisplayRefresh=true;
            Dispatcher.BeginInvoke(new Action(()=>{
                pendingDisplayRefresh=false;
                if(closing)return;
                // A display can disappear while a flyout is keeping the
                // regular inventory refresh paused. Retire its UI immediately.
                if(menuOpen||refreshing)SyncDisplays();
                UpdateDock();
            }),System.Windows.Threading.DispatcherPriority.Background);
        }
        return IntPtr.Zero;
    }
    void SyncDisplays(){
        if(closing)return;
        var monitors=DisplaySpace.Read();
        if(lastLayout==null||lastLayout.Length!=monitors.Length||
            monitors.Any(m=>!lastLayout.Any(m.SameLayout))){
            lastLayout=monitors;
            shortcutArrows.DisplayChanged();
        }
        ApplyDisplays(monitors);
    }
    DisplaySpace[] lastLayout;
    void ApplyDisplays(DisplaySpace[] monitors){
        var main=monitors.FirstOrDefault(m=>m.Primary);
        if(main==null)return;
        if(!main.SameLayout(display)){
            if(display!=null)ReflowShelf();
            display=main;
        }
        if(!Enabled(DockFeature.Dock)||Enabled(DockFeature.PrimaryOnly)){
            CloseSecondaryShelves();return;
        }
        if(monitors.Length==1&&secondaryShelves.Count==0)return;
        foreach(var pair in secondaryShelves.ToArray()){
            if(monitors.Any(m=>!m.Primary&&String.Equals(m.DeviceName,pair.Key,StringComparison.OrdinalIgnoreCase)))continue;
            secondaryShelves.Remove(pair.Key);pair.Value.Close();
        }
        foreach(var monitor in monitors){
            if(monitor.Primary||monitor.Bounds.Width<=0||monitor.Bounds.Height<=0)continue;
            Dock other;
            if(!secondaryShelves.TryGetValue(monitor.DeviceName,out other)){
                other=new Dock(this,monitor);
                secondaryShelves.Add(monitor.DeviceName,other);
            }
            if(!monitor.SameLayout(other.display)){
                other.display=monitor;
                other.ReflowShelf();
            }
            other.displayBar=IntPtr.Zero;
            if(Enabled(DockFeature.ShowNativeTaskbar)){
                IntPtr h=IntPtr.Zero;
                while((h=Desktop.FindWindowEx(IntPtr.Zero,h,"Shell_SecondaryTrayWnd",null))!=IntPtr.Zero)
                    if(Screen.FromHandle(h).DeviceName==monitor.DeviceName){other.displayBar=h;break;}
            }
            if(other.IsVisible)VirtualDesktop.Follow(other);
        }
    }
    void ReflowShelf(){
        signature=null;
        if(hoverPreview!=null)hoverPreview.Dismiss();
        var host=Controller;
        if(host.launcher!=null&&host.launcher.Owner==this)host.CloseLauncher();
        if(host.activeDockMenu!=null)host.activeDockMenu.IsOpen=false;
        resetShelfWidth=true;
    }
    void CloseSecondaryShelves(){
        foreach(var other in secondaryShelves.Values)other.Close();
        secondaryShelves.Clear();
    }
    void SuspendSecondaryShelves(){
        foreach(var other in secondaryShelves.Values)other.SlideSecondary(true);
    }
    bool SecondaryPress(IntPtr root){
        bool inside=false;
        foreach(var other in secondaryShelves.Values){
            if(other.hoverPreview.Owns(root))inside=true;
            else other.hoverPreview.Dismiss();
            if(new WindowInteropHelper(other).Handle==root)inside=true;
        }
        return inside;
    }
    Dock ShelfForWindow(IntPtr h){
        Dock other;
        if(secondaryShelves.Count!=0&&h!=IntPtr.Zero&&secondaryShelves.TryGetValue(Screen.FromHandle(h).DeviceName,out other)
            &&other.IsVisible&&!other.dockHidden)return other;
        return this;
    }
    Dock ShelfAt(Drawing.Point origin){
        foreach(var shelf in secondaryShelves.Values){
            if(!shelf.IsVisible||shelf.dockHidden)continue;
            Desktop.Rect r;
            if(Desktop.GetWindowRect(new WindowInteropHelper(shelf).Handle,out r)&&origin.X>=r.Left&&
               origin.X<r.Right&&origin.Y>=r.Top&&origin.Y<r.Bottom)return shelf;
        }
        return this;
    }
    Rect SecondaryArea(){
        var dpi=VisualTreeHelper.GetDpi(this);
        var area=display.Bounds;
        return new Rect(area.Left/dpi.DpiScaleX,area.Top/dpi.DpiScaleY,area.Width/dpi.DpiScaleX,area.Height/dpi.DpiScaleY);
    }
    Rect ShelfWorkArea(){
        if(primaryHost==null)return SystemParameters.WorkArea;
        var dpi=VisualTreeHelper.GetDpi(this);
        var area=display.WorkingArea;
        return new Rect(area.Left/dpi.DpiScaleX,area.Top/dpi.DpiScaleY,area.Width/dpi.DpiScaleX,area.Height/dpi.DpiScaleY);
    }
    void PositionSecondary(){
        var screen=display.Bounds;
        int bottom=screen.Bottom;
        if(displayBar!=IntPtr.Zero)
            bottom=ScreenEdge.VisibleNativeBottom(displayBar,screen,display.WorkingArea.Bottom);
        double top=bottom/VisualTreeHelper.GetDpi(this).DpiScaleY-Height-4;
        if(Top!=top)Top=top;
    }
    void UpdateSecondary(List<Entry> entries){
        if(closing||pressedTile!=null||menuOpen)return;
        var area=SecondaryArea();
        // Hidden shelves are not shown until a complete, correctly sized row exists.
        RenderEntries(entries.Select(e=>e.Copy()).ToList(),area,DockCapacity(area.Width));
        PositionSecondary();
    }
    void TrackSecondary(Drawing.Point pointer,IntPtr foreground){
        if(closing||tiles.Count==0)return;
        var host=primaryHost;
        var status=host.status;
        bool edge=display.AtBottom(pointer);
        bool pinned=Enabled(DockFeature.SecondaryAlways);
        if(dockHidden&&!pinned&&!edge&&DateTime.UtcNow>=keepDockUntil)return;
        bool blocked=host.overview!=null||status!=null&&(status.CenterOpen||status.Keyboard!=null&&status.Keyboard.Visible);
        if(!blocked&&foreground!=IntPtr.Zero&&Screen.FromHandle(foreground).DeviceName==display.DeviceName&&
            FullscreenSession.NativePresentation(foreground))blocked=true;
        if(blocked){hoverPreview.Dismiss();SlideSecondary(true);return;}
        if(edge||IsMouseOver||pressedTile!=null||hoverPreview.Open||menuOpen&&IsVisible||
           host.launcher!=null&&host.launcher.Owner==this)keepDockUntil=DateTime.UtcNow.AddMilliseconds(450);
        bool hide=!pinned&&DateTime.UtcNow>=keepDockUntil;
        if(!hide)PositionSecondary();
        SlideSecondary(hide);
        if(hide)return;
        if(edge&&!atBottomEdge){RaiseOverlay(this);ShellBars.CheckEdgeMask();}
        atBottomEdge=edge;
        if(menuOpen||host.launcher!=null||Mouse.Captured!=null&&!hoverPreview.HasCapture)hoverPreview.Dismiss();
        else{
            var over=windowTiles.Values.FirstOrDefault(v=>v.IsMouseOver) as TileSlot;
            hoverPreview.Tick(over,over==null?DockPreview.NoItems:over.Item.Members,over==null?null:over.PreviewIcon);
        }
    }
    void SlideSecondary(bool hide){
        if(hide==dockHidden)return;
        dockHidden=hide;
        int generation=++slideGeneration;
        if(hide){hoverPreview.Dismiss();atBottomEdge=false;}
        else{
            if(!IsVisible){Show();UpdateLayout();}
            RaiseOverlay(this);
        }
        var animation=new DoubleAnimation(edgeSlide.Y,hide?Height+8:0,
            TimeSpan.FromMilliseconds(DockSettings.AnimationsEnabled?210:0)){EasingFunction=new CubicEase{EasingMode=EasingMode.EaseInOut}};
        if(hide)animation.Completed+=(s,e)=>{
            if(generation==slideGeneration&&dockHidden&&!closing){StopAnimation();Hide();}
        };
        edgeSlide.AnimateAtDisplayRate(TranslateTransform.YProperty,animation);
    }
}
