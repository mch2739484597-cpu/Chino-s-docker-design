using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;
using Windows.Devices.Radios;

internal sealed class BluetoothStatus {
    internal Radio Switch;
    internal bool CanSwitch;
    internal bool? Enabled;
    internal string[] Connected=new string[0], Paired=new string[0];
    internal bool ConnectionsKnown, PairingsKnown;

    static async Task<string[]> Names(bool lowEnergy,bool connected){
        try{
            string selector;
            if(connected){
                selector=lowEnergy?BluetoothLEDevice.GetDeviceSelectorFromConnectionStatus(BluetoothConnectionStatus.Connected)
                    :BluetoothDevice.GetDeviceSelectorFromConnectionStatus(BluetoothConnectionStatus.Connected);
            }else{
                selector=lowEnergy?BluetoothLEDevice.GetDeviceSelectorFromPairingState(true)
                    :BluetoothDevice.GetDeviceSelectorFromPairingState(true);
            }
            var devices=await Desktop.Result<DeviceInformationCollection>(
                DeviceInformation.FindAllAsync(selector,new string[0],DeviceInformationKind.AssociationEndpoint));
            return devices.Select(d=>String.IsNullOrWhiteSpace(d.Name)?"未命名设备":d.Name).ToArray();
        }catch(Exception){return null;}
    }
    static string[] MergeNames(string[][] lists){
        return lists.Where(names=>names!=null).SelectMany(names=>names)
            .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(name=>name,StringComparer.OrdinalIgnoreCase).ToArray();
    }
    internal static async Task<BluetoothStatus> Read(bool includePaired){
        var state=new BluetoothStatus();
        try{
            var radios=await Desktop.Result<IReadOnlyList<Radio>>(Radio.GetRadiosAsync());
            var adapters=radios.Where(r=>r.Kind==RadioKind.Bluetooth).ToArray();
            state.Switch=adapters.FirstOrDefault(r=>r.State==RadioState.On)??adapters.FirstOrDefault(r=>r.State==RadioState.Off)??adapters.FirstOrDefault();
            if(state.Switch!=null){
                var power=state.Switch.State;
                state.CanSwitch=power==RadioState.On||power==RadioState.Off;
                if(power==RadioState.On)state.Enabled=true;
                else if(adapters.All(r=>r.State==RadioState.Off||r.State==RadioState.Disabled))state.Enabled=false;
            }
        }catch(Exception){/* Connected endpoints are still useful if the radio API is unavailable. */}

        var paired=includePaired?Task.WhenAll(Names(false,false),Names(true,false)):null;
        if(state.Enabled!=false){
            var connected=await Task.WhenAll(Names(false,true),Names(true,true));
            state.Connected=MergeNames(connected);
            state.ConnectionsKnown=connected.All(names=>names!=null);
            if(state.Connected.Length>0)state.Enabled=true;
        }else state.ConnectionsKnown=true;
        if(paired!=null){
            var names=await paired;
            state.Paired=MergeNames(names).Except(state.Connected,StringComparer.OrdinalIgnoreCase).ToArray();
            state.PairingsKnown=names.All(group=>group!=null);
        }
        return state;
    }
}
