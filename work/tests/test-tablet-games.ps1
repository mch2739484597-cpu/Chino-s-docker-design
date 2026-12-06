# Run with the installed Dock in tablet mode. Only local test windows are started.
$ErrorActionPreference='Stop'
Add-Type -AssemblyName UIAutomationClient
Add-Type -Namespace DockTest -Name GameProbe -MemberDefinition @'
[DllImport("user32.dll")] public static extern bool PostMessage(IntPtr hwnd,uint msg,IntPtr wParam,IntPtr lParam);
[DllImport("user32.dll")] public static extern bool IsIconic(IntPtr hwnd);
[DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hwnd);
[DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
'@
$dock=Get-Process -Name 'Chino Docker design'
$asm=[Reflection.Assembly]::LoadFrom($dock.Path)
Add-Type -Path (Join-Path $PSScriptRoot TabletInputProbe.cs)
$check=$asm.GetType('Dock').GetMethod('GameLaunch',[Reflection.BindingFlags]'Static,NonPublic')
foreach($case in @(
 @('RiotClientServices.exe','--launch-product=valorant --launch-patchline=live',$true),
 @('Launcher.exe','--game=Endfield --reason=4',$true),
 @('steam://rungameid/730','',$true),@('steam.exe','',$false),@('PowerPoint.exe','',$false),
 @('RiotClientServices.exe','',$false),@('cs2.exe','-windowed',$false))){
 if($check.Invoke($null,@($case[0],$case[1])) -ne $case[2]){throw "Launch policy failed for $($case[0])"}
}
$dir=New-Item -ItemType Directory (Join-Path $env:TEMP ('tablet-game-test-'+[Guid]::NewGuid()))
try{
 $source=Join-Path $dir.FullName 'Fixture.cs'
 Set-Content $source @'
using System;
using System.Windows.Forms;
class Fixture:Form {
 [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr value);
 [STAThread] static void Main(){
  SetProcessDpiAwarenessContext(new IntPtr(-4));
  var f=new Fixture{Text="Dock fullscreen test",TopMost=true,FormBorderStyle=FormBorderStyle.None,StartPosition=FormStartPosition.Manual,Bounds=Screen.PrimaryScreen.Bounds};
  f.Shown+=(s,e)=>{f.Bounds=Screen.PrimaryScreen.Bounds;f.Activate();};
  Application.Run(f);
 }
}
'@
 $ordinary=Join-Path $dir.FullName 'Viewer.exe'
 & "$env:windir/Microsoft.NET/Framework64/v4.0.30319/csc.exe" /nologo /target:winexe /r:System.Windows.Forms.dll /r:System.Drawing.dll "/out:$ordinary" $source
 if($LASTEXITCODE){throw 'Could not build test fixture'}
 $game=Join-Path $dir.FullName 'cs2.exe';Copy-Item $ordinary $game
 foreach($exe in @($ordinary,$game)){
  $process=Start-Process $exe -PassThru
  try{
   $process.WaitForInputIdle(5000)|Out-Null
   for($i=0;$i -lt 60 -and !$process.MainWindowHandle.ToInt64();$i++){Start-Sleep -Milliseconds 40;$process.Refresh()}
   $hwnd=$process.MainWindowHandle
   [DockTest.GameProbe]::SetForegroundWindow($hwnd)|Out-Null
   if(![DockTest.GameProbe]::IsIconic($hwnd) -and [DockTest.GameProbe]::GetForegroundWindow() -ne $hwnd){
    $pt=[TabletInputProbe+Point]::new();$pt.x=320;$pt.y=350
    if([TabletInputProbe]::WindowFromPoint($pt) -ne $hwnd){throw 'Test surface is covered'}
    [TabletInputProbe]::Init()
    try{[TabletInputProbe]::Send($hwnd,$pt.x,$pt.y,0x10006);Start-Sleep -Milliseconds 65;[TabletInputProbe]::Send($hwnd,$pt.x,$pt.y,0x40000)}finally{[TabletInputProbe]::Stop()}
   }
   Start-Sleep -Milliseconds 1800
   $minimized=[DockTest.GameProbe]::IsIconic($hwnd)
   Write-Host "Fixture $($process.ProcessName) minimized=$minimized"
   if($minimized -ne ($exe -eq $game)){
    $bounds=[Windows.Automation.AutomationElement]::FromHandle($hwnd).Current.BoundingRectangle
    $full=$asm.GetType('DesktopIcons').GetMethod('Fullscreen',[Reflection.BindingFlags]'NonPublic,Static').Invoke($null,@($hwnd))
    throw "Unexpected tablet fullscreen policy. Foreground=$([DockTest.GameProbe]::GetForegroundWindow()) fixture=$hwnd bounds=$bounds full=$full"
   }
   if($exe -eq $game){
    $el=[Windows.Automation.AutomationElement];$filter=[Windows.Automation.PropertyCondition]::new($el::ProcessIdProperty,$dock.Id)
    $ack=$false
    $windows=$el::RootElement.FindAll([Windows.Automation.TreeScope]::Children,$filter)
    $dialogFilter=[Windows.Automation.PropertyCondition]::new($el::ClassNameProperty,'#32770')
    $dialogs=foreach($owner in $windows){$owner.FindAll([Windows.Automation.TreeScope]::Subtree,$dialogFilter)}
    foreach($win in $dialogs){
     if($win.Current.ClassName -ne '#32770'){continue}
     $message=$win.FindFirst([Windows.Automation.TreeScope]::Descendants,[Windows.Automation.PropertyCondition]::new($el::NameProperty,'平板模式下不支持打开此类全屏游戏，请切换到键鼠桌面模式后使用。'))
     if(!$message){continue}
     $ack=[DockTest.GameProbe]::PostMessage([IntPtr]$win.Current.NativeWindowHandle,0x111,[IntPtr]1,[IntPtr]::Zero);break
    }
    if(!$ack){throw 'Expected tablet mode message did not appear'}
   }
  }finally{if(!$process.HasExited){$process.CloseMainWindow()|Out-Null;if(!$process.WaitForExit(1500)){$process.Kill();$process.WaitForExit()}}}
 }
}finally{
 $path=(Resolve-Path $dir.FullName).Path
 if((Split-Path $path -Parent) -eq (Resolve-Path $env:TEMP).Path -and (Split-Path $path -Leaf) -like 'tablet-game-test-*'){Remove-Item -LiteralPath $path -Recurse -Force}
}
