using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;
using Forms=System.Windows.Forms;

internal sealed partial class IslandSignals {
    AudioStatus.VolumeFeed volumeFeed;
    void CheckVolume(){
        if(!enabled("volume")){
            if(volumeFeed!=null){volumeFeed.Dispose();volumeFeed=null;clear("volume");}
            return;
        }
        if(volumeFeed==null)volumeFeed=new AudioStatus.VolumeFeed((level,muted,announce)=>{
            if(disposed||!enabled("volume"))return;
            if(level<0){clear("volume");return;}
            if(announce)publish(VolumeNotice(level,muted));
        });
    }
    static Sample ReadVolume(){
        bool muted;int volume=AudioStatus.ReadLevel(out muted);
        if(volume<0||volume>100)return null;
        return new Sample(volume+":"+muted,VolumeNotice(volume,muted));
    }
    static IslandActivity VolumeNotice(int volume,bool muted){
        string glyph=muted?"\uE74F":volume<34?"\uE993":volume<67?"\uE994":"\uE995";
        var a=Notice("volume","系统音量",muted?"当前输出设备已静音":"当前输出设备   ·   "+volume+"%",muted?"静音":volume+"%",glyph,muted?"#FF9F0A":"#64D2FF");
        a.Progress=muted?0:volume/100.0;a.Seconds=2;
        Settings(a,"sound");
        return a;
    }
    static Sample ReadPower(){
        var state=Forms.SystemInformation.PowerStatus;
        var line=state.PowerLineStatus;
        var charge=state.BatteryChargeStatus;
        if(line==Forms.PowerLineStatus.Unknown||charge==Forms.BatteryChargeStatus.Unknown||
            (charge&Forms.BatteryChargeStatus.NoSystemBattery)!=0)return null;
        int percent=(int)Math.Round(state.BatteryLifePercent*100);
        if(percent<0||percent>100)return null;
        bool ac=line==Forms.PowerLineStatus.Online;
        // Ordinary one-percent changes shouldn't keep interrupting music.
        int band=ac?(percent==100?100:0):percent<=5?5:percent<=10?10:percent<=20?20:0;
        string title=ac?(band==100?"电池已充满":"已接入电源"):band==0?"使用电池供电":"电量偏低";
        string glyph=percent==100?"\uE83F":ac&&percent>=90?"\uE83E":
            ((char)((ac?0xE85A:0xE850)+percent/10)).ToString();
        var a=Notice("power",title,(ac?"接入电源":"电池供电")+"   ·   "+percent+"%",percent+"%",glyph,
            ac?"#30D158":band>0?"#FF453A":"#FFD60A");
        a.Progress=percent/100.0;
        Settings(a,"powersleep");
        return new Sample(line+":"+band,a);
    }

    // A WMI event is much cheaper than regularly querying the panel. On
    // unsupported hardware no synthetic level is displayed.
    readonly object brightnessLock=new object();
    volatile ManagementEventWatcher brightness;
    volatile int brightnessGeneration;
    long nextBrightness;
    bool observing;
    void CheckBrightness(long now){
        if(!enabled("brightness")){
            if(observing){StopBrightness();clear("brightness");}
            return;
        }
        if(brightness!=null||now<nextBrightness)return;
        nextBrightness=now+60000;
        observing=true;
        int generation=++brightnessGeneration;
        Task.Run(()=>{
            lock(brightnessLock){
                if(disposed||generation!=brightnessGeneration)return;
                ManagementEventWatcher watcher=null;
                try{
                    watcher=new ManagementEventWatcher(@"root\wmi","SELECT * FROM WmiMonitorBrightnessEvent");
                    watcher.EventArrived+=BrightnessChanged;
                    watcher.Start();
                    if(!disposed&&generation==brightnessGeneration){brightness=watcher;watcher=null;}
                }catch(Exception){}
                finally{ReleaseWatcher(watcher);}
            }
        });
    }
    void BrightnessChanged(object sender,EventArrivedEventArgs e){
        try{
            int level=Convert.ToInt32(e.NewEvent["Brightness"]);
            if(level<0||level>100)return;
            Post(()=>{
                if(!ReferenceEquals(sender,brightness)||!enabled("brightness"))return;
                var a=Notice("brightness","屏幕亮度","内置显示器   ·   "+level+"%",level+"%","\uE706","#FFD60A");
                a.Progress=level/100.0;a.Seconds=2;
                Settings(a,"display");publish(a);
            });
        }catch(Exception){}
    }
    void StopBrightness(){
        observing=false;nextBrightness=0;brightnessGeneration++;
        Task.Run(()=>{
            ManagementEventWatcher old;
            lock(brightnessLock){old=brightness;brightness=null;}
            ReleaseWatcher(old);
        });
    }
    void ReleaseWatcher(ManagementEventWatcher watcher){
        if(watcher==null)return;
        try{watcher.EventArrived-=BrightnessChanged;watcher.Stop();}catch(Exception){}
        try{watcher.Dispose();}catch(Exception){}
    }

