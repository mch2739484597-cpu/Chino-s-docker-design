param([switch]$Grid)
$ErrorActionPreference='Stop'
[AppContext]::SetSwitch('Switch.System.Windows.Input.Stylus.EnablePointerSupport',$true)
Add-Type -AssemblyName PresentationFramework
[Threading.SynchronizationContext]::SetSynchronizationContext([Windows.Threading.DispatcherSynchronizationContext]::new())
Add-Type -Path (Join-Path $PSScriptRoot TabletInputProbe.cs)
Add-Type -ReferencedAssemblies WindowsBase,PresentationCore -TypeDefinition @'
using System;
using System.Windows.Media;
using System.Runtime.InteropServices;
public static class ShelfTest {
 public static ImageSource Icon(string path){return null;}
 public static int Launches;
 public static void Launch(object ignored){Launches++;}
 [DllImport("user32.dll")] public static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
}
'@
[ShelfTest]::SetThreadDpiAwarenessContext([IntPtr](-4))|Out-Null
function Pump([int]$ms){
 $frame=[Windows.Threading.DispatcherFrame]::new()
 $timer=[Windows.Threading.DispatcherTimer]::new([Windows.Threading.DispatcherPriority]::Normal);$timer.Interval=[TimeSpan]::FromMilliseconds($ms)
 $timer.Add_Tick({$timer.Stop();$frame.Continue=$false});$timer.Start();[Windows.Threading.Dispatcher]::PushFrame($frame)
}
$asm=[Reflection.Assembly]::LoadFrom((Resolve-Path 'work/Chino Docker design.exe'))
$flags=[Reflection.BindingFlags]'Instance,Public,NonPublic'
$type=$asm.GetType('AppShelf');$app=$asm.GetType('CatalogApp')
$ctor=$type.GetConstructors($flags)[0];$parameters=$ctor.GetParameters()
$icon=[Delegate]::CreateDelegate($parameters[1].ParameterType,[ShelfTest].GetMethod('Icon'))
$launch=[Delegate]::CreateDelegate($parameters[3].ParameterType,[ShelfTest].GetMethod('Launch'))
$items=[Activator]::CreateInstance($type.GetMethod('SetApps',$flags).GetParameters()[0].ParameterType)
foreach($i in 1..72){
 $item=[Activator]::CreateInstance($app,$true)
 $app.GetField('Name',$flags).SetValue($item,"Example $i");$app.GetField('Target',$flags).SetValue($item,"fixture$i")
 $items.Add($item)
}
[TabletInputProbe]::Init()
try{
 $indexed=!$Grid
  $shelf=$ctor.Invoke(@($indexed,$icon,[Threading.SemaphoreSlim]::new(3),$launch,$null,$null))
  $window=[Windows.Window]::new();$window.Width=600;$window.Height=400;$window.Topmost=$true;$window.Content=$shelf
  try{
   $window.Show();$window.Activate()|Out-Null;$type.GetMethod('SetApps',$flags).Invoke($shelf,@(,$items));Pump 450
   $scroll=$type.GetField('scroll',$flags).GetValue($shelf)
   $start=$scroll.PointToScreen([Windows.Point]::new(120,270))
   $xy=[TabletInputProbe+Point]::new();$xy.x=$start.X;$xy.y=$start.Y;$hwnd=[TabletInputProbe]::WindowFromPoint($xy)
   if($hwnd -ne [Windows.Interop.WindowInteropHelper]::new($window).Handle){throw 'Test scroller obscured'}
   [TabletInputProbe]::Send($hwnd,$xy.x,$xy.y,0x10006);Pump 65
   foreach($n in 1..12){[TabletInputProbe]::Send($hwnd,$xy.x,($xy.y-12*$n),0x20006);Pump 18}
   [TabletInputProbe]::Send($hwnd,$xy.x,($xy.y-144),0x40000);Pump 450
   "Indexed=$indexed offset=$($scroll.VerticalOffset) accidental launches=$([ShelfTest]::Launches)"
   if($scroll.VerticalOffset -lt 40 -or [ShelfTest]::Launches){throw 'Touch swipe did not scroll cleanly'}
  }finally{$window.Close()}
}finally{[TabletInputProbe]::Stop()}
