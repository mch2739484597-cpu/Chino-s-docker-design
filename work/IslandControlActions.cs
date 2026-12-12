using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Forms=System.Windows.Forms;

internal sealed partial class IslandControl {
    static DockPanel SummaryRow(string glyph,Brush accent,TextBlock title,TextBlock status){
        var icon=Icon(glyph,accent,21);icon.Margin=new Thickness(4,0,12,0);
        status.HorizontalAlignment=HorizontalAlignment.Right;
        DockPanel.SetDock(status,System.Windows.Controls.Dock.Right);
        title.FontWeight=FontWeights.SemiBold;
        return new DockPanel{MinHeight=36,Children={icon,status,title}};
    }

    void Flight(Detail d){
        var enabled=d.Alive?QuickControls.AirplaneMode():null;
        var state=Label("",Blue,14);
        var change=Label("",Brushes.White,13);
        change.HorizontalAlignment=HorizontalAlignment.Center;
        Action render=()=>{
            state.Text=enabled==true?"已开启":enabled==false?"已关闭":"状态不可用";
            state.Foreground=enabled==true?Blue:Muted;
            change.Text=enabled==true?"关闭飞行模式":enabled==false?"开启飞行模式":"切换飞行模式";
        };
        render();
        var summary=new StackPanel();
        summary.Children.Add(SummaryRow("\uE709",Blue,Label("飞行模式",Brushes.White,15),state));
        summary.Children.Add(Copy("开启后无线连接可能中断。可单独调整 Wi-Fi 和蓝牙。"));
        d.Body.Children.Add(Card(summary));
        Button toggle=null;
        toggle=ButtonFor(change.Text,change,async ()=>{
            if(!d.Alive||!toggle.IsEnabled)return;
            bool? wanted=enabled.HasValue?(bool?)!enabled.Value:null;
            toggle.IsEnabled=false;change.Text="正在切换…";
            try{
                var result=await Task.Run(()=>QuickControls.ToggleFlight(wanted));
                if(!d.Alive)return;
                enabled=result;
                if(wanted.HasValue&&wanted.Value!=result)d.Note("系统没有完成切换，请检查无线硬件开关。");
                else d.Note("");
            }catch(Exception){
                if(d.Alive){enabled=QuickControls.AirplaneMode();d.Note("Windows 未能切换飞行模式。");}
            }finally{
                if(d.Alive){
                    render();toggle.IsEnabled=true;toggle.ToolTip=change.Text;
                    AutomationProperties.SetName(toggle,change.Text);
                }
            }
        });
        toggle.Background=Ink(28,75,124);
        d.Body.Children.Add(toggle);
        d.Body.Children.Add(Caption("无线设备"));
        d.Body.Children.Add(new UniformGrid{Rows=1,Children={
            ActionTile("Wi-Fi","\uE701",Blue,()=>{if(d.Alive)Jump("wifi");}),
            ActionTile("蓝牙","\uE702",Blue,()=>{if(d.Alive)Jump("bluetooth");})}});
    }

    void Night(Detail d){
        bool updating=false;
        var brightness=new Level(this,"屏幕亮度","\uE706",Gold,delegate{});
        brightness.Toggle.IsHitTestVisible=false;brightness.Toggle.Focusable=false;
        brightness.Bar.ValueChanged+=(s,e)=>{
            if(updating||!d.Alive||!brightness.Bar.IsEnabled)return;
            byte level=(byte)Math.Round(e.NewValue);
            brightness.Value.Text=level+"%";
            QuickControls.QueueBrightness(level,brightness.Bar);
        };
        var presets=new UniformGrid{Rows=1};
        foreach(int value in new[]{15,35,60,90}){
            int target=value;
            var text=Label(target+"%",Gold);text.HorizontalAlignment=HorizontalAlignment.Center;
            var pick=ButtonFor("亮度 "+target+"%",text,()=>{
                if(d.Alive&&brightness.Bar.IsEnabled)brightness.Bar.Value=target;
            });
            presets.Children.Add(pick);
        }
        var hint=Copy("此显示器若不支持调光，请使用显示器上的亮度键。");
        Action sync=()=>{
            presets.IsEnabled=brightness.Bar.IsEnabled;
            presets.Opacity=presets.IsEnabled?1:.45;
            hint.Visibility=presets.IsEnabled?Visibility.Collapsed:Visibility.Visible;
        };
        brightness.Bar.IsEnabledChanged+=(s,e)=>sync();sync();
        d.Body.Children.Add(Caption("屏幕亮度"));
        d.Body.Children.Add(Card(brightness.Row));
        d.Body.Children.Add(presets);
        d.Body.Children.Add(hint);
        var guide=new StackPanel();
        guide.Children.Add(SummaryRow("\uE708",Gold,Label("夜间模式",Brushes.White,14),Label("Windows",Muted,12)));
        guide.Children.Add(Copy("点右上角「夜间灯光」，可调整暖色强度和自动开启时间。"));
        d.Body.Children.Add(Card(guide));
        if(d.Alive)LoadDisplay(brightness,d.Ticket,flag=>updating=flag);
    }

