using System;
using System.Runtime.InteropServices;
using System.Text;
using Drawing=System.Drawing;

// Explorer normally handles its hot edge itself. Intervene only while the
// pointer stays at an edge which Explorer has failed to expose.
internal sealed class NativeTaskbarHover : IDisposable {
    const string Promotion="LumaDock.TrayHoverOwner";
    static readonly IntPtr pid=new IntPtr(System.Diagnostics.Process.GetCurrentProcess().Id);
    const uint WithoutActivate=0x4213; // ASYNC | NOOWNERZORDER | NOACTIVATE | NOMOVE | NOSIZE
    [DllImport("user32.dll")]static extern bool ScreenToClient(IntPtr h,ref Drawing.Point point);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern bool PostMessage(IntPtr h,uint msg,IntPtr key,IntPtr point);
    IntPtr tray,application;
    bool atEdge,hoverSent,promoted;
    int attempt,lastAttempt;

    static void ReleasePromotion(IntPtr h,IntPtr owner){
        if(h==IntPtr.Zero||Desktop.GetProp(h,Promotion)!=owner)return;
        Desktop.SetWindowPos(h,new IntPtr(-2),0,0,0,0,WithoutActivate);
        Desktop.RemoveProp(h,Promotion);
    }
    internal static void Recover(int owner){ReleasePromotion(ScreenEdge.PrimaryTaskbar(),new IntPtr(owner));}

    static bool ShellPanel(IntPtr h,IntPtr tray){
        if(h==IntPtr.Zero||h==tray)return false;
        var name=new StringBuilder(96);
        Desktop.GetClassName(h,name,name.Capacity);
        switch(name.ToString()){
            case "TopLevelWindowForOverflowXamlIsland":case "NotifyIconOverflowWindow":
            case "ControlCenterWindow":return true;
            case "#32768":case "XamlExplorerHostIslandWindow":case "TaskListThumbnailWnd":
                int source,shell;
                return Desktop.GetWindowThreadProcessId(h,out source)!=0&&
                    Desktop.GetWindowThreadProcessId(tray,out shell)!=0&&source==shell;
            case "Windows.UI.Core.CoreWindow":case "Windows.UI.Composition.DesktopWindowContentBridge":
            case "WinUIDesktopWin32WindowClass":
                var process=WindowIdentity.ProcessName(h);
                return ShellBars.IsStartProcess(process)||String.Equals(process,"ShellExperienceHost",StringComparison.OrdinalIgnoreCase);
            default:return false;
        }
    }
    internal static bool ShellInteracting(IntPtr tray,IntPtr foreground,Drawing.Point mouse){
        if(Desktop.GetAsyncKeyState(1)<0||Desktop.GetAsyncKeyState(2)<0||Desktop.GetAsyncKeyState(4)<0)return true;
        if(tray==IntPtr.Zero)return false;
        var hit=Desktop.WindowFromPoint(mouse);
        return hit!=IntPtr.Zero&&(hit==tray||Desktop.GetAncestor(hit,3)==tray||ShellPanel(Desktop.GetAncestor(hit,2),tray))||
            ShellPanel(foreground,tray);
    }
    void EndHover(){
        if(hoverSent&&tray!=IntPtr.Zero)PostMessage(tray,0x02A3,IntPtr.Zero,IntPtr.Zero); // WM_MOUSELEAVE
        if(promoted)ReleasePromotion(tray,pid);
        hoverSent=promoted=false;
    }
    public void Dispose(){EndHover();tray=IntPtr.Zero;application=IntPtr.Zero;atEdge=false;}

    internal void Track(IntPtr currentTray,IntPtr foreground,Drawing.Rectangle screen,Drawing.Point mouse,bool allowReveal,int now){
        if(currentTray!=tray){Dispose();tray=currentTray;}
        if(tray==IntPtr.Zero)return;
        if(!allowReveal||!DockShelfOverlap.AtBottomEdge(mouse,screen)){
            atEdge=false;
            if((hoverSent||promoted)&&!ShellInteracting(tray,foreground,mouse))EndHover();
            return;
        }
        if(!atEdge||application!=foreground){
            application=foreground;atEdge=true;attempt=0;lastAttempt=now;
            return; // Give Explorer first opportunity to handle the physical pointer.
        }
        if(attempt>=4||unchecked((uint)(now-lastAttempt))<(attempt==0?120u:240u))return;
        lastAttempt=now;
        Drawing.Rectangle rect;
        if(!ScreenEdge.ReadTaskbar(tray,out rect)||!ScreenEdge.BottomTaskbar(screen,rect))return;
        bool owns=ScreenEdge.TaskbarOwnsPoint(tray,mouse.X,mouse.Y);
        if(owns&&ScreenEdge.VisibleNativeBottom(tray,screen,screen.Bottom)<screen.Bottom-2)return;
        attempt++;
        if(!owns){
            bool topmost=(Desktop.GetWindowLong(tray,-20)&8)!=0;
            // The shell can drop its normally topmost bar into the normal band
            // for a maximized frameless client. HWND_TOP alone cannot surface it.
            if(!topmost&&Desktop.GetProp(tray,Promotion)==IntPtr.Zero&&Desktop.SetProp(tray,Promotion,pid))promoted=topmost=true;
            Desktop.SetWindowPos(tray,topmost?new IntPtr(-1):IntPtr.Zero,0,0,0,0,WithoutActivate);
        }
        if(rect.Top>=screen.Bottom-2){
            var client=mouse;
            if(ScreenToClient(tray,ref client))
                hoverSent|=PostMessage(tray,0x0200,IntPtr.Zero,new IntPtr((client.X&65535)|(Math.Max(0,client.Y)<<16)));
        }
    }
}
