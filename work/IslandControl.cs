using System;
using System.Linq;
using System.Management;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

// All device reads belong to the loaded page. No control-center polling or
// device access is started by simply constructing the island.
internal sealed partial class IslandControl : IDisposable {
    static Brush Ink(byte r,byte g,byte b){
        var brush=new SolidColorBrush(Color.FromRgb(r,g,b));brush.Freeze();return brush;
    }
    static readonly Brush Canvas=Ink(17,18,22),Tile=Ink(35,36,43),Hover=Ink(55,56,65),
        Muted=Ink(180,182,195),Blue=Ink(116,192,255),On=Ink(10,132,255),Off=Ink(68,69,78),
        Gold=Ink(255,209,97),Mint=Ink(99,229,184),Violet=Ink(207,174,255);
    static readonly FontFamily Icons=new FontFamily("Segoe MDL2 Assets");
    readonly ControlTemplate template=ButtonTemplate();
    int version;
    bool disposed,bound;
    Border surface;
    string selected;
    AudioStatus.VolumeFeed levels;
    void StopAudio(){if(levels!=null){levels.Dispose();levels=null;}}
    public void Dispose(){disposed=true;version++;StopAudio();surface=null;}
    bool Current(int ticket){return !disposed&&ticket>0&&ticket==version;}
    static TextBlock Label(string value,Brush color,double size=13){
        return new TextBlock{Text=value,Foreground=color,FontSize=size,VerticalAlignment=VerticalAlignment.Center,
            TextTrimming=TextTrimming.CharacterEllipsis};
    }
    static TextBlock Icon(string glyph,Brush color,double size=17){
        var symbol=Label(glyph,color,size);
        symbol.FontFamily=Icons;symbol.HorizontalAlignment=HorizontalAlignment.Center;return symbol;
    }
    static ControlTemplate ButtonTemplate(){
        var frame=new FrameworkElementFactory(typeof(Border));
        frame.SetValue(Border.BackgroundProperty,new TemplateBindingExtension(Control.BackgroundProperty));
        frame.SetValue(Border.CornerRadiusProperty,new CornerRadius(15));
        var content=new FrameworkElementFactory(typeof(ContentPresenter));
        content.SetValue(FrameworkElement.VerticalAlignmentProperty,VerticalAlignment.Center);
        frame.AppendChild(content);
        var result=new ControlTemplate(typeof(Button)){VisualTree=frame};
        foreach(var property in new[]{UIElement.IsMouseOverProperty,UIElement.IsKeyboardFocusedProperty,ButtonBase.IsPressedProperty}){
            var t=new Trigger{Property=property,Value=true};
            t.Setters.Add(new Setter(Control.BackgroundProperty,Hover));result.Triggers.Add(t);
        }
        return result;
    }
    Button ButtonFor(string name,FrameworkElement child,Action click){
        var button=new Button{Template=template,Background=Tile,Content=child,Margin=new Thickness(3),
            MinHeight=40,MinWidth=40,ToolTip=name,Cursor=Cursors.Hand,Foreground=Brushes.White};
        AutomationProperties.SetName(button,name);
        button.Click+=(s,e)=>{e.Handled=true;if(!disposed)click();};
        return button;
    }
    Button Shortcut(string name,string glyph,Brush tint,string section){
        var label=Label(name,Brushes.White,12);label.HorizontalAlignment=HorizontalAlignment.Center;
        label.Margin=new Thickness(0,6,0,0);
        var b=ButtonFor(name,new StackPanel{Children={Icon(glyph,tint,18),label}},()=>Jump(section));
        b.Height=62;return b;
    }
    sealed class Connection {
        internal readonly Button Tile;
        readonly TextBlock status=Label("读取中",Muted,11.5);
        readonly Border badge;
        readonly string title;
        internal Connection(IslandControl owner,string name,string glyph,string section){
            title=name;
            badge=new Border{Width=34,Height=34,CornerRadius=new CornerRadius(17),Background=Off,
                Child=Icon(glyph,Brushes.White),Margin=new Thickness(0,0,8,0)};
            var heading=Label(name,Brushes.White,13.5);heading.FontWeight=FontWeights.SemiBold;
            var arrow=Icon("\uE76C",Muted,10);DockPanel.SetDock(arrow,System.Windows.Controls.Dock.Right);
            var row=new DockPanel{Margin=new Thickness(10,0,9,0),Children={badge,arrow,
                new StackPanel{VerticalAlignment=VerticalAlignment.Center,Children={heading,status}}}};
            Tile=owner.ButtonFor(name+" 详情",row,()=>owner.Jump(section));Tile.Height=65;
        }
        internal void Display(bool? on,string name){
            badge.Background=on==true?On:Off;
            status.Text=!String.IsNullOrWhiteSpace(name)?name:on==true?"已开启":on==false?"已关闭":"查看设置";
            Tile.ToolTip=title+" · "+status.Text;
            AutomationProperties.SetName(Tile,title+"，"+status.Text+"，查看详情");
        }
    }
    sealed class Level {
        internal readonly Button Toggle;
        internal readonly Slider Bar;
        internal readonly TextBlock Value,Symbol;
        internal readonly DockPanel Row;
        internal Level(IslandControl owner,string label,string glyph,Brush accent,Action toggle){
            Symbol=Icon(glyph,accent,18);
            Toggle=owner.ButtonFor(label,Symbol,toggle);
            Bar=QuickControls.LevelSlider(label);Bar.IsEnabled=false;
            Bar.Resources["QuickActiveFill"]=accent;
            Value=Label("—",Muted,12);Value.TextAlignment=TextAlignment.Right;Value.Width=40;
            DockPanel.SetDock(Value,System.Windows.Controls.Dock.Right);
            Row=new DockPanel{Margin=new Thickness(0,0,12,0),Children={Toggle,Value,Bar}};
        }
        internal bool Dragging{get{return Bar.IsMouseCaptureWithin||Bar.AreAnyTouchesCaptured;}}
    }
    internal FrameworkElement Page(){
        var root=surface=new Border{Width=368,Height=310,Background=Canvas,Padding=new Thickness(10,1,10,9),ClipToBounds=true};
        GlassScroll.Apply(root.Resources,false);
        // Transferring the page to a detached tool window also unloads it.
        // Remember the subpage but invalidate every old reader and subscription.
        Action<bool> attach=visible=>{
            if(root!=surface||disposed||visible==bound)return;
            bound=visible;
            if(visible)Jump(selected);
            else{version++;StopAudio();}
        };
        root.IsVisibleChanged+=(s,e)=>attach(root.IsVisible&&root.IsLoaded);
        root.Loaded+=delegate{attach(root.IsVisible);};
        root.Unloaded+=delegate{attach(false);};
        root.PreviewKeyDown+=(s,e)=>{
            if(e.Key==Key.Escape&&selected!=null){e.Handled=true;Jump(null);}
        };
        root.Child=Home(0);
        return root;
    }
    void Jump(string section){
        if(disposed||surface==null)return;
        bool animate=selected!=section;
        selected=section;
        int ticket=bound?++version:0;
        StopAudio();
        FrameworkElement next;
        if(section==null)next=Home(ticket);
        else{
            var d=new Detail(this,ticket,section);
            next=d.View;
            switch(section){
                case "wifi":Wifi(d);break;
                case "bluetooth":Bluetooth(d);break;
                case "sound":ShowOutputs(d);break;
                case "flight":Flight(d);break;
                case "night":Night(d);break;
                case "notifications":Notifications(d);break;
                case "power":Power(d);break;
            }
        }
        surface.Child=next;
        if(animate&&bound&&DockSettings.AnimationsEnabled){
            var move=new TranslateTransform();
            next.RenderTransform=move;
            var duration=TimeSpan.FromMilliseconds(170);
            move.AnimateAtDisplayRate(TranslateTransform.XProperty,new DoubleAnimation(section==null?-24:24,0,duration){
                EasingFunction=new CubicEase{EasingMode=EasingMode.EaseOut},FillBehavior=FillBehavior.Stop});
            next.AnimateAtDisplayRate(UIElement.OpacityProperty,new DoubleAnimation(.5,1,duration){FillBehavior=FillBehavior.Stop});
        }
    }
    FrameworkElement Home(int ticket){
        var wifi=new Connection(this,"Wi-Fi","\uE701","wifi");
        var bt=new Connection(this,"蓝牙","\uE702","bluetooth");
        var display=new Level(this,"亮度","\uE706",Gold,()=>Jump("night"));
        var audio=new Level(this,"音量","\uE767",Blue,()=>{if(Current(ticket))WriteVolume(-1);});
        audio.Toggle.IsEnabled=false;
        var output=Label("声音输出",Brushes.White);
        var outputIcon=Icon("\uE767",Blue,17);
        var device=ButtonFor("切换声音输出",OutputRow(output,false,outputIcon),()=>Jump("sound"));
        device.Height=46;
        var home=new StackPanel{Children={
            new UniformGrid{Rows=1,Children={wifi.Tile,bt.Tile}},
            new Border{Background=Tile,CornerRadius=new CornerRadius(15),Margin=new Thickness(3),Padding=new Thickness(3),
                Child=new StackPanel{Children={display.Row,new Border{Height=1,Margin=new Thickness(50,0,10,0),Background=Off},audio.Row}}},
            device,
            new UniformGrid{Rows=1,Children={
                Shortcut("飞行模式","\uE709",Blue,"flight"),
                Shortcut("夜间模式","\uE708",Gold,"night"),
                Shortcut("通知","\uEA8F",Violet,"notifications"),
                Shortcut("电源","\uE7E8",Mint,"power")}}
        }};
        bool updating=false;
        if(Current(ticket)){
            WatchWifi(wifi,ticket);WatchBluetooth(bt,ticket);
            WatchAudio(audio,ticket,flag=>updating=flag);
            LoadDisplay(display,ticket,flag=>updating=flag);
            WatchOutput(output,outputIcon,ticket);
        }
        display.Bar.ValueChanged+=(s,e)=>{
            if(updating||!Current(ticket))return;
            byte value=(byte)Math.Round(e.NewValue);
            display.Value.Text=value+"%";QuickControls.QueueBrightness(value,display.Bar);
        };
        audio.Bar.ValueChanged+=(s,e)=>{
            if(updating||!Current(ticket))return;
            int value=(int)Math.Round(e.NewValue);
            PaintAudio(audio,value,value==0);
            WriteVolume(value);
        };
        return home;
    }

