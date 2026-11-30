using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

internal sealed class CatalogApp {
    public string Name,Target;
    internal bool IsShell{get{return Target.StartsWith("shell:AppsFolder",StringComparison.OrdinalIgnoreCase);}}
    internal static List<CatalogApp> Read(IEnumerable<string> shortcuts){
        var apps=new Dictionary<string,CatalogApp>(StringComparer.CurrentCultureIgnoreCase);
        foreach(string path in shortcuts){
            string name=Path.GetFileNameWithoutExtension(path);
            if(!apps.ContainsKey(name))apps.Add(name,new CatalogApp{Name=name,Target=path});
        }
        object shell=null,folder=null,items=null;
        try{
            shell=Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application"));
            folder=((dynamic)shell).NameSpace("shell:AppsFolder");items=((dynamic)folder).Items();
            int count=((dynamic)items).Count;
            for(int i=0;i<count;i++){
                object item=((dynamic)items).Item(i);
                try{
                    string name=((dynamic)item).Name,id=((dynamic)item).Path;
                    if(String.IsNullOrWhiteSpace(name)||String.IsNullOrEmpty(id)||apps.ContainsKey(name))continue;
                    string target=File.Exists(id)?id:"shell:AppsFolder\\"+id;
                    apps.Add(name,new CatalogApp{Name=name,Target=target});
                }finally{if(item!=null)Marshal.ReleaseComObject(item);}
            }
        }catch(COMException){}catch(Microsoft.CSharp.RuntimeBinder.RuntimeBinderException){}
        finally{if(items!=null)Marshal.ReleaseComObject(items);if(folder!=null)Marshal.ReleaseComObject(folder);if(shell!=null)Marshal.ReleaseComObject(shell);}
        return apps.Values.OrderBy(a=>a.Name,StringComparer.CurrentCultureIgnoreCase).ToList();
    }
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]struct ShellInfo{
        public IntPtr Icon;public int Index;public uint Attributes;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=260)]public string Name;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=80)]public string Type;
    }
    [DllImport("shell32.dll",CharSet=CharSet.Unicode)]static extern int SHParseDisplayName(string name,IntPtr ctx,out IntPtr pidl,uint flags,out uint attrs);
    [DllImport("shell32.dll",CharSet=CharSet.Unicode)]static extern IntPtr SHGetFileInfo(IntPtr pidl,uint attr,out ShellInfo info,uint size,uint flags);
    [DllImport("user32.dll")]static extern bool DestroyIcon(IntPtr icon);
    [DllImport("comctl32.dll")]static extern IntPtr ImageList_GetIcon(IntPtr list,int index,uint style);
    [DllImport("shell32.dll",CharSet=CharSet.Unicode)]static extern int SHGetIconOverlayIndex(string path,int index);
    internal static ImageSource Icon(string target,bool shortcutBadge=false){
        IntPtr pidl;uint attrs;if(SHParseDisplayName(target,IntPtr.Zero,out pidl,0,out attrs)!=0)return null;
        try{
            ShellInfo info;
            var list=SHGetFileInfo(pidl,0,out info,(uint)Marshal.SizeOf(typeof(ShellInfo)),0x4008);
            if(list==IntPtr.Zero)return null;
            int overlay=shortcutBadge?SHGetIconOverlayIndex(null,0x0ffffffe):0;
            info.Icon=ImageList_GetIcon(list,info.Index,1u|(overlay>0&&overlay<=15?(uint)overlay<<8:0));
            if(info.Icon==IntPtr.Zero)return null;
            try{var image=Imaging.CreateBitmapSourceFromHIcon(info.Icon,Int32Rect.Empty,BitmapSizeOptions.FromEmptyOptions());image.Freeze();return image;}finally{DestroyIcon(info.Icon);}
        }finally{Marshal.FreeCoTaskMem(pidl);}
    }
}
