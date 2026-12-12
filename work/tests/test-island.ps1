param([ValidateSet('x64','x86')][string]$Architecture='x64',[string]$AppPath,[switch]$Extended,[switch]$MusicOnly)
$ErrorActionPreference='Stop'
$work=Split-Path $PSScriptRoot
if(!$AppPath){$bin=if($Architecture -eq 'x64'){$work}else{Join-Path $work 'x86'};$AppPath=Join-Path $bin 'Chino Docker design.exe'}
$out=Join-Path $work ".qa-island-$Architecture"
$null=New-Item -ItemType Directory -Force $out
$fx='C:\Windows\Microsoft.NET\Framework64\v4.0.30319'
$refs=@('System.Drawing','System.Xaml','WPF\PresentationFramework','WPF\WindowsBase','WPF\PresentationCore','WPF\UIAutomationTypes')|ForEach-Object {"/r:$fx\$_.dll"}
$probe=Join-Path $out 'IslandTests.exe'
& "$fx\csc.exe" /nologo /codepage:65001 "/platform:$Architecture" "/out:$probe" /main:IslandTests @refs (Join-Path $PSScriptRoot 'IslandTests.cs') (Join-Path $PSScriptRoot 'PanelSettingsTests.cs')
if($LASTEXITCODE){throw 'Probe compile error'}
if($MusicOnly){
    & $probe $AppPath $out music
    if($LASTEXITCODE){throw 'Music integration regression'}
    return
}
& $probe $AppPath $out
if($LASTEXITCODE){throw 'Island regression'}
if($Extended){
    foreach($mode in 'saved','music','preferences','tablet-component','ready','late','stop','navigation','notifications'){
        & $probe $AppPath $out $mode
        if($LASTEXITCODE){throw "Island integration regression: $mode"}
    }
}
