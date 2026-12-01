using System;
using System.Diagnostics;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Automation;

internal static class TaskbarPin {
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern IntPtr FindWindow(string type,string name);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern IntPtr FindWindowEx(IntPtr parent,IntPtr after,string type,string name);
    [DllImport("user32.dll")]static extern IntPtr SendMessage(IntPtr hwnd,uint message,IntPtr wp,IntPtr lp);
    [DllImport("user32.dll")]static extern int GetMenuItemCount(IntPtr menu);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern int GetMenuString(IntPtr menu,uint index,StringBuilder value,int length,uint flags);
    [DllImport("oleacc.dll")]static extern int AccessibleObjectFromWindow(IntPtr hwnd,uint objectId,ref Guid iid,[MarshalAs(UnmanagedType.Interface)]out Accessibility.IAccessible view);
    [DllImport("user32.dll")]static extern void keybd_event(byte key,byte scan,uint flags,UIntPtr extra);
    [DllImport("user32.dll")]static extern bool AllowSetForegroundWindow(int pid);
    [DllImport("shell32.dll",CharSet=CharSet.Unicode)]static extern int SHParseDisplayName(string path,IntPtr context,out IntPtr item,uint flags,IntPtr attributes);
    [DllImport("shell32.dll")]static extern int SHOpenFolderAndSelectItems(IntPtr item,uint count,IntPtr children,uint flags);
    static void Key(byte key){keybd_event(key,0,0,UIntPtr.Zero);keybd_event(key,0,2,UIntPtr.Zero);}
    static AutomationElement ById(AutomationElement parent,string id){
        return parent.FindFirst(TreeScope.Descendants,new PropertyCondition(AutomationElement.AutomationIdProperty,id,PropertyConditionFlags.IgnoreCase));
    }
    static AutomationElement FindButton(AutomationElement bar,TaskbarList.Application app,IntPtr window){
        if(!String.IsNullOrEmpty(app.Id)){
            var match=ById(bar,"Appid: "+app.Id);if(match!=null)return match;
        }
        if(!String.IsNullOrEmpty(app.Executable)){
            var match=ById(bar,"Appid: "+app.Executable);if(match!=null)return match;
        }
        int pid;
        return window!=IntPtr.Zero&&Desktop.GetWindowThreadProcessId(window,out pid)!=0?ById(bar,"Appid: *PID"+pid.ToString("x8")):null;
    }
    internal static Task<bool> Change(TaskbarList.Application app,IntPtr window,bool pin){
        int shellPid;
        if(Desktop.GetWindowThreadProcessId(FindWindow("Shell_TrayWnd",null),out shellPid)!=0)AllowSetForegroundWindow(shellPid);
        var result=new TaskCompletionSource<bool>();
        var thread=new Thread(()=>{
            try{result.SetResult(Apply(app,window,pin));}
            catch(Exception error){Debug.WriteLine(error);result.SetResult(false);}
        });
        thread.IsBackground=true;thread.SetApartmentState(ApartmentState.STA);thread.Start();
        return result.Task;
    }
    internal static bool Apply(TaskbarList.Application app,IntPtr window,bool pin){
        try{
            if(TaskbarList.WindowsPin(app.Target)==pin)return true;
            var bar=FindWindow("Shell_TrayWnd",null);
            var button=bar==IntPtr.Zero?null:FindButton(AutomationElement.FromHandle(bar),app,window);
            if(button==null)return ExplorerPin(app,pin);
            var previous=Desktop.GetForegroundWindow();
            IntPtr flyout=IntPtr.Zero;
            try{
                Desktop.SetForegroundWindow(bar);button.SetFocus();
                if(!Automation.Compare(button,AutomationElement.FocusedElement))return false;
                Key(0x5d);
                for(int i=0;i<35;i++){
                    Thread.Sleep(32);
                    var h=Desktop.GetForegroundWindow();if(h==IntPtr.Zero||h==bar)continue;
                    var pane=AutomationElement.FromHandle(h);
                    string cls=pane.Current.ClassName;
                    if(cls!="Windows.UI.Core.CoreWindow"&&cls!="XamlExplorerHostIslandWindow")break;
                    int pid;Desktop.GetWindowThreadProcessId(h,out pid);
                    using(var p=Process.GetProcessById(pid)){
                        if(!new[]{"ShellExperienceHost","ShellHost","explorer"}.Contains(p.ProcessName,StringComparer.OrdinalIgnoreCase))break;
                    }
                    var commands=ById(pane,"SystemItemList");if(commands==null)continue;
                    flyout=h;
                    var action=ById(commands,pin?"TaskbarPin":"TaskbarUnpin");
                    if(action==null)return TaskbarList.WindowsPin(app.Target)==pin;
                    if(Desktop.GetForegroundWindow()!=h)return false;
                    try{((InvokePattern)action.GetCurrentPattern(InvokePattern.Pattern)).Invoke();}
                    catch(ElementNotAvailableException){} // The command removes its own flyout.
                    catch(COMException){}
                    return WaitForPin(app.Target,pin);
                }
                return false;
            }finally{
                var front=Desktop.GetForegroundWindow();
                if(flyout!=IntPtr.Zero&&front==flyout){Key(27);front=Desktop.GetForegroundWindow();}
                if(previous!=IntPtr.Zero&&(front==bar||front==flyout))Desktop.SetForegroundWindow(previous);
            }
        }catch(ElementNotAvailableException){return false;}catch(InvalidOperationException){return false;}catch(COMException){return false;}
    }
    static bool WaitForPin(string target,bool pin){
        for(int i=0;i<40;i++){if(TaskbarList.WindowsPin(target)==pin)return true;Thread.Sleep(45);}
        return false;
    }
    static IntPtr ExplorerPopup(int pid){
        var h=IntPtr.Zero;
        while((h=FindWindowEx(IntPtr.Zero,h,"#32768",null))!=IntPtr.Zero){
            int owner;Desktop.GetWindowThreadProcessId(h,out owner);
            if(owner==pid&&Desktop.IsWindowVisible(h))return h;
        }
        return IntPtr.Zero;
    }
    static bool ChoosePinVerb(IntPtr folder,string target,bool pin,Func<bool> stillSelected){
        if(Desktop.GetForegroundWindow()!=folder)return false;
        int pid;Desktop.GetWindowThreadProcessId(folder,out pid);
        string label=TaskbarList.PinVerb(pin);
        var view=AutomationElement.FromHandle(folder);
        bool expanded=false;
        Key(0x5d);
        try{
            for(int i=0;i<40&&Desktop.GetForegroundWindow()==folder;i++){
                Thread.Sleep(50);
                var popup=ExplorerPopup(pid);
                if(popup==IntPtr.Zero){
                    if(!expanded){
                        var more=ById(view,"expandtoclassic");
                        if(more!=null&&!more.Current.IsOffscreen){
                            ((InvokePattern)more.GetCurrentPattern(InvokePattern.Pattern)).Invoke();expanded=true;
                        }
                    }
                    continue;
                }
                // Resolve the selected item's localized verb in Explorer's own menu.
                // Shell automation can list the same verb yet decline DoIt for pinning.
                var menu=SendMessage(popup,0x1e1,IntPtr.Zero,IntPtr.Zero);
                int count=GetMenuItemCount(menu);var text=new StringBuilder(256);
                for(uint pos=0;pos<count;pos++){
                    text.Clear();GetMenuString(menu,pos,text,text.Capacity,0x400);
                    if(!String.Equals(text.ToString(),label,StringComparison.OrdinalIgnoreCase))continue;
                    var iid=typeof(Accessibility.IAccessible).GUID;Accessibility.IAccessible accessible;
                    if(AccessibleObjectFromWindow(popup,0xfffffffc,ref iid,out accessible)<0)return false;
                    try{
                        int child=(int)pos+1;
                        if(!String.Equals((accessible.get_accName(child)??"").Replace("&",""),label.Replace("&",""),StringComparison.OrdinalIgnoreCase)||
                            Desktop.GetForegroundWindow()!=folder||!Desktop.IsWindowVisible(popup)||!stillSelected())return false;
                        accessible.accDoDefaultAction(child);
                        return WaitForPin(target,pin);
                    }finally{Marshal.ReleaseComObject(accessible);}
                }
                if(count>0)return false;
            }
            return false;
        }finally{
            if(Desktop.GetForegroundWindow()==folder&&(ExplorerPopup(pid)!=IntPtr.Zero||ById(view,"expandtoclassic")!=null))Key(27);
        }
    }
    static bool Selected(dynamic window,string expected){
        dynamic items=window.Document.SelectedItems();
        if(items.Count!=1)return false;
        dynamic item=items.Item(0);
        return String.Equals((string)item.Path,expected,StringComparison.OrdinalIgnoreCase)||
            String.Equals((string)item.ExtendedProperty("System.AppUserModel.ID"),expected,StringComparison.OrdinalIgnoreCase);
    }
    internal static bool ShowInFolder(string path){
        IntPtr pidl;
        if(SHParseDisplayName(path,IntPtr.Zero,out pidl,0,IntPtr.Zero)<0)return false;
        try{return SHOpenFolderAndSelectItems(pidl,0,IntPtr.Zero,0)>=0;}
        finally{Marshal.FreeCoTaskMem(pidl);}
    }
    static bool ExplorerPin(TaskbarList.Application app,bool pin){
        // A closed Dock-only shortcut has no taskbar button. Ask its Explorer
        // folder view for the same verb on the selected item.
        dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application"));
        dynamic opened=null;
        var existing=new HashSet<long>();
        var previous=Desktop.GetForegroundWindow();
        bool requestedFocus=false;
        string expected=TaskbarList.ShellId(app.Target)??app.Target;
        try{
            foreach(dynamic window in shell.Windows())existing.Add((long)window.HWND);
            if(!ShowInFolder(app.Target))return false;
            for(int retry=0;retry<24;retry++){
                Thread.Sleep(70);
                foreach(dynamic window in shell.Windows()){
                    if(!Selected(window,expected))continue;
                    if(!existing.Contains((long)window.HWND))opened=window;
                    var hwnd=new IntPtr((long)window.HWND);
                    if(!requestedFocus&&Desktop.GetForegroundWindow()==previous){Desktop.SetForegroundWindow(hwnd);requestedFocus=true;}
                    if(Desktop.GetForegroundWindow()==hwnd)return ChoosePinVerb(hwnd,app.Target,pin,()=>Selected(window,expected));
                }
            }
            return false;
        }finally{
            if(opened!=null){try{if(Selected(opened,expected))opened.Quit();}catch(COMException){}}
            Marshal.ReleaseComObject(shell);
        }
    }
}
