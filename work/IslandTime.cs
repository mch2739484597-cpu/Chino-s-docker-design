using System;
using System.Collections.Generic;
using System.Linq;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

internal sealed partial class Island {
    DateTime? deadline;
    int duration,paused;
    bool focus;
    TextBlock timerNumber,timerName;
    Button runButton;
    readonly List<Tuple<DateTime,string>> todos=new List<Tuple<DateTime,string>>();
    Action drawTodos;
    static TextBox Field(string hint,double width,string value=""){
        var t=new TextBox{ToolTip=hint,Text=value,Width=width,Height=34,Background=Paint("#252936"),BorderThickness=new Thickness(0),
            Padding=new Thickness(8,0,8,0),VerticalContentAlignment=VerticalAlignment.Center,Foreground=Brushes.White,CaretBrush=Brushes.White,MaxLength=128,FontSize=14};
        System.Windows.Automation.AutomationProperties.SetName(t,hint);return t;
    }
    void InitClock(){
        var saved=IslandOptions.Read("Timer").Split('|');
        long ticks;
        if(prefs.Enabled("timer")&&saved.Length==4&&long.TryParse(saved[0],out ticks)&&ticks>=0&&ticks<DateTime.MaxValue.Ticks&&
            int.TryParse(saved[1],out duration)&&duration>0&&duration<=86400&&int.TryParse(saved[2],out paused)&&paused>=0&&paused<=duration){
            if(ticks>0)deadline=new DateTime(ticks,DateTimeKind.Utc);
            focus=saved[3]=="1";
        }
        foreach(string line in IslandOptions.Read("Todos").Split('\n').Take(100)){
            int sep=line.IndexOf('|');
            if(sep>0&&long.TryParse(line.Substring(0,sep),out ticks)&&ticks>=0&&ticks<DateTime.MaxValue.Ticks)
                todos.Add(Tuple.Create(new DateTime(ticks,DateTimeKind.Utc),line.Substring(sep+1)));
        }
    }
    void SaveClock(){
        IslandOptions.Save("Timer",duration==0?"":(deadline.HasValue?deadline.Value.Ticks:0)+"|"+duration+"|"+paused+"|"+(focus?"1":"0"));
    }
    void StartTimer(int minutes,bool mode){
        if(minutes<1||minutes>1440)return;
        activities.Clear("timer");focus=mode;duration=minutes*60;paused=0;deadline=DateTime.UtcNow.AddMinutes(minutes);
        SaveClock();TickClock();
    }
    void ToggleTimer(){
        if(!deadline.HasValue&&paused==0)return;
        if(deadline.HasValue){paused=Math.Max(1,(int)Math.Ceiling((deadline.Value-DateTime.UtcNow).TotalSeconds));deadline=null;}
        else{deadline=DateTime.UtcNow.AddSeconds(paused);paused=0;}
        SaveClock();TickClock();
    }
    void ResetTimer(){
        deadline=null;duration=paused=0;SaveClock();Withdraw("timer");TickClock();
    }
    static string TimerLabel(int n){
        return n>=3600?String.Format("{0}:{1:00}:{2:00}",n/3600,n/60%60,n%60):String.Format("{0:00}:{1:00}",n/60,n%60);
    }
    void TickClock(){
        var now=DateTime.UtcNow;
        if(prefs.Enabled("timer")){
            int left=deadline.HasValue?(int)Math.Max(0,Math.Min(duration,Math.Ceiling((deadline.Value-now).TotalSeconds))):paused;
            string state=focus?"专注":"倒计时";
            if(deadline.HasValue&&left==0){
                bool completed=focus;
                deadline=null;duration=paused=0;SaveClock();activities.Clear("timer");
                Publish(new IslandActivity{Id="timer",Title=state+"结束",Subtitle=completed?"休息一下，放松双眼。":"设定的时间到了",
                    Glyph="\uE916",Compact="00:00",Color="#FFC368",Priority=92,Seconds=20,Progress=1,
                    ActionLabel=completed?"休息 5 分钟":"重新计时",Open=()=>{if(completed)StartTimer(5,false);else Navigate("timer");}});
            }else if(left>0){
                Publish(new IslandActivity{Id="timer",Title=paused>0?"已暂停":state,Compact=TimerLabel(left),Subtitle=TimerLabel(left)+"   ·   共 "+duration/60+" 分钟",
                    Glyph=focus?"\uE708":"\uE916",Color=focus?"#C7A3FF":"#FFB760",Progress=1-left/(double)Math.Max(1,duration),
                    Priority=paused>0?22:55,ActionLabel=paused>0?"继续":"暂停",Open=ToggleTimer,SecondLabel="结束",Second=ResetTimer});
            }
            if(timerNumber!=null){
                timerNumber.Text=TimerLabel(left);
                timerName.Text=left==0?"选择时长开始计时":state+(paused>0?"  ·  已暂停":"  ·  进行中");
                runButton.Content=Label(paused>0?"继续":"暂停",13,"#FECD86",true);runButton.IsEnabled=left>0;
            }
        }
        if(!prefs.Enabled("agenda"))return;
        var due=todos.Where(t=>t.Item1.Ticks!=0&&t.Item1<=now).ToArray();
        if(due.Length>0){
            foreach(var item in due)todos[todos.IndexOf(item)]=Tuple.Create(new DateTime(0,DateTimeKind.Utc),item.Item2);
            SaveTodos();if(drawTodos!=null)drawTodos();
            activities.Clear("agenda");
            Publish(new IslandActivity{Id="agenda",Title=due[0].Item2,Compact=due.Length+" 项到期",Subtitle="待办提醒",Glyph="\uE73A",
                Color="#94E6AE",Priority=90,Seconds=30,ActionLabel="查看待办",Open=()=>Navigate("agenda")});
        }
    }
    FrameworkElement TimerPage(){
        var box=new StackPanel{Width=346};
        timerName=Label("",13,"#ADB9D3");timerName.HorizontalAlignment=HorizontalAlignment.Center;
        timerNumber=Label("",46,"#FFD196",true);timerNumber.HorizontalAlignment=HorizontalAlignment.Center;
        timerNumber.Margin=new Thickness(0,4,0,12);
        box.Children.Add(timerName);box.Children.Add(timerNumber);
        var presets=new StackPanel{Orientation=Orientation.Horizontal};
        foreach(int minutes in new[]{5,10,25,50}){
            var b=KeyButton(minutes+(minutes>=25?"′ 专注":" 分钟"),()=>StartTimer(minutes,minutes>=25),80,36);
            b.Margin=new Thickness(3,0,3,0);presets.Children.Add(b);
        }
        box.Children.Add(presets);
        var custom=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(3,14,0,14)};
        var entry=Field("分钟数，1 至 1440",76,"15");
        custom.Children.Add(entry);custom.Children.Add(Label("   分钟       ",13,"#B3BCD2"));
        custom.Children.Add(KeyButton("开始倒计时",()=>{
            int n;if(int.TryParse(entry.Text,out n)&&n>=1&&n<=1440)StartTimer(n,false);else timerName.Text="请输入 1 至 1440 分钟";
        },174,34,null,"#FFD088"));box.Children.Add(custom);
        var actions=new StackPanel{Orientation=Orientation.Horizontal};
        runButton=KeyButton("暂停",ToggleTimer,166,34);runButton.Margin=new Thickness(3,0,8,0);
        actions.Children.Add(runButton);actions.Children.Add(KeyButton("结束",ResetTimer,166,34,null,"#FF9798"));
        box.Children.Add(actions);
        var tip=Label("选择新时长会替换当前计时，结束后在岛上提醒。",12,"#A6B2C8");tip.Margin=new Thickness(3,14,0,0);
        box.Children.Add(tip);TickClock();return box;
    }
    void SaveTodos(){IslandOptions.Save("Todos",String.Join("\n",todos.Select(t=>t.Item1.Ticks+"|"+t.Item2)));}
    FrameworkElement Agenda(){
        var box=new StackPanel{Width=350};
        var tip=Label("输入待办事项，可选填提醒时间（例如 18:30）",12,"#ADBCD6");
        tip.Margin=new Thickness(0,3,0,10);box.Children.Add(tip);
        var row=new StackPanel{Orientation=Orientation.Horizontal};
        var text=Field("待办事项",184);var time=Field("提醒时间，留空则不提醒",76);
        time.Margin=new Thickness(7,0,7,0);
        row.Children.Add(text);row.Children.Add(time);
        var items=new StackPanel();
        drawTodos=()=>{
            items.Children.Clear();
            if(todos.Count==0)items.Children.Add(Label("还没有待办，完成后点勾即可移除。",13,"#AFB8CB"));
            foreach(var item in todos.OrderBy(t=>t.Item1.Ticks==0?DateTime.MaxValue:t.Item1)){
                var line=new DockPanel{Height=44,Width=326};
                var done=KeyButton("完成并移除",()=>{todos.Remove(item);SaveTodos();drawTodos();},30,30,"\uE73E","#85EAAF");
                line.Children.Add(done);
                if(item.Item1.Ticks!=0){
                    var d=Label(item.Item1.ToLocalTime().ToString("MM/dd HH:mm"),12,"#96CFFF");DockPanel.SetDock(d,System.Windows.Controls.Dock.Right);line.Children.Add(d);
                }
                var t=Label(item.Item2,14);t.Margin=new Thickness(10,0,6,0);t.ToolTip=item.Item2;line.Children.Add(t);
                items.Children.Add(line);
            }
        };
        Action add=()=>{
            if(String.IsNullOrWhiteSpace(text.Text)||todos.Count>=100){tip.Text="请输入内容，最多保存 100 项";return;}
            DateTime due=new DateTime(0,DateTimeKind.Utc);
            if(time.Text.Trim()!=""){
                DateTime dt;
                if(!DateTime.TryParseExact(time.Text.Trim(),"H:mm",CultureInfo.InvariantCulture,DateTimeStyles.None,out dt)){tip.Text="请按 24 小时制填写时间，例如 18:30";return;}
                if(dt<=DateTime.Now)dt=dt.AddDays(1);due=dt.ToUniversalTime();
            }
            todos.Add(Tuple.Create(due,text.Text.Trim()));SaveTodos();text.Clear();time.Clear();drawTodos();tip.Text="已保存在本机，提醒会在灵动岛运行时显示。";
        };
        text.KeyDown+=(s,e)=>{if(e.Key==System.Windows.Input.Key.Enter)add();};
        row.Children.Add(KeyButton("添加",add,76,34,null,"#88EFBA"));box.Children.Add(row);
        var list=Scroll(items,225);list.Margin=new Thickness(0,10,0,0);box.Children.Add(list);drawTodos();
        return box;
    }
}