    [DllImport("kernel32.dll")]static extern ulong GetTickCount64();
    const string Consent=@"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\";
    PrivacyWatch camera=new PrivacyWatch(true),microphone=new PrivacyWatch(false);
    // Windows notifies us of changes in each capability's subtree. Do not
    // repeatedly enumerate every application while the devices are idle.
    sealed class PrivacyWatch : IDisposable {
        [DllImport("advapi32.dll")]
        static extern int RegNotifyChangeKeyValue(SafeRegistryHandle key,bool subtree,uint filter,SafeWaitHandle signal,bool async);
        const uint Notify=0x10000000|1|4; // THREAD_AGNOSTIC | NAME | LAST_SET
        readonly object gate=new object();
        readonly bool isCamera;
        RegistryKey key;
        AutoResetEvent signal;
        Sample last;
        long refresh;
        bool armed;
        volatile bool closed;
        internal PrivacyWatch(bool camera){isCamera=camera;}
        internal Sample Read(){
            lock(gate){
                if(closed)return null;
                long now=(long)GetTickCount64();
                if(armed&&signal.WaitOne(0))armed=false;
                if(armed&&last!=null&&now<refresh)return last;
                try{
                    if(key==null)key=Registry.CurrentUser.OpenSubKey(Consent+(isCamera?"webcam":"microphone"),false);
                    if(key==null)return null;
                    if(signal==null)signal=new AutoResetEvent(false);
                    if(!armed)armed=RegNotifyChangeKeyValue(key.Handle,true,Notify,signal.SafeWaitHandle,true)==0;
                    last=ReadPrivacy(key,isCamera);
                    refresh=now+(last.Value==null?60000:15000);
                    return last;
                }catch(Exception){Release();return null;}
            }
        }
        void Release(){
            if(key!=null){key.Dispose();key=null;}
            if(signal!=null){signal.Dispose();signal=null;}
            armed=false;last=null;
        }
        public void Dispose(){
            closed=true;
            Task.Run(()=>{lock(gate)Release();});
        }
    }
    // Read only Windows' per-user usage flags. Never request permission,
    // initialize capture, or store previously seen application names.
    static void InUse(RegistryKey root,bool packaged,long boot,long now,List<string> active){
        if(root==null)return;
        foreach(string key in root.GetSubKeyNames()){
            try{
                using(var item=root.OpenSubKey(key,false)){
                    if(item==null)continue;
                    if(packaged&&key=="NonPackaged"){InUse(item,false,boot,now,active);continue;}
                    object start=item.GetValue("LastUsedTimeStart"),stop=item.GetValue("LastUsedTimeStop");
                    if(!(start is long)||!(stop is long)||(long)stop!=0||(long)start<boot||(long)start>now)continue;
                    string name=packaged?key.Split('_')[0]:Path.GetFileNameWithoutExtension(key.Replace('#','\\'));
                    if(name.StartsWith("Microsoft.",StringComparison.OrdinalIgnoreCase))name=name.Substring(10);
                    if(!packaged){
                        var path=key.Replace('#','\\');
                        if(!WindowIdentity.ProcessesNamed(name).Any(pid=>
                            String.Equals(WindowIdentity.Executable(IntPtr.Zero,pid),path,StringComparison.OrdinalIgnoreCase)))continue;
                    }
                    if(name=="Weixin"||name=="WeChat")name="微信";
                    if(!String.IsNullOrWhiteSpace(name))active.Add(name);
                }
            }catch(Exception){}
        }
    }
    static Sample ReadPrivacy(RegistryKey key,bool camera){
        long now=DateTime.UtcNow.ToFileTimeUtc(),boot=now-(long)GetTickCount64()*10000-10000000;
        var active=new List<string>();
        InUse(key,true,boot,now,active);
        if(active.Count==0)return new Sample("",null);
        string device=camera?"摄像头":"麦克风";
        string apps=String.Join("、",active.Distinct().OrderBy(x=>x).Take(3));
        var a=new IslandActivity{Id=camera?"camera":"mic",Title=device,Subtitle=apps+" 正在使用"+device,Compact="使用中",
            Glyph=camera?"\uE714":"\uE720",Color=camera?"#30D158":"#FF9F0A",Priority=8};
        Settings(a,camera?"privacy-webcam":"privacy-microphone");
        return new Sample(apps,a);
    }

