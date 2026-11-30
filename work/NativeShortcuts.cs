using System;
using System.Diagnostics;
using System.IO;
using Microsoft.Win32;

internal static class NativeShortcuts {
    internal const string ShellKey=@"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\Shell Icons";
    internal const string StateKey=@"SOFTWARE\Chino Docker design\Shortcut overlay";
    internal static readonly RegistryView[] Views=Environment.Is64BitOperatingSystem
        ?new[]{RegistryView.Registry64,RegistryView.Registry32}:new[]{RegistryView.Registry32};

    internal static bool IsLegacyIcon(object value){
        var path=value as string;
        if(path==null)return false;
        foreach(var root in new[]{Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),Environment.GetEnvironmentVariable("ProgramW6432")}){
            if(!String.IsNullOrEmpty(root)&&String.Equals(path,Path.Combine(root,"Chino Docker design Assets","ShortcutBlank.ico")+",0",StringComparison.OrdinalIgnoreCase))return true;
        }
        return false;
    }
    internal static bool HasOverride(RegistryKey shell){
        return shell!=null&&IsLegacyIcon(shell.GetValue("29",null,RegistryValueOptions.DoNotExpandEnvironmentNames));
    }
    internal static bool NeedsRepair(){
        foreach(var view in Views)
            using(var machine=RegistryKey.OpenBaseKey(RegistryHive.LocalMachine,view))
            using(var shell=machine.OpenSubKey(ShellKey))
                if(HasOverride(shell))return true;
        return false;
    }
    internal static void StartRepair(bool interactive){
        var helper=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"ChinoShortcutStyle.exe");
        using(Process.Start(new ProcessStartInfo(helper,interactive?"repair":"migrate"){UseShellExecute=false,CreateNoWindow=true})){}
    }
}
