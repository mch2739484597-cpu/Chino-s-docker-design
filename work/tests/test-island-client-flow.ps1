# Check the native editor flow against an isolated offline WebView2 fixture. Run build.ps1 first.
param([ValidateSet('x64','x86')][string]$Architecture='x64',[switch]$HiddenWindow)
$ErrorActionPreference='Stop'
$work=Split-Path $PSScriptRoot
$bin=if($Architecture -eq 'x86'){Join-Path $work 'x86'}else{$work}
$fx='C:\Windows\Microsoft.NET\Framework64\v4.0.30319'
$out=Join-Path $work ('.qa-island-fixture-'+[Guid]::NewGuid().ToString('N'))
$null=New-Item -ItemType Directory -Path $out
$refs=@('System.Drawing','System.Runtime.Serialization','System.Xml','System.Xaml','WPF\PresentationCore','WPF\PresentationFramework','WPF\UIAutomationClient','WPF\UIAutomationTypes','WPF\WindowsBase') |
    ForEach-Object {"/r:$fx\$_.dll"}
foreach($name in 'Microsoft.Web.WebView2.Core.dll','Microsoft.Web.WebView2.Wpf.dll','WebView2Loader.dll'){
    Copy-Item -LiteralPath (Join-Path $bin $name) -Destination $out
    if($name -ne 'WebView2Loader.dll'){$refs+="/r:$out\$name"}
}
$exe=Join-Path $out 'IslandDoubaoFlow.exe'
& "$fx\csc.exe" /nologo /utf8output /target:exe "/platform:$Architecture" /codepage:65001 "/out:$exe" @refs (Join-Path $PSScriptRoot 'IslandDoubaoFlow.cs')
if($LASTEXITCODE){throw 'Offline flow failed to compile'}
if($HiddenWindow){& $exe (Join-Path $bin 'Chino Docker design.exe') --hidden}else{& $exe (Join-Path $bin 'Chino Docker design.exe')}
if($LASTEXITCODE){throw 'Offline flow failed'}
