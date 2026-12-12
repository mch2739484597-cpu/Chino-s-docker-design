using System.Collections.Generic;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Effects;

internal sealed partial class ShellBars {
    // Keep disconnected radios distinguishable without losing their fine strokes on glass.
    const double BottomInactiveOpacity=.90;
    readonly List<Button> bottomInkTargets=new List<Button>();
    static readonly DropShadowEffect darkGlyphHalo=GlyphHalo(Colors.White);
    static readonly DropShadowEffect lightGlyphHalo=GlyphHalo(Colors.Black);
    bool bluetoothOn=true;

    // Independent of button effects and hit testing. This soft strip attenuates
    // lettering from the app behind the clock without tinting the app tiles.
    readonly LinearGradientBrush mergedGlass=new LinearGradientBrush {
        StartPoint=new System.Windows.Point(0,.5),EndPoint=new System.Windows.Point(1,.5)
    };
    Border mergedSurface;
    void SetMergedSurface(bool enabled){
        if(mergedSurface!=null)barLayout.Children.Remove(mergedSurface);
        mergedSurface=null;
        mergedGlass.GradientStops.Clear();
        bottomDivider.Background=Brushes.White;
        bottomDivider.Opacity=enabled?.32:115/255.0;
        if(!enabled)return;
        // Keep the initial white labels readable until the first successful read.
        mergedGlass.GradientStops.Add(new GradientStop(Color.FromArgb(198,32,36,47),0));
        var fade=new LinearGradientBrush{StartPoint=new System.Windows.Point(),EndPoint=new System.Windows.Point(0,1)};
        fade.GradientStops.Add(new GradientStop(Colors.Transparent,0));
        fade.GradientStops.Add(new GradientStop(Colors.White,.14));
        fade.GradientStops.Add(new GradientStop(Colors.White,.86));
        fade.GradientStops.Add(new GradientStop(Colors.Transparent,1));
        fade.Freeze();
        mergedSurface=new Border{Height=44,Margin=new System.Windows.Thickness(-4,0,-4,0),
            CornerRadius=new System.Windows.CornerRadius(16),VerticalAlignment=System.Windows.VerticalAlignment.Center,
            IsHitTestVisible=false,OpacityMask=fade,Background=mergedGlass};
        barLayout.Children.Insert(0,mergedSurface);
    }

    internal void ApplyMergedInk(Button[] buttons,BottomStatusContrast.MergedTone[] tones){
        if(!AtBottom||!IsEmbedded||mergedSurface==null||mergedSurface.ActualWidth<=0)return;
        var stops=mergedGlass.GradientStops;
        // Keep each swatch nearly flat below its glyph. Interpolate only in
        // the clear gap between adjacent controls, including on split screens.
        if(stops.Count!=buttons.Length*2){
            stops.Clear();
            for(int i=0;i<buttons.Length*2;i++)stops.Add(new GradientStop());
        }
        for(int i=0;i<buttons.Length;i++){
            var button=buttons[i];
            ApplyBottomInk(button,tones[i].Dark);
            if(button==bottomLabels[time])bottomDivider.Background=button.Foreground;
            var c=tones[i].Surface;
            var color=Color.FromArgb(c.A,c.R,c.G,c.B);
            for(int j=0;j<2;j++){
                var stop=stops[2*i+j];
                double x=button.ActualWidth*(j==0?.04:.96);
                double offset=button.TranslatePoint(new System.Windows.Point(x,0),mergedSurface).X/mergedSurface.ActualWidth;
                if(stop.Offset!=offset)stop.Offset=offset;
                if(stop.Color!=color)stop.Color=color;
            }
        }
    }

    static DropShadowEffect GlyphHalo(Color color){
        var halo=new DropShadowEffect{Color=color,ShadowDepth=0,BlurRadius=2.5,Opacity=.95};
        halo.Freeze();
        return halo;
    }

    void RegisterBottomInk(Button button,TextBlock label){
        button.Foreground=Brushes.White;
        if(label!=null)label.SetBinding(TextBlock.ForegroundProperty,new Binding("Foreground"){Source=button});
        bottomInkTargets.Add(button);
    }

    internal IEnumerable<Button> BottomInkButtons(){
        if(!AtBottom)yield break;
        foreach(var button in bottomInkTargets)
            if(button.IsVisible)yield return button;
    }

    internal void ApplyBottomInk(Button button,bool darkInk){
        if(!AtBottom)return;
        var brush=darkInk?Brushes.Black:Brushes.White;
        var halo=darkInk?darkGlyphHalo:lightGlyphHalo;
        if(button.Foreground!=brush)button.Foreground=brush;
        if(button.Effect!=halo)button.Effect=halo;
    }

    void SetBottomInkMode(bool bottom){
        // The top bar uses one shadow for each group. On the Dock, each glyph needs
        // its own halo because neighboring buttons can sit over different windows.
        desktopLeft.Effect=bottom?null:TextShadow();
        row.Effect=bottom?null:TextShadow();
        foreach(var button in bottomInkTargets){
            if(bottom)ApplyBottomInk(button,false);
            else{button.Foreground=Brushes.White;button.Effect=null;}
        }
        UpdateBluetoothOpacity();
    }

    void UpdateBluetoothOpacity(){
        bluetooth.Opacity=bluetoothOn?1:(AtBottom?BottomInactiveOpacity:.55);
    }
}
