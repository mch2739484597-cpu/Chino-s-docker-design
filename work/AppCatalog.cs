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
    static volatile Dictionary<string,string> registrations;
    [DllImport("shell32.dll")]static extern int SHGetNameFromIDList(byte[] item,uint format,[MarshalAs(UnmanagedType.LPWStr)]out string name);
    static void Register(Dictionary<string,string> paths,string path,string app){
        if(String.IsNullOrEmpty(path))return;
        string previous;
        if(paths.TryGetValue(path,out previous)&&!String.Equals(previous,app,StringComparison.OrdinalIgnoreCase))app=null;
        paths[path]=app;
    }
    static void IndexRegistration(Dictionary<string,string> paths,dynamic item,string app){
        // AppsFolder supplies the actual Start shortcut as an absolute Shell ID list.
        // Its identity also works in a 32-bit Dock viewing 64-bit applications.
        try{
            var shortcut=item.ExtendedProperty("System.AppUserModel.BestShortcut") as byte[];
            string path;
            if(shortcut!=null&&shortcut.Length>2&&SHGetNameFromIDList(shortcut,0x80058000,out path)>=0)Register(paths,path,app);
            string exe=item.ExtendedProperty("System.Link.TargetParsingPath") as string;
            if(exe!=null&&exe.EndsWith(".exe",StringComparison.OrdinalIgnoreCase))Register(paths,exe,app);
        }catch(COMException){}
    }
    internal static string Registration(string path){
        var paths=registrations;
        if(paths==null){Read(new string[0]);paths=registrations;}
        string target;
        return paths!=null&&paths.TryGetValue(path,out target)?target:null;
    }
    internal static List<CatalogApp> Read(IEnumerable<string> shortcuts){
        var apps=new Dictionary<string,CatalogApp>(StringComparer.CurrentCultureIgnoreCase);
        var paths=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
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
                    if(String.IsNullOrWhiteSpace(name)||String.IsNullOrEmpty(id))continue;
                    string registered=TaskbarList.Apps+id;
                    IndexRegistration(paths,item,registered);
                    if(apps.ContainsKey(name))continue;
                    string target=File.Exists(id)?id:registered;
                    apps.Add(name,new CatalogApp{Name=name,Target=target});
                }finally{if(item!=null)Marshal.ReleaseComObject(item);}
            }
            registrations=paths;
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
    [ComImport,Guid("BCC18B79-BA16-442F-80C4-8A59C30C463B"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellItemImageFactory {
        [PreserveSig]int GetImage(System.Drawing.Size size,uint flags,out IntPtr bitmap);
    }
    [DllImport("shell32.dll",CharSet=CharSet.Unicode)]
    static extern int SHCreateItemFromParsingName(string path,IntPtr context,ref Guid id,out IShellItemImageFactory item);
    [DllImport("gdi32.dll")]static extern bool DeleteObject(IntPtr bitmap);
    [StructLayout(LayoutKind.Sequential)]struct NativeBitmap {
        internal int Type,Width,Height,Stride;internal ushort Planes,BitsPerPixel;internal IntPtr Bits;
    }
    [StructLayout(LayoutKind.Sequential)]struct BitmapHeader {
        internal uint Size;internal int Width,Height;internal ushort Planes,Bits;
        internal uint Compression,ImageSize;internal int XResolution,YResolution;internal uint Colors,Important;
    }
    [DllImport("gdi32.dll",EntryPoint="GetObjectW")]static extern int GetBitmapInfo(IntPtr bitmap,int size,out NativeBitmap info);
    [DllImport("gdi32.dll")]static extern IntPtr CreateCompatibleDC(IntPtr device);
    [DllImport("gdi32.dll")]static extern bool DeleteDC(IntPtr device);
    [DllImport("gdi32.dll")]static extern int GetDIBits(IntPtr device,IntPtr bitmap,uint start,uint rows,[Out]byte[] pixels,ref BitmapHeader header,uint usage);
    internal static BitmapSource DesktopIcon(string target,int pixels){
        var id=typeof(IShellItemImageFactory).GUID;
        IShellItemImageFactory factory;
        if(SHCreateItemFromParsingName(target,IntPtr.Zero,ref id,out factory)>=0){
            IntPtr bitmap=IntPtr.Zero,dc=IntPtr.Zero;
            try{
                // Request icon artwork only. Keep the larger native image for WPF's
                // downsampler, without asking the shell to enlarge a small resource.
                if(factory.GetImage(new System.Drawing.Size(pixels,pixels),5,out bitmap)>=0&&bitmap!=IntPtr.Zero){
                    NativeBitmap b;
                    if(GetBitmapInfo(bitmap,Marshal.SizeOf(typeof(NativeBitmap)),out b)>0&&b.Width>0&&b.Height>0&&b.Width<=1024&&b.Height<=1024){
                        var header=new BitmapHeader{Size=(uint)Marshal.SizeOf(typeof(BitmapHeader)),Width=b.Width,Height=-b.Height,Planes=1,Bits=32};
                        var data=new byte[b.Width*b.Height*4];dc=CreateCompatibleDC(IntPtr.Zero);
                        if(dc!=IntPtr.Zero&&GetDIBits(dc,bitmap,0,(uint)b.Height,data,ref header,0)==b.Height){
                            var result=BitmapSource.Create(b.Width,b.Height,96,96,PixelFormats.Pbgra32,null,data,b.Width*4);
                            result.Freeze();return result;
                        }
                    }
                }
            }finally{if(dc!=IntPtr.Zero)DeleteDC(dc);if(bitmap!=IntPtr.Zero)DeleteObject(bitmap);Marshal.ReleaseComObject(factory);}
        }
        return Icon(target) as BitmapSource;
    }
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
