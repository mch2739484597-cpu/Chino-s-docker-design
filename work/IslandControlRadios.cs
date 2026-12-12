using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Windows.Devices.Radios;

internal sealed partial class IslandControl {
    static string OneLine(string text){
        return (text??"").Replace('\n',' ').Replace('\r',' ').Replace('\t',' ');
    }
    // Only explicit actions ask for radio access. Polls read the same snapshots
    // as the taskbar control center and never initiate pairing or a connection.
    sealed class RadioPage {
        readonly IslandControl panel;
        readonly RadioKind kind;
        readonly string name;
        readonly Button toggle,refresh;
        readonly Border track,thumb;
        readonly TextBlock state;
        internal readonly Detail Page;
        internal readonly StackPanel Rows=new StackPanel();
        internal string Expanded;
        internal Action CollapseDevice;
        bool? enabled;
        internal bool Busy;
        internal int Epoch;
        internal RadioPage(IslandControl owner,Detail page,RadioKind type){
            panel=owner;Page=page;kind=type;
            bool wifi=type==RadioKind.WiFi;
            name=wifi?"Wi-Fi":"蓝牙";
            thumb=new Border{CornerRadius=new CornerRadius(9),Width=18,Height=18,Background=Brushes.White,
                HorizontalAlignment=HorizontalAlignment.Left};
            track=new Border{Width=39,Height=23,CornerRadius=new CornerRadius(12),Background=Off,Padding=new Thickness(2.5),Child=thumb};
            state=Label("读取中…",Muted,12);state.Margin=new Thickness(0,0,10,0);
            DockPanel.SetDock(state,System.Windows.Controls.Dock.Right);DockPanel.SetDock(track,System.Windows.Controls.Dock.Right);
            var icon=Icon(wifi?"\uE701":"\uE702",Blue,16);icon.Margin=new Thickness(0,0,8,0);
            toggle=owner.ButtonFor("切换"+name,new DockPanel{Margin=new Thickness(12,0,11,0),
                Children={track,state,icon,Label(name,Brushes.White,13.5)}},Toggle);
            toggle.IsEnabled=false;
            refresh=owner.ButtonFor("刷新"+name+"列表",Icon("\uE72C",Blue,15),()=>owner.Jump(wifi?"wifi":"bluetooth"));
            refresh.Width=42;
            page.Body.Children.Add(IslandTools.Row(toggle,refresh));
            if(!wifi)page.Body.Children.Add(owner.ActionTile("通过 Windows 配对新设备  ↗","\uE710",Blue,()=>page.Open("ms-settings:bluetooth")));
            page.Body.Children.Add(Rows);
        }
        internal void Display(bool? on,bool canSwitch){
            enabled=on;toggle.IsEnabled=canSwitch&&enabled.HasValue&&!Busy;
            state.Text=on==true?"已开启":on==false?"已关闭":"不可用";
            track.Background=on==true?On:Off;
            track.Opacity=toggle.IsEnabled?1:.45;
            thumb.HorizontalAlignment=on==true?HorizontalAlignment.Right:HorizontalAlignment.Left;
            AutomationProperties.SetItemStatus(toggle,state.Text);
            toggle.ToolTip=toggle.IsEnabled?(on==true?"关闭":"开启")+name:"当前无法切换"+name;
        }
        internal void SetBusy(bool value){
            Busy=value;Epoch++;
            toggle.IsEnabled=Rows.IsEnabled=refresh.IsEnabled=!value;
        }
        async void Toggle(){
            if(!Page.Alive||Busy||!toggle.IsEnabled||!enabled.HasValue)return;
            var desired=enabled.Value?RadioState.Off:RadioState.On;
            SetBusy(true);Page.Note("正在切换"+name+"…");
            try{
                if(await Desktop.Result<RadioAccessStatus>(Radio.RequestAccessAsync(),600)!=RadioAccessStatus.Allowed)
                    throw new InvalidOperationException();
                if(!Page.Alive)return;
                var radios=await Desktop.Result<IReadOnlyList<Radio>>(Radio.GetRadiosAsync());
                var available=radios.Where(r=>r.Kind==kind&&(r.State==RadioState.On||r.State==RadioState.Off)).ToArray();
                if(available.Length==0)throw new InvalidOperationException();
                foreach(var radio in available){
                    if(!Page.Alive)return;
                    if(radio.State!=desired&&await Desktop.Result<RadioAccessStatus>(radio.SetStateAsync(desired))!=RadioAccessStatus.Allowed)
                        throw new InvalidOperationException();
                }
                await Task.Delay(350);
                if(Page.Alive)panel.Jump(kind==RadioKind.WiFi?"wifi":"bluetooth");
            }catch(Exception){
                if(Page.Alive){SetBusy(false);Page.Note("Windows 未能切换"+name+"，请检查设备和系统权限。");}
            }
        }
    }
    sealed class WifiSnapshot {
        internal Wireless.Status Radio;
        internal List<Wireless.Choice> Networks;
        internal static WifiSnapshot Read(){
            var result=new WifiSnapshot{Radio=Wireless.Current()};
            if(result.Radio.Enabled!=false)try{result.Networks=Wireless.Choices();}catch(Exception){}
            return result;
        }
    }
    static FrameworkElement Strength(Wireless.Choice n){
        var tint=n.Connected?Mint:Blue;
        if(!n.Secure.HasValue)return Icon("\uE701",tint,16);
        var bars=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
        for(int i=0;i<4;i++){
            bars.Children.Add(new Border{Background=n.Signal>i*25?tint:Off,Width=3,Height=5+3*i,
                CornerRadius=new CornerRadius(1),Margin=new Thickness(1,0,1,0),VerticalAlignment=VerticalAlignment.Bottom});
        }
        return bars;
    }
    static bool SameNetworks(List<Wireless.Choice> a,List<Wireless.Choice> b){
        return a==b||a!=null&&b!=null&&a.Count==b.Count&&a.Zip(b,(x,y)=>x.Adapter==y.Adapter&&x.Name==y.Name&&
            x.Profile==y.Profile&&x.KnownOnly==y.KnownOnly&&x.Connected==y.Connected&&x.Secure==y.Secure&&
            (x.Signal+24)/25==(y.Signal+24)/25).All(same=>same);
    }
    async void Wifi(Detail d){
        var page=new RadioPage(this,d,RadioKind.WiFi);
        page.Rows.Children.Add(Copy("正在获取无线网络…"));
        WifiSnapshot previous=null;
        while(d.Alive){
            int epoch=page.Epoch;
            WifiSnapshot next=null;
            try{next=await Task.Run(()=>WifiSnapshot.Read());}catch(Exception){}
            if(!d.Alive)return;
            if(!page.Busy&&epoch==page.Epoch&&!page.Rows.IsMouseCaptureWithin&&!page.Rows.AreAnyTouchesCaptured){
                bool? on=next==null?null:next.Radio.Enabled;
                page.Display(on,on.HasValue);
                if(previous==null||next==null||previous.Radio.Enabled!=on||!SameNetworks(previous.Networks,next.Networks)){
                    previous=next;
                    ShowNetworks(page,on,next==null?null:next.Networks);
                }
            }
            await Task.Delay(3500);
        }
    }
    void ShowNetworks(RadioPage page,bool? on,List<Wireless.Choice> networks){
        var rows=page.Rows;rows.Children.Clear();
        if(on==false){rows.Children.Add(Copy("开启 Wi-Fi 后即可查看附近的网络。"));return;}
        if(networks==null||networks.Count==0){
            rows.Children.Add(Copy(networks==null?"Windows 未提供网络列表，请检查位置权限。":"未发现网络，请检查无线网卡或刷新列表。"));
            rows.Children.Add(ActionTile("通过 Windows 连接  ↗","\uE701",Blue,()=>page.Page.Open("ms-availablenetworks:")));
            return;
        }
        bool saved=networks.Any(n=>n.KnownOnly);
        foreach(var group in networks.GroupBy(n=>n.Connected?"当前网络":n.KnownOnly?"已保存 · 可用性由 Windows 确认":"附近的网络")){
            rows.Children.Add(Caption(group.Key));
            foreach(var n in group){
                var target=n;
                bool external=!n.Connected&&String.IsNullOrEmpty(n.Profile);
                string action=n.Connected?"断开连接":external?"Windows 连接 ↗":"连接";
                var name=OneLine(n.Name);
                var signal=Strength(n);signal.Width=23;signal.Margin=new Thickness(0,0,9,0);
                var command=Label(action,n.Connected?Mint:Blue,12);
                command.Margin=new Thickness(7,0,0,0);DockPanel.SetDock(command,System.Windows.Controls.Dock.Right);
                var line=new DockPanel{Margin=new Thickness(11,0,12,0),Children={signal,command}};
                if(n.Secure==true){
                    var secure=Icon("\uE72E",Muted,11);DockPanel.SetDock(secure,System.Windows.Controls.Dock.Right);line.Children.Add(secure);
                }
                line.Children.Add(Label(name,Brushes.White));
                string description=name+(n.Connected?"，已连接":"")+(n.Secure==true?"，已加密":n.Secure==false?"，开放网络":"")+"，"+action;
                rows.Children.Add(ButtonFor(description,line,()=>{
                    if(!page.Page.Alive||page.Busy)return;
                    if(external)page.Page.Open("ms-availablenetworks:");
                    else ChangeNetwork(page,target);
                }));
            }
        }
        if(saved||networks.All(n=>n.Connected))
            rows.Children.Add(ActionTile("通过 Windows 连接其他网络  ↗","\uE710",Blue,()=>page.Page.Open("ms-availablenetworks:")));
    }
    async void ChangeNetwork(RadioPage page,Wireless.Choice target){
        var d=page.Page;
        page.SetBusy(true);
        d.Note(target.Connected?"正在断开连接…":"正在连接已保存的网络…");
        try{
            await Task.Run(()=>{if(target.Connected)Wireless.Disconnect(target);else Wireless.Connect(target);});
            for(int attempt=0;attempt<10&&d.Alive;attempt++){
                await Task.Delay(attempt==0?350:850);
                if(!d.Alive)return;
                var list=await Task.Run(()=>Wireless.Choices());
                if(!d.Alive)return;
                if(list.Any(n=>n.Adapter==target.Adapter&&n.Name==target.Name&&n.Connected)!=target.Connected){
                    Jump("wifi");return;
                }
            }
            d.Note("Windows 尚未确认状态，请刷新网络列表。");
        }catch(Exception){d.Note("操作未完成，请刷新列表或打开网络设置。");}
        finally{if(d.Alive)page.SetBusy(false);}
    }
    async void Bluetooth(Detail d){
        var page=new RadioPage(this,d,RadioKind.Bluetooth);
        page.Rows.Children.Add(Copy("正在读取蓝牙设备…"));
        BluetoothStatus previous=null;
        DateTime nextBattery=DateTime.MinValue;
        while(d.Alive){
            int epoch=page.Epoch;
            BluetoothStatus next=null;
            try{next=await Task.Run(()=>BluetoothStatus.Read(true));}catch(Exception){}
            if(!d.Alive)return;
            if(!page.Busy&&epoch==page.Epoch&&!page.Rows.IsMouseCaptureWithin&&!page.Rows.AreAnyTouchesCaptured){
                page.Display(next==null?null:next.Enabled,next!=null&&next.CanSwitch);
                if(previous==null||next==null||previous.Enabled!=next.Enabled||previous.ConnectionsKnown!=next.ConnectionsKnown||
                    previous.PairingsKnown!=next.PairingsKnown||!previous.Connected.SequenceEqual(next.Connected)||
                    !previous.Paired.SequenceEqual(next.Paired)||DateTime.UtcNow>=nextBattery){
                    previous=next;nextBattery=DateTime.UtcNow.AddMinutes(1);
                    ShowBluetooth(page,next);
                }
            }
            await Task.Delay(3500);
        }
    }
    void ShowBluetooth(RadioPage page,BluetoothStatus devices){
        var rows=page.Rows;rows.Children.Clear();
        page.CollapseDevice=null;
        if(devices==null){rows.Children.Add(Copy("Windows 未能读取设备，请检查蓝牙权限。"));return;}
        if(devices.Enabled==false)rows.Children.Add(Copy("蓝牙已关闭。可先开启蓝牙，再连接已配对的设备。"));
        var levels=new Dictionary<string,TextBlock>(StringComparer.OrdinalIgnoreCase);
        foreach(bool connected in new[]{true,false}){
            var names=connected?devices.Connected:devices.Paired;
            if(names.Length==0)continue;
            rows.Children.Add(Caption((connected?"已连接":"已配对")+"   "+names.Length));
            foreach(var device in names){
                string status=connected?"已连接":devices.ConnectionsKnown?"已配对 · 未连接":"已配对";
                rows.Children.Add(BluetoothRow(page,device,connected,status,levels));
            }
        }
        if(page.CollapseDevice==null)page.Expanded=null;
        if(rows.Children.Count==0)rows.Children.Add(Copy(devices.PairingsKnown&&devices.ConnectionsKnown?
            "暂无设备，请让设备进入配对模式。":"蓝牙设备列表不可用，请检查系统权限。"));
        if(levels.Count>0&&page.Page.Alive)LoadBatteries(page.Page,levels);
    }
    Border BluetoothRow(RadioPage page,string device,bool connected,string status,Dictionary<string,TextBlock> levels){
        string name=OneLine(device);
        var accent=connected?Mint:Muted;
        var icon=Icon(connected?"\uE73E":"\uE702",accent,15);
        icon.Width=23;icon.Margin=new Thickness(0,0,8,0);
        var arrow=Icon("\uE70D",Muted,11);arrow.Margin=new Thickness(10,0,0,0);
        DockPanel.SetDock(arrow,System.Windows.Controls.Dock.Right);
        var line=new DockPanel{Margin=new Thickness(11,6,13,6),Children={icon,arrow}};
        if(connected){
            var battery=Label("",Mint,12);DockPanel.SetDock(battery,System.Windows.Controls.Dock.Right);
            AutomationProperties.SetName(battery,"设备电量");
            line.Children.Add(battery);levels[device]=battery;
        }
        var title=Label(name,Brushes.White);line.Children.Add(title);
        var manage=ButtonFor("通过 Windows 管理蓝牙设备",Label("Windows 管理 ↗",Blue,12),()=>page.Page.Open("ms-settings:bluetooth"));
        manage.Width=112;manage.Background=Ink(40,54,73);
        ((TextBlock)manage.Content).HorizontalAlignment=HorizontalAlignment.Center;
        DockPanel.SetDock(manage,System.Windows.Controls.Dock.Right);
        var detail=new DockPanel{Margin=new Thickness(14,0,4,4),Children={manage,Label(status,accent,12)}};
        var stack=new StackPanel();
        var card=Card(stack);card.Padding=new Thickness(0);
        Button header=null;
        Action<bool> display=null;
        display=open=>{
            detail.Visibility=open?Visibility.Visible:Visibility.Collapsed;
            title.TextWrapping=open?TextWrapping.Wrap:TextWrapping.NoWrap;
            title.TextTrimming=open?TextTrimming.None:TextTrimming.CharacterEllipsis;
            arrow.Text=open?"\uE70E":"\uE70D";
            AutomationProperties.SetItemStatus(header,open?"已展开":"已收起");
            page.Expanded=open?device:null;
            page.CollapseDevice=open?(Action)(()=>display(false)):null;
        };
        header=ButtonFor(name+"，"+status,line,()=>{
            bool expand=page.Expanded!=device;
            if(page.CollapseDevice!=null)page.CollapseDevice();
            if(!expand)return;
            display(true);
            if(card.IsLoaded)card.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded,
                new Action(()=>{if(card.IsLoaded&&detail.IsVisible)card.BringIntoView();}));
        });
        header.Margin=new Thickness(0);
        stack.Children.Add(header);stack.Children.Add(detail);
        if(page.Expanded==device)display(true);
        else {detail.Visibility=Visibility.Collapsed;AutomationProperties.SetItemStatus(header,"已收起");}
        return card;
    }
    static async void LoadBatteries(Detail d,Dictionary<string,TextBlock> levels){
        await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Loaded);
        foreach(var item in levels){
            if(!d.Alive||!item.Value.IsLoaded)return;
            int? charge=null;
            try{charge=await Task.Run(()=>IslandSignals.DeviceCharge(item.Key));}catch(Exception){}
            if(!d.Alive||!item.Value.IsLoaded)return;
            if(charge.HasValue){
                item.Value.Text=charge.Value+"%";item.Value.Margin=new Thickness(6,0,0,0);
                if(charge.Value<=20)item.Value.Foreground=Gold;
            }
        }
    }
}
