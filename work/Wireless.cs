using System;
using System.Linq;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.ComponentModel;
using System.Text;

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
    [DllImport("wlanapi.dll")]static extern uint WlanGetAvailableNetworkList(IntPtr client,ref Guid id,uint flags,IntPtr reserved,out IntPtr list);
    [DllImport("wlanapi.dll")]static extern uint WlanGetProfileList(IntPtr client,ref Guid id,IntPtr reserved,out IntPtr list);
    [DllImport("wlanapi.dll")]static extern uint WlanConnect(IntPtr client,ref Guid id,ref Connection connection,IntPtr reserved);
    [DllImport("wlanapi.dll")]static extern void WlanFreeMemory(IntPtr p);
    static IntPtr Open(){IntPtr h;uint version;Check(WlanOpenHandle(2,IntPtr.Zero,out version,out h));return h;}
    static void Check(uint error){if(error!=0)throw new Win32Exception((int)error);}
    static List<T> Rows<T>(IntPtr p) where T:struct{
        var result=new List<T>();try{
            int n=Marshal.ReadInt32(p),size=Marshal.SizeOf(typeof(T));
            for(int i=0;i<n;i++)result.Add((T)Marshal.PtrToStructure(IntPtr.Add(p,8+i*size),typeof(T)));
        }finally{WlanFreeMemory(p);}return result;
    }
    internal sealed class Choice{public Guid Adapter;public string Name,Profile;public bool Connected,KnownOnly;public uint Signal;}
    internal static List<Choice> Choices(){
        var result=new List<Choice>();var client=Open();
        try{
            IntPtr list;Check(WlanEnumInterfaces(client,IntPtr.Zero,out list));
            foreach(var adapter in Rows<Adapter>(list)){
                Guid id=adapter.Id;uint error=WlanGetAvailableNetworkList(client,ref id,0,IntPtr.Zero,out list);
                if(error==0){
                    foreach(var n in Rows<Network>(list)){
                        if(n.Length==0||n.Length>32)continue;
                        result.Add(new Choice{Adapter=id,Name=Encoding.UTF8.GetString(n.Ssid,0,(int)n.Length),Profile=n.Profile,Connected=(n.Flags&1)!=0,Signal=n.Signal});
                    }
                }else{
                    Check(WlanGetProfileList(client,ref id,IntPtr.Zero,out list));
                    foreach(var p in Rows<Profile>(list))result.Add(new Choice{Adapter=id,Name=p.Name,Profile=p.Name,KnownOnly=true});
                }
            }
        }finally{WlanCloseHandle(client,IntPtr.Zero);}
        return result.OrderByDescending(n=>n.Connected).ThenByDescending(n=>n.Signal).GroupBy(n=>n.Name).Select(g=>g.First()).ToList();
    }
    internal static void Connect(Choice choice){
        var client=Open();try{
            var p=new Connection{Mode=0,Profile=choice.Profile,Type=3};
            var id=choice.Adapter;Check(WlanConnect(client,ref id,ref p,IntPtr.Zero));
        }finally{WlanCloseHandle(client,IntPtr.Zero);}
    }
}
