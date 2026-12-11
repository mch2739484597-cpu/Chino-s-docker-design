# Verify a real pointer sequence against the floating HWND without opening the system keyboard.
$ErrorActionPreference='Stop'
[AppContext]::SetSwitch("Switch.System.Windows.Input.Stylus.EnablePointerSupport",$true)
Add-Type -AssemblyName PresentationFramework
Add-Type -Path (Join-Path $PSScriptRoot TabletInputProbe.cs)
$assembly=[Reflection.Assembly]::LoadFrom((Join-Path (Split-Path $PSScriptRoot) 'Chino Docker design.exe'))
$tabletAssembly=$assembly.GetType('TabletComponent').GetMethod('LoadPayload',[Reflection.BindingFlags]'NonPublic,Static').Invoke($null,@())
$type=$tabletAssembly.GetType('TabletKeyboardButton')
$flags=[Reflection.BindingFlags]'NonPublic,Instance'
$anchorPath='HKCU:\Software\LumaDock\Tablet'
$saved=(Get-ItemProperty -LiteralPath $anchorPath -ErrorAction SilentlyContinue).KeyboardAnchor
function Pump([int]$ms){
 $frame=[Windows.Threading.DispatcherFrame]::new()
 $timer=[Windows.Threading.DispatcherTimer]::new();$timer.Interval=[TimeSpan]::FromMilliseconds($ms)
 $timer.Add_Tick({$timer.Stop();$frame.Continue=$false});$timer.Start();[Windows.Threading.Dispatcher]::PushFrame($frame)
}
$window=$type.GetConstructors($flags)[0].Invoke(@([Action]{$script:taps++}))
$script:taps=0
try{
 $window.Show();Pump 220
 $hwnd=[Windows.Interop.WindowInteropHelper]::new($window).Handle
 [TabletInputProbe]::Init()
 $r=$type.GetMethod('Limits',$flags).Invoke($window,@())
 foreach($edge in 'Left','Top','Right','BottomLeft','BottomRight'){
  $center=[Windows.Point]::new($window.Width/2,$window.Height/2)
  $origin=$window.PointToScreen($center)
  $x=$r.Left+$r.Width*.56;$y=$r.Top+$r.Height*.46
  switch($edge){
   Left{$x=$r.Left+60} Right{$x=$r.Right-60} Top{$y=$r.Top+50}
   BottomLeft{$x=$r.Left+$r.Width*.36;$y=$r.Bottom-12}
   BottomRight{$x=$r.Left+$r.Width*.64;$y=$r.Bottom-12}
  }
  $end=$window.PointToScreen([Windows.Point]::new($x-$window.Left+$center.X,$y-$window.Top+$center.Y))
  [TabletInputProbe]::Send($hwnd,$origin.X,$origin.Y,0x10006);Pump 35
  foreach($i in 1..12){
   [TabletInputProbe]::Send($hwnd,($origin.X+($end.X-$origin.X)*$i/12),($origin.Y+($end.Y-$origin.Y)*$i/12),0x20006);Pump 22
  }
  if([Math]::Abs($window.Left-$x) -gt 4 -or [Math]::Abs($window.Top-$y) -gt 4){throw "Pointer lost during drag to $edge. Expected $x,$y actual $($window.Left),$($window.Top)"}
  [TabletInputProbe]::Send($hwnd,$end.X,$end.Y,0x40000);Pump 300
  $expected=$edge.Replace('Bottom','')
  $actual=if($expected -eq 'Top'){$window.Top}else{$window.Left}
  if([Math]::Abs($actual-$r.$expected) -gt 2 -or $script:taps -ne 0){throw "Unexpected $edge anchor or drag toggled keyboard"}
  "Drag to $edge docked on $expected"
 }
 $p=$window.PointToScreen([Windows.Point]::new($window.Width/2,$window.Height/2))
 [TabletInputProbe]::Send($hwnd,$p.X,$p.Y,0x10006);Pump 55
 [TabletInputProbe]::Send($hwnd,$p.X,$p.Y,0x40000);Pump 120
 if($script:taps -ne 1){throw "One tap produced $script:taps keyboard toggles"}
 'One tap -> one toggle'
 foreach($old in 32003,38003){
  Set-ItemProperty -LiteralPath $anchorPath -Name KeyboardAnchor -Value $old
  $restored=$type.GetConstructors($flags)[0].Invoke(@([Action]{}))
  try{
   $expected=if($old -eq 32003){'Left'}else{'Right'}
   $encoded=(Get-ItemProperty -LiteralPath $anchorPath).KeyboardAnchor
   if([Math]::Abs($restored.Left-$r.$expected) -gt 2 -or $encoded -ge 30003){throw "Legacy anchor $old did not migrate to $expected"}
   "Legacy bottom anchor migrated to $expected"
  }finally{$restored.Close()}
 }
}finally{
 [TabletInputProbe]::Stop();$window.Close()
 if($null -eq $saved){Remove-ItemProperty -LiteralPath $anchorPath -Name KeyboardAnchor -ErrorAction SilentlyContinue}else{Set-ItemProperty -LiteralPath $anchorPath -Name KeyboardAnchor -Value $saved}
}
