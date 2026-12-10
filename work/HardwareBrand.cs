using System;
using System.IO;
using System.Linq;
using System.Management;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml;
using Microsoft.Win32;

internal sealed class HardwareBrand {
    internal string Name;
    internal ImageSource Logo;

    static bool Portable(){
        try{
            bool desktop=false;
            using(var q=new ManagementObjectSearcher("SELECT ChassisTypes FROM Win32_SystemEnclosure"))
            using(var all=q.Get()){
                foreach(ManagementObject enclosure in all)using(enclosure){
                    foreach(int type in (ushort[])enclosure["ChassisTypes"]??new ushort[0]){
                        switch(type){
                            case 8:case 9:case 10:case 11:case 14:case 30:case 31:case 32:return true;
                            case 3:case 4:case 5:case 6:case 7:case 13:case 15:case 16:
                            case 17:case 23:case 24:case 34:case 35:case 36:desktop=true;break;
                        }
                    }
                }
            }
            if(desktop)return false;
            using(var q=new ManagementObjectSearcher("SELECT PCSystemType FROM Win32_ComputerSystem"))
            using(var all=q.Get())foreach(ManagementObject pc in all)using(pc){
                int type=Convert.ToInt32(pc["PCSystemType"]);
                if(type>0&&type<8)return type==2;
            }
        }catch(ManagementException){}catch(UnauthorizedAccessException){}catch(System.Runtime.InteropServices.COMException){}
        var battery=System.Windows.Forms.SystemInformation.PowerStatus.BatteryChargeStatus;
        return battery!=System.Windows.Forms.BatteryChargeStatus.Unknown &&
            (battery&System.Windows.Forms.BatteryChargeStatus.NoSystemBattery)==0;
    }
    static string Clean(string s){
        if(String.IsNullOrWhiteSpace(s))return "";
        switch(Key(s)){
            case "tobefilledbyoem":case "defaultstring":case "systemmanufacturer":case "baseboardmanufacturer":
            case "manufacturer":case "oem":case "unknown":case "none":case "notapplicable":return "";
        }
        return s.Trim();
    }
    static string Key(string s){return new string((s??"").Where(Char.IsLetterOrDigit).Select(Char.ToLowerInvariant).ToArray());}
    static string Read(RegistryKey key,string field){return key==null?"":Clean(key.GetValue(field) as string);}
    static XmlElement Mark(XmlDocument catalog,string manufacturer){
        string key=Key(manufacturer);
        foreach(XmlElement mark in catalog.DocumentElement.ChildNodes){
            var aliases=(mark.GetAttribute("name")+"|"+mark.GetAttribute("aliases")).Split('|');
            if(aliases.Select(Key).Any(a=>a.Length>0&&key.StartsWith(a,StringComparison.Ordinal)))return mark;
        }
        return null;
    }
    static ImageSource Drawing(XmlElement mark){
        var group=new DrawingGroup();
        foreach(XmlElement path in mark.SelectNodes("path"))
            group.Children.Add(new GeometryDrawing(Brushes.White,null,Geometry.Parse(path.InnerText)));
        if(group.Children.Count==0)return null;
        var image=new DrawingImage(group);image.Freeze();return image;
    }
    static ImageSource OemLogo(string path){
        path=Environment.ExpandEnvironmentVariables(path);
        if(!Path.IsPathRooted(path)||path.StartsWith(@"\\")||!File.Exists(path))return null;
        using(var stream=File.OpenRead(path)){
            if(stream.Length>8*1024*1024)return null;
            var img=new BitmapImage();img.BeginInit();img.CacheOption=BitmapCacheOption.OnLoad;
            img.DecodePixelWidth=192;img.StreamSource=stream;img.EndInit();img.Freeze();return img;
        }
    }
    internal static HardwareBrand Resolve(bool portable,string system,string board,string oem,string path){
        string selected=Clean(portable?system:board);
        if(selected.Length==0)selected=Clean(portable?oem:system);
        var result=new HardwareBrand{Name=selected.Length>0?selected:"电脑"};
        var catalog=new XmlDocument{XmlResolver=null};
        using(var stream=typeof(HardwareBrand).Assembly.GetManifestResourceStream("BrandMarks.xml"))catalog.Load(stream);
        var mark=Mark(catalog,selected);
        if(mark!=null){result.Name=mark.GetAttribute("name");result.Logo=Drawing(mark);}
        else if(selected.Length>0 && (Key(oem)==Key(selected)||(String.IsNullOrEmpty(oem)&&Key(system)==Key(selected))) && !String.IsNullOrEmpty(path)){
            try{result.Logo=OemLogo(path);}catch(IOException){}catch(UnauthorizedAccessException){}catch(FormatException){}catch(NotSupportedException){}catch(ArgumentException){}
        }
        return result;
    }
    static HardwareBrand Detect(){
        using(var bios=Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\BIOS"))
        using(var oem=Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\OEMInformation"))
            return Resolve(Portable(),Read(bios,"SystemManufacturer"),Read(bios,"BaseBoardManufacturer"),Read(oem,"Manufacturer"),Read(oem,"Logo"));
    }
    internal static async void Show(ContentControl host,bool followForeground=false){
        HardwareBrand brand;
        try{brand=await Task.Run(()=>Detect());}catch(Exception){brand=new HardwareBrand{Name="电脑"};}
        if(brand.Logo==null){
            var label=new TextBlock{Text=brand.Name,FontWeight=FontWeights.SemiBold,Foreground=Brushes.White,
                MaxWidth=90,TextTrimming=TextTrimming.CharacterEllipsis};
            if(followForeground)label.SetBinding(TextBlock.ForegroundProperty,new System.Windows.Data.Binding("Foreground"){Source=host});
            host.Content=label;
        }else{
            double width=Math.Max(14,Math.Min(74,16*brand.Logo.Width/Math.Max(1,brand.Logo.Height)));
            if(followForeground&&brand.Logo is DrawingImage){
                // Catalog marks are monochrome geometry. OEM bitmap logos keep their colors.
                var mark=new Border{Width=width,Height=16,OpacityMask=new ImageBrush(brand.Logo){Stretch=Stretch.Uniform}};
                mark.SetBinding(Border.BackgroundProperty,new System.Windows.Data.Binding("Foreground"){Source=host});
                host.Content=mark;
            }else host.Content=new Image{Source=brand.Logo,Height=16,Width=width,Stretch=Stretch.Uniform};
        }
        host.ToolTip=brand.Name;AutomationProperties.SetName(host,brand.Name);
    }
}
