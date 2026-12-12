using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Threading;

// Only the audio worker calls Core Audio. Windows' callbacks never wait for a
// lock, touch WPF, query an endpoint or unregister themselves.
[ComVisible(true),Guid("657804FA-D6AD-4496-8A60-352752AF4F89"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IChinoEndpointVolumeCallback {
    [PreserveSig] int OnNotify(IntPtr data);
}
[ComVisible(true),Guid("7991EEC9-7E89-4D85-8390-6C703CEC60C0"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IChinoDeviceCallback {
    [PreserveSig] int OnDeviceStateChanged(IntPtr id,uint state);
    [PreserveSig] int OnDeviceAdded(IntPtr id);
    [PreserveSig] int OnDeviceRemoved(IntPtr id);
    [PreserveSig] int OnDefaultDeviceChanged(int flow,int role,IntPtr id);
    [PreserveSig] int OnPropertyValueChanged(IntPtr id,ChinoAudioProperty key);
}
[ComVisible(true),StructLayout(LayoutKind.Sequential)]
public struct ChinoAudioProperty { public Guid Format;public uint Id; }

internal static partial class AudioStatus {
    [ComImport,Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IEndpointDevices {
        void EnumAudioEndpoints(int flow,uint state,out IDeviceList devices);
        void GetDefaultAudioEndpoint(int flow,int role,out IDevice device);
        void GetDevice([MarshalAs(UnmanagedType.LPWStr)]string id,out IDevice device);
        void RegisterEndpointNotificationCallback(IntPtr sink);
        void UnregisterEndpointNotificationCallback(IntPtr sink);
    }
    [ComVisible(true),ClassInterface(ClassInterfaceType.None)]
    sealed class VolumeEvents : IChinoEndpointVolumeCallback,IChinoDeviceCallback {
        public int OnNotify(IntPtr data){VolumeFeed.Wake.Set();return 0;}
        public int OnDefaultDeviceChanged(int flow,int role,IntPtr id){
            if(flow==0&&role==1){
                Interlocked.Exchange(ref VolumeFeed.Reconnect,1);
                VolumeFeed.Wake.Set();
            }
            return 0;
        }
        public int OnDeviceStateChanged(IntPtr id,uint state){return 0;}
        public int OnDeviceAdded(IntPtr id){return 0;}
        public int OnDeviceRemoved(IntPtr id){return 0;}
        public int OnPropertyValueChanged(IntPtr id,ChinoAudioProperty key){return 0;}
    }

    // A single endpoint serves the island, its control panel and hardware keys.
    // An inactive listener does not keep the worker or endpoint alive.
    internal sealed class VolumeFeed : IDisposable {
        internal static readonly AutoResetEvent Wake=new AutoResetEvent(false);
        internal static int Reconnect;
        static readonly object gate=new object();
        static readonly List<VolumeFeed> listeners=new List<VolumeFeed>();
        static readonly List<int> commands=new List<int>();
        static VolumeFeed keyTarget;
        static bool running;
        const int Mute=0xad,Down=0xae,Up=0xaf;
        readonly Dispatcher ui=Dispatcher.CurrentDispatcher;
        readonly Action<int,bool,bool> deliver;
        volatile bool disposed;
        int last=-1;
        int pending=-1;
        int scheduled;
        internal VolumeFeed(Action<int,bool,bool> deliver,bool keysOnly=false){
            this.deliver=deliver;
            if(!keysOnly)lock(gate){listeners.Add(this);Signal();}
        }
        public void Dispose(){
            disposed=true;
            lock(gate){if(listeners.Remove(this))Wake.Set();}
        }
        // The hook enqueues only the command. No call into the UI thread or audio driver.
        internal void Send(int command){
            if(disposed){if(command>=Mute)DesktopIcons.NativeVolumeKey(command);return;}
            lock(gate){
                Signal();
                if(command>=Mute)keyTarget=this;
                commands.Add(command);
            }
        }
        static void Signal(){
            if(!running){
                var thread=new Thread(Pump){IsBackground=true,Name="Chino Core Audio"};
                thread.SetApartmentState(ApartmentState.MTA);
                thread.Start();running=true;
            }
            Wake.Set();
        }
        // One outstanding render per surface, with replacement rather than a
        // queue of old knob positions. The first passive sample is silent.
        void Offer(int value,bool muted,bool commanded){
            if(disposed)return;
            int state=value<0?255:value|(muted?128:0);
            if(!commanded&&state==last)return;
            bool announce=value>=0&&(commanded||last>=0&&last!=255);
            last=state;
            Interlocked.Exchange(ref pending,state|(announce?256:0));
            if(Interlocked.Exchange(ref scheduled,1)!=0)return;
            if(!ui.HasShutdownStarted)ui.BeginInvoke(DispatcherPriority.Render,new Action(()=>{
                Interlocked.Exchange(ref scheduled,0);
                int item=Interlocked.Exchange(ref pending,-1);
                if(!disposed&&item>=0)deliver(item==255?-1:item&127,(item&128)!=0,(item&256)!=0);
            }));
        }
        static void Pump(){
            Endpoint endpoint=null;
            try{
                while(true){
                    int[] batch;
                    VolumeFeed[] clients;
                    VolumeFeed target;
                    lock(gate){
                        if(listeners.Count==0&&commands.Count==0){running=false;return;}
                        clients=listeners.ToArray();batch=commands.ToArray();commands.Clear();
                        target=keyTarget;keyTarget=null;
                    }
                    int level=-1;
                    bool muted=false,committed=false;
                    try{
                        bool reconnect=Interlocked.Exchange(ref Reconnect,0)!=0;
                        if(endpoint==null||reconnect){
                            if(endpoint!=null)endpoint.Dispose();
                            endpoint=new Endpoint();
                            endpoint.Connect();
                        }
                        level=endpoint.Apply(batch,out muted,ref committed);
                    }catch(Exception){
                        if(endpoint!=null){endpoint.Dispose();endpoint=null;}
                        if(!committed)foreach(int key in batch)if(key>=Mute)DesktopIcons.NativeVolumeKey(key);
                    }
                    if(Volatile.Read(ref Reconnect)==0){
                        foreach(var client in clients)client.Offer(level,muted,batch.Length!=0);
                        if(target!=null&&level>=0)target.Offer(level,muted,true);
                    }
                    int delay=endpoint==null?1000:!endpoint.Subscribed?100:endpoint.TracksDevices?4000:650;
                    if(!Wake.WaitOne(clients.Length==0?650:delay)&&endpoint!=null&&!endpoint.TracksDevices)
                        Interlocked.Exchange(ref Reconnect,1);
                }
            }finally{if(endpoint!=null)endpoint.Dispose();}
        }
        sealed class Endpoint : IDisposable {
            readonly VolumeEvents sink=new VolumeEvents();
            IEndpointDevices devices;
            IVolume volume;
            IntPtr deviceSink,levelSink;
            internal bool Subscribed {get{return levelSink!=IntPtr.Zero;}}
            internal bool TracksDevices {get{return deviceSink!=IntPtr.Zero;}}
            internal void Connect(){
                devices=(IEndpointDevices)new DeviceEnumerator();
                try{
                    deviceSink=Marshal.GetComInterfaceForObject(sink,typeof(IChinoDeviceCallback));
                    devices.RegisterEndpointNotificationCallback(deviceSink);
                }catch(Exception){Free(ref deviceSink);}
                IDevice device;
                devices.GetDefaultAudioEndpoint(0,1,out device);
                try{
                    object service;var iid=typeof(IVolume).GUID;
                    device.Activate(ref iid,23,IntPtr.Zero,out service);volume=(IVolume)service;
                }finally{Marshal.ReleaseComObject(device);}
                try{
                    levelSink=Marshal.GetComInterfaceForObject(sink,typeof(IChinoEndpointVolumeCallback));
                    volume.RegisterControlChangeNotify(levelSink);
                }catch(Exception){Free(ref levelSink);}
            }
            internal int Apply(int[] batch,out bool muted,ref bool committed){
                float value;volume.GetMasterVolumeLevelScalar(out value);volume.GetMute(out muted);
                var original=value;bool wasMuted=muted;
                if(value>=.005f)lastAudible=value;
                // Fold the pending burst in order, preserving reversals at 0/100
                // and mute toggles. Only its final level goes to the driver.
                foreach(int command in batch){
                    if(command==Mute)muted=!muted;
                    else if(command==Down||command==Up){
                        value=Math.Min(1f,Math.Max(0f,value+(command==Up?.02f:-.02f)));
                        muted=false;
                    }else if(command<0){
                        if(value<.005f){value=lastAudible;muted=false;}else muted=!muted;
                    }else{
                        value=command/100f;muted=command==0;
                    }
                    if(value>=.005f)lastAudible=value;
                }
                if(original!=value){volume.SetMasterVolumeLevelScalar(value,IntPtr.Zero);committed=true;}
                if(wasMuted!=muted){volume.SetMute(muted,IntPtr.Zero);committed=true;}
                if(committed){volume.GetMasterVolumeLevelScalar(out value);volume.GetMute(out muted);}
                int level=(int)Math.Round(value*100);
                muted|=level==0;
                return level;
            }
            static void Free(ref IntPtr ptr){
                if(ptr!=IntPtr.Zero){Marshal.Release(ptr);ptr=IntPtr.Zero;}
            }
            public void Dispose(){
                if(Subscribed)try{volume.UnregisterControlChangeNotify(levelSink);}catch(Exception){}
                if(TracksDevices)try{devices.UnregisterEndpointNotificationCallback(deviceSink);}catch(Exception){}
                Free(ref levelSink);Free(ref deviceSink);
                if(volume!=null)try{Marshal.ReleaseComObject(volume);}catch(InvalidComObjectException){}
                if(devices!=null)try{Marshal.ReleaseComObject(devices);}catch(InvalidComObjectException){}
                volume=null;devices=null;
            }
        }
    }
}