    async void WatchWifi(Connection tile,int ticket){
        while(Current(ticket)){
            Wireless.Status state=null;
            try{state=await Task.Run(()=>Wireless.Current());}catch(Exception){}
            if(!Current(ticket))return;
            tile.Display(state==null?null:state.Enabled,state==null?null:state.TileName);
            await Task.Delay(4500);
        }
    }
    async void WatchBluetooth(Connection tile,int ticket){
        string previous=null;
        int? level=null;
        int refresh=0;
        while(Current(ticket)){
            BluetoothStatus state=null;
            try{state=await Task.Run(async ()=>await BluetoothStatus.Read(false));}catch(Exception){}
            if(!Current(ticket))return;
            string name=state==null?null:state.Connected.FirstOrDefault();
            if(name!=previous){level=null;previous=name;refresh=0;}
            tile.Display(state==null?null:state.Enabled,level.HasValue?level+"% · "+name:name);
            if(name!=null&&refresh--<=0){
                refresh=12;
                try{level=await Task.Run(async ()=>await IslandSignals.DeviceCharge(name));}catch(Exception){level=null;}
                if(!Current(ticket))return;
                if(level.HasValue)tile.Display(true,level+"% · "+name);
            }
            await Task.Delay(4500);
        }
    }
    static string OutputGlyph(AudioStatus.Output endpoint){
        if(endpoint==null)return "\uE767";
        switch(endpoint.FormFactor){
            case 3:case 5:return "\uE7F6"; // headphones / headset
            case 9:return "\uE7F4"; // display audio
            default:return "\uE767";
        }
    }
    static DockPanel OutputRow(TextBlock label,bool selected,TextBlock icon){
        icon.Width=32;icon.Margin=new Thickness(0,0,7,0);
        var state=Icon(selected?"\uE73E":"\uE76C",selected?Mint:Muted,selected?15:11);
        state.Width=24;DockPanel.SetDock(state,System.Windows.Controls.Dock.Right);
        return new DockPanel{Margin=new Thickness(9,0,6,0),Children={icon,state,label}};
    }
    async void WatchOutput(TextBlock output,TextBlock icon,int ticket){
        while(Current(ticket)){
            AudioStatus.Output current=null;
            try{current=await Task.Run(()=>AudioStatus.Outputs().FirstOrDefault(d=>d.Current));}catch(Exception){}
            if(!Current(ticket))return;
            output.Text=current==null?"声音输出":current.Name;
            icon.Text=OutputGlyph(current);
            await Task.Delay(5500);
        }
    }
    async void ShowOutputs(Detail d){
        var audio=new Level(this,"音量","\uE767",Blue,()=>{if(d.Alive)WriteVolume(-1);});
        audio.Toggle.IsEnabled=false;
        var status=Caption("正在读取声音设备…");
        var devices=new StackPanel();
        d.Body.Children.Add(Card(audio.Row));
        d.Body.Children.Add(status);d.Body.Children.Add(devices);
        if(!d.Alive)return;
        bool updating=false;
        WatchAudio(audio,d.Ticket,flag=>updating=flag);
        audio.Bar.ValueChanged+=(s,e)=>{
            if(updating||!d.Alive)return;
            int value=(int)Math.Round(e.NewValue);
            PaintAudio(audio,value,value==0);
            WriteVolume(value);
        };
        AudioStatus.Output[] previous=null;
        while(d.Alive){
            AudioStatus.Output[] list=null;
            try{list=await Task.Run(()=>AudioStatus.Outputs().ToArray());}catch(Exception){}
            if(!d.Alive)return;
            if(devices.IsEnabled&&!devices.IsMouseCaptureWithin&&!devices.AreAnyTouchesCaptured){
                if(list==null){
                    previous=null;devices.Children.Clear();status.Text="暂时无法读取输出设备，正在重试…";
                }else if(previous==null||previous.Length!=list.Length||
                    !previous.Zip(list,(a,b)=>a.Id==b.Id&&a.Name==b.Name&&a.Current==b.Current&&a.FormFactor==b.FormFactor).All(equal=>equal)){
                    previous=list;RenderOutputs(d,status,devices,list);
                }
            }
            await Task.Delay(3200);
        }
    }
    void RenderOutputs(Detail d,TextBlock status,StackPanel devices,AudioStatus.Output[] list){
        devices.Children.Clear();
        status.Text=list.Length==0?"未找到可用的输出设备":"选择默认输出设备";
        foreach(var item in list.OrderByDescending(x=>x.Current)){
            var target=item;
            var row=OutputRow(Label(target.Name,Brushes.White),target.Current,Icon(OutputGlyph(target),target.Current?Mint:Blue,17));
            var button=ButtonFor(target.Name,row,async ()=>{
                if(!d.Alive||!devices.IsEnabled)return;
                if(target.Current){Jump(null);return;}
                devices.IsEnabled=false;status.Text="正在切换输出设备…";
                try{
                    await Task.Run(()=>AudioStatus.Select(target.Id));
                    if(d.Alive)Jump(null);
                }catch(Exception){if(d.Alive){status.Text="Windows 未能切换输出设备";devices.IsEnabled=true;}}
            });
            if(target.Current){
                button.Background=Ink(24,57,53);
                AutomationProperties.SetItemStatus(button,"当前输出");
            }
            devices.Children.Add(button);
        }
    }
    async void LoadDisplay(Level display,int ticket,Action<bool> updating){
        int value=-1;
        try{
            value=await Task.Run(()=>{
                using(var query=new ManagementObjectSearcher(@"root\wmi","SELECT CurrentBrightness FROM WmiMonitorBrightness WHERE Active=TRUE"))
                using(var results=query.Get())foreach(ManagementObject m in results)using(m)return Convert.ToInt32(m["CurrentBrightness"]);
                return -1;
            });
        }catch(Exception){}
        if(!Current(ticket))return;
        if(value<0||value>100){
            display.Value.Text=selected=="night"?"—":"设置";display.Bar.ToolTip="请在显示器上调整亮度";return;
        }
        updating(true);
        display.Bar.Value=value;display.Bar.IsEnabled=true;display.Value.Text=value+"%";
        updating(false);
    }
    static void PaintAudio(Level audio,int value,bool muted){
        audio.Value.Text=muted?"静音":value+"%";
        audio.Symbol.Text=muted?"\uE74F":value<34?"\uE993":value<67?"\uE994":"\uE995";
        string hint=muted?"取消静音":"静音";
        audio.Toggle.ToolTip=hint;AutomationProperties.SetName(audio.Toggle,hint);
    }
    void WriteVolume(int level){if(levels!=null)levels.Send(level);}
    void WatchAudio(Level audio,int ticket,Action<bool> updating){
        StopAudio();
        levels=new AudioStatus.VolumeFeed((level,muted,announce)=>{
            if(!Current(ticket)||audio.Dragging)return;
            audio.Bar.IsEnabled=audio.Toggle.IsEnabled=level>=0;
            if(level<0){audio.Value.Text="—";return;}
            updating(true);
            try{
                audio.Bar.Value=muted?0:level;
                PaintAudio(audio,level,muted);
            }finally{updating(false);}
        });
    }
}
