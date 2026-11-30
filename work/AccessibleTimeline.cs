using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Automation;

// Only query a slider explicitly identified as playback progress in the active media source.
internal sealed class AccessibleTimeline {
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]static extern int GetApplicationUserModelId(IntPtr process,ref uint length,StringBuilder name);
    static readonly Regex NamedSeek=new Regex(@"播放进度|歌曲进度|播放位置|进度条|seek|playback.?position|playback.?progress|track.?position|scrubber",RegexOptions.IgnoreCase);
    AutomationElement slider;
    string source;
    static bool Matches(Process proc,string id){
        if(String.Equals(proc.ProcessName,Path.GetFileNameWithoutExtension(id),StringComparison.OrdinalIgnoreCase))return true;
        if(id.IndexOf('!')<0)return false;
        uint length=512;var name=new StringBuilder((int)length);
        return GetApplicationUserModelId(proc.Handle,ref length,name)==0&&String.Equals(name.ToString(),id,StringComparison.OrdinalIgnoreCase);
    }
    AutomationElement Find(string id){
        foreach(var p in Process.GetProcesses())using(p){
            try{
                var window=p.MainWindowHandle;if(window==IntPtr.Zero||!Matches(p,id))continue;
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
