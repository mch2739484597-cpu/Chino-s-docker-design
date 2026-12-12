using System;
using System.Windows;
using System.Windows.Media;

// Windows composites the translucent body over the current scene. The rim contains only light and shade.
internal static class LiquidGlass {
    internal const double BodyOpacity=.115;
    internal static LinearGradientBrush BodyBrush(){
        var brush=new LinearGradientBrush{StartPoint=new System.Windows.Point(0,0),EndPoint=new System.Windows.Point(.12,1)};
        brush.GradientStops.Add(new GradientStop(System.Windows.Media.Color.FromArgb(35,233,239,253),0));
        brush.GradientStops.Add(new GradientStop(System.Windows.Media.Color.FromArgb(21,142,153,175),.2));
        brush.GradientStops.Add(new GradientStop(System.Windows.Media.Color.FromArgb(25,96,103,128),.78));
        brush.GradientStops.Add(new GradientStop(System.Windows.Media.Color.FromArgb(44,198,210,228),1));
        return brush;
    }
    internal static void TintBody(LinearGradientBrush brush,System.Windows.Media.Color tint){
        var stops=brush.GradientStops;
        stops[0].Color=WallpaperTint.Mix(tint,Colors.White,.40,stops[0].Color.A);
        stops[1].Color=WallpaperTint.Mix(tint,Colors.White,.20,stops[1].Color.A);
        stops[2].Color=WallpaperTint.Mix(tint,Colors.Black,.44,stops[2].Color.A);
        stops[3].Color=WallpaperTint.Mix(tint,Colors.White,.40,stops[3].Color.A);
    }
    internal static LinearGradientBrush RimBrush(){
        return new LinearGradientBrush(System.Windows.Media.Color.FromArgb(233,255,255,255),System.Windows.Media.Color.FromArgb(157,173,181,200),75);
    }
    internal static Brush RimLightBrush(double width,double height){
        if(width<2||height<2)return Brushes.Transparent;
        var bounds=new Rect(0,0,width,height);
        double radius=Math.Min(30,Math.Min(width,height)*.5);
        double bevel=Math.Min(4,radius*.30);
        var light=new LinearGradientBrush{StartPoint=new Point(.12,0),EndPoint=new Point(.84,1)};
        light.GradientStops.Add(new GradientStop(Color.FromArgb(93,255,255,255),0));
        light.GradientStops.Add(new GradientStop(Color.FromArgb(17,219,233,255),.38));
        light.GradientStops.Add(new GradientStop(Color.FromArgb(30,55,67,94),.71));
        light.GradientStops.Add(new GradientStop(Color.FromArgb(64,224,237,255),1));
        var drawing=new DrawingGroup();
        using(var dc=drawing.Open()){
            DrawRimBand(dc,light,bounds,radius,0,bevel*.43);
            DrawRimBand(dc,new LinearGradientBrush(Color.FromArgb(24,255,255,255),
                Color.FromArgb(27,55,64,82),90),bounds,radius,bevel*.43,bevel);
        }
        var result=new DrawingBrush(drawing){ViewboxUnits=BrushMappingMode.Absolute,Viewbox=bounds,Stretch=Stretch.Fill};
        result.Freeze();
        return result;
    }
    static void DrawRimBand(DrawingContext dc,Brush light,Rect bounds,double radius,double outerInset,double innerInset){
        Rect outer=bounds,inner=bounds;
        outer.Inflate(-outerInset,-outerInset);
        inner.Inflate(-innerInset,-innerInset);
        var band=new GeometryGroup{FillRule=FillRule.EvenOdd};
        band.Children.Add(new RectangleGeometry(outer,radius-outerInset,radius-outerInset));
        band.Children.Add(new RectangleGeometry(inner,radius-innerInset,radius-innerInset));
        dc.DrawGeometry(light,null,band);
    }
}
