using System;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

// All GPU work runs away from the Dock dispatcher. The render thread samples the
// requested direction on each present so a quick second click reverses in place.
internal sealed class MinimizeEffect {
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] internal delegate void Notify();
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.System32)]
    [DllImport("LumaGenie.dll",CallingConvention=CallingConvention.Cdecl,ExactSpelling=true)]
    static extern int WarmGenie(byte[] program,int length);
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.System32)]
    [DllImport("LumaGenie.dll",CallingConvention=CallingConvention.Cdecl,ExactSpelling=true)]
    static extern int DrawGenie(byte[] pixels,int width,int height,Desktop.Rect source,Point dock,
        [In,Out] int[] direction,IntPtr metrics,IntPtr app,Notify prepared,Notify expanded);
    static volatile bool ready;
    static int warming;
    internal static bool Ready { get{return ready;} }
    internal static async void Warm() {
        if(ready||Interlocked.Exchange(ref warming,1)!=0)return;
        try {
            ready=await Task.Run(()=>{
                using(var src=Assembly.GetExecutingAssembly().GetManifestResourceStream("Genie.hlsl"))
                using(var bytes=new MemoryStream()){
                    src.CopyTo(bytes);var shader=bytes.ToArray();return WarmGenie(shader,shader.Length)>=0;
                }
            });
        }catch(DllNotFoundException){}catch(EntryPointNotFoundException){}catch(BadImageFormatException){}
        finally{Interlocked.Exchange(ref warming,0);}
    }
    readonly int[] direction=new int[1];
    internal readonly IntPtr Window;
    internal MinimizeEffect(IntPtr h,bool restore){Window=h;direction[0]=restore?1:0;}
    internal bool Restoring{get{return Volatile.Read(ref direction[0])==1;}}
    internal void Reverse(){Interlocked.Exchange(ref direction[0],1);}
    internal void Cancel(){Interlocked.Exchange(ref direction[0],2);}
    internal Task Play(WindowFrame frame,Point dock,Notify prepared,Notify expanded) {
        return Task.Run(()=>{
            var r=frame.Bounds;
            var bounds=new Desktop.Rect{Left=r.Left,Top=r.Top,Right=r.Right,Bottom=r.Bottom};
            if(DrawGenie(frame.Pixels,frame.Texture.Width,frame.Texture.Height,bounds,dock,direction,IntPtr.Zero,Window,prepared,expanded)<0){
                ready=false;Warm();
            }
        });
    }
}
