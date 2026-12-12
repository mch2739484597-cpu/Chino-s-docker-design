param([switch]$Live)
$ErrorActionPreference='Stop'
$work=Split-Path $PSScriptRoot
$fx=Join-Path $env:SystemRoot 'Microsoft.NET\Framework64\v4.0.30319'
$exe=Join-Path ([IO.Path]::GetTempPath()) ('ChinoLyricsTest-'+[guid]::NewGuid()+'.exe')
try{
    & "$fx\csc.exe" /nologo /utf8output /codepage:65001 /target:exe /r:System.Net.Http.dll /r:System.Runtime.Serialization.dll "/out:$exe" (Join-Path $work 'OnlineLyrics.cs') (Join-Path $PSScriptRoot 'OnlineLyricsTests.cs')
    if($LASTEXITCODE){throw 'Compilation failed'}
    if($Live){& $exe --live}else{& $exe}
    if($LASTEXITCODE){throw 'Lyrics tests failed'}
}finally{
    if(Test-Path -LiteralPath $exe){Remove-Item -LiteralPath $exe}
}
