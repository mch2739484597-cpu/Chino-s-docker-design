using System;
using System.Linq;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.ComponentModel;
using System.Text;
using Windows.Networking.Connectivity;

// Use WLAN AutoConfig's profile names. Windows retains all credentials.
internal static class Wireless {
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]struct Adapter{
        public Guid Id;[MarshalAs(UnmanagedType.ByValTStr,SizeConst=256)]public string Description;public uint State;
    }
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]struct Profile{
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=256)]public string Name;public uint Flags;
    }
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]struct Network{
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=256)]public string Profile;
        public uint Length;[MarshalAs(UnmanagedType.ByValArray,SizeConst=32)]public byte[] Ssid;
        public int Type;public uint BssCount;public int Connectable;public uint Reason,PhyCount;
        [MarshalAs(UnmanagedType.ByValArray,SizeConst=8)]public uint[] Phys;
        public int MorePhy;public uint Signal;public int Secure;public uint Auth,Cipher,Flags,Reserved;
    }
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]struct Connection{
        public int Mode;[MarshalAs(UnmanagedType.LPWStr)]public string Profile;public IntPtr Ssid,Bssids;public int Type;public uint Flags;
    }
    [DllImport("wlanapi.dll")]static extern uint WlanOpenHandle(uint version,IntPtr reserved,out uint negotiated,out IntPtr client);
    [DllImport("wlanapi.dll")]static extern uint WlanCloseHandle(IntPtr client,IntPtr reserved);
    [DllImport("wlanapi.dll")]static extern uint WlanEnumInterfaces(IntPtr client,IntPtr reserved,out IntPtr list);
    [DllImport("wlanapi.dll")]static extern uint WlanQueryInterface(IntPtr client,ref Guid id,int opcode,IntPtr reserved,out uint size,out IntPtr data,IntPtr valueType);
    [DllImport("wlanapi.dll")]static extern uint WlanGetAvailableNetworkList(IntPtr client,ref Guid id,uint flags,IntPtr reserved,out IntPtr list);
    [DllImport("wlanapi.dll")]static extern uint WlanGetProfileList(IntPtr client,ref Guid id,IntPtr reserved,out IntPtr list);
    [DllImport("wlanapi.dll")]static extern uint WlanConnect(IntPtr client,ref Guid id,ref Connection connection,IntPtr reserved);
    [DllImport("wlanapi.dll")]static extern uint WlanDisconnect(IntPtr client,ref Guid id,IntPtr reserved);
    [DllImport("wlanapi.dll")]static extern void WlanFreeMemory(IntPtr p);
    static IntPtr Open(){IntPtr h;uint version;Check(WlanOpenHandle(2,IntPtr.Zero,out version,out h));return h;}
    static void Check(uint error){if(error!=0)throw new Win32Exception((int)error);}
    static List<T> Rows<T>(IntPtr p) where T:struct{
        var result=new List<T>();try{
            int n=Marshal.ReadInt32(p),size=Marshal.SizeOf(typeof(T));
            for(int i=0;i<n;i++)result.Add((T)Marshal.PtrToStructure(IntPtr.Add(p,8+i*size),typeof(T)));
        }finally{WlanFreeMemory(p);}return result;
    }
    internal sealed class Choice{public Guid Adapter;public string Name,Profile;public bool Connected,KnownOnly;public uint Signal;public bool? Secure;}
    internal sealed class Status{
        internal bool? Enabled;
        internal Guid Adapter;
        internal string Ssid,Profile;
        internal NetworkConnectivityLevel Level;
        internal string TileName {get{return Level==NetworkConnectivityLevel.InternetAccess?Ssid:null;}}
    }
    static bool? ReadRadio(){
        var client=Open();
        try{
            IntPtr list;
            Check(WlanEnumInterfaces(client,IntPtr.Zero,out list));
            var adapters=Rows<Adapter>(list);
            bool allOff=adapters.Count>0;
            foreach(var adapter in adapters){
                if(adapter.State==1 || adapter.State==2)return true; // connected or ad hoc network formed
                Guid id=adapter.Id;
                uint size;
                IntPtr data;
                const int radioStateOpcode=4;
                if(WlanQueryInterface(client,ref id,radioStateOpcode,IntPtr.Zero,out size,out data,IntPtr.Zero)!=0){allOff=false;continue;}
                try{
                    // WLAN_RADIO_STATE contains a count and (PHY index, software state, hardware state) triples.
                    int count=size>=4?Marshal.ReadInt32(data):0;
                    if(count<1 || count>64 || size<4+12*count){allOff=false;continue;}
                    for(int i=0;i<count;i++){
                        int software=Marshal.ReadInt32(data,8+12*i),hardware=Marshal.ReadInt32(data,12+12*i);
                        if(software==1 && hardware==1)return true;
                        if(software!=2 && hardware!=2)allOff=false;
                    }
                }finally{WlanFreeMemory(data);}
            }
            return allOff?false:(bool?)null;
        }finally{WlanCloseHandle(client,IntPtr.Zero);}
    }
    static void ReadProfile(Status state,ConnectionProfile profile){
        try{
            if(profile==null || !profile.IsWlanConnectionProfile)return;
            var level=profile.GetNetworkConnectivityLevel();
            if(level==NetworkConnectivityLevel.None || (int)level<(int)state.Level ||
                (level==state.Level && !String.IsNullOrEmpty(state.Ssid)))return;
            state.Enabled=true;state.Level=level;state.Ssid=null;state.Profile=null;state.Adapter=Guid.Empty;
            state.Ssid=profile.WlanConnectionProfileDetails.GetConnectedSsid();
            state.Adapter=profile.NetworkAdapter.NetworkAdapterId;
            state.Profile=profile.ProfileName;
        }catch(Exception){/* The adapter or its profile can disappear while switching networks. */}
    }
    internal static Status Current(){
        var state=new Status();
        try{state.Enabled=ReadRadio();}catch(Win32Exception){}catch(DllNotFoundException){}
        if(state.Enabled==false)return state;
        try{
            ReadProfile(state,NetworkInformation.GetInternetConnectionProfile());
            if(String.IsNullOrEmpty(state.TileName))
                foreach(var profile in NetworkInformation.GetConnectionProfiles())ReadProfile(state,profile);
        }catch(Exception){/* Keep the radio state when connection profiles are unavailable. */}
        return state;
    }
    internal static List<Choice> Choices(){
        var result=new List<Choice>();IntPtr client=IntPtr.Zero;
        Win32Exception listError=null;
        try{
            client=Open();
            IntPtr list;Check(WlanEnumInterfaces(client,IntPtr.Zero,out list));
            foreach(var adapter in Rows<Adapter>(list)){
                Guid id=adapter.Id;uint error=WlanGetAvailableNetworkList(client,ref id,0,IntPtr.Zero,out list);
                if(error==0){
                    foreach(var n in Rows<Network>(list)){
                        if(n.Length==0||n.Length>32)continue;
                        result.Add(new Choice{Adapter=id,Name=Encoding.UTF8.GetString(n.Ssid,0,(int)n.Length),Profile=n.Profile,Connected=(n.Flags&1)!=0,Signal=n.Signal,Secure=n.Secure!=0});
                    }
                }else{
                    uint profileError=WlanGetProfileList(client,ref id,IntPtr.Zero,out list);
                    if(profileError!=0){listError=new Win32Exception((int)profileError);continue;}
                    foreach(var p in Rows<Profile>(list))result.Add(new Choice{Adapter=id,Name=p.Name,Profile=p.Name,KnownOnly=true});
                }
            }
        }catch(Win32Exception error){listError=error;}
        finally{if(client!=IntPtr.Zero)WlanCloseHandle(client,IntPtr.Zero);}
        // Windows may allow reading the connected SSID while only returning saved profiles for the list.
        if(!result.Any(n=>n.Connected)){
            var current=Current();
            if(!String.IsNullOrWhiteSpace(current.Ssid)){
                result.RemoveAll(n=>n.Adapter==current.Adapter && n.KnownOnly && n.Profile==current.Profile);
                result.Add(new Choice{Adapter=current.Adapter,Name=current.Ssid,Profile=current.Profile,Connected=true});
            }
        }
        if(result.Count==0 && listError!=null)throw listError;
        return result.OrderByDescending(n=>n.Connected).ThenByDescending(n=>n.Signal).GroupBy(n=>n.Name).Select(g=>g.First()).ToList();
    }
    internal static void Connect(Choice choice){
        var client=Open();try{
            var p=new Connection{Mode=0,Profile=choice.Profile,Type=3};
            var id=choice.Adapter;Check(WlanConnect(client,ref id,ref p,IntPtr.Zero));
        }finally{WlanCloseHandle(client,IntPtr.Zero);}
    }
    internal static void Disconnect(Choice choice){
        // Disconnect acts on an adapter. Recheck the selected network first in
        // case Windows roamed while the user was looking at the previous list.
        if(!choice.Connected||choice.Adapter==Guid.Empty||!Choices().Any(n=>n.Connected&&
            n.Adapter==choice.Adapter&&n.Name==choice.Name))throw new InvalidOperationException();
        var id=choice.Adapter;var client=Open();
        try{Check(WlanDisconnect(client,ref id,IntPtr.Zero));}
        finally{WlanCloseHandle(client,IntPtr.Zero);}
    }
}
