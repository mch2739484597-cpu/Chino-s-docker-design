using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;

internal static class TabletHold {
    internal static void Attach(Button button,Action details){
        var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(520)};
        bool pending=false;
        Point origin=new Point();int pressedAt=0;
        TouchDevice touch=null;
        int? lastTouch=null;
        Action cancel=()=>{pending=false;timer.Stop();};
        Action<Point,int> begin=(p,time)=>{origin=p;pressedAt=time;pending=true;timer.Start();};
        Action<Point> move=p=>{if((p-origin).Length>12)cancel();};
        Action<Point,int> end=(p,time)=>{
            move(p);bool tap=pending;cancel();
            if(tap&&unchecked(time-pressedAt)>=520)details();
            else if(tap)button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent,button));
        };
        timer.Tick+=(s,e)=>{cancel();details();};
        Stylus.SetIsPressAndHoldEnabled(button,false);
        button.PreviewTouchDown+=(s,e)=>{
            e.Handled=true;lastTouch=e.Timestamp;
            if(touch!=null||!e.TouchDevice.Capture(button))return;
            touch=e.TouchDevice;begin(e.GetTouchPoint(button).Position,e.Timestamp);
        };
        button.PreviewTouchMove+=(s,e)=>{e.Handled=true;if(e.TouchDevice==touch)move(e.GetTouchPoint(button).Position);};
        button.PreviewTouchUp+=(s,e)=>{
            e.Handled=true;lastTouch=e.Timestamp;if(e.TouchDevice!=touch)return;
            touch=null;end(e.GetTouchPoint(button).Position,e.Timestamp);e.TouchDevice.Capture(null);
        };
        button.LostTouchCapture+=(s,e)=>{if(e.TouchDevice==touch){touch=null;cancel();}};
        button.PreviewMouseLeftButtonDown+=(s,e)=>{
            e.Handled=true;if(TabletDesktop.PromotedTouch(e,lastTouch)||touch!=null)return;
            if(button.CaptureMouse())begin(e.GetPosition(button),e.Timestamp);
        };
        button.PreviewMouseMove+=(s,e)=>{if(button.IsMouseCaptured)move(e.GetPosition(button));};
        button.PreviewMouseLeftButtonUp+=(s,e)=>{
            e.Handled=true;if(!button.IsMouseCaptured)return;
            end(e.GetPosition(button),e.Timestamp);button.ReleaseMouseCapture();
        };
        button.LostMouseCapture+=(s,e)=>cancel();
        button.Unloaded+=(s,e)=>cancel();
        button.PreviewKeyDown+=(s,e)=>{if(e.Key==Key.Apps){e.Handled=true;details();}};
    }
}
