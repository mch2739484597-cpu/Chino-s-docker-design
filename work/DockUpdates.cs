using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

internal static class DockUpdates {
    static readonly string product=FileVersionInfo.GetVersionInfo(Assembly.GetExecutingAssembly().Location).ProductVersion??"";
    internal static string CurrentLabel { get { return "v"+product.Replace("-beta."," 测试版 ").Replace("-beta"," 测试版"); } }
    internal static bool CanUpdate(Version current,Version candidate,bool official){
        // A stable GitHub build can supersede a beta with the same numeric version.
        return candidate>current || (official&&candidate==current&&(product.EndsWith("-beta",StringComparison.Ordinal)||product.Contains("-beta.")));
    }
    const string Key=@"Software\LumaDock\Updates";
    internal const string Package="Chino Docker design-Setup.exe";
    internal const string Index="ChinoDock.update";
    static readonly SemaphoreSlim checks=new SemaphoreSlim(1,1);
    static string status="可检查是否有新版本。";
    static GitHubUpdates.Release release;
    static event Action<string> Changed;
    static string Source(){return (string)Registry.GetValue(@"HKEY_CURRENT_USER\"+Key,"Source","")??"";}
    static bool Option(string name,bool fallback){return Convert.ToInt32(Registry.GetValue(@"HKEY_CURRENT_USER\"+Key,name,null)??(fallback?1:0))!=0;}
    static void Save(string name,object value){using(var k=Registry.CurrentUser.CreateSubKey(Key))k.SetValue(name,value);}
    internal static GitHubNetwork Network(bool? accelerate=null){
        object route=Registry.GetValue(@"HKEY_CURRENT_USER\"+Key,"OfficialRoute",0);
        return new GitHubNetwork(accelerate??Option("Accelerate",true),route is int?(int)route:0);
    }
    static void Report(string value){status=value;if(Changed!=null)Changed(value);}
    internal static async void Startup(){
        await Task.Delay(2500);
        while(true){
            if(Option("Check",true))await Check(null);
            await Task.Delay(TimeSpan.FromMinutes(30));
        }
    }
    static void ResetSource(string folder){
        Save("Source",folder);release=null;
        Report("更新来源已保存");
    }
    static string SourceLabel(){return Source().Length==0?"更新来源：GitHub 正式版":"更新来源："+Source();}
    internal static void AddSettings(StackPanel rows,Window window){
        var path=new TextBlock{Text=SourceLabel(),TextWrapping=TextWrapping.Wrap};
        var sources=new WrapPanel();
        var github=new Button{Content="使用 GitHub",Margin=new Thickness(0,0,6,0)};
        github.Click+=(s,e)=>ResetSource("");sources.Children.Add(github);
        var select=new Button{Content="选择可信更新文件夹…",HorizontalAlignment=HorizontalAlignment.Left};
        select.Click+=(s,e)=>{using(var pick=new System.Windows.Forms.FolderBrowserDialog{Description="选择发布者维护的本地或局域网更新目录。"}){
            if(pick.ShowDialog()==System.Windows.Forms.DialogResult.OK)ResetSource(pick.SelectedPath);
        }};
        sources.Children.Add(select);rows.Children.Add(path);rows.Children.Add(sources);
        foreach(var pair in new[]{Tuple.Create("Check","启动时及运行中自动检查新版本"),Tuple.Create("Download","发现新版本后自动后台下载更新包")}){
            string name=pair.Item1;
            var box=new CheckBox{Content=pair.Item2,IsChecked=Option(name,true),Margin=new Thickness(0,4,0,2)};
            box.Click+=(s,e)=>Save(name,box.IsChecked==true?1:0);rows.Children.Add(box);
        }
        var accelerate=new CheckBox{Content="自动选择 GitHub 下载加速线路",IsChecked=Option("Accelerate",true),Margin=new Thickness(0,4,0,2),
            ToolTip="比较 GitHub、GH-Proxy 和 GHFast 的实际下载速度，支持分段的线路可并行下载。"};
        accelerate.Click+=(s,e)=>Save("Accelerate",accelerate.IsChecked==true?1:0);rows.Children.Add(accelerate);
        var check=new Button{Content="立即检查",HorizontalAlignment=HorizontalAlignment.Left};
        check.Click+=async(s,e)=>{
            check.IsEnabled=false;
            try{await Check(window);}finally{check.IsEnabled=true;}
        };
        var actions=new WrapPanel();actions.Children.Add(check);
        var repair=new Button{Content="一键修复 GitHub 直连",Margin=new Thickness(6,0,0,0),
            ToolTip="检测版本接口和更新包，在 Dock 内保存可用的 GitHub 官方连接方式。"};
        var repairStatus=new TextBlock{TextWrapping=TextWrapping.Wrap,Opacity=.85,Visibility=Visibility.Collapsed};
        bool repairing=false;
        repair.Click+=async(s,e)=>{
            if(repairing)return;
            repairing=true;repair.IsEnabled=false;
            repairStatus.Text="正在检测 GitHub 官方版本接口与更新包直连…";repairStatus.Visibility=Visibility.Visible;
            try{
                var network=Network();
                int profile=await Task.Run(()=>network.Repair());
                if(!window.IsVisible||Source().Length!=0)return;
                Save("OfficialRoute",profile);
                string entry=(profile&2)!=0?"GitHub 附件 API":"GitHub Releases";
                repairStatus.Text=(profile&1)!=0?"直连验证通过，Dock 已保存官方线路 · "+entry:
                    "免代理直连未通过，已恢复可用的系统网络线路 · "+entry;
                RunLog.Event("update.repair","profile="+profile);
            }catch(Exception ex){
                if(window.IsVisible&&Source().Length==0)repairStatus.Text=ex.Message;
                RunLog.Error("update.repair.failed",ex);
            }finally{repairing=false;repair.IsEnabled=Source().Length==0;}
        };actions.Children.Add(repair);
        var details=new Button{Content="查看发布说明",Margin=new Thickness(6,0,0,0)};
        details.Click+=(s,e)=>{try{if(release!=null)Process.Start(new ProcessStartInfo(release.Page){UseShellExecute=true});}catch(Exception ex){Report(ex.Message);}};
        actions.Children.Add(details);rows.Children.Add(actions);
        var label=new TextBlock{Text=status,TextWrapping=TextWrapping.Wrap,Opacity=.8};
        Action<string> update=t=>{label.Text=t;path.Text=SourceLabel();
            bool online=Source().Length==0;accelerate.IsEnabled=online;repair.IsEnabled=online&&!repairing;
            if(!online)repairStatus.Visibility=Visibility.Collapsed;
            details.Visibility=release!=null?Visibility.Visible:Visibility.Collapsed;};
        update(status);Changed+=update;window.Closed+=(s,e)=>Changed-=update;rows.Children.Add(repairStatus);rows.Children.Add(label);
    }
    internal static string ReadIndex(string folder,out Version version){
        var lines=File.ReadAllLines(Path.Combine(folder,Index));
        if(lines.Length!=2||!Version.TryParse(lines[0],out version)||version.Revision<0||
            !System.Text.RegularExpressions.Regex.IsMatch(lines[1],@"\A[0-9A-Fa-f]{64}\z"))throw new InvalidDataException("无效的更新清单");
        return lines[1].ToUpperInvariant();
    }
    internal static string Digest(Stream file){using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(file)).Replace("-","");}
    internal static string Download(string folder,Version version,string hash,string cache){
        Directory.CreateDirectory(cache);
        string final=Path.Combine(cache,version+"-"+hash+".exe");
        if(File.Exists(final)){using(var file=File.OpenRead(final)){Version cached;
            if(Digest(file)==hash&&Version.TryParse(FileVersionInfo.GetVersionInfo(final).FileVersion,out cached)&&cached==version)return final;}}
        string temp=Path.Combine(cache,Guid.NewGuid()+".tmp");
        try{
            File.Copy(Path.Combine(folder,Package),temp);
            using(var file=File.OpenRead(temp)){if(Digest(file)!=hash)throw new InvalidDataException("安装包校验失败");}
            Version binary;
            if(!Version.TryParse(FileVersionInfo.GetVersionInfo(temp).FileVersion.Trim(),out binary)||binary!=version)
                throw new InvalidDataException("安装包版本与清单不一致");
            if(File.Exists(final))File.Replace(temp,final,null);else File.Move(temp,final);
            return final;
        }finally{if(File.Exists(temp))File.Delete(temp);}
    }
    static string InstallScope(string dir){
        foreach(var root in new[]{Registry.CurrentUser,Registry.LocalMachine}){
            foreach(var view in new[]{RegistryView.Registry32,RegistryView.Registry64}){
                using(var hive=RegistryKey.OpenBaseKey(root==Registry.CurrentUser?RegistryHive.CurrentUser:RegistryHive.LocalMachine,view))
                using(var k=hive.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\LumaDock_is1")){
                    if(k!=null&&String.Equals(((string)k.GetValue("InstallLocation","")).TrimEnd('\\'),dir,StringComparison.OrdinalIgnoreCase))
                        return root==Registry.CurrentUser?"/CURRENTUSER":"/ALLUSERS";
                }
            }
        }
        return null;
    }
    static bool ConfirmUpdate(Window owner,Version current,Version next){
        var dialog=new Window{Owner=owner,Title="发现新版本",SizeToContent=SizeToContent.Height,Width=340,
            WindowStartupLocation=WindowStartupLocation.CenterOwner,ResizeMode=ResizeMode.NoResize,
            ShowInTaskbar=false,FontFamily=owner.FontFamily,Background=owner.Background,Foreground=owner.Foreground};
        foreach(var styles in owner.Resources.MergedDictionaries)dialog.Resources.MergedDictionaries.Add(styles);
        var panel=new StackPanel{Margin=new Thickness(18)};
        dialog.Content=panel;
        panel.Children.Add(new TextBlock{Text="更新至 v"+next.ToString(3)+"？",FontSize=18,FontWeight=FontWeights.SemiBold});
        panel.Children.Add(new TextBlock{Text="当前版本 "+CurrentLabel+"。更新后 Dock 将重新启动。",
            TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,8,0,16)});
        var actions=new WrapPanel{HorizontalAlignment=HorizontalAlignment.Right};
        var later=new Button{Content="暂不更新",IsCancel=true,MinWidth=76};
        later.Click+=(s,e)=>dialog.DialogResult=false;
        var install=new Button{Content="更新并重启 Dock",Margin=new Thickness(8,0,0,0)};
        install.Click+=(s,e)=>dialog.DialogResult=true;
        actions.Children.Add(later);actions.Children.Add(install);panel.Children.Add(actions);
        dialog.Loaded+=(s,e)=>later.Focus();
        return dialog.ShowDialog()==true;
    }
    static async Task Check(Window owner){
        bool background=owner==null;
        string folder=Source();
        if(background){if(!checks.Wait(0))return;}else await checks.WaitAsync();
        try{
            Func<bool> active=()=>Source()==folder&&(background?Option("Check",true):owner.IsVisible);
            if(!active())return;
            RunLog.Event("update.check");Report("正在检查更新…");
            GitHubUpdates.Release remote=null;
            var network=folder.Length==0?Network():null;
            Version version=null;
            string hash=null;
            if(folder.Length==0){
                remote=await Task.Run(()=>network.Latest());version=remote.Version;
            }else hash=await Task.Run(()=>ReadIndex(folder,out version));
            if(!active())return;
            var current=new Version(FileVersionInfo.GetVersionInfo(Assembly.GetExecutingAssembly().Location).FileVersion.Trim());
            if(!CanUpdate(current,version,remote!=null)){release=null;Report("当前为 "+CurrentLabel+"，暂无新版。");return;}
            release=remote;
            if(remote!=null&&remote.Windows==null){Report("发现新版，发布者尚未上传 Windows 更新包");return;}
            Report("可更新至 v"+version.ToString(3));
            if(background){
                if(!Option("Download",true))return;
            }else if(!ConfirmUpdate(owner,current,version)||!active())return;
            Report("正在准备更新包 v"+version.ToString(3));
            string cache=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"LumaDock","Updates");
            var ui=System.Windows.Threading.Dispatcher.CurrentDispatcher;
            bool downloading=true;
            Action<string> progress=text=>ui.BeginInvoke(new Action(()=>{if(downloading&&active())Report(text);}));
            string file;
            try{file=await Task.Run(()=>remote==null?Download(folder,version,hash,cache):GitHubUpdates.Prepare(remote,cache,network,progress,out hash));}
            finally{downloading=false;}
            RunLog.Event("update.package-verified","version="+version);
            if(!active())return;
            if(background){Report("新版 v"+version.ToString(3)+" 已准备好，点「立即检查」可选择更新。");return;}
            string dir=AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\'),scope=InstallScope(dir);
            if(scope==null)scope="/CURRENTUSER /PORTABLEUPDATE=1 /PORTABLEARCH="+(IntPtr.Size==8?"64":"32");
            // Keep the verified bytes locked against replacement until Setup opens them.
            using(var locked=File.Open(file,FileMode.Open,FileAccess.Read,FileShare.Read)){
                if(await Task.Run(()=>Digest(locked))!=hash)throw new InvalidDataException("本地安装包校验失败");
                if(!active())return;
                using(Process.Start(new ProcessStartInfo(file,scope+" /VERYSILENT /SUPPRESSMSGBOXES /NORESTART /KEEPSETTINGS=1 /DIR=\""+dir+"\""){UseShellExecute=true})){}
            }
            RunLog.Event("update.installer.started");Report("安装程序已启动");
        }catch(Exception ex){RunLog.Error("update.failed",ex);Report("更新未完成："+ex.Message);
        }finally{checks.Release();}
    }
}
