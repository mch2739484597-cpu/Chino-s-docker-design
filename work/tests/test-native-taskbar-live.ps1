param([switch]$Desktop, [switch]$ChatGPT, [switch]$Verify)
$ErrorActionPreference = 'Stop'
# Opt-in live check. Move the pointer without clicking. -Desktop also visits
# Show Desktop and restores the prior view. Do not change Explorer settings.
Add-Type -AssemblyName System.Windows.Forms,System.Drawing
Add-Type -ReferencedAssemblies System.Drawing -TypeDefinition @'
using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
public static class LiveTaskbar {
    [StructLayout(LayoutKind.Sequential)] public struct Rect {public int L,T,R,B;}
    [StructLayout(LayoutKind.Sequential)] struct Bar {public int Size;public IntPtr H;public uint Callback,Edge;public Rect Rect;public IntPtr Param;}
    [DllImport("shell32.dll")] static extern UIntPtr SHAppBarMessage(uint msg,ref Bar data);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] public static extern IntPtr FindWindow(string cls,string title);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr w,StringBuilder name,int count);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr w);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr w,out int id);
    [DllImport("user32.dll")] public static extern bool IsZoomed(IntPtr w);
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int x,int y);
    [DllImport("user32.dll")] public static extern bool GetCursorPos(out Point p);
    [DllImport("user32.dll")] public static extern IntPtr SetThreadDpiAwarenessContext(IntPtr handle);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr w,out Rect r);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr w);
    [DllImport("user32.dll")] static extern int GetWindowRgnBox(IntPtr w,out Rect r);
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr w,int index);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr w,int attr,out int value,int size);
    [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr w,int which);
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Point p);
    public static string RootAt(int x,int y){return Class(GetAncestor(WindowFromPoint(new Point(x,y)),2));}
    public static string Class(IntPtr w){var s=new StringBuilder(128);GetClassName(w,s,s.Capacity);return s.ToString();}
    public static bool AutoHide(){var b=new Bar{Size=Marshal.SizeOf(typeof(Bar))};return (SHAppBarMessage(4,ref b).ToUInt64()&1)!=0;}
    public static string Placement(IntPtr window){
        Rect r;if(!GetWindowRect(window,out r))throw new InvalidOperationException("Foreground window no longer exists");
        return String.Format("{0},{1},{2},{3} maximized={4} topmost={5}",r.L,r.T,r.R,r.B,IsZoomed(window),(GetWindowLong(window,-20)&8)!=0);
    }
    public static string Details(IntPtr tray,Rectangle screen,int x){
        Rect r,region;int cloak;GetWindowRect(tray,out r);int kind=GetWindowRgnBox(tray,out region);
        DwmGetWindowAttribute(tray,14,out cloak,4);
        var hit=GetAncestor(WindowFromPoint(new Point(x,screen.Bottom-1)),2);
        return String.Format("trayY={0}..{1} visible={2} region={3}({4},{5},{6},{7}) cloak={8} ex=0x{9:X} bottomHit={10} front={11}",
            r.T,r.B,IsWindowVisible(tray),kind,region.L,region.T,region.R,region.B,cloak,GetWindowLong(tray,-20),Class(hit),Class(GetForegroundWindow()));
    }
    public static int Exposure(IntPtr tray,Rectangle monitor,int x){
        Rect r;
        if(!IsWindowVisible(tray)||!GetWindowRect(tray,out r)||r.T>=monitor.Bottom||r.B<monitor.Bottom-2)return 0;
        int pixels=monitor.Bottom-Math.Max(r.T,monitor.Top);
        var hit=WindowFromPoint(new Point(x,monitor.Bottom-1-pixels/2));
        return hit==tray||GetAncestor(hit,2)==tray||GetAncestor(hit,3)==tray?pixels:0;
    }
}
'@
$dpi=[LiveTaskbar]::SetThreadDpiAwarenessContext([IntPtr](-4))
$tray=[LiveTaskbar]::FindWindow('Shell_TrayWnd',$null)
$screen=[System.Windows.Forms.Screen]::PrimaryScreen.Bounds
$original=New-Object Drawing.Point
if($tray -eq [IntPtr]::Zero -or ![LiveTaskbar]::GetCursorPos([ref]$original)){throw 'Interactive Windows desktop required'}
$originalWindow=[LiveTaskbar]::GetForegroundWindow()
$testWindow=$originalWindow
$x=$screen.Left+[int]($screen.Width*.65)
function Move-Probe([int]$y){
    if(![LiveTaskbar]::SetCursorPos($x,$y)){throw 'Pointer movement failed'}
}
function Sample-State([bool]$wantShown){
    $watch=[Diagnostics.Stopwatch]::StartNew()
    $stable=0
    do{
        $px=[LiveTaskbar]::Exposure($tray,$screen,$x)
        $matches=if($wantShown){$px -gt 12}else{$px -le 3}
        if($matches){++$stable}else{$stable=0}
        if($stable -ge 4){break}
        Start-Sleep -Milliseconds 75
    }while($watch.ElapsedMilliseconds -lt 5500)
    return [int]$px
}
function Check-Cycle([string]$scene){
    $front=[LiveTaskbar]::GetForegroundWindow()
    $placement=[LiveTaskbar]::Placement($front)
    Move-Probe ($screen.Top+[int]($screen.Height*.48))
    $idle=Sample-State $false
    Move-Probe ($screen.Bottom-1)
    $atEdge=Sample-State $true
    $edgeLayoutOK=([LiveTaskbar]::GetForegroundWindow() -eq $front -and [LiveTaskbar]::Placement($front) -eq $placement)
    Write-Host ([LiveTaskbar]::Details($tray,$screen,$x))
    Move-Probe ($screen.Top+[int]($screen.Height*.48))
    $left=Sample-State $false
    $layoutOK=($edgeLayoutOK -and [LiveTaskbar]::GetForegroundWindow() -eq $front -and [LiveTaskbar]::Placement($front) -eq $placement)
    Write-Host "$scene   away=$idle px   at-edge=$atEdge px   after-leave=$left px   foreground and placement retained=$layoutOK"
    return ($idle -le 3 -and $atEdge -gt 12 -and $left -le 3 -and $layoutOK)
}
$toggled=$false
try{
    if($ChatGPT){
        $chat=Get-Process -Name 'ChatGPT' -ErrorAction SilentlyContinue | Where-Object { $_.MainWindowHandle -ne [IntPtr]::Zero -and [LiveTaskbar]::IsZoomed($_.MainWindowHandle) } | Select-Object -First 1
        if(!$chat){throw 'A maximized ChatGPT window is required for this scenario'}
        $testWindow=$chat.MainWindowHandle
        if($testWindow -ne $originalWindow){
            $null=[LiveTaskbar]::SetForegroundWindow($testWindow)
            Start-Sleep -Milliseconds 300
            if([LiveTaskbar]::GetForegroundWindow() -ne $testWindow){throw 'Could not activate the target window'}
        }
    }
    $initialClass=[LiveTaskbar]::Class($testWindow)
    $ownerId=0
    $null=[LiveTaskbar]::GetWindowThreadProcessId($testWindow,[ref]$ownerId)
    $owner=(Get-Process -Id $ownerId -ErrorAction SilentlyContinue).ProcessName
    Write-Host "Foreground=$owner class=$initialClass zoomed=$([LiveTaskbar]::IsZoomed($testWindow)) ExplorerAutoHide=$([LiveTaskbar]::AutoHide())"
    $appOK=Check-Cycle 'Foreground'
    $desktopOK=$true
    if($Desktop -and $initialClass -notin 'WorkerW','Progman'){
        if([LiveTaskbar]::GetForegroundWindow() -ne $testWindow){throw 'Foreground changed before Show Desktop'}
        $shell=New-Object -ComObject Shell.Application
        $shell.ToggleDesktop()
        $toggled=$true
        Start-Sleep -Milliseconds 650
        $desktopClass=[LiveTaskbar]::Class([LiveTaskbar]::GetForegroundWindow())
        $surface=[LiveTaskbar]::RootAt($x,$screen.Top+[int]($screen.Height*.48))
        if($desktopClass -notin 'WorkerW','Progman' -and $surface -notin 'WorkerW','Progman'){throw "Show Desktop could not be verified (foreground=$desktopClass, surface=$surface)"}
        $desktopOK=Check-Cycle "Show Desktop (foreground=$desktopClass, surface=$surface)"
    }
    if($Verify -and (!$appOK -or !$desktopOK)){throw 'Native taskbar failed its hide/reveal/leave cycle'}
}finally{
    if($toggled){$shell.ToggleDesktop();$null=[Runtime.InteropServices.Marshal]::ReleaseComObject($shell)}
    if($testWindow -ne $originalWindow -and $originalWindow -ne [IntPtr]::Zero){$null=[LiveTaskbar]::SetForegroundWindow($originalWindow)}
    $null=[LiveTaskbar]::SetCursorPos($original.X,$original.Y)
    $null=[LiveTaskbar]::SetThreadDpiAwarenessContext($dpi)
}
