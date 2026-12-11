param([string]$Architecture='x64',[switch]$CheckCornerTransition,[string]$CaptureFolder,[switch]$CheckTouch,[switch]$CheckEdgePolicy,[switch]$CheckPaging)
$ErrorActionPreference='Stop'
[AppContext]::SetSwitch("Switch.System.Windows.Input.Stylus.EnablePointerSupport",$true)
Add-Type -AssemblyName PresentationFramework,WindowsBase,PresentationCore
$work=Split-Path $PSScriptRoot
if($Architecture -eq 'x86'){$work=Join-Path $work 'x86'}
$asm=[Reflection.Assembly]::LoadFrom((Join-Path $work 'Chino Docker design.exe'))
$tabletAssembly=$asm.GetType('TabletComponent').GetMethod('LoadPayload',[Reflection.BindingFlags]'NonPublic,Static').Invoke($null,@())
$type=$tabletAssembly.GetType('TabletDesktop',$true)
$flags=[Reflection.BindingFlags]'Public,NonPublic,Instance'
function Field($obj,$name){$obj.GetType().GetField($name,$flags).GetValue($obj)}
function Pump([int]$ms){
 $frame=[Windows.Threading.DispatcherFrame]::new()
 $timer=[Windows.Threading.DispatcherTimer]::new()
 $timer.Interval=[TimeSpan]::FromMilliseconds($ms)
 $timer.Add_Tick({$timer.Stop();$frame.Continue=$false})
 $timer.Start()
 [Windows.Threading.Dispatcher]::PushFrame($frame)
}
[Threading.SynchronizationContext]::SetSynchronizationContext([Windows.Threading.DispatcherSynchronizationContext]::new())
$hostWindow=$type.GetProperty('Host',[Reflection.BindingFlags]'Static,NonPublic').GetValue($null,$null)
if($hostWindow -eq [IntPtr]::Zero){throw 'Explorer desktop view missing'}
$script:selected=$null
function New-Surface {
 return ($type.GetConstructors($flags) | Where-Object {$_.GetParameters().Count -eq 3}).Invoke(@($hostWindow,[Action[string]]{param($path)$script:selected=$path},[Action[bool]]{}))
}
if($CheckCornerTransition){
 $env:PATH=$work+';'+$env:PATH
 $at=$asm.GetType('DesktopShortcutArrows')
 $arrows=[Activator]::CreateInstance($at,$true)
 try{
  $at.GetMethod('Enable',$flags).Invoke($arrows,@($true))
  foreach($i in 1..3){
   $wait=[Diagnostics.Stopwatch]::StartNew()
   while(!(Field $arrows baseRegion).ToInt64() -and $wait.ElapsedMilliseconds -lt 9000){Pump 100}
   if(!(Field $arrows baseRegion).ToInt64()){throw 'Cannot exercise regression without a live Explorer corner region'}
   $pause=$at.GetMethod('PauseForTablet',$flags).Invoke($arrows,@())
   if(!$pause.Wait(6000)){throw 'Corner suspension timed out'}
   if((Field $arrows corners).Count -or (Field $arrows baseRegion).ToInt64()){throw 'Explorer corner windows or clip survived mode switch'}
   $trial=New-Surface
   try{
    if((Field $trial loadingCover).Visibility -ne 'Visible'){throw 'Missing entry cover'}
    if($i -eq 2){Pump 700}
   }finally{$trial.Dispose()}
   $at.GetMethod('ResumeDesktop',$flags).Invoke($arrows,@())
  }
  'Three entries cleared the live Explorer corner windows and region before attaching the tablet, including immediate cancellation.'
 }finally{$arrows.Dispose()}
}
if($CheckTouch -or $CheckPaging){
 Add-Type -Path (Join-Path $PSScriptRoot TabletInputProbe.cs)
 [TabletInputProbe]::Init()
 $testHost=[Windows.Window]::new()
 $testHost.WindowStyle='None';$testHost.ResizeMode='NoResize';$testHost.WindowStartupLocation='Manual'
 $testHost.Left=0;$testHost.Top=0;$testHost.Width=[Windows.SystemParameters]::PrimaryScreenWidth
 $testHost.Height=[Windows.SystemParameters]::PrimaryScreenHeight;$testHost.Topmost=$true;$testHost.Show()
 $hostWindow=[Windows.Interop.WindowInteropHelper]::new($testHost).Handle
}
$surface=New-Surface
try{
 if((Field $surface loadingCover).Visibility -ne 'Visible'){throw 'Transition cover missing on entry'}
 $wait=[Diagnostics.Stopwatch]::StartNew()
 while((Field $surface loadingCover).Visibility -ne 'Collapsed' -and $wait.ElapsedMilliseconds -lt 7000){Pump 40}
 if((Field $surface loadingCover).Visibility -ne 'Collapsed'){throw 'Transition never finished'}
 if(!(Field $surface wallpaperReady) -or !(Field $surface firstPageReady)){throw 'Incomplete desktop was revealed'}
 "Ready after $($wait.ElapsedMilliseconds) ms"
 $screen=Field $surface root
 $grid=Field $surface tiles
 if($screen.ActualWidth -lt 400 -or $grid.Children.Count -lt 1){throw "Desktop layout missing. Width $($screen.ActualWidth), tiles $($grid.Children.Count)"}
 if($CheckPaging){
  if((Field $surface pages) -lt 2){throw 'Two pages are needed to check the transition'}
  $scroll=Field $surface scroll
  $go=$type.GetMethod('GoTo',$flags)
  $ready=$grid.Children[0]
  $neighbor=(Field $surface pageViews)[1].Children[0]
  foreach($command in @(1,0,1,0)){
   $before=$scroll.X
   $go.Invoke($surface,@([int]$command))
   $end=-$command*$screen.ActualWidth
   $direction=[Math]::Sign($end-$before)
   $last=$before;$samples=0
   $gap=$neighbor.TranslatePoint([Windows.Point]::new(0,0),$screen).X-$ready.TranslatePoint([Windows.Point]::new(0,0),$screen).X
   $time=[Diagnostics.Stopwatch]::StartNew()
   while($time.ElapsedMilliseconds -lt 430){
    Pump 9
    $x=$scroll.X
    if(($x-$last)*$direction -lt -.05){throw "Page reversed from $last to $x"}
    $distance=$neighbor.TranslatePoint([Windows.Point]::new(0,0),$screen).X-$ready.TranslatePoint([Windows.Point]::new(0,0),$screen).X
    if([Math]::Abs($distance-$gap) -gt .05){throw 'Tiles changed relative position on the moving pages'}
    if([Math]::Abs($x-$last) -gt .01){$samples++};$last=$x
   }
   if($samples -lt 2 -or [Math]::Abs($last-$end) -gt .05){throw "Transition had $samples samples and ended at $last; expected $end"}
   "Page $command : $samples advancing samples, no backward step or change in tile spacing."
  }
  $go.Invoke($surface,@(1));Pump 80;$before=$scroll.X
  $go.Invoke($surface,@(0))
  if([Math]::Abs($scroll.X-$before) -gt 1){throw 'Interrupted animation snapped to another position'}
  Pump 420
  if([Math]::Abs($scroll.X) -gt .05){throw 'Interrupted animation did not return to the first page'}
  'Mid-slide reversal continued from the current position.'
  $hwnd=(Field $surface source).Handle
  $p=$screen.PointToScreen([Windows.Point]::new($screen.ActualWidth*.68,$screen.ActualHeight*.44))
  [TabletInputProbe]::Send($hwnd,$p.X,$p.Y,0x10006);Pump 45
  $prev=$scroll.X
  $step=[int]($screen.ActualWidth*.06)
  foreach($dx in @($step,($step*2),($step*2-1),($step*3),($step*4),($step*5),($step*6))){
   [TabletInputProbe]::Send($hwnd,($p.X-$dx),$p.Y,0x20006);Pump 22
   if($scroll.X -gt $prev+.1){throw 'A one-pixel contact wobble moved the page backwards'}
   $prev=$scroll.X
  }
  [TabletInputProbe]::Send($hwnd,($p.X-$dx),$p.Y,0x40000);Pump 420
  if($prev -ge -20 -or (Field $surface page) -ne 1 -or [Math]::Abs($scroll.X+$screen.ActualWidth) -gt 1){throw 'Injected swipe did not settle on page two'}
  'An injected swipe including a one-pixel reversal settled on page two without stepping back.'
  return
 }
 if($CheckTouch){
  $static=[Reflection.BindingFlags]'NonPublic,Static'
  Add-Type -AssemblyName System.Windows.Forms
  $app=[System.Windows.Forms.Form]::new()
  $edge=$asm.GetType('ScreenEdge')
  $bounds=$asm.GetType('WindowFrame').GetMethod('DisplayBounds',$static)
  $auto=$edge.GetMethod('NativeAutoHide',$static)
  $set=$edge.GetMethod('SetNativeAutoHide',$static)
  $initial=$auto.Invoke($null,@())
  try{
   $app.StartPosition='Manual';$app.Location=[Drawing.Point]::new(120,140);$app.TopMost=$true
   $set.Invoke($null,@($false));Pump 600
   $app.Show();$app.WindowState='Maximized';Pump 200
   $w=$app.Handle
   $bottom=[Windows.Forms.Screen]::FromHandle($w).Bounds.Bottom
   $before=$bounds.Invoke($null,@($w))
   $set.Invoke($null,@($true));Pump 800
   $after=$bounds.Invoke($null,@($w))
   if(!$auto.Invoke($null,@()) -or $before.Bottom -ge $bottom -or ($bottom-$after.Bottom) -gt 2){throw "Maximized bounds $before -> $after, monitor bottom $bottom, auto-hide $($auto.Invoke($null,@()))"}
   "Native taskbar reservation: $($bottom-$before.Bottom) px -> $($bottom-$after.Bottom) px for a maximized app."
   if($asm.GetType('DockSettings').GetProperty('AnimationsEnabled',[Reflection.BindingFlags]'Static,Public,NonPublic').GetValue($null,$null)){
    $frame=$asm.GetType('WindowFrame').GetMethod('CaptureVisible',$static).Invoke($null,@($w,$false))
    if(!$frame){throw 'Could not capture the test window for the return animation'}
    $type.GetMethod('AnimateReturn',$flags).Invoke($surface,@($frame));Pump 70
    $card=Field $surface returning
    if(!$card -or $card.RenderTransform.ScaleX -ge 1 -or $card.RenderTransform.ScaleX -le .28){throw 'Return animation did not shrink the app'}
    Pump 300
    if(Field $surface returning){throw 'Return animation left a window over the desktop'}
    'Return animation shrank the captured app and cleared the desktop.'
   }
  }finally{$app.Dispose();$set.Invoke($null,@($initial));Pump 300}
  $hwnd=(Field $surface source).Handle
  $button=$grid.Children[0]
  $pt=$button.PointToScreen([Windows.Point]::new($button.ActualWidth/2,$button.ActualHeight/2))
  $script:touchCount=0
  $script:tapCount=0
  $screen.AddHandler([Windows.UIElement]::PreviewTouchDownEvent,[System.EventHandler[Windows.Input.TouchEventArgs]]{ $script:touchCount++ },$true)
  $button.Add_Click({$script:tapCount++})
  [TabletInputProbe]::Send($hwnd,$pt.X,$pt.Y,0x10006);Pump 80
  [TabletInputProbe]::Send($hwnd,$pt.X,$pt.Y,0x40000);Pump 280
  if(!$script:selected -or $script:tapCount -ne 1 -or $script:touchCount -ne 1){throw "Native tap: launches=$script:tapCount, touch downs=$script:touchCount"}
  if((Field $surface pages) -gt 1){
   $p=$screen.PointToScreen([Windows.Point]::new($screen.ActualWidth*.70,$screen.ActualHeight*.42))
   [TabletInputProbe]::Send($hwnd,$p.X,$p.Y,0x10006);Pump 50
   foreach($step in 1..8){
    $x=$p.X-$step*$screen.ActualWidth*.05
    [TabletInputProbe]::Send($hwnd,$x,$p.Y,0x20006);Pump 20
   }
   $script:selected=$null
   [TabletInputProbe]::Send($hwnd,$x,$p.Y,0x40000);Pump 400
   if((Field $surface page) -ne 1 -or $script:selected){throw 'Native swipe failed or launched an app'}
   $type.GetMethod('GoTo',$flags).Invoke($surface,@(0));Pump 380
  }
  $fixture=[Windows.Window]::new()
  $fixture.Width=350;$fixture.Height=330;$fixture.WindowStartupLocation='CenterScreen';$fixture.Topmost=$true
  $fixture.ShowInTaskbar=$false
  $static=[Reflection.BindingFlags]'Static,NonPublic'
  $level=$asm.GetType('QuickControls').GetMethod('LevelSlider',$static).Invoke($null,@('测试'))
  $action=[Windows.Controls.Button]::new()
  $card=$tabletAssembly.GetType('TabletCenter').GetMethod('Level',$static).Invoke($null,@('测试',$level,$action))
  $column=[Windows.Controls.StackPanel]::new();$column.Children.Add($card) | Out-Null
  $hold=[Windows.Controls.Button]::new();$hold.Content='测试';$hold.Height=45
  $script:short=0;$script:long=0;$hold.Add_Click({$script:short++})
  $tabletAssembly.GetType('TabletHold').GetMethod('Attach',$static).Invoke($null,@($hold,[Action]{$script:long++}))
  $column.Children.Add($hold) | Out-Null
  $column.Children.Add([Windows.Controls.Border]@{Height=400}) | Out-Null
  $fixture.Content=[Windows.Controls.ScrollViewer]@{Content=$column;PanningMode='VerticalOnly'}
  try{
   $fixture.Show();$fixture.Activate() | Out-Null;Pump 250
   $f=[Windows.Interop.WindowInteropHelper]::new($fixture).Handle
   $a=$level.PointToScreen([Windows.Point]::new(22,100));$b=$level.PointToScreen([Windows.Point]::new(22,15))
   [TabletInputProbe]::Send($f,$a.X,$a.Y,0x10006);Pump 70;$low=$level.Value
   [TabletInputProbe]::Send($f,$b.X,$b.Y,0x20006);Pump 70
   [TabletInputProbe]::Send($f,$b.X,$b.Y,0x40000);Pump 80
   if($low -gt 30 -or $level.Value -lt 75){throw "Touch slider failed $low -> $($level.Value)"}
   $p=$hold.PointToScreen([Windows.Point]::new(24,22))
   foreach($delay in @(80,750)){
    [TabletInputProbe]::Send($f,$p.X,$p.Y,0x10006);Pump 30
    foreach($frame in 1..([Math]::Ceiling($delay/30))){[TabletInputProbe]::Send($f,$p.X,$p.Y,0x20006);Pump 30}
    [TabletInputProbe]::Send($f,$p.X,$p.Y,0x40000);Pump 120
   }
   if($script:short -ne 1 -or $script:long -ne 1){throw "Tap and hold failed $script:short / $script:long"}
  }finally{$fixture.Close()}
  $script:revealed=0;$script:returned=0
  $nav=$tabletAssembly.GetType('TabletHomeEdge').GetConstructors($flags)[0].Invoke(@([Action]{$script:revealed++},[Action]{$script:returned++}))
  try{
   # Inject at the physical edge outside the central indicator.
   $nav.Show();Pump 200
   $f=[Windows.Interop.WindowInteropHelper]::new($nav).Handle
   $p=$nav.PointToScreen([Windows.Point]::new($nav.Width*.32,$nav.Height-1))
   $scale=[Windows.Media.VisualTreeHelper]::GetDpi($nav).DpiScaleY
   $poll=[Windows.Threading.DispatcherTimer]::new()
   $poll.Interval=[TimeSpan]::FromMilliseconds(70)
   $poll.Add_Tick({$nav.GetType().GetMethod('Align',$flags).Invoke($nav,@());$nav.GetType().GetMethod('CheckStart',$flags).Invoke($nav,@())})
   $poll.Start()
   if($CheckEdgePolicy){[TabletInputProbe]::WatchShell()}
   $positions=if($CheckEdgePolicy){@(.16,.5,.84)}else{@(.32)}
   foreach($position in $positions){
   foreach($distance in @(40,120)){
    $p=if($distance -lt 90){$nav.PointToScreen([Windows.Point]::new($nav.Width/2,15))}else{$nav.PointToScreen([Windows.Point]::new($nav.Width*$position,$nav.Height-1))}
    [TabletInputProbe]::Send($f,$p.X,$p.Y,0x10006);Pump 60
    foreach($dy in 1..12){[TabletInputProbe]::Send($f,$p.X,($p.Y-$distance*$scale*$dy/12),0x20006);Pump 20}
    [TabletInputProbe]::Send($f,$p.X,($p.Y-$distance*$scale),0x40000);Pump 1200
   }
   }
   if($CheckEdgePolicy){Write-Output "Native Start/Search foreground activations across $($positions.Count) swipe pairs: $([TabletInputProbe]::ShellActivations)"}
   if($CheckEdgePolicy -and [TabletInputProbe]::ShellActivations){throw "Native Start/Search took foreground $([TabletInputProbe]::ShellActivations) times during bottom swipe"}
   if($script:revealed -ne $positions.Count -or $script:returned -ne $positions.Count -or [TabletInputProbe]::Front() -in @('SearchHost','StartMenuExperienceHost')){throw "Short and long home gestures failed $script:revealed / $script:returned"}
  }finally{[TabletInputProbe]::StopWatching();if($poll){$poll.Stop()};$nav.Close()}
  'Native touch slider, tap versus hold, short versus long home swipe OK'
  $testHost.Hide()
  'Windows touch injection: first tap launched once, swipe paged without launching'
 }
 $grid.Children[0].RaiseEvent([Windows.RoutedEventArgs]::new([Windows.Controls.Primitives.ButtonBase]::ClickEvent))
 if(!$script:selected){throw 'Tap did not reach launch handler'}
 $catalog=$asm.GetType('CatalogApp')
 $static=[Reflection.BindingFlags]'NonPublic,Static'
 $normal=$catalog.GetMethod('Icon',$static)
 $large=$catalog.GetMethod('DesktopIcon',$static)
 $requested=Field $surface iconPixels
 $targets=@('shell:MyComputerFolder','shell:RecycleBinFolder')
 foreach($shortcut in @(Get-ChildItem -LiteralPath ([Environment]::GetFolderPath('DesktopDirectory')),([Environment]::GetFolderPath('CommonDesktopDirectory')) -Filter '*.lnk' -ErrorAction SilentlyContinue | Where-Object {$_.BaseName -in @('QQ','微信','ToDesk','Microsoft Edge')})){
   $targets+=$shortcut.FullName
 }
 foreach($target in $targets){
   $low=$normal.Invoke($null,@($target,$false));$hi=$large.Invoke($null,@($target,[Math]::Max(256,[int]$requested)))
   if(!$hi){throw 'Missing desktop icon'}
   $stride=$hi.PixelWidth*4;$rgba=New-Object byte[] ($stride*$hi.PixelHeight);$hi.CopyPixels($rgba,$stride,0)
   $count=0;for($i=3;$i -lt $rgba.Length;$i+=4){if($rgba[$i] -gt 16){$count++}}
   if(!$count){throw 'Icon is fully transparent'}
   if($target -eq 'shell:MyComputerFolder' -and $requested -gt $low.PixelWidth -and $hi.PixelWidth -le $low.PixelWidth){throw 'High-DPI shell icon regression'}
   "Icon $([IO.Path]::GetFileName($target)) : $($low.PixelWidth) -> $($hi.PixelWidth) px (target $requested px, visible pixels $count)"
 }
 $pages=Field $surface pages
 if($pages -gt 1){
 $offset=Field $surface scroll
 $width=$screen.ActualWidth
 $turn=$type.GetMethod('Turn',$flags)
 $drag=$type.GetMethod('DragTo',$flags)
 $finish=$type.GetMethod('FinishDrag',$flags)
 $drag.Invoke($surface,@([double](-.25*$width)))
 if([Math]::Abs($offset.X+.25*$width) -gt 1){throw 'Drag failed to track input'}
 $finish.Invoke($surface,@([double]0))
 if((Field $surface page) -ne 1){throw 'Swipe did not commit'}
 Pump 65
 $x=$offset.X
 if($x -ge 0 -or $x -lt -$width-1){throw 'Invalid presentation offset during slide'}
 $turn.Invoke($surface,@(-1))
 if([Math]::Abs($offset.X-$x) -gt $width*.12){throw "Reversal jumped from $x to $($offset.X) on a $width DIP page"}
 Pump 480
 if((Field $surface page) -ne 0 -or [Math]::Abs($offset.X) -gt 1){throw 'Reversal did not settle on first page'}
 $drag.Invoke($surface,@([double]120))
 if($offset.X -le 0 -or $offset.X -gt 50){throw 'Missing edge resistance'}
 $finish.Invoke($surface,@([double]0));Pump 370
 if([Math]::Abs($offset.X) -gt 1){throw 'First-page edge did not spring back'}
 $leave=$type.GetMethod('Leave',$flags)
 $script:exited=$false
 $leave.Invoke($surface,@([Action]{$script:exited=$true}))
 Pump 35
 $type.GetMethod('CancelLeave',$flags).Invoke($surface,@())
 Pump 300
 if($script:exited -or !((Field $surface area).IsHitTestVisible)){throw 'Interrupted exit disposed the desktop'}
 'Drag, edge resistance, reverse paging, and interrupted exit OK'

 }
 "Desktop host attached; $($screen.ActualWidth) x $($screen.ActualHeight) DIP, $pages pages; launch callback and paging OK"
 $barType=$asm.GetType('ShellBars',$true)
 $noop=[Action]{}
 $bar=$barType.GetConstructors($flags)[0].Invoke(@($noop,$noop,$noop,$noop))
 try{
  function Check-MenuAlignment {
   $bar.UpdateLayout()
   $left=Field $bar desktopLeft
   $brand=$left.Children[0]
   $middle=$brand.TranslatePoint([Windows.Point]::new(0,$brand.ActualHeight/2),$bar).Y
   foreach($item in @($left.Children[1],$left.Children[2])){
    $label=$item.Child
    $center=$label.TranslatePoint([Windows.Point]::new(0,$label.ActualHeight/2),$bar).Y
    if($label.ActualHeight -le 0 -or [Math]::Abs($center-$middle) -gt 1 -or $item.ActualHeight -lt $brand.ActualHeight-1){throw "Desktop menu alignment failed for $($label.Text)"}
   }
  }
  $bar.Show()
  Check-MenuAlignment
  $barType.GetField('tablet',$flags).SetValue($bar,$surface)
  $barType.GetMethod('RequestTablet',$flags).Invoke($bar,@($true))
  $bannerType=$asm.GetType('MessageBanners',$true)
  # Exercise placement without subscribing to the user's notification feed.
  $banners=[Runtime.Serialization.FormatterServices]::GetUninitializedObject($bannerType)
  $banner=[Windows.Window]::new()
  $bannerType.GetField('anchor',$flags).SetValue($banners,$bar)
  $bannerType.GetField('status',$flags).SetValue($banners,$bar)
  $bannerType.GetField('visible',$flags).SetValue($banners,$banner)
  $history=$bannerType.GetField('history',$flags)
  $records=[Activator]::CreateInstance($history.FieldType)
  foreach($name in @('微信','QQ')){
   $entryType=$bannerType.GetNestedType('Message',[Reflection.BindingFlags]'NonPublic')
   $entry=[Activator]::CreateInstance($entryType,$true)
   $entryType.GetField('App',$flags).SetValue($entry,$name)
   $entryType.GetField('Title',$flags).SetValue($entry,'本机测试')
   $entryType.GetField('Body',$flags).SetValue($entry,'平板通知展示检查')
   $entryType.GetField('Created',$flags).SetValue($entry,[DateTimeOffset]::Now)
   $records.Add($entry)
  }
  $history.SetValue($banners,$records)
  $bannerType.GetField('showDetails',$flags).SetValue($banners,$true)
  $provider=$barType.GetField('TabletMessages',$flags)
  $provider.SetValue($bar,[Management.Automation.LanguagePrimitives]::ConvertTo({return $banners},$provider.FieldType))
  $position=$bannerType.GetMethod('PositionBanner',$flags)
  $position.Invoke($banners,@())
  if([Math]::Abs($banner.Left+$banner.Width/2-$bar.Left-$bar.Width/2) -gt 1 -or $banner.Top -lt $bar.Height){throw 'Banner is not centered below the tablet bar'}
  $centerType=$tabletAssembly.GetType('TabletCenter',$true)
  function Pixel($point){
   $bitmap=[Drawing.Bitmap]::new(1,1);$graphics=[Drawing.Graphics]::FromImage($bitmap)
   try{$graphics.CopyFromScreen([int]$point.X,[int]$point.Y,0,0,$bitmap.Size);return $bitmap.GetPixel(0,0)}
   finally{$graphics.Dispose();$bitmap.Dispose()}
  }
  $probeWindow=$null
  foreach($controls in @($false,$true)){
   if($controls){
    Add-Type -AssemblyName System.Drawing
    $probeWindow=[Windows.Window]::new()
    $probeWindow.WindowStyle='None';$probeWindow.ResizeMode='NoResize';$probeWindow.WindowStartupLocation='Manual'
    $probeWindow.Left=110;$probeWindow.Top=140;$probeWindow.Width=440;$probeWindow.Height=320
    $probeWindow.Background=[Windows.Media.Brushes]::Red;$probeWindow.Show()
   }
   if($CheckTouch){
    $bar.Topmost=$true;$bar.Activate() | Out-Null;$bar.UpdateLayout();Pump 120
    $edge=Field $bar tabletBar
    $point=$edge.PointToScreen([Windows.Point]::new($edge.ActualWidth*$(if($controls){.8}else{.2}),10))
    $barHwnd=[Windows.Interop.WindowInteropHelper]::new($bar).Handle
    [TabletInputProbe]::Send($barHwnd,$point.X,$point.Y,0x10006);Pump 60
    [TabletInputProbe]::Send($barHwnd,$point.X,($point.Y+60),0x20006);Pump 60
    [TabletInputProbe]::Send($barHwnd,$point.X,($point.Y+60),0x40000)
   }else{$barType.GetMethod('ShowTabletCenter',$flags).Invoke($bar,@($controls))}
   Pump 450
   $window=Field $bar tabletCenter
   $barType.GetMethod('UpdateTabletBar',$flags).Invoke($bar,@())
   if(!$window.IsVisible -or (Field $bar tabletBar).Visibility -ne 'Visible' -or (Field $bar desktopLeft).Visibility -ne 'Collapsed'){throw 'Panel stole the tablet status bar'}
   if($window.Top -lt $bar.Height -or !$window.Topmost){throw 'Panel obscures the status bar or sits behind the Dock'}
   $scene=(Field $window canvas).Children[0]
   if(!$controls -and (Field $window cards).Children.Count -ne 3){throw 'Expected two notification cards and the system action'}
   if(!$controls -and $scene.Background -ne $screen.Background){throw 'Notification background contains desktop content'}
   if($controls -and ($window.AllowsTransparency -or (Field $window frostedScene))){throw 'Control center used a static desktop surface'}
   if(!$controls -and !(Field $window frostedScene)){throw 'Glass material was not prepared'}
   if($controls){
    $pt=$probeWindow.PointToScreen([Windows.Point]::new(190,150));Pump 400
    $red=Pixel $pt
    $probeWindow.Background=[Windows.Media.Brushes]::Blue;Pump 550
    $blue=Pixel $pt
    if($blue.B-$red.B -lt 8 -or $red.R-$blue.R -lt 8){throw "Foreground app changes did not reach backdrop: $red -> $blue"}
    $split=[Windows.Media.LinearGradientBrush]::new()
    $split.StartPoint=[Windows.Point]::new(0,0);$split.EndPoint=[Windows.Point]::new(1,0)
    $split.GradientStops.Add([Windows.Media.GradientStop]::new([Windows.Media.Colors]::Red,.5))
    $split.GradientStops.Add([Windows.Media.GradientStop]::new([Windows.Media.Colors]::Blue,.5))
    $probeWindow.Background=$split;Pump 400
    $edgePt=$probeWindow.PointToScreen([Windows.Point]::new($probeWindow.ActualWidth/2,150))
    $left=Pixel ([Windows.Point]::new($edgePt.X-2,$edgePt.Y))
    $right=Pixel ([Windows.Point]::new($edgePt.X+2,$edgePt.Y))
    if([Math]::Abs($left.R-$right.R) -gt .65*($red.R-$blue.R)){throw "Backdrop boundary is sharp: $left / $right"}
    "Live foreground backdrop updated and softened a hard color boundary: $red -> $blue"
   }
   if($CaptureFolder){
    [IO.Directory]::CreateDirectory($CaptureFolder) | Out-Null
    $canvas=Field $window canvas
    $bmp=[Windows.Media.Imaging.RenderTargetBitmap]::new([int]$canvas.ActualWidth,[int]$canvas.ActualHeight,96,96,[Windows.Media.PixelFormats]::Pbgra32)
    $bmp.Render($canvas)
    $encoder=[Windows.Media.Imaging.PngBitmapEncoder]::new();$encoder.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($bmp))
    $file=[IO.File]::Create((Join-Path $CaptureFolder "$controls.png"))
    try{$encoder.Save($file)}finally{$file.Dispose()}
   }
   if([Math]::Abs((Field $window panelSlide).Y) -gt 1){throw 'Panel did not settle'}
   $centerType.GetMethod('DismissPanel',$flags).Invoke($window,@())
   Pump 280
   if($window.IsVisible){throw 'Panel did not dismiss'}
   "$($window.Title) opened below the tablet bar and dismissed"
  }
  $edge=$barType.GetMethod('SetBarEdge',$flags)
  $edge.Invoke($bar,@($true))
  $bar.Width=350;$bar.Left=[Windows.SystemParameters]::PrimaryScreenWidth-$bar.Width
  $bar.Top=[Windows.SystemParameters]::PrimaryScreenHeight-$bar.Height-72
  $pull=$barType.GetMethod('PullsIntoScreen',$flags)
  if(!$pull.Invoke($bar,@([Windows.Vector]::new(0,-40))) -or $pull.Invoke($bar,@([Windows.Vector]::new(0,40)))){throw 'Bottom tablet gesture direction'}
  foreach($controls in @($true,$false)){
   $barType.GetMethod('ShowTabletCenter',$flags).Invoke($bar,@($controls))
   $window=Field $bar tabletCenter
   if(!$window.IsVisible -or $window.Left -ne 0 -or $window.Top -ne 0 -or [Math]::Abs($window.Height-$bar.Top) -gt 1){throw 'Bottom tablet panel geometry'}
   if((Field $window handle).VerticalAlignment -ne 'Top' -or !(Field $window fromBottom)){throw 'Bottom tablet panel dismissal direction'}
   $centerType.GetMethod('DismissPanel',$flags).Invoke($window,@())
   Pump 280
   if($window.IsVisible){throw 'Bottom tablet panel remained visible after dismissal'}
  }
  $edge.Invoke($bar,@($false))
  $bar.Left=0;$bar.Top=0;$bar.Width=[Windows.SystemParameters]::PrimaryScreenWidth
  if(!$pull.Invoke($bar,@([Windows.Vector]::new(0,40))) -or $pull.Invoke($bar,@([Windows.Vector]::new(0,-40)))){throw 'Top tablet gesture direction after switching back'}
  'Bottom-edge notification and control panels open above an offset compact bar, and top-edge gestures restore.'
  $barType.GetMethod('RequestTablet',$flags).Invoke($bar,@($false))
  $position.Invoke($banners,@())
  Check-MenuAlignment
  if([Math]::Abs($banner.Left+$banner.Width+12-$bar.Left-$bar.Width) -gt 1 -or (Field $bar desktopLeft).Visibility -ne 'Visible'){throw 'Desktop placement was not restored'}
 }finally{
  $barType.GetField('tablet',$flags).SetValue($bar,$null)
  if($probeWindow){$probeWindow.Close()};$bar.Close()
 }
}finally{$surface.Dispose();if($CheckTouch -or $CheckPaging){$testHost.Close();[TabletInputProbe]::Stop()}}
