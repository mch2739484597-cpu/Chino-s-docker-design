using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

// Shell objects stay on the menu's STA. Keep the original link so verbs, working
// directories, arguments and packaged activation contexts survive the round trip.
internal static partial class TaskbarList {
    internal const string Apps="shell:AppsFolder\\";
    static readonly Guid appProperties=new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3");
    static readonly Guid titleProperties=new Guid("F29F85E0-4FF9-1068-AB91-08002B27B3D9");
    static readonly Guid collectionId=new Guid("5632B1A4-E38A-400A-928A-D4CD63230295");
    static readonly Guid unknownId=new Guid("00000000-0000-0000-C000-000000000046");
    static readonly Guid resolverClass=new Guid("660B90C8-73A9-4B58-8CAE-355B7F55341B");
    static readonly Guid customClass=new Guid("77F10CF0-3DB5-4966-B520-B7C54FD35ED6");
    static readonly Guid automaticClass=new Guid("F0AE1542-F497-484B-A175-A20DB09144BA");
    [StructLayout(LayoutKind.Sequential)]struct Key {internal Guid Format;internal uint Id;}
    [StructLayout(LayoutKind.Explicit,Size=24)]struct Variant {
        [FieldOffset(0)]internal ushort Type;[FieldOffset(8)]internal IntPtr Text;[FieldOffset(8)]internal short Flag;
    }
    [ComImport,Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IStore {
        void Count();void At();
        [PreserveSig]int GetValue(ref Key key,out Variant value);
    }
    [ComImport,Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellItem {
        [PreserveSig]int Bind(IntPtr ctx,ref Guid handler,ref Guid iid,[MarshalAs(UnmanagedType.IUnknown)]out object result);
        void Parent();
        [PreserveSig]int GetName(uint format,[MarshalAs(UnmanagedType.LPWStr)]out string result);
    }
    [ComImport,Guid("DE25675A-72DE-44B4-9373-05170450C140"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IResolver {
        [PreserveSig]int Shortcut(IShellItem item,[MarshalAs(UnmanagedType.LPWStr)]out string id);
        void ShortcutObject();
        [PreserveSig]int Window(IntPtr window,[MarshalAs(UnmanagedType.LPWStr)]out string id,out int prevent,IntPtr explicitId,IntPtr embedded);
        void ProcessId();void ProcessShortcut();
        [PreserveSig]int BestShortcut([MarshalAs(UnmanagedType.LPWStr)]string id,out IShellItem item);
        [PreserveSig]int ForPath([MarshalAs(UnmanagedType.LPWStr)]string path,out IShellItem item,[MarshalAs(UnmanagedType.LPWStr)]out string id);
    }
    [ComImport,Guid("92CA9DCD-5622-4BBA-A805-5E9F541BD8C9"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IArray {
        [PreserveSig]int Count(out uint count);
        [PreserveSig]int At(uint index,ref Guid iid,[MarshalAs(UnmanagedType.IUnknown)]out object item);
    }
    [StructLayout(LayoutKind.Explicit,Size=64)]struct Category {
        [FieldOffset(0)]internal int Kind;
        [FieldOffset(8)]internal IntPtr Name;
        [FieldOffset(8)]internal int Known;
    }
    // Versioned reader interfaces used by Explorer on Windows 11. QueryInterface
    // can decline them on another shell; basic application commands still apply.
    [ComImport,Guid("507101CD-F6AD-46C8-8E20-EEB9E6BAC47F"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ICategories {
        void Minimum();
        [PreserveSig]int Application([MarshalAs(UnmanagedType.LPWStr)]string id);
        void Slots();
        [PreserveSig]int Count(out uint count);
        [PreserveSig]int Read(uint index,int flags,out Category category);
        void Delete();
        [PreserveSig]int Entries(uint index,ref Guid iid,[MarshalAs(UnmanagedType.IUnknown)]out object items);
    }
    [ComImport,Guid("E9C5EF8D-FD41-4F72-BA87-EB03BAD5817C"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAutomatic {
        [PreserveSig]int Initialize([MarshalAs(UnmanagedType.LPWStr)]string id,IntPtr shortcut,IntPtr extra);
        void HasList();
        [PreserveSig]int List(int kind,uint limit,uint flags,ref Guid iid,[MarshalAs(UnmanagedType.IUnknown)]out object items);
    }
    [ComImport,Guid("3AA7AF7E-9B36-420C-A8E3-F77D4674A488"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDocuments {
        [PreserveSig]int Application([MarshalAs(UnmanagedType.LPWStr)]string id);
        [PreserveSig]int List(int kind,uint limit,ref Guid iid,[MarshalAs(UnmanagedType.IUnknown)]out object items);
    }
    [ComImport,Guid("000214E4-0000-0000-C000-000000000046"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IContextMenu {
        [PreserveSig]int Populate(IntPtr menu,uint index,uint first,uint last,uint flags);
        [PreserveSig]int Invoke(ref InvokeInfo command);
        [PreserveSig]int GetVerb(UIntPtr index,uint flags,IntPtr reserved,IntPtr buffer,uint size);
    }
    [StructLayout(LayoutKind.Sequential)]struct InvokeInfo {
        internal int Size,Mask;internal IntPtr Owner,Verb,Parameters,Directory;
        internal int Show,Hotkey;internal IntPtr Icon;
    }
    [ComImport,Guid("2E941141-7F97-4756-BA1D-9DECDE894A3D"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IActivation {
        [PreserveSig]int Activate([MarshalAs(UnmanagedType.LPWStr)]string id,[MarshalAs(UnmanagedType.LPWStr)]string args,int options,out uint pid);
        [PreserveSig]int Files([MarshalAs(UnmanagedType.LPWStr)]string id,[MarshalAs(UnmanagedType.IUnknown)]object items,[MarshalAs(UnmanagedType.LPWStr)]string verb,out uint pid);
    }
    [ComImport,Guid("0DD79AE2-D156-45D4-9EEB-3B549769E940"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPinnedList {
        void EnumObjects();void PinnableInfo();void Pinnable();void Resolve();void LegacyModify();void Changes();
        [PreserveSig]int IsPinned(IntPtr pidl);
    }
    [DllImport("shell32.dll",CharSet=CharSet.Unicode)]static extern int SHParseDisplayName(string name,IntPtr ctx,out IntPtr pidl,uint flags,IntPtr attributes);
    internal static bool? WindowsPin(string target){
        if(String.IsNullOrEmpty(target))return null;
        const string policy=@"Software\Policies\Microsoft\Windows\Explorer";
        foreach(var hive in new[]{Registry.CurrentUser,Registry.LocalMachine})using(var key=hive.OpenSubKey(policy)){
            if(key!=null&&(Object.Equals(key.GetValue("NoPinningToTaskbar"),1)||Object.Equals(key.GetValue("TaskbarNoPinnedList"),1)))return null;
        }
        var list=Create<IPinnedList>(new Guid("90AA3A4E-1CBA-4233-B8BB-535773D48449"));IntPtr pidl;
        if(list==null||SHParseDisplayName(target,IntPtr.Zero,out pidl,0,IntPtr.Zero)<0)return null;
        try{
            int state=list.IsPinned(pidl);
            if(state!=0 && state!=1)return null;
            return state==0;
        }finally{Marshal.FreeCoTaskMem(pidl);}
    }
    [DllImport("shell32.dll",CharSet=CharSet.Unicode)]static extern int SHCreateItemFromParsingName(string target,IntPtr context,ref Guid iid,out IShellItem item);
    [DllImport("shell32.dll")]static extern int SHCreateShellItemArrayFromShellItem(IShellItem item,ref Guid iid,[MarshalAs(UnmanagedType.IUnknown)]out object items);
    [DllImport("shlwapi.dll",CharSet=CharSet.Unicode)]static extern int SHLoadIndirectString(string text,StringBuilder result,int length,IntPtr reserved);
    [DllImport("ole32.dll")]static extern int PropVariantClear(ref Variant value);
    [DllImport("user32.dll")]static extern IntPtr CreatePopupMenu();
    [DllImport("user32.dll")]static extern bool DestroyMenu(IntPtr menu);
    [DllImport("user32.dll")]static extern int GetMenuDefaultItem(IntPtr menu,uint byPosition,uint flags);
    static T Create<T>(Guid id) where T:class {
        try{return Activator.CreateInstance(Type.GetTypeFromCLSID(id)) as T;}catch(COMException){return null;}
    }
    static IShellItem Parse(string path){
        if(String.IsNullOrEmpty(path))return null;
        var iid=typeof(IShellItem).GUID;IShellItem item;
        return SHCreateItemFromParsingName(path,IntPtr.Zero,ref iid,out item)>=0?item:null;
    }
    static string Name(IShellItem item,uint format){
        string name;return item!=null&&item.GetName(format,out name)>=0?name:null;
    }
    static string Localize(string name){
        if(String.IsNullOrEmpty(name)||name[0]!='@')return name;
        var result=new StringBuilder(1024);
        return SHLoadIndirectString(name,result,result.Capacity,IntPtr.Zero)>=0?result.ToString():name;
    }
    internal static string PinVerb(bool pin){
        return Localize(pin?@"@%SystemRoot%\system32\shell32.dll,-5386":@"@%SystemRoot%\system32\shell32.dll,-5387");
    }
    static string Property(object item,Guid format,uint id){
        var store=item as IStore;if(store==null)return null;
        var key=new Key{Format=format,Id=id};Variant value;
        if(store.GetValue(ref key,out value)<0)return null;
        try{
            if(value.Type==31)return Marshal.PtrToStringUni(value.Text);
            if(value.Type==8&&value.Text!=IntPtr.Zero)return Marshal.PtrToStringBSTR(value.Text);
            return value.Type==11&&value.Flag!=0?"true":null;
        }finally{PropVariantClear(ref value);}
    }
    internal sealed class Application {
        internal string Id,Name,Target,Executable;
        internal bool PreventPin;
    }
    internal static string WindowId(IntPtr window){
        var resolver=Create<IResolver>(resolverClass);int prevent;string result;
        if(resolver!=null&&resolver.Window(window,out result,out prevent,IntPtr.Zero,IntPtr.Zero)>=0&&!String.IsNullOrEmpty(result))return result;
        return WindowIdentity.AppId(window)??WindowIdentity.PackageId(window);
    }
    internal static Application Identify(IntPtr window,string path,string knownId){
        string id=knownId;int prevent=0;
        string shellId=ShellId(path);IShellItem shortcut=null;
        var resolver=Create<IResolver>(resolverClass);
        if(window!=IntPtr.Zero && resolver!=null){
            string result;
            if(resolver.Window(window,out result,out prevent,IntPtr.Zero,IntPtr.Zero)>=0&&!String.IsNullOrEmpty(result))id=result;
        }
        if(String.IsNullOrEmpty(id)&&window!=IntPtr.Zero)id=WindowIdentity.AppId(window)??WindowIdentity.PackageId(window);
        if(String.IsNullOrEmpty(id))id=shellId;
        bool isLink=path!=null&&path.EndsWith(".lnk",StringComparison.OrdinalIgnoreCase);
        if(String.IsNullOrEmpty(id)&&resolver!=null&&!String.IsNullOrEmpty(path)){
            if(isLink){var file=Parse(path);if(file!=null)resolver.Shortcut(file,out id);}
            else if(File.Exists(path))resolver.ForPath(path,out shortcut,out id);
        }
        if(resolver!=null&&shortcut==null&&!String.IsNullOrEmpty(id))resolver.BestShortcut(id,out shortcut);
        var app=String.IsNullOrEmpty(id)?null:Parse(Apps+id);
        string linkPath=Name(shortcut,0x80058000);
        // Explorer can return its own pinned copy as the best shortcut. It is
        // deleted on unpin, so it cannot identify the application afterwards.
        string pinnedFolder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),@"Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar\");
        if(linkPath!=null&&linkPath.StartsWith(pinnedFolder,StringComparison.OrdinalIgnoreCase))linkPath=null;
        string target=isLink?path:app!=null?Apps+id:File.Exists(linkPath)?linkPath:path;
        string label=isLink?Path.GetFileNameWithoutExtension(path):Name(app,0)??Name(shortcut,0);
        if(String.IsNullOrEmpty(label)&&File.Exists(path)){
            try{label=FileVersionInfo.GetVersionInfo(path).FileDescription;}catch(IOException){}
        }
        return new Application{Id=id,Name=String.IsNullOrWhiteSpace(label)?Path.GetFileNameWithoutExtension(path??""):label,
            Target=target,Executable=path,PreventPin=prevent!=0};
    }
    internal static string ShellId(string path){
        return path!=null&&path.StartsWith(Apps,StringComparison.OrdinalIgnoreCase)&&path.Length>Apps.Length?path.Substring(Apps.Length):null;
    }
    internal sealed class ActionItem {
        internal string Group,Title;
        internal bool Separator;
        internal object Value;
        internal bool Run(Application app,IntPtr owner){
            string context=Property(Value,appProperties,20);
            string id=Property(Value,appProperties,5)??app.Id;
            var shellItem=Value as IShellItem;
            if(!String.IsNullOrEmpty(id)&&id.Contains("!")&&(context!=null||shellItem!=null)){
                var activation=Create<IActivation>(new Guid("45BA127D-10A8-46EA-8AB7-56EA9078943C"));
                uint pid;
                if(activation!=null){
                    if(context!=null && activation.Activate(id,context,0,out pid)>=0)return true;
                    var iid=new Guid("B63EA76D-1F85-456F-A19C-48159EFA858B");object array;
                    if(shellItem!=null && SHCreateShellItemArrayFromShellItem(shellItem,ref iid,out array)>=0 &&
                       activation.Files(id,array,"open",out pid)>=0)return true;
                }
            }
            if(shellItem!=null){
                string destination=Name(shellItem,0x80028000);
                if(!String.IsNullOrEmpty(destination)&&File.Exists(app.Executable)&&app.Executable.EndsWith(".exe",StringComparison.OrdinalIgnoreCase)){
                    Process.Start(new ProcessStartInfo(app.Executable,QuotePath(destination)){UseShellExecute=true});return true;
                }
            }
            var menu=Value as IContextMenu;
            if(menu==null&&shellItem!=null){
                var handler=new Guid("3981E225-F559-11D3-8E3A-00C04F6837D5");var iid=typeof(IContextMenu).GUID;object bound;
                if(shellItem.Bind(IntPtr.Zero,ref handler,ref iid,out bound)>=0)menu=bound as IContextMenu;
            }
            if(menu==null)return false;
            var popup=CreatePopupMenu();if(popup==IntPtr.Zero)return false;
            try{
                if(menu.Populate(popup,0,1,0x7fff,1)<0)return false;
                int number=GetMenuDefaultItem(popup,0,0);if(number<1)return false;
                var command=new InvokeInfo{Size=Marshal.SizeOf(typeof(InvokeInfo)),Owner=owner,Verb=new IntPtr(number-1),Show=1};
                return menu.Invoke(ref command)>=0;
            }finally{DestroyMenu(popup);}
        }
    }
    static string QuotePath(string path){
        // A trailing backslash must be doubled immediately before the closing quote.
        return "\""+path+new string('\\',path.Length-path.TrimEnd('\\').Length)+"\"";
    }
    static void Append(List<ActionItem> rows,string group,object collection,HashSet<string> seen){
        var array=collection as IArray;uint count;
        if(array==null||array.Count(out count)<0)return;
        var iid=unknownId;
        for(uint i=0;i<Math.Min(count,96u);i++){
            object item;if(array.At(i,ref iid,out item)<0||item==null)continue;
            if(Property(item,appProperties,6)=="true"){
                if(rows.Count!=0&&rows[rows.Count-1].Group==group&&!rows[rows.Count-1].Separator)rows.Add(new ActionItem{Group=group,Separator=true});
                continue;
            }
            var shell=item as IShellItem;
            string title=Localize(Property(item,appProperties,27)??Property(item,titleProperties,2))??Name(shell,0);
            if(String.IsNullOrWhiteSpace(title))continue;
            string identity=Name(shell,0x80028000);
            if(!String.IsNullOrEmpty(identity)&&!seen.Add(identity))continue;
            rows.Add(new ActionItem{Group=group,Title=title,Value=item});
        }
        if(rows.Count!=0 && rows[rows.Count-1].Separator)rows.RemoveAt(rows.Count-1);
    }
    internal static List<ActionItem> Read(string id){
        var rows=new List<ActionItem>();
        if(String.IsNullOrEmpty(id))return rows;
        var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var automatic=Create<IAutomatic>(automaticClass);
        if(automatic!=null&&automatic.Initialize(id,IntPtr.Zero,IntPtr.Zero)<0)automatic=null;
        var documents=Create<IDocuments>(new Guid("86BEC222-30F2-47E0-9F25-60D11CD75C28"));
        if(documents!=null&&documents.Application(id)<0)documents=null;
        var iid=collectionId;
        Action<int,string> known=(kind,label)=>{
            object result=null;
            if(automatic!=null)automatic.List(kind,16,1,ref iid,out result);
            if(result==null&&kind!=0&&documents!=null){
                var array=typeof(IArray).GUID;
                documents.List(kind==1?0:1,16,ref array,out result);
            }
            Append(rows,label,result,seen);
        };
        known(0,"已固定");
        var custom=Create<ICategories>(customClass);uint count=0;
        if(custom!=null&&custom.Application(id)>=0)custom.Count(out count);
        if(count==0)known(1,"最近使用");
        int tasks=-1;
        for(uint i=0;i<Math.Min(count,64u);i++){
            Category cat;if(custom.Read(i,1,out cat)<0)continue;
            if(cat.Kind==2){tasks=(int)i;continue;}
            if(cat.Kind==1){
                if(cat.Known==1)known(2,"常用");else if(cat.Known==2)known(1,"最近使用");
            }else if(cat.Kind==0&&cat.Name!=IntPtr.Zero){
                string label;
                try{label=Localize(Marshal.PtrToStringUni(cat.Name));}finally{Marshal.FreeCoTaskMem(cat.Name);}
                object result;if(custom.Entries(i,ref iid,out result)>=0)Append(rows,label,result,seen);
            }
        }
        object entries;
        if(tasks>=0&&custom.Entries((uint)tasks,ref iid,out entries)>=0)Append(rows,"任务",entries,seen);
        return rows;
    }
}
