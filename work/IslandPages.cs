using System;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;

internal sealed partial class Island {
    Window detached;
    string detachedId;
    FrameworkElement body;
    TextBlock liveCount;
    ScrollViewer liveScroll;
    string liveKey;
    void ResetPage(){
        page=null;body=null;panel.Child=null;cardId=null;
        liveCount=null;liveScroll=null;liveKey=null;
        if(detachedId!="agenda")drawTodos=null;
        if(detachedId!="timer"){timerNumber=timerName=null;runButton=null;}
        leftDown=false;peeking=false;peekDelay.Stop();
        pulse.Interval=TimeSpan.FromMilliseconds(350);
        if(controls!=null&&detachedId!="control"){controls.Dispose();controls=null;}
    }
    void CloseTools(){if(detached!=null&&detached.IsActive)detached.Close();else Expand(false);}
    void OpenActivity(string id){
        SelectActivity(id);
        ResetPage();expanded=true;Arm();
        DrawActivity();
    }
    void Arm(){
        leftDown=true;peeking=false;peekDelay.Stop();pulse.Interval=TimeSpan.FromMilliseconds(90);
    }
    internal void Navigate(string id){
        if(closed||ShowingNotice)return;
        if(id==detachedId&&detached!=null){Expand(false);detached.WindowState=WindowState.Normal;detached.Activate();return;}
        if(id=="media"&&hasMedia&&prefs.Enabled("media")){OpenActivity("media");return;}
        if(!prefs.Enabled(id))id="home";
        ResetPage();
        expanded=true;page=id;Arm();
        var entry=IslandOptions.Items.FirstOrDefault(x=>x.Id==id);
        var title=entry!=null?entry.Name:id=="home"?"灵动岛":id=="activities"?"实时活动":"灵动岛设置";
        var root=new StackPanel{Width=368};
        var header=new DockPanel{Height=38,LastChildFill=true,Margin=new Thickness(2,0,2,7),Background=Brushes.Transparent};
        header.PreviewMouseWheel+=Wheel;
        var left=KeyButton(id=="home"?"灵动岛设置":"更多工具",()=>Navigate(id=="home"?"prefs":"home"),31,31,id=="home"?"\uE713":"\uECA5");
        DockPanel.SetDock(left,System.Windows.Controls.Dock.Left);header.Children.Add(left);
        var close=KeyButton("收起",()=>Expand(false),31,31,"\uE711");DockPanel.SetDock(close,System.Windows.Controls.Dock.Right);header.Children.Add(close);
        if(entry!=null){
            var pop=KeyButton("独立窗口",()=>Detach(id,title),31,31,"\uE8A7");pop.Margin=new Thickness(0,0,6,0);
            DockPanel.SetDock(pop,System.Windows.Controls.Dock.Right);header.Children.Add(pop);
            if(id=="ai"){
                var gear=KeyButton("AI 助手设置",tools.AssistantOptions,31,31,"\uE713","#D5BCFF");
                gear.Margin=new Thickness(0,0,18,0);
                DockPanel.SetDock(gear,System.Windows.Controls.Dock.Right);header.Children.Add(gear);
            }
            if(id=="search"&&prefs.Enabled("ai")){
                var ai=KeyButton("AI 助手",()=>Navigate("ai"),66,31,null,"#D4B5FF");
                ai.Margin=new Thickness(0,0,6,0);DockPanel.SetDock(ai,System.Windows.Controls.Dock.Right);header.Children.Add(ai);
            }
        }else if(id=="home"){
            var live=KeyButton("实时活动",()=>Navigate("activities"),86,31);
            liveCount=Label("活动  "+activities.Sorted(prefs).Length,13,"#A7D6FF",true);live.Content=liveCount;
            live.Margin=new Thickness(0,0,6,0);DockPanel.SetDock(live,System.Windows.Controls.Dock.Right);header.Children.Add(live);
        }
        var heading=Label(id=="home"?DateTime.Now.ToString("M 月 d 日  ·  HH:mm"):title,16,"#FFFFFF",true);
        heading.Margin=new Thickness(12,0,0,0);header.Children.Add(heading);root.Children.Add(header);
        try{body=BuildBody(id);}catch(Exception error){
            RunLog.Error("island.page."+id,error);body=Label("暂时无法打开，请稍后重试。");
        }
        root.Children.Add(body);panel.Child=root;
        DrawActivity();
        panel.AnimateAtDisplayRate(OpacityProperty,Motion(.25,1));
        if(IsVisible&&!IsActive)Activate();
    }
    void Detach(string id,string title){
        if(body==null||page!=id)return;
        var content=body;
        if(detached!=null)detached.Close();
        ((Panel)content.Parent).Children.Remove(content);
        var host=new Window{Title=title+"  ·  Chino",Width=422,Height=386,
            ResizeMode=ResizeMode.CanMinimize,WindowStartupLocation=WindowStartupLocation.CenterScreen,
            Background=Paint("#11131A"),Content=new Border{Child=content,Padding=new Thickness(12)}};
        host.Resources.MergedDictionaries.Add(layout.Resources);
        if(id=="ai"){
            var wrap=(Border)host.Content;
            wrap.Child=null;host.Height=426;
            var gear=KeyButton("AI 助手设置",tools.AssistantOptions,31,31,"\uE713","#D5BCFF");
            var bar=new DockPanel{Margin=new Thickness(12,0,18,8)};
            DockPanel.SetDock(gear,System.Windows.Controls.Dock.Right);bar.Children.Add(gear);
            bar.Children.Add(Label("AI 助手",16,"#FAFAFF",true));
            wrap.Child=new StackPanel{Children={bar,content}};
        }
        ShelfLayout.FitDialog(host,(FrameworkElement)host.Content,new Size(host.Width,host.Height),false);
        if(id=="clipboard")tools.AttachClipboardTarget(host);
        host.Closed+=(s,e)=>{
            detached=null;detachedId=null;
            if(id=="control"&&controls!=null){controls.Dispose();controls=null;}
            if(id=="agenda")drawTodos=null;
            if(id=="timer"){timerNumber=timerName=null;runButton=null;}
        };
        detachedId=id;detached=host;Expand(false);host.Show();
    }
    FrameworkElement BuildBody(string id){
        switch(id){
            case "home":return Home();
            case "prefs":return Preferences();
            case "activities":return LiveList();
            case "agenda":return Agenda();
            case "timer":return TimerPage();
            case "media":return Blank("还没有正在播放的媒体","打开播放器播放音乐或播客，封面和控制按钮会自动出现。");
            case "lyrics":
                TickLyrics();return LyricsController().Page();
            case "control":
                if(controls==null)controls=new IslandControl();return controls.Page();
            case "weather":case "world":case "wallpaper":
                if(desk==null)desk=new IslandDesk(Publish,Withdraw,prefs.Enabled){Navigate=Navigate};return desk.Page(id);
            case "games":case "graph":case "kit":
                if(extras==null)extras=new IslandExtras();return extras.Page(id);
            default:return tools.Page(id);
        }
    }
    FrameworkElement Blank(string title,string copy){
        var box=new StackPanel{Width=304,Margin=new Thickness(10,72,10,0)};
        box.Children.Add(IslandGlyph("\uE8D6","#FFA6BD",32));
        var t=Label(title,16,"#FAF8FF",true);t.HorizontalAlignment=HorizontalAlignment.Center;
        t.Margin=new Thickness(0,14,0,8);box.Children.Add(t);
        var d=Label(copy,13,"#C0C8D8");d.TextWrapping=TextWrapping.Wrap;d.TextAlignment=TextAlignment.Center;
        box.Children.Add(d);return box;
    }
    FrameworkElement Home(){
        var box=new StackPanel();
        var grid=new UniformGrid{Columns=4,Width=368};
        foreach(var option in prefs.Order.Where(x=>x.Page&&prefs.Enabled(x.Id))){
            var b=KeyButton(option.Name,()=>Navigate(option.Id),86,63);
            b.Margin=new Thickness(3);b.Background=Paint(option.Color,20);
            var stack=new StackPanel();stack.Children.Add(IslandGlyph(option.Glyph,option.Color,21));
            var t=Label(option.Name,12,"#F2F4FA",true);t.Margin=new Thickness(0,6,0,0);t.HorizontalAlignment=HorizontalAlignment.Center;
            stack.Children.Add(t);b.Content=stack;grid.Children.Add(b);
        }
        box.Children.Add(grid);
        var caption=Label(Part<TextBlock>("Power").Text,12,"#A9B3C8");
        caption.Margin=new Thickness(7,8,0,0);box.Children.Add(caption);
        return box;
    }
    static ScrollViewer Scroll(Panel list,double height=306){
        return new ScrollViewer{Height=height,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,PanningMode=PanningMode.VerticalOnly,Content=list};
    }
    FrameworkElement LiveList(){
        liveScroll=Scroll(new StackPanel());UpdateLiveList(activities.Sorted(prefs));return liveScroll;
    }
    void UpdateLiveList(IslandActivity[] active){
        if(liveScroll==null||liveScroll.IsMouseCaptureWithin||liveScroll.AreAnyTouchesCaptured)return;
        string key=String.Join("|",active.Select(a=>a.Id+" "+a.Title+" "+a.Subtitle+" "+activities.Hidden(a.Id)));
        if(liveKey==key)return;
        liveKey=key;
        double old=liveScroll.VerticalOffset;
        var box=new StackPanel();
        foreach(var a in active){
            var b=KeyButton(a.Title,()=>OpenActivity(a.Id),338,56);
            b.Background=Paint(a.Color,23);b.Margin=new Thickness(0,0,0,6);
            var row=new DockPanel{Width=314};
            var badge=IslandGlyph(a.Glyph,a.Color,18);badge.Margin=new Thickness(0,0,12,0);row.Children.Add(badge);
            var action=Label(activities.Hidden(a.Id)?"恢复":"查看",12,a.Color);DockPanel.SetDock(action,System.Windows.Controls.Dock.Right);row.Children.Add(action);
            var stack=new StackPanel{VerticalAlignment=VerticalAlignment.Center};
            stack.Children.Add(Label(a.Title,14,"#FEFEFE",true));stack.Children.Add(Label(a.Subtitle,12,"#CCD0DA"));
            row.Children.Add(stack);b.Content=row;box.Children.Add(b);
        }
        if(box.Children.Count==0)box.Children.Add(Blank("暂无进行中的活动","开始一段专注，或在电脑上播放音乐。"));
        liveScroll.Content=box;liveScroll.ScrollToVerticalOffset(old);
    }
    FrameworkElement Preferences(){
        var list=new StackPanel();var scroll=Scroll(list);
        Action redraw=null;
        redraw=()=>{
            double old=scroll.VerticalOffset;
            list.Children.Clear();
            var style=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(3,0,0,9)};
            style.Children.Add(KeyButton(light?"浅色胶囊":"深色胶囊",()=>{
                light=!light;IslandOptions.Save("Light",light?"1":"0");DrawActivity();redraw();
            },110));
            style.Children.Add(KeyButton(prefs.Enabled("peek")?"悬停预览开":"悬停预览关",()=>{prefs.Toggle("peek");redraw();},110));
            style.Children.Add(KeyButton("恢复居中",()=>{offset=0;Position();IslandOptions.Save("Offset","0");},110));
            foreach(Button item in style.Children)item.Margin=new Thickness(2,0,2,0);
            list.Children.Add(style);
            var link=KeyButton("网易云音乐联动 · 安装与检测",()=>{Expand(false);InfLinkSetup.Open();},334,38);
            var line=new DockPanel{Width=308};
            var state=Label("检测中…",12,"#8FD8FF",true);
            DockPanel.SetDock(state,System.Windows.Controls.Dock.Right);line.Children.Add(state);
            var note=IslandGlyph("\uE8D6","#FF8CA3",16);note.Margin=new Thickness(0,0,8,0);
            line.Children.Add(note);line.Children.Add(Label("网易云音乐联动",13,"#FAFAFC",true));
            link.Content=line;InfLinkSetup.StatusText(state);
            link.Margin=new Thickness(2,0,0,8);list.Children.Add(link);
            var hint=Label("Shift 拖动调整位置 · 左右滑隐藏活动 · 下拉搜索",12,"#B1BDD1");hint.Margin=new Thickness(6,0,0,9);list.Children.Add(hint);
            foreach(var option in prefs.Order){
                var row=new DockPanel{Width=338,Height=39};
                var toggle=KeyButton(option.Name,()=>{
                    prefs.Toggle(option.Id);
                    if(option.Id=="clipboard")tools.SyncClipboard();
                    if(!prefs.Enabled(option.Id)){
                        if(detachedId==option.Id&&detached!=null)detached.Close();
                        if(option.Id=="media"){ClearSession();SetMode(false,false);ClearLyricTrack();}
                        if(option.Id=="lyrics")StopLyrics();
                        if(option.Id=="ai")tools.StopAssistant();
                        if(option.Id=="live")ForgetLive();
                        if(option.Id=="timer")ResetTimer();
                        Withdraw(option.Id);
                    }else if(option.Id=="media")ReadMedia();
                    redraw();
                },54,27);
                bool on=prefs.Enabled(option.Id);string fg=on?"#69E8A1":"#B6BACA";
                toggle.Background=Paint(fg,26);toggle.Content=Label(on?"已开":"已关",12,fg,true);
                DockPanel.SetDock(toggle,System.Windows.Controls.Dock.Right);row.Children.Add(toggle);
                foreach(int dir in new[]{1,-1}){
                    var move=KeyButton(dir==1?"下移":"上移",()=>{prefs.Move(option,dir);redraw();},26,26,dir==1?"\uE70D":"\uE70E");
                    move.Margin=new Thickness(0,0,5,0);DockPanel.SetDock(move,System.Windows.Controls.Dock.Right);row.Children.Add(move);
                }
                var glyph=IslandGlyph(option.Glyph,option.Color,16);glyph.Margin=new Thickness(0,0,9,0);row.Children.Add(glyph);
                row.Children.Add(Label(option.Name,13));list.Children.Add(row);
            }
            scroll.ScrollToVerticalOffset(old);
        };
        redraw();return scroll;
    }
}
