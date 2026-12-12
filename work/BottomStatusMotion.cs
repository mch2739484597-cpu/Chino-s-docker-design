using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

internal sealed partial class ShellBars {
    sealed class StatusHover {
        internal readonly Button Button;
        internal readonly ScaleTransform Scale=new ScaleTransform(1,1);
        internal ContentPresenter Face;
        internal double Velocity;

        internal StatusHover(Button button){Button=button;}

        internal void Reset(){
            if(Face!=null&&Face.RenderTransform==Scale){
                Face.ClearValue(RenderTransformProperty);
                Face.ClearValue(RenderTransformOriginProperty);
                Face.ClearValue(IsHitTestVisibleProperty);
            }
            Face=null;Velocity=0;Scale.ScaleX=Scale.ScaleY=1;
        }
        internal bool Attach(){
            if(Face!=null&&Face.TemplatedParent==Button&&Button.IsAncestorOf(Face))return true;
            Reset();
            Button.ApplyTemplate();
            // Both the glass button and the status cell put a presenter inside a transparent rim.
            DependencyObject child=Button;
            while(VisualTreeHelper.GetChildrenCount(child)>0){
                child=VisualTreeHelper.GetChild(child,0);
                Face=child as ContentPresenter;
                if(Face==null)continue;
                Face.IsHitTestVisible=false;
                Face.RenderTransformOrigin=new Point(.5,1.25);
                Face.RenderTransform=Scale;
                return true;
            }
            return false;
        }
    }

    readonly List<StatusHover> bottomMotion=new List<StatusHover>();
    readonly Stopwatch bottomMotionClock=new Stopwatch();
    bool bottomMotionReady,bottomMotionRunning;

    void InitializeBottomMotion(){
        bottomMotionReady=true;
        barLayout.AddHandler(Mouse.MouseMoveEvent,new MouseEventHandler((s,e)=>StartBottomMotion()),true);
        barLayout.MouseLeave+=(s,e)=>StartBottomMotion();
        barLayout.IsVisibleChanged+=(s,e)=>RefreshBottomMotion();
        Closed+=(s,e)=>{bottomMotionReady=false;RefreshBottomMotion();};
        RefreshBottomMotion();
    }
    internal void RefreshBottomMotion(){
        if(!bottomMotionReady||!AtBottom||!barLayout.IsVisible){
            StopBottomMotion();
            foreach(var item in bottomMotion)item.Reset();
            bottomMotion.Clear();
            return;
        }
        var buttons=BottomMotionItems().OfType<Button>().Distinct().ToList();
        for(int i=bottomMotion.Count-1;i>=0;i--){
            if(buttons.Remove(bottomMotion[i].Button))continue;
            bottomMotion[i].Reset();bottomMotion.RemoveAt(i);
        }
        foreach(var button in buttons)bottomMotion.Add(new StatusHover(button));
        if(barLayout.IsMouseOver||bottomMotion.Any(item=>item.Scale.ScaleX!=1))StartBottomMotion();
    }
    void StartBottomMotion(){
        if(bottomMotionRunning||!AtBottom||bottomMotion.Count==0)return;
        bottomMotionRunning=true;bottomMotionClock.Restart();
        CompositionTarget.Rendering+=RenderBottomMotion;
    }
    void StopBottomMotion(){
        if(!bottomMotionRunning)return;
        CompositionTarget.Rendering-=RenderBottomMotion;
        bottomMotionClock.Stop();bottomMotionRunning=false;
    }
    void RenderBottomMotion(object sender,EventArgs args){
        double elapsed=bottomMotionClock.Elapsed.TotalSeconds;bottomMotionClock.Restart();
        Point? pointer=barLayout.IsMouseOver?(Point?)Mouse.GetPosition(barLayout):null;
        if(!StepBottomMotion(pointer,elapsed))StopBottomMotion();
    }
    internal bool StepBottomMotion(Point? pointer,double elapsed){
        bool enabled=AtBottom&&DockSettings.AnimationsEnabled;
        bool moving=false;
        elapsed=Math.Max(.001,Math.Min(.055,elapsed));
        foreach(var item in bottomMotion){
            var button=item.Button;
            if(!enabled||!button.IsVisible){
                item.Reset();continue;
            }
            if(!item.Attach())continue;
            double target=1;
            if(pointer.HasValue&&button.ActualWidth>0){
                var local=barLayout.TranslatePoint(pointer.Value,button);
                if(local.Y>=0&&local.Y<=button.ActualHeight){
                    double distance=(local.X-button.ActualWidth/2)/Math.Max(30,button.ActualWidth*.8);
                    // A two-line clock needs more room than a glyph. Keep adjacent controls legible.
                    double room=Math.Min(.56,12/Math.Max(1,item.Face.ActualWidth));
                    if(IsEmbedded&&button==bottomLabels[time]){
                        // Reserve five DIP on either side, including at maximum zoom.
                        room=Math.Min(.10,Math.Max(0,(button.ActualWidth-10)/Math.Max(1,item.Face.ActualWidth)-1));
                    }
                    target+=Math.Min(room,Dock.HoverMagnification(distance));
                }
            }
            double scale=Dock.Spring(item.Scale.ScaleX,target,ref item.Velocity,elapsed);
            item.Scale.ScaleX=item.Scale.ScaleY=scale;
            moving|=scale!=target;
        }
        return moving;
    }
}
