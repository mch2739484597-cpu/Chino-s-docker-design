using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using Drawing=System.Drawing;
using Forms=System.Windows.Forms;

internal sealed partial class Dock {
    DateTime nextContrastCheck;
    IntPtr contrastForeground;
    bool checkingContrast,contrastEmbedded;

    static System.Collections.Generic.IEnumerable<System.Windows.Controls.Button> VisibleInkButtons(ShellBars bar){
        return bar.BottomInkButtons().Where(b=>b.ActualWidth>0&&PresentationSource.FromVisual(b)!=null);
    }

    async void UpdateBottomContrast(IntPtr foreground){
        var bar=status;
        if(closing||bar==null||!bar.AtBottom||checkingContrast)return;
        var now=DateTime.UtcNow;
        bool merged=bar.IsEmbedded;
        if(merged&&dockHidden){
            // Prime the first reveal immediately, without sampling a hidden Dock.
            nextContrastCheck=DateTime.MinValue;
            return;
        }
        if(merged==contrastEmbedded&&foreground==contrastForeground&&now<nextContrastCheck)return;
        // During a reveal the status glyphs slide through the resting sample
        // rows. Prime once at the start and wait until the glass is in place.
        if(merged&&edgeSlide.Y>1&&nextContrastCheck!=DateTime.MinValue)return;
        var monitor=Forms.Screen.PrimaryScreen;
        var area=RestingStatusArea(bar);
        if(area.IsEmpty)return;
        var buttons=VisibleInkButtons(bar).ToArray();
        if(buttons.Length==0)return;
        checkingContrast=true;
        nextContrastCheck=now.AddMilliseconds(merged?90:barHidden?700:350);
        contrastForeground=foreground;
        contrastEmbedded=merged;
        try{
            if(merged){
                var cells=buttons.Select(b=>Drawing.Rectangle.FromLTRB(
                    (int)Math.Round(b.PointToScreen(new Point()).X),area.Top,
                    (int)Math.Round(b.PointToScreen(new Point(b.ActualWidth,0)).X),area.Bottom)).ToArray();
                var previous=buttons.Select(b=>b.Foreground==Brushes.Black).ToArray();
                var screen=monitor.Bounds;
                var tones=await Task.Run(()=>BottomStatusContrast.SampleMerged(cells,area,screen,previous));
                if(tones==null||closing||status!=bar||!bar.AtBottom||!bar.IsEmbedded||dockHidden||
                    lastApplication!=foreground||RestingShelfBounds()!=area||!buttons.SequenceEqual(VisibleInkButtons(bar)))return;
                bar.ApplyMergedInk(buttons,tones);
                return;
            }
            var centers=buttons.Select(button=>{
                var point=button.PointToScreen(new Point(button.ActualWidth/2,button.ActualHeight/2));
                return new Drawing.Point((int)Math.Round(point.X),area.Top+area.Height/2);
            }).ToArray();
            bool windowBackdrop=BottomStatusContrast.UseWindowBackdrop(foreground,monitor);
            var values=await Task.Run(()=>BottomStatusContrast.Sample(centers,area,monitor,windowBackdrop));
            if(values==null||closing||status!=bar||!bar.AtBottom||bar.IsEmbedded||lastApplication!=foreground)return;
            for(int i=0;i<buttons.Length;i++)
                bar.ApplyBottomInk(buttons[i],BottomStatusContrast.DarkInk(values[i],buttons[i].Foreground==Brushes.Black));
        }catch(System.ComponentModel.Win32Exception){
            // Display changes and the secure desktop can temporarily deny a screen read.
        }catch(System.Runtime.InteropServices.ExternalException){
        }finally{checkingContrast=false;}
    }

    Drawing.Rectangle RestingStatusArea(ShellBars bar){
        if(bar.IsEmbedded)return RestingShelfBounds();
        if(!bar.IsVisible||PresentationSource.FromVisual(bar)==null||bar.ActualHeight<=0)return Drawing.Rectangle.Empty;
        var topLeft=bar.PointToScreen(new Point());
        var bottomRight=bar.PointToScreen(new Point(bar.ActualWidth,bar.ActualHeight));
        int height=(int)Math.Round(bottomRight.Y-topLeft.Y);
        int bottom=(int)Math.Round(bottomRight.Y);
        if(barHidden)bottom=dockBottomPixels;
        return Drawing.Rectangle.FromLTRB((int)topLeft.X,bottom-height,(int)Math.Ceiling(bottomRight.X),bottom);
    }
}
