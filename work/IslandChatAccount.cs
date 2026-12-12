using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

// Only use the MSIX-installed OpenAI client. A matching shortcut or an arbitrary
// codex.exe on PATH is not evidence that the ChatGPT account channel is available.
internal static class IslandChatAccount {
    const string Package="OpenAI.Codex_";
    const string Publisher="__2p2nqsd0c76g0";
    const string Repo=@"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages";
    static readonly Encoding UTF8=new UTF8Encoding(false);
    internal static string Find(){
        try{
            var programs=Environment.GetEnvironmentVariable("ProgramW6432")??Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            string apps=Path.GetFullPath(Path.Combine(programs,"WindowsApps"));
            using(var store=RegistryKey.OpenBaseKey(RegistryHive.CurrentUser,RegistryView.Registry64))
            using(var packages=store.OpenSubKey(Repo)){
                if(packages==null)return null;
                foreach(string id in packages.GetSubKeyNames().Where(x=>x.StartsWith(Package,StringComparison.OrdinalIgnoreCase)&&
                    x.EndsWith(Publisher,StringComparison.OrdinalIgnoreCase)).OrderByDescending(x=>x)){
                    using(var entry=packages.OpenSubKey(id)){
                        string dir=entry==null?null:entry.GetValue("PackageRootFolder") as string;
                        if(String.IsNullOrEmpty(dir)||!String.Equals(Path.GetFullPath(dir),Path.Combine(apps,id),StringComparison.OrdinalIgnoreCase))continue;
                        string cli=Path.Combine(dir,@"app\resources\codex.exe");
                        if(File.Exists(cli))return cli;
                    }
                }
            }
        }catch(Exception){}
        return null;
    }
    internal const string Exec="exec --ephemeral --ignore-user-config --skip-git-repo-check --sandbox read-only "+
        "--disable shell_tool --disable apps --disable plugins --disable hooks -c web_search=disabled "+
        "-c forced_login_method=chatgpt -c approval_policy=never --color never -";
    static ProcessStartInfo StartInfo(string exe,string dir,string args){
        var info=new ProcessStartInfo(exe,args){UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=dir,
            RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,
            StandardOutputEncoding=UTF8,StandardErrorEncoding=UTF8};
        foreach(string env in new[]{"OPENAI_API_KEY","CODEX_API_KEY","OPENAI_BASE_URL","OPENAI_API_BASE","OPENAI_ORG_ID","OPENAI_PROJECT_ID",
            "CODEX_ACCESS_TOKEN","CODEX_THREAD_ID","CODEX_REMOTE","CODEX_INTERNAL_ORIGINATOR_OVERRIDE","CODEX_SESSION_ID"})
            info.EnvironmentVariables.Remove(env);
        return info;
    }
    static async Task<string> Drain(StreamReader stream,int limit){
        var text=new StringBuilder();
        var buf=new char[4096];
        int count;
        while((count=await stream.ReadAsync(buf,0,buf.Length).ConfigureAwait(false))!=0)
            if(text.Length<limit)text.Append(buf,0,Math.Min(limit-text.Length,count));
        return text.ToString();
    }
    static string Run(string exe,string args,string prompt,CancellationToken token){
        token.ThrowIfCancellationRequested();
        string dir=Path.Combine(Path.GetTempPath(),"Chino-Assistant-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try{
            using(var p=new Process{StartInfo=StartInfo(exe,dir,args)}){
                if(!p.Start())throw new IOException();
                using(token.Register(()=>{try{if(!p.HasExited)p.Kill();}catch(Exception){}})){
                    var output=Drain(p.StandardOutput,65537);
                    var errors=Drain(p.StandardError,prompt==null?4096:0);
                    if(prompt!=null){
                        var bytes=UTF8.GetBytes(prompt);
                        p.StandardInput.BaseStream.Write(bytes,0,bytes.Length);
                    }
                    p.StandardInput.Close();
                    p.WaitForExit();
                    token.ThrowIfCancellationRequested();
                    if(p.ExitCode!=0||!Task.WaitAll(new Task[]{output,errors},3000))throw new IOException();
                    return prompt==null?(output.Result+"\n"+errors.Result).Trim():output.Result.Trim();
                }
            }
        }finally{try{Directory.Delete(dir,false);}catch(Exception){}}
    }
    static bool Account(string path,CancellationToken token){
        if(path==null)return false;
        string status=Run(path,"login status",null,token);
        return status.Split('\n').Any(s=>s.Trim().Equals("Logged in using ChatGPT",StringComparison.OrdinalIgnoreCase));
    }
    internal static Task<bool> Ready(){
        return Task.Run(()=>{
            using(var stop=new CancellationTokenSource(6000)){
                try{
                    string path=Find();
                    if(!Account(path,stop.Token))return false;
                    string help=Run(path,"exec --help",null,stop.Token);
                    return help.Contains("--ignore-user-config")&&help.Contains("--ephemeral");
                }catch(Exception){return false;}
            }
        });
    }
    internal static Task<string> Ask(string question,CancellationToken token){
        return Task.Run(()=>{
            try{
                string path=Find();
                if(Account(path,token)){
                    var result=Run(path,Exec,"请直接回答用户问题。仅输出文字，不进行文件操作，不调用工具或修改电脑。不要描述内部处理过程。\n\n"+question,token);
                    if(result.Length>0&&result.Length<=65536)return result;
                }
            }catch(Exception){token.ThrowIfCancellationRequested();}
            throw new InvalidOperationException("ChatGPT 账号未就绪或回复失败，请在设置里检查登录和额度。");
        },token);
    }
}
