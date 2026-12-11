using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Threading;
using Forms=System.Windows.Forms;

// Let the Windows input service keep the real editor, IME and selection together.
internal sealed class TabletKeyboard : TabletInputKeyboard {
    [ComImport,Guid("D5120AA3-46BA-44C5-822D-CA8092C1FC72")] class FrameworkInputPane {}
    [ComImport,Guid("5752238B-24F0-495A-82F1-2FD593056796"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IInputPane {
        void Advise(IntPtr view,IntPtr handler,out int cookie);
        void AdviseWithHWND(IntPtr hwnd,IntPtr handler,out int cookie);
        void Unadvise(int cookie);
        [PreserveSig]int Location(out Desktop.Rect rect);
    }
    [ComImport,Guid("4CE576FA-83DC-4F88-951C-9D0782B4E376")] class InputHost {}
    [ComImport,Guid("37C994E7-432B-4834-A2F7-DCE1F13B834B"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ITipInvocation {void Toggle(IntPtr desktop);}
    [StructLayout(LayoutKind.Sequential)] struct GuiInfo{
        public int Size,Flags;public IntPtr Active,Focus,Capture,Menu,Moving,Caret;public Desktop.Rect Rect;
    }
    [DllImport("user32.dll")] static extern bool GetGUIThreadInfo(uint thread,ref GuiInfo info);
    [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr hwnd,ref Point point);
    [DllImport("user32.dll")] static extern IntPtr GetDesktopWindow();
    [DllImport("user32.dll")] static extern bool IsWindowEnabled(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr hwnd);
    [StructLayout(LayoutKind.Sequential)] struct Placement {
        public int Size,Flags,Show;public Point Min,Max;public Desktop.Rect Normal;
    }
    [DllImport("user32.dll")] static extern bool GetWindowPlacement(IntPtr hwnd,ref Placement placement);
    [DllImport("user32.dll")] static extern bool SetWindowPlacement(IntPtr hwnd,ref Placement placement);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hwnd,IntPtr after,int x,int y,int w,int h,uint flags);
    readonly DispatcherTimer timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(180)};
    readonly TabletKeyboardButton button;
    IInputPane pane;
    IntPtr target;
    Placement saved;
    Rectangle initial,applied,field,keyboardBounds,reserved;
    ScreenEdge.KeyboardSpace space;
    int ticket,showRequest;
    bool disposed,dismissing;
    DateTime pendingUntil,lastShowToggle;
    internal override bool Visible {get{return !keyboardBounds.IsEmpty;}}
    internal TabletKeyboard(){
        button=new TabletKeyboardButton(ToggleFromButton);button.Show();
        timer.Tick+=(s,e)=>Update();timer.Start();
    }
    Rectangle Location(){
        try{
            if(pane==null)pane=(IInputPane)new FrameworkInputPane();
            Desktop.Rect r;
            if(pane.Location(out r)>=0&&r.Right>r.Left&&r.Bottom>r.Top)return Rectangle.FromLTRB(r.Left,r.Top,r.Right,r.Bottom);
        }catch(COMException){}
        return Rectangle.Empty;
    }
    static void Toggle(){
        var host=(ITipInvocation)new InputHost();
        try{host.Toggle(GetDesktopWindow());}finally{Marshal.ReleaseComObject(host);}
    }
    static Rectangle Caret(IntPtr hwnd){
        int pid;uint thread=Desktop.GetWindowThreadProcessId(hwnd,out pid);
        var g=new GuiInfo{Size=Marshal.SizeOf(typeof(GuiInfo))};
        if(thread==0||!GetGUIThreadInfo(thread,ref g)||g.Caret==IntPtr.Zero)return Rectangle.Empty;
        var pos=new Point(g.Rect.Left,g.Rect.Top);
        return ClientToScreen(g.Caret,ref pos)?new Rectangle(pos,new Size(Math.Max(1,g.Rect.Right-g.Rect.Left),Math.Max(1,g.Rect.Bottom-g.Rect.Top))):Rectangle.Empty;
    }
    static bool NativeEditor(IntPtr hwnd,out Rectangle bounds){
        bounds=Rectangle.Empty;
        int pid;uint thread=Desktop.GetWindowThreadProcessId(hwnd,out pid);
        var info=new GuiInfo{Size=Marshal.SizeOf(typeof(GuiInfo))};
        if(thread==0||!GetGUIThreadInfo(thread,ref info)||info.Focus==IntPtr.Zero)return false;
        var name=new StringBuilder(100);Desktop.GetClassName(info.Focus,name,name.Capacity);
        string cls=name.ToString();
        if(!cls.Equals("Edit",StringComparison.OrdinalIgnoreCase)&&!cls.StartsWith("RichEdit",StringComparison.OrdinalIgnoreCase)&&
            !cls.StartsWith("WindowsForms10.EDIT.",StringComparison.OrdinalIgnoreCase))return false;
        if(IsWindowEnabled(info.Focus)&&(Desktop.GetWindowLong(info.Focus,-16)&0x0800)==0)bounds=Bounds(info.Focus);
        return true;
    }
    internal void ToggleFromButton(){
        if(disposed)return;
        if(!Location().IsEmpty){Dismiss();return;}
        var hwnd=Desktop.GetForegroundWindow();
        if(hwnd==IntPtr.Zero)return;
        Rectangle editor;
        if(!NativeEditor(hwnd,out editor)||editor.IsEmpty)editor=Caret(hwnd);
        Open(hwnd,editor);
    }
    async void Open(IntPtr hwnd,Rectangle editor){
        int version=ticket;
        if(target!=hwnd){
            Restore();target=hwnd;initial=applied=Bounds(hwnd);
            saved=new Placement{Size=Marshal.SizeOf(typeof(Placement))};
            if(!GetWindowPlacement(hwnd,ref saved))saved.Size=0;
        }
        int request=++showRequest;
        dismissing=false;field=editor;
        if(!Location().IsEmpty)return;
        pendingUntil=DateTime.UtcNow.AddSeconds(3);
        try{
            bool started=false;
            // Toggle can succeed before the input host is ready. Confirm visibility
            // before retrying, and share the animation grace period across rapid taps.
            for(int i=0;i<22;i++){
                if(disposed||request!=showRequest||ticket!=version||target!=hwnd||Desktop.GetForegroundWindow()!=hwnd)return;
                if(!Location().IsEmpty)return;
                if(DateTime.UtcNow-lastShowToggle>=TimeSpan.FromMilliseconds(950)){
                    lastShowToggle=DateTime.UtcNow;
                    try{Toggle();}
                    catch(COMException){
                        if(!started){
                            var path=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonProgramFiles),"microsoft shared","ink","TabTip.exe");
                            if(File.Exists(path))using(Process.Start(new ProcessStartInfo(path){UseShellExecute=true})){}
                            started=true;
                        }
                    }
                }
                await Task.Delay(100);
            }
        }catch(System.ComponentModel.Win32Exception error){RunLog.Error("tablet.keyboard",error);}
    }
    void Dismiss(){
        if(dismissing)return;
        dismissing=true;
        ++ticket;
        try{if(!Location().IsEmpty)Toggle();}catch(COMException){}
        pendingUntil=DateTime.MinValue;
    }
    static Rectangle Bounds(IntPtr hwnd){
        Desktop.Rect r;return Desktop.GetWindowRect(hwnd,out r)?Rectangle.FromLTRB(r.Left,r.Top,r.Right,r.Bottom):Rectangle.Empty;
    }
    void Restore(){
        if(space!=null){space.Dispose();space=null;}reserved=Rectangle.Empty;
        if(target!=IntPtr.Zero&&saved.Size!=0&&applied!=initial&&Bounds(target)==applied&&!Desktop.IsIconic(target))
            SetWindowPlacement(target,ref saved);
        saved.Size=0;target=IntPtr.Zero;dismissing=false;++showRequest;lastShowToggle=DateTime.MinValue;
    }
    void Update(){
        var wasVisible=Visible;keyboardBounds=Location();
        button.Fit(keyboardBounds);
        if(!Visible){
            if(wasVisible||dismissing||(target!=IntPtr.Zero&&DateTime.UtcNow>=pendingUntil)){pendingUntil=DateTime.MinValue;Restore();}
            return;
        }
        if(target==IntPtr.Zero){
            Dismiss();
            return;
        }
        if(dismissing)return;
        if(DateTime.UtcNow<pendingUntil)applied=Bounds(target);
        if(Desktop.GetForegroundWindow()!=target||Desktop.IsIconic(target)){
            Dismiss();return;
        }
        var cls=new StringBuilder(64);Desktop.GetClassName(target,cls,cls.Capacity);
        if(cls.ToString()=="Progman"||cls.ToString()=="WorkerW"||cls.ToString()=="Shell_TrayWnd")return;
        var screen=Forms.Screen.FromHandle(target).Bounds;
        var paneRect=Rectangle.Intersect(screen,keyboardBounds);
        if(paneRect.Width<=0||paneRect.Height<=0){if(space!=null){space.Dispose();space=null;reserved=Rectangle.Empty;}return;}
        const int padding=8;
        Rectangle editing;
        if(!NativeEditor(target,out editing)||editing.IsEmpty)editing=field;
        var caret=Caret(target);
        if(!caret.IsEmpty&&(editing.IsEmpty||editing.Height>paneRect.Top-screen.Top-24||!editing.Contains(caret)))editing=caret;
        if(!editing.IsEmpty&&(editing.Right<=paneRect.Left||editing.Left>=paneRect.Right))return;
        int top=paneRect.Top-padding;
        if(IsZoomed(target)){
            if(reserved!=paneRect&&(space!=null||WindowFrame.DisplayBounds(target).Bottom>top)){
                if(space==null)space=new ScreenEdge.KeyboardSpace();
                space.Fit(screen,Math.Max(screen.Top+1,top));reserved=paneRect;
            }
            return;
        }
        if(space!=null){space.Dispose();space=null;reserved=Rectangle.Empty;}
        var r=Bounds(target);
        int bottom=editing.IsEmpty?r.Bottom:Math.Min(r.Bottom,editing.Bottom);
        if(bottom<=top||r.IsEmpty||!WindowIdentity.AcceptsWindowCommands(target))return;
        int dy=bottom-top;
        // Keep the caption reachable when a bottom-anchored composer can reflow.
        bool shrink=(Desktop.GetWindowLong(target,-16)&0x40000)!=0&&r.Top-dy<screen.Top&&
            !editing.IsEmpty&&Math.Abs(r.Bottom-editing.Bottom)<32&&r.Height-dy>160;
        if(SetWindowPos(target,IntPtr.Zero,r.Left,shrink?r.Top:r.Top-dy,r.Width,shrink?r.Height-dy:r.Height,0x14)){
            applied=Bounds(target);field.Offset(0,applied.Top-r.Top);
            if(shrink)field.Offset(0,applied.Height-r.Height);
        }
    }
    public override void Dispose(){
        disposed=true;timer.Stop();button.Close();
        if(target!=IntPtr.Zero)Dismiss();
        Restore();
        if(pane!=null){Marshal.ReleaseComObject(pane);pane=null;}
    }
}
