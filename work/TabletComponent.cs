using System;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;

[assembly:InternalsVisibleTo("Chino.Tablet")]

internal abstract class TabletSurface : IDisposable {
    internal abstract bool Alive {get;}
    internal abstract bool Ready {get;}
    internal bool StatusBarAtBottom;
    internal System.Drawing.Point? LaunchOrigin {get;set;}
    internal abstract void AnimateReturn(WindowFrame frame);
    internal abstract void Leave(Action finished);
    internal abstract void CancelLeave();
    internal abstract TabletEdgeWindow CreateEdge(Action reveal,Action home);
    internal abstract TabletInputKeyboard CreateKeyboard();
    internal abstract Window CreateCenter(bool controls,MessageBanners messages,ShellBars bar);
    public abstract void Dispose();
}
internal abstract class TabletInputKeyboard : IDisposable {
    internal abstract bool Visible {get;}
    public abstract void Dispose();
}
internal abstract class TabletEdgeWindow : Window {
    internal abstract void SetAppVisible(bool visible);
    internal abstract void Align();
    internal abstract void LeaveStatusBarClear(ShellBars bar);
    internal abstract void CheckStart();
}
internal interface ITabletQuickControls {
    Border MediaTile();
    Border GlassPanel(UIElement child,int radius);
    Border LevelPanel(string title,Slider slider,Button action);
    void Hold(Button button,Action action);
    bool ToggleFlight();
}
internal static class TouchPromotion {
    [DllImport("user32.dll")] static extern IntPtr GetMessageExtraInfo();
    internal static bool IsPromoted(MouseEventArgs e,int? handledTouch){
        if(!handledTouch.HasValue||Math.Abs((long)unchecked(e.Timestamp-handledTouch.Value))>1000)return false;
        if(e.StylusDevice!=null&&e.StylusDevice.TabletDevice.Type==TabletDeviceType.Touch)return true;
        return (GetMessageExtraInfo().ToInt64()&0xffffff80L)==0xff515780L;
    }
}
internal static class TabletComponent {
    const string FeatureKey=@"Software\LumaDock\Features";
    const string Preference="TabletComponent";
    static Assembly loaded;
    internal static event Action Disabled;
    internal static bool? Choice {
        get {
            using(var key=Registry.CurrentUser.OpenSubKey(FeatureKey)){
                object value=key==null?null:key.GetValue(Preference);
                return value is int?(bool?)((int)value!=0):null;
            }
        }
    }
    // The offline payload is a resource, never a writable DLL on the probing path.
    // Keep one assembly per process: repeated enable/disable must not leak loader heaps.
    internal static Assembly LoadPayload(){
        if(loaded!=null)return loaded;
        using(var packed=typeof(TabletComponent).Assembly.GetManifestResourceStream("Chino.Tablet.gz")){
            if(packed==null)throw new InvalidDataException("此版本缺少平板组件，请重新运行更新包。");
            using(var gz=new GZipStream(packed,CompressionMode.Decompress))
            using(var raw=new MemoryStream()){
                gz.CopyTo(raw);
                loaded=Assembly.Load(raw.ToArray());
                var host=typeof(TabletComponent).Assembly;
                // A host started via LoadFrom (e.g. a portable launcher) may
                // not be in the default binding context of an in-memory module.
                AppDomain.CurrentDomain.AssemblyResolve+=(sender,e)=>
                    e.RequestingAssembly==loaded&&e.Name==host.FullName?host:null;
                return loaded;
            }
        }
    }
    internal static void SetEnabled(bool enabled){
        if(enabled)LoadPayload();
        using(var key=Registry.CurrentUser.CreateSubKey(FeatureKey))
            key.SetValue(Preference,enabled?1:0,RegistryValueKind.DWord);
        if(!enabled&&Disabled!=null)Disabled();
    }
    static bool Prompt(Window owner){
        var answer=MessageBox.Show(owner,"是否加载平板模式组件？\n\n使用触摸屏时，可以开启平板桌面、触摸键盘和边缘手势。选择“否”将直接使用键鼠桌面，稍后可在设置中启用。","平板模式组件",
            MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No);
        SetEnabled(answer==MessageBoxResult.Yes);
        return answer==MessageBoxResult.Yes;
    }
    internal static void FirstRun(Window owner){
        if(!owner.IsVisible)return;
        try{if(!Choice.HasValue)Prompt(owner);}catch(Exception error){MessageBox.Show(owner,error.Message,"平板模式组件");}
    }
    internal static bool Authorize(Window owner){
        if(Choice==true){LoadPayload();return true;}
        return Prompt(owner);
    }
    internal static TabletSurface Open(Action<string> launch,Action<bool> center){
        var type=LoadPayload().GetType("TabletDesktop",true);
        return (TabletSurface)Activator.CreateInstance(type,BindingFlags.Instance|BindingFlags.NonPublic,null,new object[]{launch,center},null);
    }
}
