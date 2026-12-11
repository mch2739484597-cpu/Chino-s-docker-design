param([switch]$CheckApps,[switch]$AppsOnly)
$ErrorActionPreference='Stop'
[AppContext]::SetSwitch("Switch.System.Windows.Input.Stylus.EnablePointerSupport",$true)
Add-Type -Name KeyboardDpi -Namespace DockTest -MemberDefinition @'
[DllImport("user32.dll")] public static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
'@
[DockTest.KeyboardDpi]::SetThreadDpiAwarenessContext([IntPtr](-4)) | Out-Null
Add-Type -AssemblyName PresentationFramework,System.Windows.Forms
[Threading.SynchronizationContext]::SetSynchronizationContext([Windows.Threading.DispatcherSynchronizationContext]::new())
$asm=[Reflection.Assembly]::LoadFrom((Resolve-Path 'work/Chino Docker design.exe'))
$tabletAssembly=$asm.GetType('TabletComponent').GetMethod('LoadPayload',[Reflection.BindingFlags]'NonPublic,Static').Invoke($null,@())
$type=$tabletAssembly.GetType('TabletKeyboard',$true)
$flags=[Reflection.BindingFlags]'Instance,NonPublic,Public'
function Pump([int]$ms){
 $frame=[Windows.Threading.DispatcherFrame]::new()
 $timer=[Windows.Threading.DispatcherTimer]::new()
 $timer.Interval=[TimeSpan]::FromMilliseconds($ms)
 $timer.Add_Tick({$timer.Stop();$frame.Continue=$false});$timer.Start()
 [Windows.Threading.Dispatcher]::PushFrame($frame)
}
$keyboard=[Activator]::CreateInstance($type,$true)
$window=[Windows.Forms.Form]::new()
$box=[Windows.Forms.TextBox]::new()
$box.Dock='Bottom';$box.Multiline=$true;$box.Height=64
$window.Controls.Add($box)
$launch=[Windows.Forms.Button]::new()
$launch.Text='Open';$launch.Location=[Drawing.Point]::new(70,110)
$launch.Add_Click({$box.Focus() | Out-Null})
$window.Controls.Add($launch)
$readOnly=[Windows.Forms.TextBox]::new()
$readOnly.ReadOnly=$true;$readOnly.Location=[Drawing.Point]::new(70,165)
$window.Controls.Add($readOnly)
$window.Text='Dock 触摸键盘测试';$window.Width=640;$window.Height=420
$window.StartPosition='Manual';$window.Location=[Drawing.Point]::new(64,140)
. (Join-Path $PSScriptRoot keyboard-button.ps1)
Add-Type -Path (Join-Path $PSScriptRoot TabletInputProbe.cs)
[TabletInputProbe]::Init()
try{
 if($AppsOnly){$location=$type.GetMethod('Location',$flags);. (Join-Path $PSScriptRoot keyboard-apps.ps1);return}
 $window.Show();$window.Activate();$window.WindowState='Maximized';$box.Focus() | Out-Null;Pump 250
 $location=$type.GetMethod('Location',$flags)
 $initial=$location.Invoke($keyboard,@())
 if(!$initial.IsEmpty){throw 'Close the existing system keyboard before testing'}
 function AssertQuiet($action){
  $watch=[Diagnostics.Stopwatch]::StartNew()
  do{
   Pump 35
   if(!$location.Invoke($keyboard,@()).IsEmpty -or $type.GetField('target',$flags).GetValue($keyboard) -ne [IntPtr]::Zero){throw "Unexpected keyboard after $action"}
  }while($watch.ElapsedMilliseconds -lt 850)
  "Keyboard stayed closed after $action."
 }
 function TouchControl($control){
  $p=$control.PointToScreen([Drawing.Point]::new(9,9))
  [TabletInputProbe]::Send($control.Handle,$p.X,$p.Y,0x10006);Pump 50
  [TabletInputProbe]::Send($control.Handle,$p.X,$p.Y,0x40000)
 }
 AssertQuiet 'automatic focus'
 TouchControl $readOnly
 AssertQuiet 'read-only field tap'
 TouchControl $launch
 AssertQuiet 'launcher button tap with editor autofocus'
 if(!$box.Focused){throw 'The launcher fixture did not autofocus the editor'}
 $p=$box.PointToScreen([Drawing.Point]::new(40,20))
 [TabletInputProbe]::Send($box.Handle,$p.X,$p.Y,0x10006);Pump 50
 foreach($offset in @(20,50,75,50,20,0)){
  [TabletInputProbe]::Send($box.Handle,($p.X+$offset),$p.Y,0x20006);Pump 35
 }
 [TabletInputProbe]::Send($box.Handle,$p.X,$p.Y,0x40000)
 AssertQuiet 'swipe returning to its starting point inside the editor'
 foreach($maximized in @($true,$false)){
  if(!$maximized){
   $window.WindowState='Normal'
   $screen=[Windows.Forms.Screen]::FromHandle($window.Handle).WorkingArea
   $window.Left=$screen.Left+[int](($screen.Width-$window.Width)/2)
   $window.Top=$screen.Bottom-$window.Height-20
  }
  $window.Activate();$launch.Focus() | Out-Null;Pump 200
  $before=$window.Bounds
  $point=$box.PointToScreen([Drawing.Point]::new(5,5))
  [TabletInputProbe]::Send($box.Handle,$point.X,$point.Y,0x10006);Pump 60
  [TabletInputProbe]::Send($box.Handle,$point.X,$point.Y,0x40000)
  Pump 550
  Send-KeyboardButtonTap $PID {param($ms) Pump $ms}
  $watch=[Diagnostics.Stopwatch]::StartNew()
  do{Pump 100;$pane=$location.Invoke($keyboard,@())}while($pane.IsEmpty -and $watch.ElapsedMilliseconds -lt 4800)
  if($pane.IsEmpty){
   $static=[Reflection.BindingFlags]'NonPublic,Static'
   $target=$type.GetField('target',$flags).GetValue($keyboard)
   $editor=$box.Focused
   $front=$asm.GetType('Desktop').GetMethod('GetForegroundWindow',[Reflection.BindingFlags]'Public,NonPublic,Static').Invoke($null,@())
   throw "System keyboard did not appear: point=$point editor=$editor target=$target front=$front fixture=$($window.Handle)"
  }
  Pump 650
  $field=$box.RectangleToScreen($box.ClientRectangle)
  if($field.Bottom -gt $pane.Top -or !$box.Focused){throw "Editor occluded or lost focus: $field vs $pane"}
  "Maximized=$maximized editor=$field keyboard=$pane focus=$($box.Focused)"
  if($maximized){
   Add-Type -AssemblyName UIAutomationClient
   $sample=[Windows.Point]::new($pane.Left+$pane.Width*.5,$pane.Top+$pane.Height*.8)
   $xy=[TabletInputProbe+Point]::new();$xy.x=[int]$sample.X;$xy.y=[int]$sample.Y
   $inputHwnd=[TabletInputProbe]::WindowFromPoint($xy)
   $keyboardPid=0;[TabletInputProbe]::GetWindowThreadProcessId($inputHwnd,[ref]$keyboardPid) | Out-Null
   $keyHost=(Get-Process -Id $keyboardPid).ProcessName
   if($keyHost -notin @('TextInputHost','TabTip')){throw "Cannot verify native keyboard host: $keyHost"}
   $element=[Windows.Automation.AutomationElement]::FromHandle($inputHwnd)
   $walker=[Windows.Automation.TreeWalker]::RawViewWalker
   while($parent=$walker.GetParent($element)){if($parent.Current.ProcessId -ne $keyboardPid){break};$element=$parent}
   $keys=$element.FindAll([Windows.Automation.TreeScope]::Descendants,[Windows.Automation.Condition]::TrueCondition)
   $back=$keys | Where-Object {($_.Current.Name -match '退格|删除|backspace' -or $_.Current.AutomationId -match '^e$|backspace') -and !$_.Current.BoundingRectangle.IsEmpty} | Select-Object -First 1
   if(!$back){throw "Could not locate backspace. Native key identifiers: $(($keys | ForEach-Object {$_.Current.AutomationId}) -join ',')"}
   $box.Text='test12';$box.SelectionStart=$box.Text.Length;Pump 100
   $key=$back.Current.BoundingRectangle
   $xy=[TabletInputProbe+Point]::new();$xy.x=[int]($key.Left+$key.Width/2);$xy.y=[int]($key.Top+$key.Height/2)
   $keyWindow=[TabletInputProbe]::WindowFromPoint($xy)
   $keyPid=0;[TabletInputProbe]::GetWindowThreadProcessId($keyWindow,[ref]$keyPid) | Out-Null
   if($keyPid -ne $keyboardPid){throw 'Key coordinates do not belong to the Windows keyboard'}
   if([TabletInputProbe]::Front() -ne 'powershell' -or !$box.Focused){throw 'Test editor is no longer focused'}
   [TabletInputProbe]::Send($keyWindow,$xy.x,$xy.y,0x10006);Pump 60
   [TabletInputProbe]::Send($keyWindow,$xy.x,$xy.y,0x40000);Pump 180
   if($box.Text -ne 'test1'){throw "System backspace did not edit the focused fixture; key bounds $key, point $($xy.x),$($xy.y)"}
   'Touching Backspace on the Windows keyboard edited the original input field.'
  }
  $type.GetMethod('Dismiss',$flags).Invoke($keyboard,@())
  $watch.Restart()
  do{Pump 100}while((!$location.Invoke($keyboard,@()).IsEmpty -or $window.Bounds -ne $before) -and $watch.ElapsedMilliseconds -lt 3000)
  if(!$location.Invoke($keyboard,@()).IsEmpty -or $window.Bounds -ne $before){throw "Dismissal: $before -> $($window.Bounds), pane=$($location.Invoke($keyboard,@())), state=$($window.WindowState), work=$([Windows.Forms.Screen]::PrimaryScreen.WorkingArea)"}
 }
 $window.Hide()
 $fixture=[Windows.Window]::new()
 try{
  $fixture.Title='Keyboard hit test';$fixture.Width=400;$fixture.Height=250
  $fixture.Left=120;$fixture.Top=140;$fixture.Topmost=$true
  $column=[Windows.Controls.StackPanel]::new()
  $edit=[Windows.Controls.TextBox]::new();$edit.Margin=10;$edit.Height=42
  $button=[Windows.Controls.Button]::new();$button.Content='Open';$button.Height=42
  $script:wpfClicks=0
  $button.Add_Click({$script:wpfClicks++;$edit.Focus() | Out-Null})
  $column.Children.Add($button) | Out-Null;$column.Children.Add($edit) | Out-Null
  $fixture.Content=$column;$fixture.Show();$fixture.Activate() | Out-Null;Pump 250
  $hwnd=[Windows.Interop.WindowInteropHelper]::new($fixture).Handle
  function TouchElement($element){
   $p=$element.PointToScreen([Windows.Point]::new(14,14))
   [TabletInputProbe]::Send($hwnd,$p.X,$p.Y,0x10006);Pump 50
   [TabletInputProbe]::Send($hwnd,$p.X,$p.Y,0x40000)
  }
  TouchElement $button
  AssertQuiet 'WPF button tap with autofocus inside the same window'
  if(!$edit.IsKeyboardFocused){throw "WPF button did not focus the test editor: clicks=$script:wpfClicks front=$([TabletInputProbe]::Front()) active=$($fixture.IsActive) focused=$([Windows.Input.Keyboard]::FocusedElement)"}
  TouchElement $edit
  Pump 550;Send-KeyboardButtonTap $PID {param($ms) Pump $ms}
  $watch.Restart()
  do{Pump 100}while($location.Invoke($keyboard,@()).IsEmpty -and $watch.ElapsedMilliseconds -lt 4500)
  Pump 500
  if($type.GetField('target',$flags).GetValue($keyboard) -ne $hwnd -or $location.Invoke($keyboard,@()).IsEmpty){throw 'Direct WPF editor tap was not recognized'}
  'The floating button opened the keyboard for the WPF editor.'
  $type.GetMethod('Dismiss',$flags).Invoke($keyboard,@());Pump 600
 }finally{$fixture.Close()}
 if($CheckApps){. (Join-Path $PSScriptRoot keyboard-apps.ps1)}
}finally{[TabletInputProbe]::Stop();$keyboard.Dispose();$window.Dispose()}
