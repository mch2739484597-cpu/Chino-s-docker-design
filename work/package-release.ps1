param([switch]$Beta)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem
$docsDir = Join-Path (Split-Path $PSScriptRoot) 'outputs'
$outputDir = $docsDir
$product = 'Chino Docker design'
$definition = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'LumaDock.iss')
$version = [version](($definition -match '^VersionInfoVersion=')[0].Substring('VersionInfoVersion='.Length))
$release = $version.ToString(3)
$productVersion = ($definition -match '^VersionInfoProductTextVersion=')[0].Substring('VersionInfoProductTextVersion='.Length)
if ($Beta) {
    if ($productVersion -cnotmatch ('^' + [regex]::Escape($release) + '-beta(?:\.\d+)?$')) { throw 'Expected a matching beta product version' }
    $release = $productVersion
    $outputDir = Join-Path $docsDir "v$release"
} elseif ($productVersion -ne $release) { throw 'This build is not a stable release. Use -Beta for a test package.' }
$installer = "$product-Setup.exe"
$setup = Get-Item -LiteralPath (Join-Path $outputDir $installer)
if ($setup.VersionInfo.ProductVersion.Trim() -ne $release -or [version]$setup.VersionInfo.FileVersion.Trim() -ne $version) { throw 'Installer version mismatch' }
function Get-StreamSha256([IO.Stream]$stream) {
    $algorithm = [Security.Cryptography.SHA256]::Create()
    try { return [BitConverter]::ToString($algorithm.ComputeHash($stream)).Replace('-', '') }
    finally { $algorithm.Dispose() }
}
function Get-FileSha256([string]$path) {
    $stream = [IO.File]::OpenRead($path)
    try { return Get-StreamSha256 $stream }
    finally { $stream.Dispose() }
}
$hash = Get-FileSha256 $setup.FullName
$index = Join-Path $outputDir 'ChinoDock.update'
# A local update index contains only a numeric version. Older clients would
# otherwise treat a private beta as a stable update from a shared folder.
$files = [ordered]@{}
$files[$installer] = $setup.FullName
if (!$Beta) {
    $tempIndex = "$index.tmp"
    [IO.File]::WriteAllLines($tempIndex, @($version.ToString(), $hash), [Text.Encoding]::ASCII)
    Move-Item -LiteralPath $tempIndex -Destination $index -Force
    $files['ChinoDock.update'] = $index
}
foreach ($name in @("$product 使用说明.html", "$product 功能导览.html")) {
    $files[$name] = Join-Path $docsDir $name
}
$root = Split-Path $PSScriptRoot
foreach ($name in @('LICENSE','THIRD-PARTY-NOTICES.md','Release-notes.md','docs/使用说明.md','docs/多屏使用说明.md','docs/网易云音乐联动说明.md')) { $files[$name] = Join-Path $root $name }
foreach ($file in (Get-ChildItem (Join-Path $root 'licenses') -File)) { $files["licenses/$($file.Name)"] = $file.FullName }
foreach ($arch in @('x64', 'x86')) {
    $folder = if ($arch -eq 'x64') { $PSScriptRoot } else { Join-Path $PSScriptRoot 'x86' }
    foreach ($lib in 'Microsoft.Web.WebView2.Core.dll','Microsoft.Web.WebView2.Wpf.dll') {
        $files["便携版/$arch/$lib"]=(Get-Item -LiteralPath (Join-Path $folder $lib)).FullName
    }
    foreach ($name in @("$product.exe", 'WebView2Loader.dll', 'LumaGenie.dll', 'ChinoDesktopRecovery.exe', 'LumaWindowAction.exe', 'ChinoShortcutStyle.exe')) {
        $file = Get-Item -LiteralPath (Join-Path $folder $name)
        $bytes = [IO.File]::ReadAllBytes($file.FullName)
        $pe = [BitConverter]::ToInt32($bytes, 60)
        $expected = if ($arch -eq 'x64') { 0x8664 } else { 0x14c }
        if ([BitConverter]::ToUInt32($bytes,$pe) -ne 0x4550 -or [BitConverter]::ToUInt16($bytes,$pe+4) -ne $expected) { throw "Wrong architecture for $file" }
        if ($name -eq "$product.exe" -and ($file.VersionInfo.ProductVersion.Trim() -ne $release -or [version]$file.VersionInfo.FileVersion.Trim() -ne $version)) { throw "Wrong app version for $arch" }
        $files["便携版/$arch/$name"] = $file.FullName
    }
}
$target = Join-Path $outputDir "$product-$release-Windows.zip"
$staging = "$target.$([guid]::NewGuid()).tmp"
try {
    $zip = [IO.Compression.ZipFile]::Open($staging, 'Create')
    try {
        foreach ($entry in $files.GetEnumerator()) {
            [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $entry.Value, "$product $release/$($entry.Key)")
        }
    } finally { $zip.Dispose() }
    $zip = [IO.Compression.ZipFile]::OpenRead($staging)
    try {
        foreach ($entry in $files.GetEnumerator()) {
            $stream = $zip.GetEntry("$product $release/$($entry.Key)").Open()
            try {
                if ((Get-StreamSha256 $stream) -ne (Get-FileSha256 $entry.Value)) { throw "Archive verification failed for $($entry.Key)" }
            } finally { $stream.Dispose() }
        }
    } finally { $zip.Dispose() }
    Move-Item -LiteralPath $staging -Destination $target -Force
} finally { if (Test-Path -LiteralPath $staging) { Remove-Item -LiteralPath $staging } }
"Verified $($files.Count) files in $target"

if ($Beta) { return } # Keep the last official update descriptor untouched.

# Pin the release ZIP to the tagged source tree for clients whose GitHub API is unreachable.
$manifestDir = Join-Path $root 'updates'
[void][IO.Directory]::CreateDirectory($manifestDir)
$asset = Get-Item -LiteralPath $target
$descriptor = [ordered]@{
    tag_name = if ($version.Revision -gt 0) { "v$version" } else { "v$release" }
    draft = $false
    prerelease = $false
    assets = @([ordered]@{
        name = $asset.Name.Replace(' ', '.')
        size = $asset.Length
        digest = 'sha256:' + (Get-FileSha256 $target).ToLowerInvariant()
    })
}
$tempManifest = Join-Path $manifestDir ("release-" + [guid]::NewGuid() + ".tmp")
try {
    [IO.File]::WriteAllText($tempManifest, ($descriptor | ConvertTo-Json -Depth 4), [Text.Encoding]::ASCII)
    Move-Item -LiteralPath $tempManifest -Destination (Join-Path $manifestDir 'release.json') -Force
} finally { if (Test-Path -LiteralPath $tempManifest) { Remove-Item -LiteralPath $tempManifest } }
