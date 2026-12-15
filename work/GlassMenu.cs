using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Markup;

internal static class GlassMenu {
    static void Paint(ContextMenu menu,Border body,GlassPanel? panel){
        if(body==null||!body.IsVisible||body.ActualWidth<1||body.ActualHeight<1)return;
        body.Background=PanelGlass.MenuSurface(body,panel.HasValue?PanelAppearance.Read(panel.Value):null);
        menu.Resources["PanelInk"]=body.Resources["PanelInk"];
        menu.Resources["PanelHover"]=body.Resources["PanelHover"];
        body.Opacity=1;
        body.Unloaded-=Reset;body.Unloaded+=Reset;
    }
    static void Reset(object sender,RoutedEventArgs args){
        var body=(Border)sender;body.Opacity=0;body.Background=null;
    }
    static readonly ResourceDictionary Skin=(ResourceDictionary)XamlReader.Parse(@"
<ResourceDictionary xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'>
  <Style TargetType='{x:Type Separator}'><Setter Property='Template'><Setter.Value><ControlTemplate TargetType='{x:Type Separator}'><Border Height='1' Margin='10,3' Background='#42C5CAD7'/></ControlTemplate></Setter.Value></Setter></Style>
  <Style TargetType='{x:Type MenuItem}'><Setter Property='Foreground' Value='{DynamicResource PanelInk}'/><Setter Property='Template'><Setter.Value>
    <ControlTemplate TargetType='{x:Type MenuItem}'><Grid>
      <Border Name='Row' CornerRadius='8' Padding='11,7' Background='Transparent'><DockPanel>
        <TextBlock Name='Check' DockPanel.Dock='Left' Margin='0,0,7,0' Text='✓' Visibility='Collapsed'/>
        <TextBlock Name='Arrow' DockPanel.Dock='Right' Margin='18,0,0,0' Text='›' Visibility='Collapsed'/>
        <ContentPresenter Name='IconSlot' DockPanel.Dock='Left' ContentSource='Icon' Width='18' Margin='0,0,9,0' VerticalAlignment='Center'/>
        <ContentPresenter ContentSource='Header' RecognizesAccessKey='False'/>
      </DockPanel></Border>
      <Popup Name='PART_Popup' AllowsTransparency='True' Placement='Right' IsOpen='{Binding IsSubmenuOpen,RelativeSource={RelativeSource TemplatedParent}}' Focusable='False'>
        <Border CornerRadius='13' Opacity='0' Padding='6'><ScrollViewer VerticalScrollBarVisibility='Auto'><StackPanel IsItemsHost='True' KeyboardNavigation.DirectionalNavigation='Cycle'/></ScrollViewer></Border>
      </Popup>
    </Grid><ControlTemplate.Triggers>
      <Trigger Property='IsChecked' Value='True'><Setter TargetName='Check' Property='Visibility' Value='Visible'/></Trigger>
      <Trigger Property='Icon' Value='{x:Null}'><Setter TargetName='IconSlot' Property='Visibility' Value='Collapsed'/></Trigger>
      <Trigger Property='HasItems' Value='True'><Setter TargetName='Arrow' Property='Visibility' Value='Visible'/></Trigger>
      <Trigger Property='IsHighlighted' Value='True'><Setter TargetName='Row' Property='Background' Value='{DynamicResource PanelHover}'/></Trigger>
      <Trigger Property='IsEnabled' Value='False'><Setter Property='Opacity' Value='.45'/></Trigger>
    </ControlTemplate.Triggers></ControlTemplate>
  </Setter.Value></Setter></Style>
  <ControlTemplate x:Key='Menu' TargetType='{x:Type ContextMenu}'><Border Name='Body' CornerRadius='13' Opacity='0' Padding='6'><ScrollViewer VerticalScrollBarVisibility='Auto' HorizontalScrollBarVisibility='Disabled'><StackPanel IsItemsHost='True' KeyboardNavigation.DirectionalNavigation='Cycle'/></ScrollViewer></Border></ControlTemplate>
</ResourceDictionary>");
    internal static ContextMenu Create(){return ForPanel(null);}
    internal static ContextMenu ForPanel(GlassPanel? panel){
        var menu=new ContextMenu();menu.Resources.MergedDictionaries.Add(Skin);
        menu.SetResourceReference(Control.ForegroundProperty,"PanelInk");
        menu.Template=(ControlTemplate)Skin["Menu"];menu.MaxHeight=Math.Max(110,SystemParameters.WorkArea.Height-66);
        menu.Opened+=(s,e)=>{
            var root=menu.PlacementTarget==null?null:Window.GetWindow(menu.PlacementTarget);
            if(root!=null){
                var handle=new System.Windows.Interop.WindowInteropHelper(root).Handle;
                var area=System.Windows.Forms.Screen.FromHandle(handle).WorkingArea;
                var dpi=System.Windows.Media.VisualTreeHelper.GetDpi(root);
                menu.MaxHeight=Math.Max(1,area.Height/dpi.DpiScaleY-66);
                menu.MaxWidth=Math.Max(1,area.Width/dpi.DpiScaleX-12);
            }
        };
        menu.Opened+=(s,e)=>menu.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded,new Action(()=>{
            if(menu.IsOpen){menu.UpdateLayout();Paint(menu,menu.Template.FindName("Body",menu) as Border,panel);}
        }));
        menu.AddHandler(MenuItem.SubmenuOpenedEvent,new RoutedEventHandler((s,e)=>{
            var item=e.OriginalSource as MenuItem;
            if(item!=null)item.Dispatcher.BeginInvoke(new Action(()=>{
                var popup=item.Template.FindName("PART_Popup",item) as Popup;
                if(popup!=null&&popup.IsOpen){var body=popup.Child as Border;if(body!=null){body.MaxHeight=menu.MaxHeight;body.MaxWidth=menu.MaxWidth;body.UpdateLayout();Paint(menu,body,panel);}}
            }));
        }));
        return menu;
    }
}
