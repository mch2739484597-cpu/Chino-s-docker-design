# -Engine exercises WebView2 against built-in offline pages. Run build.ps1 first.
param([ValidateSet('x64','x86')][string]$Architecture='x64',[switch]$Engine)
$ErrorActionPreference='Stop'
$work=Split-Path $PSScriptRoot
$bin=if($Architecture -eq 'x86'){Join-Path $work 'x86'}else{$work}
$fx='C:\Windows\Microsoft.NET\Framework64\v4.0.30319'
$out=Join-Path $work ('.qa-island-web-'+[Guid]::NewGuid().ToString('N'))
$null=New-Item -ItemType Directory -Path $out
$refs=@('System.Drawing','System.Runtime.Serialization','System.Xml','System.Xaml','WPF\PresentationCore','WPF\PresentationFramework','WPF\WindowsBase') |
    ForEach-Object {"/r:$fx\$_.dll"}
foreach($name in 'Microsoft.Web.WebView2.Core.dll','Microsoft.Web.WebView2.Wpf.dll','WebView2Loader.dll'){
    Copy-Item -LiteralPath (Join-Path $bin $name) -Destination $out
    if($name -ne 'WebView2Loader.dll'){$refs+="/r:$out\$name"}
}
$exe=Join-Path $out 'IslandWebTests.exe'
& "$fx\csc.exe" /nologo /utf8output /target:exe "/platform:$Architecture" /codepage:65001 /define:CHINO_WEB_TEST "/resource:$work\IslandChatPage.js,IslandChatPage.js" "/out:$exe" @refs (Join-Path $work 'IslandWebChat.cs') (Join-Path $PSScriptRoot 'IslandWebTests.cs')
if($LASTEXITCODE){throw 'Web assistant tests failed to compile'}
if($Engine){& $exe --engine}else{& $exe}
if($LASTEXITCODE){throw 'Web assistant regression'}
