using System;
using System.IO;
using System.Security;
using Microsoft.Win32;

internal enum GlassPanel { StartMenu, Applications, Tray, ControlCenter }

internal sealed class PanelAppearance {
    const string Key=@"Software\LumaDock\PanelGlass";
    internal const int DefaultTransparency=50,DefaultFrost=60;
    internal readonly int Transparency,Frost;
    internal PanelAppearance(int transparency,int frost){
        Transparency=Math.Max(0,Math.Min(100,transparency));
        Frost=Math.Max(0,Math.Min(100,frost));
    }
    internal static PanelAppearance Read(GlassPanel panel){
        try{
            using(var key=Registry.CurrentUser.OpenSubKey(Key)){
                var pair=key==null?null:key.GetValue(panel.ToString()) as byte[];
                if(pair!=null&&pair.Length==2&&pair[0]<=100&&pair[1]<=100)
                    return new PanelAppearance(pair[0],pair[1]);
            }
        }catch(UnauthorizedAccessException){}catch(SecurityException){}catch(IOException){}
        return new PanelAppearance(DefaultTransparency,DefaultFrost);
    }
    internal void Save(GlassPanel panel){
        using(var key=Registry.CurrentUser.CreateSubKey(Key))
            key.SetValue(panel.ToString(),new[]{(byte)Transparency,(byte)Frost},RegistryValueKind.Binary);
    }
    // The midpoint reproduces the previous material. Above it the tinted
    // backplate gives way to the same gradient and clear lens used by the Dock.
    internal double ClearBlend {get{return Math.Max(0,(Transparency-DefaultTransparency)/(100.0-DefaultTransparency));}}
    internal double BackdropFraction {get{return Math.Min(1,Transparency/(double)DefaultTransparency);}}
}
