# Opt-in live check. This briefly opens and restores a synthetic gradient on the active desktop.
$ErrorActionPreference='Stop'
$work=Split-Path $PSScriptRoot
$scratch=Join-Path $work '.qa-thumbnail-motion'
$null=New-Item -ItemType Directory -Path $scratch -Force
$fx=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
foreach($arch in 'x64','x86'){
    $dir=if($arch -eq 'x64'){$work}else{Join-Path $work 'x86'}
    $client=(Resolve-Path (Join-Path $dir 'Chino Docker design.exe')).Path
    $probe=Join-Path $scratch "RestorePlaybackTests-$arch.exe"
    & "$fx/csc.exe" /nologo /target:exe /codepage:65001 "/win32manifest:$work\Desktop.manifest" "/platform:$arch" "/out:$probe" /r:System.Drawing.dll /r:System.Windows.Forms.dll (Join-Path $PSScriptRoot 'RestorePlaybackTests.cs')
    if($LASTEXITCODE){throw 'Restore probe build failed'}
    & $probe $client launch
    if($LASTEXITCODE){throw "First launch check failed ($arch)"}
    & $probe $client
    if($LASTEXITCODE){throw "Live playback check failed ($arch)"}
}
