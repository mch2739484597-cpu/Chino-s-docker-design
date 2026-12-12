using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

internal sealed partial class IslandControl {
    static TextBlock Caption(string text){
        return new TextBlock{Text=text,FontSize=12,Foreground=Muted,FontWeight=FontWeights.SemiBold,
            TextWrapping=TextWrapping.Wrap,Margin=new Thickness(9,7,7,4)};
    }
    static TextBlock Copy(string text){
        return new TextBlock{Text=text,FontSize=12,Foreground=Muted,TextWrapping=TextWrapping.Wrap,
            Margin=new Thickness(9,6,8,6)};
    }
    static Border Card(UIElement child){
        return new Border{Child=child,Background=Tile,Padding=new Thickness(5),Margin=new Thickness(3),
            CornerRadius=new CornerRadius(15)};
    }
    Button ActionTile(string name,string glyph,Brush tint,Action click){
        var icon=Icon(glyph,tint,16);icon.Width=24;icon.Margin=new Thickness(0,0,6,0);
        return ButtonFor(name,new DockPanel{Margin=new Thickness(10,0,9,0),
            Children={icon,Label(name,Brushes.White,12.5)}},click);
    }
    // A detail view is scoped to a single visible navigation ticket, including
    // while Windows handles a radio permission request or device enumeration.
    sealed class Detail {
        readonly IslandControl panel;
        internal readonly int Ticket;
        internal readonly StackPanel Body=new StackPanel();
        internal readonly DockPanel View=new DockPanel();
        readonly TextBlock note=Copy("");
        internal bool Alive {get{return panel.Current(Ticket);}}
        internal Detail(IslandControl owner,int ticket,string section){
            panel=owner;Ticket=ticket;
            string title,advanced;
            string uri;
            switch(section){
                case "wifi":title="Wi-Fi";advanced="网络设置";uri="network-wifi";break;
                case "bluetooth":title="蓝牙";advanced="设备设置";uri="bluetooth";break;
                case "sound":title="声音输出";advanced="声音设置";uri="sound";break;
                case "flight":title="飞行模式";advanced="系统设置";uri="network-airplanemode";break;
                case "night":title="亮度与夜间模式";advanced="夜间灯光";uri="nightlight";break;
                case "notifications":title="通知";advanced="通知设置";uri="notifications";break;
                case "power":title="电源";advanced="电源设置";uri="powersleep";break;
                default:throw new ArgumentException("Unknown control page");
            }
            var back=owner.ButtonFor("返回控制中心",Icon("\uE72B",Blue,15),()=>owner.Jump(null));
            var text=Label(title,Brushes.White,15);
            text.Margin=new Thickness(8,0,0,0);text.FontWeight=FontWeights.SemiBold;
            var more=owner.ButtonFor("打开 Windows "+advanced,new StackPanel{Orientation=Orientation.Horizontal,
                Margin=new Thickness(12,0,12,0),Children={Label(advanced+"  ",Blue,12),Icon("\uE8A7",Blue,11)}},
                ()=>Open("ms-settings:"+uri));
            DockPanel.SetDock(more,System.Windows.Controls.Dock.Right);
            var header=new DockPanel{Children={back,more,text},Margin=new Thickness(0,0,0,3)};
            note.Visibility=Visibility.Collapsed;note.Foreground=Gold;
            DockPanel.SetDock(header,System.Windows.Controls.Dock.Top);
            DockPanel.SetDock(note,System.Windows.Controls.Dock.Bottom);
            View.Children.Add(header);View.Children.Add(note);
            View.Children.Add(new ScrollViewer{Content=Body,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,PanningMode=PanningMode.VerticalOnly,
                CanContentScroll=false,Focusable=false});
        }
        internal void Note(string text){
            if(!Alive)return;
            note.Text=text;note.Visibility=String.IsNullOrEmpty(text)?Visibility.Collapsed:Visibility.Visible;
        }
        internal void Open(string uri){
            if(!Alive)return;
            try{using(Process.Start(new ProcessStartInfo(uri){UseShellExecute=true})){}}
            catch(Exception){Note("Windows 未能打开此面板，请稍后再试。");}
        }
    }
}
