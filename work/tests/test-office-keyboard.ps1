# Run in an interactive Windows PowerShell STA session with the installed Dock in tablet mode.
param([switch]$Wps)
$ErrorActionPreference='Stop'
Add-Type -AssemblyName PresentationFramework,System.Drawing
Add-Type -Name OfficeProbe -Namespace DockTest -MemberDefinition @'
[DllImport("user32.dll")] public static extern IntPtr SetThreadDpiAwarenessContext(IntPtr c);
[DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
[DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
[DllImport("user32.dll")] public static extern IntPtr GetAncestor(IntPtr h,int f);
'@
[DockTest.OfficeProbe]::SetThreadDpiAwarenessContext([IntPtr](-4))|Out-Null
$a=[Reflection.Assembly]::LoadFrom((Resolve-Path 'work/Chino Docker design.exe'))
$tabletAssembly=$a.GetType('TabletComponent').GetMethod('LoadPayload',[Reflection.BindingFlags]'NonPublic,Static').Invoke($null,@())
$k=$tabletAssembly.GetType('TabletKeyboard');$static=[Reflection.BindingFlags]'Static,NonPublic'
$obj=[Runtime.Serialization.FormatterServices]::GetUninitializedObject($k)
$location=$k.GetMethod('Location',[Reflection.BindingFlags]'Instance,NonPublic')
Add-Type -Path (Resolve-Path work/tests/TabletInputProbe.cs)
[TabletInputProbe]::Init()
. (Join-Path $PSScriptRoot keyboard-button.ps1)
function CheckTap($label,$h,$x,$y,[switch]$VerifyWpsInput){
 [DockTest.OfficeProbe]::SetForegroundWindow($h)|Out-Null; Start-Sleep -Milliseconds 350
 $p=[TabletInputProbe+Point]::new();$p.x=$x;$p.y=$y
 $hit=[TabletInputProbe]::WindowFromPoint($p)
 if([DockTest.OfficeProbe]::GetAncestor($hit,2) -ne [DockTest.OfficeProbe]::GetAncestor($h,2)){throw "$label test obscured"}
 [TabletInputProbe]::Send($hit,$x,$y,0x10006);Start-Sleep -Milliseconds 70;[TabletInputProbe]::Send($hit,$x,$y,0x40000)
 Start-Sleep -Milliseconds 550
 Send-KeyboardButtonTap (Get-Process -Name 'Chino Docker design').Id {param($ms) Start-Sleep -Milliseconds $ms}
 for($i=0;$i -lt 28;$i++){Start-Sleep -Milliseconds 130;if(!$location.Invoke($obj,@()).IsEmpty){break}}
 Start-Sleep -Milliseconds 350
 $pane=$location.Invoke($obj,@())
 $visible=!$pane.IsEmpty
 Write-Host "$label system keyboard=$visible"
 if($visible -and $VerifyWpsInput){
  $xy=[TabletInputProbe+Point]::new()
  $xy.x=[int]($pane.Left+$pane.Width/2);$xy.y=[int]($pane.Top+$pane.Height*.8)
  $keyboardWindow=[TabletInputProbe]::WindowFromPoint($xy)
  $keyboardPid=0;[TabletInputProbe]::GetWindowThreadProcessId($keyboardWindow,[ref]$keyboardPid)|Out-Null
  if((Get-Process -Id $keyboardPid).ProcessName -notin 'TextInputHost','TabTip'){throw 'Keyboard bounds not owned by Windows input host'}
  $node=[Windows.Automation.AutomationElement]::FromHandle($keyboardWindow)
  $walker=[Windows.Automation.TreeWalker]::RawViewWalker
  while($parent=$walker.GetParent($node)){if($parent.Current.ProcessId -ne $keyboardPid){break};$node=$parent}
  $keys=$node.FindAll([Windows.Automation.TreeScope]::Descendants,[Windows.Automation.Condition]::TrueCondition)
  $back=$keys | Where-Object {($_.Current.Name -match '退格|删除|backspace' -or $_.Current.AutomationId -match '^e$|backspace') -and !$_.Current.BoundingRectangle.IsEmpty} | Select-Object -First 1
  if(!$back){throw 'Backspace not found on Windows touch keyboard'}
  $rect=$back.Current.BoundingRectangle
  $xy.x=[int]($rect.Left+$rect.Width/2);$xy.y=[int]($rect.Top+$rect.Height/2)
  $key=[TabletInputProbe]::WindowFromPoint($xy);$owner=0;[TabletInputProbe]::GetWindowThreadProcessId($key,[ref]$owner)|Out-Null
  if($owner -ne $keyboardPid -or [DockTest.OfficeProbe]::GetForegroundWindow() -ne $h -or $ppt.ActivePresentation.Name -ne $pres.Name -or $win.Selection.Type -ne 3){throw 'WPS test text is no longer the input target'}
  $before=$shape.TextFrame.TextRange.Text
  [TabletInputProbe]::Send($key,$xy.x,$xy.y,0x10006);Start-Sleep -Milliseconds 70
  [TabletInputProbe]::Send($key,$xy.x,$xy.y,0x40000);Start-Sleep -Milliseconds 450
  if($shape.TextFrame.TextRange.Text.Length -ge $before.Length){throw 'WPS did not receive the soft keyboard edit'}
  Write-Host 'Windows touch keyboard Backspace edited the test slide.'
 }
 if($visible){$k.GetMethod('Toggle',$static).Invoke($null,@());Start-Sleep -Milliseconds 700}
 return $visible
}
try{
 if($Wps){
  $dock=Get-Process -Name 'Chino Docker design' -ErrorAction Stop | Select-Object -First 1
  $ppt=New-Object -ComObject KWPP.Application
  $ppt.Visible=-1
  $pres=$ppt.Presentations.Add(-1)
  try{
   $slide=$pres.Slides.Add(1,12)
   $shape=$slide.Shapes.AddTextbox(1,80,80,420,80)
   $shape.TextFrame.TextRange.Text='Dock keyboard test'
   $win=$ppt.ActiveWindow
   $ppt.Activate();$win.Activate()
   $win.View.Zoom=100
   $shape.TextFrame.TextRange.Font.Size=32
   $range=$shape.TextFrame.TextRange.Characters(3,1)
   $range.Select();Start-Sleep -Milliseconds 500
   Add-Type -AssemblyName UIAutomationClient
   $root=[Windows.Automation.AutomationElement]::RootElement
   $windows=$root.FindAll([Windows.Automation.TreeScope]::Children,[Windows.Automation.Condition]::TrueCondition)
   $fixture=$windows | Where-Object {$_.Current.Name.Contains($pres.Name) -and (Get-Process -Id $_.Current.ProcessId).ProcessName -in 'wps','wpp'} | Select-Object -First 1
   if(!$fixture){throw 'Could not locate the newly created WPS presentation window'}
   $hwnd=[IntPtr]$fixture.Current.NativeWindowHandle
   foreach($i in 1..3){
    $x=$win.PointsToScreenPixelsX($range.BoundLeft+$range.BoundWidth/2)
    $y=$win.PointsToScreenPixelsY($range.BoundTop+$range.BoundHeight/2)
    if(!(CheckTap "WPS slide text $i" $hwnd $x $y -VerifyWpsInput:($i -eq 3))){throw "WPS keyboard missed on tap $i"}
    if($dock.HasExited){throw 'Dock exited while editing the WPS slide'}
   }
  }finally{$pres.Saved=-1;$pres.Close()}
  return
 }
 try{
  $word=New-Object -ComObject Word.Application;$doc=$word.Documents.Add();$word.Visible=$true
  $doc.Content.Text='Dock keyboard test';$word.Activate();$win=$word.ActiveWindow
  $range=$doc.Range(2,3);$range.Select()
  Start-Sleep -Milliseconds 900
  $x=$y=$w=$h=0;$win.GetPoint([ref]$x,[ref]$y,[ref]$w,[ref]$h,$range)
  $wordResult=CheckTap 'Word document text' ([IntPtr]$win.Hwnd) ([int]($x+$w/2)) ([int]($y+$h/2))
 }catch{Write-Host "Word check: $($_.Exception.Message)"}finally{if($doc){$doc.Close(0)}}
 try{
  $ppt=New-Object -ComObject PowerPoint.Application;$pres=$ppt.Presentations.Add(-1)
  $slide=$pres.Slides.Add(1,12);$shape=$slide.Shapes.AddTextbox(1,80,80,420,80);$shape.TextFrame.TextRange.Text='Dock keyboard test'
  $ppt.Activate();$win=$ppt.ActiveWindow;$shape.TextFrame.TextRange.Characters(3,1).Select()
  Start-Sleep -Milliseconds 1000
  $range=$shape.TextFrame.TextRange.Characters(3,1)
  $x=$win.PointsToScreenPixelsX($range.BoundLeft+$range.BoundWidth/2)
  $y=$win.PointsToScreenPixelsY($range.BoundTop+$range.BoundHeight/2)
  $pptResult=CheckTap 'PowerPoint slide text' ([IntPtr]$ppt.HWND) $x $y
 }catch{Write-Host "PPT check: $($_.Exception.Message)"}finally{if($pres){$pres.Saved=-1;$pres.Close()}}
}finally{[TabletInputProbe]::Stop()}
if(!$wordResult -or !$pptResult){exit 1}
