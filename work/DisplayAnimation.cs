using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media.Animation;
using Microsoft.Win32;

internal static class DisplayAnimation {
    // Offsets in the fixed-size Unicode DEVMODEW display layout.
    [StructLayout(LayoutKind.Explicit,Size=220)] struct DisplayMode {
        [FieldOffset(68)] public ushort Size;
        [FieldOffset(184)] public uint Frequency;
    }
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]
    static extern bool EnumDisplaySettings(string device,int index,ref DisplayMode mode);
    static int ReadRate(){
        var mode=new DisplayMode{Size=220};
        return EnumDisplaySettings(null,-1,ref mode)&&mode.Frequency>1?(int)Math.Min(120u,mode.Frequency):60;
    }
    internal static volatile int Rate=ReadRate();
    internal static void Initialize(){
        Timeline.DesiredFrameRateProperty.OverrideMetadata(typeof(Timeline),new FrameworkPropertyMetadata((int?)Rate));
        SystemEvents.DisplaySettingsChanged+=(s,e)=>Rate=ReadRate();
    }
    internal static void AnimateAtDisplayRate(this IAnimatable target,DependencyProperty property,AnimationTimeline animation){
        Timeline.SetDesiredFrameRate(animation,Rate);
        target.BeginAnimation(property,animation);
    }
}
