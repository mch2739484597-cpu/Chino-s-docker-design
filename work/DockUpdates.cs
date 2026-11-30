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
    const string Key=@"Software\LumaDock\Updates";
    const string Package="Chino Docker design-Setup.exe";
    const string Index="ChinoDock.update";
    static int busy;
    static string status="请选择你信任的本地更新目录或局域网共享文件夹。";
    static event Action<string> Changed;
    static string Source(){return (string)Registry.GetValue(@"HKEY_CURRENT_USER\"+Key,"Source","")??"";}
    static bool Option(string name,bool fallback){return Convert.ToInt32(Registry.GetValue(@"HKEY_CURRENT_USER\"+Key,name,null)??(fallback?1:0))!=0;}
    static void Save(string name,object value){using(var k=Registry.CurrentUser.CreateSubKey(Key))k.SetValue(name,value);}
    static void Report(string value){status=value;if(Changed!=null)Changed(value);}
    internal static async void Startup(){
        await Task.Delay(2500);
        if(Option("Check",true)&&Source().Length!=0)await Check();
    }
    internal static void AddSettings(StackPanel rows,Window window){
        rows.Children.Add(new TextBlock{Text="自动更新",FontSize=18,FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,12,0,2)});
        var path=new TextBlock{Text=Source(),TextWrapping=TextWrapping.Wrap};
        var select=new Button{Content="选择可信更新文件夹…",HorizontalAlignment=HorizontalAlignment.Left};
        select.Click+=(s,e)=>{using(var pick=new System.Windows.Forms.FolderBrowserDialog{Description="选择发布者维护的目录。启用静默安装后将运行其中的新版本安装包。"}){
            if(pick.ShowDialog()==System.Windows.Forms.DialogResult.OK){Save("Source",pick.SelectedPath);path.Text=pick.SelectedPath;Report("更新目录已保存");}
        }};
        rows.Children.Add(select);rows.Children.Add(path);
        foreach(var pair in new[]{Tuple.Create("Check","启动时自动检查新版本"),Tuple.Create("Download","发现新版本后自动后台下载更新包"),Tuple.Create("Install","下载完成后自动静默安装并重启软件")}){
            string name=pair.Item1;
            var box=new CheckBox{Content=pair.Item2,IsChecked=Option(name,name!="Install"),Margin=new Thickness(0,4,0,2)};
            box.Click+=(s,e)=>Save(name,box.IsChecked==true?1:0);rows.Children.Add(box);
        }
        var check=new Button{Content="立即检查",HorizontalAlignment=HorizontalAlignment.Left};
        check.Click+=async(s,e)=>await Check();rows.Children.Add(check);
        var label=new TextBlock{Text=status,TextWrapping=TextWrapping.Wrap,Opacity=.8};
        Action<string> update=t=>label.Text=t;Changed+=update;window.Closed+=(s,e)=>Changed-=update;rows.Children.Add(label);
    }
    static string Digest(Stream file){using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(file)).Replace("-","");}
    static string Download(string folder,Version version,string hash,string cache){
        Directory.CreateDirectory(cache);
        string final=Path.Combine(cache,version+"-"+hash+".exe");
        if(File.Exists(final)){using(var file=File.OpenRead(final)){if(Digest(file)==hash)return final;}}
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
    static async Task Check(){
        if(Interlocked.Exchange(ref busy,1)!=0)return;
        try{
            string folder=Source();
            if(String.IsNullOrWhiteSpace(folder)){Report("请先选择可信更新目录");return;}
            RunLog.Event("update.check");Report("正在检查更新…");
            var lines=await Task.Run(()=>File.ReadAllLines(Path.Combine(folder,Index)));
            Version version;
            if(lines.Length!=2||!Version.TryParse(lines[0],out version)||version.Revision<0||
                !System.Text.RegularExpressions.Regex.IsMatch(lines[1],@"\A[0-9A-Fa-f]{64}\z"))throw new InvalidDataException("无效的更新清单");
            string hash=lines[1].ToUpperInvariant();
            var current=new Version(FileVersionInfo.GetVersionInfo(Assembly.GetExecutingAssembly().Location).FileVersion.Trim());
            if(version<=current){Report("当前已是最新版本 "+current);return;}
            if(Source()!=folder)return;
            if(!Option("Download",true)){Report("发现新版本 "+version+"，可从更新目录安装");return;}
            Report("正在后台下载 "+version);
            string cache=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"LumaDock","Updates");
            string file=await Task.Run(()=>Download(folder,version,hash,cache));
            RunLog.Event("update.package-verified","version="+version);
            if(Source()!=folder)return;
            Report("更新包已校验并保存到 "+file);
            if(!Option("Install",false))return;
            string dir=AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\'),scope=InstallScope(dir);
            if(scope==null)scope="/CURRENTUSER /PORTABLEUPDATE=1 /PORTABLEARCH="+(IntPtr.Size==8?"64":"32");
            // Keep the verified bytes locked against replacement until Setup opens them.
            using(var locked=File.Open(file,FileMode.Open,FileAccess.Read,FileShare.Read)){
                if(await Task.Run(()=>Digest(locked))!=hash)throw new InvalidDataException("本地安装包校验失败");
                if(Source()!=folder||!Option("Install",false))return;
                using(Process.Start(new ProcessStartInfo(file,scope+" /VERYSILENT /SUPPRESSMSGBOXES /NORESTART /KEEPSETTINGS=1 /DIR=\""+dir+"\""){UseShellExecute=true})){}
            }
            RunLog.Event("update.installer.started");Report("安装程序已启动");
        }catch(Exception ex){RunLog.Error("update.failed",ex);Report("更新未完成："+ex.Message);}finally{Interlocked.Exchange(ref busy,0);}
    }
}
