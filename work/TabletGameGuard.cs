using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;

internal sealed partial class Dock {
    const string TabletGameMessage="平板模式下不支持打开此类全屏游戏，请切换到键鼠桌面模式后使用。";
    readonly HashSet<string> observedGames=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    bool gameNotice;
    static bool KnownGame(string file){
        return Same(file,"cs2.exe")||Same(file,"r5apex.exe")||Same(file,"r5apex_dx12.exe")||
            Same(file,"VALORANT.exe")||Same(file,"VALORANT-Win64-Shipping.exe")||Same(file,"Endfield.exe");
    }
    internal static bool GameLaunch(string path,string arguments){
        if(String.IsNullOrWhiteSpace(path))return false;
        var file=Path.GetFileName(path);
        string args=arguments??"";
        if(Regex.IsMatch(args,@"(?:^|\s)-(?:windowed|window|sw)(?:\s|$)",RegexOptions.IgnoreCase))return false;
        if(KnownGame(file))return true;
        if(Same(file,"RiotClientServices.exe")&&Regex.IsMatch(args,@"(?:^|\s)--launch-product=valorant(?:\s|$)",RegexOptions.IgnoreCase))return true;
        if(Same(file,"Launcher.exe")&&Regex.IsMatch(args,@"(?:^|\s)--game=Endfield(?:\s|$)",RegexOptions.IgnoreCase))return true;
        if(Same(file,"steam.exe")&&Regex.IsMatch(args,@"(?:^|\s)-applaunch\s+(730|1172470)(?:\s|$)",RegexOptions.IgnoreCase))return true;
        var shellId=TaskbarList.ShellId(path);
        if(Same(shellId,"Valve.Steam.App.730")||Same(shellId,"Valve.Steam.App.1172470"))return true;
        return Regex.IsMatch(path,@"^steam://(?:run|rungameid)/(730|1172470)(?:/|$)",RegexOptions.IgnoreCase);
    }
    bool BlockTabletLaunch(string path,string args){
        if(status==null||!status.TabletActive||String.IsNullOrWhiteSpace(path))return false;
        if(path.EndsWith(".lnk",StringComparison.OrdinalIgnoreCase)||path.EndsWith(".url",StringComparison.OrdinalIgnoreCase)){
            var link=ShortcutFor(path);if(String.IsNullOrEmpty(link.File))return false;
            path=link.File;args=link.Args;
        }else if(TaskbarList.ShellId(args??"")!=null)path=PinExecutable(args);
        if(!GameLaunch(path,args)&&(!observedGames.Contains(path)||!String.IsNullOrWhiteSpace(args)))return false;
        ShowGameNotice();return true;
    }
    IntPtr inspectedGameWindow;
    int inspectedGamePid;
    string frontExecutable;
    bool gameEngine;
    bool BlockFullscreenGame(IntPtr hwnd){
        if(status==null||!status.TabletActive||hwnd==IntPtr.Zero||Desktop.IsIconic(hwnd)||!DesktopIcons.Fullscreen(hwnd))return false;
        int pid;Desktop.GetWindowThreadProcessId(hwnd,out pid);
        if(inspectedGameWindow!=hwnd||inspectedGamePid!=pid){
            inspectedGameWindow=hwnd;inspectedGamePid=pid;
            frontExecutable=WindowIdentity.Executable(IntPtr.Zero,pid);
            var cls=new StringBuilder(128);Desktop.GetClassName(hwnd,cls,cls.Capacity);
            gameEngine=cls.ToString()=="UnityWndClass"||cls.ToString()=="UnrealWindow"||cls.ToString()=="Valve001";
        }
        bool storeGame=!String.IsNullOrEmpty(frontExecutable)&&frontExecutable.IndexOf(@"\steamapps\common\",StringComparison.OrdinalIgnoreCase)>=0;
        if(!KnownGame(Path.GetFileName(frontExecutable))&&!gameEngine&&!(storeGame&&DesktopIcons.Exclusive(hwnd)))return false;
        if(Desktop.GetForegroundWindow()!=hwnd)return false;
        if(!String.IsNullOrEmpty(frontExecutable))observedGames.Add(frontExecutable);
        Desktop.ShowWindowAsync(hwnd,6);
        ShowGameNotice();return true;
    }
    void ShowGameNotice(){
        if(gameNotice)return;
        gameNotice=true;
        Dispatcher.BeginInvoke(new Action(()=>{
            try{if(!closing&&status!=null&&status.TabletActive)MessageBox.Show(status.HostWindow,TabletGameMessage,"平板模式",MessageBoxButton.OK,MessageBoxImage.Information);}
            finally{gameNotice=false;}
        }));
    }
}
