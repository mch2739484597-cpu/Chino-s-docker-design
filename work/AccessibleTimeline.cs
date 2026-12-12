using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Automation;

// Only query a slider explicitly identified as playback progress in the active media source.
internal sealed class AccessibleTimeline {
    static readonly Regex NamedSeek=new Regex(@"播放进度|歌曲进度|播放位置|进度条|seek|playback.?position|playback.?progress|track.?position|scrubber",RegexOptions.IgnoreCase);
    AutomationElement slider;
    string source;
    AutomationElement Find(string id){
        if(String.IsNullOrEmpty(id))return null;
        // Process.MainWindowHandle separately walks the desktop for every process.
        // Keep its first visible, unowned window per PID in one pass instead.
        var main=new Dictionary<int,IntPtr>();
        Desktop.EnumWindows((h,unused)=>{
            int pid;
            if(Desktop.IsWindowVisible(h)&&Desktop.GetWindow(h,4)==IntPtr.Zero&&
                Desktop.GetWindowThreadProcessId(h,out pid)!=0&&!main.ContainsKey(pid))main.Add(pid,h);
            return true;
        },IntPtr.Zero);
        string name=Path.GetFileNameWithoutExtension(id);
        bool packaged=id.IndexOf('!')>=0;
        foreach(var pair in main){
            try{
                var window=pair.Value;
                if(!String.Equals(WindowIdentity.ProcessName(window),name,StringComparison.OrdinalIgnoreCase)&&
                   !(packaged&&String.Equals(WindowIdentity.ProcessPackage(pair.Key),id,StringComparison.OrdinalIgnoreCase)))continue;
                int pid;if(Desktop.GetWindowThreadProcessId(window,out pid)==0||pid!=pair.Key)continue;
                var root=AutomationElement.FromHandle(window);
                var controls=root.FindAll(TreeScope.Descendants,new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Slider));
                foreach(AutomationElement el in controls){
                    string key=el.Current.Name+" "+el.Current.AutomationId;
                    if(NamedSeek.IsMatch(key)&&el.Current.IsEnabled)return el;
                }
            }catch(System.ComponentModel.Win32Exception){}catch(InvalidOperationException){}catch(ElementNotAvailableException){}
        }
        return null;
    }
    internal Task<double?> Position(string id,double? seek){
        return Task.Run<double?>(()=>{
            try{
                if(source!=id||slider==null){source=id;slider=Find(id);}
                object raw;if(slider==null||!slider.TryGetCurrentPattern(RangeValuePattern.Pattern,out raw))return null;
                var range=(RangeValuePattern)raw;var r=range.Current;
                if(r.IsReadOnly||r.Maximum<=r.Minimum)return null;
                if(seek.HasValue)range.SetValue(r.Minimum+Math.Max(0,Math.Min(1,seek.Value))*(r.Maximum-r.Minimum));
                return (range.Current.Value-r.Minimum)/(r.Maximum-r.Minimum);
            }catch(Exception){slider=null;return null;}
        });
    }
}
