# Run from test-tablet-keyboard.ps1 -CheckApps in an interactive Windows session.
Add-Type -AssemblyName UIAutomationClient
Add-Type -ReferencedAssemblies System.Drawing -Name AppFixture -Namespace DockTest -MemberDefinition @'
[DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr w);
[DllImport("user32.dll")] public static extern IntPtr GetAncestor(IntPtr w,int flag);
[DllImport("user32.dll")] public static extern bool ClientToScreen(IntPtr w, ref System.Drawing.Point point);
'@
$fixtureDir=Join-Path $env:TEMP ('DockKeyboard-'+[Guid]::NewGuid())
$folder=New-Item -ItemType Directory -Path (Join-Path $fixtureDir 'DockSearchTest')
$page=Join-Path $fixtureDir 'test.html'
Set-Content -LiteralPath $page -Encoding UTF8 -Value '<!doctype html><title>Dock Keyboard Test</title><style>body{margin:70px}input,button{font-size:28px;padding:12px}</style><button onclick="document.querySelector(''input'').focus()">Focus elsewhere</button><p><input aria-label="Dock test search" type="search"></p>'
$chrome=$null;$shellWindow=$null;$opaqueApp=$null
function AppTap($hwnd,$element,$label,$wantOpen,[switch]$Swipe,[switch]$Opaque){
 $xy=[TabletInputProbe+Point]::new()
 if($element -is [Drawing.Point]){
  $pt=$element
  if(![DockTest.AppFixture]::ClientToScreen($hwnd,[ref]$pt)){throw 'Could not map fixture point'}
  $xy.x=$pt.X;$xy.y=$pt.Y
 }else{
  $rect=$element.Current.BoundingRectangle
  $xy.x=[int]($rect.Left+$rect.Width/2);$xy.y=[int]($rect.Top+$rect.Height/2)
 }
 $hit=[TabletInputProbe]::WindowFromPoint($xy)
 if([DockTest.AppFixture]::GetAncestor($hit,2) -ne $hwnd){throw "$label fixture point obscured: x=$($xy.x) y=$($xy.y) rect=$rect front=$([TabletInputProbe]::Front())"}
 [TabletInputProbe]::Send($hit,$xy.x,$xy.y,0x10006);Pump 75
 if($Swipe){
  foreach($dx in @(20,50,75,50,20,0)){[TabletInputProbe]::Send($hit,($xy.x+$dx),$xy.y,0x20006);Pump 30}
 }
 [TabletInputProbe]::Send($hit,$xy.x,$xy.y,0x40000)
 if($wantOpen){Pump 550;Send-KeyboardButtonTap $PID {param($ms) Pump $ms}}
 $seen=$false
 $checks=if($Opaque){55}else{30}
 foreach($i in 1..$checks){
  Pump 85
  if(!$location.Invoke($keyboard,@()).IsEmpty){$seen=$true}
 }
 $focus=[Windows.Automation.AutomationElement]::FocusedElement
 $stable=!$location.Invoke($keyboard,@()).IsEmpty
 "Real app $label : visible=$stable sawPane=$seen focus=$($focus.Current.ControlType.ProgrammaticName)"
 if(($wantOpen -and (!$stable -or (!$Opaque -and $focus.Current.ControlType -ne [Windows.Automation.ControlType]::Edit))) -or (!$wantOpen -and $seen)){
  throw "Unexpected keyboard behavior for $label"
 }
 if($stable){
  $type.GetMethod('Toggle',[Reflection.BindingFlags]'Static,NonPublic').Invoke($null,@())
  Pump 650
 }
}
$editCond=[Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::ControlTypeProperty,[Windows.Automation.ControlType]::Edit)
$subtree=[Windows.Automation.TreeScope]::Descendants
try{
 $shell=New-Object -ComObject Shell.Application
 Start-Process explorer.exe -ArgumentList ('/n,"'+$folder.FullName+'"')
 for($i=0;$i -lt 40 -and !$shellWindow;$i++){
  Pump 150
  $shellWindow=$shell.Windows() | Where-Object {try{$_.Document.Folder.Self.Path -eq $folder.FullName}catch{$false}} | Select-Object -First 1
 }
 if(!$shellWindow){throw 'Explorer test folder did not open'}
 $hwnd=[IntPtr]([long]$shellWindow.HWND)
 [DockTest.AppFixture]::SetForegroundWindow($hwnd) | Out-Null;Pump 500
 $root=[Windows.Automation.AutomationElement]::FromHandle($hwnd)
 $field=$root.FindAll($subtree,$editCond) | Where-Object {$_.Current.Name -match '搜索|Search' -or $_.Current.AutomationId -match 'Search'} | Select-Object -First 1
 if(!$field){
  $field=$root.FindAll($subtree,[Windows.Automation.Condition]::TrueCondition) | Where-Object {$_.Current.AutomationId -match 'SearchBox' -and !$_.Current.BoundingRectangle.IsEmpty} | Select-Object -First 1
 }
 if(!$field){throw 'Could not locate Explorer search box'}
 AppTap $hwnd $field 'Explorer search' $true
 $shellWindow.Quit();$shellWindow=$null;Pump 400
 $uri=[Uri]::new($page)
 $chrome=Start-Process -PassThru -FilePath "$env:ProgramFiles/Google/Chrome/Application/chrome.exe" -ArgumentList @('--no-first-run','--no-default-browser-check','--disable-background-mode',('--user-data-dir="'+(Join-Path $fixtureDir 'profile')+'"'),('--app="'+$uri.AbsoluteUri+'"'))
 for($i=0;$i -lt 50;$i++){Pump 200;$chrome.Refresh();if($chrome.MainWindowHandle -ne [IntPtr]::Zero){break}}
 $hwnd=$chrome.MainWindowHandle
 if(!$hwnd.ToInt64()){throw 'Chrome test window did not open'}
 [DockTest.AppFixture]::SetForegroundWindow($hwnd) | Out-Null
 $root=[Windows.Automation.AutomationElement]::FromHandle($hwnd)
 $cond=[Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::NameProperty,'Dock test search')
 for($i=0;$i -lt 30;$i++){Pump 200;$field=$root.FindFirst($subtree,$cond);if($field){break}}
 if(!$field){throw 'Could not locate the local browser field'}
 $cond=[Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::NameProperty,'Focus elsewhere')
 $button=$root.FindFirst($subtree,$cond)
 AppTap $hwnd $button 'browser button with autofocus' $false
 AppTap $hwnd $field 'swipe over browser search field' $false -Swipe
 AppTap $hwnd $field 'browser search field' $true
 AppTap $hwnd $field 'reopen the same browser field' $true
 $chrome.CloseMainWindow()|Out-Null
 if(!$chrome.WaitForExit(5000)){throw 'Browser fixture did not close'}
 $exe=Join-Path $fixtureDir 'DockOpaqueEditor.exe'
 & "$env:WINDIR/Microsoft.NET/Framework64/v4.0.30319/csc.exe" /nologo /target:winexe /win32manifest:work/Desktop.manifest "/out:$exe" /r:System.Windows.Forms.dll /r:System.Drawing.dll (Join-Path $PSScriptRoot OpaqueKeyboardFixture.cs)
 if($LASTEXITCODE){throw 'Could not build the custom editor fixture'}
 $opaqueApp=Start-Process $exe -PassThru
 for($i=0;$i -lt 40;$i++){Pump 100;$opaqueApp.Refresh();if($opaqueApp.MainWindowHandle -ne [IntPtr]::Zero){break}}
 $hwnd=$opaqueApp.MainWindowHandle
 [DockTest.AppFixture]::SetForegroundWindow($hwnd)|Out-Null;Pump 400
 $field=[Drawing.Point]::new(280,70);$blank=[Drawing.Point]::new(280,200)
 AppTap $hwnd $blank 'custom blank pane' $false -Opaque
 foreach($trial in 1..3){AppTap $hwnd $field "custom editor reopen $trial" $true -Opaque}
 AppTap $hwnd $blank 'blank after custom editor' $false -Opaque
}finally{
 if($opaqueApp -and !$opaqueApp.HasExited){$opaqueApp.CloseMainWindow()|Out-Null;$opaqueApp.WaitForExit(4000)|Out-Null}
 if($shellWindow){$shellWindow.Quit()}
 if($chrome -and !$chrome.HasExited){$chrome.CloseMainWindow() | Out-Null;$chrome.WaitForExit(5000) | Out-Null}
 $resolved=(Resolve-Path -LiteralPath $fixtureDir).Path
 if((Split-Path $resolved -Parent) -eq (Resolve-Path $env:TEMP).Path -and $resolved -eq $fixtureDir -and (!$chrome -or $chrome.HasExited)){
  Remove-Item -LiteralPath $resolved -Recurse -Force
 }
}
