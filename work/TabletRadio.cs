using System;
using System.Runtime.InteropServices;

internal static class TabletRadio {
    [ComImport,Guid("DB3AFBFB-08E6-46C6-AA70-BF9A34C30AB7"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IRadioManager {
        void IsRMSupported(out int supported);
        void GetUIRadioInstances(out IntPtr instances);
        void GetSystemRadioState(out int radiosOn,out int hardware,out int reason);
        void SetSystemRadioState(int radiosOn);
    }
    internal static bool ToggleFlight(){
        var type=Type.GetTypeFromCLSID(new Guid("581333F6-28DB-41BE-BC7A-FF201F12F3F6"),true);
        var radio=(IRadioManager)Activator.CreateInstance(type);
        try{
            int enabled,hardware,reason;
            radio.GetSystemRadioState(out enabled,out hardware,out reason);
            radio.SetSystemRadioState(enabled==0?1:0);
            radio.GetSystemRadioState(out enabled,out hardware,out reason);
            return enabled==0;
        }finally{Marshal.ReleaseComObject(radio);}
    }
}
