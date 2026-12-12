param([ValidateSet('x64','x86')][string]$Architecture='x64',[switch]$CheckInstalled)
$ErrorActionPreference='Stop'
$work=Split-Path $PSScriptRoot
$fx=Join-Path $env:SystemRoot 'Microsoft.NET\Framework64\v4.0.30319'
$exe=Join-Path ([IO.Path]::GetTempPath()) ('ChinoDshTest-'+[Guid]::NewGuid()+'.exe')
try {
    & "$fx\csc.exe" /nologo /utf8output /codepage:65001 /target:exe "/platform:$Architecture" "/out:$exe" (Join-Path $work 'IslandDsh.cs') (Join-Path $PSScriptRoot 'IslandDshTests.cs')
    if($LASTEXITCODE){ throw 'Compilation failed' }
    if($CheckInstalled){ & $exe --check-installed }else{ & $exe }
    if($LASTEXITCODE){ throw 'DSH tests failed' }
} finally {
    if(Test-Path -LiteralPath $exe){Remove-Item -LiteralPath $exe}
}
