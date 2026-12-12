using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using Accessibility;

// Doubao's ProseMirror is a Chromium editable group with a UIA Text pattern
// but no Value pattern. Its Microsoft Active Accessibility implementation
// supports put_accValue. The caller checks the signed application and owns
// the explicit new-conversation / consent / send / readback flow.
internal static class IslandDoubaoEditor {
    [DllImport("user32.dll")] static extern int GetWindowThreadProcessId(IntPtr window,out int pid);
    [DllImport("user32.dll")] static extern bool IsChild(IntPtr parent,IntPtr window);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr window,StringBuilder name,int length);
    [DllImport("oleacc.dll")] static extern int AccessibleObjectFromWindow(IntPtr hwnd,uint id,ref Guid iid,
        [MarshalAs(UnmanagedType.Interface)]out IAccessible root);

    [ComImport,Guid("6D5140C1-7436-11CE-8034-00AA006009FA"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface Services {
        [PreserveSig] int QueryService(ref Guid service,ref Guid iid,[MarshalAs(UnmanagedType.Interface)]out Accessible2 result);
    }
    // IAccessible2 extends IAccessible. Reserve inherited vtable slots under
    // their original names. We only call states and attributes (IA2 1.0).
    [ComImport,Guid("E89F726E-C4F4-4C19-BB19-B647D7FA8478"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface Accessible2 {
        void GetTypeInfoCount();void GetTypeInfo();void GetIDsOfNames();void Invoke();
        void Parent();void ChildCount();void Child();void Name();void Value();void Description();
        void Role();void State();void Help();void HelpTopic();void KeyboardShortcut();void Focus();
        void Selection();void DefaultAction();void Select();void Location();void Navigate();
        void HitTest();void DoDefaultAction();void PutName();void PutValue();
        void RelationCount();void Relation();void Relations();void ExtendedRoleNumber();
        void ScrollTo();void ScrollToPoint();void GroupPosition();
        [PreserveSig] int States(out int states);
        void ExtendedRole();void LocalizedExtendedRole();void ExtendedStateCount();
        void ExtendedStates();void LocalizedExtendedStates();void UniqueId();void WindowHandle();
        void IndexInParent();void Locale();
        [PreserveSig] int Attributes([MarshalAs(UnmanagedType.BStr)]out string attributes);
    }
    static bool Read(IAccessible obj,out int states,out string attributes){
        states=0;attributes=null;
        var source=obj as Services;
        if(source==null)return false;
        var service=typeof(IAccessible).GUID;var iid=typeof(Accessible2).GUID;
        Accessible2 ia;
        return source.QueryService(ref service,ref iid,out ia)==0&&ia!=null&&
            ia.States(out states)==0&&ia.Attributes(out attributes)==0&&attributes!=null;
    }
    internal static bool Classes(string classes,string a,string b){
        if(String.IsNullOrEmpty(classes))return false;
        var tokens=classes.Split(' ');
        return Array.IndexOf(tokens,a)>=0&&Array.IndexOf(tokens,b)>=0;
    }
    // IA2 values can contain escaped semicolons. Do not interpret those as
    // the start of another attribute.
    internal static string Attribute(string s,string key){
        if(s==null)return null;
        int start=0;
        for(int i=0;i<s.Length;i++){
            if(s[i]=='\\'){i++;continue;}
            if(s[i]!=';')continue;
            if(i-start>key.Length&&s[start+key.Length]==':'&&
               String.CompareOrdinal(s,start,key,0,key.Length)==0)
                return s.Substring(start+key.Length+1,i-start-key.Length-1);
            start=i+1;
        }
        return null;
    }
    static bool Editor(string cls){return Classes(cls,"tiptap","ProseMirror");}
    internal static bool Editable(int role,int state,int flags,string attrs){
        const int grouping=20,editable=8,unavailable=1,readOnly=0x40,protectedValue=0x20000000;
        return role==grouping&&(state&(unavailable|readOnly|protectedValue))==0&&
            (flags&editable)!=0&&Editor(Attribute(attrs,"class"));
    }
    static bool Bounds(IAccessible node,Rect expected){
        int x,y,w,h;node.accLocation(out x,out y,out w,out h,0);
        return w>0&&h>0&&Math.Abs(x-expected.Left)<=1&&Math.Abs(y-expected.Top)<=1&&
            Math.Abs(w-expected.Width)<=1&&Math.Abs(h-expected.Height)<=1;
    }
    const string Container="input-engine-container";
    static bool Parent(IAccessible node,Rect expected){
        for(int i=0;i<10;i++){
            node=node.accParent as IAccessible;
            if(node==null)return false;
            int states;string attrs;
            if(Bounds(node,expected)&&Read(node,out states,out attrs)&&Attribute(attrs,"id")==Container)return true;
        }
        return false;
    }
    internal static bool EmptyMarker(int count,string cls){
        return count==1&&Classes(cls,"is-empty","is-editor-empty");
    }
    static bool Empty(IAccessible input,AutomationElement editor){
        // Placeholder content is also represented as text. The editor marks
        // a real empty paragraph explicitly. Require agreement between MSAA
        // and the UIA raw view without reading either text or clipboard.
        if(input.accChildCount!=1)return false;
        var paragraph=input.get_accChild(1) as IAccessible;
        int flags;string attrs;
        if(paragraph==null||!Read(paragraph,out flags,out attrs)||!EmptyMarker(1,Attribute(attrs,"class")))return false;
        var tree=TreeWalker.RawViewWalker;
        var child=tree.GetFirstChild(editor);
        return child!=null&&tree.GetNextSibling(child)==null&&EmptyMarker(1,child.Current.ClassName);
    }
    static IAccessible Resolve(IntPtr hwnd,AutomationElement editor){
        int pid;
        if(hwnd==IntPtr.Zero||editor==null||GetWindowThreadProcessId(hwnd,out pid)==0)return null;
        var current=editor.Current;
        if(current.ProcessId!=pid||current.ControlType!=ControlType.Group||!Editor(current.ClassName)||
           current.IsPassword||!current.IsEnabled)return null;
        var bounds=current.BoundingRectangle;
        if(bounds.IsEmpty||bounds.Width<4||bounds.Height<4)return null;
        var node=editor;var container=Rect.Empty;IntPtr surface=IntPtr.Zero;
        for(int i=0;i<32;i++){
            node=TreeWalker.RawViewWalker.GetParent(node);
            if(node==null||node.Current.ProcessId!=pid)return null;
            if(node.Current.AutomationId==Container)container=node.Current.BoundingRectangle;
            int handle=node.Current.NativeWindowHandle;
            if(handle!=0){surface=new IntPtr(handle);break;}
        }
        if(surface==IntPtr.Zero||container.IsEmpty||!container.Contains(bounds)||!IsChild(hwnd,surface))return null;
        var name=new StringBuilder(64);int owner;
        if(GetClassName(surface,name,name.Capacity)==0||name.ToString()!="Chrome_RenderWidgetHostHWND"||
           GetWindowThreadProcessId(surface,out owner)==0||owner!=pid)return null;
        IAccessible root;Guid iid=typeof(IAccessible).GUID;
        if(AccessibleObjectFromWindow(surface,0xfffffffc,ref iid,out root)!=0||root==null)return null;
        // A hit test queries this renderer only. No pointer or focus movement.
        int x=(int)(bounds.Left+bounds.Width/2),y=(int)(bounds.Top+bounds.Height/2);
        var hit=root.accHitTest(x,y);
        IAccessible candidate=hit as IAccessible;
        if(candidate==null&&hit is int&&(int)hit!=0)candidate=root.get_accChild(hit) as IAccessible;
        for(int i=0;i<6&&candidate!=null;i++,candidate=candidate.accParent as IAccessible){
            int flags;string attrs;
            if(Bounds(candidate,bounds)&&Read(candidate,out flags,out attrs)&&
               Editable((int)candidate.get_accRole(0),(int)candidate.get_accState(0),flags,attrs)&&Parent(candidate,container))
                return candidate;
        }
        return null;
    }
    internal static bool Available(IntPtr hwnd,AutomationElement editor){
        try{return Resolve(hwnd,editor)!=null;}catch(Exception){return false;}
    }
    [StructLayout(LayoutKind.Sequential)] struct NativePoint {internal int X,Y;}
    [StructLayout(LayoutKind.Sequential)] struct Area {internal int Left,Top,Right,Bottom;}
    [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr hwnd,out Area rect);
    [DllImport("user32.dll")] static extern bool ScreenToClient(IntPtr hwnd,ref NativePoint point);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern bool PostMessage(IntPtr hwnd,uint msg,IntPtr wp,IntPtr lp);
    static IntPtr Surface(AutomationElement el,int pid){
        for(int i=0;i<32&&el!=null;i++,el=TreeWalker.RawViewWalker.GetParent(el)){
            var c=el.Current;
            if(c.ProcessId!=pid)return IntPtr.Zero;
            if(c.NativeWindowHandle!=0)return new IntPtr(c.NativeWindowHandle);
        }
        return IntPtr.Zero;
    }
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr window,uint flags);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern IntPtr SendMessageTimeout(
        IntPtr window,uint message,IntPtr wParam,IntPtr lParam,uint flags,uint timeout,out IntPtr result);
    static bool LiveSurface(IntPtr host,IntPtr view,int pid){
        int owner;
        return view!=IntPtr.Zero&&IsWindowVisible(host)&&!IsIconic(host)&&IsChild(host,view)&&
            GetWindowThreadProcessId(view,out owner)!=0&&owner==pid;
    }
    static bool Focused(IntPtr host,IntPtr view,int pid,AutomationElement editor){
        var focus=AutomationElement.FocusedElement;
        return focus!=null&&Automation.Compare(focus,editor)&&editor.Current.HasKeyboardFocus&&
            LiveSurface(host,view,pid)&&GetForegroundWindow()==GetAncestor(host,2);
    }
    // Chromium may accept an accessibility value without delivering an input
    // event to the rich editor. For a single line, deliver only printable
    // UTF-16 text to this editor's renderer, never to the global keyboard.
    internal static bool TypePrompt(IntPtr host,AutomationElement editor,string text,CancellationToken token){
        if(String.IsNullOrWhiteSpace(text)||text.Length>65536||text.IndexOf('\0')>=0)return false;
        token.ThrowIfCancellationRequested();
        if(!IsWindowVisible(host)||IsIconic(host))return false;
        // Line breaks must not become Enter (submit) or Tab (focus change).
        foreach(char c in text)if(Char.IsControl(c))return Fill(host,editor,text);
        int pid=editor.Current.ProcessId;
        var view=Surface(editor,pid);
        var input=Resolve(host,editor);
        if(input==null||!Empty(input,editor)||!LiveSurface(host,view,pid))return false;
        token.ThrowIfCancellationRequested();
        editor.SetFocus();
        for(int i=0;i<20&&!Focused(host,view,pid,editor);i++)
            if(token.WaitHandle.WaitOne(60))token.ThrowIfCancellationRequested();
        if(!Focused(host,view,pid,editor)||!Empty(input,editor)||Surface(editor,pid)!=view)return false;
        for(int i=0;i<text.Length;i++){
            token.ThrowIfCancellationRequested();
            if(i%16==0&&!Focused(host,view,pid,editor))return false;
            if(!LiveSurface(host,view,pid)||GetForegroundWindow()!=GetAncestor(host,2))return false;
            IntPtr result;
            if(SendMessageTimeout(view,0x0102,new IntPtr((int)text[i]),new IntPtr(1),2,350,out result)==IntPtr.Zero)return false;
        }
        return true;
    }
    // Route a single down/up pair to the verified renderer itself. No
    // desktop click, cursor positioning or global keys.
    internal static void Press(IntPtr host,int pid,AutomationElement edit,AutomationElement container,AutomationElement button){
        var view=Surface(edit,pid);
        int owner;
        var name=new StringBuilder(64);
        if(!LiveSurface(host,view,pid)||GetWindowThreadProcessId(view,out owner)==0||
           owner!=pid||Surface(button,pid)!=view||GetClassName(view,name,name.Capacity)==0||
           name.ToString()!="Chrome_RenderWidgetHostHWND")throw new InvalidOperationException();
        Area client;
        Rect bounds=button.Current.BoundingRectangle;
        if(bounds.IsEmpty||bounds.Width<6||bounds.Height<6||bounds.Width>360||bounds.Height>240||
           !container.Current.BoundingRectangle.Contains(bounds)||!GetClientRect(view,out client))
            throw new InvalidOperationException();
        var center=new NativePoint{X=(int)Math.Floor(bounds.Left+bounds.Width*.5),Y=(int)Math.Floor(bounds.Top+bounds.Height*.5)};
        if(!ScreenToClient(view,ref center)||center.X<0||center.Y<0||center.X>=client.Right||center.Y>=client.Bottom||
           center.X>32767||center.Y>32767||!button.Current.IsEnabled||button.Current.BoundingRectangle!=bounds)
            throw new InvalidOperationException();
        IntPtr point=new IntPtr(center.X|(center.Y<<16));
        if(!LiveSurface(host,view,pid)||!PostMessage(view,0x0201,new IntPtr(1),point)||!PostMessage(view,0x0202,IntPtr.Zero,point))
            throw new InvalidOperationException();
    }
    internal static bool Fill(IntPtr hwnd,AutomationElement editor,string plainText){
        if(String.IsNullOrWhiteSpace(plainText)||plainText.Length>65536||plainText.IndexOf('\0')>=0)return false;
        try{
            var input=Resolve(hwnd,editor);
            if(input==null||!Empty(input,editor))return false;
            input.set_accValue(0,plainText);
            // A successful setter only means the request was accepted. The
            // caller must verify the exact resulting draft before submission.
            return true;
        }catch(Exception){return false;}
    }
}
