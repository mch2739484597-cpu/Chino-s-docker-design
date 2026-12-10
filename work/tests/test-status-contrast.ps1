param(
    [ValidateSet('x64','x86')][string]$Architecture='x64',
    [string]$AppPath
)
$ErrorActionPreference='Stop'
$work=Split-Path $PSScriptRoot
if(!$AppPath){
    $bin=if($Architecture -eq 'x64'){$work}else{Join-Path $work 'x86'}
    $AppPath=Join-Path $bin 'Chino Docker design.exe'
}
$app=(Get-Item -LiteralPath $AppPath).FullName
$fx=Join-Path $env:SystemRoot 'Microsoft.NET\Framework64\v4.0.30319'
$scratch=Join-Path ([IO.Path]::GetTempPath()) ('ChinoStatusContrast-'+[guid]::NewGuid().ToString('N'))
$null=New-Item -ItemType Directory -Path $scratch
try{
    $probe=Join-Path $scratch 'StatusContrastTests.exe'
    $refs=@('System.Drawing','System.Windows.Forms','System.Xaml','WPF\PresentationFramework','WPF\WindowsBase','WPF\PresentationCore','WPF\UIAutomationTypes') | ForEach-Object {"/r:$fx\$_.dll"}
    & "$fx\csc.exe" /nologo /codepage:65001 "/platform:$Architecture" "/out:$probe" /main:StatusContrastTests @refs (Join-Path $PSScriptRoot 'PanelSettingsTests.cs') (Join-Path $PSScriptRoot 'StatusContrastTests.cs')
    if($LASTEXITCODE){throw 'Unable to compile contrast checks'}
    & $probe $app (Join-Path $scratch 'test.hiv')
    if($LASTEXITCODE){throw 'Adaptive status contrast checks failed'}
}finally{
    foreach($file in (Get-ChildItem -LiteralPath $scratch -File -Force)){Remove-Item -LiteralPath $file.FullName -Force}
    [IO.Directory]::Delete($scratch)
}
