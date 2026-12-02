using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Threading;
using Microsoft.Win32;

internal enum StartupMode { Off, Normal, Priority }

internal sealed class DockStartup {
    internal const string NormalArgument="--startup",PriorityArgument="--priority-startup";
    const string RunValue="LumaDock",PriorityValue="PriorityPath",Source="Chino Docker design";
    internal static readonly DockStartup Current=new DockStartup(Assembly.GetExecutingAssembly().Location,
        @"Software\Microsoft\Windows\CurrentVersion\Run",@"Software\LumaDock\Startup",Source);
    readonly string executable,runKey,stateKey,sid,taskName;

    internal DockStartup(string executable,string runKey,string stateKey,string taskPrefix){
        this.executable=Path.GetFullPath(executable);this.runKey=runKey;this.stateKey=stateKey;
        using(var user=WindowsIdentity.GetCurrent())sid=user.User.Value;
        taskName=taskPrefix+" - "+sid;
    }
    static bool Same(string a,string b){return String.Equals(a,b,StringComparison.OrdinalIgnoreCase);}
    static string Value(string key,string name){
        using(var opened=Registry.CurrentUser.OpenSubKey(key))return opened==null?null:opened.GetValue(name) as string;
    }
    static void Write(RegistryKey key,string name,string value){
        if(value==null)key.DeleteValue(name,false);else key.SetValue(name,value,RegistryValueKind.String);
    }
    string NormalCommand {get{return "\""+executable+"\" "+NormalArgument;}}
    internal bool SelectedAtLogon(bool priority){
        try{return priority?Same(Value(stateKey,PriorityValue),executable):Same(Value(runKey,RunValue),NormalCommand);}
        catch(UnauthorizedAccessException){return false;}
        catch(System.Security.SecurityException){return false;}
    }
    internal StartupMode Read(){
        try{
            string priority=Value(stateKey,PriorityValue);
            if(priority!=null){
                try{if(Scheduled(priority))return StartupMode.Priority;}
                // If the service is offline, retain the saved choice in settings.
                catch(COMException){return StartupMode.Priority;}
                catch(UnauthorizedAccessException){return StartupMode.Priority;}
            }
            return Value(runKey,RunValue)==null?StartupMode.Off:StartupMode.Normal;
        }catch(UnauthorizedAccessException){return StartupMode.Off;}
        catch(System.Security.SecurityException){return StartupMode.Off;}
    }
    static dynamic Scheduler(){
        dynamic service=Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service",true));
        service.Connect();
        return service;
    }
    dynamic Find(dynamic folder){
        try{return folder.GetTask(taskName);}
        catch(Exception error){
            if(error.HResult==unchecked((int)0x80070002)||error.HResult==unchecked((int)0x80070003))return null;
            throw;
        }
    }
    static bool Owns(dynamic task,string path){
        if(task==null)return false;
        dynamic def=task.Definition;
        if((string)def.RegistrationInfo.Source!=Source||(int)def.Actions.Count!=1)return false;
        dynamic action=def.Actions.Item(1);
        return (int)action.Type==0&&(string)action.Arguments==PriorityArgument&&(path==null||Same((string)action.Path,path));
    }
    bool Scheduled(string path){
        dynamic task=Find(Scheduler().GetFolder(@"\"));
        return Owns(task,path)&&(bool)task.Enabled;
    }
    void ConfigureTask(bool enable,string previousPath){
        dynamic service=Scheduler(),folder=service.GetFolder(@"\"),previous=Find(folder);
        if(!enable){
            if(Owns(previous,previousPath))folder.DeleteTask(taskName,0);
            return;
        }
        if(previous!=null&&!Owns(previous,null))throw new InvalidOperationException("任务计划程序中已存在同名任务。");
        dynamic task=service.NewTask(0);
        task.RegistrationInfo.Source=Source;
        task.RegistrationInfo.Description="当前用户登录时优先启动 Chino Docker design。可在 Dock 设置中更改。";
        task.Principal.UserId=sid;
        task.Principal.LogonType=3; // TASK_LOGON_INTERACTIVE_TOKEN
        task.Principal.RunLevel=0;  // TASK_RUNLEVEL_LUA
        dynamic settings=task.Settings;
        settings.DisallowStartIfOnBatteries=false;
        settings.StopIfGoingOnBatteries=false;
        settings.ExecutionTimeLimit="PT0S";
        settings.MultipleInstances=2; // TASK_INSTANCES_IGNORE_NEW
        settings.Priority=5; // Normal process priority for an interactive app.
        dynamic trigger=task.Triggers.Create(9); // TASK_TRIGGER_LOGON
        trigger.UserId=sid;trigger.Delay="PT0S";
        dynamic action=task.Actions.Create(0);
        action.Path=executable;action.Arguments=PriorityArgument;action.WorkingDirectory=Path.GetDirectoryName(executable);
        folder.RegisterTaskDefinition(taskName,task,6,sid,null,3,null);
    }
    internal void Set(StartupMode mode){Change(mode,false);}
    internal void RemoveThisCopy(){Change(StartupMode.Off,true);}
    void Change(StartupMode mode,bool uninstall){
        using(var gate=new Mutex(false,@"Local\"+taskName+" Startup")){
            try{if(!gate.WaitOne(5000))throw new IOException("另一个启动设置正在保存，请稍后再试。");}
            catch(AbandonedMutexException){}
            try{
                string oldRun=Value(runKey,RunValue),oldPriority=Value(stateKey,PriorityValue);
                string quoted="\""+executable+"\"";
                bool ownsRun=Same(oldRun,quoted)||Same(oldRun,NormalCommand);
                string nextRun=uninstall&&!ownsRun?oldRun:mode==StartupMode.Normal?NormalCommand:null;
                string nextPriority=uninstall&&!Same(oldPriority,executable)?oldPriority:mode==StartupMode.Priority?executable:null;
                bool changeTask=mode==StartupMode.Priority||!Same(oldPriority,nextPriority);
                if(!changeTask&&Same(oldRun,nextRun))return;
                using(var run=Registry.CurrentUser.CreateSubKey(runKey))
                using(var state=Registry.CurrentUser.CreateSubKey(stateKey)){
                    try{
                        if(!Same(oldRun,nextRun))Write(run,RunValue,nextRun);
                        if(!Same(oldPriority,nextPriority))Write(state,PriorityValue,nextPriority);
                        if(changeTask)ConfigureTask(mode==StartupMode.Priority,oldPriority);
                    }catch{
                        if(!Same(oldRun,nextRun))Write(run,RunValue,oldRun);
                        if(!Same(oldPriority,nextPriority))Write(state,PriorityValue,oldPriority);
                        throw;
                    }
                }
            }finally{gate.ReleaseMutex();}
        }
    }
}
