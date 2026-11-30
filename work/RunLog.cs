using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading;
using Microsoft.Win32;

internal static class RunLog {
    const string Key=@"Software\LumaDock\Diagnostics";
    const int Generations=5, Limit=512*1024, MaxPending=256;
    internal static readonly string Folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"LumaDock","Logs");
    internal static readonly string Version=FileVersionInfo.GetVersionInfo(typeof(RunLog).Assembly.Location).FileVersion.Trim();
    static readonly object gate=new object();
    static readonly Queue<string> pending=new Queue<string>();
    static readonly UTF8Encoding utf8=new UTF8Encoding(false);
    static readonly int pid=Process.GetCurrentProcess().Id;
    static bool scheduled;
    static int dropped;
    static volatile bool enabled;
    internal static bool Enabled {get{return enabled;}}
    static string LogFile(int i){return Path.Combine(Folder,i==0?"dock.log":"dock."+i+".log");}
    static string Context(){return "version="+Version+" os="+Environment.OSVersion.Version+" arch="+(IntPtr.Size==8?"x64":"x86")+" clr="+Environment.Version;}
    internal static void Initialize(){
        try{using(var key=Registry.CurrentUser.OpenSubKey(Key))enabled=key!=null&&Equals(key.GetValue("Enabled"),1);}
        catch(UnauthorizedAccessException){enabled=false;}catch(System.Security.SecurityException){enabled=false;}catch(IOException){enabled=false;}
    }
    internal static void SetEnabled(bool value){
        if(value)WithFiles(delegate{Directory.CreateDirectory(Folder);using(File.Open(LogFile(0),FileMode.Append,FileAccess.Write,FileShare.ReadWrite)){}});
        using(var key=Registry.CurrentUser.CreateSubKey(Key))key.SetValue("Enabled",value?1:0,RegistryValueKind.DWord);
        lock(gate){enabled=value;}
        if(value)Event("diagnostics.enabled",Context());else Flush();
    }
    internal static void Started(){Event("session.started",Context());}
    internal static void Event(string code,string detail=""){
        if(!enabled)return;
        lock(gate){
            if(!enabled)return;
            if(pending.Count>=MaxPending){dropped++;return;}
            pending.Enqueue(Line(code,detail));
            if(!scheduled){scheduled=true;ThreadPool.QueueUserWorkItem(delegate{Flush();});}
        }
    }
    static string Line(string code,string detail){
        return DateTime.UtcNow.ToString("O",CultureInfo.InvariantCulture)+" pid="+pid+" "+code+" "+detail+Environment.NewLine;
    }
    internal static void Error(string code,Exception error){
        if(!enabled||error==null)return;
        var cause=error.GetBaseException();
        var detail=new StringBuilder(cause.GetType().FullName+" hr=0x"+cause.HResult.ToString("X8"));
        var frames=new StackTrace(cause,false).GetFrames();
        if(frames!=null)foreach(var frame in frames){
            var m=frame.GetMethod();
            if(m!=null&&m.DeclaringType!=null&&m.Module.Assembly==typeof(RunLog).Assembly){
                detail.Append(" ").Append(m.DeclaringType.Name).Append(".").Append(m.Name);
                if(detail.Length>400)break;
            }
        }
        Event(code,detail.ToString());
    }
    static void WithFiles(Action action){
        using(var mutex=new Mutex(false,@"Local\ChinoDock.Diagnostics.Files")){
            try{if(!mutex.WaitOne(1500))throw new IOException("日志文件正在使用，请稍后重试。");}catch(AbandonedMutexException){}
            try{action();}finally{mutex.ReleaseMutex();}
        }
    }
    // The worker owns disk I/O. Producers only enqueue under gate.
    static readonly object writer=new object();
    internal static void Flush(){
        lock(writer){
            string[] lines;
            lock(gate){
                if(dropped>0){pending.Enqueue(Line("diagnostics.dropped","count="+dropped));dropped=0;}
                lines=pending.ToArray();pending.Clear();scheduled=false;
            }
            if(lines.Length==0)return;
            try{WithFiles(delegate{
                Directory.CreateDirectory(Folder);
                var file=new FileInfo(LogFile(0));
                string block=String.Concat(lines);
                if(file.Exists&&file.Length+utf8.GetByteCount(block)>Limit){
                    File.Delete(LogFile(Generations-1));
                    for(int i=Generations-2;i>=0;i--)if(File.Exists(LogFile(i)))File.Move(LogFile(i),LogFile(i+1));
                }
                File.AppendAllText(LogFile(0),block,utf8);
            });}catch(IOException){}catch(UnauthorizedAccessException){}
        }
    }
    internal static void Export(string destination){
        string target=Path.GetFullPath(destination);
        if(target.StartsWith(Folder+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))
            throw new IOException("请将报告保存到日志目录以外的位置。");
        Flush();
        var report=new StringBuilder("Chino Docker design diagnostic report (UTC)"+Environment.NewLine+Context()+Environment.NewLine);
        bool found=false;
        WithFiles(delegate{
            for(int i=Generations-1;i>=0;i--)if(File.Exists(LogFile(i))){
                var content=File.ReadAllText(LogFile(i),utf8);
                if(content.Length!=0){report.Append(content);found=true;}
            }
        });
        if(!found)throw new IOException("还没有运行日志。请先开启记录并重现问题。");
        string staged=target+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            File.WriteAllText(staged,report.ToString(),utf8);
            if(File.Exists(target))File.Replace(staged,target,null);else File.Move(staged,target);
        }finally{if(File.Exists(staged))File.Delete(staged);}
    }
}
