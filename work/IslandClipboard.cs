using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;

internal sealed partial class IslandTools {
    [DllImport("user32.dll")] static extern bool AddClipboardFormatListener(IntPtr window);
    [DllImport("user32.dll")] static extern bool RemoveClipboardFormatListener(IntPtr window);
    const int ClipKey=0x45C1;
    HwndSource clipSource;
    IslandClipStore clipStore;
    Task<IslandClipStore> clipLoading;
    Action toggleClipPage,clipRefresh;
    Action<string> clipMessage;
    bool tracking,shortcut,writing,clipEnabled,liveClipboard;
    uint lastWrite;
    int clipEpoch;
    IntPtr target;
    int targetPid;
    uint targetThread;
    readonly List<IslandClip> pendingPaste=new List<IslandClip>();
    static readonly int currentPid=System.Diagnostics.Process.GetCurrentProcess().Id;
    static readonly Regex privatePreview=new Regex(@"(?i)(?:验证码|动态码|密码|口令|password|secret|api[_-]?key|bearer\s|token\s*[=:]|[a-z0-9._%+\-]+@[a-z0-9.\-]+\.[a-z]{2,}|(?<!\d)\d{4,19}[xX]?(?!\d))",
        RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(25));
    static bool Sensitive(string s){
        if(String.IsNullOrEmpty(s))return false;
        try{return privatePreview.IsMatch(s.Length>512?s.Substring(0,512):s);}
        catch(RegexMatchTimeoutException){return true;}
    }
    internal void BindClipboard(Window window,Action toggle){
        liveClipboard=true;toggleClipPage=toggle;
        window.SourceInitialized+=delegate{
            if(disposed)return;
            clipSource=PresentationSource.FromVisual(window) as HwndSource;
            if(clipSource==null)return;
            clipSource.AddHook(ClipEvents);
            SyncClipboard();
        };
        window.MouseEnter+=delegate{RememberTarget(Desktop.GetForegroundWindow());};
    }
    internal void AttachClipboardTarget(Window host){
        host.SourceInitialized+=delegate{
            var source=PresentationSource.FromVisual(host) as HwndSource;
            if(source!=null)source.AddHook(TargetEvent);
        };
    }
    IntPtr TargetEvent(IntPtr h,int message,IntPtr wp,IntPtr lp,ref bool handled){
        if(!disposed&&clipEnabled){
            if(message==6&&(wp.ToInt64()&65535)!=0)RememberTarget(lp);
            if(message==0x21)RememberTarget(Desktop.GetForegroundWindow());
        }
        return IntPtr.Zero;
    }
    void RememberTarget(IntPtr hwnd){
        if(hwnd==IntPtr.Zero)return;
        int pid;
        uint thread=Desktop.GetWindowThreadProcessId(hwnd,out pid);
        if(thread==0||pid==currentPid)return;
        target=IntPtr.Zero;
        var name=new StringBuilder(128);Desktop.GetClassName(hwnd,name,name.Capacity);
        if(new[]{"Shell_TrayWnd","Shell_SecondaryTrayWnd","Progman","WorkerW","#32768"}.Contains(name.ToString()))return;
        if((Desktop.GetWindowLong(hwnd,-20)&0x08000000)!=0)return;
        target=hwnd;targetPid=pid;targetThread=thread;
    }
    bool TargetValid(IntPtr hwnd){
        int pid;
        return hwnd!=IntPtr.Zero&&hwnd==target&&Desktop.IsWindowVisible(hwnd)&&!Desktop.IsIconic(hwnd)&&
            Desktop.GetWindowThreadProcessId(hwnd,out pid)==targetThread&&pid==targetPid;
    }
    IntPtr ClipEvents(IntPtr hwnd,int message,IntPtr wp,IntPtr lp,ref bool handled){
        if(disposed||!clipEnabled)return IntPtr.Zero;
        TargetEvent(hwnd,message,wp,lp,ref handled);
        if(message==0x312&&wp.ToInt32()==ClipKey&&shortcut){
            handled=true;RememberTarget(Desktop.GetForegroundWindow());
            clipSource.Dispatcher.BeginInvoke(new Action(()=>{if(!disposed&&clipEnabled)toggleClipPage();}));
        }
        if(message==0x31D&&tracking&&!writing){
            uint sequence=Desktop.GetClipboardSequenceNumber();
            if(sequence!=0&&sequence!=lastWrite)ReadClip(false,sequence);
        }
        return IntPtr.Zero;
    }
    internal void SyncClipboard(){
        clipEnabled=!disposed&&enabled("clipboard");
        var h=clipSource==null||clipSource.IsDisposed?IntPtr.Zero:clipSource.Handle;
        bool history=clipEnabled&&h!=IntPtr.Zero&&IslandOptions.Read("ClipboardAuto")=="1";
        bool hotkey=clipEnabled&&h!=IntPtr.Zero&&IslandOptions.Read("ClipboardHotkey")=="1";
        if(history!=tracking){
            clipEpoch++;
            if(!history&&h!=IntPtr.Zero)RemoveClipboardFormatListener(h);
            tracking=history&&AddClipboardFormatListener(h);
        }
        if(hotkey!=shortcut){
            if(!hotkey&&h!=IntPtr.Zero)Desktop.UnregisterHotKey(h,ClipKey);
            shortcut=hotkey&&Desktop.RegisterHotKey(h,ClipKey,0x4006,0x58);
        }
        if(!clipEnabled){
            clipEpoch++;target=IntPtr.Zero;pendingPaste.Clear();
            if(clipStore!=null){clipStore.Dispose();clipStore=null;}
        }
    }
    void StopClipboard(){
        SyncClipboard();
        if(clipSource!=null&&!clipSource.IsDisposed)clipSource.RemoveHook(ClipEvents);
        clipSource=null;toggleClipPage=null;clipRefresh=null;clipMessage=null;
    }
    async Task<IslandClipStore> History(){
        if(clipStore!=null)return clipStore;
        if(!liveClipboard)return clipStore=new IslandClipStore(false);
        if(clipLoading==null)clipLoading=Task.Run(()=>new IslandClipStore(true));
        var load=clipLoading;
        var result=await load;
        if(load==clipLoading){
            clipLoading=null;
            if(disposed||!enabled("clipboard")){result.Dispose();return null;}
            clipStore=result;
        }
        return clipStore;
    }
    void Feedback(string s){if(clipMessage!=null)clipMessage(s);}
    void SaveClips(){
        if(clipStore==null||disposed)return;
        pendingPaste.RemoveAll(x=>!clipStore.Items.Contains(x));
        clipStore.Save();
        if(clipRefresh!=null)clipRefresh();
    }
    bool IgnoredSource(IslandClip c){
        if(c==null||String.IsNullOrEmpty(c.Source))return false;
        string source=c.Source.Trim();
        return IslandOptions.Read("ClipboardExclude").Split(new[]{',','，',';','；','\n'},StringSplitOptions.RemoveEmptyEntries)
            .Any(s=>s.Trim().Equals(source,StringComparison.OrdinalIgnoreCase)||s.Trim().Equals(source+".exe",StringComparison.OrdinalIgnoreCase));
    }
    readonly System.Threading.SemaphoreSlim readGate=new System.Threading.SemaphoreSlim(1);
    async void ReadClip(bool manual,uint seq){
        int generation=clipEpoch;
        try{
            if(!manual)await Task.Delay(18);
            await readGate.WaitAsync();
            try{
                for(int i=0;i<6;i++){
                    if(disposed||generation!=clipEpoch||!enabled("clipboard")||!manual&&(!tracking||seq==lastWrite))return;
                    if(seq!=0&&Desktop.GetClipboardSequenceNumber()!=seq){if(manual)Feedback("剪贴板已变化，请重试");return;}
                    IslandClip item=null;
                    bool retry=false;
                    try{item=await Task.Run(()=>IslandClipStore.CaptureIfAllowed(IgnoredSource));}
                    catch(ExternalException){retry=true;}
                    if(retry){await Task.Delay(28+i*20);continue;}
                    if(disposed||generation!=clipEpoch||!manual&&!tracking)return;
                    if(item==null||IgnoredSource(item)){
                        if(manual)Feedback("内容为空、受保护、被排除或超出容量");
                        return;
                    }
                    var store=await History();
                    if(store==null||disposed||generation!=clipEpoch)return;
                    var result=store.Add(item);
                    if(result!=null){
                        pendingPaste.RemoveAll(c=>!store.Items.Contains(c));
                        if(clipRefresh!=null)clipRefresh();
                    }
                    Feedback(result==null?"空间不足，请先清理未使用的条目":store.Error!=""?store.Error:"已收录"+result.Kind+"  ·  "+store.Items.Count+" 条");
                    return;
                }
                if(manual)Feedback("剪贴板正忙，请重试");
            }finally{readGate.Release();}
        }catch(Exception){if(manual)Feedback("读取失败，请重新复制后再试");}
    }
    static bool ModifiersDown(){
        return Desktop.GetAsyncKeyState(0x11)<0||Desktop.GetAsyncKeyState(0x10)<0||Desktop.GetAsyncKeyState(0x12)<0||
            Desktop.GetAsyncKeyState(0x5B)<0||Desktop.GetAsyncKeyState(0x5C)<0;
    }
    async void UseClip(IslandClip item,bool paste,bool plain=false,bool dequeue=false){
        if(disposed||writing||item==null||!liveClipboard||!clipEnabled)return;
        var dest=target;var before=Desktop.GetForegroundWindow();
        var snapshot=item.Snapshot();
        int originPid;Desktop.GetWindowThreadProcessId(before,out originPid);
        writing=true;
        try{
            for(int i=0;;i++){
                try{
                    lastWrite=await Task.Run(()=>IslandClipStore.Write(snapshot,plain));
                    break;
                }catch(ExternalException){if(i>=3)throw;}
                await Task.Delay(40);
            }
            if(disposed||!enabled("clipboard"))return;
            if(!paste){Feedback(plain?"已复制纯文本":"已复制"+item.Kind);return;}
            if(lastWrite==0||!TargetValid(dest)||originPid!=currentPid){Feedback("已复制，请在目标窗口按 Ctrl+V");return;}
            for(int i=0;i<50&&ModifiersDown();i++)await Task.Delay(16);
            if(disposed||!clipEnabled||!TargetValid(dest)||ModifiersDown()||Desktop.GetForegroundWindow()!=before||Desktop.GetClipboardSequenceNumber()!=lastWrite){
                Feedback("焦点或剪贴板已变化，已取消粘贴");return;
            }
            Desktop.SetForegroundWindow(dest);
            for(int i=0;i<8&&Desktop.GetForegroundWindow()==before;i++)await Task.Delay(15);
            if(disposed||!clipEnabled||!TargetValid(dest)||Desktop.GetForegroundWindow()!=dest||Desktop.GetClipboardSequenceNumber()!=lastWrite||ModifiersDown()){
                Feedback("已复制，请在目标窗口按 Ctrl+V");return;
            }
            ShellBars.Shortcut(0x11,0x56);
            if(dequeue&&pendingPaste.Count>0&&pendingPaste[0]==item)pendingPaste.RemoveAt(0);
            if(clipRefresh!=null&&dequeue)clipRefresh();
            close();
        }catch(Exception){Feedback("复制失败，原文件可能已移动或剪贴板正忙");}
        finally{writing=false;}
    }
}