    // Association endpoints describe connection status. A headset's battery
    // can instead live on a child profile node in the same Windows container.
    const string Container="System.Devices.Aep.ContainerId";
    const string Battery="{104EA319-6EE2-4701-BD47-8DDBF425BBE5} 2";
    static async Task<DeviceInformationCollection> Connections(bool le){
        string selector=le?BluetoothLEDevice.GetDeviceSelectorFromConnectionStatus(BluetoothConnectionStatus.Connected)
            :BluetoothDevice.GetDeviceSelectorFromConnectionStatus(BluetoothConnectionStatus.Connected);
        return await Desktop.Result<DeviceInformationCollection>(
            DeviceInformation.FindAllAsync(selector,new[]{Container},DeviceInformationKind.AssociationEndpoint));
    }
    static async Task<int?> BatteryLevel(Guid id){
        if(id==Guid.Empty)return null;
        try{
            string query="System.Devices.ContainerId:=\""+id.ToString("B")+"\"";
            var nodes=await Desktop.Result<DeviceInformationCollection>(
                DeviceInformation.FindAllAsync(query,new[]{Battery,"System.Devices.ContainerId"},DeviceInformationKind.Device));
            foreach(var node in nodes){
                object value,parent;
                if(!node.Properties.TryGetValue("System.Devices.ContainerId",out parent)||!id.Equals(parent))continue;
                if(node.Properties.TryGetValue(Battery,out value)&&value!=null){
                    int n=Convert.ToInt32(value);
                    if(n>=0&&n<=100)return n;
                }
            }
        }catch(Exception){}
        return null;
    }
    static async Task<Dictionary<string,string>> ConnectedDevices(){
        var endpoints=await Task.WhenAll(Connections(false),Connections(true));
        var current=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        foreach(var group in endpoints)foreach(var d in group){
            object parent;
            Guid container=d.Properties.TryGetValue(Container,out parent)&&parent is Guid?(Guid)parent:Guid.Empty;
            string name=String.IsNullOrWhiteSpace(d.Name)?"蓝牙设备":d.Name;
            current[container==Guid.Empty?name:container.ToString()]=name;
        }
        return current;
    }
    internal static async Task<int?> DeviceCharge(string name){
        if(String.IsNullOrWhiteSpace(name))return null;
        var devices=await ConnectedDevices();
        var matches=devices.Where(d=>String.Equals(d.Value,name,StringComparison.OrdinalIgnoreCase)).ToArray();
        Guid container;
        if(matches.Length!=1||!Guid.TryParse(matches[0].Key,out container))return null;
        return await BatteryLevel(container);
    }
    Dictionary<string,string> bluetooth;
    async Task<Sample> ReadBluetooth(){
        var current=await ConnectedDevices();
        var previous=bluetooth;bluetooth=current;
        string state=String.Join("|",current.Keys.OrderBy(k=>k));
        if(previous==null)return new Sample(state,null);
        var connected=current.Keys.Except(previous.Keys).ToArray();
        var lost=previous.Keys.Except(current.Keys).ToArray();
        if(connected.Length==0&&lost.Length==0)return new Sample(state,null);
        bool added=connected.Length>0;
        string key=added?connected[0]:lost[0],nameShown=added?current[key]:previous[key];
        Guid id;
        int? level=added&&Guid.TryParse(key,out id)?await BatteryLevel(id):null;
        string detail=added?"蓝牙已连接":"蓝牙已断开";
        if(level.HasValue)detail+="   ·   电量 "+level+"%";
        var a=Notice("bluetooth",nameShown,detail,level.HasValue?level+"%":added?"已连接":"已断开",
            "\uE702",added?"#0A84FF":"#AEAEB2");
        a.Progress=level/100.0;Settings(a,"bluetooth");
        return new Sample(state,a);
    }
}
