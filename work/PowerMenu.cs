using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

internal static class PowerMenu {
    internal const string Title="电源菜单";

    [DllImport("powrprof.dll")]
    [return:MarshalAs(UnmanagedType.U1)]
    internal static extern bool IsPwrHibernateAllowed();

    internal static Grid Create(bool canHibernate,Action<string,string> select,Action cancel){
        return CreateLayout(canHibernate,select,cancel,false);
    }

    internal static Grid CreateCompact(bool canHibernate,Action<string,string> select,Action cancel){
        return CreateLayout(canHibernate,select,cancel,true);
    }

    static Grid CreateLayout(bool canHibernate,Action<string,string> select,Action cancel,bool compact){
        var root=new Grid{Background=compact?Brushes.Transparent:new SolidColorBrush(Color.FromArgb(145,14,21,34))};
        KeyboardNavigation.SetTabNavigation(root,KeyboardNavigationMode.Cycle);
        using(var stream=typeof(PowerMenu).Assembly.GetManifestResourceStream("PowerChoice.xaml"))
            root.Resources[typeof(Button)]=new Style(typeof(Button)){Setters={
                new Setter(Control.TemplateProperty,System.Windows.Markup.XamlReader.Load(stream))}};
        var items=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Center};
        items.Children.Add(Choice("注销","\uE8AC",()=>select("注销","/l")));
        items.Children.Add(Choice("关机","\uE7E8",()=>select("关机","/s /t 0")));
        items.Children.Add(Choice("重启","\uE777",()=>select("重启","/r /t 0")));
        var hibernate=Choice("休眠","\uE708",()=>select("休眠","/h"));
        items.Children.Add(hibernate);
        if(!canHibernate){
            hibernate.IsEnabled=false;
            hibernate.Opacity=.5;
            hibernate.ToolTip="当前 Windows 配置不支持休眠";
            ToolTipService.SetShowOnDisabled(hibernate,true);
        }
        var cross=new System.Windows.Shapes.Path{Data=Geometry.Parse("M 1,1 L 13,13 M 13,1 L 1,13"),
            Stroke=Brushes.White,StrokeThickness=2.5,StrokeStartLineCap=PenLineCap.Round,
            StrokeEndLineCap=PenLineCap.Round,Stretch=Stretch.Uniform,Width=16,Height=16};
        var close=new Button{Content=cross,Width=46,Height=46,HorizontalAlignment=HorizontalAlignment.Center,
            VerticalAlignment=VerticalAlignment.Center,Cursor=Cursors.Hand,ToolTip="取消"};
        AutomationProperties.SetName(close,"取消");close.Click+=(s,e)=>cancel();
        var group=new Grid();
        group.RowDefinitions.Add(new RowDefinition{Height=new GridLength(compact?8:86)});
        group.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        group.RowDefinitions.Add(new RowDefinition{Height=new GridLength(compact?56:86)});
        Grid.SetRow(items,1);group.Children.Add(items);
        Grid.SetRow(close,2);group.Children.Add(close);
        root.Children.Add(new Viewbox{Child=group,Margin=new Thickness(compact?6:16),Stretch=Stretch.Uniform,
            StretchDirection=StretchDirection.DownOnly,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center});
        root.MouseLeftButtonUp+=(s,e)=>{if(e.OriginalSource==root)cancel();};
        root.Loaded+=(s,e)=>{
            close.Focus();
            if(!compact&&DockSettings.AnimationsEnabled)
                root.AnimateAtDisplayRate(UIElement.OpacityProperty,new DoubleAnimation(0,1,TimeSpan.FromMilliseconds(150)));
        };
        return root;
    }

    static Button Choice(string name,string glyph,Action click){
        var text=new StackPanel();
        text.Children.Add(new TextBlock{Text=glyph,FontFamily=new FontFamily("Segoe MDL2 Assets"),
            FontSize=32,HorizontalAlignment=HorizontalAlignment.Center});
        text.Children.Add(new TextBlock{Text=name,FontSize=16,Margin=new Thickness(0,8,0,0),
            HorizontalAlignment=HorizontalAlignment.Center});
        text.Effect=new System.Windows.Media.Effects.DropShadowEffect{BlurRadius=5,ShadowDepth=1,Opacity=.85};
        var button=new Button{Content=text,Width=112,Height=112,Margin=new Thickness(10,0,10,0),
            HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center,
            Foreground=Brushes.White,Cursor=Cursors.Hand};
        AutomationProperties.SetName(button,name);
        button.Click+=(s,e)=>click();
        return button;
    }

    internal static async void Run(string name,string arguments){
        try{
            var info=new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"shutdown.exe"),arguments){
                UseShellExecute=false,CreateNoWindow=true
            };
            int code=await Task.Run(()=>{
                using(var process=Process.Start(info)){
                    process.WaitForExit();
                    return process.ExitCode;
                }
            });
            if(code!=0)throw new Win32Exception(code);
        }catch(Win32Exception ex){
            MessageBox.Show("Windows 未能执行“"+name+"”。\n"+ex.Message,Title,MessageBoxButton.OK,MessageBoxImage.Warning);
        }
    }
}
