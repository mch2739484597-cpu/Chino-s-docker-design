param([switch]$Live,[string]$MusicFixtures,[switch]$LiveMusic)
$ErrorActionPreference = 'Stop'
$work = Split-Path $PSScriptRoot
$fx = Join-Path $env:SystemRoot 'Microsoft.NET\Framework64\v4.0.30319'
$exe = Join-Path ([IO.Path]::GetTempPath()) ("ChinoUpdateTest-" + [guid]::NewGuid() + ".exe")
$sources = @('GitHubNetwork.cs','GitHubDownload.cs','GitHubUpdates.cs','DockUpdates.cs','RunLog.cs','MusicComponents.cs') | ForEach-Object { Join-Path $work $_ }
$refs = @('System.Net.Http','System.IO.Compression','System.Runtime.Serialization','System.Xaml','WPF\WindowsBase','WPF\PresentationCore','WPF\PresentationFramework','System.Windows.Forms') | ForEach-Object { "/r:$fx\$_.dll" }
try {
    & "$fx\csc.exe" /nologo /codepage:65001 /platform:x64 "/out:$exe" @refs @sources (Join-Path $PSScriptRoot 'GitHubUpdateTests.cs')
    if ($LASTEXITCODE) { throw 'Test compilation failed' }
    $testArgs = @()
    if ($Live) { $testArgs += '--live' }
    if ($LiveMusic) { $testArgs += '--live-music' }
    if ($MusicFixtures) { $testArgs += @('--music-fixtures',(Get-Item -LiteralPath $MusicFixtures).FullName) }
    & $exe @testArgs
    if ($LASTEXITCODE) { throw 'Update tests failed' }
} finally {
    if (Test-Path -LiteralPath $exe) { Remove-Item -LiteralPath $exe }
}
