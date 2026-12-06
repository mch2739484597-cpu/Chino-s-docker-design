function Send-KeyboardButtonTap($processId,[scriptblock]$wait){
 Add-Type -AssemblyName UIAutomationClient
 $el=[Windows.Automation.AutomationElement]
 $owns=[Windows.Automation.PropertyCondition]::new($el::ProcessIdProperty,[int]$processId)
 $id=[Windows.Automation.PropertyCondition]::new($el::AutomationIdProperty,'TabletKeyboardToggle')
 $panels=$el::RootElement.FindAll([Windows.Automation.TreeScope]::Children,$owns)
 $button=$null
 foreach($panel in $panels){
  $button=$panel.FindFirst([Windows.Automation.TreeScope]::Descendants,$id)
  if($button){break}
 }
 if(!$button){throw 'Floating keyboard button is not present in tablet mode'}
 $rect=$button.Current.BoundingRectangle
 $xy=[TabletInputProbe+Point]::new();$xy.x=[int]($rect.Left+$rect.Width/2);$xy.y=[int]($rect.Top+$rect.Height/2)
 $hit=[TabletInputProbe]::WindowFromPoint($xy);$owner=0
 [TabletInputProbe]::GetWindowThreadProcessId($hit,[ref]$owner)|Out-Null
 if($owner -ne $processId){throw 'Floating keyboard button is obscured'}
 [TabletInputProbe]::Send($hit,$xy.x,$xy.y,0x10006);& $wait 75
 [TabletInputProbe]::Send($hit,$xy.x,$xy.y,0x40000)
}
