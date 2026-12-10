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
    bool checkingContrast;

    async void UpdateBottomContrast(IntPtr foreground){
        var bar=status;
        if(closing||bar==null||!bar.AtBottom||checkingContrast)return;
        var now=DateTime.UtcNow;
        if(foreground==contrastForeground&&now<nextContrastCheck)return;
        var monitor=Forms.Screen.PrimaryScreen;
        bool concealed=bar.IsEmbedded?dockHidden:barHidden;
        var area=RestingStatusArea(bar,monitor);
        if(area.IsEmpty)return;
        var buttons=bar.BottomInkButtons().Where(b=>b.ActualWidth>0&&PresentationSource.FromVisual(b)!=null).ToArray();
        if(buttons.Length==0)return;
        var centers=buttons.Select(button=>{
            var point=button.PointToScreen(new Point(button.ActualWidth/2,button.ActualHeight/2));
            return new Drawing.Point((int)Math.Round(point.X),area.Top+area.Height/2);
        }).ToArray();
        checkingContrast=true;
        nextContrastCheck=now.AddMilliseconds(concealed?700:350);
        contrastForeground=foreground;
        try{
            bool windowBackdrop=BottomStatusContrast.UseWindowBackdrop(foreground,monitor);
            var values=await Task.Run(()=>BottomStatusContrast.Sample(centers,area,monitor,windowBackdrop));
            if(values==null||closing||status!=bar||!bar.AtBottom||lastApplication!=foreground)return;
            for(int i=0;i<buttons.Length;i++)
                bar.ApplyBottomInk(buttons[i],BottomStatusContrast.DarkInk(values[i],buttons[i].Foreground==Brushes.Black));
        }catch(System.ComponentModel.Win32Exception){
            // Display changes and the secure desktop can temporarily deny a screen read.
        }catch(System.Runtime.InteropServices.ExternalException){
        }finally{checkingContrast=false;}
    }

    Drawing.Rectangle RestingStatusArea(ShellBars bar,Forms.Screen monitor){
        if(bar.IsEmbedded)return RestingShelfBounds();
        if(!bar.IsVisible||PresentationSource.FromVisual(bar)==null||bar.ActualHeight<=0)return Drawing.Rectangle.Empty;
        var topLeft=bar.PointToScreen(new Point());
        var bottomRight=bar.PointToScreen(new Point(bar.ActualWidth,bar.ActualHeight));
        int height=(int)Math.Round(bottomRight.Y-topLeft.Y);
        int bottom=(int)Math.Round(bottomRight.Y);
        if(barHidden)bottom=replacesTaskbar?monitor.Bounds.Bottom:monitor.WorkingArea.Bottom;
        return Drawing.Rectangle.FromLTRB((int)topLeft.X,bottom-height,(int)Math.Ceiling(bottomRight.X),bottom);
    }
}
