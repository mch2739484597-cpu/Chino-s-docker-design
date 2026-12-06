using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Interop;

// Observe digitizer reports without taking pointer messages away from the foreground app.
internal sealed class TabletTouchTaps : IDisposable {
    [StructLayout(LayoutKind.Sequential)] struct Registration {
        public ushort Page,Usage;public uint Flags;public IntPtr Window;
    }
    [StructLayout(LayoutKind.Explicit,Size=72)] struct ValueCap {
        [FieldOffset(2)] public byte ReportId;
        [FieldOffset(6)] public ushort Link;
        [FieldOffset(40)] public int Min;
        [FieldOffset(44)] public int Max;
    }
    [DllImport("user32.dll")] static extern bool RegisterRawInputDevices(Registration[] devices,uint count,uint size);
    [DllImport("user32.dll")] static extern uint GetRegisteredRawInputDevices([Out] Registration[] devices,ref uint count,uint size);
    [DllImport("user32.dll")] static extern uint GetRawInputData(IntPtr raw,uint command,[Out] byte[] bytes,ref uint size,uint header);
    [DllImport("user32.dll",EntryPoint="GetRawInputDeviceInfoW")] static extern uint DeviceInfo(IntPtr dev,uint command,[Out] byte[] bytes,ref uint size);
    [DllImport("user32.dll",EntryPoint="GetRawInputDeviceInfoW",CharSet=CharSet.Unicode)] static extern uint DeviceName(IntPtr dev,uint command,StringBuilder name,ref uint size);
    [DllImport("user32.dll")] static extern bool GetPointerDeviceRects(IntPtr device,out Desktop.Rect physical,out Desktop.Rect screen);
    [DllImport("hid.dll")] static extern int HidP_GetSpecificValueCaps(int type,ushort page,ushort link,ushort usage,[Out] ValueCap[] caps,ref ushort count,byte[] descriptor);
    [DllImport("hid.dll")] static extern int HidP_GetUsageValue(int type,ushort page,ushort link,ushort usage,out uint value,byte[] descriptor,byte[] report,uint length);
    [DllImport("hid.dll")] static extern int HidP_GetUsages(int type,ushort page,ushort link,[Out] ushort[] usages,ref uint count,byte[] descriptor,byte[] report,uint length);
    [DllImport("user32.dll")] static extern IntPtr WindowFromPhysicalPoint(Point p);
    [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr h,int flag);
    [DllImport("user32.dll")] static extern int GetMessageTime();
    [StructLayout(LayoutKind.Sequential)] struct PointerInfo {
        public uint Type,Id,Frame,Flags;
        public IntPtr Device,Target;
        public Point Pixel,Himetric,PixelRaw,HimetricRaw;
        public uint Time,History;public int Input;public uint Keys;
        public ulong PerformanceCount;public uint Button;
    }
    [DllImport("user32.dll")] static extern bool GetPointerInfo(uint id,out PointerInfo info);
    const int HidSuccess=0x110000;
    const ushort Digitizer=13,TipSwitch=0x42;
    readonly HwndSource source;
    readonly Action<IntPtr,Point> tapped;
    readonly Action newPress;
    readonly Dictionary<IntPtr,Device> devices=new Dictionary<IntPtr,Device>();
    readonly uint header=(uint)(8+2*IntPtr.Size);
    readonly Registration previous;
    byte[] packet=new byte[256];
    bool registered;
    sealed class Finger {
        internal ValueCap X,Y;
    }
    sealed class Device {
        internal byte[] Descriptor,Report;
        internal readonly List<Finger> Fingers=new List<Finger>();
        internal readonly ushort[] Buttons=new ushort[32];
        internal bool Down,Cancelled,ScreenPixels;
        internal Point Start,Last;
        internal IntPtr Root;
        internal int Time;
        internal uint Contact;
        internal ushort Link;
        internal int Slop;
        internal Desktop.Rect Screen;
        internal Desktop.Rect Sensor;
        internal int Mapping=-1;
        internal double StartX,StartY;
    }
    PointerInfo observed;
    internal TabletTouchTaps(Action newPress,Action<IntPtr,Point> tapped){
        this.newPress=newPress;this.tapped=tapped;
        source=new HwndSource(new HwndSourceParameters("Dock tablet touch input"){ParentWindow=new IntPtr(-3),WindowStyle=0});
        source.AddHook(Message);
        previous=TouchRegistration();
        registered=Register(0x2100,source.Handle); // INPUTSINK | DEVNOTIFY
        ComponentDispatcher.ThreadFilterMessage+=ObservePointer;
    }
    static Registration TouchRegistration(){
        uint n=0,size=(uint)Marshal.SizeOf(typeof(Registration));
        if(GetRegisteredRawInputDevices(null,ref n,size)==0&&n>0){
            var list=new Registration[n];
            if(GetRegisteredRawInputDevices(list,ref n,size)!=uint.MaxValue)
                foreach(var d in list)if(d.Page==Digitizer&&d.Usage==4)return d;
        }
        return new Registration();
    }
    static bool Register(uint flags,IntPtr window){
        return RegisterRawInputDevices(new[]{new Registration{Page=Digitizer,Usage=4,Flags=flags,Window=window}},
            1,(uint)Marshal.SizeOf(typeof(Registration)));
    }
    static ValueCap[] Axes(byte[] desc,ushort usage){
        var caps=new ValueCap[64];ushort count=(ushort)caps.Length;
        if(HidP_GetSpecificValueCaps(0,1,0,usage,caps,ref count,desc)!=HidSuccess)return new ValueCap[0];
        Array.Resize(ref caps,count);return caps;
    }
    static Device Describe(IntPtr handle){
        uint size=0;
        if(DeviceInfo(handle,0x20000005,null,ref size)!=0||size==0||size>1024*1024)return null;
        var d=new Device{Descriptor=new byte[size]};
        if(DeviceInfo(handle,0x20000005,d.Descriptor,ref size)==uint.MaxValue)return null;
        // Windows synthetic touchscreen reports already contain virtual-desktop pixels.
        var name=new StringBuilder(512);size=(uint)name.Capacity;
        d.ScreenPixels=DeviceName(handle,0x20000007,name,ref size)!=uint.MaxValue&&
            name.ToString().StartsWith(@"\\?\Microsoft HID RID\000D_0004\",StringComparison.OrdinalIgnoreCase);
        var ys=Axes(d.Descriptor,0x31);
        foreach(var x in Axes(d.Descriptor,0x30))foreach(var y in ys){
            if(x.ReportId==y.ReportId&&x.Link==y.Link&&x.Max>x.Min&&y.Max>y.Min)
                d.Fingers.Add(new Finger{X=x,Y=y});
        }
        return d.Fingers.Count>0?d:null;
    }
    IntPtr Message(IntPtr w,int msg,IntPtr wp,IntPtr lp,ref bool handled){
        if(msg==0xfe){if(wp.ToInt64()==2)devices.Remove(lp);return IntPtr.Zero;}
        if(msg!=0xff)return IntPtr.Zero;
        uint size=(uint)packet.Length;
        if(GetRawInputData(lp,0x10000003,packet,ref size,header)==uint.MaxValue){
            if(GetRawInputData(lp,0x10000003,null,ref size,header)!=0||size>1024*1024)return IntPtr.Zero;
            packet=new byte[size];
            if(GetRawInputData(lp,0x10000003,packet,ref size,header)==uint.MaxValue)return IntPtr.Zero;
        }
        if(size<header+8||BitConverter.ToUInt32(packet,0)!=2)return IntPtr.Zero;
        var handle=IntPtr.Size==8?new IntPtr(BitConverter.ToInt64(packet,8)):new IntPtr(BitConverter.ToInt32(packet,8));
        Device d;
        if(!devices.TryGetValue(handle,out d))devices[handle]=d=Describe(handle);
        if(d==null)return IntPtr.Zero;
        int offset=(int)header+8,length=BitConverter.ToInt32(packet,(int)header),count=BitConverter.ToInt32(packet,(int)header+4);
        if(length<=0||count<=0||count>(size-offset)/length)return IntPtr.Zero;
        if(d.Report==null||d.Report.Length!=length)d.Report=new byte[length];
        for(int i=0;i<count;i++,offset+=length){
            Buffer.BlockCopy(packet,offset,d.Report,0,length);
            Contact(handle,d);
        }
        return IntPtr.Zero;
    }
    static bool Value(Device d,ushort page,ushort link,ushort usage,out uint value){
        return HidP_GetUsageValue(0,page,link,usage,out value,d.Descriptor,d.Report,(uint)d.Report.Length)==HidSuccess;
    }
    // WM_POINTER on our own windows supplies Windows' calibrated physical pixel.
    // Use it to distinguish rotation, stretched mapping and centered aspect correction.
    void ObservePointer(ref MSG message,ref bool handled){
        if(message.message!=0x246)return; // WM_POINTERDOWN
        PointerInfo info;
        if(!GetPointerInfo((uint)(message.wParam.ToInt64()&0xffff),out info)||info.Type!=2)return;
        observed=info;
        Device d;
        if(devices.TryGetValue(info.Device,out d)&&d!=null&&d.Down)Calibrate(d,info);
    }
    static void Calibrate(Device d,PointerInfo sample){
        if(d.ScreenPixels||Math.Abs((long)unchecked((int)sample.Time-d.Time))>70)return;
        int best=-1;double error=double.MaxValue;
        for(int mode=0;mode<8;mode++){
            var p=Map(d.StartX,d.StartY,d.Sensor,d.Screen,mode);
            double dx=p.X-sample.PixelRaw.X,dy=p.Y-sample.PixelRaw.Y;
            double distance=dx*dx+dy*dy;
            if(distance<error){best=mode;error=distance;}
        }
        var current=Map(d.StartX,d.StartY,d.Sensor,d.Screen,d.Mapping);
        if(error<=64&&(Math.Abs(current.X-sample.PixelRaw.X)>12||Math.Abs(current.Y-sample.PixelRaw.Y)>12))d.Mapping=best;
    }
    internal static Point Map(double x,double y,Desktop.Rect sensor,Desktop.Rect screen,int mode){
        int width=screen.Right-screen.Left,height=screen.Bottom-screen.Top;
        double sw=sensor.Right-sensor.Left,sh=sensor.Bottom-sensor.Top;
        int rotation=mode<0?0:mode/2;
        if(rotation==1||rotation==3){double tmp=x;x=y;y=tmp;tmp=sw;sw=sh;sh=tmp;}
        if(rotation==1||rotation==2)x=1-x;
        if(rotation==2||rotation==3)y=1-y;
        if(mode%2!=0&&sw>0&&sh>0&&width>0&&height>0){
            double aspect=sw*height/(sh*width);
            if(aspect>1)y=.5+(y-.5)*aspect;
            else x=.5+(x-.5)/aspect;
        }
        return new Point(screen.Left+(int)Math.Round(Math.Max(0,Math.Min(1,x))*(width-1)),
            screen.Top+(int)Math.Round(Math.Max(0,Math.Min(1,y))*(height-1)));
    }
    static Point Position(Device d,Finger f,uint x,uint y){
        return d.ScreenPixels?new Point(unchecked((int)x),unchecked((int)y)):
            Map(((double)x-f.X.Min)/(f.X.Max-f.X.Min),((double)y-f.Y.Min)/(f.Y.Max-f.Y.Min),d.Sensor,d.Screen,d.Mapping);
    }
    static bool Moved(Device d,Point p){
        return Math.Abs((long)p.X-d.Start.X)>d.Slop||Math.Abs((long)p.Y-d.Start.Y)>d.Slop;
    }
    void Contact(IntPtr handle,Device d){
        int active=0;bool recognized=false;
        Point p=Point.Empty;uint id=0,contacts;ushort link=0;
        Point? lift=null;
        foreach(var f in d.Fingers){
            if(f.X.ReportId!=0&&f.X.ReportId!=d.Report[0])continue;
            uint n=(uint)d.Buttons.Length;
            if(HidP_GetUsages(0,Digitizer,f.X.Link,d.Buttons,ref n,d.Descriptor,d.Report,(uint)d.Report.Length)!=HidSuccess)continue;
            recognized=true;
            uint x,y,slot;
            bool hasId=Value(d,Digitizer,f.X.Link,0x51,out slot);
            if(Array.IndexOf(d.Buttons,TipSwitch,0,(int)n)<0){
                if(d.Down&&f.X.Link==d.Link&&(!hasId||slot==d.Contact)&&Value(d,1,f.X.Link,0x30,out x)&&Value(d,1,f.Y.Link,0x31,out y)&&(x!=0||y!=0))
                    lift=Position(d,f,x,y);
                continue;
            }
            active++;
            if(!d.Down&&!d.ScreenPixels){
                Desktop.Rect sensor,screen;
                if(!GetPointerDeviceRects(handle,out sensor,out screen))return;
                if(!screen.Equals(d.Screen)||!sensor.Equals(d.Sensor))d.Mapping=-1;
                d.Screen=screen;d.Sensor=sensor;
            }
            if(!Value(d,1,f.X.Link,0x30,out x)||!Value(d,1,f.Y.Link,0x31,out y)){d.Cancelled=true;return;}
            if(!d.Down){
                d.StartX=((double)x-f.X.Min)/(f.X.Max-f.X.Min);
                d.StartY=((double)y-f.Y.Min)/(f.Y.Max-f.Y.Min);
                d.Time=GetMessageTime();
                if(observed.Device==handle)Calibrate(d,observed);
            }
            id=slot;link=f.X.Link;p=Position(d,f,x,y);
        }
        if(!recognized)return;
        int now=GetMessageTime();
        if(active==0){
            if(!d.Down)return;
            d.Down=false;
            if(lift.HasValue){d.Last=lift.Value;if(Moved(d,d.Last))d.Cancelled=true;}
            var hit=WindowFromPhysicalPoint(d.Last);
            if(!d.Cancelled&&unchecked((uint)(now-d.Time))<=600&&d.Root!=IntPtr.Zero&&GetAncestor(hit,2)==d.Root)tapped(hit,d.Last);
            return;
        }
        if(!d.Down){
            newPress();d.Down=true;d.Cancelled=false;d.Start=p;d.Time=now;d.Contact=id;d.Link=link;
            d.Root=GetAncestor(WindowFromPhysicalPoint(p),2);
            d.Slop=Math.Max(8,(int)Math.Round(8*Math.Max(96u,Desktop.WindowDpi(d.Root))/96.0));
        }
        d.Last=p;
        if(active!=1||id!=d.Contact||(Value(d,Digitizer,0,0x54,out contacts)&&contacts>1)||
            Moved(d,p))d.Cancelled=true;
    }
    public void Dispose(){
        ComponentDispatcher.ThreadFilterMessage-=ObservePointer;
        if(registered&&TouchRegistration().Window==source.Handle){
            if(previous.Page!=0)Register(previous.Flags,previous.Window);
            else Register(1,IntPtr.Zero);
        }
        source.Dispose();
    }
}
