param([string]$OpenXmlSdk, [ValidateSet("x64","x86")][string]$Architecture="x64")
$ErrorActionPreference='Stop'
$work=Split-Path $PSScriptRoot
$fx=Join-Path $env:SystemRoot 'Microsoft.NET\Framework64\v4.0.30319'
$exe=Join-Path ([IO.Path]::GetTempPath()) ('ChinoOfficeTest-'+[Guid]::NewGuid()+'.exe')
$refs=@('/define:CHINO_OFFICE_TEST','/r:System.IO.Compression.dll','/r:System.Runtime.Serialization.dll')
if ($OpenXmlSdk) {
    $sdk=(Resolve-Path -LiteralPath $OpenXmlSdk).Path
    $refs+=@('/define:CHINO_OPENXML',"/r:$sdk","/r:$fx\WPF\WindowsBase.dll",'/r:System.Xml.Linq.dll')
}
try {
    & "$fx\csc.exe" /nologo /utf8output /codepage:65001 /target:exe "/platform:$Architecture" @refs "/out:$exe" (Join-Path $work 'IslandOfficeAgent.cs') (Join-Path $PSScriptRoot 'IslandOfficeAgentTests.cs')
    if($LASTEXITCODE){ throw 'Compilation failed' }
    if($OpenXmlSdk){ & $exe $sdk }else{ & $exe }
    if($LASTEXITCODE){ throw 'Office tests failed' }
}finally{
    if(Test-Path -LiteralPath $exe){Remove-Item -LiteralPath $exe}
}
