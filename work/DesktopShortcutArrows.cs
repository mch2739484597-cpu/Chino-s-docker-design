using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Forms=System.Windows.Forms;

// A process-owned, click-through child draws the original shell icon in the
// badge corner. Transparent pixels look through to the actual live wallpaper.
internal sealed class DesktopShortcutArrows : IDisposable {
    const string Owner="Chino.ShortcutCorner.Owner";
    static readonly int pid=Process.GetCurrentProcess().Id;
    internal static volatile bool HasHoles;
    [DllImport("user32.dll")]static extern int GetWindowRgn(IntPtr h,IntPtr region);
    [DllImport("user32.dll")]static extern int SetWindowRgn(IntPtr h,IntPtr region,bool redraw);
    [DllImport("gdi32.dll")]static extern IntPtr CreateRectRgn(int x,int y,int r,int b);
    [DllImport("gdi32.dll")]static extern int CombineRgn(IntPtr result,IntPtr a,IntPtr b,int op);
    [DllImport("gdi32.dll")]static extern bool DeleteObject(IntPtr obj);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern bool SetProp(IntPtr h,string name,IntPtr data);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern IntPtr GetProp(IntPtr h,string name);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern IntPtr RemoveProp(IntPtr h,string name);
    [DllImport("user32.dll")]static extern bool GetClientRect(IntPtr h,out Desktop.Rect bounds);
    [DllImport("user32.dll")]static extern bool ClientToScreen(IntPtr h,ref Point point);
    [DllImport("user32.dll")]static extern IntPtr GetParent(IntPtr h);
    [DllImport("user32.dll")]static extern IntPtr WindowFromPoint(Point p);
    [DllImport("user32.dll")]static extern IntPtr GetAncestor(IntPtr h,uint flags);
    [DllImport("gdi32.dll")]static extern int OffsetRgn(IntPtr region,int x,int y);
    [DllImport("gdi32.dll")]static extern bool PtInRegion(IntPtr region,int x,int y);
    [DllImport("user32.dll")]static extern bool IsWindow(IntPtr h);
    [DllImport("user32.dll")]static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
    [DllImport("user32.dll")]static extern int MapWindowPoints(IntPtr from,IntPtr to,ref Point p,int count);
    [DllImport("user32.dll")]static extern bool SetWindowPos(IntPtr h,IntPtr after,int x,int y,int w,int height,uint flags);
    [DllImport("gdi32.dll")]static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")]static extern IntPtr SelectObject(IntPtr dc,IntPtr obj);
    [DllImport("gdi32.dll")]static extern bool DeleteDC(IntPtr dc);
    [StructLayout(LayoutKind.Sequential)]
    struct BitmapInfoHeader {
        public uint Size;
        public int Width,Height;
        public ushort Planes,BitCount;
        public uint Compression,ImageSize;
        public int XPelsPerMeter,YPelsPerMeter;
        public uint ColorsUsed,ColorsImportant;
    }
    [DllImport("gdi32.dll")]static extern IntPtr CreateDIBSection(IntPtr dc,ref BitmapInfoHeader info,uint usage,out IntPtr bits,IntPtr section,uint offset);
    [StructLayout(LayoutKind.Sequential)]struct NativeBitmap{
        public int Type,Width,Height,Stride;
        public ushort Planes,Depth;
        public IntPtr Bits;
    }
    [DllImport("gdi32.dll",EntryPoint="GetObjectW")]static extern int GetBitmap(IntPtr h,int bytes,out NativeBitmap bitmap);
    [DllImport("gdi32.dll")]static extern int GetDIBits(IntPtr dc,IntPtr bitmap,uint first,uint rows,[Out] byte[] data,ref BitmapInfoHeader info,uint usage);
    [StructLayout(LayoutKind.Sequential,Pack=1)]struct Blend{public byte Op,Flags,Alpha,Format;}
    [DllImport("user32.dll")]static extern bool UpdateLayeredWindow(IntPtr h,IntPtr dest,IntPtr pos,ref Size size,IntPtr src,ref Point origin,uint key,ref Blend blend,uint flags);
    [ComImport,Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IImageFactory{[PreserveSig]int GetImage(Size size,uint flags,out IntPtr bitmap);}
    [DllImport("shell32.dll",CharSet=CharSet.Unicode)]static extern int SHCreateItemFromParsingName(string path,IntPtr context,ref Guid iid,[MarshalAs(UnmanagedType.Interface)] out IImageFactory item);
    [StructLayout(LayoutKind.Sequential)]struct Item{public IntPtr Name;public Point Position;}
    delegate int Plan(IntPtr buffer,int count,uint flags,Point spacing);
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory|DllImportSearchPath.System32)]
    [DllImport("LumaGenie.dll",CallingConvention=CallingConvention.Cdecl)]static extern int LayoutDesktop(Plan plan);

    // The Shell image factory returns straight BGRA. A layered window with
    // AC_SRC_ALPHA expects premultiplied BGRA, even for fully transparent pixels.
    static IntPtr CreateBadgeBitmap(IntPtr dc,IntPtr image,int size,int badge,out byte[] pixels){
        byte[] icon=ReadIcon(dc,image,size);
        return CropBadge(dc,icon,size,badge,out pixels);
    }
    static byte[] ReadIcon(IntPtr dc,IntPtr image,int size){
        NativeBitmap source;
        if(GetBitmap(image,Marshal.SizeOf(typeof(NativeBitmap)),out source)==0||
           source.Width!=size||source.Height!=size||source.Depth!=32)
            throw new InvalidOperationException("快捷方式图标尺寸或像素格式不匹配。");
        var info=new BitmapInfoHeader{Size=(uint)Marshal.SizeOf(typeof(BitmapInfoHeader)),
            Width=size,Height=-size,Planes=1,BitCount=32};
        byte[] icon=new byte[size*size*4];
        if(GetDIBits(dc,image,0,(uint)size,icon,ref info,0)!=size)
            throw new InvalidOperationException("无法读取完整的快捷方式图标。");
        bool visible=false;
        for(int i=3;i<icon.Length;i+=4)if(icon[i]!=0){visible=true;break;}
        if(!visible)throw new InvalidOperationException("快捷方式图标尚未就绪。");
        return icon;
    }
    static IntPtr CropBadge(IntPtr dc,byte[] icon,int size,int badge,out byte[] pixels){
        var info=new BitmapInfoHeader{Size=(uint)Marshal.SizeOf(typeof(BitmapInfoHeader)),
            Planes=1,BitCount=32};
        pixels=new byte[badge*badge*4];
        for(int y=0;y<badge;y++)
            Buffer.BlockCopy(icon,(size-badge+y)*size*4,pixels,y*badge*4,badge*4);
        for(int i=0;i<pixels.Length;i+=4){
            int alpha=pixels[i+3];
            if(alpha==255)continue;
            for(int channel=i;channel<i+3;channel++)pixels[channel]=(byte)((pixels[channel]*alpha+127)/255);
        }
        info.Width=badge;info.Height=-badge;info.ImageSize=0;
        IntPtr bits;
        IntPtr dib=CreateDIBSection(dc,ref info,0,out bits,IntPtr.Zero,0);
        if(dib==IntPtr.Zero)throw new InvalidOperationException("图标像素缓冲区创建失败。");
        try{Marshal.Copy(pixels,0,bits,pixels.Length);return dib;}
        catch{DeleteObject(dib);throw;}
    }

    // Store runs of fully opaque pixels. Those pixels must always remain part of
    // Explorer's list, including when a screen capture omits layered windows.
    static IntPtr SolidRegion(byte[] pixels,int badge){
        IntPtr mask=CreateRectRgn(0,0,0,0);
        if(mask==IntPtr.Zero)throw new InvalidOperationException("无法建立图标区域。");
        try{
            for(int y=0;y<badge;y++){
                int x=0;
                while(x<badge){
                    int start=x;
                    while(x<badge&&pixels[(y*badge+x)*4+3]==255)x++;
                    if(x>start){
                        IntPtr run=CreateRectRgn(start,y,x,y+1);
                        try{
                            if(run==IntPtr.Zero||CombineRgn(mask,mask,run,2)==0)throw new InvalidOperationException("无法建立图标区域。");
                        }finally{if(run!=IntPtr.Zero)DeleteObject(run);}
                    }
                    x++;
                }
            }
            return mask;
        }catch{DeleteObject(mask);throw;}
    }

    // Use an ordinary, disabled child of the list for solid colors. Explorer
    // remains the mouse target and also owns the underlying original icon.
    sealed class SolidCorner:Forms.NativeWindow,IDisposable{
        const int SetImage=0x172;
        [DllImport("user32.dll")]static extern IntPtr SendMessage(IntPtr h,int msg,IntPtr w,IntPtr l);
        IntPtr bitmap;
        internal SolidCorner(IntPtr list,IntPtr image,IntPtr mask,int badge){
            Source=image;
            IntPtr copy=CreateRectRgn(0,0,0,0);
            try{
                if(copy==IntPtr.Zero||CombineRgn(copy,mask,IntPtr.Zero,5)==0)throw new InvalidOperationException("无法复制图标区域。");
                CreateHandle(new Forms.CreateParams{ClassName="STATIC",Caption="",Style=0x4800000e,
                    ExStyle=0x08000080,Parent=list,Width=badge,Height=badge});
                SendMessage(Handle,SetImage,IntPtr.Zero,image);
                // STATIC may own a converted copy. The caller retains the input.
                bitmap=SendMessage(Handle,0x173,IntPtr.Zero,IntPtr.Zero);
                if(bitmap==IntPtr.Zero||SetWindowRgn(Handle,copy,false)==0)throw new InvalidOperationException("无法绘制图标实色区域。");
                copy=IntPtr.Zero;
            }catch{Dispose();throw;}
            finally{if(copy!=IntPtr.Zero)DeleteObject(copy);}
        }
        readonly IntPtr Source;
        public void Dispose(){
            if(Handle!=IntPtr.Zero){SendMessage(Handle,SetImage,IntPtr.Zero,IntPtr.Zero);DestroyHandle();}
            if(bitmap!=IntPtr.Zero&&bitmap!=Source)DeleteObject(bitmap);
            bitmap=IntPtr.Zero;
        }
    }

    sealed class Corner:Forms.NativeWindow,IDisposable{
        internal Rectangle Bounds;
        internal readonly int IconSize;
        internal readonly Point? ImageOffset;
        internal IntPtr Mask;
        IntPtr patchBitmap;
        SolidCorner solid;
        internal bool Valid{get{return IsWindow(Handle)&&solid!=null&&IsWindow(solid.Handle);}}
        internal Corner(IntPtr list,IntPtr parent,string file,int size,int badge,Point expected,DesktopIconFrame frame,int radius){
            IconSize=size;IImageFactory item;Guid iid=typeof(IImageFactory).GUID;
            Marshal.ThrowExceptionForHR(SHCreateItemFromParsingName(file,IntPtr.Zero,ref iid,out item));
            IntPtr bitmap=IntPtr.Zero,dc=IntPtr.Zero,old=IntPtr.Zero;
            try{
                Marshal.ThrowExceptionForHR(item.GetImage(new Size(size,size),0x104,out bitmap));
                CreateHandle(new Forms.CreateParams{Caption="Chino shortcut corner",Style=0x40000000,ExStyle=0x080800a0,Parent=parent,Width=badge,Height=badge});
                dc=CreateCompatibleDC(IntPtr.Zero);
                if(dc==IntPtr.Zero)throw new InvalidOperationException("无法读取图标位图。");
                byte[] pixels;
                if(frame==null)patchBitmap=CreateBadgeBitmap(dc,bitmap,size,badge,out pixels);
                else{
                    byte[] icon=ReadIcon(dc,bitmap,size);
                    Point actual;
                    if(frame.Locate(icon,size,badge,expected,radius,out actual))
                        ImageOffset=new Point(actual.X-expected.X,actual.Y-expected.Y);
                    patchBitmap=CropBadge(dc,icon,size,badge,out pixels);
                }
                Mask=SolidRegion(pixels,badge);
                old=SelectObject(dc,patchBitmap);
                if(old==IntPtr.Zero)throw new InvalidOperationException("无法选择图标角标。");
                var origin=Point.Empty;var patch=new Size(badge,badge);var blend=new Blend{Alpha=255,Format=1};
                if(!UpdateLayeredWindow(Handle,IntPtr.Zero,IntPtr.Zero,ref patch,dc,ref origin,0,ref blend,2))throw new InvalidOperationException("透明图标绘制失败。");
                SelectObject(dc,old);old=IntPtr.Zero;
                solid=new SolidCorner(list,patchBitmap,Mask,badge);
            }catch{if(old!=IntPtr.Zero){SelectObject(dc,old);old=IntPtr.Zero;}Dispose();throw;}
            finally{if(old!=IntPtr.Zero)SelectObject(dc,old);if(dc!=IntPtr.Zero)DeleteDC(dc);if(bitmap!=IntPtr.Zero)DeleteObject(bitmap);Marshal.ReleaseComObject(item);}
        }
        internal bool Place(IntPtr list,IntPtr parent,Rectangle rect){
            if(rect==Bounds&&Desktop.IsWindowVisible(Handle)&&Desktop.IsWindowVisible(solid.Handle))return true;
            Point p=rect.Location;
            MapWindowPoints(list,parent,ref p,1);
            if(!SetWindowPos(Handle,IntPtr.Zero,p.X,p.Y,rect.Width,rect.Height,0x50)||
               !SetWindowPos(solid.Handle,IntPtr.Zero,rect.X,rect.Y,rect.Width,rect.Height,0x50))return false;
            Bounds=rect;return true;
        }
        public void Dispose(){
            if(solid!=null){solid.Dispose();solid=null;}
            if(Handle!=IntPtr.Zero)DestroyHandle();
            if(patchBitmap!=IntPtr.Zero){DeleteObject(patchBitmap);patchBitmap=IntPtr.Zero;}
            if(Mask!=IntPtr.Zero){DeleteObject(Mask);Mask=IntPtr.Zero;}
        }
    }

    readonly Dictionary<string,Corner> corners=new Dictionary<string,Corner>(StringComparer.OrdinalIgnoreCase);
    readonly object gate=new object();
    volatile bool enabled,finished;
    Thread worker;
    delegate void ShellEvent(IntPtr hook,uint kind,IntPtr hwnd,int objectId,int childId,uint thread,uint time);
    [DllImport("user32.dll")]static extern IntPtr SetWinEventHook(uint first,uint last,IntPtr module,ShellEvent callback,int process,uint thread,uint flags);
    [DllImport("user32.dll")]static extern bool UnhookWinEvent(IntPtr hook);
    IntPtr eventHook;
    int observedProcess;
    volatile bool dirty,recalibrate;
    ShellEvent observer;
    void Observe(IntPtr h){
        int shellPid;Desktop.GetWindowThreadProcessId(h,out shellPid);
        if(observedProcess==shellPid)return;
        if(eventHook!=IntPtr.Zero)UnhookWinEvent(eventHook);
        observedProcess=shellPid;
        if(observer==null)observer=(hook,kind,hwnd,objectId,child,thread,time)=>{
            if(hwnd==list&&(kind<=0x8004||kind==0x800b||kind==0x800c))dirty=true;
        };
        eventHook=shellPid==0?IntPtr.Zero:SetWinEventHook(0x8000,0x800c,IntPtr.Zero,observer,shellPid,0,2);
    }
    IntPtr list,baseRegion,desktopRoot;
    Size regionExtent;
    Rectangle[] holes=new Rectangle[0];
    Point screenOrigin,lastPixel;
    bool pixelOpen;
    static bool RestoreRegion(IntPtr h,IntPtr expected){
        if(expected==IntPtr.Zero||GetProp(h,Owner)!=expected)return true;
        if(SetWindowRgn(h,IntPtr.Zero,true)==0)return false;
        RemoveProp(h,Owner);return true;
    }
    static bool ClearStaleOwner(IntPtr h){
        IntPtr old=GetProp(h,Owner);
        if(old==IntPtr.Zero||old==new IntPtr(pid))return true;
        // Older builds could leave the list clipped after their rendering windows died.
        // A recycled PID belonging to a different program cannot own a Dock overlay.
        try{
            using(var other=Process.GetProcessById(old.ToInt32())){
                if(!other.HasExited&&(String.Equals(other.ProcessName,"Chino Docker design",StringComparison.OrdinalIgnoreCase)||
                   String.Equals(other.ProcessName,"LumaDock",StringComparison.OrdinalIgnoreCase)))return false;
            }
        }catch(ArgumentException){}catch(InvalidOperationException){}
        catch(System.ComponentModel.Win32Exception){return false;}
        bool restored=RestoreRegion(h,old);
        if(restored)RunLog.Event("shortcuts.orphan-restored");
        return restored;
    }
    internal static void Recover(int owner){
        for(int attempt=0;attempt<3;attempt++){
            var h=DesktopIcons.List();
            if(h!=IntPtr.Zero&&RestoreRegion(h,new IntPtr(owner)))return;
            Thread.Sleep(80);
        }
    }
    internal void Enable(bool on){
        enabled=on;
        if(worker!=null)return;
        if(!on){
            var h=DesktopIcons.List();if(h!=IntPtr.Zero)ClearStaleOwner(h);
            return;
        }
        worker=new Thread(Run){IsBackground=true,Name="Desktop shortcut icons"};
        worker.SetApartmentState(ApartmentState.STA);worker.Start();
    }
    // Only the STA that owns the corner HWNDs may destroy them. Acknowledge
    // suspension after those windows and Explorer's clipping region are gone.
    volatile TaskCompletionSource<bool> tabletPause;
    internal Task PauseForTablet(){
        var pause=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        tabletPause=pause;
        if(worker==null||!worker.IsAlive)pause.TrySetResult(true);
        return pause.Task;
    }
    internal void ResumeDesktop(){
        var pending=tabletPause;tabletPause=null;dirty=true;
        if(pending!=null)pending.TrySetResult(false);
    }
    internal void LayoutChanged(){dirty=true;}
    internal void DisplayChanged(){recalibrate=true;dirty=true;}
    internal void Pointer(int x,int y){
        if(!HasHoles)return;
        lock(gate){
            if(baseRegion==IntPtr.Zero)return;
            var p=new Point(x-screenOrigin.X,y-screenOrigin.Y);
            bool inside=(uint)p.X<(uint)regionExtent.Width&&(uint)p.Y<(uint)regionExtent.Height&&!PtInRegion(baseRegion,p.X,p.Y);
            if(inside)inside=GetAncestor(WindowFromPoint(new Point(x,y)),2)==desktopRoot;
            if(!inside&&!pixelOpen||inside&&pixelOpen&&p==lastPixel)return;
            InstallRegion(inside,p,false);
        }
    }
    void InstallRegion(bool cursor,Point p,bool paint){
        var rg=CreateRectRgn(0,0,0,0);
        if(rg==IntPtr.Zero)return;
        if(CombineRgn(rg,baseRegion,IntPtr.Zero,5)==0){DeleteObject(rg);return;}
        // Explorer keeps its native mouse target at the pointer, including on
        // the badge itself. No mouse messages are synthesized or forwarded.
        if(cursor){
            var pixel=CreateRectRgn(p.X,p.Y,p.X+1,p.Y+1);
            CombineRgn(rg,rg,pixel,2);DeleteObject(pixel);
        }
        if(SetWindowRgn(list,rg,paint)==0){DeleteObject(rg);return;}
        pixelOpen=cursor;lastPixel=p;
    }
    void Clear(){
        lock(gate){
            HasHoles=false;
            if(list!=IntPtr.Zero)RestoreRegion(list,new IntPtr(pid));
            if(baseRegion!=IntPtr.Zero){DeleteObject(baseRegion);baseRegion=IntPtr.Zero;}
            holes=new Rectangle[0];pixelOpen=false;list=IntPtr.Zero;
        }
        if(eventHook!=IntPtr.Zero)UnhookWinEvent(eventHook);eventHook=IntPtr.Zero;observedProcess=0;
        foreach(var c in corners.Values)c.Dispose();corners.Clear();
    }
    void Run(){
        try{try{SetThreadDpiAwarenessContext(new IntPtr(-4));}catch(EntryPointNotFoundException){}
            using(var timer=new Forms.Timer{Interval=130}){
                int next=0,earliest=0;
                timer.Tick+=(s,e)=>{
                    if(finished){Forms.Application.ExitThread();return;}
                    var pause=tabletPause;
                    if(!enabled||pause!=null){
                        if(list!=IntPtr.Zero||corners.Count!=0)Clear();
                        next=0;if(pause!=null)pause.TrySetResult(true);
                        return;
                    }
                    if(list!=IntPtr.Zero&&!Desktop.IsWindowVisible(list)){Clear();next=0;return;}
                    int now=Environment.TickCount;
                    if(next!=0&&unchecked(now-next)<0&&(!dirty||unchecked(now-earliest)<0))return;
                    dirty=false;
                    earliest=unchecked(now+350);
                    next=unchecked(now+(list==IntPtr.Zero?1500:30000));
                    try{Refresh();}catch(COMException){Clear();}catch(System.ComponentModel.Win32Exception){Clear();}
                    catch(InvalidOperationException){Clear();}catch(Microsoft.CSharp.RuntimeBinder.RuntimeBinderException){Clear();}
                };
                timer.Start();Forms.Application.Run();
            }
        }finally{Clear();var pause=tabletPause;if(pause!=null)pause.TrySetResult(true);}
    }
    // The shell's item position is not the bitmap's top left. The inset can
    // change on the same OS when an external display becomes primary. Compare
    // each real painting first, then use agreeing neighbours for icons with a
    // different thumbnail or too few opaque pixels to match independently.
    static Point? CommonOffset(IEnumerable<Point?> samples){
        var groups=samples.Where(p=>p.HasValue).GroupBy(p=>p.Value).OrderByDescending(g=>g.Count()).Take(2).ToArray();
        return groups.Length!=0&&groups[0].Count()>=2&&(groups.Length==1||groups[0].Count()>groups[1].Count())?
            (Point?)groups[0].Key:null;
    }
    static int DesktopIconSize(){
        object shell=null,windows=null,desktop=null,view=null;
        try{
            shell=Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application"));windows=((dynamic)shell).Windows();
            object location=0,empty=null;int hwnd;desktop=((dynamic)windows).FindWindowSW(ref location,ref empty,8,out hwnd,1);
            if(desktop==null)return 0;view=((dynamic)desktop).Document;return (int)((dynamic)view).IconSize;
        }finally{foreach(var v in new[]{view,desktop,windows,shell})if(v!=null&&Marshal.IsComObject(v))Marshal.ReleaseComObject(v);}
    }
    static bool CutNonSolidPixels(IntPtr region,IntPtr mask,Rectangle bounds,Rectangle area){
        IntPtr cut=CreateRectRgn(area.Left,area.Top,area.Right,area.Bottom),solid=CreateRectRgn(0,0,0,0);
        try{
            return cut!=IntPtr.Zero&&solid!=IntPtr.Zero&&CombineRgn(solid,mask,IntPtr.Zero,5)!=0&&
                OffsetRgn(solid,bounds.X,bounds.Y)!=0&&CombineRgn(cut,cut,solid,4)!=0&&CombineRgn(region,region,cut,4)!=0;
        }finally{if(cut!=IntPtr.Zero)DeleteObject(cut);if(solid!=IntPtr.Zero)DeleteObject(solid);}
    }
    void Refresh(){
        // The same desktop list and extent can survive a DPI/primary swap.
        // Discard its old measurements on the STA before sampling new pixels.
        if(recalibrate){recalibrate=false;Clear();}
        var h=DesktopIcons.List();
        if(h!=list||!Desktop.IsWindowVisible(h)){Clear();if(h==IntPtr.Zero||!Desktop.IsWindowVisible(h))return;}
        if(!ClearStaleOwner(h))return;
        var owner=GetProp(h,Owner);
        if(owner==IntPtr.Zero){
            var check=CreateRectRgn(0,0,0,0);int existing=GetWindowRgn(h,check);DeleteObject(check);
            if(existing!=0)return; // Another desktop utility owns this window's shape.
        }
        list=h;Observe(h);int logical=DesktopIconSize();if(logical<12||logical>512){Clear();return;}
        double dpi=Math.Max(96u,Desktop.WindowDpi(h))/96.0;
        int size=(int)Math.Round(logical*dpi),badge=(int)Math.Ceiling(size*.34),top=(int)Math.Round(3*dpi,MidpointRounding.AwayFromZero);
        var items=new Dictionary<string,Point>(StringComparer.OrdinalIgnoreCase);
        int hr=LayoutDesktop(delegate(IntPtr buf,int count,uint flags,Point spacing){
            for(int i=0;i<count;i++){var item=(Item)Marshal.PtrToStructure(IntPtr.Add(buf,i*Marshal.SizeOf(typeof(Item))),typeof(Item));
                string path=Marshal.PtrToStringUni(item.Name);if(path!=null&&(path.EndsWith(".lnk",StringComparison.OrdinalIgnoreCase)||path.EndsWith(".url",StringComparison.OrdinalIgnoreCase)))items[path]=item.Position;}
            return -1;
        });
        if(hr<0){Clear();return;}
        var parent=GetParent(h);bool changed=false;
        Desktop.Rect client;if(!GetClientRect(h,out client))return;
        var screen=Point.Empty;if(!ClientToScreen(h,ref screen))return;
        var extent=new Size(client.Right,client.Bottom);
        if(baseRegion!=IntPtr.Zero&&(screenOrigin!=screen||lastExtent!=extent||lastDpi!=dpi||lastSize!=size)){
            Clear();dirty=true;return;
        }
        foreach(var key in corners.Keys.ToArray())if(!items.ContainsKey(key)||corners[key].IconSize!=size||!corners[key].Valid){
            corners[key].Dispose();corners.Remove(key);changed=true;
        }
        int radius=(int)Math.Ceiling(8*dpi);
        // Capture only the list, once per group of new shortcuts. Keep client
        // coordinates for both negative virtual origins and asymmetric layouts.
        var groups=items.GroupBy(e=>Forms.Screen.FromPoint(new Point(e.Value.X+screen.X,e.Value.Y+screen.Y)).Bounds);
        foreach(var group in groups){
            var added=group.Where(entry=>!corners.ContainsKey(entry.Key)).ToArray();
            if(added.Length!=0){
                DesktopIconFrame frame=null;
                var bounds=Rectangle.FromLTRB(added.Min(e=>e.Value.X)-radius,added.Min(e=>e.Value.Y)+top-radius,
                    added.Max(e=>e.Value.X)+size+radius,added.Max(e=>e.Value.Y)+top+size+radius);
                bounds.Intersect(new Rectangle(Point.Empty,extent));
                try{frame=DesktopIconFrame.CaptureArea(h,bounds);}catch(ExternalException){}
                foreach(var entry in added){
                    var expected=entry.Value;expected.Y+=top;
                    try{corners.Add(entry.Key,new Corner(h,parent,entry.Key,size,badge,expected,frame,radius));}
                    catch(COMException){continue;}catch(InvalidOperationException){continue;}
                    changed=true;
                }
            }
            var valid=group.Where(entry=>corners.ContainsKey(entry.Key)).ToArray();
            var shared=CommonOffset(valid.Select(e=>corners[e.Key].ImageOffset));
            foreach(var entry in valid){
                var c=corners[entry.Key];
                var offset=c.ImageOffset??shared;
                if(!offset.HasValue){c.Dispose();corners.Remove(entry.Key);changed=true;continue;}
                var point=entry.Value;point.Offset(offset.Value.X,top+offset.Value.Y+size-badge);
                var rect=new Rectangle(point,new Size(badge,badge));
                if(rect!=c.Bounds)changed=true;
                if(!c.Place(h,parent,rect)){c.Dispose();corners.Remove(entry.Key);changed=true;}
            }
        }
        if(corners.Count==0){Clear();return;}
        if(!changed&&screenOrigin==screen&&lastExtent==extent&&baseRegion!=IntPtr.Zero)return;
        lastExtent=extent;lastDpi=dpi;lastSize=size;
        lock(gate){
            var rg=CreateRectRgn(0,0,extent.Width,extent.Height);
            // Explorer's overlay can extend beyond the icon bitmap after DPI
            // rounding. Keep that fringe transparent, outside the restored pixels.
            int fringe=(int)Math.Ceiling(3*dpi);
            var rectangles=new List<Rectangle>();
            foreach(var c in corners.Values){
                var b=c.Bounds;var r=Rectangle.FromLTRB(b.Left-fringe,b.Top,b.Right,b.Bottom+fringe);
                if(!CutNonSolidPixels(rg,c.Mask,b,r)){DeleteObject(rg);Clear();return;}
                rectangles.Add(r);
            }
            if(!SetProp(h,Owner,new IntPtr(pid))){DeleteObject(rg);return;}
            if(baseRegion!=IntPtr.Zero)DeleteObject(baseRegion);baseRegion=rg;holes=rectangles.ToArray();screenOrigin=screen;
            regionExtent=extent;desktopRoot=GetAncestor(h,2);
            var pointer=Forms.Cursor.Position;pointer.Offset(-screen.X,-screen.Y);
            InstallRegion(holes.Any(r=>r.Contains(pointer))&&!PtInRegion(rg,pointer.X,pointer.Y),pointer,true);HasHoles=true;
        }
    }
    Size lastExtent;
    double lastDpi;
    int lastSize;
    public void Dispose(){enabled=false;finished=true;if(worker!=null)worker.Join(550);}
}
