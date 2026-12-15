# Opt-in only. The test temporarily uses the mouse and opens the running
# beta's tray and control center. Leave the pointer idle until it finishes.
param(
    [Parameter(Mandatory=$true)][int]$LiveProcessId,
    [ValidateRange(1,5)][int]$Repeat=1,
    [switch]$Rapid,
    [string]$AppPath
)
$ErrorActionPreference='Stop'
$work=Split-Path $PSScriptRoot
if(!$AppPath){$AppPath=Join-Path $work 'Chino Docker design.exe'}
$live=Get-Process -Id $LiveProcessId
if($live.SessionId -ne [System.Diagnostics.Process]::GetCurrentProcess().SessionId -or
   $live.ProcessName -ne 'Chino Docker design' -or
   (Get-FileHash -LiteralPath $live.Path).Hash -ne (Get-FileHash -LiteralPath $AppPath).Hash){
    throw 'Specify a running Dock from this session and the matching build path'
}
$fx=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
if(!(Test-Path $fx)){$fx=Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319'}
$refs=@('WPF\WindowsBase','WPF\UIAutomationClient','WPF\UIAutomationTypes','System.Drawing','System.Windows.Forms') |
    ForEach-Object {"/r:$fx\$_.dll"}
$scratch=Join-Path $work '.qa-displays'
$null=New-Item -ItemType Directory -Force -Path $scratch
$exe=Join-Path $scratch 'TrayPanelSwitchTests.exe'
& "$fx\csc.exe" /nologo /codepage:65001 /optimize+ "/out:$exe" @refs (Join-Path $PSScriptRoot 'TrayPanelSwitchTests.cs')
if($LASTEXITCODE){throw 'Could not build the tray switch test'}
if($Rapid){& $exe $LiveProcessId $Repeat rapid}else{& $exe $LiveProcessId $Repeat}
if($LASTEXITCODE){throw 'Tray switch test failed'}
