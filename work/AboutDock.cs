using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

internal static class AboutDock {
    internal static void Show(Window owner){
        var asm=typeof(AboutDock).Assembly;
        var window=new Window{Title="关于 Chino Docker design",Owner=owner,WindowStartupLocation=WindowStartupLocation.CenterOwner,
            Width=Math.Min(620,SystemParameters.WorkArea.Width),Height=Math.Min(510,SystemParameters.WorkArea.Height),FontFamily=owner.FontFamily};
        GlassScroll.Apply(window.Resources,true);
        var panel=new DockPanel{Margin=new Thickness(18)};
        var header=new StackPanel();
        header.Children.Add(new TextBlock{Text="Chino Docker design  "+new Version(RunLog.Version).ToString(3),FontSize=20,FontWeight=FontWeights.SemiBold});
        header.Children.Add(new TextBlock{Text="© 2026 猫猫占领智乃　·　项目许可证 MIT",Margin=new Thickness(0,4,0,12)});
        var files=asm.GetManifestResourceNames().Where(n=>n.StartsWith("legal.")).Select(n=>n.Substring(6))
            .OrderBy(n=>n=="LICENSE"?0:n=="THIRD-PARTY-NOTICES.md"?1:2).ThenBy(n=>n).ToArray();
        var select=new ComboBox{Margin=new Thickness(0,0,0,8)};
        foreach(string file in files)select.Items.Add(new ComboBoxItem{Content=file=="LICENSE"?"项目许可证 · MIT":file=="THIRD-PARTY-NOTICES.md"?"第三方组件与素材来源":file,Tag=file});
        var body=new TextBox{IsReadOnly=true,TextWrapping=TextWrapping.Wrap,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Padding=new Thickness(9)};
        select.SelectionChanged+=(s,e)=>{
            var item=select.SelectedItem as ComboBoxItem;if(item==null)return;
            using(var read=new StreamReader(asm.GetManifestResourceStream("legal."+item.Tag)))body.Text=read.ReadToEnd();
            body.ScrollToHome();
        };
        header.Children.Add(select);DockPanel.SetDock(header,System.Windows.Controls.Dock.Top);panel.Children.Add(header);panel.Children.Add(body);
        window.Content=panel;select.SelectedIndex=0;window.ShowDialog();
    }
}
