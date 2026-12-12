using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

internal sealed class IslandOptions {
    const string Path=@"Software\LumaDock\Island";
    internal sealed class Entry {
        internal string Id, Name, Glyph, Color;
        internal bool Page;
        internal Entry(string id,string name,string icon,string color,bool page=true){
            Id=id;Name=name;Glyph=icon;Color=color;Page=page;
        }
    }
    internal static readonly Entry[] Items={
        new Entry("media","正在播放","\uE8D6","#FF729B"),
        new Entry("search","搜索应用","\uE721","#76C3FF"),
        new Entry("control","控制中心","\uE9E9","#63E1D5"),
        new Entry("files","文件暂存","\uE8B7","#FFD16F"),
        new Entry("timer","计时专注","\uE916","#FFA958"),
        new Entry("agenda","待办提醒","\uE73A","#91DC87"),
        new Entry("ai","AI 助手","\uE945","#C2A0FF"),
        new Entry("clipboard","剪贴板","\uE77F","#66D9FF"),
        new Entry("lyrics","同步歌词","\uE8D2","#FF83A6"),
        new Entry("weather","天气","\uE706","#FFCB6D"),
        new Entry("world","世界时钟","\uE774","#68D2FF"),
        new Entry("graph","函数计算","\uE8EF","#FFAA71"),
        new Entry("kit","工具箱","\uE821","#85DCBD"),
        new Entry("wallpaper","壁纸","\uEB9F","#C8A3FF"),
        new Entry("games","小游戏","\uE7FC","#6DAAFF"),
        new Entry("call","语音与视频通话","\uE717","#65E793",false),
        new Entry("camera","摄像头使用","\uE714","#52E68B",false),
        new Entry("mic","麦克风使用","\uE720","#FFAB52",false),
        new Entry("record","录音状态","\uE7C8","#FF666B",false),
        new Entry("screen","录屏状态","\uE7F4","#FF6169",false),
        new Entry("power","电源和充电","\uE945","#69DF86",false),
        new Entry("volume","音量提示","\uE767","#8EC6FF",false),
        new Entry("brightness","亮度提示","\uE706","#FFD261",false),
        new Entry("caps","大小写提示","\uE92E","#F5BD65",false),
        new Entry("bluetooth","蓝牙耳机","\uE702","#7BB7FF",false),
        new Entry("clock","系统时钟计时","\uE823","#FFB866",false),
        new Entry("stats","处理器、显卡与内存","\uE9D9","#79DDCA",false),
        new Entry("network","网络速度","\uE839","#65B9FF",false),
        new Entry("transfer","文件传输","\uE8B5","#59D8F6",false),
        new Entry("copy","资源管理器进度","\uE8C8","#61E198",false),
        new Entry("download","下载进度","\uE896","#6ACAFF",false),
        new Entry("live","通知与本地实时活动","\uE7F4","#FFAE79",false)
    };
    internal static string Read(string key,string fallback=""){
        try{using(var r=Registry.CurrentUser.OpenSubKey(Path))return r==null?fallback:r.GetValue(key,fallback) as string??fallback;}
        catch(Exception){return fallback;}
    }
    internal static void Save(string key,string value){
        try{using(var r=Registry.CurrentUser.CreateSubKey(Path))r.SetValue(key,value??"");}catch(Exception){}
    }
    volatile HashSet<string> off=new HashSet<string>(Read("Off","stats,network").Split(','));
    internal List<Entry> Order;
    internal IslandOptions(){
        var names=Read("Order").Split(',');
        Order=Items.OrderBy(e=>{int i=Array.IndexOf(names,e.Id);return i<0?999:i;}).ToList();
    }
    internal bool Enabled(string id){return !off.Contains(id);}
    internal void Toggle(string id){
        var copy=new HashSet<string>(off);
        if(!copy.Remove(id))copy.Add(id);
        off=copy;Save("Off",String.Join(",",copy));
    }
    internal void Move(Entry entry,int by){
        var i=Order.IndexOf(entry);if(i+by<0||i+by>=Order.Count)return;
        Order.RemoveAt(i);Order.Insert(i+by,entry);Save("Order",String.Join(",",Order.Select(x=>x.Id)));
    }
}

// A short update may take the lead without losing the selection underneath it.
internal sealed class IslandQueue {
    readonly Dictionary<string,IslandActivity> items=new Dictionary<string,IslandActivity>();
    readonly Dictionary<string,DateTime> until=new Dictionary<string,DateTime>();
    readonly HashSet<string> muted=new HashSet<string>();
    internal string Selected;
    internal bool Contains(string id){return items.ContainsKey(id);}
    internal void Set(IslandActivity item,DateTime now){
        items[item.Id]=item;
        if(item.Seconds>0)until[item.Id]=now.AddSeconds(item.Seconds);else until.Remove(item.Id);
    }
    internal void Clear(string id){
        items.Remove(id);until.Remove(id);muted.Remove(id);if(Selected==id)Selected=null;
    }
    internal bool Expire(DateTime now){
        if(until.Count==0)return false;
        var gone=until.Where(x=>x.Value<=now).Select(x=>x.Key).ToArray();
        foreach(var id in gone)Clear(id);return gone.Length>0;
    }
    internal void Hide(string id){muted.Add(id);if(Selected==id)Selected=null;}
    internal void Choose(string id){muted.Remove(id);Selected=id;}
    internal bool Hidden(string id){return muted.Contains(id);}
    internal IslandActivity[] Visible(IslandActivity[] all){
        return muted.Count==0?all:Array.FindAll(all,a=>!Hidden(a.Id));
    }
    internal IslandActivity[] Sorted(IslandOptions prefs){
        if(items.Count==0)return Array.Empty<IslandActivity>();
        return items.Values.Where(a=>prefs.Enabled(a.Id))
            .OrderByDescending(a=>a.Id==Selected?Math.Max(70,a.Priority):a.Priority)
            .ThenByDescending(a=>a.Id==Selected).ThenBy(a=>prefs.Order.FindIndex(x=>x.Id==a.Id)).ToArray();
    }
}
