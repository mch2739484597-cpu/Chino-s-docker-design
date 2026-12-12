using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Text.RegularExpressions;

internal static class IslandDshTests {
    static int assertions;
    static void Check(bool ok,string s){assertions++;if(!ok)throw new Exception(s);}
    static void VerifyPaths(string temp){
        const string path=@"DeepSeek Harness\DeepSeek Harness.exe";
        var hosts=new List<string>(IslandDsh.Candidates(@"D:\Test\Local", @"E:\Program Files",
            @"C:\Program Files (x86)",@"e:\PROGRAM FILES\",@"C:/Program Files (x86)/",
            null,"",@".\Programs",@"c:relative",@"\\server\shared"));
        Check(hosts.Count==7,"skip invalid roots and duplicates");
        Check(hosts[0]==@"D:\Test\Local\Programs\"+path,"per-user default first");
        Check(hosts[1]==@"D:\Test\Local\"+path,"per-user alternative");
        Check(hosts[3]==@"E:\Program Files\"+path,"native ProgramW6432");
        Check(hosts[4]==@"E:\Program Files\DeepSeek\"+path,"vendor directory");
        Check(hosts[5]==@"C:\Program Files (x86)\"+path,"32-bit program files");
        var fake=new List<string>(IslandDsh.Candidates(null,Path.Combine(temp,"Program Files")));
        Check(fake.Count==2,"ignore missing local app data");
        Func<string,string> reject=exe=>{throw new Exception("unverified executable reached callback");};
        Check(IslandDsh.WithVerifiedHost(fake,reject)==null,"missing");
        foreach(string exe in fake){
            Directory.CreateDirectory(Path.GetDirectoryName(exe));
            File.WriteAllText(exe,"offline dummy");
        }
        string resources=Path.Combine(Path.GetDirectoryName(fake[1]),"resources");
        Directory.CreateDirectory(resources);
        File.WriteAllText(Path.Combine(resources,"app.asar"),"offline dummy");
        try{IslandDsh.WithVerifiedHost(fake,reject);throw new Exception("invalid installations accepted");}
        catch(InvalidOperationException e){Check(e.Message.Contains("暂不支持"),"incomplete and modified installations");}
        foreach(string exe in fake)using(var reopened=File.Open(exe,FileMode.Open,FileAccess.Write,FileShare.None))
            Check(reopened.CanWrite,"releases unverified file handles");
    }
    static void VerifyPatch(string text){
        text=text.Replace("\r","");
        foreach(string id in IslandDsh.Off.Split(' '))
            Check(Regex.IsMatch(text,"(?m)^- id: "+id+@"\n(?:  .*\n|    .*\n)*?  disabled: true$"),"missing block "+id);
        Check(text.Contains("provider: deepseek-account")&&text.Contains("model: deepseek-flash"),"only account route");
        Check(!text.Contains("apiKey:"),"key supplied");
    }
    // Use only an isolated dummy account directory and an empty input. The CLI
    // must reject missing input before any conversation or model request.
    static void Probe(string exe,string dir,bool dump){
        File.WriteAllText(Path.Combine(dir,"island.yml"),IslandDsh.Overlay(dir),new UTF8Encoding(false));
        var info=IslandDsh.StartInfo(exe,dir);
        if(dump)info.Arguments=info.Arguments.Substring(0,info.Arguments.Length-1)+"--dump-config";
        using(var p=Process.Start(info)){
            var output=p.StandardOutput.ReadToEndAsync();
            var errors=p.StandardError.ReadToEndAsync();
            p.StandardInput.Close();
            if(!p.WaitForExit(12000)){p.Kill();throw new Exception("DSH timeout");}
            if(dump){Check(p.ExitCode==0,errors.Result);VerifyPatch(output.Result);}
            else{
                Check(p.ExitCode!=0&&errors.Result.Contains("a task is required"),"expected missing question: "+errors.Result);
                Check(!errors.Result.Contains("did not activate"),"startup error "+errors.Result);
            }
        }
    }
    static int Main(string[] args){
        string dir=Path.Combine(Path.GetTempPath(),"Chino-DshTest-"+Guid.NewGuid().ToString("N"));
        try{
            VerifyPaths(dir);
            const string exe=@"C:\Windows\Example Host.exe";
            var info=IslandDsh.StartInfo(exe,dir);
            Check(!info.UseShellExecute&&info.CreateNoWindow&&info.RedirectStandardInput&&info.FileName==exe,"shell");
            Check(info.Arguments.EndsWith("\" -"),"stdin");
            Check(info.EnvironmentVariables["DSH_PERMISSION_MODE"]=="read-only","sandbox");
            Check(info.EnvironmentVariables["DSH_HOME"]==Path.Combine(dir,"runtime"),"profile isolation");
            foreach(var name in new[]{"DEEPSEEK_API_KEY","DSH_TOOLS_MODE","NODE_OPTIONS","OPENAI_API_KEY","DEEPSEEK_BASE_URL"})
                Check(info.EnvironmentVariables[name]==null,name);
            string patch=IslandDsh.Overlay(@"C:\Users\test's profile");
            Check(patch.Contains("test''s profile"),"yaml quoting");
            VerifyPatch(patch);
            try{IslandDsh.Overlay("x\n- id: malicious");throw new Exception("unsafe yaml");}catch(InvalidOperationException){}
            Check(IslandDsh.Failure("ACCOUNT_SIGN_IN_REQUIRED").Contains("登录"),"login");
            Check(IslandDsh.Failure("ACCOUNT_TOKEN_INVALID").Contains("登录"),"expired");
            Check(IslandDsh.Failure("quota").Contains("额度"),"quota");
            Check(!IslandDsh.Failure("credentials TOKEN").Contains("TOKEN"),"redaction");
            try{IslandDsh.Ask("x",new CancellationToken(true)).GetAwaiter().GetResult();throw new Exception("cancel");}
            catch(OperationCanceledException){}
            if(args.Length!=0&&args[0]=="--check-installed"){
                Check(IslandDsh.Status().GetAwaiter().GetResult()=="installed","not matched");
                Check(IslandDsh.WithVerifiedHost(real=>{
                    Directory.CreateDirectory(dir);Probe(real,dir,true);Probe(real,dir,false);return "checked";
                })=="checked","verified executable disappeared");
            }
            Console.WriteLine("PASS "+assertions+" DSH checks, no requests or real account data");
            return 0;
        }catch(Exception e){Console.Error.WriteLine(e);return 1;}
        finally{if(Directory.Exists(dir))Directory.Delete(dir,true);}
    }
}
