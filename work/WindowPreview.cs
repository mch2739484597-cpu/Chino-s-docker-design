using System;
using System.Runtime.InteropServices;
using System.Drawing;

// DWM owns the source pixels, including the last available frame of a minimized window.
internal sealed class WindowPreview : IDisposable {
    [StructLayout(LayoutKind.Sequential)] struct Properties {
        internal uint Flags;internal Desktop.Rect Destination,Source;internal byte Opacity;internal int Visible,ClientOnly;
    }
    [DllImport("dwmapi.dll")] static extern int DwmRegisterThumbnail(IntPtr owner,IntPtr source,out IntPtr thumbnail);
    [DllImport("dwmapi.dll")] static extern int DwmQueryThumbnailSourceSize(IntPtr thumbnail,out Size size);
    [DllImport("dwmapi.dll")] static extern int DwmUpdateThumbnailProperties(IntPtr thumbnail,ref Properties properties);
    [DllImport("dwmapi.dll")] static extern int DwmUnregisterThumbnail(IntPtr thumbnail);
    IntPtr handle;
    internal readonly Size Size;
    internal WindowPreview(IntPtr owner,IntPtr source){
        if(DwmRegisterThumbnail(owner,source,out handle)==0)DwmQueryThumbnailSourceSize(handle,out Size);
    }
    static Desktop.Rect Edges(Rectangle r){return new Desktop.Rect{Left=r.Left,Top=r.Top,Right=r.Right,Bottom=r.Bottom};}
    internal bool Draw(Rectangle target,Rectangle? source,byte opacity=255){
        if(handle==IntPtr.Zero)return false;
        var p=new Properties{Flags=8,Visible=target.Width>0&&target.Height>0?1:0};
        if(p.Visible!=0){
            p.Flags|=1|4;p.Destination=Edges(target);p.Opacity=opacity;
            if(source.HasValue){p.Flags|=2;p.Source=Edges(source.Value);}
        }
        return DwmUpdateThumbnailProperties(handle,ref p)>=0;
    }
    public void Dispose(){if(handle!=IntPtr.Zero){DwmUnregisterThumbnail(handle);handle=IntPtr.Zero;}}
}