    void Notifications(Detail d){
        d.Body.Children.Add(Caption("Dock 消息提醒"));
        var marks=new TextBlock[2];
        var choices=new Button[2];
        Action sync=()=>{
            for(int i=0;i<2;i++){
                bool selected=MessageBanners.FocusMode==(i==1);
                marks[i].Visibility=selected?Visibility.Visible:Visibility.Hidden;
                choices[i].Background=selected?Ink(59,45,80):Tile;
                AutomationProperties.SetItemStatus(choices[i],selected?"已选中":"");
            }
        };
        for(int i=0;i<2;i++){
            bool quiet=i==1;
            string name=quiet?"Dock 专注":"正常提醒";
            marks[i]=Icon("\uE73E",Violet,15);
            var symbol=Icon(quiet?"\uE708":"\uEA8F",Violet,19);
            symbol.Margin=new Thickness(0,0,12,0);
            DockPanel.SetDock(marks[i],System.Windows.Controls.Dock.Right);
            var content=new StackPanel{Children={
                Label(name,Brushes.White,14),
                Label(quiet?"暂停弹出提醒，保留通知记录":"沿用已设置的通知位置和预览方式",Muted,11.5)}};
            choices[i]=ButtonFor(name,new DockPanel{Margin=new Thickness(14,9,14,9),Children={symbol,marks[i],content}},()=>{
                if(!d.Alive)return;
                MessageBanners.FocusMode=quiet;sync();
            });
            d.Body.Children.Add(choices[i]);
        }
        sync();
        d.Body.Children.Add(Copy("与平板控制中心共享，本次运行有效。Windows 通知由系统单独管理。"));
    }

    void Power(Detail d){
        var power=Label("正在读取…",Brushes.White,14);
        var level=Label("",Mint,17);
        bool hibernate=false;
        if(d.Alive){
            try{
                var battery=Forms.SystemInformation.PowerStatus;
                bool ac=battery.PowerLineStatus==Forms.PowerLineStatus.Online;
                bool known=battery.BatteryChargeStatus!=Forms.BatteryChargeStatus.Unknown&&
                    (battery.BatteryChargeStatus&Forms.BatteryChargeStatus.NoSystemBattery)==0&&
                    battery.BatteryLifePercent>=0&&battery.BatteryLifePercent<=1;
                power.Text=ac?"已接通电源":known?"正在使用电池":"电源状态不可用";
                if(known){
                    level.Text=Math.Round(100*battery.BatteryLifePercent)+"%";
                    if(!ac&&battery.BatteryLifePercent<=.2)level.Foreground=Gold;
                }
            }catch(Exception){power.Text="电源状态不可用";}
            try{hibernate=PowerMenu.IsPwrHibernateAllowed();}catch(Exception){}
        }
        d.Body.Children.Add(Card(SummaryRow("\uE945",Mint,power,level)));
        var actions=new UniformGrid{Columns=2};
        var confirm=new StackPanel{Visibility=Visibility.Collapsed};
        var help=Copy("选择操作后需要再次确认。请先保存工作。");
        Action<string,string> ask=async (name,arguments)=>{
            if(!d.Alive||!actions.IsEnabled)return;
            actions.IsEnabled=false;actions.Visibility=help.Visibility=Visibility.Collapsed;
            confirm.Children.Clear();confirm.Visibility=Visibility.Visible;
            confirm.Children.Add(Caption("确定要立即"+name+"吗？"));
            confirm.Children.Add(Copy(name=="休眠"?"当前会话将保存到磁盘。":"请确认工作已保存，以免丢失未保存的更改。"));
            var cancel=ActionTile("取消","\uE711",Muted,()=>{
                if(!d.Alive)return;
                confirm.Visibility=Visibility.Collapsed;actions.IsEnabled=true;
                actions.Visibility=help.Visibility=Visibility.Visible;
            });
            var submit=ActionTile("确认"+name,"\uE73E",Ink(255,144,137),()=>{
                if(!d.Alive||actions.IsEnabled)return;
                confirm.Visibility=Visibility.Collapsed;actions.IsEnabled=true;
                actions.Visibility=help.Visibility=Visibility.Visible;
                PowerMenu.Run(name,arguments);
            });
            // Prevent a second tap on the original action from confirming it.
            submit.IsEnabled=false;submit.Opacity=.45;
            confirm.Children.Add(new UniformGrid{Rows=1,Children={cancel,submit}});
            cancel.Focus();
            await Task.Delay(650);
            if(d.Alive&&submit.IsVisible){submit.IsEnabled=true;submit.Opacity=1;}
        };
        var sleep=ActionTile("休眠","\uE708",Gold,()=>ask("休眠","/h"));
        if(!hibernate){
            sleep.IsEnabled=false;sleep.Opacity=.45;sleep.ToolTip="系统未启用休眠";
            ToolTipService.SetShowOnDisabled(sleep,true);
        }
        actions.Children.Add(sleep);
        actions.Children.Add(ActionTile("注销","\uE8AC",Violet,()=>ask("注销","/l")));
        actions.Children.Add(ActionTile("重启","\uE777",Blue,()=>ask("重启","/r /t 0")));
        actions.Children.Add(ActionTile("关机","\uE7E8",Ink(255,144,137),()=>ask("关机","/s /t 0")));
        d.Body.Children.Add(actions);d.Body.Children.Add(help);d.Body.Children.Add(confirm);
    }
}
