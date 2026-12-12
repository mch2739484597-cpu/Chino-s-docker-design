# Test the actual executable. Only -OnlineWeather sends a sample city to Open-Meteo.
# ToolCheck uses mock assistant responses. -Hardware reads device state.
param([string]$AppPath,[switch]$Hardware,[switch]$OnlineWeather,[switch]$MediaOnly)
$ErrorActionPreference='Stop'
$work=Split-Path $PSScriptRoot
if(!$AppPath){$AppPath=Join-Path $work 'Chino Docker design.exe'}
$app=Get-Item -LiteralPath $AppPath
$pe=[IO.BinaryReader]::new([IO.File]::OpenRead($app.FullName))
try{
    $pe.BaseStream.Position=60
    $pe.BaseStream.Position=$pe.ReadUInt32()+4
    $arch=switch($pe.ReadUInt16()){332{'x86'} 34404{'x64'} default{throw 'Unsupported PE image'}}
}finally{$pe.Dispose()}
$fx=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$refs=@('WPF\WindowsBase','WPF\PresentationCore','WPF\PresentationFramework','WPF\UIAutomationClient','WPF\UIAutomationTypes','System.Windows.Forms','System.Management','System.Xaml','System.Drawing','System.Xml') | ForEach-Object {"/r:$fx\$_.dll"}
$out=Join-Path $work ('.qa-features-'+$arch+'-'+[Guid]::NewGuid().ToString('N'))
$null=New-Item -ItemType Directory -Path $out
$before=(Get-FileHash -LiteralPath $app.FullName).Hash
"Target $($app.VersionInfo.ProductVersion) $arch $before"
if($MediaOnly){
    $refs+=@('System.Runtime.WindowsRuntime','System.Runtime','System.Threading.Tasks','System.Runtime.InteropServices.WindowsRuntime','System.Threading') | ForEach-Object {"/r:$fx\$_.dll"}
    $refs+=@('Windows.Media','Windows.Foundation','Windows.Storage') | ForEach-Object {"/r:$env:WINDIR\System32\WinMetadata\$_.winmd"}
    $media=Join-Path $out 'ChinoMediaTest.exe'
    & "$fx\csc.exe" /nologo /target:exe /codepage:65001 /utf8output "/platform:$arch" "/out:$media" @refs (Join-Path $PSScriptRoot 'IslandMediaTests.cs')
    if($LASTEXITCODE){throw 'Media test compilation failed'}
    & $media $app.FullName
    if($LASTEXITCODE){throw 'Media test failed'}
    return
}
foreach($name in 'ToolCheck','FeedsCheck','Sensors','StatusProbe','TabletChecks'){
    $probe=Join-Path $out "$name.exe"
    & "$fx\csc.exe" /nologo /target:exe /codepage:65001 /utf8output "/platform:$arch" "/out:$probe" @refs (Join-Path $PSScriptRoot "Island$name.cs")
    if($LASTEXITCODE){throw "$name compilation failed"}
    $extra=switch($name){
        'Sensors' {if($Hardware){'all'}else{'fixtures'}}
        'FeedsCheck' {if($OnlineWeather){'online'}else{'offline'}}
        default {$out}
    }
    & $probe $app.FullName $extra
    if($LASTEXITCODE){throw "$name failed"}
}
if((Get-FileHash -LiteralPath $app.FullName).Hash -ne $before){throw 'Executable changed during tests'}
