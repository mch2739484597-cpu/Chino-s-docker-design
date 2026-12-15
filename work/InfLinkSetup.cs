using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Windows.Media.Control;
using Path=System.IO.Path;

// The same settings window runs inside Chino and in the standalone helper.
// Only the original interactive setup wizard installs the manager.
internal sealed class InfLinkSetup : Window {
#if STANDALONE_INFLINK
    [STAThread] static int Main(){
        var app=new Application();
        return app.Run(new InfLinkSetup());
    }
#endif
    const string Repo="https://github.com/apoint123/inflink-rs";
    const string Manager="https://github.com/std-microblock/chromatic/wiki/使用说明";
    internal const string Wizard="Chino.NetEase.3.1.45.x64.Setup.exe";
    const string DefaultProfile=@"C:\betterncm";
    const string Advice="安装后请完全退出并重新打开网易云音乐，再播放一首歌检查进度。";
    static InfLinkSetup active;
    internal static void Open(){
        if(active==null){
            active=new InfLinkSetup();
            active.Closed+=delegate{active=null;};
            active.Show();
        }
        active.WindowState=WindowState.Normal;active.Activate();
    }
    readonly Brush dim=Ink("#ABB3C8"),blue=Ink("#87C7FF"),mint=Ink("#72E6C4"),warm=Ink("#FFCC86");
    readonly StackPanel main=new StackPanel{Margin=new Thickness(24,22,24,21)};
    readonly TextBlock host,label,timeline,notice;
    readonly Button install,disable,refresh,choose;
    readonly CheckBox accelerate;
    readonly TextBlock route;
    readonly DispatcherTimer timer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(2)};
    bool closed,working,reading,profileChosen;
    string home,installed;
    Plan plan;
    GlobalSystemMediaTransportControlsSessionManager media;
    static SolidColorBrush Ink(string color){
        var brush=new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));brush.Freeze();return brush;
    }
    static TextBlock Line(string text,double font,Brush color,bool bold=false){
        return new TextBlock{Text=text,FontSize=font,Foreground=color,TextWrapping=TextWrapping.Wrap,
            FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal,VerticalAlignment=VerticalAlignment.Center};
    }
    Button Make(string text,Action click,bool primary=false){
        var bg=primary?Ink("#9AD3FF"):Ink("#2A303E");
        var button=new Button{Content=text,Padding=new Thickness(13,7,13,7),Margin=new Thickness(0,0,7,0),
            Foreground=primary?Ink("#101826"):Ink("#EFF4FA"),Background=bg,FontSize=13,
            FontWeight=FontWeights.SemiBold,Cursor=System.Windows.Input.Cursors.Hand};
        var edge=new FrameworkElementFactory(typeof(Border));
        edge.SetValue(Border.CornerRadiusProperty,new CornerRadius(10));
        edge.SetValue(Border.BackgroundProperty,new TemplateBindingExtension(Control.BackgroundProperty));
        edge.SetValue(Border.PaddingProperty,new TemplateBindingExtension(Control.PaddingProperty));
        var presenter=new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetValue(HorizontalAlignmentProperty,HorizontalAlignment.Center);
        presenter.SetValue(VerticalAlignmentProperty,VerticalAlignment.Center);
        edge.AppendChild(presenter);
        var t=new ControlTemplate(typeof(Button)){VisualTree=edge};
        foreach(var pair in new[]{Tuple.Create(IsMouseOverProperty,true,.84),Tuple.Create(IsEnabledProperty,false,.48)}){
            var tr=new Trigger{Property=pair.Item1,Value=pair.Item2};
            tr.Setters.Add(new Setter(OpacityProperty,pair.Item3));t.Triggers.Add(tr);
        }
        button.Template=t;button.Click+=delegate{click();};return button;
    }
    void Bar(params UIElement[] children){
        var wrap=new WrapPanel{Margin=new Thickness(0,6,0,6)};
        foreach(var b in children)wrap.Children.Add(b);main.Children.Add(wrap);
    }
    TextBlock Card(string name){
        var p=new StackPanel();p.Children.Add(Line(name,12,dim,true));
        var v=Line("正在检查…",14,Brushes.White);v.Margin=new Thickness(0,5,0,0);p.Children.Add(v);
        main.Children.Add(new Border{Background=Ink("#1E2430"),CornerRadius=new CornerRadius(13),Child=p,
            Margin=new Thickness(0,4,0,4),Padding=new Thickness(14,11,14,11)});
        return v;
    }
    InfLinkSetup(){
        Title="网易云音乐联动  ·  Chino";
        Width=Math.Min(500,Math.Max(1,SystemParameters.WorkArea.Width-8));
        SizeToContent=SizeToContent.Height;MaxHeight=Math.Max(1,SystemParameters.WorkArea.Height-8);
        ResizeMode=ResizeMode.CanMinimize;
        FontFamily=new FontFamily("Microsoft YaHei UI, Segoe UI");Background=Ink("#10141D");
        WindowStartupLocation=WindowStartupLocation.CenterScreen;
        GlassScroll.Apply(Resources,false);
        Content=new ScrollViewer{Content=main,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        ShelfLayout.FitDialog(this,(FrameworkElement)Content,new Size(500,MaxHeight),true);
        main.Children.Add(Line("CHINO    /    音乐联动",12,blue,true));
        var title=Line("网易云音乐实时进度",23,Brushes.White,true);
        title.Margin=new Thickness(0,5,0,10);main.Children.Add(title);
        host=Card("01   网易云音乐与 BetterNCM");
        label=Card("02   InfLink-rs  3.4.0");
        timeline=Card("03   Windows 媒体会话");
        accelerate=new CheckBox{Content="GitHub 下载加速",Foreground=Brushes.White,FontWeight=FontWeights.SemiBold,
            FontSize=13,IsChecked=DockUpdates.Network().Accelerate,Margin=new Thickness(1,10,0,3),VerticalContentAlignment=VerticalAlignment.Center};
        main.Children.Add(accelerate);
        route=Line("",12,dim);main.Children.Add(route);
        accelerate.Click+=delegate{RouteCaption();};RouteCaption();
        notice=Line("",12.5,dim);
        notice.Margin=new Thickness(1,9,1,8);main.Children.Add(notice);
        install=Make("下载并安装",Install,true);
        refresh=Make("重新检测",()=>{Say("",dim);Scan();});
        disable=Make("停用此版本",()=>Disable());
        choose=Make("选择数据目录",Choose);
        install.IsEnabled=disable.IsEnabled=false;
        Bar(install,refresh,disable);
        Bar(Make("BetterNCM 说明",()=>Visit(Manager)),Make("插件主页",()=>Visit(Repo)),choose);
        Loaded+=delegate{Scan();timer.Start();};
        timer.Tick+=delegate{CheckMedia();};
        Closing+=(s,e)=>{if(working){e.Cancel=true;Say("请先完成或取消当前操作。",dim);}};
        Closed+=delegate{closed=true;timer.Stop();media=null;};
    }
    void RouteCaption(){
        route.Text=(accelerate.IsChecked==true?"自动测速 · GitHub / GH-Proxy / GHFast":"仅使用 GitHub 官方线路")+
            "\n默认沿用「自动更新」，本次选择仅对联动组件生效。";
    }
    void Say(string s,Brush color){notice.Text=s;notice.Foreground=color;}
    void Visit(string url){
        try{Process.Start(new ProcessStartInfo(url){UseShellExecute=true});}catch(Exception){Say("无法打开网页。请访问 "+url,warm);}
    }
    static bool Verified(string path){return MusicComponents.Plugin.Matches(path);}
    static string ProfilePath(){
        string p=Environment.GetEnvironmentVariable("BETTERNCM_PROFILE",EnvironmentVariableTarget.User);
        if(String.IsNullOrWhiteSpace(p))p=Environment.GetEnvironmentVariable("BETTERNCM_PROFILE",EnvironmentVariableTarget.Machine);
        if(String.IsNullOrWhiteSpace(p))p=Environment.GetEnvironmentVariable("BETTERNCM_PROFILE");
        return String.IsNullOrWhiteSpace(p)?DefaultProfile:Environment.ExpandEnvironmentVariables(p.Trim().Trim('"'));
    }
    static string ValidateHome(string value){
        if(String.IsNullOrWhiteSpace(value)||!Path.IsPathRooted(value)||value.Length<4||value[1]!=':'||value[2]!='\\')
            throw new IOException("请选择本机的 BetterNCM 数据目录。");
        var p=Path.GetFullPath(value).TrimEnd('\\');
        if(p.Length<4||p.IndexOf(':',2)>=0||new DriveInfo(Path.GetPathRoot(p)).DriveType!=DriveType.Fixed)
            throw new IOException("仅支持本机磁盘上的 BetterNCM 数据目录。");
        for(var d=new DirectoryInfo(Path.Combine(p,"plugins"));d!=null;d=d.Parent)
            if(d.Exists&&(d.Attributes&FileAttributes.ReparsePoint)!=0)throw new IOException("目录含链接，请选择原始数据目录。");
        return p;
    }
    void Choose(){
        if(working)return;
        using(var pick=new System.Windows.Forms.FolderBrowserDialog{Description="选择 BetterNCM 数据目录（包含 plugins 文件夹）",ShowNewFolderButton=false}){
            if(pick.ShowDialog()!=System.Windows.Forms.DialogResult.OK)return;
            if(!Directory.Exists(Path.Combine(pick.SelectedPath,"plugins"))){Say("目录内缺少 plugins 文件夹。",warm);return;}
            profileChosen=true;home=pick.SelectedPath;Say("",dim);Scan();
        }
    }
    static string Client(){
        foreach(var p in Process.GetProcessesByName("cloudmusic"))using(p)try{
            var path=p.MainModule.FileName;
            if(FileVersionInfo.GetVersionInfo(path).CompanyName.IndexOf("NetEase",StringComparison.OrdinalIgnoreCase)>=0)return path;
        }catch(Exception){}
        if(File.Exists(StandardClient()))return StandardClient();
        foreach(var sf in new[]{Environment.SpecialFolder.ProgramFiles,Environment.SpecialFolder.ProgramFilesX86,Environment.SpecialFolder.LocalApplicationData}){
            string path=Path.Combine(Environment.GetFolderPath(sf),@"NetEase\CloudMusic\cloudmusic.exe");
            if(File.Exists(path))return path;
        }
        return null;
    }
    static string StandardClient(){
        var root=Environment.GetEnvironmentVariable("ProgramW6432");
        if(String.IsNullOrEmpty(root))root=Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        return Path.Combine(root,@"NetEase\CloudMusic\cloudmusic.exe");
    }
    internal enum ActionKind { None, Full, Plugin, Restore }
    internal sealed class Plan {
        internal string Home,Client,Host,Plugin,Summary,Hint;
        internal bool VerifiedPlugin,VerifiedManager;
        internal ActionKind Kind;
        internal string PathName {get{return Path.Combine(Home,"plugins","InfLink-rs.plugin");}}
    }
    static bool SamePath(string a,string b){return String.Equals(a,b,StringComparison.OrdinalIgnoreCase);}
    static Plan Inspect(string custom){
        string folder=ValidateHome(custom??ProfilePath());
        string client=Client();
        bool compatible=false,manager=false,other=false;
        string version=null;
        if(client!=null){
            version=FileVersionInfo.GetVersionInfo(client).ProductVersion;
            var file=Path.Combine(Path.GetDirectoryName(client),"msimg32.dll");
            manager=MusicComponents.Manager.Matches(file);
            other=!manager&&File.Exists(file);
            if(!manager&&!other&&Environment.Is64BitOperatingSystem&&SamePath(client,StandardClient())&&
                SamePath(folder,DefaultProfile)&&SamePath(ValidateHome(ProfilePath()),DefaultProfile)&&
                version=="3.1.45.205680"){
                using(var f=File.OpenRead(client))compatible=DockUpdates.Digest(f)==MusicComponents.ClientHash;
            }
        }
        return MakePlan(folder,client,version,manager,other,compatible,custom!=null);
    }
    internal static Plan MakePlan(string folder,string client,string version,bool manager,bool other,bool compatible,bool chosen){
        var p=new Plan{Home=folder,Client=client,VerifiedManager=manager};
        p.Host=client==null?"未找到网易云音乐，请启动后重新检测":version+"   ·   "+
            (manager?"BetterNCM 1.3.4 已安装":other?"发现其他扩展，未确认管理器版本":"尚未安装 BetterNCM");
        var dir=Path.GetDirectoryName(p.PathName);
        bool ok=p.VerifiedPlugin=Verified(p.PathName);
        bool conflict=Directory.Exists(dir)&&Directory.EnumerateFiles(dir,"*.plugin").Any(f=>
            Path.GetFileName(f).Replace("-","").IndexOf("inflink",StringComparison.OrdinalIgnoreCase)>=0&&
            (!ok||!SamePath(f,p.PathName)));
        var saved=p.PathName+".disabled";
        bool restore=!ok&&Verified(saved);
        p.Plugin=(conflict?"检测到其他版本，将保留原文件":ok?"已安装并通过校验":restore?"已停用，可恢复":"尚未安装")+"   ·   "+dir;
        if(client==null){p.Summary="未检测到客户端";p.Hint="请先安装或打开 Windows 版网易云音乐。";}
        else if(conflict||(!ok&&!restore&&File.Exists(saved))){
            p.Summary="检查已有插件";p.Hint="检测到其他版本的 InfLink。请先在 BetterNCM 中检查，已有文件不会被覆盖。";
        }else if(manager&&ok){
            p.Summary="已安装 · 查看进度";p.Hint="两个组件均已安装。可通过上方媒体会话确认歌曲是否支持后台跳转。";
        }else if(other&&!chosen){
            p.Summary="检查已有扩展";p.Hint="为保留现有扩展，已停止自动安装。如果已在使用其他版本的 BetterNCM，请选择它的数据目录。";
        }else if(manager||(chosen&&Directory.Exists(dir))){
            p.Summary=ok?"已检测到插件":restore?"已停用 · 恢复":"缺少插件 · 下载";
            if(!ok)p.Kind=restore?ActionKind.Restore:ActionKind.Plugin;
            p.Hint=manager?"联动插件由 BetterNCM 加载。"+Advice:"已选择自定义数据目录，请先确认 BetterNCM 正在使用此目录。";
        }else if(restore){
            p.Summary="已停用 · 恢复";p.Kind=ActionKind.Restore;p.Hint="先恢复已停用的 InfLink-rs，再根据检测结果安装管理器。";
        }else if(compatible){
            p.Kind=ActionKind.Full;
            p.Summary=ok?"缺少管理器 · 下载":"未安装 · 下载";
            p.Hint="可使用安装向导。BetterNCM 1.3.4 已存档且未签名，InfLink-rs 上游测试至 3.1.41。需要管理员确认。";
        }else{
            p.Summary="查看适配说明";p.Hint="完整安装仅适配默认路径下的网易云 3.1.45.205680 x64。已使用 BetterNCM 时，请选择它的数据目录。";
        }
        return p;
    }
    internal static async void StatusText(TextBlock target){
        try{
            Plan value=await Task.Run(()=>Inspect(null));
            target.Text=value.Summary;
        }catch(Exception){target.Text="查看安装状态";}
    }
    bool scanning;
    async void Scan(){
        if(working||scanning||closed)return;
        scanning=true;install.IsEnabled=disable.IsEnabled=refresh.IsEnabled=choose.IsEnabled=false;
        try{
            string custom=profileChosen?home:null;
            plan=await Task.Run(()=>Inspect(custom));
            if(closed)return;
            home=plan.Home;installed=plan.PathName;
            host.Text=plan.Host;label.Text=plan.Plugin;
            install.Content=plan.Kind==ActionKind.Full?(plan.VerifiedPlugin?"安装 BetterNCM":"下载并安装联动组件"):
                plan.Kind==ActionKind.Restore?"恢复 InfLink-rs":"安装 InfLink-rs";
            install.Visibility=plan.Kind==ActionKind.None?Visibility.Collapsed:Visibility.Visible;
            install.IsEnabled=plan.Kind!=ActionKind.None;
            disable.Visibility=plan.VerifiedPlugin?Visibility.Visible:Visibility.Collapsed;
            disable.IsEnabled=plan.VerifiedPlugin&&!File.Exists(installed+".disabled");
            if(notice.Text.Length==0)Say(plan.Hint,plan.Kind==ActionKind.None&&!plan.VerifiedPlugin?warm:dim);
        }catch(Exception e){
            plan=null;host.Text="未完成检测";label.Text=e.Message;Say("请检查数据目录，或选择正确的 BetterNCM 目录后重试。",warm);
        }finally{scanning=false;refresh.IsEnabled=choose.IsEnabled=true;}
        CheckMedia();
    }
    void Busy(bool value){
        working=value;refresh.IsEnabled=choose.IsEnabled=accelerate.IsEnabled=!value;
        if(value)install.IsEnabled=disable.IsEnabled=false;
        else Scan();
    }
    // Run only the wizard built into this version. Keep its verified file locked
    // until it exits, including while Windows asks the user for elevation.
    static int RunWizard(string options){
        string dir=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "LumaDock","MusicSetup",Guid.NewGuid().ToString("N"));
        string path=Path.Combine(dir,Wizard);
        Directory.CreateDirectory(dir);
        bool created=false;
        try{
            using(var embedded=typeof(InfLinkSetup).Assembly.GetManifestResourceStream(Wizard)){
                if(embedded==null)throw new IOException("此构建缺少完整向导，请使用带安装向导的 Chino 发行包。");
                using(var output=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                    created=true;embedded.CopyTo(output);
                }
                embedded.Position=0;
                using(var locked=File.Open(path,FileMode.Open,FileAccess.Read,FileShare.Read)){
                    if(DockUpdates.Digest(locked)!=DockUpdates.Digest(embedded))throw new InvalidDataException("安装向导校验失败。");
                    using(var process=Process.Start(new ProcessStartInfo(path,options){UseShellExecute=true,WorkingDirectory=dir})){
                        if(process==null)throw new IOException("未能启动安装向导。");
                        process.WaitForExit();return process.ExitCode;
                    }
                }
            }
        }finally{
            try{if(created)File.Delete(path);Directory.Delete(dir);}catch(IOException){}catch(UnauthorizedAccessException){}
        }
    }
    async void Install(){
        if(working||scanning||plan==null||!install.IsEnabled)return;
        var request=plan;
        bool full=request.Kind==ActionKind.Full,restore=request.Kind==ActionKind.Restore;
        string question=full?"将打开联动安装向导，下载 BetterNCM 1.3.4"+(request.VerifiedPlugin?"，保留现有插件。":" 和 InfLink-rs 3.4.0。")+
            "\n\nBetterNCM 已存档且未签名。两个第三方组件会在网易云音乐内运行，InfLink-rs 作者仅测试至 3.1.41。需要管理员确认。":
            (restore?"将恢复已停用的 InfLink-rs 3.4.0。":"将从 GitHub 下载 InfLink-rs 3.4.0。")+
            "该插件会由 BetterNCM 在网易云内加载。\n\n"+installed;
        if(!restore)question+=accelerate.IsChecked==true?"\n\n将比较 GitHub、GH-Proxy 和 GHFast 的下载速度。":"\n\n仅使用 GitHub 官方线路。";
        if(MessageBox.Show(this,question+"\n\n继续吗？","网易云音乐联动",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
        Busy(true);
        string tmp=null;
        try{
            string custom=profileChosen?home:null;
            var current=await Task.Run(()=>Inspect(custom));
            if(current.Kind!=request.Kind||!SamePath(current.PathName,installed)||!SamePath(current.Client,request.Client)||
                request.VerifiedPlugin!=current.VerifiedPlugin)throw new IOException("检测结果有变化，请重新确认。");
            var network=DockUpdates.Network(accelerate.IsChecked==true);
            if(full){
                if(network.Accelerate)Say("正在比较 GitHub 和加速线路的速度…",blue);
                string args=await MusicComponents.WizardOptions(network,!request.VerifiedPlugin);
                Say("请在安装向导中核对组件和安装位置。",blue);
                int code=await Task.Run(()=>RunWizard(args));
                if(code!=0){Say("未完成安装。可重新检测，或更换线路后重试。",warm);return;}
                var check=await Task.Run(()=>Inspect(null));
                if(!check.VerifiedPlugin||!check.VerifiedManager||check.Kind!=ActionKind.None)
                    throw new IOException("请重新检测，确认管理器与插件是否都已安装。");
            }else if(restore){
                if(!Verified(installed+".disabled"))throw new IOException("原插件校验失败。");
                File.Move(installed+".disabled",installed);
            }else{
                string dir=Path.Combine(ValidateHome(home),"plugins");
                Directory.CreateDirectory(dir);
                string dest=Path.Combine(dir,Guid.NewGuid().ToString("N")+".tmp");
                tmp=dest;
                Say("正在下载 InfLink-rs…",blue);
                var progress=new Progress<string>(text=>{if(working)Say(text,blue);});
                await Task.Run(()=>MusicComponents.Plugin.Fetch(network,dest,((IProgress<string>)progress).Report));
                if(!Verified(dest))throw new IOException("插件校验失败，未安装。");
                ValidateHome(home);File.Move(dest,installed);tmp=null;
            }
            if(restore&&!current.VerifiedManager)
                Say("已恢复 InfLink-rs。请确认 BetterNCM 已安装，再重开网易云音乐。",warm);
            else Say("已完成校验。"+Advice,mint);
        }catch(System.ComponentModel.Win32Exception ex){
            Say(ex.NativeErrorCode==1223?"已取消安装。":"无法打开安装向导。"+ex.Message,warm);
        }catch(Exception ex){Say("未完成安装。"+ex.Message,warm);}
        finally{if(tmp!=null)try{File.Delete(tmp);}catch(IOException){}catch(UnauthorizedAccessException){} Busy(false);}
    }
    void Disable(){
        if(working||!disable.IsEnabled)return;
        if(MessageBox.Show(this,"停用助手检测到的 InfLink-rs 3.4.0？文件会保留，完全退出并重新启动网易云后生效。","停用插件",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
        try{
            ValidateHome(home);
            if(!Verified(installed))throw new IOException("插件版本已变更，未操作。");
            File.Move(installed,installed+".disabled");Say("已停用。请完全退出并重新启动网易云音乐。",mint);
        }catch(Exception e){Say(e.Message,warm);}
        Scan();
    }
    static string Stamp(TimeSpan n){return ((int)n.TotalMinutes)+":"+n.Seconds.ToString("00");}
    async void CheckMedia(){
        if(reading||closed)return;
        reading=true;
        try{
            if(media==null){
                var pending=GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
                try{
                    for(int i=0;i<60&&pending.Status==Windows.Foundation.AsyncStatus.Started;i++)await Task.Delay(50);
                    if(pending.Status!=Windows.Foundation.AsyncStatus.Completed)throw new TimeoutException();
                    media=pending.GetResults();
                }finally{
                    if(pending.Status==Windows.Foundation.AsyncStatus.Started)pending.Cancel();else pending.Close();
                }
            }
            string result="未检测到网易云会话，请先播放一首歌。";
            int best=0;
            foreach(var s in media.GetSessions()){
                string id=(s.SourceAppUserModelId??"").ToLowerInvariant();
                if(!id.Contains("cloudmusic")&&!id.Contains("inflink")&&!id.Contains("网易云音乐"))continue;
                var info=s.GetPlaybackInfo();var t=s.GetTimelineProperties();
                if(info==null||t==null)continue;
                bool fresh=info.PlaybackStatus!=GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing||
                    (DateTimeOffset.UtcNow-t.LastUpdatedTime).TotalSeconds<8;
                bool live=fresh&&t.EndTime>t.StartTime&&t.Position>=t.StartTime&&t.Position<=t.EndTime;
                bool seek=live&&info.Controls.IsPlaybackPositionEnabled&&t.MaxSeekTime>t.MinSeekTime;
                int rank=seek?3:live?2:1;
                if(rank<=best)continue;
                best=rank;
                result=live?Stamp(t.Position-t.StartTime)+"  /  "+Stamp(t.EndTime-t.StartTime)+(seek?"   ·   可在后台跳转":"   ·   仅提供位置"):
                    "已连接，暂未收到有效时间轴。";
            }
            timeline.Text=result;timeline.Foreground=best==3?mint:best==0?dim:warm;
        }catch(Exception){media=null;timeline.Text="无法读取媒体会话，稍后自动重试。";timeline.Foreground=warm;}
        finally{reading=false;}
    }
}
