using System;
using System.Runtime.InteropServices;
using System.Diagnostics;
using System.Reflection;
using System.Windows.Automation;
using System.Text;
using Accessibility;
internal static class IslandDoubaoProbe {
    [DllImport("user32.dll")]static extern bool EnumWindows(EnumH cb,IntPtr param);
    [DllImport("user32.dll")]static extern int GetWindowThreadProcessId(IntPtr hwnd,out int pid);
    delegate bool EnumH(IntPtr h,IntPtr state);
    [DllImport("user32.dll")]static extern int GetClassName(IntPtr h,StringBuilder b,int n);
    [DllImport("user32.dll")]static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
    static string Class(IntPtr h){var b=new StringBuilder(200);GetClassName(h,b,200);return b.ToString();}
    static int checks;
    static void Check(bool ok,string why){checks++;if(!ok)throw new Exception(why);}
    static void Rules(){
        const string editor="tag:div;class:tiptap ProseMirror;editable:true;";
        const string blank="is-empty is-editor-empty";
        Check(IslandDoubaoEditor.Editable(20,0x100004,0x1608,editor),"ProseMirror editable");
        Check(IslandDoubaoEditor.Editable(20,0,8,"class:ProseMirror-focused tiptap ProseMirror;"),"focus token");
        foreach(int bad in new[]{1,0x40,0x20000000})
            Check(!IslandDoubaoEditor.Editable(20,bad,8,editor),"unavailable, read-only or password");
        Check(!IslandDoubaoEditor.Editable(20,0,0x400,editor),"no editable flag");
        Check(!IslandDoubaoEditor.Editable(42,0,8,editor),"other role");
        foreach(string cls in new[]{null,"","ProseMirror","tiptap","tiptap ProseMirror-extra","othertiptap ProseMirror"})
            Check(!IslandDoubaoEditor.Editable(20,0,8,"class:"+cls+";"),"other class");
        Check(IslandDoubaoEditor.Attribute(@"data:\;id:input-engine-container;","id")==null,"escaped attribute");
        Check(IslandDoubaoEditor.Attribute("tag:div;id:input-engine-container;","id")=="input-engine-container","parent match");
        Check(IslandDoubaoEditor.EmptyMarker(1,blank),"one empty paragraph");
        Check(!IslandDoubaoEditor.EmptyMarker(2,blank),"draft extra paragraph");
        Check(!IslandDoubaoEditor.EmptyMarker(1,"is-empty"),"draft empty first paragraph");
        Check(!IslandDoubaoEditor.EmptyMarker(1,"is-empty is-editor-empty-too"),"draft unrelated marker");
        Check(!IslandDoubaoEditor.Available(IntPtr.Zero,null),"no target");
        Console.WriteLine("PASS "+checks+" Doubao editor safety checks");
    }
    [MTAThread]static int Main(string[] args){
        try{
            Rules();
            if(args.Length>0&&args[0]=="--check-installed")Inspect();
            return 0;
        }catch(Exception e){Console.Error.WriteLine(e);return 1;}
    }
    // Optional structural inspection of an open blank conversation only.
    // No TextPattern reads, no accValue calls and no changes to the client.
    static void Inspect(){
        bool passed=false;
        SetThreadDpiAwarenessContext(new IntPtr(-4));
        EnumWindows((h,unused)=>{
            int pid; GetWindowThreadProcessId(h,out pid);
            try{
                using(var proc=Process.GetProcessById(pid))if(!String.Equals(proc.ProcessName,"Doubao",StringComparison.OrdinalIgnoreCase))return true;
            }catch{return true;}
            if(Class(h)!="Chrome_WidgetWin_1")return true;
            var root=AutomationElement.FromHandle(h);
            AutomationElement editor=null;
            var cache=new CacheRequest{TreeFilter=Automation.RawViewCondition};
            cache.Add(AutomationElement.ClassNameProperty);
            using(cache.Activate()){
                var list=root.FindAll(TreeScope.Descendants,new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Group));
                foreach(AutomationElement e in list)if(IslandDoubaoEditor.Classes(e.Cached.ClassName,"tiptap","ProseMirror")){editor=e;break;}
            }
            if(editor==null)return true;
            var flags=BindingFlags.Static|BindingFlags.NonPublic;
            var impl=typeof(IslandDoubaoEditor);
            if(!IslandDoubaoEditor.Available(h,editor))return true;
            var target=(IAccessible)impl.GetMethod("Resolve",flags).Invoke(null,new object[]{h,editor});
            passed=target!=null&&(bool)impl.GetMethod("Empty",flags).Invoke(null,new object[]{target,editor});
            return !passed;
        },IntPtr.Zero);
        Check(passed,"No matching blank Doubao composer");
        Console.WriteLine("PASS installed UIA + MSAA empty editor match");
    }
}
