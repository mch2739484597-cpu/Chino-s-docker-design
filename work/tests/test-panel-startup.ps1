param(
    [ValidateSet('x64','x86')][string]$Architecture = 'x64',
    [string]$AppPath,
    [switch]$TabletComponent,
    [switch]$LogonTask,
    [switch]$Notifications
)
$ErrorActionPreference = 'Stop'
$work = Split-Path $PSScriptRoot
if (!$AppPath) {
    $bin = if ($Architecture -eq 'x64') { $work } else { Join-Path $work 'x86' }
    $AppPath = Join-Path $bin 'Chino Docker design.exe'
}
$app = (Get-Item -LiteralPath $AppPath).FullName
$fx = Join-Path $env:SystemRoot 'Microsoft.NET\Framework64\v4.0.30319'
$scratch = Join-Path ([IO.Path]::GetTempPath()) ('ChinoPanelTest-' + [guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory -Path $scratch
try {
    $probe = Join-Path $scratch 'PanelSettingsTests.exe'
    $hive = Join-Path $scratch 'test.hiv'
    $refs = @('System.Drawing','System.Xaml','WPF\PresentationFramework','WPF\WindowsBase','WPF\PresentationCore','WPF\UIAutomationTypes') | ForEach-Object { "/r:$fx\$_.dll" }
    & "$fx\csc.exe" /nologo /utf8output /codepage:65001 "/platform:$Architecture" "/out:$probe" @refs (Join-Path $PSScriptRoot 'PanelSettingsTests.cs')
    if ($LASTEXITCODE) { throw 'Panel test compilation failed' }
    if ($TabletComponent) {
        & $probe $app $hive tablet-component
        if ($LASTEXITCODE) { throw 'Optional tablet component regression' }
        return
    }
    & $probe $app $hive
    if ($LASTEXITCODE) { throw 'Panel settings regression' }
    foreach ($mode in @('ready','late','stop','navigation')) {
        & $probe $app $hive $mode
        if ($LASTEXITCODE) { throw "Desktop readiness regression ($mode)" }
    }
    if ($Notifications) {
        & $probe $app (Join-Path $scratch 'notifications.hiv') notifications
        if ($LASTEXITCODE) { throw 'Notification presentation regression' }
    }
    if ($LogonTask) {
        $logon = Join-Path $scratch 'Logon task sample.exe'
        & "$fx\csc.exe" /nologo /utf8output /codepage:65001 "/platform:$Architecture" "/out:$logon" /r:Microsoft.CSharp.dll (Join-Path $work 'DockStartup.cs') (Join-Path $PSScriptRoot 'LogonTaskTests.cs')
        if ($LASTEXITCODE) { throw 'Task Scheduler test compilation failed' }
        & $logon
        if ($LASTEXITCODE) { throw 'Task Scheduler regression' }
    }
} finally {
    # Only the known, disposable files created in this run.
    foreach ($file in (Get-ChildItem -LiteralPath $scratch -File -Force)) { Remove-Item -LiteralPath $file.FullName -Force }
    [IO.Directory]::Delete($scratch)
}
