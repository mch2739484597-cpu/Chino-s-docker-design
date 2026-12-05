using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

// Legacy migration only. New sessions never install an Explorer overlay.
internal static class ShortcutStyle {
    [DllImport("shell32.dll")]static extern void SHChangeNotify(uint id,uint flags,IntPtr first,IntPtr second);
    [DllImport("shell32.dll",CharSet=CharSet.Unicode)]static extern void SHChangeNotify(uint id,uint flags,string path,IntPtr second);
    internal static void Restore(RegistryKey shell,RegistryKey state){
        if(!NativeShortcuts.HasOverride(shell))return;
        object original=state!=null&&Object.Equals(state.GetValue("Owned"),1)
            ?state.GetValue("Original",null,RegistryValueOptions.DoNotExpandEnvironmentNames):null;
        if(original==null||NativeShortcuts.IsLegacyIcon(original))shell.DeleteValue("29",false);
        else shell.SetValue("29",original,state.GetValueKind("Original"));
        shell.Flush();
        if(state!=null){
            state.DeleteValue("Owned",false);
            state.DeleteValue("Original",false);
        }
    }
    static int RestoreMachine(){
        using(var mutex=new Mutex(false,@"Global\ChinoDocker.ShortcutOverlay")){
            try{if(!mutex.WaitOne(5000))return 3;}catch(AbandonedMutexException){}
            try{
                foreach(var view in NativeShortcuts.Views)
                    using(var machine=RegistryKey.OpenBaseKey(RegistryHive.LocalMachine,view)){
                        using(var current=machine.OpenSubKey(NativeShortcuts.ShellKey))
                            if(!NativeShortcuts.HasOverride(current))continue;
                        using(var shell=machine.OpenSubKey(NativeShortcuts.ShellKey,true))
                        using(var state=machine.OpenSubKey(NativeShortcuts.StateKey,true))Restore(shell,state);
                    }
                return NativeShortcuts.NeedsRepair()?1:0;
            }finally{mutex.ReleaseMutex();}
        }
    }
    static void RefreshDesktop(){
        var system=Environment.Is64BitOperatingSystem&&!Environment.Is64BitProcess
            ?Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"Sysnative"):Environment.SystemDirectory;
        var tool=Path.Combine(system,"ie4uinit.exe");
        if(File.Exists(tool))
            foreach(var arg in new[]{"-ClearIconCache","-show"})
                using(var process=Process.Start(new ProcessStartInfo(tool,arg){UseShellExecute=false,CreateNoWindow=true}))
                    process.WaitForExit(3000);
        SHChangeNotify(0x08000000,0x2000,IntPtr.Zero,IntPtr.Zero);
        foreach(var folder in new[]{Environment.SpecialFolder.DesktopDirectory,Environment.SpecialFolder.CommonDesktopDirectory}){
            var path=Environment.GetFolderPath(folder);
            if(path.Length>0)SHChangeNotify(0x1000,0x2005,path,IntPtr.Zero);
        }
    }
    [STAThread]static int Main(string[] args){
        string mode=args.Length==0?"repair":args.Length==1?args[0]:"";
        if(mode=="check")return NativeShortcuts.NeedsRepair()?10:0;
        if(mode!="repair"&&mode!="migrate"&&mode!="restore"&&mode!="refresh")return 2;
        try{
            if(mode=="restore")return RestoreMachine();
            if(mode!="refresh"){
                if(NativeShortcuts.NeedsRepair()){
                    int result;
                    using(var identity=WindowsIdentity.GetCurrent()){
                        if(new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator))result=RestoreMachine();
                        else using(var worker=Process.Start(new ProcessStartInfo(Assembly.GetExecutingAssembly().Location,"restore"){UseShellExecute=true,Verb="runas"})){
                            worker.WaitForExit();result=worker.ExitCode;
                        }
                    }
                    if(result!=0||NativeShortcuts.NeedsRepair())throw new InvalidOperationException("仍检测到旧版的快捷方式图标设置。");
                }else if(mode=="migrate")return 0;
            }
            RefreshDesktop();
            if(mode=="repair")MessageBox.Show("已刷新 Windows 原生桌面图标。如果仍看到之前的黑块，保存工作后重新登录 Windows。","快捷方式外观");
            return 0;
        }catch(Exception ex){
            if(mode!="restore"){
                var error=ex as Win32Exception;
                MessageBox.Show((error!=null&&error.NativeErrorCode==1223?"已取消管理员确认。":ex.Message)+" 可在 Dock 设置中点击“修复旧版桌面图标”重试。","桌面图标修复未完成");
            }
            return 1;
        }
    }
}
