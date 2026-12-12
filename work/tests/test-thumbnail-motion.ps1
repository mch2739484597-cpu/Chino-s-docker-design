# Compile just the production placement and animation loop. No test windows are shown.
$ErrorActionPreference='Stop'
$work=Split-Path $PSScriptRoot
$fx=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$scratch=Join-Path $work '.qa-thumbnail-motion'
$null=New-Item -ItemType Directory -Path $scratch -Force
$refs=@('/r:System.Drawing.dll',"/r:$fx\WPF\WindowsBase.dll","/r:$fx\WPF\PresentationCore.dll")
foreach($arch in 'x64','x86'){
    $probe=Join-Path $scratch "ThumbnailMotionTests-$arch.exe"
    & "$fx\csc.exe" /nologo /target:exe /codepage:65001 "/platform:$arch" "/out:$probe" @refs (Join-Path $work 'ThumbnailMotion.cs') (Join-Path $PSScriptRoot 'ThumbnailMotionTests.cs')
    if($LASTEXITCODE){throw "Thumbnail motion test build failed ($arch)"}
    & $probe
    if($LASTEXITCODE){throw "Thumbnail motion test failed ($arch)"}
    $handoff=Join-Path $scratch "WindowSwitchStagingTests-$arch.exe"
    & "$fx\csc.exe" /nologo /noconfig /r:System.dll /r:System.Core.dll /target:exe /codepage:65001 "/platform:$arch" "/out:$handoff" @refs (Join-Path $work 'WindowSwitchAnimation.cs') (Join-Path $work 'LaunchTransition.cs') (Join-Path $PSScriptRoot 'WindowSwitchStagingTests.cs')
    if($LASTEXITCODE){throw "Restore handoff test build failed ($arch)"}
    & $handoff
    if($LASTEXITCODE){throw "Restore handoff regression ($arch)"}
}
