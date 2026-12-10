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
