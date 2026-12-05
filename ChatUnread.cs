using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Automation;

internal static class ChatUnread {
    static readonly Regex client=new Regex(@"^(?<app>微信|WeChat|Weixin|腾讯\s*QQ|QQNT|QQ)(?=$|[\s:：,，\[【(（\-])",RegexOptions.IgnoreCase);
    static readonly Regex count=new Regex(@"(?<n>\d{1,5})\+?\s*(?:条(?:未读(?:消息)?|新消息)|(?:new|unread)\s+messages?)|(?:未读(?:消息)?|新消息|unread(?:\s+messages?)?)\s*[:：]?\s*(?<n>\d{1,5})",RegexOptions.IgnoreCase);
    static readonly Regex badge=new Regex(@"^[\s:：\-]*[（(\[【]\s*(?<n>\d{1,5})\+?\s*[）)\]】]\s*$");
    static readonly Regex prefix=new Regex(@"^[（(\[【]\s*(?<n>\d{1,5})\+?\s*[）)\]】]\s*(?:微信|WeChat|Weixin|腾讯\s*QQ|QQNT|QQ)$",RegexOptions.IgnoreCase);
    internal static int Count(string label){
        label=(label??"").Trim();
        var match=count.Match(label);
        if(!match.Success)match=prefix.Match(label);
        if(!match.Success){
            var app=client.Match(label);
            if(!app.Success)return 0;
            match=badge.Match(label.Substring(app.Length));
        }
        int value;return match.Success&&Int32.TryParse(match.Groups["n"].Value,out value)?value:0;
    }
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern IntPtr FindWindow(string cls,string name);
    [DllImport("user32.dll")]static extern bool EnumChildWindows(IntPtr parent,Desktop.Callback visitor,IntPtr data);
    [DllImport("user32.dll",EntryPoint="SendMessageTimeoutW",CharSet=CharSet.Unicode)]
    static extern IntPtr ReadText(IntPtr h,uint msg,IntPtr length,StringBuilder buffer,uint flags,uint timeout,out IntPtr result);
    // Native static labels often expose only a generic pane through UI Automation.
    // Read only label controls on a compact messenger popup, never edit controls.
    internal static bool NativeCard(IntPtr window,bool details,out string[] lines){
        var text=new List<Tuple<int,int,string>>();int labels=0;bool buttons=false;
        EnumChildWindows(window,(child,data)=>{
            if(!Desktop.IsWindowVisible(child))return true;
            var cls=new StringBuilder(128);Desktop.GetClassName(child,cls,cls.Capacity);
            string name=cls.ToString();
            if(name.Equals("Button",StringComparison.OrdinalIgnoreCase)||name.StartsWith("WindowsForms10.BUTTON.",StringComparison.OrdinalIgnoreCase)){buttons=true;return false;}
            if(!name.Equals("Static",StringComparison.OrdinalIgnoreCase)&&!name.StartsWith("WindowsForms10.STATIC.",StringComparison.OrdinalIgnoreCase))return true;
            labels++;
            if(details&&text.Count<8){
                var buffer=new StringBuilder(512);IntPtr read;
                Desktop.Rect rect;
                if(ReadText(child,0xd,new IntPtr(buffer.Capacity),buffer,2,60,out read)!=IntPtr.Zero&&read.ToInt64()>0&&Desktop.GetWindowRect(child,out rect))
                    text.Add(Tuple.Create(rect.Top,rect.Left,buffer.ToString()));
            }
            return true;
        },IntPtr.Zero);
        lines=text.OrderBy(v=>v.Item1).ThenBy(v=>v.Item2).Select(v=>v.Item3).ToArray();
        return !buttons&&(details?text.Count:labels)>=2;
    }
    internal static ChatActivation.Preview TrayPreview(string app,string label){
        var lines=(label??"").Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries)
            .Select(s=>s.Trim()).Where(s=>s.Length>0).ToList();
        if(lines.Count>0){
            var appHeader=client.Match(lines[0]);
            if(appHeader.Success){
                string rest=lines[0].Substring(appHeader.Length).Trim(' ',':','：','-');
                if(rest.Length==0||Count(lines[0])>0)lines.RemoveAt(0);
                else lines[0]=rest;
            }
        }
        lines.RemoveAll(s=>count.IsMatch(s)&&count.Replace(s,"").Trim().Length==0);
        if(lines.Count==0||Regex.IsMatch(lines[0],@"^(?:正在)?(?:语音通话|视频通话|通话中|voice call|video call)(?:中|\s|$)",RegexOptions.IgnoreCase))return null;
        if(lines.Count==1){
            if(Regex.IsMatch(lines[0],@"^\d{1,2}:\d{2}(?::\d{2})?$"))return null;
            var m=Regex.Match(lines[0],@"^([^:：]{1,64})[:：]\s*(.+)$");
            if(!m.Success)return null;
            lines=new List<string>{m.Groups[1].Value.Trim(),m.Groups[2].Value.Trim()};
        }
        if(lines.Count<2||lines[0].Length==0||client.IsMatch(lines[0])||Count(lines[0])>0)return null;
        return new ChatActivation.Preview{Sender=lines[0],Body=String.Join(" ",lines.Skip(1))};
    }
    internal static Dictionary<string,int> Tray(bool readDetails,Dictionary<string,ChatActivation.Preview> summaries){
        var result=new Dictionary<string,int>();
        foreach(var cls in new[]{"Shell_TrayWnd","TopLevelWindowForOverflowXamlIsland","NotifyIconOverflowWindow"}){
            var h=FindWindow(cls,null);if(h==IntPtr.Zero)continue;
            try{
                var root=AutomationElement.FromHandle(h);
                var icons=root.FindAll(TreeScope.Descendants,new OrCondition(
                    new PropertyCondition(AutomationElement.AutomationIdProperty,"NotifyItemIcon"),
                    new PropertyCondition(AutomationElement.ClassNameProperty,"SystemTray.NormalButton"),
                    new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Button)));
                foreach(AutomationElement icon in icons){
                    string label=icon.Current.Name??"";var match=client.Match(label.Trim());
                    if(!match.Success)continue;
                    string app=match.Value.IndexOf("qq",StringComparison.OrdinalIgnoreCase)>=0?"QQ":"微信";
                    int previous;result.TryGetValue(app,out previous);
                    string help=icon.Current.HelpText;
                    result[app]=Math.Max(previous,Math.Max(Count(label),Count(help)));
                    if(readDetails){
                        var summary=TrayPreview(app,label)??TrayPreview(app,help);
                        if(summary!=null)summaries[app]=summary;
                    }
                }
            }catch(ElementNotAvailableException){}catch(InvalidOperationException){}catch(COMException){}
        }
        return result;
    }
}
