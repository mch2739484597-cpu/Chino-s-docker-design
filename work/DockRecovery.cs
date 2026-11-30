using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;

public static class DockRecovery {
    internal const string Helper="ChinoDesktopRecovery.exe";
    static Process monitor;

    // Use the desktop's Shell automation object so Explorer starts the cleanup process.
    // Ending the Dock's process tree must leave the cleanup process alive.
    internal static void LaunchFromExplorer(string exe,string arguments){
        object shell=null,windows=null,desktop=null,view=null,broker=null;
        try{
            shell=Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application"));
            windows=((dynamic)shell).Windows();
            object location=0,empty=null;int hwnd;
            desktop=((dynamic)windows).FindWindowSW(ref location,ref empty,8,out hwnd,1);
            view=((dynamic)desktop).Document;broker=((dynamic)view).Application;
            ((dynamic)broker).ShellExecute(exe,arguments,Path.GetDirectoryName(exe),"open",0);
        }finally{
            foreach(var value in new[]{broker,view,desktop,windows,shell})
                if(value!=null&&Marshal.IsComObject(value))Marshal.ReleaseComObject(value);
        }
    }
    internal static bool Start(int pid,Action lost){
        string token=Guid.NewGuid().ToString("N");
        string name="Local\\ChinoDock.Recovery."+token;
        using(var ready=new EventWaitHandle(false,EventResetMode.ManualReset,name+".ready"))
        using(var response=MemoryMappedFile.CreateNew(name,4))
        using(var data=response.CreateViewAccessor()){
            try{
                string path=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,Helper);
                LaunchFromExplorer(path,"--restore "+pid+" "+token);
                if(!ready.WaitOne(6500))return false;
                var child=Process.GetProcessById(data.ReadInt32(0));
                if(!String.Equals(child.MainModule.FileName,path,StringComparison.OrdinalIgnoreCase)){child.Dispose();return false;}
                monitor=child;monitor.Exited+=(s,e)=>lost();monitor.EnableRaisingEvents=true;
                return !monitor.HasExited;
            }catch(COMException){return false;}catch(ArgumentException){return false;}
            catch(InvalidOperationException){return false;}catch(Win32Exception){return false;}
        }
    }
    public static int Run(string[] args){
        int pid;Guid token;
        if(args.Length!=3||args[0]!="--restore"||!int.TryParse(args[1],out pid)||!Guid.TryParseExact(args[2],"N",out token))return 2;
        string name="Local\\ChinoDock.Recovery."+args[2];
        try{
            using(var owner=Process.GetProcessById(pid))
            using(var ready=EventWaitHandle.OpenExisting(name+".ready"))
            using(var response=MemoryMappedFile.OpenExisting(name))
            using(var data=response.CreateViewAccessor())
            using(var undo=EventWaitHandle.OpenExisting("Local\\LumaDock.AutoHide."+pid))
            using(var lease=new Mutex(false,"Local\\ChinoDock.ShellLease")){
                if(!string.Equals(owner.MainModule.FileName,Assembly.GetExecutingAssembly().Location,StringComparison.OrdinalIgnoreCase))return 2;
                try{if(!lease.WaitOne(5000))return 3;}catch(AbandonedMutexException){}
                try{
                    data.Write(0,Process.GetCurrentProcess().Id);
                    ready.Set();owner.WaitForExit();
                    RunLog.Initialize();
                    RunLog.Event("recovery.owner-exited","owner="+pid);
                    try{ShellBars.RestoreAfterExit(pid,undo.WaitOne(0));RunLog.Event("recovery.finished");}
                    catch(Exception error){RunLog.Error("recovery.failed",error);throw;}
                    finally{RunLog.Flush();}
                }finally{lease.ReleaseMutex();}
            }
            return 0;
        }catch(WaitHandleCannotBeOpenedException){return 1;}catch(FileNotFoundException){return 1;}
        catch(ArgumentException){return 1;}catch(InvalidOperationException){return 1;}catch(Win32Exception){return 1;}
    }
}