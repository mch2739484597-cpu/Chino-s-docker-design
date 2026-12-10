using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Animation;
using Drawing=System.Drawing;

internal static class Frost {
    internal static Border Frame(Window window,Window owner,Color tint,Thickness padding,bool frosted=true,double radius=23,bool dockMaterial=false,PanelAppearance appearance=null){
        return new Border{Padding=padding,Background=PanelGlass.Surface(window,owner,tint,frosted,false,radius,dockMaterial,appearance)};
    }
    internal static void Reveal(Window window,FrameworkElement frame,bool down){
        if(!DockSettings.AnimationsEnabled)return;
        var zoom=new ScaleTransform();
        var shift=new TranslateTransform();
        var transforms=new TransformGroup();transforms.Children.Add(zoom);transforms.Children.Add(shift);
        frame.RenderTransformOrigin=new Point(down?.85:.5,down?0:1);
        frame.RenderTransform=transforms;frame.Opacity=0;
        RoutedEventHandler start=null;
        start=(s,e)=>{
            frame.Loaded-=start;
            var duration=TimeSpan.FromMilliseconds(down?265:420);
            var ease=new CubicEase{EasingMode=EasingMode.EaseOut};
            double initial=down?.975:.948;
            zoom.AnimateAtDisplayRate(ScaleTransform.ScaleXProperty,new DoubleAnimation(initial,1,duration){EasingFunction=ease});
            zoom.AnimateAtDisplayRate(ScaleTransform.ScaleYProperty,new DoubleAnimation(initial,1,duration){EasingFunction=ease});
            shift.AnimateAtDisplayRate(TranslateTransform.YProperty,new DoubleAnimation(down?-10:22,0,duration){EasingFunction=ease});
            frame.AnimateAtDisplayRate(UIElement.OpacityProperty,new DoubleAnimation(0,1,duration){EasingFunction=new QuadraticEase{EasingMode=EasingMode.EaseOut}});
        };
        if(frame.IsLoaded)start(frame,null);else frame.Loaded+=start;
    }
    internal static void Retract(Window window){
        if(!window.IsHitTestVisible)return;
        var grid=window.Content as Grid;
        var frame=grid==null?window.Content as FrameworkElement:grid.Children[0] as FrameworkElement;
        var group=frame==null?null:frame.RenderTransform as TransformGroup;
        if(group==null||!DockSettings.AnimationsEnabled){window.Close();return;}
        var zoom=(ScaleTransform)group.Children[0];var shift=(TranslateTransform)group.Children[1];
        var duration=TimeSpan.FromMilliseconds(grid==null?205:185);
        var ease=new QuadraticEase{EasingMode=EasingMode.EaseInOut};
        var fade=new DoubleAnimation(frame.Opacity,0,duration){EasingFunction=ease};
        fade.Completed+=(s,e)=>{if(window.IsVisible)window.Close();};
        window.IsHitTestVisible=false;
        zoom.AnimateAtDisplayRate(ScaleTransform.ScaleXProperty,new DoubleAnimation(zoom.ScaleX,.96,duration){EasingFunction=ease});
        zoom.AnimateAtDisplayRate(ScaleTransform.ScaleYProperty,new DoubleAnimation(zoom.ScaleY,.96,duration){EasingFunction=ease});
        shift.AnimateAtDisplayRate(TranslateTransform.YProperty,new DoubleAnimation(shift.Y,frame.RenderTransformOrigin.Y==1?16:-9,duration){EasingFunction=ease});
        frame.AnimateAtDisplayRate(UIElement.OpacityProperty,fade);
    }
}
