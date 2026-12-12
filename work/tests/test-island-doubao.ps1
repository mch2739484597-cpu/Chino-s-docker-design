param([ValidateSet("x64","x86")][string]$Architecture="x64",[switch]$CheckInstalled)
$ErrorActionPreference='Stop'
$work=Split-Path $PSScriptRoot
$fx=Join-Path $env:SystemRoot 'Microsoft.NET\Framework64\v4.0.30319'
$exe=Join-Path ([IO.Path]::GetTempPath()) ('ChinoMSAATest-'+[Guid]::NewGuid()+'.exe')
$refs=@('WPF\WindowsBase','WPF\UIAutomationClient','WPF\UIAutomationTypes','Accessibility') | ForEach-Object {"/r:$fx\$_.dll"}
try {
    & "$fx\csc.exe" /nologo /utf8output /codepage:65001 /target:exe "/platform:$Architecture" @refs "/out:$exe" (Join-Path $PSScriptRoot 'IslandDoubaoProbe.cs') (Join-Path $work 'IslandDoubaoEditor.cs')
    if($LASTEXITCODE){throw 'Compilation failed'}
    if($CheckInstalled){ & $exe --check-installed }else{ & $exe }
    if($LASTEXITCODE){throw 'Doubao tests failed'}
} finally {
    if(Test-Path -LiteralPath $exe){Remove-Item -LiteralPath $exe}
}
