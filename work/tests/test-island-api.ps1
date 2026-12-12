param([ValidateSet("x64","x86")][string]$Architecture="x64")
$ErrorActionPreference='Stop'
$work=Split-Path $PSScriptRoot
$fx=Join-Path $env:SystemRoot 'Microsoft.NET\Framework64\v4.0.30319'
$exe=Join-Path ([IO.Path]::GetTempPath()) ('ChinoApiTest-'+[Guid]::NewGuid()+'.exe')
try {
    & "$fx\csc.exe" /nologo /utf8output /codepage:65001 /target:exe "/platform:$Architecture" /define:CHINO_API_TEST /r:System.Net.Http.dll /r:System.Runtime.Serialization.dll "/out:$exe" (Join-Path $work 'IslandApi.cs') (Join-Path $PSScriptRoot 'IslandApiTests.cs')
    if($LASTEXITCODE){ throw 'Compilation failed' }
    & $exe
    if($LASTEXITCODE){ throw 'API tests failed' }
}finally{
    if(Test-Path -LiteralPath $exe){Remove-Item -LiteralPath $exe}
}
