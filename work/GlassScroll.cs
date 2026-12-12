using System;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Markup;

internal static class GlassScroll {
    [ThreadStatic] static ResourceDictionary shared;
    static readonly string[] parts={"Track","Thumb","Hover","Grab"};
    static ResourceDictionary Dictionary {
        get {
            if(shared==null){
                using(var stream=typeof(GlassScroll).Assembly.GetManifestResourceStream("GlassScroll.xaml"))
                    shared=(ResourceDictionary)XamlReader.Load(stream);
            }
            return shared;
        }
    }
    internal static Style Style {get{return (Style)Dictionary[typeof(ScrollBar)];}}
    internal static void Apply(ResourceDictionary resources,bool light){
        // Resolve colors on the nearest panel, even when it changes with the backdrop.
        var palette=light?"Light":"Dark";
        if(resources.Contains(typeof(ScrollBar))&&resources[typeof(ScrollBar)]==Style&&
            resources["ChinoScrollThumb"]==Dictionary[palette+"Thumb"])return;
        resources[typeof(ScrollBar)]=Style;
        foreach(var part in parts)resources["ChinoScroll"+part]=Dictionary[palette+part];
    }
}
