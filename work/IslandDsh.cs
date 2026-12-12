using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

// The Windows desktop release ships an official CLI wrapper. Its profile IDs
// change between releases, so only run a checked combination of host and bundle.
// https://github.com/deepseek-ai/deepseek-harness/tree/master/packages/bundle/headless
internal static class IslandDsh {
    sealed class Problem : InvalidOperationException {internal Problem(string message):base(message){}}
    // Desktop 0.2.1-rc.3 x64. Validate both files, not a similarly named shortcut,
    // PATH entry, or the user-editable dsh.cmd wrapper.
    const string HostHash="FD7D298F4BA03EE9BAB1719A892AFEAEF5C09BF50C574A592A64C85F64574C0C";
    const string BundleHash="04B32E3A872826BA15CFB2081C6A929A8D4ECAA65E09A2543E5A6B30E2EFF1F0";
    const string Cli=@"\dsh\node_modules\@deepseek-ai\dsh-desktop-host\lib\cli.js";
    const string Unsupported="此版本的 DeepSeek Harness 暂不支持仅用账号的只读问答。未调用付费 API。";
    static readonly Encoding Utf8=new UTF8Encoding(false);
    internal static IEnumerable<string> Candidates(string local,params string[] machineRoots){
        const string name=@"DeepSeek Harness\DeepSeek Harness.exe";
        var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for(int i=-1;i<machineRoots.Length;i++){
            string root=i<0?local:machineRoots[i];
            // Ignore empty, relative and network roots. Never search PATH or the working directory.
            if(String.IsNullOrEmpty(root)||root.Length<3||!Char.IsLetter(root[0])||root[1]!=':'||
               (root[2]!='\\'&&root[2]!='/')||root.IndexOfAny(Path.GetInvalidPathChars())>=0)continue;
            root=root.Replace('/','\\').TrimEnd('\\')+@"\";
            if(i<0&&seen.Add(root+@"Programs\"+name))yield return root+@"Programs\"+name;
            if(seen.Add(root+name))yield return root+name;
            if(seen.Add(root+@"DeepSeek\"+name))yield return root+@"DeepSeek\"+name;
        }
    }
    static IEnumerable<string> InstalledPaths(){
        return Candidates(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            Environment.GetEnvironmentVariable("ProgramW6432"),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetEnvironmentVariable("ProgramFiles"),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Environment.GetEnvironmentVariable("ProgramFiles(x86)"));
    }
    static string Bundle(string exe){return Path.Combine(Path.GetDirectoryName(exe),@"resources\app.asar");}
    static bool Matches(FileStream file,string digest){
        using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(file)).Replace("-","")==digest;
    }
    // Keep both files locked through the callback. Only discovery can fall through
    // to another installation. A failed request must never be submitted twice.
    internal static string WithVerifiedHost(IEnumerable<string> paths,Func<string,string> use){
        bool present=false;
        foreach(string exe in paths){
            if(!File.Exists(exe))continue;
            present=true;
            FileStream host=null,archive=null;
            try{
                try{
                    host=File.OpenRead(exe);
                    archive=File.OpenRead(Bundle(exe));
                    if(!Matches(host,HostHash)||!Matches(archive,BundleHash))continue;
                }catch(IOException){continue;}
                catch(UnauthorizedAccessException){continue;}
                return use(exe);
            }finally{
                if(archive!=null)archive.Dispose();
                if(host!=null)host.Dispose();
            }
        }
        if(present)throw new Problem(Unsupported);
        return null;
    }
    internal static string WithVerifiedHost(Func<string,string> use){
        return WithVerifiedHost(InstalledPaths(),use);
    }
    internal static Task<string> Status(){
        return Task.Run(()=>{
            try{return WithVerifiedHost(exe=>"installed")??"missing";}
            catch(Exception){return "unsupported";}
        });
    }

    // Isolate work, history, custom tools and settings. Only DSH's documented
    // credentials service is directed to its normal home. Chino never parses,
    // copies or writes any DSH credential, desktop profile, or existing session.
    internal const string Off=
        "tool-plugin-manager plugin-manager session-log-deepseek session-title-llm plugin-package-inventory-deepseek "+
        "llm-pi-ai tool-working-directory session-telemetry-otel tool-bash tool-pwsh tool-jobs tool-fs tool-fs-search "+
        "agent-instructions skill-filesystem tool-skill goal-round-driver command-goal subagent-spawn-in-process "+
        "subagent-fork-in-process tool-subagent-control tool-subagent-list-agents tool-subagent tool-subagent-fork "+
        "ptc-runtime workflow-ptc tool-workflow tool-todo tool-goal web web-search-deepseek web-deepseek-api "+
        "web-fetch-http tool-web mcp-resources llm-deepseek";
    internal static string Overlay(string userHome){
        if(String.IsNullOrEmpty(userHome)||userHome.IndexOfAny(new[]{'\r','\n','\u0085','\u2028','\u2029'})>=0)
            throw new Problem(Unsupported);
        var result=new StringBuilder(@"- id: credentials
  disabled: false
  config:
    dshHome: '").Append(userHome.Replace("'","''")).Append(@"'
    watch: false
- id: authorization
  disabled: false
- id: deepseek-account
  disabled: false
- id: agent-default-model
  config:
    provider: deepseek-account
    model: deepseek-flash
- id: tools
  config:
    mode: native
- id: system-prompt
  config:
    includeHarnessIdentity: false
    includeRuntimeContext: false
    personaPrefix: 'Answer the user in their language. Reply only in plain text. Do not invoke tools or take actions.'
");
        foreach(string id in Off.Split(' '))result.Append("- id: ").Append(id).Append("\n  disabled: true\n");
        return result.ToString();
    }
    // Same executable and fixed arguments as DeepSeek's runtime/cli/bin/dsh.cmd.
    // No cmd.exe, shell interpolation, or user-supplied arguments. Only stdin
    // carries question text. Do not inherit API keys, base URLs or Node options.
    internal static ProcessStartInfo StartInfo(string exe,string dir){
        var info=new ProcessStartInfo(exe,"--expose-internals \""+Bundle(exe)+Cli+"\" --profile headless --patch \""
            +Path.Combine(dir,"island.yml")+"\" -"){
            UseShellExecute=false,WorkingDirectory=dir,CreateNoWindow=true,RedirectStandardInput=true,
            RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=Utf8,StandardErrorEncoding=Utf8
        };
        var env=info.EnvironmentVariables;
        env.Clear();
        foreach(string name in new[]{"SystemRoot","WINDIR","ComSpec","USERPROFILE","APPDATA","LOCALAPPDATA","ProgramData",
            "ProgramFiles","ProgramW6432","TEMP","TMP","PATH","PATHEXT","USERNAME","HOMEDRIVE","HOMEPATH","PROCESSOR_ARCHITECTURE"}){
            string value=Environment.GetEnvironmentVariable(name);
            if(!String.IsNullOrEmpty(value))env[name]=value;
        }
        env["ELECTRON_RUN_AS_NODE"]="1";
        env["DSH_HOME"]=Path.Combine(dir,"runtime");
        env["DSH_PERMISSION_MODE"]="read-only";
        return info;
    }
    static async Task<string> Drain(StreamReader stream,bool tail){
        var result=new StringBuilder();
        var chars=new char[4096];int size;
        while((size=await stream.ReadAsync(chars,0,chars.Length).ConfigureAwait(false))>0){
            if(tail){
                result.Append(chars,0,size);
                if(result.Length>4096)result.Remove(0,result.Length-4096);
            }else if(result.Length<65537)result.Append(chars,0,Math.Min(size,65537-result.Length));
        }
        return result.ToString();
    }
    internal static string Failure(string err){
        string text=(err??"").ToLowerInvariant();
        if(text.Contains("quota")||text.Contains("balance")||text.Contains("insufficient")||text.Contains("429")||text.Contains("402"))
            return "DeepSeek Harness 额度不足或请求受限，请检查账号。不会改用 API Key。";
        if(text.Contains("sign_in")||text.Contains("sign in")||text.Contains("token_invalid")||text.Contains("401")||
           text.Contains("auth")||text.Contains("登录")||text.Contains("credential"))
            return "请先在 DeepSeek Harness 登录 DeepSeek 账号，再重试。不会改用 API Key。";
        return "DeepSeek Harness 未能回答，请检查账号登录、额度和网络。不会改用 API Key。";
    }
    static string Run(string exe,string dir,string prompt,CancellationToken token){
        var home=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),".dsh");
        File.WriteAllText(Path.Combine(dir,"island.yml"),Overlay(home),Utf8);
        using(var p=new Process{StartInfo=StartInfo(exe,dir)}){
            token.ThrowIfCancellationRequested();
            if(!p.Start())throw new IOException();
            try{
                using(token.Register(()=>{try{if(!p.HasExited)p.Kill();}catch(Exception){}})){
                    var output=Drain(p.StandardOutput,false);
                    var errors=Drain(p.StandardError,true);
                    var bytes=Utf8.GetBytes(prompt);
                    try{p.StandardInput.BaseStream.Write(bytes,0,bytes.Length);}catch(IOException){}
                    p.StandardInput.Close();p.WaitForExit();
                    token.ThrowIfCancellationRequested();
                    if(!Task.WaitAll(new Task[]{output,errors},3000))throw new IOException();
                    if(p.ExitCode!=0||String.IsNullOrWhiteSpace(output.Result))
                        throw new Problem(Failure(errors.Result));
                    if(output.Result.Length>65536)throw new Problem("回答过长，请缩小问题范围。");
                    return output.Result.Trim();
                }
            }finally{try{if(!p.HasExited)p.Kill();}catch(Exception){}}
        }
    }
    internal static Task<string> Ask(string prompt,CancellationToken token){
        return Task.Run(()=>{
            token.ThrowIfCancellationRequested();
            if(String.IsNullOrWhiteSpace(prompt)||prompt.Length>65536)
                throw new InvalidOperationException("请输入有效的问题。");
            string dir=Path.Combine(Path.GetTempPath(),"Chino-DSH-"+Guid.NewGuid().ToString("N"));
            using(var limit=CancellationTokenSource.CreateLinkedTokenSource(token)){
                limit.CancelAfter(TimeSpan.FromSeconds(145));
                try{
                    string answer=WithVerifiedHost(exe=>{
                        limit.Token.ThrowIfCancellationRequested();
                        Directory.CreateDirectory(dir);
                        return Run(exe,dir,prompt,limit.Token);
                    });
                    if(answer==null)throw new Problem("未找到 DeepSeek Harness，请先安装客户端。未调用付费 API。");
                    return answer;
                }catch(Problem){
                    limit.Token.ThrowIfCancellationRequested();
                    throw;
                }catch(Exception){
                    limit.Token.ThrowIfCancellationRequested();
                    throw new InvalidOperationException(Failure(null));
                }finally{try{Directory.Delete(dir,true);}catch(Exception){}}
            }
        },token);
    }
}
