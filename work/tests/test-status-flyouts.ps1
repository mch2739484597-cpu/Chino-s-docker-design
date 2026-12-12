param([string]$AppPath=(Join-Path (Split-Path $PSScriptRoot) 'Chino Docker design.exe'),[switch]$NativeTray,[switch]$Embedded)
$ErrorActionPreference='Stop'
Add-Type -AssemblyName PresentationFramework,UIAutomationTypes,System.Windows.Forms
Add-Type -TypeDefinition (Get-Content -LiteralPath (Join-Path (Split-Path $PSScriptRoot) 'gesture-check.txt') -Raw)
[void][GeometryCheck]::SetThreadDpiAwarenessContext([IntPtr](-4))
$app=[Windows.Application]::new()
$app.ShutdownMode='OnExplicitShutdown'
[Threading.SynchronizationContext]::SetSynchronizationContext([Windows.Threading.DispatcherSynchronizationContext]::new($app.Dispatcher))
$assembly=[Reflection.Assembly]::LoadFrom((Resolve-Path -LiteralPath $AppPath))
$instance=[Reflection.BindingFlags]'Instance,NonPublic'
$static=[Reflection.BindingFlags]'Static,NonPublic'
$type=$assembly.GetType('ShellBars')
$noop=[Action]{}
$commands=[Collections.Generic.List[string]]::new()
$manager=[Action]{$commands.Add('manager')}
$settings=[Action]{$commands.Add('settings')}
$bar=[Activator]::CreateInstance($type,@($noop,$noop,$manager,$settings))
$dock=[Windows.Window]::new()
$dock.ShowActivated=$false;$dock.ShowInTaskbar=$false;$dock.WindowStyle='None';$dock.ResizeMode='NoResize'
$dock.WindowStartupLocation='Manual';$dock.Width=650;$dock.Height=64
$slot=[Windows.Controls.Grid]::new()
$slot.Height=44;$slot.HorizontalAlignment='Right';$slot.VerticalAlignment='Center'
$dock.Content=$slot
function Field($name){$type.GetField($name,$instance).GetValue($bar)}
# Like the Dock, measure the available status width before sizing the host.
function SetStatusWidth([double]$budget){
    $slot.Width=$type.GetMethod('MeasureDockStatus',$instance).Invoke($bar,@($budget))
    $dock.UpdateLayout()
}
function SetEdge([bool]$bottom){
    $setHost=$type.GetMethod('SetDockHost',$instance)
    if($Embedded -and !$bottom){$setHost.Invoke($bar,@($null,$null));$dock.Hide();$bar.Show()}
    $type.GetMethod('SetBarEdge',$instance).Invoke($bar,@($bottom))
    $bar.Width=[Math]::Min(650,[Windows.SystemParameters]::PrimaryScreenWidth)
    $bar.Left=([Windows.SystemParameters]::PrimaryScreenWidth-$bar.Width)/2
    $bar.Top=if($bottom){[Windows.SystemParameters]::PrimaryScreenHeight-$bar.Height-8}else{8}
    if($Embedded -and $bottom){
        $dock.Left=$bar.Left;$dock.Top=[Windows.SystemParameters]::PrimaryScreenHeight-$dock.Height-8
        $dock.Show();$setHost.Invoke($bar,@($slot,$dock));SetStatusWidth 560
        $script:surface=$slot;$script:presentationWindow=$dock
        if($bar.IsVisible){throw 'Service window was still visible'}
    }else{$script:surface=$bar;$script:presentationWindow=$bar}
    $bar.UpdateLayout()
}
function Pump([int]$milliseconds){
    $frame=[Windows.Threading.DispatcherFrame]::new()
    $timer=[Windows.Threading.DispatcherTimer]::new()
    $timer.Interval=[TimeSpan]::FromMilliseconds($milliseconds)
    $timer.Add_Tick({$timer.Stop();$frame.Continue=$false})
    $timer.Start()
    [Windows.Threading.Dispatcher]::PushFrame($frame)
}
function ClickPoint($point,$owner,[bool]$right){
    $xy=[GeometryCheck+Pt]::new([int]$point.X,[int]$point.Y)
    [void][GeometryCheck]::SetCursorPos($xy.X,$xy.Y)
    Pump 30
    $actual=[GeometryCheck+Pt]::new(0,0)
    if(![GeometryCheck]::GetCursorPos([ref]$actual) -or $xy.X -ne $actual.X -or $xy.Y -ne $actual.Y){throw 'Pointer moved away. Skipping mouse input.'}
    $target=[GeometryCheck]::GetAncestor([GeometryCheck]::WindowFromPoint($xy),2)
    if($target -ne $owner){throw 'A different window covers the target. Skipping mouse input.'}
    if($right){
        [GeometryCheck]::mouse_event(8,0,0,0,[UIntPtr]::Zero)
        Pump 24
        [GeometryCheck]::mouse_event(16,0,0,0,[UIntPtr]::Zero)
    }else{[GeometryCheck]::Click()}
    Pump 200
}
try{
    $bar.Show()
    foreach($bottom in @($true,$false)){
        SetEdge $bottom
        $left=Field desktopLeft
        foreach($label in @($left.Children | Where-Object { $_ -is [Windows.Controls.Border] -and $_.Child.Text -cin @('应用','文件') })){
            if($label.IsVisible -eq $bottom){throw "Unexpected $($label.Child.Text) visibility at bottom=$bottom"}
        }
        $powerButton=(Field row).Children | Where-Object { [Windows.Automation.AutomationProperties]::GetName($_) -eq '电源菜单' }
        $controls=if($bottom){Field quickButton}else{Field net}
        $cases=[ordered]@{'日历'=(Field time);'控制中心'=$controls;'电源'=(Field power);'电源菜单'=$powerButton}
        $barStart=$surface.PointToScreen([Windows.Point]::new(0,0))
        $barEnd=$surface.PointToScreen([Windows.Point]::new($surface.ActualWidth,$surface.ActualHeight))
        foreach($case in $cases.GetEnumerator()){
            $type.GetMethod('Panel',$instance).Invoke($bar,@($case.Key,$case.Value.PSObject.BaseObject))
            $popup=Field panel
            if(!$popup.IsVisible){throw "Failed to show $($case.Key)"}
            if($popup.Owner -ne $presentationWindow){throw 'Incorrect flyout owner'}
            $popup.UpdateLayout()
            $start=$popup.PointToScreen([Windows.Point]::new(0,0))
            $end=$popup.PointToScreen([Windows.Point]::new($popup.ActualWidth,$popup.ActualHeight))
            if(!$bottom -and $case.Key -eq '电源菜单'){
                if($start.Y -gt $barStart.Y -or $end.Y -lt $barEnd.Y){throw 'Top power overlay did not cover the bar'}
            }else{
                if(($bottom -and $end.Y -gt $barStart.Y) -or (!$bottom -and $start.Y -lt $barEnd.Y)){throw "$($case.Key) overlaps the bar: $start to $end; bar $barStart to $barEnd"}
                $frame=$popup.Content.Children[0]
                if($frame.RenderTransformOrigin.Y -ne [int]$bottom){throw "$($case.Key) reveals from the wrong edge"}
                if($bottom){
                    $display=[Windows.Forms.Screen]::FromHandle([Windows.Interop.WindowInteropHelper]::new($presentationWindow).Handle).Bounds
                    $anchor=$case.Value
                    $mid=$anchor.PointToScreen([Windows.Point]::new($anchor.ActualWidth/2,0)).X
                    $width=$end.X-$start.X
                    $expected=[Math]::Max($display.Left,[Math]::Min($display.Right-$width,$mid-$width/2))
                    if([Math]::Abs($start.X-$expected) -gt 2){throw "$($case.Key) did not align to its own control"}
                }
            }
            $popup.Close()
        }
        $tray=$assembly.GetType('TrayGlass')
        $rect=$tray.GetMethod('Destination',$static).Invoke($null,@($bar,180,120))
        if(($bottom -and $rect.Bottom -gt $barStart.Y) -or (!$bottom -and $rect.Top -lt $barEnd.Y)){throw 'Tray overlaps status bar'}
        if($bottom){
            $button=Field trayButton
            $midpoint=$button.PointToScreen([Windows.Point]::new($button.ActualWidth/2,0)).X
            if([Math]::Abs($midpoint-($rect.Left+$rect.Width/2)) -gt 1){throw 'Native tray is not anchored to the chevron'}
        }
        $frame=[Windows.Controls.Border]::new()
        $tray.GetMethod('AnimateIn',$static).Invoke($null,@($frame,[long]0,$bottom))
        if($frame.RenderTransformOrigin.Y -ne [int]$bottom){throw 'Glass tray reveals from the wrong edge'}
        "PASS bottom=${bottom}: four visible flyouts, native tray bounds and glass tray direction"
    }
    SetEdge $true
    $presentationWindow.Top=190
    $presentationWindow.UpdateLayout()
    $type.GetMethod('Panel',$instance).Invoke($bar,@('日历',(Field time).PSObject.BaseObject))
    $popup=Field panel
    $popup.UpdateLayout()
    $scale=$popup.Content.Children[0].LayoutTransform
    $barY=$surface.PointToScreen([Windows.Point]::new(0,0)).Y
    $bottomY=$popup.PointToScreen([Windows.Point]::new(0,$popup.ActualHeight)).Y
    if(!$popup.IsVisible -or $scale.ScaleY -ge 1 -or $bottomY -gt $barY){throw 'Calendar did not fit the available height'}
    $popup.Close()
    'PASS calendar fits a short display'
    SetEdge $true
    if($Embedded){
        SetStatusWidth 185
        $more=Field moreButton
        if(!$more.IsVisible){throw 'Missing compact status menu'}
        $deviceLabels=Field bottomLabels
        foreach($tablet in @($false,$true)){
          $type.GetMethod('RequestTablet',$instance).Invoke($bar,@($tablet))
          $dock.UpdateLayout()
          foreach($key in @('net','bluetooth','audio')){
            $icon=Field $key
            $button=$deviceLabels[$icon.PSObject.BaseObject]
            if(!$button -or !$button.IsVisible -or !$button.IsEnabled -or $button.ActualWidth -le 0){throw "Device hidden in compact bar: $key"}
            $origin=$button.PointToScreen([Windows.Point]::new(0,0))
            $far=$button.PointToScreen([Windows.Point]::new($button.ActualWidth,$button.ActualHeight))
            $slotStart=$slot.PointToScreen([Windows.Point]::new(0,0));$slotEnd=$slot.PointToScreen([Windows.Point]::new($slot.ActualWidth,$slot.ActualHeight))
            if($origin.X -lt $slotStart.X-1 -or $far.X -gt $slotEnd.X+1){throw "Compact device $key clipped horizontally"}
            $button.RaiseEvent([Windows.RoutedEventArgs]::new([Windows.Controls.Primitives.ButtonBase]::ClickEvent))
            $popup=Field panel
            if(!$popup.IsVisible -or $popup.Owner -ne $dock -or $popup.Title -ne '控制中心'){throw "Compact $key button failed to open its panel"}
            $popup.Close();Pump 50
          }
        }
        $type.GetMethod('RequestTablet',$instance).Invoke($bar,@($false))
        $more.RaiseEvent([Windows.RoutedEventArgs]::new([Windows.Controls.Primitives.ButtonBase]::ClickEvent))
        $compact=Field statusMore
        $compact.UpdateLayout()
        foreach($title in '电池和电源','电源菜单'){
            if(!$compact.IsOpen -or $compact.Items.Header -notcontains $title){throw "Missing compact status action $title"}
        }
        foreach($title in '应用','文件'){
            if($compact.Items.Header -contains $title){throw "Top-only $title leaked into bottom overflow menu"}
        }
        $compact.IsOpen=$false;SetStatusWidth 560;Pump 180
        if($more.IsVisible){throw 'Status shortcuts did not return at full width'}
        'PASS narrow desktop/tablet status bars keep three device shortcuts usable and place secondary power actions in overflow'
    }
    $cursor=[GeometryCheck+Pt]::new(0,0)
    [void][GeometryCheck]::GetCursorPos([ref]$cursor)
    try{
        $presentationWindow.Topmost=$true
        $time=Field time
        $targets=@($surface.PointToScreen([Windows.Point]::new(8,$surface.ActualHeight/2)),
                   $time.PointToScreen([Windows.Point]::new($time.ActualWidth/2,$time.ActualHeight/2)))
        $menu=$bar.ContextMenu
        for($i=0;$i -lt $targets.Count;$i++){
            ClickPoint $targets[$i] ([Windows.Interop.WindowInteropHelper]::new($presentationWindow).Handle) $true
            if(!$menu.IsOpen){throw "Right-click failed on target $i at $($targets[$i])"}
            $menu.UpdateLayout()
            if(($menu.Items.Header -join '|') -cne '任务管理器|任务栏设置'){throw 'Missing status bar commands'}
            if(@($menu.Items | Where-Object { !$_.IsVisible -or !$_.IsEnabled }).Count){throw 'Menu command unavailable'}
            $edge=$menu.PointToScreen([Windows.Point]::new(0,$menu.ActualHeight))
            $barPoint=$surface.PointToScreen([Windows.Point]::new(0,0))
            if($edge.Y -gt $barPoint.Y){
                $menuPoint=$menu.PointToScreen([Windows.Point]::new(0,0))
                throw "Status context menu overlaps bar: menu=$menuPoint..$edge bar=$barPoint; placement=$($menu.Placement) target=$($menu.PlacementTarget.GetType().Name) size=$($menu.ActualWidth)x$($menu.ActualHeight) click=$($targets[$i])"
            }
            $item=$menu.Items[$i]
            $mid=$item.PointToScreen([Windows.Point]::new($item.ActualWidth/2,$item.ActualHeight/2))
            ClickPoint $mid ([Windows.PresentationSource]::FromVisual($menu).Handle) $false
            if($menu.IsOpen){throw 'Menu stayed open after clicking a command'}
        }
        if(($commands -join '|') -cne 'manager|settings'){throw 'Incorrect status bar command dispatch'}
        'PASS right-click empty bar and clock, both commands clicked above bar'
    }finally{
        $bar.ContextMenu.IsOpen=$false;$presentationWindow.Topmost=$false
        [void][GeometryCheck]::SetCursorPos($cursor.X,$cursor.Y)
    }
    if($NativeTray){
        $visible=$type.GetMethod('TrayVisible',$static)
        if($visible.Invoke($null,@())){throw 'A tray was already open; leaving it to its owner'}
        SetEdge $true
        $request=$type.GetMethod('RequestTray',$instance)
        $busy=$type.GetField('trayBusy',$instance)
        try{
            $request.Invoke($bar,@($true))
            $matched=$false
            for($i=0;$i -lt 95;$i++){
                Pump 60
                if(!$visible.Invoke($null,@())){continue}
                $native=$type.GetMethod('TrayHandle',$static).Invoke($null,@())
                $rectType=$assembly.GetType('Desktop+Rect')
                $rectArgs=@($native,[Activator]::CreateInstance($rectType))
                if(!$assembly.GetType('Desktop').GetMethod('GetWindowRect',$static).Invoke($null,$rectArgs)){continue}
                $r=$rectArgs[1]
                $expected=$tray.GetMethod('Destination',$static).Invoke($null,@($bar,[int]($r.Right-$r.Left),[int]($r.Bottom-$r.Top)))
                if($expected.Left -eq $r.Left -and $expected.Top -eq $r.Top){$matched=$true;break}
            }
            if(!$matched){throw 'Explorer tray did not reach the bottom chevron'}
        }finally{
            $request.Invoke($bar,@($false))
            for($i=0;$i -lt 95 -and ($visible.Invoke($null,@()) -or $busy.GetValue($bar));$i++){Pump 60}
        }
        if($visible.Invoke($null,@())){throw 'Explorer tray remained visible after dismissal'}
        "PASS Explorer native tray actual position $($r.Left),$($r.Top), dismissal"
    }
}finally{$bar.Close();$dock.Close();$app.Shutdown()}
