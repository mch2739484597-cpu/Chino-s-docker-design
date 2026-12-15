using System;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Screen=System.Windows.Forms.Screen;

// All placement calculations here use device independent units, including
// negative screen origins. The view and test fixtures share these rules.
internal static class ShelfLayout {
    internal static Rect Fit(Rect area,Size desired,Point preferred,double padding){
        double space=Math.Max(0,Math.Min(padding,(Math.Min(area.Width,area.Height)-1)/2));
        double width=Math.Min(desired.Width,Math.Max(1,area.Width-2*space));
        double height=Math.Min(desired.Height,Math.Max(1,area.Height-2*space));
        return new Rect(Math.Max(area.Left+space,Math.Min(preferred.X,area.Right-space-width)),
            Math.Max(area.Top+space,Math.Min(preferred.Y,area.Bottom-space-height)),width,height);
    }
    internal static Rect Launcher(Rect area,double shelfBottom){
        double width=Math.Min(710,Math.Max(1,area.Width-30));
        double height=Math.Min(510,Math.Max(1,area.Height-40));
        double above=Math.Min(area.Bottom,shelfBottom-70);
        if(above-area.Top>=326)height=Math.Min(height,above-area.Top-14);
        return Fit(area,new Size(width,height),new Point(area.Left+(area.Width-width)/2,above-height-8),5);
    }
    internal static Rect Preview(Rect area,Point anchor,Size desired){
        return Fit(area,desired,new Point(anchor.X-desired.Width/2,anchor.Y-desired.Height-8),4);
    }
    internal static double IslandScale(double width,double height){
        return Math.Min(1,Math.Min(Math.Max(1,width)/440,Math.Max(1,height-6)/394));
    }
    // A detached page has a fixed design canvas. Settings and the music
    // wizard already scroll vertically, so keep their text at full size
    // unless the monitor is too narrow.
    internal static void FitDialog(Window host,FrameworkElement body,Size normal,bool scroll){
        bool pending=false;
        Action resize=()=>{
            pending=false;
            if(!host.IsLoaded||host.WindowState!=WindowState.Normal)return;
            var handle=new WindowInteropHelper(host).Handle;
            if(handle==IntPtr.Zero)return;
            var work=Screen.FromHandle(handle).WorkingArea;
            var dpi=VisualTreeHelper.GetDpi(host);
            var area=new Rect(work.Left/dpi.DpiScaleX,work.Top/dpi.DpiScaleY,work.Width/dpi.DpiScaleX,work.Height/dpi.DpiScaleY);
            var position=new Point(host.Left,host.Top);
            if(double.IsNaN(position.X)||double.IsNaN(position.Y))return;
            FitDialogIn(host,body,normal,scroll,area,position);
        };
        Action request=()=>{
            if(!pending){pending=true;host.Dispatcher.BeginInvoke(resize,DispatcherPriority.Loaded);}
        };
        host.Loaded+=(s,e)=>resize();
        host.StateChanged+=(s,e)=>request();
        host.SourceInitialized+=(s,e)=>{
            var source=HwndSource.FromHwnd(new WindowInteropHelper(host).Handle);
            source.AddHook(delegate(IntPtr h,int msg,IntPtr wp,IntPtr lp,ref bool handled){
                if(msg==0x7e||msg==0x2e0||msg==0x232||msg==0x1a&&wp.ToInt64()==47)request();
                return IntPtr.Zero;
            });
        };
    }
    internal static void FitDialogIn(Window host,FrameworkElement body,Size normal,bool scroll,Rect area,Point position){
        bool auto=host.SizeToContent==SizeToContent.Height;
        if(auto){
            host.MaxHeight=Math.Max(1,area.Height-8);
            normal.Height=Math.Min(host.MaxHeight,Math.Max(1,host.ActualHeight));
        }
        var box=Fit(area,normal,position,4);
        host.Width=box.Width;
        if(!auto)host.Height=box.Height;
        double scale=Math.Min(1,Math.Max(1,box.Width-18)/Math.Max(1,normal.Width-18));
        if(!scroll)scale=Math.Min(scale,Math.Max(1,box.Height-42)/Math.Max(1,normal.Height-42));
        body.LayoutTransform=scale<1?new ScaleTransform(scale,scale):Transform.Identity;
        host.Left=box.Left;host.Top=box.Top;
    }
    internal static int VisibleCount(double width,int capacity,bool merged){
        int limit=Math.Max(2,(int)((width-90)/44));
        return merged?limit:Math.Min(capacity,limit);
    }
}
