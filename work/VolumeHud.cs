using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using System.Runtime.InteropServices;

internal sealed class VolumeHud : Window {
    readonly TextBlock icon=new TextBlock{FontFamily=new FontFamily("Segoe MDL2 Assets"),FontSize=17,VerticalAlignment=VerticalAlignment.Center};
    readonly TextBlock value=new TextBlock{Width=36,FontSize=14,TextAlignment=TextAlignment.Right,VerticalAlignment=VerticalAlignment.Center};
    readonly Border fill=new Border{HorizontalAlignment=HorizontalAlignment.Left,CornerRadius=new CornerRadius(3),Background=new SolidColorBrush(Color.FromRgb(174,197,247))};
    readonly DispatcherTimer timeout=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(1450)};
    [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr hwnd,int index,int value);
    internal VolumeHud(Window dock,Color tint){
        Width=240;Height=54;Title="Chino Docker design 音量";ShowActivated=false;ShowInTaskbar=false;Topmost=true;
        WindowStyle=WindowStyle.None;ResizeMode=ResizeMode.NoResize;AllowsTransparency=true;Background=Brushes.Transparent;
        Left=dock.Left+(dock.Width-Width)/2;Top=Math.Min(SystemParameters.WorkArea.Bottom,dock.Top+dock.Height-70)-Height-12;
        var row=new DockPanel();DockPanel.SetDock(icon,System.Windows.Controls.Dock.Left);DockPanel.SetDock(value,System.Windows.Controls.Dock.Right);
        row.Children.Add(icon);row.Children.Add(value);
        var meter=new Grid{Width=127,Height=5,VerticalAlignment=VerticalAlignment.Center};
        meter.Children.Add(new Border{CornerRadius=new CornerRadius(3),Background=new SolidColorBrush(Color.FromArgb(64,185,195,223))});
        meter.Children.Add(fill);row.Children.Add(meter);
        var frame=Frost.Frame(this,dock,tint,new Thickness(20,4,20,4));frame.Child=row;Content=frame;
        SourceInitialized+=(s,e)=>{var h=new WindowInteropHelper(this).Handle;SetWindowLong(h,-20,Desktop.GetWindowLong(h,-20)|0x080000a0);};
        timeout.Tick+=(s,e)=>Close();Closed+=(s,e)=>timeout.Stop();
    }
    internal void Display(int level,bool muted){
        icon.Text=muted||level==0?"\uE74F":level<34?"\uE993":level<67?"\uE994":"\uE995";
        fill.Width=muted?0:127*level/100.0;value.Text=muted?"静音":level.ToString();
        if(!IsVisible)Show();timeout.Stop();timeout.Start();
    }
}
