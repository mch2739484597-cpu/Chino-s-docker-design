using System;
using System.IO;
using System.Runtime.InteropServices;

internal static partial class AudioStatus {
    [ComImport,Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ISessionManager {
        void GetAudioSessionControl(); void GetSimpleAudioVolume();
        void GetSessionEnumerator(out ISessions sessions);
    }
    [ComImport,Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ISessions {
        void GetCount(out int count);
        void GetSession(int index,[MarshalAs(UnmanagedType.IUnknown)]out object session);
    }
    [ComImport,Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ISessionControl2 {
        void GetState(out int state);
        void GetDisplayName(); void SetDisplayName(); void GetIconPath(); void SetIconPath();
        void GetGroupingParam(); void SetGroupingParam(); void RegisterAudioSessionNotification();
        void UnregisterAudioSessionNotification(); void GetSessionIdentifier(); void GetSessionInstanceIdentifier();
        void GetProcessId(out int pid);
    }
    [ComImport,Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ISessionMeter { void GetPeakValue(out float peak); }

    internal static string MusicPlayerName(string source){
        if(String.IsNullOrWhiteSpace(source))return null;
        var file=Path.GetFileName(source).ToLowerInvariant();
        var id=file.EndsWith(".exe",StringComparison.Ordinal)?file.Substring(0,file.Length-4):file;
        switch(id){
            case "cloudmusic": case "cloudmusic_util": case "cloudmusicplayer":
            case "netease.cloudmusic": case "inflink-rs": case "inflinkrs": return "网易云音乐";
        }
        var name=Path.GetFileNameWithoutExtension(source).ToLowerInvariant();
        switch(name){
            case "qqmusic": case "qqmusicplayer": case "qqmusicexternal": return "QQ音乐";
        }
        // Packaged desktop apps report their registered ID instead of an exe name.
        if(source.IndexOf('!')>=0){
            if(source.IndexOf("cloudmusic",StringComparison.OrdinalIgnoreCase)>=0)return "网易云音乐";
            if(source.IndexOf("qqmusic",StringComparison.OrdinalIgnoreCase)>=0)return "QQ音乐";
        }
        return null;
    }
    internal sealed class MusicStream {
        internal string Player;
        internal float Peak;
    }
    static void InspectMusicEndpoint(IDevice device,ref MusicStream best){
        object service=null;ISessions sessions=null;
        try{
            var iid=typeof(ISessionManager).GUID;
            device.Activate(ref iid,23,IntPtr.Zero,out service);
            ((ISessionManager)service).GetSessionEnumerator(out sessions);
            int count;sessions.GetCount(out count);
            for(int i=0;i<count;i++){
                object item=null;
                try{
                    sessions.GetSession(i,out item);
                    var control=item as ISessionControl2;
                    if(control==null)continue;
                    int state,pid;control.GetState(out state);
                    if(state!=1)continue;
                    control.GetProcessId(out pid);
                    if(pid==0)continue;
                    string player=MusicPlayerName(WindowIdentity.Executable(IntPtr.Zero,pid));
                    if(player==null)continue;
                    float peak=0;
                    var meter=item as ISessionMeter;
                    try{if(meter!=null)meter.GetPeakValue(out peak);}catch(COMException){}
                    if(best==null||peak>best.Peak)best=new MusicStream{Player=player,Peak=peak};
                }catch(COMException){}catch(UnauthorizedAccessException){}finally{if(item!=null)Marshal.ReleaseComObject(item);}
            }
        }finally{
            if(sessions!=null)Marshal.ReleaseComObject(sessions);
            if(service!=null)Marshal.ReleaseComObject(service);
        }
    }
    internal static MusicStream PlayingMusicOutput(){
        IDevices devices=null;IDeviceList endpoints=null;MusicStream best=null;
        try{
            devices=(IDevices)new DeviceEnumerator();
            devices.EnumAudioEndpoints(0,1,out endpoints);
            uint count;endpoints.GetCount(out count);
            for(uint i=0;i<count;i++){
                IDevice device=null;
                try{endpoints.Item(i,out device);InspectMusicEndpoint(device,ref best);}
                catch(COMException){}catch(UnauthorizedAccessException){}finally{if(device!=null)Marshal.ReleaseComObject(device);}
            }
        }catch(COMException){}catch(UnauthorizedAccessException){}finally{
            if(endpoints!=null)Marshal.ReleaseComObject(endpoints);
            if(devices!=null)Marshal.ReleaseComObject(devices);
        }
        return best;
    }
}
