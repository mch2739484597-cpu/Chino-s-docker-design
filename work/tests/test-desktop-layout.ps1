# Simulated Explorer buffers only. No writes to real desktop icons or settings.
param([ValidateSet('x64','x86')][string]$Architecture='x64',[string]$AppPath)
$ErrorActionPreference='Stop'
$work=Split-Path $PSScriptRoot
if(!$AppPath){
    $bin=if($Architecture -eq 'x64'){$work}else{Join-Path $work 'x86'}
    $AppPath=Join-Path $bin 'Chino Docker design.exe'
}
$app=(Resolve-Path -LiteralPath $AppPath).Path
$fx=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$dir=Join-Path $work '.qa-layout'
$null=New-Item -ItemType Directory -Force -Path $dir
$probe=Join-Path $dir "LayoutTests.$Architecture.exe"
& "$fx\csc.exe" /nologo /codepage:65001 /r:System.Drawing.dll "/platform:$Architecture" "/out:$probe" (Join-Path $PSScriptRoot 'DesktopLayoutRestoreTests.cs')
if($LASTEXITCODE){throw 'Layout test compilation failed'}
& $probe $app
if($LASTEXITCODE){throw 'Desktop layout regression'}
