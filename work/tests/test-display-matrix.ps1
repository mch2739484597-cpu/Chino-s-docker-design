# Opt-in interactive WPF tests. The matrix uses injected screen descriptions.
# -Connected checks the attached monitors. -Shortcuts temporarily draws the
# shortcut overlays on Explorer. -LiveProcessId exercises tray + screen edges
# in an already running test build. No OS display settings are changed.
param(
    [ValidateSet('x64','x86')][string]$Architecture='x64',
    [string]$AppPath,
    [switch]$Connected,
    [switch]$Shortcuts,
    [int]$LiveProcessId=0,
    [ValidateRange(1,10)][int]$Repeat=1
)
$ErrorActionPreference='Stop'
$work=Split-Path $PSScriptRoot
$dir=if($Architecture -eq 'x64'){$work}else{Join-Path $work 'x86'}
if(!$AppPath){$AppPath=Join-Path $dir 'Chino Docker design.exe'}
$app=(Resolve-Path -LiteralPath $AppPath).Path
$scratch=Join-Path $work '.qa-displays'
$null=New-Item -ItemType Directory -Path $scratch -Force
$fx=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
if(!(Test-Path $fx)){$fx=Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319'}
$refs=@('WPF\WindowsBase','WPF\PresentationFramework','WPF\PresentationCore','WPF\UIAutomationClient','WPF\UIAutomationTypes','System.Xaml','System.Drawing','System.Windows.Forms')|ForEach-Object {"/r:$fx\$_.dll"}
$tests=@('ScalePairs','DisplayMatrixTests')
if($Connected){$tests+='SecondaryDockTests'}
if($Shortcuts){$tests+='ShortcutPlacementTests'}
if($LiveProcessId){
    $live=Get-Process -Id $LiveProcessId
    if((Get-FileHash -LiteralPath $live.Path).Hash -ne (Get-FileHash -LiteralPath $app).Hash){throw 'The running Dock must match the test binary'}
    $tests+='LiveShell236Tests'
}
foreach($test in $tests){
    $exe=Join-Path $scratch "$test-$Architecture.exe"
    & "$fx\csc.exe" /nologo /codepage:65001 /target:exe /optimize+ "/win32manifest:$work\Desktop.manifest" "/platform:$Architecture" "/out:$exe" @refs (Join-Path $PSScriptRoot "$test.cs")
    if($LASTEXITCODE){throw "Compilation failed for $test"}
}
for($run=1;$run -le $Repeat;$run++){
    "Round $run / $Repeat  $Architecture"
    foreach($test in $tests){
        $exe=Join-Path $scratch "$test-$Architecture.exe"
        if($test -eq 'LiveShell236Tests'){& $exe $LiveProcessId}else{& $exe $app}
        if($LASTEXITCODE){throw "$test failed ($Architecture, round $run)"}
    }
}
