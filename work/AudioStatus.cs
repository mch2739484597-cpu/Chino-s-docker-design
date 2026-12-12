using System;
using System.Runtime.InteropServices;

// Core Audio operations are scoped to the selected render endpoint.
internal static partial class AudioStatus {
    [ComImport,Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class DeviceEnumerator {}
    [ComImport,Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDevices {
        void EnumAudioEndpoints(int flow,uint state,out IDeviceList devices);
        void GetDefaultAudioEndpoint(int flow,int role,out IDevice device);
    }
    [ComImport,Guid("D666063F-1587-4E43-81F1-B948E807363F"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDevice {void Activate(ref Guid iid,uint context,IntPtr options,[MarshalAs(UnmanagedType.IUnknown)]out object service);
        void OpenPropertyStore(uint access,out IProperties properties);
        void GetId([MarshalAs(UnmanagedType.LPWStr)]out string id);
    }
    [ComImport,Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDeviceList{void GetCount(out uint count);void Item(uint index,out IDevice device);}
    [StructLayout(LayoutKind.Sequential)]struct PropertyKey{public Guid Format;public uint Index;}
    [StructLayout(LayoutKind.Explicit,Size=24)]struct PropertyValue{[FieldOffset(0)]public ushort Type;[FieldOffset(8)]public IntPtr Text;[FieldOffset(8)]public uint Number;}
    [ComImport,Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IProperties{void GetCount(out uint count);void GetAt(uint index,out PropertyKey key);void GetValue(ref PropertyKey key,out PropertyValue value);}
    [DllImport("ole32.dll")]static extern int PropVariantClear(ref PropertyValue value);
    [ComImport,Guid("870AF99C-171D-4F9E-AF0D-E63DF40C2BC9")]class PolicyConfig{}
    [ComImport,Guid("F8679F50-850A-41CF-9C72-430F290290C8"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPolicy{
        void GetMixFormat();void GetDeviceFormat();void ResetDeviceFormat();void SetDeviceFormat();
        void GetProcessingPeriod();void SetProcessingPeriod();void GetShareMode();void SetShareMode();
        void GetPropertyValue();void SetPropertyValue();
        void SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)]string id,int role);
    }
    internal sealed class Output{public string Id,Name;public bool Current;public uint FormFactor=10;}
    // PKEY_AudioEndpoint_FormFactor, VT_UI4. An endpoint without the optional
    // property is still a usable output and gets a generic volume icon.
    static uint OutputForm(IProperties properties){
        var key=new PropertyKey{Format=new Guid("1da5d803-d492-4edd-8c23-e0c0ffee7f0e"),Index=0};
        try{
            PropertyValue value;properties.GetValue(ref key,out value);
            try{return value.Type==19?value.Number:10u;}
            finally{PropVariantClear(ref value);}
        }catch(COMException){return 10u;}
    }
    internal static System.Collections.Generic.List<Output> Outputs(){
        var result=new System.Collections.Generic.List<Output>();
        var devices=(IDevices)new DeviceEnumerator();IDeviceList list=null;IDevice current=null;
        try{
            string active=null;
            try{devices.GetDefaultAudioEndpoint(0,1,out current);current.GetId(out active);}catch(COMException){}
            devices.EnumAudioEndpoints(0,1,out list);uint count;list.GetCount(out count);
            for(uint i=0;i<count;i++){
                IDevice device=null;IProperties props=null;
                try{
                    list.Item(i,out device);string id;device.GetId(out id);device.OpenPropertyStore(0,out props);
                    var key=new PropertyKey{Format=new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"),Index=14};
                    PropertyValue value;props.GetValue(ref key,out value);
                    try{if(value.Type==31)result.Add(new Output{Id=id,Name=Marshal.PtrToStringUni(value.Text),Current=id==active,FormFactor=OutputForm(props)});}
                    finally{PropVariantClear(ref value);}
                }finally{if(props!=null)Marshal.ReleaseComObject(props);if(device!=null)Marshal.ReleaseComObject(device);}
            }
        }finally{if(current!=null)Marshal.ReleaseComObject(current);if(list!=null)Marshal.ReleaseComObject(list);Marshal.ReleaseComObject(devices);}
        return result;
    }
    internal static void Select(string id){
        var policy=(IPolicy)new PolicyConfig();try{policy.SetDefaultEndpoint(id,0);policy.SetDefaultEndpoint(id,1);}finally{Marshal.ReleaseComObject(policy);}
    }
    [ComImport,Guid("5CDF2C82-841E-4546-9722-0CF74078229A"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IVolume {
        void RegisterControlChangeNotify(IntPtr sink);
        void UnregisterControlChangeNotify(IntPtr sink);
        void GetChannelCount(out uint count);
        void SetMasterVolumeLevel(float value,IntPtr context);
        void SetMasterVolumeLevelScalar(float value,IntPtr context);
        void GetMasterVolumeLevel(out float value);
        void GetMasterVolumeLevelScalar(out float value);
        void SetChannelVolumeLevel(uint channel,float value,IntPtr context);
        void SetChannelVolumeLevelScalar(uint channel,float value,IntPtr context);
        void GetChannelVolumeLevel(uint channel,out float value);
        void GetChannelVolumeLevelScalar(uint channel,out float value);
        void SetMute([MarshalAs(UnmanagedType.Bool)]bool mute,IntPtr context);
        void GetMute([MarshalAs(UnmanagedType.Bool)]out bool mute);
    }
    static T WithVolume<T>(Func<IVolume,T> use){
        IDevices devices=null;IDevice device=null;IVolume volume=null;
        try{
            devices=(IDevices)new DeviceEnumerator();devices.GetDefaultAudioEndpoint(0,1,out device);
            object service;var iid=typeof(IVolume).GUID;device.Activate(ref iid,23,IntPtr.Zero,out service);volume=(IVolume)service;
            return use(volume);
        }
        finally{
            if(volume!=null)Marshal.ReleaseComObject(volume);
            if(device!=null)Marshal.ReleaseComObject(device);
            if(devices!=null)Marshal.ReleaseComObject(devices);
        }
    }
    static float lastAudible=.2f;
    internal static int ReadLevel(out bool muted){
        bool silent=false;
        int result=WithVolume(v=>{
            float level;v.GetMasterVolumeLevelScalar(out level);v.GetMute(out silent);
            if(level>=.005f)lastAudible=level;
            return (int)Math.Round(level*100);
        });muted=silent||result==0;return result;
    }
    internal static void SetLevel(double value){
        WithVolume(v=>{
            float previous;v.GetMasterVolumeLevelScalar(out previous);
            if(previous>=.005f)lastAudible=previous;
            float level=(float)(Math.Round(value)/100);
            v.SetMasterVolumeLevelScalar(level,IntPtr.Zero);v.SetMute(level==0,IntPtr.Zero);
            if(level>0)lastAudible=level;return true;
        });
    }
    internal static void ToggleMute(){
        WithVolume(v=>{
            bool muted;float level;v.GetMute(out muted);v.GetMasterVolumeLevelScalar(out level);
            if(level<.005f){v.SetMasterVolumeLevelScalar(lastAudible,IntPtr.Zero);v.SetMute(false,IntPtr.Zero);}
            else{lastAudible=level;v.SetMute(!muted,IntPtr.Zero);}
            return true;
        });
    }
    internal static string Glyph(){
        try{return WithVolume(v=>{bool muted;float level;v.GetMute(out muted);v.GetMasterVolumeLevelScalar(out level);if(muted||level<.005)return "\uE74F";return level<.34?"\uE993":level<.67?"\uE994":"\uE995";});}
        catch(COMException){return "\uE767";}
    }
}
