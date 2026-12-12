# Private desktop with synthetic windows only. No Explorer or user input.
param([ValidateSet('x64','x86')][string]$Architecture='x64',[string]$AppPath)
$ErrorActionPreference='Stop'
$work=Split-Path $PSScriptRoot
if(!$AppPath){
    $bin=if($Architecture -eq 'x64'){$work}else{Join-Path $work 'x86'}
    $AppPath=Join-Path $bin 'Chino Docker design.exe'
}
$app=(Resolve-Path -LiteralPath $AppPath).Path
$out=Join-Path $work ".qa-tray-glass-$Architecture"
$null=New-Item -ItemType Directory -Force -Path $out
$fx=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$refs=@('WPF\WindowsBase','WPF\PresentationCore','WPF\PresentationFramework','System.Xaml','System.Drawing','System.Windows.Forms') |
    ForEach-Object {"/r:$fx\$_.dll"}
$probe=Join-Path $out 'TrayGlassTests.exe'
& "$fx\csc.exe" /nologo /codepage:65001 "/platform:$Architecture" "/out:$probe" @refs (Join-Path $PSScriptRoot 'TrayGlassTests.cs')
if($LASTEXITCODE){throw 'Tray glass test compilation failed'}
& $probe $app
if($LASTEXITCODE){throw 'Tray glass check failed'}
