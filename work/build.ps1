param([ValidateSet('x64','x86')][string]$Architecture='x64')
$out=if($Architecture -eq 'x64'){'work'}else{'work/x86'}
New-Item -ItemType Directory -Force $out | Out-Null
$native=Get-Item "$out/LumaGenie.dll" -ErrorAction SilentlyContinue
$sourceTime=(Get-Item work/Genie.cpp,work/ChatAudio.cpp,work/DesktopLayout.cpp | Sort-Object LastWriteTimeUtc -Descending | Select-Object -First 1).LastWriteTimeUtc
if(!$native -or $native.LastWriteTimeUtc -lt $sourceTime){
    $compiler=if($env:LUMA_ZIG){$env:LUMA_ZIG}else{'zig'}
    & .\work\build-genie.ps1 -Zig $compiler -Architecture $Architecture
    if($LASTEXITCODE){exit $LASTEXITCODE}
}
$fx='C:\Windows\Microsoft.NET\Framework64\v4.0.30319'
& "$fx\csc.exe" /nologo /utf8output /target:winexe "/platform:$Architecture" /optimize+ "/out:$out/LumaWindowAction.exe" work\helper\WindowAction.cs
if($LASTEXITCODE){exit $LASTEXITCODE}
& "$fx\csc.exe" /nologo /target:winexe "/platform:$Architecture" /optimize+ /codepage:65001 /r:System.Windows.Forms.dll "/out:$out/ChinoShortcutStyle.exe" work\helper\ShortcutStyle.cs work\NativeShortcuts.cs
if($LASTEXITCODE){exit $LASTEXITCODE}
$refs=@('WPF\WindowsBase','WPF\PresentationCore','WPF\PresentationFramework','WPF\UIAutomationClient','WPF\UIAutomationTypes','Microsoft.CSharp','System.Management','System.IO.Compression','System.Runtime.Serialization','System.Xml','System.Xaml','System.Windows.Forms','System.Drawing','System.Runtime.WindowsRuntime','System.Runtime','System.Threading.Tasks','System.Runtime.InteropServices.WindowsRuntime','System.Threading') | ForEach-Object {"/r:$fx\$_.dll"}
$refs += "/r:$fx\Accessibility.dll","/r:$fx\System.Net.Http.dll",'/r:C:\Windows\System32\WinMetadata\Windows.Globalization.winmd','/r:C:\Windows\System32\WinMetadata\Windows.UI.winmd','/r:C:\Windows\System32\WinMetadata\Windows.ApplicationModel.winmd'
$refs += '/r:C:\Windows\System32\WinMetadata\Windows.Storage.winmd','/r:C:\Windows\System32\WinMetadata\Windows.Media.winmd','/r:C:\Windows\System32\WinMetadata\Windows.Graphics.winmd','/r:C:\Windows\System32\WinMetadata\Windows.Foundation.winmd','/r:C:\Windows\System32\WinMetadata\Windows.Networking.winmd','/r:C:\Windows\System32\WinMetadata\Windows.Devices.winmd'
$legalFiles = @(Get-Item LICENSE,THIRD-PARTY-NOTICES.md) + @(Get-ChildItem licenses -File)
$legalResources = @($legalFiles | ForEach-Object { "/resource:$($_.FullName),legal.$($_.Name)" })
# Compile the optional tablet assembly against a host of the same identity.
# The final executable carries a compressed offline payload; normal desktop
# startup neither maps that assembly nor installs a side-by-side DLL.
$tabletSources=@(Get-ChildItem work/Tablet*.cs -File | Where-Object { $_.BaseName -notin 'TabletComponent','TabletGameGuard' } | ForEach-Object { $_.FullName })
$coreSources=@(Get-ChildItem work/*.cs -File | Where-Object { $_.FullName -notin $tabletSources } | ForEach-Object { $_.FullName })
function Build-HostApp([string]$Target,[string[]]$payloadResource){
    & "$fx\csc.exe" /nologo /utf8output @legalResources /resource:work\BrandMarks.xml,BrandMarks.xml /resource:work\Genie.hlsl,Genie.hlsl /resource:work\PowerChoice.xaml,PowerChoice.xaml /resource:work\DockSettingsStyles.xaml,DockSettingsStyles.xaml /resource:work\GlassCalendar.xaml,GlassCalendar.xaml /resource:work\MusicIsland.xaml,MusicIsland.xaml /target:winexe "/platform:$Architecture" /optimize+ /codepage:65001 /win32manifest:work\Desktop.manifest "/win32icon:work\Chino Docker design.ico" "/out:$Target" @refs @payloadResource @coreSources
    if($LASTEXITCODE){throw "Dock host build failed ($LASTEXITCODE)"}
}
$scratch=Join-Path ([IO.Path]::GetTempPath()) ("ChinoTabletBuild-"+[guid]::NewGuid().ToString('N'))
$null=New-Item -ItemType Directory -Path $scratch
$hostRef=Join-Path $scratch 'Chino Docker design.exe'
$component=Join-Path $scratch 'Chino.Tablet.dll'
$compressed=Join-Path $scratch 'Chino.Tablet.gz'
try{
    Build-HostApp $hostRef @()
    & "$fx\csc.exe" /nologo /target:library "/platform:$Architecture" /optimize+ /codepage:65001 "/r:$hostRef" "/out:$component" @refs @tabletSources
    if($LASTEXITCODE){throw "Tablet component build failed ($LASTEXITCODE)"}
    $file=[IO.File]::Create($compressed)
    try{
        $gzip=[IO.Compression.GZipStream]::new($file,[IO.Compression.CompressionMode]::Compress)
        try{
            $bytes=[IO.File]::ReadAllBytes($component)
            $gzip.Write($bytes,0,$bytes.Length)
        }finally{$gzip.Dispose()}
    }finally{$file.Dispose()}
    Build-HostApp "$out/Chino Docker design.exe" @("/resource:$compressed,Chino.Tablet.gz")
}finally{
    foreach($file in @($hostRef,$component,$compressed)){if([IO.File]::Exists($file)){[IO.File]::Delete($file)}}
    [IO.Directory]::Delete($scratch)
}
& "$fx\csc.exe" /nologo /target:winexe "/platform:$Architecture" /optimize+ /win32manifest:work\Desktop.manifest "/r:$out/Chino Docker design.exe" "/out:$out/ChinoDesktopRecovery.exe" work\helper\DesktopRecovery.cs
exit $LASTEXITCODE
