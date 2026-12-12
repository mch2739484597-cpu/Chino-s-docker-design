param(
    [ValidateSet('x64','x86')][string]$Architecture='x64',
    [string]$AppPath,
    [switch]$InspectRunning,
    [switch]$EdgeReveal,
    [switch]$NativeCoexistence,
    [switch]$MaximizedSwitch,
    [switch]$LiveGlass,
    [switch]$MergedContrast,
    [string]$ScreenshotPath,
    [int]$TargetProcessId=0
)
$ErrorActionPreference='Stop'
if($InspectRunning){
    if([Console]::IsOutputRedirected){[Console]::OutputEncoding=[Text.UTF8Encoding]::new($false)}
    Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes,WindowsBase,System.Drawing,System.Windows.Forms
    Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class MergedDockDpi {
    [DllImport("user32.dll")] public static extern IntPtr SetThreadDpiAwarenessContext(IntPtr value);
    [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr hwnd);
}
'@
    [void][MergedDockDpi]::SetThreadDpiAwarenessContext([IntPtr](-4))
    $u=[Windows.Automation.AutomationElement]
    $scope=[Windows.Automation.TreeScope]
    $windows=$u::RootElement.FindAll($scope::Children,[Windows.Automation.Condition]::TrueCondition)
    $dock=@($windows | Where-Object { $_.Current.Name -eq 'Chino Docker design' -and (!$TargetProcessId -or $_.Current.ProcessId -eq $TargetProcessId) } | Select-Object -First 1)
    if(!$dock.Count){throw 'No visible running Dock window'}
    $dock=$dock[0]
    $nodes=$dock.FindAll($scope::Descendants,[Windows.Automation.Condition]::TrueCondition)
    $names='HardwareBrand','所有托盘图标','日历和通知','控制中心','电池和电源','电源菜单','Wi-Fi','蓝牙设备','声音输出'
    if(@($nodes | Where-Object { !$_.Current.IsOffscreen -and $_.Current.Name -cin @('应用','文件') }).Count){
        throw 'Top-only application/file labels are visible in the bottom Dock'
    }
    $tiles=@($nodes | Where-Object { $_.Current.AutomationId -match '^(item|pin|window)/' -and !$_.Current.IsOffscreen })
    if(!$tiles.Count){throw 'Dock icons are not currently visible'}
    $matches=foreach($label in $names){
        $node=$nodes | Where-Object { !$_.Current.IsOffscreen -and ($_.Current.AutomationId -ceq $label -or $_.Current.Name -ceq $label) } | Select-Object -First 1
        if(!$node){throw "Could not find visible $label in Dock HWND"}
        $b=$node.Current.BoundingRectangle
        [PSCustomObject]@{Control=$label;Bounds=$b;CenterY=$b.Top+$b.Height/2}
    }
    if(@($windows | Where-Object { $_.Current.ProcessId -eq $dock.Current.ProcessId -and $_.Current.Name -eq 'Chino Docker design 状态栏' -and !$_.Current.IsOffscreen }).Count){throw 'Standalone status bar remains visible'}
    $scale=[MergedDockDpi]::GetDpiForWindow([IntPtr]$dock.Current.NativeWindowHandle)/96.0
    $mid=$matches | Measure-Object CenterY -Maximum -Minimum
    if($mid.Maximum-$mid.Minimum -gt [Math]::Ceiling(2.1*$scale)){throw "Status controls use different vertical centers: $($matches | Out-String)"}
    if($ScreenshotPath){
        $crop=[Windows.Rect]::Empty
        foreach($bounds in @($tiles | ForEach-Object {$_.Current.BoundingRectangle})+@($matches | ForEach-Object {$_.Bounds})){
            $crop.Union($bounds)
        }
        $crop.Inflate(22*$scale,15*$scale)
        $visible=$dock.Current.BoundingRectangle
        $crop.Intersect($visible)
        if($crop.IsEmpty){throw 'Dock is concealed. Reveal it before taking a cropped screenshot.'}
        $x=[int][Math]::Floor($crop.Left);$y=[int][Math]::Floor($crop.Top)
        $w=[int][Math]::Ceiling($crop.Right)-$x;$h=[int][Math]::Ceiling($crop.Bottom)-$y
        if($w -lt 1 -or $h -lt 1){throw 'Empty capture area'}
        $bmp=[Drawing.Bitmap]::new($w,$h)
        try{
            $g=[Drawing.Graphics]::FromImage($bmp)
            try{$g.CopyFromScreen($x,$y,0,0,$bmp.Size)}finally{$g.Dispose()}
            $fullPath=$ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($ScreenshotPath)
            $bmp.Save($fullPath,[Drawing.Imaging.ImageFormat]::Png)
            "Dock crop: $fullPath ($w x $h pixels)"
        }finally{$bmp.Dispose()}
    }
    $matches | Format-Table -AutoSize
    "PASS read-only installed UIA: $($tiles.Count) Dock tile elements and $($matches.Count) status elements in HWND $($dock.Current.NativeWindowHandle)"
    return
}
$work=Split-Path $PSScriptRoot
if(!$AppPath){
    $bin=if($Architecture -eq 'x64'){$work}else{Join-Path $work 'x86'}
    $AppPath=Join-Path $bin 'Chino Docker design.exe'
}
$app=(Get-Item -LiteralPath $AppPath).FullName
$fx=Join-Path $env:SystemRoot 'Microsoft.NET\Framework64\v4.0.30319'
$scratch=Join-Path ([IO.Path]::GetTempPath()) ('ChinoMergedBar-'+[guid]::NewGuid().ToString('N'))
$null=New-Item -ItemType Directory -Path $scratch
try{
    $probe=Join-Path $scratch 'MergedBarTests.exe'
    $hive=Join-Path $scratch 'test.hiv'
    $refs=@('System.Drawing','System.Xaml','WPF\PresentationFramework','WPF\WindowsBase','WPF\PresentationCore','WPF\UIAutomationTypes') | ForEach-Object {"/r:$fx\$_.dll"}
    $testClass=if($NativeCoexistence -or $MaximizedSwitch){'NativeCoexistenceTests'}elseif($EdgeReveal){'DockEdgeRevealTests'}elseif($LiveGlass){'DockGlassTests'}else{'MergedBarTests'}
    $extraSources=@()
    if($EdgeReveal -or $NativeCoexistence -or $MaximizedSwitch){$refs+="/r:$fx\System.Windows.Forms.dll"}
    if($testClass -eq 'NativeCoexistenceTests'){$extraSources+=Join-Path $PSScriptRoot 'DockSwitchTests.cs'}
    & "$fx\csc.exe" /nologo /codepage:65001 "/platform:$Architecture" "/out:$probe" "/main:$testClass" @refs (Join-Path $PSScriptRoot 'PanelSettingsTests.cs') (Join-Path $PSScriptRoot "$testClass.cs") @extraSources
    if($LASTEXITCODE){throw 'Unable to compile merged bar checks'}
    $probeArgs=@($app,$hive,$PSCommandPath)
    if($MaximizedSwitch){$probeArgs+='--switch'}
    if($MergedContrast){$probeArgs+='--contrast'}
    if($ScreenshotPath){$probeArgs+=$ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($ScreenshotPath)}
    & $probe @probeArgs
    if($LASTEXITCODE){throw 'Merged bar integration failure'}
}finally{
    foreach($file in (Get-ChildItem -LiteralPath $scratch -File -Force)){Remove-Item -LiteralPath $file.FullName -Force}
    [IO.Directory]::Delete($scratch)
}
