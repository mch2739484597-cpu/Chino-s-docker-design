using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using Microsoft.Win32;

internal sealed class TabletKeyboardButton : Window {
    [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr hwnd,int index,int value);
    const string PositionKey=@"HKEY_CURRENT_USER\Software\LumaDock\Tablet";
    const double Inset=6;
    enum Edge { Left, Right, Top }
    const int AnchorSteps=10001;
    Edge edge=Edge.Right;
    double along=.4;
    readonly Button key;
    readonly Action toggle;
    TouchDevice finger;
    int? lastTouch;
    bool pressed,dragged;
    Point down,windowStart,snapStart;
    Vector direction;
    Point previous;
    readonly Stopwatch snap=new Stopwatch();
    System.Drawing.Rectangle lastPane;

    internal TabletKeyboardButton(Action toggle){
        this.toggle=toggle;
        Title="平板悬浮键盘";Width=58;Height=48;WindowStyle=WindowStyle.None;ResizeMode=ResizeMode.NoResize;
        WindowStartupLocation=WindowStartupLocation.Manual;ShowActivated=false;Focusable=false;
        Topmost=true;ShowInTaskbar=false;AllowsTransparency=true;Background=Brushes.Transparent;
        key=new Button{Focusable=false,ToolTip="轻点显示或收起键盘，拖动可贴边",Content=GlassKey()};
        key.Template=new ControlTemplate(typeof(Button)){VisualTree=new FrameworkElementFactory(typeof(ContentPresenter))};
        AutomationProperties.SetName(key,"显示或收起触摸键盘");AutomationProperties.SetAutomationId(key,"TabletKeyboardToggle");
        Content=key;
        Stylus.SetIsPressAndHoldEnabled(key,false);Stylus.SetIsFlicksEnabled(key,false);
        key.Click+=(s,e)=>toggle(); // Accessibility Invoke
        key.PreviewTouchDown+=(s,e)=>{
            e.Handled=true;lastTouch=e.Timestamp;
            if(pressed||!e.TouchDevice.Capture(key))return;
            finger=e.TouchDevice;Begin(ScreenPosition(e.GetTouchPoint(this).Position));
        };
        key.PreviewTouchMove+=(s,e)=>{
            e.Handled=true;lastTouch=e.Timestamp;
            if(e.TouchDevice==finger)Move(ScreenPosition(e.GetTouchPoint(this).Position));
        };
        key.PreviewTouchUp+=(s,e)=>{
            e.Handled=true;lastTouch=e.Timestamp;
            if(e.TouchDevice!=finger)return;
            Move(ScreenPosition(e.GetTouchPoint(this).Position));finger=null;e.TouchDevice.Capture(null);Finish(true);
        };
        key.LostTouchCapture+=(s,e)=>{if(e.TouchDevice==finger){finger=null;Finish(false);}};
        key.PreviewMouseLeftButtonDown+=(s,e)=>{
            e.Handled=true;
            if(pressed||TabletDesktop.PromotedTouch(e,lastTouch)||!key.CaptureMouse())return;
            Begin(ScreenPosition(e.GetPosition(this)));
        };
        key.PreviewMouseMove+=(s,e)=>{
            if(pressed&&finger==null&&key.IsMouseCaptured)Move(ScreenPosition(e.GetPosition(this)));
        };
        key.PreviewMouseLeftButtonUp+=(s,e)=>{
            e.Handled=true;
            if(!pressed||finger!=null||!key.IsMouseCaptured)return;
            Move(ScreenPosition(e.GetPosition(this)));Finish(true);key.ReleaseMouseCapture();
        };
        key.LostMouseCapture+=(s,e)=>{if(finger==null)Finish(false);};
        SourceInitialized+=(s,e)=>{
            var hwnd=new WindowInteropHelper(this).Handle;
            SetWindowLong(hwnd,-20,Desktop.GetWindowLong(hwnd,-20)|0x08000000|0x80);
            HwndSource.FromHwnd(hwnd).AddHook(ShellBars.NoActivateOnClick);
        };
        Closed+=(s,e)=>StopSnap();
        var saved=Registry.GetValue(PositionKey,"KeyboardAnchor",-1);
        if(saved is int && (int)saved>=0 && (int)saved<4*AnchorSteps){
            int savedEdge=(int)saved/AnchorSteps;
            along=((int)saved%AnchorSteps)/10000.0;
            if(savedEdge==3){
                // Older builds stored horizontal positions along the bottom edge.
                edge=along<.5?Edge.Left:Edge.Right;
                along=.9;
                SaveAnchor();
            }else edge=(Edge)savedEdge;
        }
        Fit(System.Drawing.Rectangle.Empty);
    }
    static Grid GlassKey(){
        var lens=new Grid{Background=Brushes.Transparent};
        var plate=new Border{Margin=new Thickness(2),CornerRadius=new CornerRadius(20),
            Background=LiquidGlass.BodyBrush(),BorderBrush=LiquidGlass.RimBrush(),BorderThickness=new Thickness(1.1)};
        lens.Children.Add(plate);
        var bevel=new LinearGradientBrush{StartPoint=new Point(0,0),EndPoint=new Point(.6,1)};
        bevel.GradientStops.Add(new GradientStop(Color.FromArgb(95,255,255,255),0));
        bevel.GradientStops.Add(new GradientStop(Color.FromArgb(30,186,209,237),.28));
        bevel.GradientStops.Add(new GradientStop(Color.FromArgb(65,24,41,68),.67));
        bevel.GradientStops.Add(new GradientStop(Color.FromArgb(55,197,221,249),1));
        plate.Child=new Border{CornerRadius=new CornerRadius(19),Background=bevel};
        var glyph=new Grid{Width=25,Height=17,Effect=new DropShadowEffect{BlurRadius=3,ShadowDepth=1,Opacity=.85}};
        glyph.Children.Add(new Border{CornerRadius=new CornerRadius(3.5),BorderBrush=Brushes.White,BorderThickness=new Thickness(1.55)});
        glyph.Children.Add(new KeyCaps());
        lens.Children.Add(glyph);
        return lens;
    }
    sealed class KeyCaps : FrameworkElement {
        protected override void OnRender(DrawingContext drawing){
            for(int row=0;row<2;row++)
                for(int col=0;col<5;col++)
                    drawing.DrawRoundedRectangle(Brushes.White,null,new Rect(4+col*3.8,4+row*3.4,2,1.7),.6,.6);
            drawing.DrawRoundedRectangle(Brushes.White,null,new Rect(7,11,11,1.7),.8,.8);
        }
    }
    Point ScreenPosition(Point local){
        return PresentationSource.FromVisual(this).CompositionTarget.TransformFromDevice.Transform(PointToScreen(local));
    }
    void Begin(Point point){
        StopSnap();pressed=true;dragged=false;direction=new Vector();
        previous=down=point;windowStart=new Point(Left,Top);
    }
    void Move(Point point){
        var delta=point-down;
        if(!dragged&&delta.Length<6)return;
        dragged=true;
        if((point-previous).Length>=2){direction=point-previous;previous=point;}
        Place(windowStart+delta);
    }
    Rect Limits(){
        var area=SystemParameters.WorkArea;
        var pane=PaneBounds();
        if(!pane.IsEmpty&&pane.Left<=area.Left+Inset&&pane.Right>=area.Right-Inset&&pane.Bottom>=area.Bottom-Inset)
            area.Height=Math.Max(0,Math.Min(area.Bottom,pane.Top)-area.Top);
        return new Rect(area.Left+Inset,area.Top+Inset,Math.Max(0,area.Width-Width-2*Inset),Math.Max(0,area.Height-Height-2*Inset));
    }
    Rect PaneBounds(){
        var source=PresentationSource.FromVisual(this);
        if(lastPane.IsEmpty||source==null)return Rect.Empty;
        return Rect.Transform(new Rect(lastPane.Left,lastPane.Top,lastPane.Width,lastPane.Height),source.CompositionTarget.TransformFromDevice);
    }
    void Place(Point p){
        var range=Limits();
        double x=Math.Max(range.Left,Math.Min(range.Right,p.X)), y=Math.Max(range.Top,Math.Min(range.Bottom,p.Y));
        var box=PaneBounds();
        if(box.IntersectsWith(new Rect(x,y,Width,Height)))y=Math.Max(range.Top,box.Top-Height-Inset);
        if(Left!=x)Left=x;if(Top!=y)Top=y;
    }
    Point Anchor(){
        var r=Limits();
        if(edge==Edge.Left||edge==Edge.Right)return new Point(edge==Edge.Left?r.Left:r.Right,r.Top+along*r.Height);
        return new Point(r.Left+along*r.Width,r.Top);
    }
    void SaveAnchor(){
        Registry.SetValue(PositionKey,"KeyboardAnchor",(int)edge*AnchorSteps+(int)Math.Round(along*10000));
    }
    void Finish(bool released){
        if(!pressed)return;
        pressed=false;
        if(dragged){
            var r=Limits();
            // Project a short distance in the final direction, so either edge is reachable near a corner.
            var lead=direction;
            if(lead.Length>0){lead.Normalize();lead*=24;}
            var p=new Point(Left,Top)+lead;
            double left=p.X-r.Left,right=r.Right-p.X;
            edge=p.Y-r.Top<Math.Min(left,right)?Edge.Top:(left<=right?Edge.Left:Edge.Right);
            along=edge==Edge.Left||edge==Edge.Right?(Top-r.Top)/Math.Max(1,r.Height):(Left-r.Left)/Math.Max(1,r.Width);
            along=Math.Max(0,Math.Min(1,along));
            SaveAnchor();
        }
        snapStart=new Point(Left,Top);
        if(DockSettings.AnimationsEnabled&&(Anchor()-snapStart).Length>1){
            snap.Restart();CompositionTarget.Rendering+=SnapFrame;
        }else Place(Anchor());
        if(released&&!dragged)toggle();
    }
    void SnapFrame(object sender,EventArgs args){
        var t=Math.Min(1,snap.Elapsed.TotalMilliseconds/180);
        Place(snapStart+(Anchor()-snapStart)*(1-Math.Pow(1-t,3)));
        if(t>=1)StopSnap();
    }
    void StopSnap(){snap.Reset();CompositionTarget.Rendering-=SnapFrame;}
    internal void Fit(System.Drawing.Rectangle pane){
        lastPane=pane;
        if(!pressed&&!snap.IsRunning)Place(Anchor());
    }
}
