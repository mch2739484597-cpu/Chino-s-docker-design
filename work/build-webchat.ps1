# Restore only at build time. An existing package may be supplied for offline builds.
param([Parameter(Mandatory=$true)][ValidateSet('x64','x86')][string]$Architecture)
$ErrorActionPreference='Stop'
$version='1.0.3405.78'
$digest='D035807B2AABA871E8C014759626F566E96934E6CE6F0587056EE81D5228C373'
$package="Microsoft.Web.WebView2.$version.nupkg"
$cache=Join-Path $PSScriptRoot '.webview-sdk'
$file=if($env:CHINO_WEBVIEW2_PACKAGE){$env:CHINO_WEBVIEW2_PACKAGE}else{Join-Path $cache $package}
if(!(Test-Path -LiteralPath $file -PathType Leaf)){
    if($env:CHINO_WEBVIEW2_PACKAGE){throw 'CHINO_WEBVIEW2_PACKAGE does not point to the WebView2 nupkg.'}
    $null=New-Item -ItemType Directory -Force -Path $cache
    $url="https://api.nuget.org/v3-flatcontainer/microsoft.web.webview2/$version/$($package.ToLowerInvariant())"
    $pending=Join-Path $cache ([Guid]::NewGuid().ToString('N')+'.tmp')
    try {
        Invoke-WebRequest -Uri $url -OutFile $pending -UseBasicParsing -TimeoutSec 90
        if((Get-FileHash -LiteralPath $pending -Algorithm SHA256).Hash -ne $digest){throw 'WebView2 SDK verification failed'}
        [IO.File]::Move($pending,$file)
    }finally{if(Test-Path -LiteralPath $pending){Remove-Item -LiteralPath $pending -Force}}
}
if((Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash -ne $digest){throw 'Unexpected WebView2 SDK package'}
$folder=if($Architecture -eq 'x64'){$PSScriptRoot}else{Join-Path $PSScriptRoot 'x86'}
Add-Type -AssemblyName System.IO.Compression.FileSystem
$archive=[IO.Compression.ZipFile]::OpenRead((Resolve-Path -LiteralPath $file).Path)
try{
    foreach($member in @('lib/net462/Microsoft.Web.WebView2.Core.dll','lib/net462/Microsoft.Web.WebView2.Wpf.dll',"build/native/$Architecture/WebView2Loader.dll")){
        $entry=$archive.GetEntry($member)
        $dest=Join-Path $folder $entry.Name
        if(Test-Path -LiteralPath $dest -PathType Leaf){
            $inputStream=$entry.Open()
            try{$expected=(Get-FileHash -InputStream $inputStream -Algorithm SHA256).Hash}finally{$inputStream.Dispose()}
            if((Get-FileHash -LiteralPath $dest -Algorithm SHA256).Hash -eq $expected){continue}
        }
        [IO.Compression.ZipFileExtensions]::ExtractToFile($entry,$dest,$true)
    }
}finally{$archive.Dispose()}
