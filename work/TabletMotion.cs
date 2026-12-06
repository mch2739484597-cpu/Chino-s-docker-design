using System;
using System.Windows;
using System.Windows.Media.Animation;

internal static class TabletMotion {
    // Keep the presentation position as the base until the new clock starts.
    // Otherwise an interrupted swipe can briefly display its destination.
    internal static void Move(IAnimatable target,DependencyProperty property,double from,double to,double ms,Action finished=null){
        var value=(DependencyObject)target;
        target.BeginAnimation(property,null);
        if(!DockSettings.AnimationsEnabled||Math.Abs(to-from)<.001){
            value.SetValue(property,to);if(finished!=null)finished();return;
        }
        value.SetValue(property,from);
        var animation=new DoubleAnimation(from,to,TimeSpan.FromMilliseconds(ms)){
            EasingFunction=new CubicEase{EasingMode=EasingMode.EaseOut},FillBehavior=FillBehavior.HoldEnd};
        animation.Completed+=(s,e)=>{
            value.SetValue(property,to);target.BeginAnimation(property,null);
            if(finished!=null)finished();
        };
        target.AnimateAtDisplayRate(property,animation);
    }
}
